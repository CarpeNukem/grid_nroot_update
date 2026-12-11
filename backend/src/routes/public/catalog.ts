import { cachedRead } from "../../cache.js";
import { BOARD_DEPTH, listAllScores, toPublicBoards } from "../../data/arcade.js";
import {
	type CatalogBody,
	nextUtcMidnight,
	readStoredCatalog,
	type StoredCatalog,
	storeCatalog,
} from "../../data/catalog.js";
import { listPublishedMenuItems, toPublicMenuItem } from "../../data/menu.js";
import { listPublishedNewsPosts, nextScheduledPostAt, toPublicNewsPost } from "../../data/news.js";
import { listPublishedPages, toPublicPage } from "../../data/pages.js";
import { listPublishedProfiles, toPublicProfile } from "../../data/profiles.js";
import { SCHEMA_VERSION } from "../../data/schema.js";
import { conditionalReadResponse, etagFor } from "../../http.js";
import { logUnhandledError } from "../../observability/log.js";
import type { Env } from "../../types.js";
import type { Route } from "../router.js";
import { latestUpdatedAt } from "./shared.js";

/**
 * Everything the plugin needs in one request.
 *
 * The plugin refreshes on a slow timer, so one round trip that can answer 304
 * is cheaper than three that each might not. The per-collection routes remain
 * available for the admin site and for anything that wants a narrower read.
 *
 * The arcade's high-score boards ride along for the same reason, and have no
 * route of their own: a deck that shows them makes no request it was not
 * already making. The price is that a new score changes these bytes, so each
 * deck's next check is a full response rather than a 304 — the same number of
 * requests, a few more kilobytes, and only when a board actually moved.
 */

/**
 * A short digest of every media key currently referenced.
 *
 * Lets a client decide whether its downloaded-asset cache is still current
 * without diffing individual records. It changes only when a media key is
 * added, removed, or repointed — the keys are content-hashed, so a replaced
 * image is a new key.
 */
async function mediaRevisionFor(keys: readonly string[]): Promise<string> {
	const present = keys.filter((key) => key.length > 0).sort();
	if (present.length === 0) {
		return "none";
	}

	const digest = await crypto.subtle.digest(
		"SHA-256",
		new TextEncoder().encode(present.join("\n")),
	);
	const hex = [...new Uint8Array(digest)]
		.slice(0, 16)
		.map((byte) => byte.toString(16).padStart(2, "0"))
		.join("");

	return `sha256-${hex}`;
}

/** A built catalogue, and how long it stays right with no write to change it. */
interface BuiltCatalog {
	readonly body: CatalogBody;
	/** The earlier of UTC midnight and the next scheduled post going live. */
	readonly validUntil: string;
}

/**
 * Builds the catalogue from the tables: five queries, a hash, and the JSON.
 *
 * This is the expensive path — several milliseconds of CPU on its own, against
 * a ten-millisecond allowance — and it runs only when the stored copy is out of
 * date.
 */
