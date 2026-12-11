/**
 * The stored catalogue: the finished `/v1/catalog` bytes, kept in one D1 row.
 *
 * See migrations/0010_catalog_snapshot.sql for why it exists and how it is
 * kept honest. In short: triggers bump `revision` on every change to what the
 * catalogue shows, and a stored body is served only while it was built from
 * the current revision, by the deployed version, and before its `valid_until`.
 */

/** Bytes ready to serve, with the tag that goes with them. */
export interface CatalogBody {
	readonly serialized: string;
	readonly etag: string;
}

/** What one read of the stored row found. */
export interface StoredCatalog {
	/** The revision a body built now would be current for. */
	readonly revision: number;
	/** The stored body, when it can be served as it is. */
	readonly current?: CatalogBody;
}

interface SnapshotRow {
	readonly revision: number;
	readonly built_revision: number;
	readonly built_by: string;
	readonly valid_until: string;
	readonly body: string;
	readonly etag: string;
}

/**
 * Reads the stored catalogue, and says whether it can be served.
 *
 * One query either way. When it cannot be served, the revision it returns has
 * to be read before anything the rebuild reads: a write that lands during the
 * rebuild then moves the revision past it, and `storeCatalog` refuses to keep
 * a body that may already be out of date.
 */
export async function readStoredCatalog(
	db: D1Database,
	builtBy: string,
	now: string,
): Promise<StoredCatalog> {
	const row = await db
		.prepare(
			"SELECT revision, built_revision, built_by, valid_until, body, etag FROM catalog_snapshot WHERE id = 1",
		)
		.first<SnapshotRow>();

	if (row === null) {
		// The migration inserts the row, so this is a database someone emptied by
		// hand. Nothing can be stored without the row either; build every time.
		return { revision: 0 };
	}

	const current =
		row.built_revision === row.revision &&
		row.built_by === builtBy &&
		row.valid_until > now &&
		row.body.length > 0;

	return current
		? { revision: row.revision, current: { serialized: row.body, etag: row.etag } }
		: { revision: row.revision };
}

/**
 * Keeps a freshly built catalogue, unless the data moved while it was built.
 *
 * The `revision = ?` condition is what makes that safe without a lock: if a
 * write bumped the revision after `readStoredCatalog`, nothing is stored, and
 * the next check builds again from the newer rows.
 */
export async function storeCatalog(
	db: D1Database,
	entry: {
		readonly revision: number;
		readonly builtBy: string;
		readonly validUntil: string;
		readonly body: CatalogBody;
	},
): Promise<void> {
	await db
		.prepare(
			`UPDATE catalog_snapshot
			    SET built_revision = ?1, built_by = ?2, valid_until = ?3, body = ?4, etag = ?5
			  WHERE id = 1 AND revision = ?1`,
		)
		.bind(entry.revision, entry.builtBy, entry.validUntil, entry.body.serialized, entry.body.etag)
		.run();
}

/** The next UTC midnight after `instant`, when the arcade's daily boards roll over. */
export function nextUtcMidnight(instant: Date): string {
	return new Date(
		Date.UTC(instant.getUTCFullYear(), instant.getUTCMonth(), instant.getUTCDate() + 1),
	).toISOString();
}
