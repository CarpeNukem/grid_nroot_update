import { env, SELF } from "cloudflare:test";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { nextUtcMidnight, readStoredCatalog, storeCatalog } from "../src/data/catalog.js";
import {
	asAdmin,
	clearPublicReadCache,
	jsonHeaders,
	menuFixture,
	newsFixture,
	resetTables,
} from "./helpers.js";

/**
 * The stored catalogue behind `/v1/catalog`.
 *
 * Decks check once an hour from all over the world, so the thirty-second edge
 * cache almost never has the catalogue, and each check used to rebuild it from
 * five queries: most of the Worker's CPU. The stored copy makes a check one
 * row. These tests pin what makes it safe to serve: that every kind of change
 * retires it, that the two changes with no write behind them (midnight and a
 * scheduled post) retire it on time, and that a deploy or a write racing the
 * build never leaves an old copy in place.
 */

/** Distinct from the other suites' callers, to stay off the shared 60/min budget. */
const CALLER = { "cf-connecting-ip": "203.0.113.21" } as const;

/**
 * A catalogue check that cannot be answered by the edge.
 *
 * The edge's copy is dropped first, so what comes back shows what the stored
 * copy did: `STORED` when it was served, `MISS` when it had to be rebuilt.
 */
async function check(headers: Record<string, string> = {}): Promise<Response> {
	await clearPublicReadCache();

	return SELF.fetch("https://example.com/v1/catalog", { headers: { ...CALLER, ...headers } });
}

const admin = (path: string, body: unknown): Promise<Response> =>
	SELF.fetch(`https://example.com${path}`, {
		method: "POST",
		headers: jsonHeaders(asAdmin(CALLER)),
		body: JSON.stringify(body),
	});

async function publish(base: string, body: Record<string, unknown>): Promise<void> {
	await admin(base, body);
	await admin(`${base}/${body.id as string}/publish`, { published: true });
}

const storedRow = () =>
	env.DB.prepare(
		"SELECT revision, built_revision, built_by, valid_until FROM catalog_snapshot WHERE id = 1",
	).first<{ revision: number; built_revision: number; built_by: string; valid_until: string }>();

describe("stored catalogue", () => {
	beforeEach(resetTables);

	it("builds once, then serves the stored copy", async () => {
		const first = await check();
		expect(first.headers.get("x-cache")).toBe("MISS");

		const second = await check();
		expect(second.headers.get("x-cache")).toBe("STORED");
		expect(await second.text()).toBe(await first.text());
		expect(second.headers.get("etag")).toBe(first.headers.get("etag"));
	});

	it("answers a conditional check from the stored copy without a rebuild", async () => {
		const tag = (await check()).headers.get("etag") ?? "";

		const conditional = await check({ "if-none-match": tag });

		expect(conditional.status).toBe(304);
		expect(conditional.headers.get("x-cache")).toBe("STORED");
	});

	it("rebuilds after an edit in admin", async () => {
		await check();

		await publish("/v1/admin/menu", menuFixture({ id: "after-store", name: "After Store" }));

		const next = await check();
		expect(next.headers.get("x-cache")).toBe("MISS");
		expect(await next.text()).toContain("after-store");
	});

	it("rebuilds after a new high score", async () => {
		await check();

		await env.DB.prepare(
			"INSERT INTO arcade_scores (id, board, initials, score, created_at) VALUES (?, ?, ?, ?, ?)",
		)
			.bind("a".repeat(32), "firewall", "STORED", 4242, new Date().toISOString())
			.run();

		const next = await check();
		expect(next.headers.get("x-cache")).toBe("MISS");
		expect(await next.text()).toContain("4242");
	});

	it("rebuilds after a page changes", async () => {
		await check();

		await env.DB.prepare(
			"INSERT INTO pages (id, title, body, published, created_at, updated_at) VALUES ('snapshot-page', 'Snapshot', 'Text', 1, 'now', 'now')",
		).run();

		try {
			const next = await check();
			expect(next.headers.get("x-cache")).toBe("MISS");
			expect(await next.text()).toContain("snapshot-page");
		} finally {
			await env.DB.prepare("DELETE FROM pages WHERE id = 'snapshot-page'").run();
		}
	});

	it("lasts until UTC midnight when nothing is scheduled", async () => {
		const before = new Date();
		await check();

		const row = await storedRow();
		// A run that crosses midnight between the two lines may see either day.
		expect([nextUtcMidnight(before), nextUtcMidnight(new Date())]).toContain(row?.valid_until);
	});

	it("lasts only until a scheduled post goes live", async () => {
		// A minute ahead is before midnight unless the run is in its last minute,
		// so the expected expiry is whichever comes first.
		const goesLive = new Date(Date.now() + 60_000).toISOString();
		await publish("/v1/admin/news", newsFixture({ id: "scheduled", publishedAt: goesLive }));

		const built = await check();
		expect(await built.text()).not.toContain("scheduled");

		const midnight = nextUtcMidnight(new Date());
		expect((await storedRow())?.valid_until).toBe(goesLive < midnight ? goesLive : midnight);
	});

	it("rebuilds once its time is up", async () => {
		await check();
		await env.DB.prepare(
			"UPDATE catalog_snapshot SET valid_until = '2000-01-01T00:00:00.000Z' WHERE id = 1",
		).run();

		expect((await check()).headers.get("x-cache")).toBe("MISS");
	});

	it("never serves a copy another deployed version built", async () => {
		await check();
		await env.DB.prepare(
			"UPDATE catalog_snapshot SET built_by = 'an-older-deploy' WHERE id = 1",
		).run();

		expect((await check()).headers.get("x-cache")).toBe("MISS");
		expect((await storedRow())?.built_by).not.toBe("an-older-deploy");
	});

	it("keeps nothing when the data moved while it was being built", async () => {
		const now = new Date().toISOString();
		const read = await readStoredCatalog(env.DB, "this-version", now);

		// A write lands between the read and the store, as an admin edit could
		// during a rebuild.
		await admin("/v1/admin/menu", menuFixture({ id: "racing-write" }));

		await storeCatalog(env.DB, {
			revision: read.revision,
			builtBy: "this-version",
			validUntil: "2999-01-01T00:00:00.000Z",
			body: { serialized: "{}", etag: '"stale"' },
		});

		const row = await storedRow();
		expect(row?.revision).toBeGreaterThan(read.revision);
		expect(row?.built_revision).not.toBe(row?.revision);
		expect((await readStoredCatalog(env.DB, "this-version", now)).current).toBeUndefined();
	});

	describe("without the stored row", () => {
		afterEach(async () => {
			await env.DB.prepare("INSERT OR IGNORE INTO catalog_snapshot (id) VALUES (1)").run();
		});

		it("still serves the catalogue, rebuilt every time", async () => {
			await env.DB.prepare("DELETE FROM catalog_snapshot").run();

			const first = await check();
			const second = await check();

			expect(first.status).toBe(200);
			expect(second.status).toBe(200);
			expect(second.headers.get("x-cache")).toBe("MISS");
		});
	});
});
