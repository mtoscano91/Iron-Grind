# Story 004: EntityHealthUpdate and SelfPositionUpdate Producers

> **Epic**: Entity Display
> **Status**: Complete (2026-12-10)
> **Layer**: Core (server networking)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R6; `design/gdd/networking-relevance-filter.md` RFR-1, RFR-2, RFR-5, RFR-6, F-RFR-1; `design/gdd/networking-wire-protocol.md` `EntityHealthUpdate`, `SelfPositionUpdate` (R-U batch, drop order)
**Requirement**: `TR-ent-003`; `TR-ent-004` (server half — `SelfPositionUpdate` has only its `RUBatchCategory` entry and the `RUBatchWriter` order slots: no message struct, codec, MessageTypeId or producer; found at `/create-stories` 2026-12-10, confirmed at readiness 2026-12-10)

**ADR Governing Implementation**: ADR-014 (outbound after simulation); ADR-004 (R-U batch)
**ADR Decision Summary**: Per-client R-U batch built by `RUBatchOutboundStep` each tick from pending sub-messages, written in category priority order, dropped by the documented order on overflow.

**Engine**: Unity 6.3 LTS | **Risk**: LOW

**Control Manifest Rules (this layer)**:
- Required: composition in `ZoneServerComposition`; no allocation per tick in the steady state

---

## Acceptance Criteria

- [ ] **HP producer**: each tick, for each Entered client, the R-U batch carries `EntityHealthUpdate` for the client's own entity (self-slot, RFR-5) and, when the client's current target is a non-party entity (mob, NPC, non-party player), for that target (RFR-1/2/6). HP = `ResourceWireValue.ToWire(GetCurrentHP)`, MaxHP = `Math.Max(0, GetEffectiveStat(MaxHP))` from `IZoneEntityStatReader` at the network step (same conversion as `SelfResourceStreamStep` / `PartyHealthStreamStep`). The producer emits **no** `PartyMemberHealthUpdate` — `PartyHealthStreamStep` already sends those.
- [ ] No target → only the self-slot; target is a member of the client's Active party (`PartyRegistry`) → no target-slot update (separation invariant); target is self → no duplicate.
- [ ] Target changes take effect the same tick (`TargetSlotTracker.GetTarget`, RFR-3). A target no longer in the zone's live entity set (`ZoneEntityIdView.Contains`, the set `SetTargetRequestHandler` validates against — players and mobs in the zone) is skipped from the tick of its removal on; the tracker slot itself is not changed (client-side clear is story 007).
- [ ] **Self position**: new `SelfPositionUpdate` message (Foundation WireProtocol: struct, `BodySize` 10, body codec, MessageTypeId **0x030C**, registered in `MessageRoutingRegistry` as R-U batch S→C) per the wire-protocol schema. Each tick, each Entered client gets one with its own entity id and committed position (×100; CR-NET-7.2 guard: out-of-range component clamped, `SelfPositionEncodeOverflow` logged); none while its `ZoneSessionState` is Dead or Respawning; resumes the tick after `RespawnConfirmed`.
- [ ] Order unchanged: write order `EntityHealthUpdate` 2nd, `SelfPositionUpdate` 5th; on overflow `SelfPositionUpdate` is dropped before `EntityHealthUpdate` (wire-protocol drop list 5th / 6th; `RUBatchWriter.DropOrder`).
- [ ] Steady state allocates nothing per tick (GC measured over 100 ticks with 2 clients).
- [ ] No regression: existing `RUBatchOutboundStep`, relevance filter, party HP and `SelfResourceUpdate` tests pass.

---

## Implementation Notes

- **Do not call `RelevanceFilter.BuildHealthUpdateSubMessages`** (decided at readiness 2026-12-10): it also emits `PartyMemberHealthUpdate` (duplicating `PartyHealthStreamStep`) and allocates two `List`s plus a `byte[]` per sub-message. The producer applies the RFR-2 EHU rule itself: write each body with `BatchSubMessageCodec.WriteEntityHealthUpdateBody` into a stack span (`stackalloc byte[EntityHealthUpdate.BodySize]`) and hand it to `IRUBatchCollector.Enqueue`, which copies into the per-client arena. `RelevanceFilter` is left unchanged.
- Party check for the separation invariant: the client's Active party members from `PartyRegistry` into a reused member buffer (as `PartyHealthStreamStep` does); no allocation per tick.
- Recipients and session state: follow the `SelfResourceStreamStep` recipient pattern (`ISelfResourceRecipientSource`-style source: Entered = past the zone-entry ack gate, `ZoneSessionState` read there for the Dead / Respawning suppression). Reuse that source if its shape fits; otherwise add a sibling.
- `SelfPositionUpdate` reads the movement system's committed position (`TryGetPosition`, same source as `PositionBroadcastStep`); fixed-point conversion and guard as for `EntityPositionUpdate`.
- Tick placement: after the movement commit and the party health stream, before `RUBatchOutboundStep.Flush`; wired in `ZoneServerComposition` next to `SelfResourceStreamStep`.
- `TargetSlotTracker.Clear` on disconnect is still unwired (composition comment, Auto-Attack Story 006); out of scope here — a returning client's stale slot is filtered by the live-set check.
- Client-side handling of the self-slot (ignore it; own HP from `SelfResourceUpdate`) is story 005.

