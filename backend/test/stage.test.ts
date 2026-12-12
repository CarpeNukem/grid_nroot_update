import { env, runInDurableObject, SELF } from "cloudflare:test";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import {
	HALL_NAME,
	MANAGERS,
	MAX_MESSAGE_CHARS,
	MAX_SETTINGS_KEYS,
	MESSAGES_PER_WINDOW,
} from "../src/stage/protocol.js";
import { asAdmin, jsonHeaders, resetTables } from "./helpers.js";

/**
 * The stage hall: one hibernating Durable Object keeping the stage show that
 * every deck at the venue plays.
 *
 * Pinned here: the hall carries settings, not a show. A DJ on the crew list or
 * a manager sets them, and every deck connected is sent them, the setter's
 * included; anyone else is refused. A deck connecting later is welcomed with
 * the show as it stands. Who is who comes from the crew list, and a change in
 * admin reaches decks already connected. And the hall protects its budget: a
 * socket that floods, sends oversized or binary frames is closed, and a show
 * that is not a flat object of plain settings is refused.
 */

type Message = Record<string, unknown> & { t: string };

const hall = () => env.STAGE_HALL.getByName(HALL_NAME);

const MANAGER = MANAGERS[0] as string;
const DJ = "Neon Pulse@Raiden";
const STAFF = "Bar Keep@Raiden";
const GUEST = "Just Visiting@Raiden";

/** A caller of its own for each connection: the connect limit counts per address. */
let callers = 0;
const newCaller = (): string => {
	callers += 1;
	return `198.51.${Math.floor(callers / 250)}.${(callers % 250) + 1}`;
};

/** A deck's end of a socket: everything it was sent, in order, and a way to wait for the next of a kind. */
class Deck {
	readonly inbox: Message[] = [];
	closed: { code: number; reason: string } | undefined;
	private wake: (() => void) | undefined;

	constructor(readonly ws: WebSocket) {
		ws.addEventListener("message", (event) => {
			const data = event.data as string;
			this.inbox.push(data === "pong" ? { t: "pong" } : (JSON.parse(data) as Message));
			this.wake?.();
		});
		ws.addEventListener("close", (event) => {
			this.closed = { code: event.code, reason: event.reason };
			this.wake?.();
		});
	}

	send(message: unknown): void {
		this.ws.send(typeof message === "string" ? message : JSON.stringify(message));
	}

	/** The next message of type `t`, taking it and anything before it out of the inbox. */
	async next(t: string, timeoutMs = 2000): Promise<Message> {
		const deadline = Date.now() + timeoutMs;
		for (;;) {
			const index = this.inbox.findIndex((message) => message.t === t);
			if (index >= 0) {
				return this.inbox.splice(0, index + 1)[index] as Message;
			}

			const left = deadline - Date.now();
			if (left <= 0) {
				throw new Error(`No "${t}" message; got ${JSON.stringify(this.inbox.map((m) => m.t))}`);
			}

			await new Promise<void>((resolve) => {
				this.wake = resolve;
				setTimeout(resolve, left);
			});
		}
	}

	async waitClosed(timeoutMs = 2000): Promise<{ code: number; reason: string }> {
		const deadline = Date.now() + timeoutMs;
		while (this.closed === undefined && Date.now() < deadline) {
			await new Promise<void>((resolve) => {
				this.wake = resolve;
				setTimeout(resolve, deadline - Date.now());
			});
		}

		if (this.closed === undefined) {
			throw new Error("The socket stayed open.");
		}

		return this.closed;
	}

	/** Lets anything in flight arrive, for asserting that something did not. */
	async settle(ms = 150): Promise<void> {
		await new Promise((resolve) => setTimeout(resolve, ms));
	}
}

const open: Deck[] = [];

async function connect(name: string): Promise<{ deck: Deck; welcome: Message }> {
	const query = new URLSearchParams({ name, v: "1" });
	const response = await SELF.fetch(`https://example.com/v1/stage?${query}`, {
		headers: { upgrade: "websocket", "cf-connecting-ip": newCaller() },
	});
	expect(response.status).toBe(101);
	const ws = response.webSocket;
	if (ws === null) {
		throw new Error("No WebSocket in the response.");
	}

	ws.accept();
	const deck = new Deck(ws);
	open.push(deck);
	return { deck, welcome: await deck.next("welcome") };
}

