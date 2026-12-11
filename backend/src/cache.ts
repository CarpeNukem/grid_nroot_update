import type { CatalogBody } from "./data/catalog.js";

/**
 * An edge cache in front of the expensive public reads.
 *
 * Written when decks polled `/v1/catalog` once a minute, so a busy data centre
 * saw the same request many times within a window. Decks now check on opening
 * and once an hour, spread over dozens of data centres, and this cache almost
 * never hits: in a week of production logs in December 2026, fewer than one
 * check in a hundred. What keeps a check cheap now is the stored catalogue
 * behind it (src/data/catalog.ts), one D1 row instead of a rebuild. This stays
 * in front because the hits it does get cost no database work at all.
 *
 * Every caller wants identical bytes — these reads are unauthenticated and vary
 * by nothing — so one computation can serve all of them. `Cache-Control` alone
 * does not achieve that: a Worker's response is not put in the CDN cache on its
 * own, so the cache is written and read here explicitly.
 *
 * What this does not do is make responses stale beyond the window below. The
 * entry expires on its own, so the stored catalogue's own rules about when it
 * is current are never stretched by more than that.
 */

/**
 * How long a computed catalogue may serve from the edge.
 *
 * Thirty seconds collapses a hundred decks in one colo from a hundred
 * computations a minute to two, which is the whole win; going to sixty would
 * save one more and double the delay on an edit. Cache entries are per colo and
 * `caches.default.delete` is local to one, so there is no purge-on-write that
 * would work here — the window is the only freshness guarantee.
 */
export const PUBLIC_READ_EDGE_TTL_SECONDS = 30;

/** A body that is ready to serve, however it was obtained. */
export interface TaggedBody extends CatalogBody {
	/** False when the edge did not have it. Reported in the request log. */
	readonly cached: boolean;
}

/**
 * The cache key.
 *
 * Path and origin only. Dropping the query string keeps a caller from filling
 * the cache with variants of a route that ignores it, and dropping the headers
 * is what makes the entry shared: `If-None-Match` differs between callers and
 * must never be part of the key, or every deck would cache its own 304.
 */
const cacheKeyFor = (request: Request): Request => {
	const url = new URL(request.url);

	return new Request(`${url.origin}${url.pathname}`, { method: "GET" });
};

/**
 * Serves a public read from the edge cache, fetching it only on a miss.
 *
 * The cached entry holds the JSON and its ETag and nothing else: the response
 * the caller receives is always constructed fresh, so it carries this request's
 * own id and the standard headers rather than a copy of someone else's.
 */
export async function cachedRead(
	request: Request,
	fetchBody: () => Promise<CatalogBody>,
): Promise<TaggedBody> {
	const cache = typeof caches === "undefined" ? undefined : caches.default;
	const key = cacheKeyFor(request);

	if (cache !== undefined) {
		const hit = await cache.match(key);
		const cachedTag = hit?.headers.get("etag");
		if (hit !== undefined && cachedTag !== null && cachedTag !== undefined) {
			return { serialized: await hit.text(), etag: cachedTag, cached: true };
		}
	}

	const { serialized, etag } = await fetchBody();

	if (cache !== undefined) {
		// The stored copy carries the edge lifetime, which is shorter than what
		// the caller is told; a client may hold its own copy for longer because
		// it revalidates with the tag anyway.
		const entry = new Response(serialized, {
			headers: new Headers({
				"content-type": "application/json; charset=utf-8",
				"cache-control": `public, max-age=${PUBLIC_READ_EDGE_TTL_SECONDS}`,
				etag,
			}),
		});

		// Awaited rather than deferred with waitUntil. The write only happens on a
		// miss — twice a minute per colo, by construction — so the microseconds
		// are irrelevant, and deferring it makes the write race anything that
		// looks at the cache immediately afterwards. A test suite does exactly
		// that, and found this.
		await cache.put(key, entry);
	}

	return { serialized, etag, cached: false };
}
