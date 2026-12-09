# Story 013: Combat UI End-to-End Checks (TD-127)

> **Epic**: Client State Mirror
> **Status**: Ready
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

- [ ] **Extrapolating tick clock**: `SessionTickClock` (`src/Client/Composition/SessionTickClock.cs`) takes the session and an `IClientSessionClock`. `CurrentTick` = the last server tick + `floor((now − anchorTime) × NgoSharedSettings.TICK_RATE)`, where the anchor (tick, time) is reset whenever `ClientZoneSession.LastServerTick` changes. Extrapolation is capped at `MAX_EXTRAPOLATION_TICKS` ahead of the last server tick (a named constant with its rationale in a comment; e.g. one heartbeat interval). `CurrentTick` never goes backwards between reads while the session stays in one entry: a new server tick below the value already returned holds the returned value until the server catches up. When `LastServerTick` resets to 0 (session left `Entered`), the clock resets too. `ClientComposition` passes its clock in; no per-frame allocation.
- [ ] **Clock tests** (`tests/EditMode/ClientStateMirror/SessionTickClock_tests.cs`): advances 20 ticks per second with no envelope; re-anchors on a new server tick; cap holds at `MAX_EXTRAPOLATION_TICKS`; never decreases when the server tick lands below the extrapolated value; reset on session end; 0 before entry. Deterministic fake clock.

**Manual run** (the story 012 scene `Assets/Scenes/DevHarness/ClientBootstrap.unity`):

- [ ] **AC-CUI-3 / AC-AB-11**: on a new character's first entry, the bar fills with the server's default layout; frame-stepped (Pause + Step) from entry, no frame shows an empty bar after the first filled one; screenshot of the first filled frame.
- [ ] **AC-CUI-6 / AC-CUI-18 / AC-AB-17**: bind a skill to a slot; then (1) Leave and enter again, (2) exit Play and Play again, (3) log out and in. The changed slot is the same after each. *(The client has no zone-to-zone transfer; GDD AC-CUI-6 asks for leave and re-enter.)*
- [ ] **AC-CUI-8 (arc smoothness, on Rush)**: with the character at level 20, cast Rush (Self, 400 ticks = 20 s). The arc starts at once, shrinks every rendered frame (frame-stepped: the fraction changes between consecutive frames, no run of identical frames longer than one server tick), and empties within one tick of the server expiry (zone log tick vs. visual). The real Stab check stays deferred (below).
- [ ] **AC-CUI-9**: cast Rush, exit Play during its cooldown, Play again; the arc resumes from `SkillCooldownSnapshot` with the remaining time and empties at the server expiry (within one tick).
- [ ] **Potion use** (moved from story 012): with `current_hp` below max and an HP potion in the bag, an HP potion tap sends `UseItemRequest` (zone log); stock −1 and HP rise on the bar's views.
- [ ] **Deferred rows recorded**: real Warrior Stab accepted on a mob (AC-CUI-8 as written) and AC-CUI-21 (locked → ready by gaining a level from a kill) are recorded in the evidence doc as deferred until client movement; device rows AC-AB-02 and AC-CUI-17 as deferred to TD-122 / TD-124.
- [ ] **TD-127** updated: narrowed to the deferred rows (Stab on a mob, AC-CUI-21, the device rows), plus any row that failed.

---

## Implementation Notes

- A row that fails is fixed in its owning story (or logged as a bug), not patched in the evidence doc.
- **Database setup** (dev character logged out; portable PostgreSQL; `character_records`, `tools/db/migrations/001_create_character_records.sql`):
  - Level 20 for Rush: `UPDATE character_records SET level = 20 WHERE …` (the dev character). The server loads stored stats (`max_hp` etc.) as they are and uses `level` for skill unlocks, so HP / MP stay at their level-1 values; acceptable for UI checks. Keep `experience` ≥ 0 (load validation `IsInRange`).
  - Potion check: `current_hp` below `max_hp`; if the bag has no HP potion, add one to `inventory_slots` (`{"item_id": N, "count": C, "enhancement_level": 0}`).
  - AC-CUI-3 needs a new character: a new dev username in `ZoneEntryHarnessConfig` (or `-zeUser`).
  - Record every SQL statement used in the evidence doc.
- The clock is read by the presenter (`_wiring.Clock.CurrentTick`) and by the tap pipeline; extrapolation must not make a tap predict a cooldown far ahead of the server — the cap bounds it.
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
- **AC-CUI-9**: Setup: cast Rush, exit Play mid-cooldown, Play again. Pass: arc resumes with the remaining time and matches the server's expiry.
- **Potion use**: Setup: `current_hp` lowered in the database, HP potion in the bag. Verify: tap the potion slot. Pass: `UseItemRequest` in the zone log; stock −1; HP rises.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ClientStateMirror/SessionTickClock_tests.cs` + `production/qa/evidence/client-state-mirror-013-evidence.md` (screenshots, SQL used, sign-off)

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 012 (Complete 2026-12-09)
- Unlocks: None (narrows TD-127 to the rows that need client movement or a device)
