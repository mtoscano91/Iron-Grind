# Story 007: Target Clears on Mob Death or Removal

> **Epic**: Entity Display
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: S

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R2, R3; TD-128 (`docs/tech-debt-register.md`: "a dead mob stays the client's hostile target until the player changes target")
**Requirement**: `TR-ent-006`

**ADR Governing Implementation**: ADR-012 (client state access through mirrors); ADR-017 (registry owns entity lifecycle, other mirrors keep their own concerns)
**ADR Decision Summary**: `ClientTargetMirror` keeps the target; it reacts to the lifecycle messages for its own slot only.

**Engine**: Unity 6.3 LTS | **Risk**: LOW

**Control Manifest Rules (this layer)**:
- Required: client code in `IronGrind.Client`

---

## Acceptance Criteria

- [ ] When the hostile target slot holds mob M and `EntityDied(M)` arrives, the hostile slot clears and the mirror's change event fires once.
- [ ] When the hostile slot holds M and `MobLeftZone(M)` arrives, the slot clears (covers a missed `EntityDied`).
- [ ] `EntityDied` / `MobLeftZone` for another id leave the target unchanged; a player's `EntityDied` keeps today's behaviour for the friendly slot (unchanged by this story).
- [ ] Whether clearing also sends a deselect to the server (`SetTarget(0)`) is decided at readiness against `auto-attack-combat.md` / RFR-3 (server already drops a dead target?); the story records the decision.
- [ ] The class doc comment no longer says "A dead or despawned mob is not cleared".

---

## Implementation Notes

- `src/Client/Mirrors/ClientTargetMirror.cs`: add handlers or extend existing ones; dispatcher registration for `EntityDied` may already exist in another mirror — the dispatcher supports one handler per type? Check `ClientMessageDispatcher.Register` (one or many). If one, the registry (story 005) and the target mirror both need `EntityDied`: fan out in the composition or let the target mirror subscribe to the registry's `StateChanged` / `Removed`. Settle at readiness.

---

## Out of Scope

- Story 005: registry handling of the same messages.

---

## QA Test Cases

- **AC-1**: hostile M, `EntityDied(M)` → slot 0, one event
- **AC-2**: hostile M, `MobLeftZone(M)` → slot 0, one event
- **AC-3**: hostile M, `EntityDied(N)` / `MobLeftZone(N)` → unchanged, no event; friendly-slot player behaviour unchanged (existing tests pass)
- **AC-4**: decision recorded; if a deselect is sent, a request sender test asserts one `SetTarget(0)`

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/` target mirror tests extended (or `tests/EditMode/EntityDisplay/TargetClearOnMobDeath_tests.cs`) — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001; Story 005 (dispatcher fan-out decision)
- Unlocks: Story 010
