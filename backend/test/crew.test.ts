import { SELF } from "cloudflare:test";
import { beforeEach, describe, expect, it } from "vitest";
import { asAdmin, jsonHeaders, resetTables } from "./helpers.js";

/**
 * The crew list: who is staff and who is a DJ, kept by the managers in admin,
 * apart from the published profiles.
 *
 * Pinned here: only admin reads or writes it, and nothing public ever shows
 * it; a row is a character as the game names one, once, whatever the case it
 * was typed in; a new row counts at once and can be switched off without
 * being lost. What the stage hall does with it is in stage.test.ts.
 */

const BASE = "https://example.com/v1/admin/crew";

const post = (path: string, body: unknown): Promise<Response> =>
	SELF.fetch(`${BASE}${path}`, {
		method: "POST",
		headers: jsonHeaders(asAdmin()),
		body: JSON.stringify(body),
	});

const put = (path: string, body: unknown): Promise<Response> =>
	SELF.fetch(`${BASE}${path}`, {
		method: "PUT",
		headers: jsonHeaders(asAdmin()),
		body: JSON.stringify(body),
	});

const get = (path = ""): Promise<Response> => SELF.fetch(`${BASE}${path}`, { headers: asAdmin() });

interface CrewItem {
	id: string;
	character_name: string;
	role: string;
	note: string;
	published: number;
	updated_by: string;
}

const itemOf = async (response: Response): Promise<CrewItem> =>
	((await response.json()) as { item: CrewItem }).item;

const neonPulse = (overrides: Record<string, unknown> = {}) => ({
	id: "neon-pulse",
	characterName: "Neon Pulse@Raiden",
	role: "dj",
	...overrides,
});

beforeEach(resetTables);

describe("the crew list in admin", () => {
	it("is admin's alone", async () => {
		expect((await SELF.fetch(BASE)).status).toBe(401);
		expect(
			(
				await SELF.fetch(BASE, {
					method: "POST",
					headers: jsonHeaders(),
					body: JSON.stringify(neonPulse()),
				})
			).status,
		).toBe(401);
	});

	it("adds someone, counting at once", async () => {
		const response = await post("", neonPulse({ note: "Friday resident" }));

		expect(response.status).toBe(201);
		expect(await itemOf(response)).toMatchObject({
			id: "neon-pulse",
			character_name: "Neon Pulse@Raiden",
			role: "dj",
			note: "Friday resident",
			published: 1,
			updated_by: "editor@thegrid.test",
		});
	});

	it("writes the name the way the game does", async () => {
		const spaced = await post("", neonPulse({ characterName: "  Neon   Pulse @ Raiden " }));
		expect((await itemOf(spaced)).character_name).toBe("Neon Pulse@Raiden");

		const pasted = await post("", {
			id: "kai-jae",
			characterName: "Kai J’ae@Raiden",
			role: "staff",
		});
		expect((await itemOf(pasted)).character_name).toBe("Kai J'ae@Raiden");
	});

	it("refuses anything that is not a character as the game names one", async () => {
		for (const characterName of [
			"Neon Pulse",
			"neon pulse@raiden",
			"Neon@Raiden",
			"Neon Pulse@Raiden@Raiden",
			"Neon Pulse@",
			"",
		]) {
			const response = await post("", neonPulse({ characterName }));
			expect(response.status, characterName).toBe(400);
		}
	});

	it("knows only DJs and staff", async () => {
		// The managers are fixed in the deck and the relay, not kept here.
		for (const role of ["manager", "guest", "DJ", ""]) {
			expect((await post("", neonPulse({ role }))).status, role).toBe(400);
		}

		expect((await post("", neonPulse({ role: "staff" }))).status).toBe(201);
	});

	it("refuses fields it does not keep", async () => {
		const response = await post("", neonPulse({ published: 1 }));

		expect(response.status).toBe(400);
	});

	it("has each character once, whatever the case", async () => {
		await post("", neonPulse());
		const again = await post(
			"",
			neonPulse({ id: "neon-again", characterName: "NEON PULSE@Raiden" }),
		);

		expect(again.status).toBe(409);
		expect(await again.json()).toMatchObject({ error: { code: "ALREADY_EXISTS" } });
	});

	it("changes a role and keeps the switch as it was", async () => {
		await post("", neonPulse());
		await post("/neon-pulse/publish", { published: false });

		const updated = await put("/neon-pulse", { characterName: "Neon Pulse@Raiden", role: "staff" });

		expect(updated.status).toBe(200);
		expect(await itemOf(updated)).toMatchObject({ role: "staff", published: 0 });
	});

	it("switches someone off and on without losing them", async () => {
		await post("", neonPulse());

		expect(await itemOf(await post("/neon-pulse/publish", { published: false }))).toMatchObject({
			published: 0,
		});
		expect(await itemOf(await post("/neon-pulse/publish", { published: true }))).toMatchObject({
			published: 1,
		});
	});

	it("deletes someone", async () => {
		await post("", neonPulse());

		const removed = await SELF.fetch(`${BASE}/neon-pulse`, {
			method: "DELETE",
			headers: asAdmin(),
		});

		expect(removed.status).toBe(200);
		expect((await get("/neon-pulse")).status).toBe(404);
		expect(await (await get("/neon-pulse")).json()).toMatchObject({
			error: { code: "CREW_MEMBER_NOT_FOUND" },
		});
	});

	it("lists DJs and staff together for admin", async () => {
		await post("", neonPulse());
		await post("", { id: "bar-keep", characterName: "Bar Keep@Raiden", role: "staff" });

		const { items } = (await (await get()).json()) as { items: CrewItem[] };

		expect(items.map((item) => [item.character_name, item.role])).toEqual([
			["Neon Pulse@Raiden", "dj"],
			["Bar Keep@Raiden", "staff"],
		]);
	});

	it("never reaches the public catalogue", async () => {
		await post("", neonPulse());

		const catalog = await (await SELF.fetch("https://example.com/v1/catalog")).text();

		expect(catalog).not.toContain("Neon Pulse");
	});
});
