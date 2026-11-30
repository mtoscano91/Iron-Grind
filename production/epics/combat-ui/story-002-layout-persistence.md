# Story 002: Layout Persistence — Record Column, Load Step 5b, Save

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete
> **Layer**: Presentation (ServerLogic code)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: 4–6 h (set at `/story-readiness` 2026-11-30: migration + layout store + first-fill / validation step + two save paths + ghost snapshot + DB tests)

## Context

**GDD**: `design/quick-specs/action-bar-layout-save-2026-11-30.md` rules 1–3, 6; `design/gdd/character-persistence.md` CR-CP-2 (field 24), CR-CP-3 step 5b, CR-CP-10 step 7; `design/gdd/combat-ui.md` CR-CUI-15, EC-CUI-1, EC-CUI-2; `design/gdd/consumable-use-system.md` EC-10; `design/gdd/networking-ghost-character-state.md` CGS-3
**Requirement**: `TR-cui-007`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-006: Persistence Layer (PostgreSQL, Npgsql + Dapper); ADR-011 load/save split as used by Character Persistence
**ADR Decision Summary**: One nullable column on the existing character record (migration, no new table). Load writes happen in `ApplyLoadedRecord` on the tick thread; saves read in-memory state on the tick thread before the async write.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Server-only; Npgsql 8.0.9 / Dapper per technical-preferences.

**Control Manifest Rules (this layer)**:
- Required: persistence code in `IronGrind.ServerLogic`; DB tests filtered as the Database category (portable PG 16 — see memory `reference_portable_postgres`)
- Forbidden: load steps that `await` and touch game state; failing the load because of the bar

---

## Acceptance Criteria

- [x] Migration adds nullable `action_bar_layout` (41 bytes) to the character table; `CreateStub` leaves it NULL; existing rows load unchanged.
- [x] **First-fill** (column NULL): after inventory restore, S1… hold the unlocked class skills in unlock order, then each distinct bag potion item (non-null `ConsumableData`, RestoreHP / RestoreMP) in the next Empty slot, HP before MP, Small → Medium → Large; `BarIsExpanded = 0`; layout marked dirty.
- [x] **Validation** (column set): a Skill not in `GetClassSkills(classType)` → Empty; a Potion whose item is missing, has null `ConsumableData` or another EffectType → Empty; structural failures (story 001) → Empty / flag 0; a locked skill and a 0-stock potion are kept; each failure logs a warning; layout marked dirty when anything changed.
- [x] The step never fails the load (worst case: all Empty).
- [x] `SaveSession` and `SaveIrreversibleOutcome` write the in-memory layout (read with steps 2–6); after a save, reload returns the same layout.
- [x] The ghost pre-disconnect snapshot (CGS-3) carries the layout and the ghost write persists it.
- [x] A first-filled layout is written by the next save, so a later login never refills (AC-AB-11 server half).

---

## Implementation Notes

- Hold the layout in a small server-side per-character store (e.g. `IActionBarLayoutStore`) owned by Combat UI's server half; Character Persistence reads / writes it like the other owners in CR-CP-10.
- Tier order (S → M → L) comes from the item's tier in the Item Database; HP / MP from `ConsumableData.EffectType`.
- Use the story 001 codec for the column bytes.

---

## Performance

No per-tick cost. Load step 5b runs once per login on the tick thread: one 41-byte decode plus at most 8 lookups (class skill list, Item Database), or a first-fill pass over the bag — no allocation beyond the 8-slot layout, no `await`. Saves add one 41-byte nullable column to the existing `UPDATE` (no extra query or round trip); the ghost snapshot grows by 41 bytes per disconnected character.

---

## Out of Scope

- Story 003: receiving `SetActionBarLayout` and pushing `ActionBarLayout`.

---

## QA Test Cases

- **AC-1 Migration**: Given a DB with existing characters; When migrated; Then the column exists and is NULL; existing Character Persistence DB tests pass.
- **AC-2 First-fill**: Given a new L1 Warrior (1 unlocked skill) with HP Small ×5, MP Small ×3, HP Medium ×1 in the bag; When loaded; Then S1 = L1 skill, S2 = HP Small, S3 = HP Medium, S4 = MP Small, S5–S8 Empty, flag 0, dirty. Edge: no potions; 9+ unlocked skills (only 8 slots).
- **AC-3 Validation**: Given a saved layout with another class's skill (S2), a removed ItemID (S5), an Enhancement Scroll (S6), a locked skill (S7) and a 0-stock potion (S8); When loaded; Then S2, S5, S6 Empty, S7 and S8 kept, three warnings.
- **AC-4 Never fails**: Given a 41-byte column of 0xFF; When loaded; Then load succeeds, all slots Empty, flag 0.
- **AC-5 Save round trip**: Given a loaded layout changed in memory; When `SaveSession(CleanLogout)` then reload; Then the changed layout returns. Repeat via `SaveIrreversibleOutcome(LevelUp)`.
- **AC-6 Ghost**: Given a disconnect then TTL expiry; Then the persisted layout equals the pre-disconnect one.
- **AC-7 No refill**: Given a first-filled character saved, then S2 cleared and saved; When reloaded; Then S2 stays Empty.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/CombatUI/ActionBarLayout_Persistence_tests.cs` (Database category) — must exist and pass

**Status**: [x] Created and passing (38/38 incl. 8 Database, 2026-11-30)

---

## Dependencies

- Depends on: Story 001
- Unlocks: Story 003

---

## Completion Notes
**Completed**: 2026-11-30
**Criteria**: 7/7 passing (none deferred)
**Deviations** (advisory, accepted):
1. Potion tier order Small → Medium → Large uses `ConsumableData.EffectMagnitude` (the Item Database has no potion tier field; asset magnitudes 80 / 220 / 500 match the tier order).
2. The save `UPDATE` writes `COALESCE(@ActionBarLayout, action_bar_layout)`: a save carrying no layout keeps the stored one, so a service built without the layout store never wipes a bar to NULL (which would cause a refill).
3. CGS-3 lists the layout in the pre-disconnect snapshot; the ghost write reads it from the in-memory store at save time instead (only a connected client's `SetActionBarLayout` changes it, so it cannot change during the ghost period — same as inventory / XP in `TryBuildSnapshot`).
4. "Dirty" is structural: every save writes the whole record, layout included.
5. QA case AC-1 "existing Character Persistence DB tests pass" is not met: 107 older Unity Database tests fail on `fk_character_records_account` (migration 004) — pre-existing, logged as TD-120 (user decision: fix later).
**Test Evidence**: Integration — `tests/EditMode/CombatUI/ActionBarLayout_Persistence_tests.cs` (30 regular + 8 Explicit Database, all pass). Full EditMode (!Database): 9447/9447. Migration 005 applied to the dev DB 2026-11-30.
**Code Review**: Complete — `/code-review` 2026-11-30 CHANGES REQUIRED → fixed (failed reload drops the held layout; FirstFill / Validate split under 40 lines; composition warns when the real loader has no skill roster; ReleaseSession tick-thread remark; +12 tests). LP-CODE-REVIEW / QL-TEST-COVERAGE gates skipped (lean).
**Extra files**: `src/ServerLogic/ZoneServer/ZoneServerComposition.cs` (production wiring; exposes `ActionBarLayouts` for Story 003), `tests/EditMode/CharacterPersistence/CharacterPersistence_Contract_tests.cs` (field 24), `tools/db/README.md`, `docs/tech-debt-register.md` (TD-120).
