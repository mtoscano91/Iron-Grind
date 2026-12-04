# Story 008: Inventory and Potion Mirror

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (Client code)
> **Type**: Logic
> **Manifest Version**: 2026-11-27
> **Estimate**: S (3–4 h; same shape as story 006)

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

- [x] **Bag**: `InventoryFullSync` (0xE121) replaces the whole client bag; `InventorySlotUpdate` (0xE120) replaces the listed slots (slot index → `ItemId`, `Quantity`; `ItemID.None` or quantity ≤ 0 = empty slot). After each message, for every potion in `PotionCatalog.Ordered` (story 005) whose bag total changed, `PotionClientCooldowns.SetStock(item, total)` is called (no slot left → 0). Items that are not potions never reach `SetStock`.
- [x] **Result**: `UseItemResult` (0xE18F) calls `PotionClientCooldowns.OnResult(requestId, itemId, newInventoryQuantity)` and `ClientResourceMirror.ApplyItemRestore(effectType, newResourceValue)`, where `effectType` is the item's `ConsumableData.EffectType` from `IItemDatabase`: HP restore → `CurrentHP`, MP restore → `CurrentMP`. The resource value is applied even when the request id is unknown (it is server-authoritative, GDD consumable-use EC on reassignment); an item with no consumable data changes no resource and logs one warning.
- [x] **Rejected**: `UseItemRejected` (0xE190) raises `event Action<uint, UseItemRejectedReason> LocalUseItemRejected` (the shape of `SkillBarPresenter.OnUseItemRejected`; story 012 wires it). The mirror never calls `PotionClientCooldowns.OnRejected`: `ActionBarTapPipeline.OnUseItemRejected` does, exactly once, and supplies the item for the feedback.
- [x] **Order**: a `UseItemResult` and the matching `InventorySlotUpdate` (bag total after the update = `NewInventoryQuantity`) arriving in either order leave the same `GetStock` value.
- [x] **Zone exit**: on `IClientZoneExitListener.OnZoneExit` the mirror clears the bag, calls `SetStock(item, 0)` for every potion in `PotionCatalog.Ordered`, and calls `PotionClientCooldowns.OnZoneEntry()` (timers and pending requests reset; every entry and reconnect follows an exit). Stock reads 0 until the next full sync.
- [x] **Malformed**: a body any decoder rejects is ignored, with one warning per message type (as in stories 006 and 007); state is unchanged.

**Readiness decisions (2026-12-04, user):** the rejection is routed through the tap pipeline (the mirror only raises an event), and the resource value of a `UseItemResult` is applied even for an unknown request id.

---

## Implementation Notes

- Story 003 makes the zone send the slot updates (TD-118).
- The bag model here is only what the bar needs; the Inventory UI epic may extend it.
- `ClientResourceMirror` (story 006) gains `ApplyItemRestore(EffectType, int)`. It is the only change to that class. Last message wins against `SelfResourceUpdate` and snapshots.
- The handlers are registered with `ClientMessageDispatcher.Register(MessageTypeId, handler)` and decoded with `InventoryFullSyncCodec.TryReadBody`, `InventorySlotUpdateCodec.TryReadBody`, `UseItemResult.TryRead` and `UseItemRejected.TryRead`. Story 012 wires the registrations and events.
- The bag is a fixed array of `InventoryConstants.INVENTORY_SLOT_COUNT` slots. Decoding uses a preallocated entry buffer, so a message allocates nothing.

---

## Out of Scope

- Inventory screen (its own epic).

---

## QA Test Cases

- **AC Bag**: full sync with HP-S ×5 in two slots (3 + 2) → `GetStock(HP-S)` 5; slot update to 0 in one → 3; removing the item from both → 0.
- **AC Bag (non-potion)**: a slot holding a non-potion item → no `SetStock` for it.
- **AC Result**: pending request, HP-S, result (value 180, quantity 4) → timer kept, `GetStock` 4, `CurrentHP` 180. An MP potion sets `CurrentMP`. An unknown requestId leaves the stock and still sets HP.
- **AC Rejected**: the event is raised with (requestId, reason), and `PotionClientCooldowns` still has the request pending (the mirror did not call `OnRejected`).
- **AC Order**: both orders → same final stock.
- **AC Zone exit**: after exit the timers are 0, the bag is empty and every potion's `GetStock` is 0; a full sync after that restores the stock.
- **AC Malformed**: a short body for each of the four types → one warning per type, state unchanged.

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/ClientStateMirror/InventoryPotionMirror_tests.cs` — must exist and pass

**Status**: [x] Created, 31 tests passing (suite !Database 10231/10231, 2026-12-04)

---

## Dependencies

- Depends on: Story 001, Story 003, Story 005 (`PotionCatalog`), Story 006 (`ClientResourceMirror`), all Complete
- Unlocks: Story 012

---

## Completion Notes
**Completed**: 2026-12-04
**Criteria**: 6/6 passing (all automated, `InventoryPotionMirror_tests.cs` 31 tests)
**Deviations** (advisory, accepted):
- A full sync sets every potion's stock (a complete snapshot, also over a stock a result set earlier); only a slot update is limited to potions whose bag total changed. The mirror tracks the last bag total per potion, not the stock, so a result ahead of its slot update is not undone by an unrelated update.
- An entry whose slot index is outside the bag is skipped with one warning — not in the ACs; the codec leaves this check to the client.
- A full sync with a wrong count byte also gets `InventoryFullSyncCodec`'s own warning, each time, besides the mirror's one-per-type warning (documented in the class remarks).
**Test Evidence**: Logic — `tests/EditMode/ClientStateMirror/InventoryPotionMirror_tests.cs`
**Code Review**: Complete (`/code-review` 2026-12-04, APPROVED WITH SUGGESTIONS, all applied)
