import {
	deleteCrewMember,
	getCrewMember,
	listAllCrew,
	setCrewMemberOn,
	upsertCrewMember,
} from "../../data/crew.js";
import {
	deleteMenuItem,
	getMenuItem,
	listAllMenuItems,
	setMenuItemPublished,
	upsertMenuItem,
} from "../../data/menu.js";
import {
	deleteNewsPost,
	getNewsPost,
	listAllNewsPosts,
	setNewsPostPublished,
	upsertNewsPost,
} from "../../data/news.js";
import {
	deletePage,
	getPage,
	listAllPages,
	setPagePublished,
	upsertPage,
} from "../../data/pages.js";
import {
	deleteProfile,
	getProfile,
	listAllProfiles,
	setProfilePublished,
	upsertProfile,
} from "../../data/profiles.js";
import {
	parseCrewInput,
	parseMenuItemInput,
	parseNewsPostInput,
	parsePageInput,
	parseProfileInput,
} from "../../data/validation.js";
import { ErrorCode } from "../../security/errors.js";
import { HALL_NAME as STAGE_HALL_NAME } from "../../stage/protocol.js";
import type { Route } from "../router.js";
import { adminRoutesFor } from "./resource.js";

/**
 * Admin routes for the editable collections.
 *
 * Every route here is behind `requireAdmin`. Adding a collection means adding a
 * config, not writing another copy of the CRUD plumbing.
 */
export const adminRoutes: readonly Route[] = [
	...adminRoutesFor({
		segment: "profiles",
		label: "profile",
		notFoundCode: ErrorCode.PROFILE_NOT_FOUND,
		parse: parseProfileInput,
		list: listAllProfiles,
		get: getProfile,
		upsert: upsertProfile,
		remove: deleteProfile,
		setPublished: setProfilePublished,
	}),
	...adminRoutesFor({
		segment: "menu",
		label: "menu item",
		notFoundCode: ErrorCode.MENU_ITEM_NOT_FOUND,
		parse: parseMenuItemInput,
		list: listAllMenuItems,
		get: getMenuItem,
		upsert: upsertMenuItem,
		remove: deleteMenuItem,
		setPublished: setMenuItemPublished,
	}),
	...adminRoutesFor({
		segment: "pages",
		label: "page",
		notFoundCode: ErrorCode.PAGE_NOT_FOUND,
		parse: parsePageInput,
		list: listAllPages,
		get: getPage,
		upsert: upsertPage,
		remove: deletePage,
		setPublished: setPagePublished,
	}),
	...adminRoutesFor({
		segment: "news",
		label: "news post",
		notFoundCode: ErrorCode.NEWS_POST_NOT_FOUND,
		parse: parseNewsPostInput,
		list: listAllNewsPosts,
		get: getNewsPost,
		upsert: upsertNewsPost,
		remove: deleteNewsPost,
		setPublished: setNewsPostPublished,
	}),
	// The crew list: who is staff and who is a DJ, apart from the published
	// profiles. Never public; the stage hall is told of every change, so a
	// deck already connected learns its new role without reconnecting.
	...adminRoutesFor({
		segment: "crew",
		label: "crew member",
		notFoundCode: ErrorCode.CREW_MEMBER_NOT_FOUND,
		parse: parseCrewInput,
		list: listAllCrew,
		get: getCrewMember,
		upsert: upsertCrewMember,
		remove: deleteCrewMember,
		setPublished: setCrewMemberOn,
		afterChange: (env) => env.STAGE_HALL.getByName(STAGE_HALL_NAME).rosterChanged(),
	}),
];
