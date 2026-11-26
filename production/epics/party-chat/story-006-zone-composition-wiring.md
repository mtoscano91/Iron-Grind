# Story 006: Zone Composition Wiring

> **Epic**: Party Chat
> **Status**: Complete
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06
> **Estimate**: 3 h

## Context

**GDD**: `design/gdd/party-chat.md` Overview (event-driven, no tick budget), CR-PC-4 storage
**Requirement**: `TR-pc-006`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order
**ADR Decision Summary**: Each request type is registered with the inbound dispatcher with its delivery class and hold flag; `PartyChatRequest` is R-OD, not held, body up to 386 bytes; per-connection inbox bounds already sized for chat.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — composition in the existing zone server root.

**Control Manifest Rules (this layer)**:
- Required: composition in the zone composition root, dependencies injected
- Forbidden: singletons / static service locators for the chat service

---

## Acceptance Criteria

- [ ] **AC-1 Registration**: a new `PartyChatInboundRegistration.Register(dispatcher, service)` registers `PartyChatRequest` with the inbound dispatcher as `InboundRequestDescriptor(PartyChatRequest.MessageTypeId, RpcTypeTag.PartyChatRequest, heldDuringIrreversibleWrite: false, maxBodyBytes: (ushort)PartyChatRequest.MaxBodySize)` (R-OD, not held, 386) routed to `PartyChatService.HandleRequest`; a request reaching the dispatcher reaches the service. Null arguments throw `ArgumentNullException`; it does not call `Seal()`.
- [ ] **AC-2 Composition**: the zone composes exactly one `PartyChatService` from: `new PartyRegistryChatReader(_partyRegistry)`, `_owner.PersistenceService` (as `ICharacterNameLookup`), `new PoolPartyClientResolver(_partyRegistry, pool, outbox)`, the zone's R-OD outbox, and `new PartyChatThrottle(clock, rateMax, windowSeconds)` where `clock = _owner.NpcShopClockOverride ?? _owner._clock` (as `ConsumableCooldowns`). `rateMax` / `windowSeconds` are `PARTY_CHAT_RATE_MAX_DEFAULT` (5) / `PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT` (10.0) unless an internal test override is set (same pattern as `PartySystemConfigOverride`; decided 2026-11-26 — a config asset is out of scope). The service, throttle and listener are exposed as internal properties (null before S5). No tick step is added.
- [ ] **AC-3 Session end**: a new `PartyChatSessionListener : IZoneSlotReleaseListener` (ctor `(PartyChatThrottle, ZoneSlotPool)`, null → `ArgumentNullException`) maps the entity to its character via `pool.TryGetPlayer` in `BeforeRelease` and calls `PartyChatThrottle.Release(character)`; an entity with no player slot (unknown, mob) is ignored; it never throws (an exception is caught and logged with `Debug.LogError`, `ReleaseFailed`). It is added to **both** `CompositeZoneSlotReleaseListener` variants in `ZoneServerComposition` (with and without Death and Respawn), before `sessionAuthority` (Combat stays last). No session-grant hook: Ghost / reconnect does not release, so the throttle window carries across a reconnect (intended).
- [ ] **AC-4 Guard chain**: a new `RpcTypeTag.PartyChatRequest = 18` is added and listed in `CrossCuttingRpcGuardChain.GetRequiredTickGap`'s gap-0 (unlimited) group: the guard chain applies session-ready and ownership to `PartyChatRequest` but no rate limit; `PartyChatThrottle` (CR-PC-4) owns the chat limit. Closes epic open item 6. The existing every-member enum test covers the new tag.
- [ ] **AC-5 Size bound**: a `PartyChatRequest` with a 386-byte body (`MaxBodySize` = 2-byte length prefix + 384 text bytes) is handled; a 387-byte body is dropped by the dispatcher's existing bound (malformed anomaly, detail "body longer than MaxBodyBytes of its type") and the handler is not called.

---

## Implementation Notes

- Follow Consumable Use Story 006 (`ConsumableUse` zone composition) and `PartyInboundRegistration` for the registration shape.
- Wall clock: whatever the zone already passes to `ConsumableCooldowns` (seconds as `double`).
- Session-end hook: reuse the zone's existing session-end fan-out; add a listener, don't add a new event.
- Readiness fixes 2026-11-26: model `PartyChatSessionListener` on `ConsumableSessionListener` (release half only) and `PartyChatInboundRegistration` on `ConsumableUseInboundRegistration`. Build it in a `BuildPartyChat(dispatcher, wiring, outbox)` helper called after `BuildPartyWiring` (needs `_partyRegistry`). The service has no log seam: it logs through `Debug.LogWarning` (Story 005).
- New files: `src/ServerLogic/PartyChat/PartyChatInboundRegistration.cs`, `src/ServerLogic/PartyChat/PartyChatSessionListener.cs` (+ .meta). Edited: `RpcTypeTag.cs`, `CrossCuttingRpcGuardChain.cs`, `ZoneServerComposition.cs`.

---

## Out of Scope

- Story 007: end-to-end with admitted clients.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: build the zone rig used by Consumable Use Story 006 tests; inject a `PartyChatRequest` frame for a party member → `PartyChatMessage` in the outbox. Registration unit: null dispatcher / null service → `ArgumentNullException`; descriptor has the tag, not held, MaxBodyBytes 386.
- **AC-2**: composed rig exposes the service and throttle (non-null); throttle `RateMax` 5 / `WindowSeconds` 10 by default, override values when the test override is set; tick step list unchanged versus before (count / types).
- **AC-3**: relays for A, release A's slot (logout / TTL expiry) → throttle `TrackedCharacterCount` drops by 1; ghost A without release → still tracked; listener unit: unknown entity → no call, no throw; throwing throttle path → `ReleaseFailed` logged (LogAssert), no throw; null ctor arguments throw.
- **AC-4**: `IsRateLimited(RpcTypeTag.PartyChatRequest)` is false; 5 valid chat requests in the same tick through the dispatcher → all 5 relayed (none `RejectedRateLimited`).
- **AC-5**: 386-byte body → handled; 387-byte body → dropped (LogAssert on the malformed anomaly), handler not called.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_Composition_tests.cs` — must exist and pass

**Status**: [x] Created and passing (27 tests)

---

## Dependencies

- Depends on: Stories 003, 004, 005
- Unlocks: Story 007

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 5/5 passing (all automated, `tests/EditMode/PartyChat/PartyChat_Composition_tests.cs`, 27 tests)
**Deviations**: Advisory — `PartyChatSessionListener` takes `IPartyChatSessionState` (new interface, implemented by `PartyChatThrottle`) instead of `PartyChatThrottle` (code-review S7; enables the ReleaseFailed test). Four existing composition tests updated for the new listener/service (DeathAndRespawn_Composition, PartySystem_Composition ×2, ZoneServer_CompositionWiring).
**Test Evidence**: Integration: `tests/EditMode/PartyChat/PartyChat_Composition_tests.cs`; suite `-testCategory "!Database"` 9375/9375 (2026-11-26 19:36:10Z)
**Code Review**: Complete — APPROVED WITH SUGGESTIONS; all 7 suggestions applied.
