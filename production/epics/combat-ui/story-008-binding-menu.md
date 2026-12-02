# Story 008: Long-Press and Icon-Grid Binding Menu

> **Epic**: Combat UI (Action Bar)
> **Status**: Ready
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-11, 12, 13, 14, EC-CUI-6; `design/ux/action-bar.md` Component Inventory (binding menu), Interaction Map, Transitions, Localization; `design/ux/interaction-patterns.md` Long-Press Context Menu (grid variant), Action Slot
**Requirement**: `TR-cui-004`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008 Decision 3 (Unity 6.0 USS event names; `PointerDownEvent` / `PointerMoveEvent` / `PointerCancelEvent`); ADR-005
**ADR Decision Summary**: Long-press is built from pointer events with the 6.0 API names; the menu is pre-created and kept `visible: false` to keep `worldBound`.

**Engine**: Unity 6.3 LTS | **Risk**: HIGH
**Engine Notes**: `PointerCancelEvent` is the system-interrupt signal (call, Control Center) — confirmed for 6.3 in ADR-008.

**Control Manifest Rules (this layer)**:
- Required: Unity 6.0 event names; fullscreen transparent blocker (`PickingMode.Position`) behind the menu
- Forbidden: deprecated event API names (CI lint)

---

## Acceptance Criteria

- [ ] Long-press ≥ 500 ms with < 8 dp movement opens the menu for that slot; a progress ring fills from 200 ms; ≥ 8 dp movement or `PointerCancelEvent` cancels; a release before 500 ms is a tap. Works on any slot, Empty and while Dead (AC-AB-08, AC-AB-12).
- [ ] Menu: title "Set S{n}", caption line, 6-column grid of 52 dp cells: Skills (all 10, unlock order, locked dimmed + lock but bindable), Potions (bag items HP → MP, S → M → L, tier chip + count, plus the slot's own potion if at 0; "No potions in your bag." when none), [Empty slot] and [Open bag] (44 dp) (AC-AB-10).
- [ ] First tap selects and shows the caption (name, "Lv {X}", "On S{m}", "×{count}"); second tap on the same icon binds, closes (100 ms) and pops the slot; [Empty slot] clears; a tap outside closes with no change and does not reach the world.
- [ ] Opens upward from the slot's top-centre, clamped to the safe area on all sides; a caption that wraps grows the menu upward and stays clamped.
- [ ] Every bind / clear goes to the story 006 layout send.
- [ ] `OnZoneExit` dismisses the menu and its blocker (EC-CUI-6).
- [ ] [Open bag] closes the menu and raises the "open Inventory" request (the Inventory screen itself is another epic — a harness log is enough here).

---

## Implementation Notes

- Pre-create the menu in `OnEnable`, `visible: false` (CR-CUI-13).
- A second finger on another slot during a long-press does not cancel it.

---

## Out of Scope

- The Inventory bar editor (Inventory UI epic); real bag contents (Client State Mirror epic — harness fakes here).

---

## QA Test Cases

- **AC-1 Gesture**: Setup: harness. Verify: 499 ms → tap; 500 ms → menu; 9 dp drift → cancelled; simulated `PointerCancelEvent` → cancelled. Pass: all four.
- **AC-2 Content**: Setup: fake bag with HP S ×12, HP M ×1, MP M ×0 bound to S6. Verify: grid order and counts; MP M shows only when opening S6. Pass: matches action-bar.md wireframe.
- **AC-3 Select / bind**: Pass: first tap never binds; second binds; outside tap changes nothing.
- **AC-4 Clamp**: Setup: open on S1 and S8 on the SE and a 14 Pro, long caption (+40%). Pass: fully inside the safe area.
- **AC-5 Dead**: Setup: harness dead flag. Pass: menu opens and binds.
- **AC-6 Zone exit**: Pass: menu and blocker gone after `OnZoneExit`.

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/combat-ui-binding-menu-evidence.md` (screenshots) — sign-off required

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 006, Story 007, Story 007b (`SlotPressRecognizer` in `src/Foundation/CombatUI/` + `SlotPressInput` adapter — the long-press extends both)
- Unlocks: None
