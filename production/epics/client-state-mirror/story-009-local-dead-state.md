# Story 009: Local Dead State (OQ-DO-3)

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: S

## Context

**GDD**: `design/gdd/death-and-respawn.md`; `design/ux/death-overlay.md` Gap B / OQ-DO-3, respawn timeline, AC-DO-03; `design/ux/action-bar.md` (dead toggle tap, AC-AB-12)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

> `death-overlay.md` Gap B: "one client-side death state, set by `DeathStateEntered` or by the snapshot's `isInDeadState`, and cleared by `RespawnConfirmed` *at T + 0.7 s for input* (as distinct from *at T for the panel*). The HUD and combat UI read it."
>
> Respawn timeline: "T = `RespawnConfirmed` … **T + 0.7 s** — The pulse ends → **touch input returns**."

**ADR Governing Implementation**: ADR-012 (one shared client state behind a Foundation view)
**ADR Decision Summary**: One client-side "local player is dead" state, read by every presenter through `ILocalDeathStateView`.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: No engine API. Time comes from the injected `IClientSessionClock` (monotonic seconds); no `Time` in the logic.

**Control Manifest Rules (this layer)**:
- Required: one shared instance (HUD, combat UI, potion use, bag button, joystick, auto-run, target selection all read it)
- Forbidden: per-screen copies of the dead flag

---

## Design

New `src/Client/Mirrors/ClientDeathStateMirror.cs`: implements `ILocalDeathStateView` and `IClientZoneExitListener`. Constructor: `ClientZoneSession` (for `LocalEntityId`), `IClientSessionClock`.

Two states:
- `IsDead` (Client-only property, + `DeadChanged` event) — the **panel** state: true from death until `RespawnConfirmed` at T. The death overlay epic reads it from the concrete mirror; it moves to Foundation only when that epic needs it. The Foundation view `ILocalDeathStateView` is **not** changed.
- `IsDeadOrRespawning` (Foundation view, `DeathStateChanged`) — the **input** state: true from death until T + `RESPAWN_INPUT_BLOCK_SECONDS` (0.7).

Wiring: handlers for `DeathStateEntered` (0xE161) and `RespawnConfirmed` (0xE163) registered on the dispatcher; `OnSnapshotAssembled` on `session.SnapshotAssembled`; `Tick()` called each `Update` by the composition (story 012) after the dispatcher drain.

---

## Acceptance Criteria

- [x] **Enter**: `DeathStateEntered` whose `entityId == session.LocalEntityId` sets `IsDead` and `IsDeadOrRespawning` true, raising `DeadChanged` and `DeathStateChanged` once each.
- [x] **Snapshot**: on `SnapshotAssembled`, the local entry (`SnapshotLocalState.TryFindLocal(..., session.LocalEntityId)`) sets both states from `EntityState.IsInDeadState` (true → dead, false → alive), raising each event only if its value changed. No local entry → no change.
- [x] **Respawn**: `RespawnConfirmed` for the local id at clock time T sets `IsDead` false at once (`DeadChanged`), and `IsDeadOrRespawning` stays true until the first `Tick()` with `now − T ≥ RESPAWN_INPUT_BLOCK_SECONDS` (named constant, 0.7 s), which sets it false and raises `DeathStateChanged`. `DeathStateChanged` is raised only when `IsDeadOrRespawning` changes.
- [x] **Only the death messages and the snapshot set it**: a `DeathStateEntered` or `RespawnConfirmed` carrying another entity id is ignored with one warning per message type; the mirror registers no `EntityDied` / `EntityRespawned` handler, so those (even for the local entity) change nothing.
- [x] **Repeat / order**: a second `DeathStateEntered` while dead raises nothing; a `RespawnConfirmed` while `IsDead` is false (alive, or already inside the 0.7 s window) is ignored and does not restart the window.
- [x] **Death inside the window**: `DeathStateEntered` during the 0.7 s window cancels it; `IsDead` goes true (`DeadChanged`), `IsDeadOrRespawning` stays true with no event, and a later `Tick()` does not clear it.
- [x] **Zone exit**: on `OnZoneExit()` both states reset to false, the pending window is cancelled, and each event is raised only if its value changed. The next entry's snapshot then decides.
- [x] **Malformed**: a body that fails its codec changes nothing and logs one warning per message type.
- [x] **No allocation**: the two message handlers, `Tick()` and `OnZoneExit()` allocate nothing in steady state (`Is.Not.AllocatingGCMemory()`, as in stories 001 / 007). *(Amended at `/dev-story`: `OnSnapshotAssembled` excluded — once per entry; the shared `SnapshotLocalState` reader decodes player names into strings.)*

