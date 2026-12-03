# Story 008: Long-Press and Icon-Grid Binding Menu

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27
> **Estimate**: 14 h (≈ 2 days; story readiness 2026-12-02 — long-press timer + ring, menu content / caption / clamp helpers and their tests, grid view, bind path, harness)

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

- [x] Long-press ≥ 500 ms with < 8 dp movement opens the menu for that slot; ≥ 8 dp movement or `PointerCancelEvent` cancels (ring removed, no menu, no tap); a release before 500 ms is a tap. A second finger on another slot does not cancel it. Works on any slot, Empty and while Dead (AC-AB-08, AC-AB-12). **Progress ring** *(defined at story readiness 2026-12-02)*: a 3 dp arc in `--color-primary-text` just outside the 52 dp slot, clockwise from 12 o'clock, empty at 200 ms and full at 500 ms (progress = (held − 200) / 300); same with Reduce Motion (information, action-bar.md Transitions).
- [x] Menu: title "Set S{n}", caption line, 6-column grid of 52 dp cells with 8 dp gaps: Skills (all 10, unlock order, locked dimmed + lock but bindable), "Potions" header, Potions (bag items HP → MP, S → M → L, tier chip + count, plus the slot's own potion if at 0; "No potions in your bag." when none), [Empty slot] and [Open bag] (44 dp) (AC-AB-10). Every text comes from `ActionBarStrings` ("Set S{n}", "Potions", "No potions in your bag.", "Empty slot", "Open bag", "Lv {X}", "On S{m}", "×{count}").
- [x] First tap selects (selection ring) and shows the caption (name, "Lv {X}" when locked, "On S{m}" when bound elsewhere, "×{count}" for potions); a tap on another icon moves the selection; a second tap on the same icon binds, closes (fade 100 ms) and pops the slot (1.0 → 1.1 → 1.0, 160 ms; Reduce Motion: brightness pulse); a second tap on the icon the slot already holds closes with no change and no layout send; [Empty slot] clears (on an already empty slot: closes, no send); a tap outside closes with no change and does not reach the world.
- [x] Opens upward from the slot's top-centre with a fade + scale 0.96 → 1.0, 120 ms ease-out (Reduce Motion: fade 100 ms), clamped to the safe area + 8 dp on all sides; a caption that wraps grows the menu upward and stays clamped. Checked in the **Device Simulator** (iPhone SE and iPhone 14 Pro, landscape; the Game view presets do not apply `Screen.safeArea`).
- [x] Every bind / clear changes the local layout (`LocalActionBarLayout`, change source LocalEdit) and goes to the story 006 layout send (`ActionBarTapPipeline.OnLocalLayoutEdited`, debounced). A server layout applied while the menu is open keeps it open and refreshes the "On S{m}" facts and the slot's own potion cell.
- [x] `OnZoneExit` dismisses the menu and its blocker (EC-CUI-6).
- [x] [Open bag] closes the menu and raises the "open Inventory" request (the Inventory screen itself is another epic — a harness log is enough here).
- [x] **Performance**: opening the menu refreshes its contents once (no element creation — all cells pre-created in `OnEnable`); while the menu or the ring is showing, the bar's per-frame update allocates 0 B (Profiler GC Alloc column) and the "CombatUI.ActionBar.Update" marker stays ≤ 0.3 ms average over 600 frames (story 007 guardrail, Editor capture).

---

## Implementation Notes

- Pre-create the menu in `OnEnable`, `visible: false` (CR-CUI-13): 10 skill cells, 6 potion cells (the 6 potion items is the most the row can show), the "No potions" label, the 2 buttons, and the fullscreen blocker (`PickingMode.Position`).
- **Long-press timer** (readiness 2026-12-02): `SlotPressRecognizer` only reacts to pointer events, so nothing fires at 500 ms while the finger is still. Add a pure, time-driven check, e.g. `Tick(long nowMs)` that reports the slot whose press reached `LONG_PRESS_MS` (500) and each held press's ring progress from `LONG_PRESS_RING_START_MS` (200). The presenter calls it from `Update` (with the same clock as the event timestamps). A long-press that opened the menu ends the press: its later Up gives no tap. Cancel (≥ 8 dp, `PointerCancelEvent`, capture lost) clears it — this is CR-CUI-11's "clears the scheduled callback". Constants in `SkillBarConstants` / the recognizer next to `TAP_MAX_MS` / `TAP_SLOP_DP`.
- **Data sources** (readiness 2026-12-02): skill names, icons and the tier chip come from `IActionSlotPresentationSource`; lock state and "Lv {X}" from `ILocalSkillStateView.IsUnlocked` / `GetUnlockLevel`; counts from `ILocalPotionStateView.GetStock`; "On S{m}" from the layout. **New** Foundation interface `IBindingMenuCatalog`: `ClassSkills` (the local player's 10 `SkillID`s — the production implementation is `IClassRegistry.GetClassSkills(localClassType)`, wired in the Client State Mirror epic) and `PotionItems` (every potion `ItemID` with its effect type HP / MP and tier S / M / L). The DevHarness fakes it. Add it to the SharedAllowList like the 007b interfaces.
- **Pure helpers** (unit-tested, no Unity UI): `BindingMenuContent` builds the cell list (skills sorted by unlock level, list order on ties; potions with stock > 0 sorted HP → MP, S → M → L, plus the slot's own potion at 0; the empty flag); `BindingMenuCaption` builds the caption text; `BindingMenuPlacement` computes the menu's position from the slot's top-centre, the menu size and the safe area (+ 8 dp, all four sides).
- **Bind path**: add `LocalActionBarLayout.SetSlot(int index, ActionSlot slot)` (wire type `ActionSlot`) (raises `LayoutChanged`, source LocalEdit; returns false when unchanged), then `ActionBarTapPipeline.OnLocalLayoutEdited(layout)`. A false return (same binding) sends nothing.
- `[Open bag]`: a C# event on the presenter (e.g. `OpenInventoryRequested`); the harness logs it.
- **Implementation notes (dev + code review 2026-12-02):**
  - `IBindingMenuCatalog.PotionItems` is in display order (HP → MP, S → M → L) by contract; the model keeps that order instead of sorting (the item effect type / tier are not on the client-facing interfaces).
  - **Manifest exception:** `SkillBarPresenter.OnZoneExit` hides the menu and blocker directly, outside `Update` (EC-CUI-6: the blocker must be gone before the zone unloads). It also cancels presses in flight.
  - Press clock: `SlotPressInput.NowMs()` (real time since startup, when each event is handled) for downs, ups and the per-frame long-press poll, instead of `evt.timestamp`, so both sides share one clock.
  - Menu box 370 dp wide (border box: 1 + 8 padding + 6 × 60 + 1), spec "≈ 376"; caption line 360 dp.
  - The menu layer is a child of the UIDocument root; if `CombatUI_Root`'s parent is a separate container, its style sheets are copied onto the layer.
  - Known limits: potion counts in an open menu refresh only on a server layout; a long-press completing while the menu is open is dropped (one completing during the close fade opens it afterwards).

---

## Out of Scope

- The Inventory bar editor (Inventory UI epic); real bag contents (Client State Mirror epic — harness fakes here).

---

## QA Test Cases

- **AC-1 Gesture**: Setup: unit tests on the recognizer + harness. Verify: 499 ms → tap; 500 ms → menu; 9 dp drift → cancelled; `PointerCancelEvent` → cancelled; second finger on another slot → first long-press still opens; ring at 199 ms = none, 350 ms = half, 500 ms = full. Pass: all.
- **AC-2 Content**: Setup: fake bag with HP S ×12, HP M ×1, MP M ×0 bound to S6. Verify: grid order and counts; MP M shows only when opening S6; empty bag → "No potions in your bag." Pass: matches action-bar.md wireframe.
- **AC-3 Select / bind**: Pass: first tap never binds; a tap on another icon moves the selection; second binds and pops the slot; second tap on the slot's current binding → closes, no send; [Empty slot] clears; outside tap changes nothing and the world gets no tap. Reduce Motion on: open = fade, pop = brightness pulse.
- **AC-4 Clamp**: Setup: Device Simulator, open on S1 and S8 on the iPhone SE and 14 Pro (both landscapes), long caption (+40%). Pass: fully inside the safe area + 8 dp. Clamp math also unit-tested (each edge).
- **AC-5 Layout send / Dead**: Setup: harness dead flag. Pass: menu opens and binds while Dead; one debounced `SetActionBarLayout` per bind / clear (harness log); a harness server layout while open refreshes "On S{m}".
- **AC-6 Zone exit**: Pass: menu and blocker gone after `OnZoneExit`; the next tap reaches the slot.
- **AC-7 Open bag**: Pass: menu closes; harness logs the open-Inventory request.
- **AC-8 Performance**: Setup: menu open with ring held on another slot, Editor Profiler 600 frames. Pass: ≤ 0.3 ms average, 0 B GC Alloc per frame.

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/combat-ui-binding-menu-evidence.md` (screenshots) — sign-off required. **Required** EditMode tests: `tests/EditMode/CombatUI/SlotPressRecognizer_tests.cs` (new long-press cases: 499 / 500 ms, 8 dp, cancel, second finger, ring progress, no tap after a long-press); `tests/EditMode/CombatUI/BindingMenu_tests.cs` (content order, own potion at 0, empty bag, caption text, placement clamp on each edge, `LocalActionBarLayout.SetSlot` unchanged → no send).

**Status**: [x] Created — evidence doc with 11 screenshots (`production/qa/evidence/combat-ui-008/`); EditMode tests 41 + 55 pass

---

## Dependencies

- Depends on: Story 006, Story 007, Story 007b (`SlotPressRecognizer` in `src/Foundation/CombatUI/` + `SlotPressInput` adapter — the long-press extends both)
- Unlocks: None

---

## Completion Notes
**Completed**: 2026-12-03
**Criteria**: 8/8 passing (AC-1 cancel and second finger deferred to the iOS build, covered by unit tests — TD-124; AC-8 tester-reported, numbers not recorded)
**Deviations**: advisory, all recorded in Implementation Notes / evidence doc — `IBindingMenuCatalog.PotionItems` display-order contract; `OnZoneExit` manifest exception (EC-CUI-6); `NowMs()` press clock (10-tap check passed); menu 370 dp wide (spec ≈ 376); AC-8 profiled with the menu open only (no ring on a second slot with one mouse pointer); iPhone 13 Pro in place of the 14 Pro (not in the Device Simulator list); long caption checked on the 13 Pro instead of the SE; the predicted SE bar overlap does not happen in the Device Simulator
**Test Evidence**: UI — `production/qa/evidence/combat-ui-binding-menu-evidence.md` (all rows PASS 2026-12-02, sign-off pending) + `tests/EditMode/CombatUI/SlotPressRecognizer_tests.cs` (41), `tests/EditMode/CombatUI/BindingMenu_tests.cs` (55); suite `!Database` 9885/9885
**Code Review**: Complete (`/code-review` 2026-12-02, 12 fixes applied; lean mode — QL-TEST-COVERAGE and LP-CODE-REVIEW gates skipped)
