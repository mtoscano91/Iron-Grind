# Story 007: Target Clears on Mob Death or Removal

> **Epic**: Entity Display
> **Status**: Complete
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: XS

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R2, R3; TD-128 (`docs/tech-debt-register.md`: "a dead mob stays the client's hostile target until the player changes target")
**Requirement**: `TR-ent-006`

**ADR Governing Implementation**: ADR-012 (server/client assembly boundary: client code in `IronGrind.Client`); ADR-017 (registry owns entity lifecycle, other mirrors keep their own concerns)
**ADR Decision Summary**: `ClientTargetMirror` keeps the target; it reacts to the lifecycle messages for its own slots only.

**Engine**: Unity 6.3 LTS | **Risk**: LOW (no engine API — plain C#)

**Control Manifest Rules (this layer)**:
- Required: client code in `IronGrind.Client`

---

## Acceptance Criteria

- [x] **AC-1** When the hostile slot holds mob M and `EntityDied(M)` arrives, `HostileTargetId` reads 0. The target view has no change event (presenters read it every frame). `ClientTargetMirror.OnEntityDied` already clears whichever slot holds the id; until story 002 it never received a mob id. This AC is a regression test for that path with a mob id.
- [x] **AC-2** New public handler `ClientTargetMirror.OnMobLeftZone(uint serverTick, ReadOnlySpan<byte> body)`: reads the id with `MobLeftZoneCodec.TryReadBody`. If the hostile slot holds that id, the slot reads 0 afterwards. This covers a missed `EntityDied`. No allocation.
- [x] **AC-3** `EntityDied(N)` / `MobLeftZone(N)` for another id leave both slots unchanged. A player's `EntityDied` still clears the friendly slot (today's behaviour; existing tests pass). `MobLeftZone` with the friendly slot's id does not touch the friendly slot: the handler clears the hostile slot only.
- [x] **AC-4** A malformed `MobLeftZone` body (length ≠ 4, or id 0 — the codec rejects both) is ignored with one warning per mirror (same `WarnOnce` pattern as the other handlers); the target is unchanged.
- [x] **AC-5** No deselect is sent (decided at readiness 2026-12-10): the clear is client-side only. The server already drops an invalid target: `AutoAttackCombatSystem.Run` re-checks validity every tick (`:458`), as do `SetTarget` (`:235`) and toggle ON (`:278`), and the kill sequence clears the killer's target. A respawned mob gets a new entity id (mob-spawning transitions 4→5), so the stale id cannot match again. `ClientTargetSelection.LastSentTargetId` stays M; nothing reads it for a decision, and the client never skips a `SetTarget` for a repeated id. Test: clearing on `EntityDied` / `MobLeftZone` does not call `ClientTargetRequestSender` (`SelectionSerial` unchanged).
- [x] **AC-6** The class doc comment no longer says "A dead or despawned mob is not cleared (no wire signal, TD-128)". It says that `EntityDied` clears either slot and `MobLeftZone` clears the hostile slot. The `<example>` shows `OnMobLeftZone`, with a note that composition fans out the shared types (story 009).

---

## Implementation Notes

- `src/Client/Mirrors/ClientTargetMirror.cs`: add `OnMobLeftZone` (+ `_warnedMobLeft`), clear hostile only. `OnEntityDied` stays as is.
- **Dispatcher (settled at readiness):** `ClientMessageDispatcher.Register` throws when a type already has a handler (`ClientMessageDispatcher.cs:138`). `EntityDied`, `PlayerJoinedZone` and `PlayerLeftZone` are already registered to this mirror (`ClientComposition.cs:239-241`), and the registry (story 005) needs them too. The mirror does **not** register itself and does **not** subscribe to registry events: the registry keeps dead mobs, so it raises no `Removed` on death. Story 009's composition registers one handler per shared type that calls the registry, then the target mirror (`EntityDied`, `PlayerJoinedZone`, `PlayerLeftZone`, `MobLeftZone`).
- Tests call the handlers directly with codec-written bodies (`EntityDiedCodec`, `MobLeftZoneCodec`), same as the existing target mirror tests.

---

## Out of Scope

- Story 005: registry handling of the same messages.
- Story 009: composition wiring / dispatcher fan-out of the shared types.
- Server target handling: already drops dead targets (no change).

---

## QA Test Cases

- **AC-1**: select mob M (hostile), `EntityDied(M)` → `HostileTargetId` 0
- **AC-2**: hostile M, `MobLeftZone(M)` → `HostileTargetId` 0
- **AC-3**: hostile M, `EntityDied(N)` / `MobLeftZone(N)` → both slots unchanged; friendly P + `MobLeftZone(P)` → friendly still P; existing friendly-slot `EntityDied` tests pass
- **AC-4**: hostile M, 3-byte, 5-byte and id-0 `MobLeftZone` bodies → unchanged, exactly one warning (`LogAssert.Expect` once)
- **AC-5**: hostile M, `EntityDied(M)` then `MobLeftZone(M)` → `SelectionSerial` unchanged (no `SetTarget` sent)
- **AC-6**: code review of the doc comment

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/ResourceTargetAutoAttackMirror_tests.cs` target-mirror fixture extended — must pass

**Status**: [x] Created — 7 tests, passing (2026-12-10)

---

## Dependencies

- Depends on: Story 001 (`MobLeftZoneCodec`, Complete); Story 005 (Complete)
- Unlocks: Story 009 (fan-out wiring), Story 010

---

## Completion Notes
**Completed**: 2026-12-10
**Criteria**: 6/6 passing (AC-6 by code review)
**Deviations**: None. `OnEntityDied` was unchanged (it already cleared either slot); the only new code is `OnMobLeftZone`.
**Test Evidence**: Logic — `tests/EditMode/ClientStateMirror/ResourceTargetAutoAttackMirror_tests.cs` +7 tests (incl. re-targeting a dying mob until `MobLeftZone`), allocation test covers `OnMobLeftZone`; suite (!Database) 10639/10639 (18:25Z)
**Code Review**: Complete — APPROVED WITH SUGGESTIONS (inline review; both suggestions applied: dying-mob re-target test, story 008 note on tapping dead mobs). Lean: QL-TEST-COVERAGE and LP-CODE-REVIEW skipped.
**Tech debt**: TD-128 resolved (Entity Display stories 001–007).
