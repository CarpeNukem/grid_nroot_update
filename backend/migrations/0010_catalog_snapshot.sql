-- 0010_catalog_snapshot: the finished catalogue, built once per change.
--
-- Every deck checks /v1/catalog on opening and once an hour, from wherever in
-- the world its player is. The edge cache in front of it lasts thirty seconds
-- in one data centre, so it almost never sees the same request twice, and each
-- check used to rebuild the catalogue from five queries: most of the Worker's
-- CPU time and most of the rows D1 reads. This table keeps the built bytes so
-- a check is one row.
--
-- One row, id 1. `revision` counts changes to anything the catalogue shows and
-- is bumped by the triggers below, so no write path can forget to; the stored
-- body is current only while `built_revision` equals it. Two things change the
-- catalogue with no write at all, so `valid_until` carries the earlier of
-- them: UTC midnight, when the arcade's daily boards roll over, and the next
-- scheduled news post going live. `built_by` is the deployed Worker version
-- that built it, because a deploy can change what the catalogue looks like
-- without touching a row.
CREATE TABLE catalog_snapshot (
	id INTEGER PRIMARY KEY NOT NULL CHECK (id = 1),
	revision INTEGER NOT NULL DEFAULT 1,
	built_revision INTEGER NOT NULL DEFAULT 0,
	built_by TEXT NOT NULL DEFAULT '',
	valid_until TEXT NOT NULL DEFAULT '',
	body TEXT NOT NULL DEFAULT '',
	etag TEXT NOT NULL DEFAULT ''
);

INSERT INTO catalog_snapshot (id) VALUES (1);

-- One trigger per table and kind of write. SQLite has no statement-level
-- triggers, so a write that touches several rows (a board's trim) bumps the
-- revision several times; only whether it moved matters.
CREATE TRIGGER catalog_profiles_insert AFTER INSERT ON profiles
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_profiles_update AFTER UPDATE ON profiles
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_profiles_delete AFTER DELETE ON profiles
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;

CREATE TRIGGER catalog_menu_items_insert AFTER INSERT ON menu_items
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_menu_items_update AFTER UPDATE ON menu_items
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_menu_items_delete AFTER DELETE ON menu_items
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;

CREATE TRIGGER catalog_news_posts_insert AFTER INSERT ON news_posts
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_news_posts_update AFTER UPDATE ON news_posts
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_news_posts_delete AFTER DELETE ON news_posts
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;

CREATE TRIGGER catalog_pages_insert AFTER INSERT ON pages
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_pages_update AFTER UPDATE ON pages
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_pages_delete AFTER DELETE ON pages
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;

CREATE TRIGGER catalog_arcade_scores_insert AFTER INSERT ON arcade_scores
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_arcade_scores_update AFTER UPDATE ON arcade_scores
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
CREATE TRIGGER catalog_arcade_scores_delete AFTER DELETE ON arcade_scores
BEGIN
	UPDATE catalog_snapshot SET revision = revision + 1 WHERE id = 1;
END;
