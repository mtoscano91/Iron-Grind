# Story 003: Zone Inventory Sync to the Owning Client (TD-118)

> **Epic**: Client State Mirror
> **Status**: Ready
> **Layer**: Presentation (ServerLogic fix)
> **Type**: Integration
> **Manifest Version**: 2026-11-27
> **Estimate**: not set (set at `/story-readiness`)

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

- [ ] **Composed**: `OwnerInventorySyncSender` (Inventory Story 012) and its `IOwnerInventorySyncHold` are built in `ZoneServerComposition`, so a bag change in a live zone sends `InventorySlotUpdate` to the owning client.
- [ ] **Full sync on entry**: confirm the zone sends `InventoryFullSync` (0xE121) to the owning client after zone entry; if it does not, compose it here too.
- [ ] **Consumable Use AC-1**: `ConsumableUse_EndToEnd_tests` AC-1 asserts the slot update (the deferred clause; `LastSlotUpdate` helper already present) and the type leaves the bystander list.
- [ ] **NPC Shop**: the NPC Shop end-to-end test asserts the slot update after a buy and after a sell, sent after the commit.
- [ ] **TD-118 closed** in `docs/tech-debt-register.md`.

---

## Implementation Notes

- TD-118 text: `src/ServerLogic/ZoneServer/ZoneServerComposition.cs`, `src/ServerLogic/InventorySystem/OwnerInventorySyncSender.cs`, `tests/EditMode/ConsumableUse/ConsumableUse_EndToEnd_tests.cs`.
- Loot pickup goes through the same inventory path; add one assertion if a loot end-to-end test exists.

---

## Out of Scope

- Story 008: the client side (bag totals → potion stock).

---

## QA Test Cases

- **AC Composed**: composed rig, potion use → owning client receives one `InventorySlotUpdate` with the new quantity; a bystander receives none.
- **AC Full sync**: zone entry → one `InventoryFullSync` before or with the first state messages.
- **AC Consumable AC-1 / NPC Shop**: existing end-to-end tests extended; buy and sell each produce the update only after the commit (hold released).

---

## Test Evidence

**Story Type**: Integration
**Required evidence**: the extended `ConsumableUse_EndToEnd_tests.cs` and NPC Shop end-to-end test — must pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: None
- Unlocks: Story 008
