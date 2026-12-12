/**
 * The stage hall's wire protocol: what a deck and the hall say about the
 * venue's stage show, over one WebSocket.
 *
 * A DJ or a manager sets the show in their deck's Stage Control, and every
 * deck at the venue plays it. What travels is the settings alone, once per
 * change: the program, the beams, the lasers, the colours, whether the rig is
 * hung. Each deck plays the show itself, from the music it hears, so no beat,
 * frame or light level ever passes through the hall. That keeps it to a few
 * dozen incoming messages a night, with the object asleep in between.
 *
 * The hall does not know what any setting means, save one ({@link keepHung}).
 * It checks the shape (a flat object of short names and plain values, under a
 * size), keeps the latest and passes it on. Each deck clamps every value to
 * its own ranges, and keeps its own limits (at most three flashes a second,
 * never a dark stage) whatever arrives.
 *
 * Who may set the show: the managers below, and anyone switched on in the
 * crew list as a DJ. The hall trusts the character name a deck connects with,
 * as the pool and card halls do. A modified deck could claim a DJ's name, and
 * all it could then do is change the lights, which every deck keeps within
 * its limits and a manager can set back.
 *
 * Every frame is a JSON object with a `t` field naming it.
 *
 * Deck to hall:
 *  - `set` `{settings}`: the whole show, replacing the last. A DJ's or a
 *    manager's deck only, and only after a change has settled: a deck sends
 *    the value a slider ends on, not every step of the drag.
 *  - `sync`: the show again, as a `show` frame.
 *  - the text `ping`, answered `pong` without waking the hall.
 *
 * Hall to deck:
 *  - `welcome` `{v, name, role, show, crew?}`: on connecting. `show` is null
 *    until someone has set one; a deck then plays its own defaults. `crew`
 *    goes to a manager's deck only: everyone switched on in the crew list,
 *    for its guest log.
 *  - `show` `{settings, by, at, seq}`: the show, to every deck, the sender's
 *    included, whenever it changes. `by` is the character who set it, for a
 *    deck to show; `seq` counts changes, so a deck can tell an old one. A
 *    `sync` before anyone has set a show is answered with null settings, `by`
 *    and `at`, and `seq` 0. A `set` that changes nothing is answered to its
 *    sender alone.
 *  - `role` `{role, crew?}`: the crew list changed in admin and with it this
 *    deck's role, or, for a manager's deck, the list.
 *  - `error` `{code, message}`: a refusal, one of {@link REFUSALS}.
 */

import type { CrewRole } from "../data/validation.js";

export { isCharacterName } from "../pool/protocol.js";

/** Bumped when a change would confuse a deck built against the previous one. The deck reads it in `welcome`. */
export const PROTOCOL_VERSION = 1;

/** The one stage hall every deck at the venue shares. */
export const HALL_NAME = "venue";

/** Sockets the hall holds at once: every deck at the venue, with room to spare. */
export const MAX_SOCKETS = 200;

/** The longest frame the hall reads. */
export const MAX_MESSAGE_CHARS = 4096;

/** The longest show, as JSON. Stage Control's settings are a few hundred characters. */
export const MAX_SETTINGS_CHARS = 2048;

/** Settings in one show. */
export const MAX_SETTINGS_KEYS = 64;

/**
 * Messages one socket may send in {@link MESSAGE_WINDOW_MS}. A DJ changing
 * the show sends one a change, after it settles, so this is a ceiling a set
 * never meets. Past it the socket is closed: each `set` is a storage write,
 * and writes are what the free plan has least of.
 */
export const MESSAGES_PER_WINDOW = 20;
export const MESSAGE_WINDOW_MS = 10_000;

/**
 * The venue's managers. The same three the deck has (VenueRoster in
 * AttendanceTracker.cs); change both together. They are kept here rather
 * than in the crew list because the deck needs them without the relay, for
 * the guest log and the managers' commands.
 */
export const MANAGERS: readonly string[] = [
	"Carpe Nukem@Raiden",
	"Rhas J'ae@Raiden",
	"Sketch Nine@Raiden",
];

/** What a deck is at the venue, as far as the stage goes. */
export type Role = "manager" | CrewRole | "guest";

/** Whether a deck of this role may set the show. */
export const drives = (role: Role): boolean => role === "manager" || role === "dj";

export const isManager = (name: string): boolean =>
	MANAGERS.some((manager) => manager.toLowerCase() === name.toLowerCase());

/** One stage setting's value: a number, a switch, or a short name such as a program's. */
export type Setting = number | boolean | string;

export type Settings = Readonly<Record<string, Setting>>;

const SETTING_NAME = /^[A-Za-z][A-Za-z0-9]{0,31}$/;
const SETTING_TEXT = /^[A-Za-z0-9 _.-]{0,32}$/;

/**
 * The settings in a `set`, or nothing when they are not a show the hall
 * passes on: a flat object of at most {@link MAX_SETTINGS_KEYS} settings,
 * each named in letters and digits, each a finite number, a switch, or a
 * short plain name, the whole under {@link MAX_SETTINGS_CHARS}.
 */
export function parseSettings(value: unknown): Settings | undefined {
	if (typeof value !== "object" || value === null || Array.isArray(value)) {
		return undefined;
	}

	const entries = Object.entries(value);
	if (entries.length > MAX_SETTINGS_KEYS) {
		return undefined;
	}

	for (const [name, setting] of entries) {
		if (!SETTING_NAME.test(name)) {
			return undefined;
		}

		const fits =
			typeof setting === "boolean" ||
			(typeof setting === "number" && Number.isFinite(setting)) ||
			(typeof setting === "string" && SETTING_TEXT.test(setting));
		if (!fits) {
			return undefined;
		}
	}

	return JSON.stringify(value).length <= MAX_SETTINGS_CHARS ? (value as Settings) : undefined;
}

/**
 * A setting every deck since 2.1.0 writes, and none before it: how the hall
 * tells them apart (StageShowHost.CaptureSettings in the deck).
 */
const SINCE_2_1_0 = "wallOff";

/**
 * The show a `set` leaves, with the stage kept up when only an old deck's
 * loading screen says otherwise.
 *
 * Before 2.1.0 a deck sent its own rig's state as the show's `hung`, and a
 * loading screen takes a deck's rig down. So a DJ on one of the dev builds
 * handed out on 2026-12-10 and 2026-12-11 took the stage down at every deck
 * each time they came into the house (seen on 2026-12-11 and again on
 * 2026-12-12). Nothing tells that from their LIGHTS DOWN, so from such a deck
 * neither counts while the stage is up: a deck since 2.1.0 can take it down.
 *
 * What the old deck does not know keeps its value, so when that was its only
 * change the show is the same one, and goes back to that deck alone.
 */
export function keepHung(asked: Settings, current: Settings | undefined): Settings {
	if (asked.hung !== false || current?.hung !== true || SINCE_2_1_0 in asked) {
		return asked;
	}

	return parseSettings({ ...current, ...asked, hung: true }) ?? { ...asked, hung: true };
}

/** Why the hall would not do what a deck asked. */
export const REFUSALS = {
	"bad-message": "The hall could not read that message.",
	"unknown-message": "The hall does not know that message.",
	"not-allowed": "Only the venue's managers and DJs set the stage.",
	"bad-settings": "Those are not stage settings the hall passes on.",
} as const;

export type RefusalCode = keyof typeof REFUSALS;
