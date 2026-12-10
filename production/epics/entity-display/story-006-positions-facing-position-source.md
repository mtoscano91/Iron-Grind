# Story 006: Positions, Facing and the Position Source

> **Epic**: Entity Display
> **Status**: Complete (2026-12-10)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/gdd/movement-system.md` CR-MOV-6 (render the last server position at MVP); `design/gdd/networking-wire-protocol.md` `EntityPositionUpdate` (U-U position packet), `SelfPositionUpdate` (R-U); `design/gdd/client-side-prediction.md` CR-CSP-15/16 (later consumer of the seam)
**Requirement**: `TR-ent-004` (client half), `TR-ent-007`

**ADR Governing Implementation**: ADR-017, Decisions 2, 3, 4
**ADR Decision Summary**: The registry receives the position packet's `EntityPositionUpdate` sub-messages and `SelfPositionUpdate`; positions in metres with their server tick, newest tick wins; facing from snapshot / `MobEnteredZone`, then from the last move direction; views read poses only through `IEntityPositionSource`, MVP `LastServerPositionSource`.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: The position packet uses a batch envelope id that `ClientMessageDispatcher` already unpacks (`BatchMessageTypeIds.IsBatch`); only a handler for `EntityPositionUpdate` is registered.

**Control Manifest Rules (this layer)**:
- Required: registry stance `entity_render_pose` (`docs/registry/architecture.yaml`): views never read registry positions directly
- Guardrail: no allocation per position message

---

## Acceptance Criteria

- [ ] `EntityPositionUpdate` handler: updates the entity's position (×100 → metres) and `PositionTick` (the batch's server tick); an older or equal tick than the stored one is ignored; unknown id ignored silently.
- [ ] `SelfPositionUpdate` handler: updates the local player's position and tick; an `entityId` other than `LocalEntityId` is dropped with one `SelfPositionDirectionViolation` warning per session.
- [ ] Facing: a remote entity keeps the snapshot / `MobEnteredZone` facing until its position changes by more than `FACING_MIN_MOVE_M` (data-driven, default 0.01 m), then faces the XZ direction of the last change; the local player's facing comes from the client's `CharacterFacing`.
- [ ] `IEntityPositionSource.TryGetRenderPose(id, out position, out facingDegrees)`; `LastServerPositionSource` returns the registry's last server position and facing; false for an unknown id.
- [ ] `FACING_MIN_MOVE_M` comes from a config asset or the client tuning ScriptableObject, not a literal in code (tests pass the value).
- [ ] Position and self-position handlers and `TryGetRenderPose` allocate nothing (1 000 calls, 0 B).

---

## Implementation Notes

- Register the `EntityPositionUpdate` handler on the dispatcher like any sub-message; the dispatcher hands it the batch's server tick.
- Wire tick ordering: a U-U packet can arrive after a newer R-U batch for the same entity only for the local player (self uses R-U); remote entities use one channel, but packets can reorder — keep the newest-tick rule for both.
- The facing source for the local player is injected: a new `ILocalFacingSource` (`float YawDeg { get; }`, in `IronGrind.Client.Entities`), implemented at composition (story 009) by an adapter over `CharacterFacing`. The registry or the position source reads it at `TryGetRenderPose` time; the local player's facing is never derived from its position changes.

---

## Out of Scope

- Story 008: views applying poses.
- Client-Side Prediction epic: interpolating / predicting sources.

---

## QA Test Cases

- **AC-1**: position update — remote P at tick 10 gets (150, 0, −200) → (1.5, 0, −2.0), tick 10; a tick-9 update after it → ignored; tick-10 repeat → ignored; unknown id → silent
- **AC-2**: self position — `SelfPositionUpdate(L, …)` moves L; `SelfPositionUpdate(other)` → dropped, one warning across 3 repeats
- **AC-3**: facing — convention (confirmed at readiness 2026-12-10): yaw = `atan2(x, z)` in degrees, clockwise from +Z, wrapped to [0, 360), the same as `CharacterFacing.YawDeg` (`src/Client/Movement/CharacterFacing.cs:49`) and the server's facing encoding (`MobController`, `MovementService`). P facing 90° (snapshot); move by 0.005 m → still 90°; move +1 m along +X → 90°; move +1 m along +Z → 0°; move −1 m along X → 270°
- **AC-3b**: local facing — a fake `ILocalFacingSource` returns 135°: `TryGetRenderPose(LocalEntityId)` reports 135° whatever the local player's position changes are; the fake changes to 45° → the next `TryGetRenderPose` reports 45° (read at call time, not cached)
- **AC-4**: position source — known id returns the stored pose; unknown → false
- **AC-5**: config — test passes a different `FACING_MIN_MOVE_M` (0.5) and the threshold moves
- **AC-6**: allocation — 1 000 position updates + 1 000 `TryGetRenderPose`: GC 0 B

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/EntityDisplay/ClientEntityPositions_tests.cs` — must exist and pass

**Status**: [x] Created — 17 tests, 1 fixture, passing

---

## Dependencies

- Depends on: Story 005; Story 004 (server sends `SelfPositionUpdate`; tests here use encoded bodies and do not need it)
- Unlocks: Story 008, Story 009

---

## Completion Notes

**Completed**: 2026-12-10
**Criteria**: 7/7 passing (AC-1–6 + AC-3b), all automated (suite !Database 10632/10632, 18:08Z; only doc-comment rewraps since)
**Deviations** (advisory, no tech debt):
- The QA case's 0.005 m move cannot be sent (wire positions are whole cm); the threshold is tested with a vertical-only move and with a 0.5 m threshold.
- With the default 0.01 m, a 1 cm XZ move sits on the threshold (float rounding decides); entities turn reliably from about 2 cm. Default kept at ADR-017's 0.01 m.
- Story 005 code changed: snapshot and `MobEnteredZone` facing are wrapped to [0, 360) (the server encodes (−180°, 180°]).
- `EntityDisplayConfig` is a class only; story 009 creates the asset and passes `ResolveFacingMinMoveM()` to the registry.
**Known limits** (code review): facing from 1 cm-quantised deltas can jitter up to about ±11° on slow diagonal movers (noted in stories 008 and 010); an `EntityRespawned` / `PlayerJoinedZone` / `MobEnteredZone` arriving after a newer position packet snaps the entity back for at most one tick.
**Design**: per-tick positions raise no event (views read poses each frame through `IEntityPositionSource`); a `SelfPositionUpdate` for another id warns once per zone session (re-armed at zone exit); the local player's facing is never stored from position changes — `LastServerPositionSource` reads `ILocalFacingSource` per call.
**Files**: new `src/Client/Entities/IEntityPositionSource.cs` (+ `ILocalFacingSource`), `LastServerPositionSource.cs`, `EntityDisplayConfig.cs`; modified `ClientEntityRegistry.cs`, `IClientEntityRegistry.cs` (doc), `src/Foundation/Networking/WireProtocol/BatchSubMessageCodec.cs` (`TryReadEntityPositionUpdateBody`).
**Test Evidence**: Logic — `tests/EditMode/EntityDisplay/ClientEntityPositions_tests.cs` (17 tests, 1 fixture)
**Code Review**: Complete (`/code-review` APPROVED WITH SUGGESTIONS, nit applied, suggestions 1–2 recorded; QL-TEST-COVERAGE and LP-CODE-REVIEW skipped, lean)