const admin = (method: string, path: string, body?: unknown): Promise<Response> =>
	SELF.fetch(`https://example.com/v1/admin/crew${path}`, {
		method,
		headers: jsonHeaders(asAdmin()),
		...(body === undefined ? {} : { body: JSON.stringify(body) }),
	});

const addCrew = async (characterName: string, role: "dj" | "staff"): Promise<string> => {
	const id = characterName.toLowerCase().replace(/[^a-z0-9]+/g, "-");
	const response = await admin("POST", "", { id, characterName, role });
	expect(response.status).toBe(201);
	return id;
};

const show = { program: "Sweep", speed: 1.2, chase: true, laserBeams: 6, haze: false };

beforeEach(async () => {
	await resetTables();
	await runInDurableObject(hall(), async (_instance, state) => {
		for (const socket of state.getWebSockets()) {
			socket.close(1000, "Test reset.");
		}
		state.storage.sql.exec("DELETE FROM stage_show");
	});
});

afterEach(async () => {
	for (const deck of open.splice(0)) {
		try {
			deck.ws.close(1000, "Test done.");
		} catch {
			// Already closed by the hall.
		}
	}
});

describe("connecting to the stage hall", () => {
	it("asks for a WebSocket", async () => {
		const response = await SELF.fetch(
			`https://example.com/v1/stage?name=${encodeURIComponent(GUEST)}`,
			{
				headers: { "cf-connecting-ip": newCaller() },
			},
		);
		const body = (await response.json()) as { error: { code: string } };

		expect(response.status).toBe(426);
		expect(body.error.code).toBe("UPGRADE_REQUIRED");
	});

	it("takes characters only, turned away before waking the hall", async () => {
		for (const query of ["", "name=", "name=ABC", "name=a%20b", "name=Neon%20Pulse"]) {
			const response = await SELF.fetch(`https://example.com/v1/stage?${query}`, {
				headers: { upgrade: "websocket", "cf-connecting-ip": newCaller() },
			});

			expect(response.status, query).toBe(400);
		}
	});

	it("welcomes a guest with its role and no show yet", async () => {
		const { welcome } = await connect(GUEST);

		expect(welcome).toEqual({ t: "welcome", v: 1, name: GUEST, role: "guest", show: null });
	});

	it("knows the crew list's DJs and staff", async () => {
		await addCrew(DJ, "dj");
		await addCrew(STAFF, "staff");

		expect((await connect(DJ)).welcome.role).toBe("dj");
		expect((await connect(STAFF)).welcome.role).toBe("staff");
	});

	it("gives a manager's deck the crew list, and nobody else's", async () => {
		await addCrew(DJ, "dj");
		await addCrew(STAFF, "staff");

		const { welcome } = await connect(MANAGER);
		expect(welcome.role).toBe("manager");
		expect(welcome.crew).toEqual([
			{ name: STAFF, role: "staff" },
			{ name: DJ, role: "dj" },
		]);

		expect((await connect(DJ)).welcome.crew).toBeUndefined();
		expect((await connect(STAFF)).welcome.crew).toBeUndefined();
	});

	it("does not count someone switched off", async () => {
		const id = await addCrew(DJ, "dj");
		await admin("POST", `/${id}/publish`, { published: false });

		expect((await connect(DJ)).welcome.role).toBe("guest");
	});

	it("answers a text ping without waking the hall", async () => {
		const { deck } = await connect(GUEST);
		deck.send("ping");

		expect(await deck.next("pong")).toEqual({ t: "pong" });
	});
});

