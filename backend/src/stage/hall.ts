import { DurableObject } from "cloudflare:workers";
import { activeRoleOf, listActiveCrew } from "../data/crew.js";
import type { Env } from "../types.js";
import {
	drives,
	HALL_NAME,
	isCharacterName,
	isManager,
	keepHung,
	MAX_MESSAGE_CHARS,
	MAX_SOCKETS,
	MESSAGE_WINDOW_MS,
	MESSAGES_PER_WINDOW,
	PROTOCOL_VERSION,
	parseSettings,
	REFUSALS,
	type RefusalCode,
	type Role,
	type Settings,
} from "./protocol.js";

export { HALL_NAME };

/** The venue's stage show as the hall keeps it: the latest settings, and who set them when. */
interface Show {
	readonly settings: Settings;
	readonly by: string;
	readonly at: number;
	readonly seq: number;
}

/**
 * What the hall remembers about a socket, carried on the socket itself so it
 * survives the object hibernating between messages.
 */
interface Attachment {
	readonly name: string;
	role: Role;
	/** Start of the current rate-limit window, and the messages counted in it. */
	window: number;
	count: number;
}

/** WebSocket close codes. */
const CLOSE = {
	normal: 1000,
	unsupported: 1003,
	policy: 1008,
	tooBig: 1009,
} as const;

/**
 * The venue's stage hall: the show every deck at the venue plays, in one
 * Durable Object (see protocol.ts for what it carries, and why so little).
 *
 * Built like the pool and card halls. Everything uses the hibernation API:
 * between messages the object is evicted and costs nothing while the sockets
 * stay connected at the edge, and keep-alives never wake it. So no state is
 * kept in fields. The show lives in this object's SQLite storage, each socket
 * carries its own attachment, and every handler reads what it needs fresh.
 *
 * Who may set the show comes from the crew list in D1, read when a deck
 * connects. When the list changes in admin, the admin route calls
 * {@link StageHall.rosterChanged}, and decks already connected are told.
 */
export class StageHall extends DurableObject<Env> {
	constructor(ctx: DurableObjectState, env: Env) {
		super(ctx, env);
		ctx.blockConcurrencyWhile(async () => {
			ctx.storage.sql.exec(
				"CREATE TABLE IF NOT EXISTS stage_show (id INTEGER PRIMARY KEY CHECK (id = 1), settings TEXT NOT NULL, set_by TEXT NOT NULL, set_at INTEGER NOT NULL, seq INTEGER NOT NULL)",
			);
		});
		ctx.setWebSocketAutoResponse(new WebSocketRequestResponsePair("ping", "pong"));
	}

	// ------------------------------------------------------------ connecting

	override async fetch(request: Request): Promise<Response> {
		if (request.headers.get("upgrade")?.toLowerCase() !== "websocket") {
			return new Response("Expected a WebSocket.", { status: 426 });
		}

		const name = new URL(request.url).searchParams.get("name");
		if (!isCharacterName(name)) {
			return new Response("A character name is required.", { status: 400 });
		}

		if (this.ctx.getWebSockets().length >= MAX_SOCKETS) {
			return new Response("The stage hall is full.", { status: 503 });
		}

		const role = await this.roleOf(name);
		const crew = role === "manager" ? await listActiveCrew(this.env.DB) : undefined;

		const pair = new WebSocketPair();
		const client = pair[0];
		const server = pair[1];
		this.ctx.acceptWebSocket(server);

		const attachment: Attachment = { name, role, window: Date.now(), count: 0 };
		server.serializeAttachment(attachment);

		this.send(server, {
			t: "welcome",
			v: PROTOCOL_VERSION,
			name,
			role,
			show: this.show(),
			...(crew === undefined ? {} : { crew }),
		});

		return new Response(null, { status: 101, webSocket: client });
	}

	// ------------------------------------------------------------- messages

	override async webSocketMessage(ws: WebSocket, message: string | ArrayBuffer): Promise<void> {
		const attachment = ws.deserializeAttachment() as Attachment | null;
		if (attachment === null) {
			this.closeQuietly(ws, CLOSE.policy, "Unknown socket.");
			return;
		}

		if (typeof message !== "string") {
			this.closeQuietly(ws, CLOSE.unsupported, "Text frames only.");
			return;
		}

		if (message.length > MAX_MESSAGE_CHARS) {
			this.closeQuietly(ws, CLOSE.tooBig, "Message too large.");
			return;
		}

		const now = Date.now();
		if (now - attachment.window >= MESSAGE_WINDOW_MS) {
			attachment.window = now;
			attachment.count = 0;
		}

		attachment.count += 1;
		ws.serializeAttachment(attachment);
		if (attachment.count > MESSAGES_PER_WINDOW) {
			this.closeQuietly(ws, CLOSE.policy, "Too many messages.");
			return;
		}

		let parsed: unknown;
		try {
			parsed = JSON.parse(message);
		} catch {
			this.refuse(ws, "bad-message");
			return;
		}

		if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) {
			this.refuse(ws, "bad-message");
			return;
		}

