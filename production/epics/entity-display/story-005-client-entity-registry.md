# Story 005: ClientEntityRegistry — Lifecycle and HP

> **Epic**: Entity Display
> **Status**: Complete (2026-12-10)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R1–R6; `design/gdd/networking-wire-protocol.md` (`EntityState`, `PlayerJoinedZone`, `PlayerLeftZone`, `MobEnteredZone`, `MobLeftZone`, `EntityDied`, `EntityRespawned`, `EntityHealthUpdate`)
**Requirement**: `TR-ent-005`

**ADR Governing Implementation**: ADR-017 Client Entity Rendering, Decision 1
**ADR Decision Summary**: A plain C# `ClientEntityRegistry` (namespace `IronGrind.Client.Entities`) is the only client writer of zone entity state; it registers handlers on `ClientMessageDispatcher` and `session.SnapshotAssembled`, implements `IClientZoneExitListener`, and raises `Added` / `Removed` / `StateChanged` after each committed change.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: No `UnityEngine.Object` use; `Vector3` only as a value type. EditMode-testable without a scene.

**Control Manifest Rules (this layer)**:
- Required: ADR-017 registry stance (`docs/registry/architecture.yaml` `client_zone_entities`: write access registry-only); client code in `IronGrind.Client`
- Forbidden: a second store of zone entities in another mirror

---

## Acceptance Criteria

- [ ] `IClientEntityRegistry` and `ClientEntity` as in ADR-017 Key Interfaces (`Count`, `TryGet`, `GetName`, `CopyIds(List<uint>)`, events `Added`, `Removed`, `StateChanged`).
- [ ] **Snapshot**: on `SnapshotAssembled`, every `EntityState` becomes an entity (Player → LocalPlayer when id = `LocalEntityId`, else RemotePlayer; Mob with `mobTypeId`), with position, facing, HP, dead flag (`isInDeadState` for players); entities missing from a new snapshot are removed.
- [ ] **Players**: `PlayerJoinedZone` adds (name, level, position); `PlayerLeftZone` removes.
- [ ] **Mobs**: `MobEnteredZone` adds or overwrites (idempotent); `MobLeftZone` removes.
- [ ] **Death**: `EntityDied` sets `IsDead` (player or mob); `EntityRespawned` clears it and sets the position.
- [ ] **HP**: `EntityHealthUpdate` sets current / max HP; a self-slot update for the local player is ignored (own HP stays with `SelfResourceUpdate`, R6).
- [ ] **Unknown ids** (R4): `PlayerLeftZone`, `MobLeftZone`, `EntityDied`, `EntityRespawned`, `EntityHealthUpdate` for an unknown id change nothing and log nothing.
- [ ] **Malformed** bodies: dropped, one warning per message type.
- [ ] **Events**: raised after the state is committed, once per change; a handler reading the registry sees the new state.
- [ ] **Zone exit**: clears all entities, raising `Removed` for each.
- [ ] **Entry gap (R5, client half): no buffer, no exemption** (decided at readiness 2026-12-10). `ClientZoneSession` raises `SnapshotAssembled`, sends the ack and sets `Entered` in the same call that handles the last fragment. The server sends `MobEnteredZone`, `MobLeftZone` and mob `EntityDied` only after that fragment, on the same ordered pipeline (story 003). So these messages always reach the dispatcher once the session is Entered, and the pre-Entered drop stays as it is. A later snapshot (re-request or reconnect) replaces the registry's entities.
- [ ] Handlers allocate nothing per message in the steady state except `PlayerJoinedZone` (name string) and the snapshot.

---

## Implementation Notes

- Pattern: the existing mirrors (`ClientTargetMirror`, `ClientDeathStateMirror`): constructor takes `ClientZoneSession` (for `LocalEntityId`); handlers `On…(uint serverTick, ReadOnlySpan<byte> body)`; snapshot via `SnapshotLocalState`-style reader of the assembled buffer.
- Storage: `Dictionary<uint, entry>` keyed by entity id; names in a separate `Dictionary<uint, string>`.
- Positions are written here only from the snapshot, `PlayerJoinedZone`, `MobEnteredZone`, `EntityRespawned`; per-tick position handlers are story 006.
- TR-ent-005's "newest tick wins" applies to positions (ADR-017: the position packet and the R-U batch arrive in either order). That is story 006. This story stores no per-entity tick: lifecycle and HP messages are applied in arrival order, which the server's ordered pipeline already guarantees for the lifecycle messages.