describe("setting the show", () => {
	it("sends a DJ's show to every deck, the DJ's included", async () => {
		await addCrew(DJ, "dj");
		const { deck: dj } = await connect(DJ);
		const { deck: guest } = await connect(GUEST);

		dj.send({ t: "set", settings: show });

		for (const deck of [dj, guest]) {
			expect(await deck.next("show")).toMatchObject({ t: "show", settings: show, by: DJ, seq: 1 });
		}
	});

	it("lets a manager set it too", async () => {
		const { deck } = await connect(MANAGER);
		deck.send({ t: "set", settings: show });

		expect(await deck.next("show")).toMatchObject({ settings: show, by: MANAGER, seq: 1 });
	});

	it("refuses guests and staff, and changes nothing", async () => {
		await addCrew(STAFF, "staff");
		for (const name of [GUEST, STAFF]) {
			const { deck } = await connect(name);
			deck.send({ t: "set", settings: show });

			expect(await deck.next("error")).toMatchObject({ code: "not-allowed" });
		}

		expect((await connect(GUEST)).welcome.show).toBeNull();
	});

	it("welcomes a deck that arrives later with the show as it stands", async () => {
		const { deck: manager } = await connect(MANAGER);
		manager.send({ t: "set", settings: show });
		await manager.next("show");

		const { welcome } = await connect(GUEST);

		expect(welcome.show).toMatchObject({ settings: show, by: MANAGER, seq: 1 });
	});

	it("keeps the show when every deck has gone", async () => {
		const { deck } = await connect(MANAGER);
		deck.send({ t: "set", settings: show });
		await deck.next("show");
		deck.ws.close(1000, "Gone.");

		const stored = await runInDurableObject(
			hall(),
			(_instance, state) =>
				state.storage.sql.exec<{ n: number }>("SELECT COUNT(*) AS n FROM stage_show").one().n,
		);

		expect(stored).toBe(1);
		expect((await connect(GUEST)).welcome.show).toMatchObject({ settings: show });
	});

	it("counts each change, and answers the same show again to its sender alone", async () => {
		const { deck: manager } = await connect(MANAGER);
		const { deck: guest } = await connect(GUEST);

		manager.send({ t: "set", settings: show });
		await manager.next("show");
		await guest.next("show");

		manager.send({ t: "set", settings: { ...show, speed: 2 } });
		expect(await manager.next("show")).toMatchObject({ seq: 2 });
		expect(await guest.next("show")).toMatchObject({ seq: 2, settings: { speed: 2 } });

		manager.send({ t: "set", settings: { ...show, speed: 2 } });
		expect(await manager.next("show")).toMatchObject({ seq: 2 });
		await guest.settle();
		expect(guest.inbox.filter((message) => message.t === "show")).toEqual([]);
	});

	it("keeps the stage up when a deck from before 2.1.0 says it is down", async () => {
		// 2026-12-12: a DJ on a dev build came into the house; its loading screen took the stage down at every deck.
		const standing = { hung: true, program: "Fan", speed: 1, wall: true, wallOff: "" };
		const { deck: manager } = await connect(MANAGER);
		manager.send({ t: "set", settings: standing });
		const set = await manager.next("show");

		await addCrew(DJ, "dj");
		const { deck: dj, welcome } = await connect(DJ);
		expect(welcome.show).toMatchObject({ settings: standing });

		// Down, and nothing else: the show is the same one, and goes back to that deck alone.
		dj.send({ t: "set", settings: { hung: false, program: "Fan", speed: 1 } });
		expect(await dj.next("show")).toEqual(set);
		await manager.settle();
		expect(manager.inbox.filter((message) => message.t === "show")).toEqual([]);

		// Down with a change of theirs: the change goes out, the stage stays up, and what their deck doesn't know stays.
		dj.send({ t: "set", settings: { hung: false, program: "Circles", speed: 1 } });
		expect(await manager.next("show")).toMatchObject({
			by: DJ,
			settings: { ...standing, program: "Circles" },
		});
	});

	it("takes the stage down for a deck since 2.1.0, and lets an old deck put it up", async () => {
		await addCrew(DJ, "dj");
		const { deck: dj } = await connect(DJ);
		dj.send({ t: "set", settings: { hung: true, program: "Fan", wallOff: "" } });
		await dj.next("show");

		dj.send({ t: "set", settings: { hung: false, program: "Fan", wallOff: "" } });
		expect((await dj.next("show")).settings).toMatchObject({ hung: false });

		dj.send({ t: "set", settings: { hung: true, program: "Fan" } });
		expect((await dj.next("show")).settings).toEqual({ hung: true, program: "Fan" });
	});

	it("refuses anything but a flat object of plain settings", async () => {
		const { deck } = await connect(MANAGER);
		const tooMany = Object.fromEntries(
			Array.from({ length: MAX_SETTINGS_KEYS + 1 }, (_, index) => [`s${index}`, index]),
		);

		for (const settings of [
			null,
			"Sweep",
			[1, 2],
			{ nested: { speed: 1 } },
			{ list: [1, 2] },
			{ "bad key": 1 },
			{ _hidden: 1 },
			{ program: "<script>" },
			{ program: "x".repeat(33) },
			tooMany,
		]) {
			deck.send({ t: "set", settings });
			expect(await deck.next("error"), JSON.stringify(settings)).toMatchObject({
				code: "bad-settings",
			});
		}

		expect((await connect(GUEST)).welcome.show).toBeNull();
	});

	it("sends the show again on sync, and an empty one before anyone has set it", async () => {
		const { deck } = await connect(GUEST);
		deck.send({ t: "sync" });

		expect(await deck.next("show")).toEqual({
			t: "show",
			settings: null,
			by: null,
			at: null,
			seq: 0,
		});
	});

	it("refuses what it cannot read or does not know", async () => {
		const { deck } = await connect(GUEST);

		deck.send("not json");
		expect(await deck.next("error")).toMatchObject({ code: "bad-message" });

		deck.send({ t: "dance" });
		expect(await deck.next("error")).toMatchObject({ code: "unknown-message" });
	});
});

