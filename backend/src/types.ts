import type { CardHall } from "./cards/hall.js";
import type { PoolHall } from "./pool/hall.js";
import type { StageHall } from "./stage/hall.js";

/**
 * Bindings and configuration available to the Worker.
 *
 * Values declared in wrangler.jsonc are always present. The Access settings
 * are optional here because they arrive as secrets (`.dev.vars` locally,
 * `wrangler secret put` when deployed) and are absent until admin routes are
 * configured — `requireAdmin` refuses to authenticate anyone when they are.
 */
export interface Env {
	readonly DB: D1Database;
	readonly MEDIA: R2Bucket;

	readonly ENVIRONMENT: string;
	readonly SCHEMA_VERSION: string;
	readonly PUBLIC_MEDIA_BASE_URL: string;
	readonly ADMIN_ALLOWED_ORIGIN: string;

	/** Where short links live, e.g. `https://grid.nroot.io/s`. Codes are appended to it. */
	readonly SHORT_LINK_BASE_URL: string;

	/**
	 * The only hostname on which the admin page and admin API are served.
	 *
	 * Optional in the type because development does not set it, but deployed it
	 * must match the hostname Cloudflare Access protects. Unset in production
	 * denies admin everywhere — see `isAdminHostname`.
	 */
	readonly ADMIN_HOSTNAME?: string;

	readonly CF_ACCESS_AUD?: string;
	readonly CF_ACCESS_TEAM_DOMAIN?: string;
	readonly ADMIN_ALLOWED_EMAILS?: string;

	/**
	 * A Discord bot token, used only to re-sign Discord attachment addresses
	 * behind short links (see `src/data/discord.ts`). A secret. Without it a
	 * short link to a Discord file works until the copied signature runs out,
	 * about a day.
	 */
	readonly DISCORD_BOT_TOKEN?: string;

	/**
	 * Public-read throttle. Optional because local development and the test
	 * pool do not always provide one; production always does.
	 */
	readonly PUBLIC_READ_LIMITER?: RateLimit;

	/** Arcade score submissions, the one anonymous write. Optional for the same reason. */
	readonly ARCADE_SUBMIT_LIMITER?: RateLimit;

	/** The venue's pool hall: one Durable Object holding the lobby and every table. */
	readonly POOL_HALL: DurableObjectNamespace<PoolHall>;

	/** WebSocket connections to the pool hall. Optional for the same reason as the others. */
	readonly POOL_CONNECT_LIMITER?: RateLimit;

	/** The venue's card hall: one Durable Object holding the card lobby and every card table, and dealing at them. */
	readonly CARD_HALL: DurableObjectNamespace<CardHall>;

	/** WebSocket connections to the card hall. Optional for the same reason as the others. */
	readonly CARD_CONNECT_LIMITER?: RateLimit;

	/** The venue's stage hall: one Durable Object keeping the stage show every deck at the venue plays. */
	readonly STAGE_HALL: DurableObjectNamespace<StageHall>;

	/** WebSocket connections to the stage hall. Optional for the same reason as the others. */
	readonly STAGE_CONNECT_LIMITER?: RateLimit;

	/**
	 * Which deployed version is running. The stored catalogue records the
	 * version that built it, so a deploy that changes the catalogue's shape is
	 * never answered with bytes the previous version made. Optional because the
	 * test pool may not provide it; without it every build counts as one version.
	 */
	readonly CF_VERSION_METADATA?: WorkerVersionMetadata;
}

/** Per-request state threaded through route handlers. */
export interface RequestContext {
	readonly env: Env;
	readonly requestId: string;
	/** Matched `:param` values from the route pattern. */
	readonly params: Readonly<Record<string, string>>;
	/**
	 * CORS headers appropriate to this path — wildcard for public reads, exact
	 * origin for admin. Resolved once in the entry point so a handler cannot
	 * accidentally answer an admin request with the public policy.
	 */
	readonly cors: Readonly<Record<string, string>>;
}