---

## Out of Scope

- Story 006: `EntityPositionUpdate`, `SelfPositionUpdate`, tick ordering, facing, position source.
- Story 007: target clear.
- Story 009: composition wiring.

---

## QA Test Cases

- **AC-2**: snapshot — snapshot with local player L, remote P, mob M (type 7, dead player D): kinds, positions (metres), HP, D dead; `Added` ×4; second snapshot without P → `Removed(P)`
- **AC-2b**: snapshot replaces — `MobEnteredZone(M)` is applied, then a new snapshot (re-request) that also contains M and no longer contains P arrives: M is present once with the snapshot's values (`StateChanged(M)`, not a second `Added`), P is removed (`Removed(P)`), and `Count` matches the snapshot.
- **AC-3/4**: join/leave and mob enter/left — each raises one event; `MobEnteredZone` for an existing id updates and raises `StateChanged` (not `Added`)
- **AC-5**: death/respawn — `EntityDied(M)` → `IsDead`, `StateChanged`; `EntityRespawned(P, pos)` → alive at pos
- **AC-6**: HP — `EntityHealthUpdate(M, 30, 100)` stored; `EntityHealthUpdate(L, …)` ignored (no event)
- **AC-7**: unknown ids — each message type with id 999: no change, no event, no log (LogAssert.NoUnexpectedReceived)
- **AC-8**: malformed — wrong length per type: dropped, one warning per type even when repeated
- **AC-9**: event order — `Added` handler calling `TryGet` sees the entity
- **AC-10**: zone exit — 3 entities → `Removed` ×3, `Count` 0
- **AC-11**: entry gap — through a real `ClientZoneSession` and dispatcher, deliver the last snapshot fragment, then `MobEnteredZone(M)` as the next message: M is in the registry. A `MobEnteredZone` delivered before the last fragment is dropped (the dispatcher's dropped-before-entry count goes up), which documents why the server gate matters.
- **AC-12**: allocation — 1 000 HP / death / mob-left messages: GC 0 B

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/EntityDisplay/ClientEntityRegistry_tests.cs` — must exist and pass

**Status**: [x] Created — 21 tests, 2 fixtures, passing

---

## Dependencies

- Depends on: Story 001 (codecs); Story 003 (ordering result for the entry-gap decision)
- Unlocks: Story 006, Story 007, Story 008

---

## Completion Notes

**Completed**: 2026-12-10
**Criteria**: 11/11 passing, all automated (suite !Database 10615/10615, 17:51Z; only a doc-comment rewrap since)
**Deviations** (advisory, no tech debt):
- `ClientEntity` adds `Level` (plus `SameAs` and `ToString`) beyond ADR-017 Key Interfaces; ADR-017's `StateChanged` comment already names level.
- A mob in the snapshot is dead when its HP is 0 and its max HP is above 0 (not specified by the story).
- `EntityRespawned` clears the dead flag and sets the position but keeps the old HP until the next `EntityHealthUpdate`: story 008 views must read `IsDead`, never infer death from HP.
- TR-ent-005 still reads "entry-gap buffer or exemption"; readiness decided neither (AC-11). "Newest tick wins" for positions is story 006.
**Scope**: `BatchSubMessageCodec.TryReadEntityHealthUpdateBody` added in Foundation (the dispatcher hands handlers the body without the sub-message header; same pattern as the other `…Body` readers).
**For story 009**: the dispatcher allows one handler per type, and `PlayerJoinedZone`, `PlayerLeftZone` and `EntityDied` are already registered to `ClientTargetMirror`, so composition needs a fan-out.
**Files**: new `src/Client/Entities/IClientEntityRegistry.cs`, `src/Client/Entities/ClientEntityRegistry.cs`; modified `src/Foundation/Networking/WireProtocol/BatchSubMessageCodec.cs`.
**Test Evidence**: Logic — `tests/EditMode/EntityDisplay/ClientEntityRegistry_tests.cs` (21 tests, 2 fixtures)
**Code Review**: Complete (`/code-review` APPROVED WITH SUGGESTIONS, nit applied; QL-TEST-COVERAGE and LP-CODE-REVIEW skipped, lean)
