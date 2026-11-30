# Story 003: Server Layout Messages — SetActionBarLayout Handler and ActionBarLayout Push

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete
> **Layer**: Presentation (ServerLogic code)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: 3–4 h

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
- [ ] `ActionBarLayout` is sent once at zone entry and once on reconnect, right after `SessionReady`, and after the `InventoryFullSync` whenever that sync is sent in the same entry (TD-118: the live zone does not compose `OwnerInventorySyncSender` yet — the order is proven with the sender composed in the test).
- [ ] No database write happens because of this message.

---

## Implementation Notes

- Rate limit: a per-character sliding one-second window, like the Party Chat throttle (story 003 of that epic) but silent; the 4/s value is a server config constant.
- The push ordering after `InventoryFullSync` matters: the client needs bag contents to show potion stock.
- Push mechanism (user decision 2026-11-30, story readiness): a responder that wraps the zone entry responder and sends `ActionBarLayout` right after `SessionReady`, like `SkillCooldownSnapshotResponder` (`src/ServerLogic/SkillSystem/`). It does not wait for TD-118: `OwnerInventorySyncSender` stays in the Client State Mirror epic. Once that sender is composed, it must run before the layout responder. Under an open enhancement hold the full sync is deferred, so the layout arrives first. That is accepted: the client refreshes potion stock when the deferred sync arrives (story 004 slot state).
- Runtime validation reuses `ActionBarLayoutResolver.Resolve` (story 002) with the character's current class, level and bag. A corrected client message logs **one** line with the correction count, not one warning per slot (a spamming client is capped at 4/s).
- Clear the rate-limit window state of a character when its session is released.

---

## Performance

No tick-budget impact expected: at most 4 decodes and validations of a 41-byte layout per character per second (no allocation beyond the decoded layout), plus one 51-byte push per zone entry or correction.

---

## Out of Scope

- Client receive / apply (Client State Mirror epic) and client debounce (story 006).

---

## QA Test Cases

- **AC-1 Apply**: Given an admitted character; When a valid layout arrives (also while Dead, and in the town hub); Then the store holds it; no outbound message.
- **AC-2 Correct**: Given a layout with another class's skill in S2; Then S2 Empty in the store and one `ActionBarLayout` to the sender (none to other clients).
- **AC-3 Malformed**: Given a 40-byte body; Then store unchanged, one malformed log.
- **AC-4 Rate limit**: Given 10 messages within 1 s (injectable clock); Then exactly the first 4 applied. Edge: 4 at t=0, 4 at t=1.01 s → all 8 applied.
- **AC-5 Push**: Given zone entry and a same-zone reconnect; Then `ActionBarLayout` is sent once each, after `SessionReady`; with `OwnerInventorySyncSender` composed in the test and no hold open, after `InventoryFullSync` (outbox order).
- **AC-6 No DB**: Given the persistence fake; Then no save call is made by the handler.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: `tests/EditMode/CombatUI/ActionBarLayout_ServerMessages_tests.cs` — must exist and pass

**Status**: [x] Created and passing (19 + 10 composition tests in `tests/EditMode/CombatUI/ActionBarLayout_Composition_tests.cs`; suite !Database 9476/9476, 2026-11-30)

---

## Dependencies

- Depends on: Story 001, Story 002
- Unlocks: None (client side in the Client State Mirror epic)

---

## Completion Notes
**Completed**: 2026-11-30
**Criteria**: 6/6 passing (none deferred)
**Deviations**: Advisory only — (1) the layout push follows the cooldown snapshot (still after SessionReady and after any InventoryFullSync composed inside it; the SkillCooldownSnapshotResponder hook the story names); (2) a sender with no registered class gets the held layout pushed back, logged once (added at code review); (3) Database test category not re-run after the resolver refactor (non-DB resolver tests pass).
**Test Evidence**: Integration — `tests/EditMode/CombatUI/ActionBarLayout_ServerMessages_tests.cs` (19) + `tests/EditMode/CombatUI/ActionBarLayout_Composition_tests.cs` (10); suite !Database 9476/9476.
**Code Review**: Complete — `/code-review` 2026-11-30 CHANGES REQUIRED → fixed (composition tests, release-listener tests, no-class path push + log once, AC-6 counting record store, fault / limit tests, resolver `logFor`). LP-CODE-REVIEW / QL-TEST-COVERAGE gates skipped (lean).
