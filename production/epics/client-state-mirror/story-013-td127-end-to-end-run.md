# Story 013: Combat UI End-to-End Checks (TD-127)

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-09)
> **Layer**: Presentation
> **Type**: Integration (readiness 2026-12-09: a Client clock change + unit tests, then the manual run; was UI)
> **Manifest Version**: 2026-11-27
> **Estimate**: M (~5–8 h: extrapolating tick clock + tests ~2–3 h, database setup, manual runs, evidence doc) — set at `/story-readiness` 2026-12-09

## Context

**GDD**: `design/gdd/combat-ui.md` ACs, `design/ux/action-bar.md` ACs (the rows listed in TD-127)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008 (combat UI framework), ADR-012 (Client composition)
**ADR Decision Summary**: The action bar's logic is unit / harness tested; these checks confirm it with real server data. ADR-008 Decision 1: the presenter interpolates the arc between ticks; `IClientTickClock` "advances at `NgoSharedSettings.TICK_RATE`".

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Editor Game view (Pause + Step for frame checks); device-only rows stay with TD-122 / TD-124. The clock change is plain C#.

**Control Manifest Rules (this layer)**:
- Required: evidence doc with screenshots and sign-off
- Required: constructor injection, no singletons; Client code references no `ServerLogic`

*Readiness 2026-12-09 (user decisions):*
- **Split**: the client cannot move yet (no mob in melee range, no XP or damage source), so the rows that need a fight (real Warrior Stab accepted on a mob, AC-CUI-21 level-up by a kill) are deferred and stay open in TD-127 until client movement lands. The other rows run now, with the dev character prepared in the database.
- **Clock first**: story 012's `SessionTickClock` returns `ClientZoneSession.LastServerTick`, which moves only when a server envelope arrives, and the presenter's interpolation is capped at one tick (`ActionBarRenderRules`, `MAX_TICK_ALPHA`). An idle zone would make the arc freeze and jump — AC-CUI-8's fail condition ("arc updates at 20Hz (visible stepping)"). This story makes the clock advance locally first.

---

## Acceptance Criteria

**Code (automated):**