async function buildCatalog(env: Env, requestId: string, instant: Date): Promise<BuiltCatalog> {
	const now = instant.toISOString();
	const [profileRows, menuRows, newsRows, pageRows, scoreRows, nextPostAt] = await Promise.all([
		listPublishedProfiles(env.DB),
		listPublishedMenuItems(env.DB),
		listPublishedNewsPosts(env.DB, now),
		listPublishedPages(env.DB),
		// The boards are a passenger in this response and must never be
		// what stops it. If their table cannot be read — a deploy that
		// ran ahead of its migration — the menu and the profiles still
		// go out, and the catalogue simply has no boards in it.
		listAllScores(env.DB).catch((error: unknown) => {
			logUnhandledError(requestId, "/v1/catalog (arcade boards)", error);

			return undefined;
		}),
		nextScheduledPostAt(env.DB, now),
	]);

	const mediaRevision = await mediaRevisionFor([
		...profileRows.map((row) => row.image_key),
		...menuRows.map((row) => row.image_key),
		...newsRows.map((row) => row.image_key),
	]);

	const serialized = JSON.stringify({
		schemaVersion: SCHEMA_VERSION,
		updatedAt: latestUpdatedAt([...profileRows, ...menuRows, ...newsRows, ...pageRows]),
		mediaRevision,
		profiles: profileRows.map((row) => toPublicProfile(row, env.PUBLIC_MEDIA_BASE_URL)),
		menu: menuRows.map((row) => toPublicMenuItem(row, env.PUBLIC_MEDIA_BASE_URL)),
		news: newsRows.map((row) => toPublicNewsPost(row, env.PUBLIC_MEDIA_BASE_URL)),
		pages: pageRows.map(toPublicPage),
		// Not part of `updatedAt` above: that says when the venue last
		// edited something, and a high score is not an edit.
		// The depth travels with the boards so a deck knows the bar a score
		// has to clear without a constant of its own to drift from this one.
		// Left out altogether when the boards could not be read, which a
		// deck takes to mean there is nowhere to post a score either.
		...(scoreRows === undefined
			? {}
			: { arcade: { depth: BOARD_DEPTH, boards: toPublicBoards(scoreRows, instant) } }),
	});

	// ISO strings in one format compare in time order.
	const midnight = nextUtcMidnight(instant);
	const validUntil = nextPostAt !== undefined && nextPostAt < midnight ? nextPostAt : midnight;

	return { body: { serialized, etag: await etagFor(serialized) }, validUntil };
}

/** Where this request's bytes came from, for the `x-cache` header and the request log. */
type CatalogSource = "HIT" | "STORED" | "MISS";

/**
 * The catalogue as stored, rebuilding and storing it only when it is out of date.
 *
 * The stored row is a convenience and never what stops a check: if it cannot
 * be read or written — a deploy that ran ahead of its migration — the
 * catalogue is built and served as it was before the row existed.
 */
async function storedOrBuilt(
	env: Env,
	requestId: string,
): Promise<{ readonly body: CatalogBody; readonly source: CatalogSource }> {
	const instant = new Date();
	const builtBy = env.CF_VERSION_METADATA?.id ?? "unversioned";

	let stored: StoredCatalog | undefined;
	try {
		stored = await readStoredCatalog(env.DB, builtBy, instant.toISOString());
	} catch (error) {
		logUnhandledError(requestId, "/v1/catalog (stored copy)", error);
	}

	if (stored?.current !== undefined) {
		return { body: stored.current, source: "STORED" };
	}

	const built = await buildCatalog(env, requestId, instant);

	if (stored !== undefined) {
		try {
			await storeCatalog(env.DB, {
				revision: stored.revision,
				builtBy,
				validUntil: built.validUntil,
				body: built.body,
			});
		} catch (error) {
			logUnhandledError(requestId, "/v1/catalog (storing)", error);
		}
	}

	return { body: built.body, source: "MISS" };
}

export const catalogRoute: Route = {
	method: "GET",
	pattern: "/v1/catalog",
	handler: async (request, { env, requestId }) => {
		// Three layers, cheapest first: the edge's copy, then the stored row, then
		// a rebuild from the tables. A conditional request is answered from
		// whichever layer had the bytes, so a 304 never costs a rebuild either.
		let fetched: CatalogSource = "MISS";
		const { serialized, etag, cached } = await cachedRead(request, async () => {
			const found = await storedOrBuilt(env, requestId);
			fetched = found.source;

			return found.body;
		});

		const response = conditionalReadResponse(request, serialized, etag, requestId);
		// Where the bytes came from is the one thing you cannot infer from the
		// outside, and it is exactly what you want to know when these layers are
		// what keep the CPU and the database bill down. The entry point copies it
		// into the request log.
		const source: CatalogSource = cached ? "HIT" : fetched;
		response.headers.set("x-cache", source);

		return response;
	},
};