		const fields = parsed as Record<string, unknown>;
		switch (fields.t) {
			case "set":
				this.set(ws, attachment, fields.settings, now);
				break;
			case "sync":
				this.send(ws, showMessage(this.show()));
				break;
			default:
				this.refuse(ws, "unknown-message");
				break;
		}
	}

	override async webSocketClose(ws: WebSocket, code: number, reason: string): Promise<void> {
		// Finish the closing handshake. 1005 and 1006 describe a close; they cannot be sent.
		this.closeQuietly(ws, code === 1005 || code === 1006 ? CLOSE.normal : code, reason);
	}

	override async webSocketError(_ws: WebSocket): Promise<void> {
		// A deck holds no seat here, so there is nothing to tidy away.
	}

	// ------------------------------------------------------------------ show

	/** A DJ's or a manager's new show: kept, and sent to every deck, theirs included. */
	private set(ws: WebSocket, me: Attachment, asked: unknown, now: number): void {
		if (!drives(me.role)) {
			this.refuse(ws, "not-allowed");
			return;
		}

		const given = parseSettings(asked);
		if (given === undefined) {
			this.refuse(ws, "bad-settings");
			return;
		}

		// The same show again is no change: no write, and the sender alone is answered.
		const current = this.show();
		const settings = keepHung(given, current?.settings);
		const text = JSON.stringify(settings);
		if (current !== null && JSON.stringify(current.settings) === text) {
			this.send(ws, showMessage(current));
			return;
		}

		const show: Show = { settings, by: me.name, at: now, seq: (current?.seq ?? 0) + 1 };
		this.ctx.storage.sql.exec(
			`INSERT INTO stage_show (id, settings, set_by, set_at, seq) VALUES (1, ?, ?, ?, ?)
			ON CONFLICT(id) DO UPDATE SET settings = excluded.settings, set_by = excluded.set_by,
				set_at = excluded.set_at, seq = excluded.seq`,
			text,
			show.by,
			show.at,
			show.seq,
		);

		const message = showMessage(show);
		for (const socket of this.ctx.getWebSockets()) {
			this.send(socket, message);
		}
	}

	/** The show as stored, or null before anyone has set one. */
	private show(): Show | null {
		const row = this.ctx.storage.sql
			.exec<{ settings: string; set_by: string; set_at: number; seq: number }>(
				"SELECT settings, set_by, set_at, seq FROM stage_show WHERE id = 1",
			)
			.toArray()[0];
		if (row === undefined) {
			return null;
		}

		return {
			settings: JSON.parse(row.settings) as Settings,
			by: row.set_by,
			at: row.set_at,
			seq: row.seq,
		};
	}

	// ------------------------------------------------------------------ crew

	/**
	 * The crew list changed in admin. Each deck whose role changed with it is
	 * told, and every manager's deck is sent the list again. Called by the
	 * admin routes, never by a deck.
	 */
	async rosterChanged(): Promise<void> {
		const sockets = this.ctx.getWebSockets();
		if (sockets.length === 0) {
			return;
		}

		const crew = await listActiveCrew(this.env.DB);
		const roles = new Map(crew.map((member) => [member.name.toLowerCase(), member.role]));

		for (const socket of sockets) {
			const me = socket.deserializeAttachment() as Attachment | null;
			if (me === null) {
				continue;
			}

			const role: Role = isManager(me.name)
				? "manager"
				: (roles.get(me.name.toLowerCase()) ?? "guest");
			if (role === "manager") {
				this.send(socket, { t: "role", role, crew });
			} else if (role !== me.role) {
				this.send(socket, { t: "role", role });
			}

			if (role !== me.role) {
				me.role = role;
				socket.serializeAttachment(me);
			}
		}
	}

	private async roleOf(name: string): Promise<Role> {
		if (isManager(name)) {
			return "manager";
		}

		return (await activeRoleOf(this.env.DB, name)) ?? "guest";
	}

	// --------------------------------------------------------------- sending

	private refuse(ws: WebSocket, code: RefusalCode): void {
		this.send(ws, { t: "error", code, message: REFUSALS[code] });
	}

	private send(socket: WebSocket, message: unknown): void {
		try {
			socket.send(JSON.stringify(message));
		} catch {
			// Already closing.
		}
	}

	private closeQuietly(socket: WebSocket, code: number, reason: string): void {
		try {
			socket.close(code, reason);
		} catch {
			// Already closed.
		}
	}
}

/** A `show` frame. Before anyone has set a show its settings are null, and a deck plays its own defaults. */
const showMessage = (show: Show | null) => ({
	t: "show",
	settings: show?.settings ?? null,
	by: show?.by ?? null,
	at: show?.at ?? null,
	seq: show?.seq ?? 0,
});
