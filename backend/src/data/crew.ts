import { ApiError, ErrorCode } from "../security/errors.js";
import type { CrewInput, CrewRole } from "./validation.js";

/**
 * The crew list: who works the venue, kept by the managers in admin (see
 * migrations/0009_crew.sql).
 *
 * Never public. Only the admin routes and the stage hall read it, and the
 * hall tells a deck no more than its own role, or, to a manager's deck, the
 * list for its guest log. Every query is parameterised and every column list
 * written out, as for the other collections.
 */

/** A crew list row as admin reads it. */
export interface CrewRow {
	readonly id: string;
	readonly character_name: string;
	readonly role: CrewRole;
	readonly note: string;
	/** 1 while the row counts, 0 once switched off. */
	readonly published: number;
	readonly created_at: string;
	readonly updated_at: string;
	readonly updated_by: string;
}

/** Someone on the crew who counts, as the stage hall hands them to a manager's deck. */
export interface CrewMember {
	readonly name: string;
	readonly role: CrewRole;
}

const COLUMNS = "id, character_name, role, note, published, created_at, updated_at, updated_by";

const ORDER = "ORDER BY role ASC, character_name COLLATE NOCASE ASC, id ASC";

/** Admin listing, rows switched off included. */
export async function listAllCrew(db: D1Database): Promise<CrewRow[]> {
	const { results } = await db.prepare(`SELECT ${COLUMNS} FROM crew ${ORDER}`).all<CrewRow>();
	return results;
}

export async function getCrewMember(db: D1Database, id: string): Promise<CrewRow | undefined> {
	const row = await db
		.prepare(`SELECT ${COLUMNS} FROM crew WHERE id = ?`)
		.bind(id)
		.first<CrewRow>();

	return row ?? undefined;
}

/**
 * Adds or replaces a row.
 *
 * A character is on the list once: a second row for the same name, whatever
 * its case, is refused with the row that already has it, rather than left for
 * the unique index to turn into a server error. A new row starts on; an edit
 * leaves the switch and `created_at` as they were.
 */
export async function upsertCrewMember(
	db: D1Database,
	input: CrewInput,
	now: string,
	editor: string,
): Promise<void> {
	const clash = await db
		.prepare("SELECT id FROM crew WHERE character_name = ? COLLATE NOCASE AND id <> ?")
		.bind(input.characterName, input.id)
		.first<{ id: string }>();
	if (clash !== null) {
		throw new ApiError(
			409,
			ErrorCode.ALREADY_EXISTS,
			`${input.characterName} is already on the crew list, as ${clash.id}.`,
			{ field: "characterName" },
		);
	}

	await db
		.prepare(
			`INSERT INTO crew (id, character_name, role, note, created_at, updated_at, updated_by)
			VALUES (?, ?, ?, ?, ?, ?, ?)
			ON CONFLICT(id) DO UPDATE SET
				character_name = excluded.character_name,
				role = excluded.role,
				note = excluded.note,
				updated_at = excluded.updated_at,
				updated_by = excluded.updated_by`,
		)
		.bind(input.id, input.characterName, input.role, input.note, now, now, editor)
		.run();
}

export async function deleteCrewMember(db: D1Database, id: string): Promise<boolean> {
	const result = await db.prepare("DELETE FROM crew WHERE id = ?").bind(id).run();
	return (result.meta.changes ?? 0) > 0;
}

/** Switches a row on or off. Admin's publish route, which is what it is for the other collections. */
export async function setCrewMemberOn(
	db: D1Database,
	id: string,
	on: boolean,
	now: string,
	editor: string,
): Promise<boolean> {
	const result = await db
		.prepare("UPDATE crew SET published = ?, updated_at = ?, updated_by = ? WHERE id = ?")
		.bind(on ? 1 : 0, now, editor, id)
		.run();

	return (result.meta.changes ?? 0) > 0;
}

/** The role a character has, if they are on the list and switched on. */
export async function activeRoleOf(db: D1Database, name: string): Promise<CrewRole | undefined> {
	const row = await db
		.prepare("SELECT role FROM crew WHERE character_name = ? COLLATE NOCASE AND published = 1")
		.bind(name)
		.first<{ role: CrewRole }>();

	return row?.role;
}

/** Everyone who counts, for a manager's guest log and for working out each deck's role at once. */
export async function listActiveCrew(db: D1Database): Promise<CrewMember[]> {
	const { results } = await db
		.prepare(
			"SELECT character_name AS name, role FROM crew WHERE published = 1 ORDER BY character_name COLLATE NOCASE",
		)
		.all<CrewMember>();

	return results;
}
