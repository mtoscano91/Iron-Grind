# Story 006: Zone Composition Wiring

> **Epic**: Consumable Use
> **Status**: Complete
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06
> **Estimate**: 3 h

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

- [ ] **AC-1 Composed**: the zone server composition builds the cooldown store (`ConsumableCooldowns`), a dedicated UseItem request cache (a second `ShopRequestCache` instance, not the shop's `ShopRequestCache`), the production `IConsumableStats` adapter over `CharacterStats`, the use service (`ConsumableUseService`) and `ConsumableSessionListener`, and exposes them for tests as internal getters (as `SessionAuthority` and the shop pieces are). The UseItem cache getter and `ShopRequestCache` return different instances.
- [ ] **AC-2 Registered**: `UseItemRequest` is registered with the inbound dispatcher (codec + handler), classified R-OD request, held during irreversible write; a request for a character with an irreversible write in flight is held and then processed.
- [ ] **AC-3 Guarded**: a `UseItemRequest` from a connection that does not own the sender entity, or before session ready, is dropped by the guard chain (no reply, no state change).
- [ ] **AC-4 Listeners**: a new `CompositeZoneSessionAuthority` (implements `IZoneSessionAuthority`; calls its members in order, `GuardChainSessionAuthority` first, then `ConsumableSessionListener`) is set on `EntryCompletion` and `Reclamation` in place of the bare guard-chain authority, so admit, token reconnect and revert to ghost reach both. The `SessionAuthority` getter keeps the type `GuardChainSessionAuthority`; the composite gets its own getter. `ConsumableSessionListener` is added to both `CompositeZoneSlotReleaseListener` branches (with and without death-and-respawn), so a slot release calls `NotifySessionEnded` once. Existing tests that build `CompositeZoneSlotReleaseListener` or rely on the session-authority wiring (AutoAttack, Movement, Party composition tests, zone-entry / reconnect tests) still pass; any that break are updated.
- [ ] **AC-6 Stats adapter**: the production `IConsumableStats` adapter forwards `ApplyRegen` / `ApplyManaRegen` to `CharacterStats` and reads current HP / MP; `GetMaxHP` / `GetMaxMP` read `GetEffectiveStat(MaxHP / MaxMP)` (int-schema stats; not `GetEffectiveStatFloat`, which throws for int stats) and widen to float.
- [ ] **AC-5 No regression**: the full EditMode suite (`-testCategory "!Database"`) passes.

---

## Implementation Notes

- Follow NPC Shop Story 009 (`NpcShopInboundRegistration`, composition getters) and `ZoneInstancingWiring`.
- Register `UseItemRequest` with `MaxBodyBytes = UseItemRequest.BodySize` (9): the dispatcher drops longer bodies and passes the codec exactly the bytes after the envelope (`InboundRequestDispatcher.cs` ~635; Story 001 code review 2026-11-26), so the strict codec relies on this.
- Guard chain: `UseItemRequest` needs an `RpcTypeTag` entry like the shop requests; per-character 10/s is the request cache's (Story 003), so no guard-chain rate tag (ADR-014 note on `UseItemRequest`).
- Session authority today: `ZoneServerComposition.cs` ~2295-2298 builds `GuardChainSessionAuthority` and passes it to `EntryCompletion.SetSessionAuthority` / `Reclamation.SetSessionAuthority` (one authority each). Wrap it with `ConsumableSessionListener` in `CompositeZoneSessionAuthority` (guard chain first, so the connection is session-ready before cooldowns reset). Keep `GuardChainSessionAuthority` in the release composite as it is; add `ConsumableSessionListener` there too.
- Death-state reader: the service needs `IPlayerDeathStateReader`. Pass the composition's existing `ForwardingPlayerDeathStateReader` (`_deathReader`, exposed as `DeathStateReader`), as the other consumers of the reader do; it covers both the with- and without-death-and-respawn branches.
- Stats adapter: new class over `CharacterStats` in `src/ServerLogic/ConsumableUse/` (name like `CharacterStatsConsumableStats`), following the existing `CharacterStats*` adapters (e.g. `CharacterStatsZoneEntityStatReader`).

## Performance

No per-tick cost from this story: composition runs once at zone startup; the per-request handler cost is Story 003's (allocation-free path). The session-authority composite adds one interface call per grant.

---

## Out of Scope

- Story 007: the end-to-end test over the real admission path.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

*Refined at `/story-readiness` 2026-11-26.*

- **AC-1**: build the composition → cooldowns, UseItem cache, stats adapter, service, session listener getters non-null; UseItem cache is not the same instance as `ShopRequestCache`.
- **AC-2**: dispatcher lookup for the type → R-OD, held = true, max body 9; begin an irreversible write, send a request → not processed; complete the write → processed, result sent.
- **AC-3**: stranger connection / not-ready connection → no reply, inventory unchanged, no cooldown started.
- **AC-4**: `CompositeZoneSessionAuthority` unit tests: grant calls members in order (guard chain, then listener); null member / null array rejected in ctor. Composition: cooldown started, then admit (grant) → cooldown cleared; token reconnect → cleared; slot release → service state cleared (next use not rejected as duplicate). Both release-composite branches (with / without death-and-respawn) include the listener.
- **AC-6**: adapter over a real `CharacterStats`: restore clamps to max; `GetMaxHP` / `GetMaxMP` return the int effective stat as float, no throw.
- **AC-5**: suite run result recorded at `/story-done`.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_Composition_tests.cs` — must exist and pass

**Status**: [x] Created and passing

---

## Dependencies

- Depends on: Stories 003, 004, 005
- Unlocks: Story 007

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 6/6 passing
**Deviations** (advisory): AC-4 admit / token reconnect are exercised by calling the authority held by `EntryCompletion` / `Reclamation` directly (field identity + grant), not through a real admission; revert to ghost shares the reclamation authority and has no separate test — the real admission path is Story 007. Test file lives in `tests/EditMode/ConsumableUse/` (project convention) rather than `tests/integration/`. Files outside the story list, all required: `RpcTypeTag.cs` (`UseItemRequest = 17`), `CrossCuttingRpcGuardChain.cs` (unlimited case), and count / order updates in `DeathAndRespawn_Composition_tests.cs`, `PartySystem_Composition_tests.cs`, `ZoneServer_CompositionWiring_tests.cs`.
**Test Evidence**: Integration: `tests/EditMode/ConsumableUse/ConsumableUse_Composition_tests.cs` (18 tests); full EditMode suite `-testCategory "!Database"` 9171/9171 (14:25:33Z)
**Code Review**: Complete (`/code-review` 2026-11-26, APPROVED WITH SUGGESTIONS, all applied)
