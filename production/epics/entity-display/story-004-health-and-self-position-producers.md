# Story 004: EntityHealthUpdate and SelfPositionUpdate Producers

> **Epic**: Entity Display
> **Status**: Ready
> **Layer**: Core (server networking)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: M

## Context

**GDD**: `design/quick-specs/mob-lifecycle-messages-2026-12-10.md` R6; `design/gdd/networking-relevance-filter.md` RFR-1, RFR-2, RFR-5, RFR-6, F-RFR-1; `design/gdd/networking-wire-protocol.md` `EntityHealthUpdate`, `SelfPositionUpdate` (R-U batch, drop order)
**Requirement**: `TR-ent-003`; `TR-ent-004` (server half — `SelfPositionUpdate` has a batch category and writer but no producer, found at `/create-stories` 2026-12-10)

**ADR Governing Implementation**: ADR-014 (outbound after simulation); ADR-004 (R-U batch)
**ADR Decision Summary**: Per-client R-U batch built by `RUBatchOutboundStep` each tick from pending sub-messages, written in category priority order, dropped by the documented order on overflow.

**Engine**: Unity 6.3 LTS | **Risk**: LOW

**Control Manifest Rules (this layer)**:
- Required: composition in `ZoneServerComposition`; no allocation per tick in the steady state

---

## Acceptance Criteria

- [ ] **HP producer**: each tick, for each Entered client, the R-U batch carries `EntityHealthUpdate` for the client's own entity (self-slot, RFR-5) and, when the client's current target is a non-party entity (mob, NPC, non-party player), for that target (RFR-1/2/6); HP from the authoritative stats at the network step.
- [ ] No target → only the self-slot; target is a party member → no target-slot update (separation invariant); target is self → no duplicate.
- [ ] Target changes take effect the same tick (`TargetSlotTracker`, RFR-3); a target that died or left is not sent after its removal.
- [ ] **Self position**: each tick, each Entered client gets one `SelfPositionUpdate` with its own entity id and committed position (×100, CR-NET-7.2 guard); none while its `ZoneSessionState` is Dead or Respawning; resumes the tick after `RespawnConfirmed`.
- [ ] Batch order and overflow drop order unchanged (`EntityHealthUpdate` 6th, `SelfPositionUpdate` 5th).
- [ ] Steady state allocates nothing per tick (GC measured over 100 ticks with 2 clients).
- [ ] No regression: existing `RUBatchOutboundStep`, relevance filter, party HP and `SelfResourceUpdate` tests pass.

---

## Implementation Notes

- Use `RelevanceFilter.BuildHealthUpdateSubMessages` and `TargetSlotTracker` (both exist, no tick caller today; see their doc comments). If `BuildHealthUpdateSubMessages` allocates a `List` per call, give it a reused buffer — do not add a per-tick allocation.
- `SelfPositionUpdate` reads the movement system's committed position (same source as `PositionBroadcastStep`).
- Client-side handling of the self-slot (ignore it; own HP from `SelfResourceUpdate`) is story 005.

---

## Out of Scope

- Story 005/006: client handlers.

---

## QA Test Cases

- **AC-1/2**: relevance set
  - Given: composed zone, clients A (party with C), B, mob M; A targets M
  - When: one tick runs
  - Then: A's batch: `EntityHealthUpdate(A)`, `EntityHealthUpdate(M)` with M's HP; B's batch: `EntityHealthUpdate(B)` only
  - Edge cases: A targets C (party) → only self-slot; A targets self → one self-slot entry; A targets B (non-party player) → B's HP sent
- **AC-3**: target change — A switches M → M2 in tick T: T's batch has M2, not M; M dies and leaves: no `EntityHealthUpdate(M)` after its removal tick
- **AC-4**: self position — A moved to (1.25, 0, −3.5): `SelfPositionUpdate(A, 125, 0, −350)`; A dead: none; after `RespawnConfirmed` at T: present from T+1
- **AC-5**: order/overflow — batch near 512 B: `EntityHealthUpdate` dropped before `SelfPositionUpdate`, per the documented order
- **AC-6**: allocation — 100 ticks steady state, GC 0 B
- **AC-7**: regression — suite green

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/EntityDisplay/EntityHealthSelfPositionProducer_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None (independent of 001–003)
- Unlocks: Story 006, Story 010
