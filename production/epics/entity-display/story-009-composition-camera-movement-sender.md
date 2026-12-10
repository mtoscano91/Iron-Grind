# Story 009: Composition, Camera and Movement Sender

> **Epic**: Entity Display
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/gdd/movement-system.md` CR-MOV-3 (camera follow), CR-MOV-10 (one intent per tick while input is active), TR-mov-008/009 (client input, already built in Movement stories 010–013); `design/gdd/networking-wire-protocol.md` `MovementIntentMessage` (U-U, 10-byte body)
**Requirement**: `TR-ent-009`, `TR-ent-010`

**ADR Governing Implementation**: ADR-017 Decision 7 (camera and execution order); ADR-004 / ADR-014 (`MovementIntentMessage` U-U, not held); ADR-005 (joystick UI Toolkit)
**ADR Decision Summary**: `MovementCameraFollow` follows the local player's view; order `ClientCompositionRoot` -100 → `EntityViewPool` -50 → `MovementCameraFollow` +50. Intents go out as U-U project-envelope messages with `SenderEntityID`.

**Engine**: Unity 6.3 LTS | **Risk**: HIGH (NGO 2.13.3 unreliable send; Input System 1.18.0)

**Control Manifest Rules (this layer)**:
- Required: client composition root in `IronGrind.Client`; senders through `ClientRequestChannel`
- Forbidden: client MonoBehaviours in a zone scene (ADR-012) — the bootstrap scene is a dev scene, fine

---

## Acceptance Criteria

- [ ] `ClientMovementIntentSender` (in `src/Client/Requests/`) implements `IMovementIntentSink`: encodes `MovementIntentMessage` (dirX, dirZ, facingAngle ×10, tickNumber from the session tick clock) and sends it U-U with `LocalEntityId` as `SenderEntityID`; nothing is sent while the session is not Entered or `LocalEntityId` is 0. `ZoneClientDelivery` maps it to Unreliable.
- [ ] `ClientComposition` builds `ClientEntityRegistry`, `LastServerPositionSource` and the movement sender, registers the registry's handlers, adds it as a zone-exit listener, and disposes it; existing composition tests still pass.
- [ ] Dispatcher fan-out: `ClientMessageDispatcher.Register` allows one handler per type, so for `EntityDied`, `PlayerJoinedZone`, `PlayerLeftZone` and `MobLeftZone` the composition registers one handler that calls `ClientEntityRegistry` first, then `ClientTargetMirror` (`OnEntityDied`, `OnPlayerJoinedZone`, `OnPlayerLeftZone`, `OnMobLeftZone` — story 007). A test routes each of the four types through the composed dispatcher and sees both consumers react (registry entry changed; target slot cleared / player known).
- [ ] `ClientCompositionRoot` (or the bootstrap harness) creates the `EntityViewPool` with the catalog asset and wires `MovementCameraFollow` to the local player's view once it exists (and again after a re-entry).
- [ ] `[DefaultExecutionOrder]`: `EntityViewPool` -50 and `MovementCameraFollow` +50 (root stays -100); a test asserts the three attribute values.
- [ ] The ClientBootstrap dev scene (`Assets/Scenes/DevHarness/ClientBootstrap.unity`) has the joystick / camera-drag input (Movement client stories' controller and UI) driving `ClientMovementController` with the real sender instead of `LoggingMovementIntentSink`.
- [ ] Manual smoke (recorded in story 010's evidence or this story's notes): entering the zone shows the local capsule; the joystick moves it (server-confirmed, stepped at 20 Hz); the camera follows.

---

## Implementation Notes

- Reuse the Movement client code in `src/Client/Movement/` (controller, producer, joystick, `CameraYaw`, `MovementCameraFollow`) and the movement dev harness (`src/DevHarness/Movement/MovementManualTestHarness.cs`) as the wiring reference.
- The sender follows `ClientSkillCastRequestSender` (the other U-U sender).
- Facing for the local player view comes from `CharacterFacing` (story 006's injected source).
- Fan-out (stories 005 / 007 readiness): `ClientComposition.cs:239-241` today registers `PlayerJoinedZone`, `PlayerLeftZone` and `EntityDied` straight to `Targets`; replace those with the shared handlers. The target mirror does not subscribe to registry events (the registry keeps dead mobs, no `Removed` on death).

---

## Out of Scope

- Client-Side Prediction (local movement still waits for the server).
- Story 010: the two-client run.

---

## QA Test Cases

- **AC-1**: sender — Entered, id 42, intent (0.6, −0.8, 123.4°, tick 77) → one U-U send, envelope `SenderEntityID` 42, body decodes to dirX/dirZ, 1234, 77; not Entered → no send; id 0 → no send
- **AC-2**: composition — registry receives a `MobEnteredZone` routed through the composed dispatcher; `Dispose` removes it from exit listeners
- **AC-2b (fan-out)**: through the composed dispatcher — hostile mob M, `EntityDied(M)` → registry M dead and `HostileTargetId` 0; `MobLeftZone(M)` → registry M removed and hostile 0; `PlayerJoinedZone(P)` → registry has P and selecting P goes to the friendly slot; `PlayerLeftZone(P)` → registry removes P and the friendly slot clears
- **AC-4**: execution order attributes — reflection test reads -100, -50, +50
- **AC-3/5/6**: manual — Setup: zone server running, dev account; Verify: capsule at spawn, joystick moves it, camera follows without jitter; Pass: all three seen (record in evidence)

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/EntityDisplay/MovementIntentSender_tests.cs` and `tests/EditMode/EntityDisplay/EntityDisplayComposition_tests.cs` — must exist and pass; manual smoke note

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 005, Story 006, Story 007, Story 008
- Unlocks: Story 010
