# Story 009: Local Dead State (OQ-DO-3)

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/death-and-respawn.md`; `design/ux/death-overlay.md` Gap B / OQ-DO-3; `design/ux/action-bar.md` (dead toggle tap, AC-AB-12)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012 (one shared client state behind a Foundation view)
**ADR Decision Summary**: One client-side "local player is dead" state, read by every presenter through `ILocalDeathStateView`.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Time through an injected clock; no `Time` in the logic.

**Control Manifest Rules (this layer)**:
- Required: one shared instance (HUD, combat UI, potion use, bag button, joystick, auto-run, target selection all read it)
- Forbidden: per-screen copies of the dead flag

---

## Acceptance Criteria

*From `death-overlay.md` Gap B: set by `DeathStateEntered` or by the snapshot's `isInDeadState`, cleared by `RespawnConfirmed` at T + 0.7 s for input (as distinct from at T for the panel).*

- [ ] **Enter**: `DeathStateEntered` (0xE161) for the local player, or a snapshot that marks the local player dead (settle the field at readiness), sets `IsDeadOrRespawning` true and raises `DeathStateChanged` once.
- [ ] **Respawn**: `RespawnConfirmed` (0xE163) at time T clears the panel state at T and `IsDeadOrRespawning` (input) at T + 0.7 s, raising `DeathStateChanged` at each change; the 0.7 s is a named constant from the spec.
- [ ] **Others**: `EntityDied` / `EntityRespawned` for other entities do not change it.
- [ ] **Repeat / order**: a second `DeathStateEntered` while dead raises nothing; a `RespawnConfirmed` while alive is ignored.
- [ ] **Zone entry**: reset to alive on entry / reconnect, then the snapshot decides.

---

## Implementation Notes

- The panel half ("at T") is a second read-only property for the death overlay epic; add it to the view only if readiness agrees (the Foundation view today has `IsDeadOrRespawning` + `DeathStateChanged`).

---

## Out of Scope

- The death overlay screen (its own epic).

---

## QA Test Cases

- **AC Enter**: local death → true, one event; another entity's death → false.
- **AC Respawn**: confirm at T; at T + 0.69 s still true; at T + 0.7 s false, event raised.
- **AC Repeat / order**: double enter → one event; confirm while alive → nothing.
- **AC Zone entry**: dead then entry → false; snapshot dead → true.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/LocalDeathState_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001
- Unlocks: Story 012
