# Story 003: Server Layout Messages — SetActionBarLayout Handler and ActionBarLayout Push

> **Epic**: Combat UI (Action Bar)
> **Status**: Ready
> **Layer**: Presentation (ServerLogic code)
> **Type**: Integration
> **Manifest Version**: 2026-11-27

## Context

**GDD**: `design/quick-specs/action-bar-layout-save-2026-11-30.md` rules 4–5; `design/gdd/combat-ui.md` EC-CUI-10, CR-CUI-11; `design/gdd/networking-channel-contract.md` Action Bar rows
**Requirement**: `TR-cui-007`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order (row `SetActionBarLayout`: R-OD, request, no dedup); ADR-004: NGO
**ADR Decision Summary**: Inbound requests are decoded off-tick and applied on the tick in arrival order; R-OD ordered delivery makes the full-state replace last-wins.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Server-only.

**Control Manifest Rules (this layer)**:
- Required: register through the existing inbound dispatch (`NetworkingCoreInboundRegistration` pattern); outbound via `IClientMessageOutbox` to the owning client only
- Forbidden: dedup cache for this message; any DB write triggered by it (edits ride the normal saves)

---

## Acceptance Criteria

- [ ] A valid `SetActionBarLayout` replaces the character's in-memory layout (accepted while Alive, Dead, Respawning, in town and in combat).
- [ ] Invalid slots (story 002 validation rules) become Empty, the rest are applied, and the server sends `ActionBarLayout` with the corrected layout to that client only.
- [ ] A malformed body (length ≠ 41) is dropped with a malformed-message log; the layout is unchanged.
- [ ] More than `LAYOUT_MESSAGES_PER_SECOND_MAX` (4) per character per second: extras are dropped silently.
- [ ] `ActionBarLayout` is sent at zone entry and on reconnect, after `InventoryFullSync`.
- [ ] No database write happens because of this message.

---

## Implementation Notes

- Rate limit: a per-character sliding one-second window, like the Party Chat throttle (story 003 of that epic) but silent; the 4/s value is a server config constant.
- The push ordering after `InventoryFullSync` matters: the client needs bag contents to show potion stock.

---

## Out of Scope

- Client receive / apply (Client State Mirror epic) and client debounce (story 006).

---

## QA Test Cases

- **AC-1 Apply**: Given an admitted character; When a valid layout arrives (also while Dead, and in the town hub); Then the store holds it; no outbound message.
- **AC-2 Correct**: Given a layout with another class's skill in S2; Then S2 Empty in the store and one `ActionBarLayout` to the sender (none to other clients).
- **AC-3 Malformed**: Given a 40-byte body; Then store unchanged, one malformed log.
- **AC-4 Rate limit**: Given 10 messages within 1 s (injectable clock); Then exactly the first 4 applied. Edge: 4 at t=0, 4 at t=1.01 s → all 8 applied.
- **AC-5 Push**: Given zone entry and a same-zone reconnect; Then `ActionBarLayout` is sent once each, after `InventoryFullSync` (outbox order).
- **AC-6 No DB**: Given the persistence fake; Then no save call is made by the handler.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/CombatUI/ActionBarLayout_ServerMessages_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001, Story 002
- Unlocks: None (client side in the Client State Mirror epic)