---

## Out of Scope

- Story 005/006: client handlers.
- `PartyMemberHealthUpdate` (already produced by `PartyHealthStreamStep`); changes to `RelevanceFilter`.
- Clearing `TargetSlotTracker` on mob death or disconnect (client side: story 007).

---

## QA Test Cases

- **AC-1/2**: relevance set
  - Given: composed zone, clients A (party with C), B, mob M; A targets M
  - When: one tick runs
  - Then: A's batch: `EntityHealthUpdate(A)`, `EntityHealthUpdate(M)` with M's HP; B's batch: `EntityHealthUpdate(B)` only
  - Edge cases: A targets C (party) → only self-slot; A targets self → one self-slot entry; A targets B (non-party player) → B's HP sent
  - Also: no `PartyMemberHealthUpdate` comes from this producer (A's batch party entries all come from `PartyHealthStreamStep`, count unchanged with the producer on/off)
- **AC-3**: target change — A switches M → M2 in tick T: T's batch has M2, not M; M dies and is removed from the zone: no `EntityHealthUpdate(M)` from the removal tick on, while `TargetSlotTracker.GetTarget(A)` still returns M; A's self-slot still sent
- **AC-4**: self position — A moved to (1.25, 0, −3.5): `SelfPositionUpdate(A, 125, 0, −350)` with type id 0x030C, body round-trips through the codec; A dead: none; after `RespawnConfirmed` at T: present from T+1; component out of range (e.g. 400.0) → clamped to 32767 and `SelfPositionEncodeOverflow` logged
- **AC-5**: order/overflow — write order: EHU entries precede the `SelfPositionUpdate` entry in the batch; batch filled near 512 B: `SelfPositionUpdate` dropped before any `EntityHealthUpdate`, per the documented order
- **AC-6**: allocation — 100 ticks steady state, GC 0 B
- **AC-7**: regression — suite green

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/EntityDisplay/EntityHealthSelfPositionProducer_tests.cs` — must exist and pass

**Status**: [x] Created — 37 tests, 4 fixtures, passing

---

## Dependencies

- Depends on: None (independent of 001–003)
- Unlocks: Story 006, Story 010

---

## Completion Notes

**Completed**: 2026-12-10
**Criteria**: 7/7 passing, all automated (suite !Database 10594/10594, 14:51Z)
**Deviations** (advisory, no tech debt):
- Dead / Respawning is read from `IPlayerDeathStateReader.IsDead` (Death and Respawn, the shared forwarding reader), not from `ZoneSessionState`: the slot pool never sets Dead or Respawning in production. Same behaviour (none while dead, resumes the tick after `RespawnConfirmed`), proven through the composition (`…dead_player_gets_no_self_position_and_resumes_the_tick_after_respawn`).
- Fault handling added at code review: death read and recorded first (a throwing reader counts as dead); self HP, target HP and position each isolated; a failed recipient read keeps the previous dead list; a non-finite position is not sent (`SelfPositionNonFinite`); errors and position warnings logged once until a clean tick.
**Placement**: phase 3, right after `SelfResourceStreamStep`, before `MobPositionIntegrationStep` and the R-U flush.
**Files**: new `src/Foundation/Networking/WireProtocol/SelfPositionUpdate.cs`, `src/ServerLogic/ZoneServer/EntityHealthSelfPositionStep.cs` (+ `IEntityPartyMembership`, `PartyRegistryEntityPartyMembership`); modified `BatchSubMessageCodec.cs` (SelfPositionUpdate read/write), `MessageRoutingRegistry.cs` (0x030C entry), `ZoneServerComposition.cs` (step + `EntityHealthSelfPosition` property); tests updated: `AssemblyBoundaryLists.cs`, `MovementSystem_PipelineWiring_tests.cs`, `StatusEffects_PipelineWiring_tests.cs` (step counts 9→10), `EnemyAI_Composition_tests.cs`, `PartyChat_Composition_tests.cs` (step names).
**Test Evidence**: Integration — `tests/EditMode/EntityDisplay/EntityHealthSelfPositionProducer_tests.cs` (37 tests, 4 fixtures: producer, party adapter, wire, composition)
**Code Review**: Complete (`/code-review` APPROVED WITH SUGGESTIONS, all applied; QL-TEST-COVERAGE and LP-CODE-REVIEW skipped, lean)
