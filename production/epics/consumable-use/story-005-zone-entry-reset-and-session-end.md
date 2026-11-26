# Story 005: Zone Entry Reset and Session End

> **Epic**: Consumable Use
> **Status**: Ready
> **Layer**: Feature
> **Type**: Integration
> **Manifest Version**: 2026-11-06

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

- [ ] **AC-1 Zone entry**: on admission of a character to the zone (fresh entry), its HP and MP cooldowns are 0 and its `UseItemRequest` dedup entries are cleared (AC-CUS-18, Rule 5.13).
- [ ] **AC-2 Same-zone reconnect**: on the token reconnect path (same zone, session still held), both cooldowns reset to 0 and dedup entries are cleared, even though the zone did not change (EC-9).
- [ ] **AC-3 Reverted reconnect**: a reconnect that is reverted to the ghost (NPC Shop Story 010 path) leaves state consistent — no exception, and the next admitted connection still starts with cooldowns 0.
- [ ] **AC-4 Session end**: when the character's session is released (logout or TTL expiry), the cooldown store and the request cache drop the character (`NotifySessionEnded`).
- [ ] **AC-5 Others untouched**: another character's cooldowns and dedup entries are unchanged by any of the above.

---

## Implementation Notes

- **Hook (epic open item 3)**: there is no single ZoneEntry signal. Candidates: the admit step in `ZoneEntryCompletion` and the reconnect / revert path where `GuardChainSessionAuthority.GrantSession` is called (Story 010 of NPC Shop added `SetSessionAuthority` and the grant in `RevertReboundToGhost`). Prefer one small listener interface (e.g. `IZoneEntryListener` with `OnCharacterEntered(charId)`) called from both places over two ad-hoc calls; decide at readiness.
- Session release: register a release listener the way `NpcShopSlotReleaseListener` / `GuardChainSessionAuthority` do; the composition tests that pin release-listener counts (`DeathAndRespawn_Composition_tests.cs`, `PartySystem_Composition_tests.cs`) change in Story 006.
- Hotbar assignments are not touched (they don't exist server-side — epic D2).

---

## Out of Scope

- Story 006: composing the listener into the zone server.
- `lastSeenUseItemRequestId` (epic D3, AC-CUS-32).

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: start HP + MP cooldowns and cache a result for char A; run admission → cooldowns 0, same requestId → `New`.
- **AC-2**: same through the token reconnect path → cooldowns 0, cache cleared.
- **AC-3**: reconnect then revert to ghost → no exception; next admit → cooldowns 0.
- **AC-4**: release A → cooldown store and cache have no state for A (internal count or `New` with no warning).
- **AC-5**: char B with active cooldown and cached result through all of the above → unchanged.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/ConsumableUse/ConsumableUse_ZoneEntry_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 002 (cooldowns), Story 003 (request cache instance)
- Unlocks: Story 006