- [x] **Extrapolating tick clock**: `SessionTickClock` (`src/Client/Composition/SessionTickClock.cs`) takes the session and an `IClientSessionClock`. `CurrentTick` = the last server tick + `floor((now − anchorTime) × NgoSharedSettings.TICK_RATE)`, where the anchor (tick, time) is taken when a read first sees a new `ClientZoneSession.LastServerTick`. Extrapolation is capped at `MAX_EXTRAPOLATION_TICKS` = 600 (30 s, Unity Transport's default disconnect timeout: the server sends nothing to an idle client on a timer, so the cap must outlast idle silence; code review 2026-12-09). It returns 0 and forgets its anchor whenever the session is not `AwaitingEntry` or `Entered` (reconnecting, ended, …). While connected it never goes backwards: a server tick below the value already returned holds that value until the server catches up; a server tick more than the cap below the anchor is a new timeline (restarted zone) and resets the clock. `ClientComposition` passes its clock in; no per-frame allocation.
- [x] **Clock tests** (`tests/EditMode/ClientStateMirror/SessionTickClock_tests.cs`): advances 20 ticks per second with no envelope; re-anchors on a new server tick (not on a repeat; at the read, not the arrival); cap boundary and resume after the cap; never decreases, and the hold releases exactly when the server catches up; 0 before entry, while reconnecting, after the session ends and while awaiting a new entry; a new entry starts from its own tick; a new timeline far below resets without a read in between; wraparound; plus a composition test that the tick clock moves with the composition's injected clock. Deterministic fake clock.

**Manual run** (the story 012 scene `Assets/Scenes/DevHarness/ClientBootstrap.unity`):

- [x] **AC-CUI-3 / AC-AB-11**: on a new character's first entry, the bar fills with the server's default layout; frame-stepped (Pause + Step) from entry, no frame shows an empty bar after the first filled one; screenshot of the first filled frame.
- [x] **AC-CUI-6 / AC-CUI-18 / AC-AB-17**: bind a skill to a slot; then (1) Leave and enter again, (2) exit Play and Play again, (3) log out and in. The changed slot is the same after each. *(The client has no zone-to-zone transfer; GDD AC-CUI-6 asks for leave and re-enter.)*
- [x] **AC-CUI-8 (arc smoothness, on Rush)**: with the character at level 20, cast Rush (Self, 400 ticks = 20 s). The arc starts at once, shrinks every rendered frame (frame-stepped: the fraction changes between consecutive frames, no run of identical frames longer than one server tick), and empties within one tick of the server expiry (zone log tick vs. visual). The real Stab check stays deferred (below).
- [x] **AC-CUI-9** (code review 2026-12-09, user decision: via a drop): cast Rush, then press the harness's editor-only **Drop connection** button during its cooldown (the session stops the transport and reconnects with its token; the server keeps the slot and its cooldowns). On re-entry the slot first shows Ready, then the arc resumes from `SkillCooldownSnapshot` with the remaining time and empties at the server expiry (within one tick). *(A Leave or exit Play releases the slot and its cooldowns — they are not saved, skill-system.md EC-SK-13 — so that path cannot restore them.)*
- [x] **Drop button**: `ClientBootstrapDevHarness` shows "Drop connection" only while `Entered`; it logs `[ClientBootstrap] … dropping the connection (token reconnect)` and the zone log shows a reconnect to the same entity, not a new admission.
- [x] **Potion use** (moved from story 012): with `current_hp` below max and an HP potion in the bag, an HP potion tap sends `UseItemRequest` (zone log); stock −1 and HP rise on the bar's views.
- [x] **Deferred rows recorded**: real Warrior Stab accepted on a mob (AC-CUI-8 as written) and AC-CUI-21 (locked → ready by gaining a level from a kill) are recorded in the evidence doc as deferred until client movement; device rows AC-AB-02 and AC-CUI-17 as deferred to TD-122 / TD-124.
- [x] **TD-127** updated: narrowed to the deferred rows (Stab on a mob, AC-CUI-21, the device rows), plus any row that failed.

---

## Implementation Notes

- A row that fails is fixed in its owning story (or logged as a bug), not patched in the evidence doc.
- **Database setup** (portable PostgreSQL; `character_records`, migrations `001_create_character_records.sql` and `005_character_records_action_bar_layout.sql` must both be applied). **The dev character must be logged out** (exit Play and wait for the zone log's session end) before any `UPDATE`: the server saves the record on logout and would overwrite it. Identify the row by name: `WHERE lower(character_name) = lower('<dev character>')`.
  - Level 20 for Rush: `UPDATE character_records SET level = 20 WHERE lower(character_name) = lower('<dev character>');`. The server loads stored stats (`max_hp` etc.) as they are and uses `level` for skill unlocks, so HP / MP stay at their level-1 values; acceptable for UI checks; check `current_mp` covers Rush's MP cost (`Assets/data/Skills/SkillDatabase.asset`). Keep `experience` ≥ 0 (load validation `IsInRange`).
  - Potion check: `UPDATE character_records SET current_hp = max_hp / 2 WHERE …;`. HP Potion Small is item id 29 (`Assets/data/items/consumables/ItemID(29)_HPPotionSmall.asset`). `inventory_slots` is a JSON array of 20 entries (`null` for empty) whose column default is `'[]'`; check it first with `SELECT inventory_slots FROM character_records WHERE …;`. If no slot holds item 29, write the whole array, e.g. for an empty bag: `UPDATE character_records SET inventory_slots = '[{"item_id": 29, "count": 5, "enhancement_level": 0}, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null]'::jsonb WHERE …;` (for a bag with items, set one `null` entry with `jsonb_set(inventory_slots, '{<index>}', '{"item_id": 29, "count": 5, "enhancement_level": 0}')`).
  - AC-CUI-3 needs a character that has never entered a zone: a new dev username and character name in `ZoneEntryHarnessConfig` (or `-zeUser` / `-zeCharacter`); the harness registers it and enters in the same Play, so the first entry is the first fill. Afterwards `SELECT octet_length(action_bar_layout) …` = 41 shows the server stored it.
  - Persistence evidence (AC-CUI-6 / 18): after each step, `SELECT octet_length(action_bar_layout) FROM character_records WHERE …;` = 41.
  - Record every SQL statement used in the evidence doc.
- The clock is read by the presenter (`_wiring.Clock.CurrentTick`) and by the tap pipeline. The client tick lags the server by about the one-way latency plus a frame, so a predicted cooldown ends slightly before the server's; a tap right at the end can draw an `OnCooldown` rejection, which the next `SkillCooldownUpdate` corrects (code review 2026-12-09, accepted).
- **Performance**: no impact expected: the clock does a few arithmetic operations per read, no allocation.

---

## Out of Scope

- iOS build rows (TD-122, TD-124).
- Real Warrior Stab on a mob and AC-CUI-21 (need client movement; stay in TD-127).
- Dev server tools (XP grant, damage, mob placement).
- Client movement.

---

## QA Test Cases

- **Clock**: EditMode, fake `IClientSessionClock` and a session driven to `Entered` with envelopes at chosen ticks (pattern: `ClientComposition_tests.cs`).
- **AC-CUI-3 / AC-AB-11**: Setup: new character, first entry, Editor paused at Play start. Verify: step frames until the bar fills. Pass: server default layout; no empty frame after the first filled one (screenshot).
- **AC-CUI-6 / 18 / AC-AB-17**: Setup: bind a skill to a slot. Verify: Leave + enter; exit Play + Play; log out + in. Pass: layout identical after all three.
- **AC-CUI-8 (Rush)**: Setup: level-20 Warrior. Verify: cast Rush; step several frames mid-cooldown; note the zone log expiry tick. Pass: arc fraction changes every frame; empties within one tick of the expiry.
- **AC-CUI-9**: Setup: cast Rush; press Drop connection mid-cooldown. Verify: the reconnect in the zone log (same entity id); the slot after re-entry. Pass: Ready first, then the arc resumes with the remaining time and matches the server's expiry.
- **Potion use**: Setup: `current_hp` lowered in the database, HP potion in the bag. Verify: tap the potion slot. Pass: `UseItemRequest` in the zone log; stock −1; HP rises.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ClientStateMirror/SessionTickClock_tests.cs` + `production/qa/evidence/client-state-mirror-013-evidence.md` (screenshots, SQL used, sign-off)

**Status**: [x] Created: `SessionTickClock_tests.cs` (19) and `production/qa/evidence/client-state-mirror-013-evidence.md`

---

## Dependencies

- Depends on: Story 012 (Complete 2026-12-09)
- Unlocks: None (narrows TD-127 to the rows that need client movement or a device)

---

## Completion Notes

**Completed**: 2026-12-09
**Criteria**: 10/10 passing (AC-CUI-9 on the GDD's pass / fail conditions; deferred by design and recorded: real Stab on a mob, AC-CUI-21, AC-AB-02, AC-CUI-17 — they stay in TD-127)
**Deviations** (advisory):
- AC-CUI-9 "first shows Ready" (story wording): `SkillCooldownSnapshot` is applied in the entry frame, so no Ready frame is visible; the GDD's fail conditions are not met. While reconnecting, the skill slots show **Locked** (`ClientSkillStateMirror.OnZoneExit` clears unlocks; CR-CUI-20 does not cover reconnecting): user decision, logged as TD-131 and Combat UI OQ-CUI-8.
- A drop takes 10–15 s to recover because the zone frees a session only after its heartbeat timeout: TD-132.
**Out-of-scope changes** (manual-run findings, user approved 2026-12-09):
- `src/Client/Session/ClientZoneSession.cs`, `ClientZoneSessionConfig.cs`: a refused token reconnect is retried with the same token (`ReconnectLoginAttempts` 5, `ReconnectRetryBaseDelaySeconds` 1, doubling: 1 + 2 + 4 + 8 = 15 s, outlasting the server's 10 s heartbeat timeout). Tests: `tests/EditMode/Client/ClientZoneSession_tests.cs` (+9, one rewritten), `tests/EditMode/ClientStateMirror/ClientMessageDispatcher_tests.cs` (one test set to a single attempt).
- Dev harness (editor-only): `src/DevHarness/ClientBootstrap/ClientBootstrapRunLog.cs` (Console evidence lines) and `ClientBootstrapDevHarness.cs` ("Pause On First Snapshot", entity id on `entered`).
**Test Evidence**: Integration: `tests/EditMode/ClientStateMirror/SessionTickClock_tests.cs` (19) + `ClientComposition_tests.cs` tick-clock test; EditMode suite green in the Test Runner (user, 2026-12-09); manual run in `production/qa/evidence/client-state-mirror-013-evidence.md` (screenshot `devharness-013-2a.png`).
**Code Review**: Complete (`/code-review` 2026-12-09 on the clock; the reconnect retry and harness logging were reviewed inline during the run, not by a separate `/code-review`)