---

## Implementation Notes

- Entity id checks read `session.LocalEntityId` (story 014). The server sends both messages to the owner only, so a mismatch is a bug, not normal traffic: ignore + one warning.
- The 0.7 s window: store T (clock seconds) on `RespawnConfirmed`; `Tick()` compares. No coroutine, no `Time`.
- AC-DO-03 says input returns at "the gold ring's end". This mirror owns `RESPAWN_INPUT_BLOCK_SECONDS`; the death overlay epic times the ring from this constant, not the other way round.
- `RESPAWN_INPUT_BLOCK_SECONDS` is a UX timing constant in code (same choice as the 5 s refresh in story 002); the overlay spec owns its value.
- `respawnTimerSeconds` / `respawnTicksRemaining` (countdown display) are not stored here — the overlay epic reads them.

---

## Out of Scope

- The death overlay screen, the countdown and the ring / camera sequence (death overlay epic).
- Ghost death (`wasKilledWhileDisconnected`, overlay Gap A).
- Composition wiring and the per-frame `Tick()` call (story 012).

---

## QA Test Cases

- **AC Enter**: local `DeathStateEntered` → both true, one event each.
- **AC Snapshot**: snapshot with local dead → both true; dead then alive snapshot → both false; snapshot without local entry → unchanged.
- **AC Respawn**: confirm at T → `IsDead` false at once; Tick at T + 0.69 s still `IsDeadOrRespawning` true; Tick at T + 0.7 s false, `DeathStateChanged` once.
- **AC Only death messages**: `DeathStateEntered` / `RespawnConfirmed` for another id → unchanged, one warning each (a second one logs nothing more).
- **AC Repeat / order**: double enter → one event; confirm while alive → nothing; second confirm in the window → window not restarted (cleared at first T + 0.7 s).
- **AC Death inside window**: confirm, enter at T + 0.3 s, Tick at T + 1 s → still dead.
- **AC Zone exit**: dead → exit → both false, events; exit inside window → false at once; exit while alive → no events.
- **AC Malformed**: short body per type → unchanged, one warning per type.
- **AC No allocation**: warm-up then measure each handler and `Tick()`.

---

## Performance

`Tick()` is O(1) per frame (one comparison while a window is pending). Handlers run once per death / respawn / entry. No allocation outside the once-per-entry snapshot handler.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/LocalDeathState_tests.cs` — must exist and pass

**Status**: [x] Created — 27 tests, passing (suite !Database 10258/10258, 2026-12-04)

---

## Dependencies

- Depends on: Story 001 (dispatcher, zone exit listener) — Complete; Story 014 (`LocalEntityId`) — Complete
- Unlocks: Story 012

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 9/9 passing (all automated, `LocalDeathState_tests.cs` 27 tests)
**Deviations**: Advisory — the no-allocation AC excludes `OnSnapshotAssembled` (once per entry; the shared `SnapshotLocalState` reader decodes player names into strings). Amended at `/dev-story`.
**Test Evidence**: Logic: `tests/EditMode/ClientStateMirror/LocalDeathState_tests.cs` (suite !Database 10258/10258)
**Code Review**: Complete (`/code-review` 2026-12-04, APPROVED WITH SUGGESTIONS; all suggestions applied). QL-TEST-COVERAGE and LP-CODE-REVIEW skipped (lean mode).
