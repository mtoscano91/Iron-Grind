# Story 005: Zone Entry Reset and Session End

> **Epic**: Consumable Use
> **Status**: Complete (2026-11-26)
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06
> **Estimate**: 2 h (user decision 2026-11-26 at readiness; one listener class over the existing `ResetCharacter` / `ClearCharacter` / `NotifySessionEnded`)

## Context

**GDD**: `design/gdd/consumable-use-system.md` Rule 5.13, EC-9, EC-3 / EC-9 co-dependency; epic D3
**Requirement**: `TR-cus-003` (reset), `TR-cus-004` (dedup cleared on zone entry)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order; ADR-001 Amendment A1
**ADR Decision Summary**: Zone entry and reconnect are handled by the zone server's admission path before any gameplay request is dispatched for the new connection; clearing the character's dedup entries there means a restarted client counter cannot hit a cached result from before the disconnect (epic D3).

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#.

**Control Manifest Rules (this layer)**:
- Required: the reset happens before the first `UseItemRequest` of the new connection is dispatched
- Required: per-character state freed on session release (no unbounded growth)

---

## Acceptance Criteria

- [ ] **AC-1 Zone entry**: on `GrantSession` from admission (fresh entry), the character's HP and MP cooldowns are 0 and its `UseItemRequest` dedup entries are cleared (AC-CUS-18, Rule 5.13).
- [ ] **AC-2 Same-zone reconnect**: on `GrantSession` from the token reconnect path (same zone, session still held), both cooldowns reset to 0 and dedup entries are cleared, even though the zone did not change (EC-9).
- [ ] **AC-3 Reverted reconnect**: a reconnect reverted to the ghost (`GrantSession` for the ghost's connection, `ZoneEntryReclamation.RevertReboundToGhost`) resets the same state without exception; the next admission still starts with cooldowns 0.
- [ ] **AC-4 Session end**: `BeforeRelease` for the character's entity (logout or TTL expiry) calls `ConsumableUseService.NotifySessionEnded`: the cooldown store and the request cache drop the character.
- [ ] **AC-5 Others untouched**: another character's cooldowns and dedup entries are unchanged by any of the above.
- [ ] **AC-6 Unknown entity / fault**: `GrantSession` / `BeforeRelease` for an entity with no slot in the pool does nothing and does not throw; an exception inside either call is caught and logged (both interfaces forbid throwing).

---

## Implementation Notes

- **Hook (epic open item 3, user decision 2026-11-26 at readiness: option a — reset on `GrantSession`)**: new `ConsumableSessionListener` in `src/ServerLogic/ConsumableUse/`, implementing `IZoneSessionAuthority` and `IZoneSlotReleaseListener` — the shape of `GuardChainSessionAuthority` (takes `ZoneSlotPool` to map `EntityID` → `CharacterID`; both hooks pass an `EntityID`, the consumable state is keyed by `CharacterID`).
  - `GrantSession(clientId, entityId)`: reset the character's cooldowns (`ConsumableCooldowns.ResetCharacter`) and clear its UseItem dedup entries (`ShopRequestCache.ClearCharacter`). The cache is private to `ConsumableUseService`, so add one service method for this (e.g. `NotifySessionStarted(CharacterID)`, mirroring `NotifySessionEnded`) and have the listener call it.
  - `GrantSession` runs on admission, token reconnect and the revert to ghost, always right after `SessionReady`; the client sends requests only after receiving `SessionReady`, so the reset precedes any `UseItemRequest` of the new connection. The revert reset is harmless: the ghost has no live client.
  - `BeforeRelease(entityId)`: `ConsumableUseService.NotifySessionEnded(charId)` (pool lookups still succeed during `BeforeRelease`).
  - Unknown entity (no slot) → no-op; any exception caught and logged.
- `ZoneEntryCompletion`, `ZoneEntryReclamation` and `IZonePlayerEntryListener` are not changed (token reconnect deliberately skips the entry listener so Movement / Skill / Party do not re-run).
- The `CompositeZoneSessionAuthority` (`SetSessionAuthority` takes one authority) and the release-listener registration are Story 006; the composition tests that pin release-listener counts (`DeathAndRespawn_Composition_tests.cs`, `PartySystem_Composition_tests.cs`) change there.
- Hotbar assignments are not touched (they don't exist server-side — epic D2).

## Performance

No heap allocation per `GrantSession` / `BeforeRelease` (pool lookup plus the existing reset / clear methods); both run once per admission, reconnect or release, not per tick.

---

## Out of Scope

- Story 006: `CompositeZoneSessionAuthority`, registering the listener as session authority and release listener in the zone server.
- `lastSeenUseItemRequestId` (epic D3, AC-CUS-32).

---

## QA Test Cases

*Refined at `/story-readiness` 2026-11-26.* Drive `ConsumableSessionListener` directly with a real `ZoneSlotPool`, `ConsumableCooldowns` and `ConsumableUseService` (Story 003 fakes for inventory / stats / items), the way the `GuardChainSessionAuthority` tests do.

- **AC-1**: start HP + MP cooldowns and cache a UseItem result for char A; `GrantSession(client, A)` → both cooldowns inactive, same requestId handled as new (not a replay).
- **AC-2**: as AC-1 with a second `GrantSession` for A from a different clientId (reconnect) after new cooldowns and a new cached result → cooldowns 0, cache cleared.
- **AC-3**: `GrantSession` for the ghost's (original) clientId after a reconnect → no exception, state reset; a following `GrantSession` (next admit) → cooldowns 0.
- **AC-4**: `BeforeRelease(A)` → cooldown store and cache hold no state for A (internal count, or a new request runs as new with no warning).
- **AC-5**: char B with active cooldown and cached result through all of the above → unchanged.
- **AC-6**: `GrantSession` / `BeforeRelease` for an EntityID with no slot → no throw, A and B unchanged; a service that throws inside → caught, `LogAssert` on the error.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_ZoneEntry_tests.cs` — must exist and pass

**Status**: [x] Created — 17 [Test], passing (suite 9152/9153, 2026-11-26; the 1 failure is flaky TD-117)

---

## Dependencies

- Depends on: Story 002 (cooldowns), Story 003 (request cache instance)
- Unlocks: Story 006

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 6/6 passing
**Deviations** (advisory): `ConsumableSessionListener` takes the new `IConsumableSessionState` (implemented by `ConsumableUseService`) instead of the concrete service, added at code review so the AC-6 fault path and the started/ended routing are testable; Story 006 still passes the service. Test file lives in `tests/EditMode/ConsumableUse/` (project convention) rather than `tests/integration/`. Doc-only edits in `ConsumableCooldowns.cs`.
**Test Evidence**: Integration: `tests/EditMode/ConsumableUse/ConsumableUse_ZoneEntry_tests.cs` (17 tests); full EditMode suite 9152/9153 (13:53:13Z; 1 unrelated flaky TD-117)
**Code Review**: Complete (`/code-review` 2026-11-26, APPROVED WITH SUGGESTIONS, all applied)
