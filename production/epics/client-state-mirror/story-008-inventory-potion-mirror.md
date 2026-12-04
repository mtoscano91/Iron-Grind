# Story 008: Inventory and Potion Mirror

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

## Context

**GDD**: `design/gdd/consumable-use-system.md` (Rules 3 and 5, EC-15), `design/gdd/inventory-system.md` (owner sync); TR-cui-010 (stock from pickups and buys)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-012, ADR-008 Amendment A1 item 1 (potion timers stay in `PotionClientCooldowns`; the presenter reads them)
**ADR Decision Summary**: `PotionClientCooldowns` (Combat UI story 005) already implements `ILocalPotionStateView` and exposes `SetStock`, `OnResult`, `OnRejected`, `OnZoneEntry`; this story feeds it from messages.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Plain C#.

**Control Manifest Rules (this layer)**:
- Required: stock changes only on `UseItemResult` or `SetStock` (Combat UI story 005)
- Forbidden: a second potion timer outside `PotionClientCooldowns`

---

## Acceptance Criteria

- [ ] **Bag**: `InventoryFullSync` (0xE121) and `InventorySlotUpdate` (0xE120) keep a client bag (slot → item, quantity); after each change the total per potion item is passed to `PotionClientCooldowns.SetStock` (a potion with no slot left → 0).
- [ ] **Result**: `UseItemResult` (0xE18F) calls `OnResult(requestId, itemId, newInventoryQuantity)`; its resource value goes to the resource mirror (story 006).
- [ ] **Rejected**: `UseItemRejected` (0xE190) calls `OnRejected` and passes the reason and item to the tap pipeline's feedback (the hook the harness fakes today).
- [ ] **Order**: a `UseItemResult` and the matching slot update arriving in either order leave the same stock.
- [ ] **Zone entry**: `OnZoneEntry()` is called on entry / reconnect; the bag is cleared until the next full sync.

---

## Implementation Notes

- Story 003 makes the zone send the slot updates (TD-118).
- The bag model here is only what the bar needs; the Inventory UI epic may extend it.

---

## Out of Scope

- Inventory screen (its own epic).

---

## QA Test Cases

- **AC Bag**: full sync with HP-S ×5 in two slots (3 + 2) → `GetStock(HP-S)` 5; slot update to 0 in one → 3; removing the item from both → 0.
- **AC Result / Rejected**: pending request → result keeps timer, stock = quantity; rejection → timer cleared (as in story 005 tests).
- **AC Order**: both orders → same final stock.
- **AC Zone entry**: entry → timers reset, bag empty, stock 0 until full sync.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/InventoryPotionMirror_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001, Story 003
- Unlocks: Story 012
