-- 0009_crew: who works the venue, kept by the managers in admin.
--
-- One row per character, as the game names it: "Forename Surname@World".
-- `role` is what they do there:
--   'dj'    may change the stage show that every deck at the venue plays,
--           alongside the managers, who are fixed in the deck and the relay
--           (src/stage/protocol.ts);
--   'staff' works the venue: the managers' guest log never counts them as
--           guests.
-- A DJ is crew as well, so the guest log does not count a DJ either.
--
-- This list is never public. No catalogue field and no public route reads it.
-- The stage hall reads it to tell each deck its own role, and sends the whole
-- list only to a manager's deck, for its guest log. So it is separate from the
-- published profiles: someone can play a set or work the bar without a
-- resident profile on the Services screens.
--
-- `published` is the on switch, as for the other collections, so someone can
-- be stood down without losing their row. Unlike them a row starts on: the
-- list is never shown to anyone, so switching a new row on would expose
-- nothing, and a manager adding someone means them to count from then.
CREATE TABLE crew (
	id TEXT PRIMARY KEY NOT NULL,
	character_name TEXT NOT NULL,
	role TEXT NOT NULL CHECK (role IN ('dj', 'staff')),
	note TEXT NOT NULL DEFAULT '',
	published INTEGER NOT NULL DEFAULT 1 CHECK (published IN (0, 1)),
	created_at TEXT NOT NULL,
	updated_at TEXT NOT NULL,
	updated_by TEXT NOT NULL DEFAULT ''
);

-- One row per character, whatever the case it was typed in. Also the stage
-- hall's lookup when a deck connects.
CREATE UNIQUE INDEX crew_character ON crew (character_name COLLATE NOCASE);