describe("the crew list changing in admin", () => {
	it("tells a connected deck it has become a DJ, and lets it set the show", async () => {
		const { deck, welcome } = await connect(DJ);
		expect(welcome.role).toBe("guest");

		await addCrew(DJ, "dj");
		expect(await deck.next("role")).toEqual({ t: "role", role: "dj" });

		deck.send({ t: "set", settings: show });
		expect(await deck.next("show")).toMatchObject({ by: DJ });
	});

	it("takes the show away from a DJ switched off", async () => {
		const id = await addCrew(DJ, "dj");
		const { deck } = await connect(DJ);

		await admin("POST", `/${id}/publish`, { published: false });
		expect(await deck.next("role")).toEqual({ t: "role", role: "guest" });

		deck.send({ t: "set", settings: show });
		expect(await deck.next("error")).toMatchObject({ code: "not-allowed" });
	});

	it("sends a manager's deck the new list", async () => {
		const { deck } = await connect(MANAGER);

		await addCrew(DJ, "dj");

		expect(await deck.next("role")).toEqual({
			t: "role",
			role: "manager",
			crew: [{ name: DJ, role: "dj" }],
		});
	});

	it("leaves a deck whose role did not change alone", async () => {
		const { deck } = await connect(GUEST);

		await addCrew(DJ, "dj");
		await deck.settle();

		expect(deck.inbox).toEqual([]);
	});
});

describe("the hall's budget", () => {
	it("closes a socket that floods", async () => {
		const { deck } = await connect(GUEST);
		for (let sent = 0; sent <= MESSAGES_PER_WINDOW; sent += 1) {
			deck.send({ t: "sync" });
		}

		expect((await deck.waitClosed()).code).toBe(1008);
	});

	it("closes a socket that sends an oversized frame", async () => {
		const { deck } = await connect(GUEST);
		deck.send("x".repeat(MAX_MESSAGE_CHARS + 1));

		expect((await deck.waitClosed()).code).toBe(1009);
	});

	it("closes a socket that sends binary", async () => {
		const { deck } = await connect(GUEST);
		deck.ws.send(new Uint8Array([1, 2, 3]));

		expect((await deck.waitClosed()).code).toBe(1003);
	});
});

describe("wrangler configuration for the stage hall", () => {
	const config = env.TEST_WRANGLER_CONFIG as unknown as {
		durable_objects?: { bindings: { name: string; class_name: string }[] };
		migrations?: { tag: string; new_sqlite_classes?: string[] }[];
		ratelimits?: { name: string }[];
		env?: Record<
			string,
			{
				durable_objects?: { bindings: { name: string; class_name: string }[] };
				ratelimits?: { name: string }[];
			}
		>;
	};

	it("binds the hall and its connection limit in development and production", () => {
		const binding = { name: "STAGE_HALL", class_name: "StageHall" };
		expect(config.durable_objects?.bindings).toContainEqual(binding);
		expect(config.env?.production?.durable_objects?.bindings).toContainEqual(binding);

		const limiter = expect.objectContaining({ name: "STAGE_CONNECT_LIMITER" });
		expect(config.ratelimits).toContainEqual(limiter);
		expect(config.env?.production?.ratelimits).toContainEqual(limiter);
	});

	it("creates it as a SQLite-backed class in a migration of its own, after the card hall's", () => {
		const tags = config.migrations?.map((migration) => migration.tag);
		expect(tags?.slice(0, 3)).toEqual(["pool-hall-v1", "card-hall-v1", "stage-hall-v1"]);
		expect(config.migrations?.[2]?.new_sqlite_classes).toEqual(["StageHall"]);
	});
});
