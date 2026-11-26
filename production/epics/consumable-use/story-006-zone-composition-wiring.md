# Story 006: Zone Composition Wiring

> **Epic**: Consumable Use
> **Status**: Ready
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/consumable-use-system.md` Interactions table
**Requirement**: `TR-cus-007` (composition)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order; ADR-011: Async Persistence and the Tick Loop
**ADR Decision Summary**: `UseItemRequest` is registered with the zone's inbound dispatcher as an R-OD request marked held during an irreversible write (ADR-014 row 9, ADR-011): while the character's irreversible write is in flight, the request waits and is then processed in arrival order.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C# composition in the zone server.

**Control Manifest Rules (this layer)**:
- Required: one composition root; dependencies injected; no singletons
- Required: request passes the RPC guard chain (session ready → rate limit → ownership) before the dispatcher

---

## Acceptance Criteria

- [ ] **AC-1 Composed**: the zone server composition builds the cooldown store, the UseItem request cache, the use service and the zone-entry / release listeners, and exposes them for tests (as `SessionAuthority` and the shop pieces are).
- [ ] **AC-2 Registered**: `UseItemRequest` is registered with the inbound dispatcher (codec + handler), classified R-OD request, held during irreversible write; a request for a character with an irreversible write in flight is held and then processed.
- [ ] **AC-3 Guarded**: a `UseItemRequest` from a connection that does not own the sender entity, or before session ready, is dropped by the guard chain (no reply, no state change).
- [ ] **AC-4 Listeners**: the zone-entry listener is called on admit and token reconnect; the release listener is registered; the pinned release-listener counts in the existing composition tests are updated.
- [ ] **AC-5 No regression**: the full EditMode suite (`-testCategory "!Database"`) passes.

---

## Implementation Notes

- Follow NPC Shop Story 009 (`NpcShopInboundRegistration`, composition getters) and `ZoneInstancingWiring`.
- Register `UseItemRequest` with `MaxBodyBytes = UseItemRequest.BodySize` (9): the dispatcher drops longer bodies and passes the codec exactly the bytes after the envelope (`InboundRequestDispatcher.cs` ~635; Story 001 code review 2026-11-26), so the strict codec relies on this.
- Guard chain: `UseItemRequest` needs an `RpcTypeTag` entry like the shop requests; per-character 10/s is the request cache's (Story 003), so no guard-chain rate tag (ADR-014 note on `UseItemRequest`).

---

## Out of Scope

- Story 007: the end-to-end test over the real admission path.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: build the composition → getters non-null.
- **AC-2**: dispatcher lookup for the type → R-OD, held = true; begin an irreversible write, send a request → not processed; complete the write → processed, result sent.
- **AC-3**: stranger connection / not-ready connection → no reply, inventory unchanged.
- **AC-4**: count of release listeners = previous + 1; admission calls the entry listener once.
- **AC-5**: suite run result recorded at `/story-done`.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_Composition_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Stories 003, 004, 005
- Unlocks: Story 007
