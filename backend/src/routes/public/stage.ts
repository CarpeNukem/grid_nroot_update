import { ApiError, badRequest, ErrorCode } from "../../security/errors.js";
import { enforceStageConnectLimit } from "../../security/ratelimit.js";
import { HALL_NAME, isCharacterName } from "../../stage/protocol.js";
import type { Route } from "../router.js";

/**
 * The way into the stage hall: `GET /v1/stage?name=Forename%20Surname%40World[&v=1]`
 * with a WebSocket upgrade. A deck at the venue connects once a visit, to be
 * sent the show and every change to it.
 *
 * The same shape as the ways into the pool and card halls: this is the only
 * Worker request a visit costs, it is metered on a limit of its own, and a
 * malformed attempt is turned away before it wakes the object. `v` is the
 * protocol the deck speaks; the hall speaks only its first so far, and says
 * which in `welcome`.
 */
export const stageConnectRoute: Route = {
	method: "GET",
	pattern: "/v1/stage",
	handler: async (request, { env }) => {
		if (request.headers.get("upgrade")?.toLowerCase() !== "websocket") {
			throw new ApiError(
				426,
				ErrorCode.UPGRADE_REQUIRED,
				"The stage hall is reached over a WebSocket.",
			);
		}

		if (!isCharacterName(new URL(request.url).searchParams.get("name"))) {
			throw badRequest("A character name and home world, as Forename Surname@World, are required.");
		}

		await enforceStageConnectLimit(request, env);

		return env.STAGE_HALL.getByName(HALL_NAME).fetch(request);
	},
};
