# Story 003: Zone Inventory Sync to the Owning Client (TD-118)

> **Epic**: Client State Mirror
> **Status**: Complete (2026-12-04)
> **Layer**: Presentation (ServerLogic fix)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: M (TD-118 size; set at `/story-readiness` 2026-12-04)

## Context

**GDD**: `design/gdd/inventory-system.md` (owner sync), `design/gdd/consumable-use-system.md` AC-1, `design/gdd/npc-shop.md`; TR-cui-010 (stock from pickups and purchases)
**Requirement**: `TR-cui-010`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-010 (event messaging), ADR-001 (irreversible writes commit before broadcast — the sync hold)
**ADR Decision Summary**: Bag changes go to the owning client as `InventorySlotUpdate` (0xE120); for irreversible writes the update is held until the write commits.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Server composition only.

**Control Manifest Rules (this layer)**:
- Required: composition happens in `ZoneServerComposition`; senders are injected, no singletons
- Forbidden: a slot update for an irreversible write sent before the commit (ADR-001)

---

## Acceptance Criteria

- [x] **Composed**: `OwnerInventorySyncSender` (Inventory Story 012) and its `IOwnerInventorySyncHold` are built in `ZoneServerComposition`, so a bag change in a live zone sends `InventorySlotUpdate` to the owning client.
- [x] **Full sync on entry**: the sender is composed as an entry-responder decorator inside `ActionBarLayoutEntryResponder` (built before `BuildActionBarLayout` wraps the entry responder), calling `OnSessionReadySent`; on zone entry the owning client receives one `InventoryFullSync` (0xE121) after `SessionReady` and before `ActionBarLayout`.
- [x] **Disconnect and teardown**: a disconnect calls `OnClientDisconnected` (a later bag change for that character sends nothing to the old client), and the sender is disposed with the zone (a bag change after disposal sends nothing).
- [x] **Consumable Use AC-1**: `ConsumableUse_EndToEnd_tests` AC-1 asserts the slot update (the deferred clause; `LastSlotUpdate` helper already present) and the type leaves the bystander list.
- [x] **NPC Shop**: the NPC Shop end-to-end test asserts that after a buy the owning client receives the `InventorySlotUpdate` only once `BeginPurchase` has completed (none while that write is pending), and after a sell it receives it in the same tick as the `SellResult`.
- [x] **TD-118 closed** in `docs/tech-debt-register.md`.

---

## Implementation Notes

- TD-118 text: `src/ServerLogic/ZoneServer/ZoneServerComposition.cs`, `src/ServerLogic/InventorySystem/OwnerInventorySyncSender.cs`, `tests/EditMode/ConsumableUse/ConsumableUse_EndToEnd_tests.cs`.
- Loot pickup: N/A here. The Loot Table is not wired into the zone (TD-107; `StandInLootTableService` in `ZoneServerComposition`), so there is no live loot path to assert. Pickup uses the same `OnInventoryChanged` path, so it is covered once TD-107 lands.
- Shop and the hold (readiness 2026-12-04): `NpcShopService` uses no hold. A sell changes only the in-memory bag and gold (persisted by `SaveSession`; no store write, ADR-001 note 2026-11-19); a buy grants the units (`GrantAndReply`) only after the durable `BeginPurchase` write completes, so the slot update already follows the irreversible write. The only hold caller is `EnhancementAttemptStarter`, which is not composed in the zone yet: the hold is composed (the sender implements it) but has no zone caller until Enhancement is composed.
- `ActionBarLayoutEntryResponder` (doc, lines 18–19) expects the sender in an inner decorator so the full sync precedes the layout.
- **Performance**: one message per bag change plus one full sync per zone entry; no per-tick work.

---

## Out of Scope

- Story 008: the client side (bag totals → potion stock).
- Composing Enhancement (`EnhancementAttemptStarter`), the hold's only caller.
- Wiring the Loot Table into the zone (TD-107).

---

## QA Test Cases

- **AC Composed**: composed rig, potion use → owning client receives one `InventorySlotUpdate` with the new quantity; a bystander receives none.
- **AC Full sync**: zone entry → one `InventoryFullSync` after `SessionReady` and before `ActionBarLayout`.
- **AC Disconnect and teardown**: disconnect, then a bag change → nothing to the old client; dispose, then a bag change → nothing sent.
- **AC Consumable AC-1 / NPC Shop**: existing end-to-end tests extended; buy → no update while `BeginPurchase` is pending, one after it completes; sell → one update in the same tick as `SellResult`.

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: the extended `ConsumableUse_EndToEnd_tests.cs` and NPC Shop end-to-end test — must pass

**Status**: [x] Created and passing (2026-12-04)

---

## Dependencies

- Depends on: None
- Unlocks: Story 008

---

## Completion Notes

**Completed**: 2026-12-04
**Criteria**: 6/6 passing (all automated; none deferred)
**Deviations** (advisory):
- `SessionReady` has no wire message yet (inner `LoggingZoneEntryResponder` placeholder, TD-104): "after SessionReady" rests on the `ZoneEntryCompletion` call order plus a unit test that the decorator sends nothing on `SendSessionReady`; on the wire the order is cooldown snapshot → `InventoryFullSync` → `ActionBarLayout`.
- Disconnect seam: `OwnerInventorySyncSessionListener` is an `IClientConnectionListener` (4th listener of the connection fan-out), not a slot-release listener, so it also runs when the slot is kept as a ghost.
- New `IOwnerInventorySyncSession` (`OnSessionReadySent`, `OnClientDisconnected`), implemented by `OwnerInventorySyncSender`; the decorator and listener depend on it (code review).
- The hold (`IOwnerInventorySyncHold`) is composed but has no zone caller until Enhancement is composed (out of scope).
- Consumable Use AC-1: `InventorySlotUpdate` stays in `UseTypes` (the "bystander receives none" list, checked only per bystander); the owner's update is asserted separately, which is the intent of "leaves the bystander list".
- Files outside the list: `src/ServerLogic/InventorySystem/IOwnerInventorySyncSession.cs`, `OwnerInventorySyncSender.cs` (interface on the declaration), `tests/EditMode/SkillSystem/SkillSystem_Composition_tests.cs` (`AddPlayer` registers the bag; seams test unwraps the decorator), `tests/EditMode/Networking/ZoneServer_CompositionWiring_tests.cs` (4 fan-out listeners).
**Test Evidence**: Integration — `tests/EditMode/ClientStateMirror/OwnerInventorySync_Composition_tests.cs` (6), `tests/EditMode/ClientStateMirror/OwnerInventorySync_Unit_tests.cs` (11), extended `ConsumableUse_EndToEnd_tests.cs` AC-1 and `NpcShop_EndToEnd_tests.cs` buy / sell. Suite (!Database) 10037/10038 (2026-12-04 14:25Z); the one failure is the known random-crit flake TD-110 / TD-117, and `SkillSystem_Composition_Tests` rerun alone passed 23/23.
**Code Review**: Complete (unity-specialist CLEAN + 3 nits; qa-tester GAPS 4 required + 3 advisory; all fixed)
