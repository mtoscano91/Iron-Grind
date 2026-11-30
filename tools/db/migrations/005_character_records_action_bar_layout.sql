-- 005_character_records_action_bar_layout.sql
-- Field 24 of character-persistence.md CR-CP-2: the action bar layout (Combat UI Story 002; quick spec
-- design/quick-specs/action-bar-layout-save-2026-11-30.md rule 1). Applied by hand (tools/db/README.md).
-- Not re-runnable: plain ADD COLUMN, fails if the column exists.
--
-- action_bar_layout is the 41-byte body of ActionBarLayoutBodyCodec: 8 x { kind byte, id uint32 LE } then
-- one flag byte (the bar-expanded flag). NULL = no saved layout, the only case in which the server first-fills
-- the bar at load (CreateStub leaves it NULL). The save UPDATE writes COALESCE(@value, action_bar_layout), so a
-- save that carries no layout never wipes a stored one.
--
-- The CHECK keeps a bad length out of the column; the load step still validates the content of every slot.

ALTER TABLE character_records
    ADD COLUMN action_bar_layout BYTEA NULL;

ALTER TABLE character_records
    ADD CONSTRAINT ck_character_records_action_bar_layout_len
    CHECK (action_bar_layout IS NULL OR octet_length(action_bar_layout) = 41);
