# Evidence — Combat UI Story 008: Long-Press and Icon-Grid Binding Menu

> **Story**: `production/epics/combat-ui/story-008-binding-menu.md`
> **Type**: UI (manual walkthrough + screenshots; sign-off required)
> **Status**: Automated part PASS (batch run 18:25:32Z 2026-12-02, `!Database` 9885/9885). Manual checks PASS 2026-12-02 (Editor Game view + Device Simulator; screenshots in `combat-ui-008/`); 2 device-only rows deferred to the iOS build. Signed off 2026-12-03 (user).

## Setup

1. Open `Assets/Scenes/DevHarness/ActionBarHarness.unity` (Story 007 harness scene; if missing: Tools → HUD → **Bootstrap Combat UI Action Bar**, then **Add Action Bar Test Harness**).
2. Game view: iPhone SE landscape (667 × 375), Scale at its minimum (memory `reference_hud_harness_game_view`). AC-4 rows use the **Device Simulator** instead (Window → General → Device Simulator; the Game view presets do not apply `Screen.safeArea`).
3. Enter Play Mode. Press **"Page: Story 007 → 007b"**, then **"Page: Story 007b → 008"**. The 008 page has the presets, "Open menu on S1 / S3 / S6 / S8" (opens the menu as a long-press would — for the Device Simulator), delayed actions ("… in 3 s": the open menu's blocker also covers the harness buttons, so start them first, then open the menu), "Dead on / off" and "Reduce Motion on / off". Every open logs the menu rect against the safe area 150 ms later. The on-screen log (bottom-left, also `[ActionBarHarness]` in the Console) shows "Binding menu opened on S{n}", "S{n} bound to …", "SetActionBarLayout #n sent", "Open Inventory requested" and taps.
4. Long-press with the mouse: press and hold on a slot in the Game view (the mouse is pointer id 0; one finger).

## Automated part

| Check | Result |
|---|---|
| `tests/EditMode/CombatUI/SlotPressRecognizer_tests.cs` — long-press cases: 499 / 500 ms tick, release at 499 → tap / 500 → long-press, no tap after a completed long-press, 9 dp / 7.9 dp, cancel, second finger, ring progress 0–1 (AC-1, required) | PASS — 41/41 (19 + 22 new) |
| `tests/EditMode/CombatUI/BindingMenu_tests.cs` — content order (unlock order + ties, HP → MP S → L, own potion at 0, empty bag, unknown own potion), select / move / bind / current binding / [Empty slot] / closed, refresh keeps / drops selection, caption texts and fallbacks, placement clamp on each edge + growth upward, `LocalActionBarLayout.SetSlot`, pop and menu motion curves (AC-2 to AC-5, required) | PASS — 55/55 |
| `tests/EditMode/CombatUI/ActionSlotView_tests.cs` — slot has 11 children (ring added), all non-pickable | PASS — 28/28 (suite `!Database` 9885/9885, 0 failed) |

## Manual checks

**Reset between rows:** press "008 Preset: QA bag" unless the row says otherwise. It gives "Preset: mixed bar" plus: potions HP Small ×12, HP Medium ×1, all others 0; S6 = MP Medium (stock 0); skill 8 locked Lv 12, skills 9 / 10 locked Lv 20 / 24, skill 3 unlock level 30 (so it sorts last).

| AC | Steps | Expected | Result / screenshot |
|---|---|---|---|
| AC-1 Hold | Press and hold S1 | Ring appears at ~200 ms around S1 and fills clockwise from 12 o'clock; menu opens at 500 ms ("Binding menu opened on S1"); no "Tap S1" line; the ring disappears when the menu opens | PASS |
| AC-1 Short | Click S1 quickly (< 0.5 s) | "Tap S1 -> …" line; no menu | PASS |
| AC-1 Drift | Press S1, drag ≥ 8 dp while holding, keep holding > 0.5 s | Ring disappears when the finger leaves the 8 dp circle; no menu; no tap | PASS |
| AC-1 Empty / Dead | Long-press S7 (empty); then "Dead on / off" → on and long-press S2 | Menu opens both times ("Set S7", "Set S2") | PASS |
| AC-1 Reduce Motion | Reduce Motion on, long-press S1 | Ring fills the same way | PASS |
| AC-1 Tap timing | Click S1 quickly 10 times (the press clock is now real time when each event is handled, not `evt.timestamp` — review 2026-12-02) | 10 "Tap S1" lines, no menu | PASS |
| AC-2 Content | Long-press S3 | Title "Set S3"; Skills: 1, 2, 4, 5, 6, 7, 8 (locked), 9 (locked), 10 (locked), 3 — locked ones dimmed with a lock; "Potions": HP Small (S chip, 12), HP Medium (M chip, 1, red badge — AC-AB-04 red at 1); **no MP Medium**; [Empty slot], [Open bag] | PASS — `combat-ui-008/AC-2-1.png` (the count 1 badge is hard to read on the solid-red placeholder icon; see Known limits) |
| AC-2 Own potion at 0 | Tap outside; long-press S6 | Potions row: HP Small 12, HP Medium 1, MP Medium **0** (dimmed) | PASS — `combat-ui-008/AC-2-2.png` |
| AC-2 No potions | "008 Bag: no potions", long-press S1 | Potions row reads "No potions in your bag."; [Open bag] still there | PASS — `combat-ui-008/AC-2-3.png` |
| AC-3 Select | Long-press S1, tap skill 4 once | Gold ring on skill 4; caption "Skill 4 · On S…" if bound elsewhere, else "Skill 4"; nothing bound, no layout send | PASS — `combat-ui-008/AC-3-1.png` (taken on S6 with the empty-bag preset: caption "Skill 4 · On S4") |
| AC-3 Move | Tap skill 5 | Ring and caption move to skill 5 | PASS |
| AC-3 Bind | Tap skill 5 again | Menu fades out (100 ms); S1 shows skill 5 and pops 1.0 → 1.1 → 1.0; log "S1 bound to Skill 5" then, ~300 ms later, "SetActionBarLayout #n sent" (once) | PASS |
| AC-3 Locked bind | Long-press S2, tap skill 9 twice | S2 shows skill 9 dimmed with a lock; caption on first tap "Skill 9 · Lv 20" | PASS |
| AC-3 Potion caption | Long-press S1, tap HP Small once | Caption "{HP Small display name} ×12" — the name comes from the real item asset (`Assets/data/items/consumables`, id 29) loaded by the harness; "Unknown potion ×12" means the asset did not load | PASS |
| AC-3 Current binding | Long-press S3 (HP Small), tap HP Small twice | Menu closes; no "bound" line; no layout send | PASS |
| AC-3 Empty slot | Long-press S1, [Empty slot]; then long-press S7 (empty), [Empty slot] | S1 cleared + one layout send; S7: menu closes, no send | PASS |
| AC-3 Outside | Long-press S1, click on empty Game view space, and once on a harness button | Menu closes, nothing bound, no tap line; the harness button does **not** fire (blocker on top) | PASS |
| AC-3 Reduce Motion | Reduce Motion on; open a menu, bind | Menu fades in (no scale); bound slot gets a brightness pulse, no pop | PASS |
| AC-4 Clamp SE | Device Simulator iPhone SE landscape: "008 Open menu on S1" (the rect is logged by itself 150 ms after each open); tap outside; repeat for S8 (bar expanded) | Menu fully on screen; log "inside=True" both times. **Expected on the SE:** the ≈ 308 dp menu cannot fit above a slot at y ≥ 255, so it is clamped to the top margin and covers the top ≈ 11 dp of the bar (CR-CUI-13 clamps downward; the slots keep updating under it) | PASS — `combat-ui-008/AC-4-1.png` (S1), `AC-4-2.png` (S8, bar expanded). **Correction:** in the Device Simulator the SE panel is taller than the 375 dp assumed above, so the menu fits above the bar and does not cover it |
| AC-4 Clamp 14 Pro | Device Simulator iPhone 14 Pro, landscape left and right: open on S1 and S8 | Auto log "inside=True"; nothing under the Dynamic Island or home indicator | PASS on the **iPhone 13 Pro** (the 14 Pro is not in this Editor's Device Simulator list; same notch + home indicator layout): notch right `combat-ui-008/AC-4-3.png` (S1), `AC-4-4.png` (S8); notch left `AC-4-5.png` (S1), `AC-4-6.png` (S8) |
| AC-4 Long caption | "008 Long skill names (59 chars)" (a 59-character skill name, longer than +40% of an English name), press "008 Log menu rect in 3 s", then within 3 s open S8 and select a skill (the automatic log at open runs before the caption wraps) | Caption wraps to 2 lines, the menu grows upward and stays inside (delayed log → inside=True); never truncated | PASS — `combat-ui-008/AC-4-7.png` (iPhone 13 Pro, notch right; caption on 2 lines, menu height 309 → 333 dp, inside=True) |
| AC-5 Server push | "008 Server push in 3 s", long-press S1 at once, select skill 1, wait | After the push ("S5 = skill 1"): menu still open, caption now ends "· On S5" | PASS |
| AC-5 Server collapse | Bar expanded; "008 Server collapse in 3 s", long-press S6 at once, wait | Log "Server push: collapsed; menu visible=False" — the menu closes because its row is gone; nothing bound | PASS |
| AC-5 Bind while Dead | "Dead on / off" → on; long-press S2; tap skill 5 twice | Log "S2 bound to Skill 5" and, ~300 ms later, exactly one "SetActionBarLayout #n sent"; S2 shows skill 5 (bar still dimmed) | PASS |
| AC-6 Zone exit | "008 Zone exit in 3 s", long-press S1 at once, wait | Log "OnZoneExit: menu visible=False, blocker picking=Ignore"; menu gone; the next click on S1 logs a tap | PASS |
| AC-6 Zone exit, finger held | "008 Zone exit in 3 s", then press and keep holding S2 until after the exit, release after 1 s | No menu opens (the exit cancelled the press); no tap | PASS |
| AC-7 Open bag | Long-press S1, [Open bag] | Menu closes; log "Open Inventory requested ([Open bag])" | PASS |
| AC-8 Performance | "008 Profile in 3 s", then long-press S1 at once and leave the menu open for the 600 frames (≈ 10 s) | Console: "CombatUI.ActionBar.Update" avg ≤ 0.3 ms, GC Alloc 0 B per frame. **Deviation:** the story's "ring held on another slot" cannot be done with one mouse pointer while the blocker covers the bar; the ring's per-frame cost is one `SetRingProgress` per slot (repaint only on change), covered by the 0 B / ≤ 0.3 ms capture of the open menu | PASS (tester-reported; the Console numbers were not copied into this row) |

### Device-only rows (a mouse cannot do these)

The Editor's mouse is one pointer with no system interrupt, so these run on an iOS build (shared iOS build blocker) — until then they are covered by the unit tests named.

| AC | Steps | Expected | Result |
|---|---|---|---|
| AC-1 Cancel | Hold S1 and pull down Control Center (or receive a call) before 500 ms | No menu, no tap, ring gone (`PointerCancelEvent`). Unit: `test_slot_press_recognizer_cancel_clears_long_press` | Deferred — iOS build (covered by the unit test named) |
| AC-1 Second finger | Hold S1; with a second finger tap S3 during the hold | S3 taps normally; S1's menu still opens at 500 ms. Unit: `test_slot_press_recognizer_second_finger_does_not_cancel_long_press` (per slot: each slot has its own recognizer) | Deferred — iOS build (covered by the unit test named) |

### Known limits (accepted, review 2026-12-02)

- Potion counts in an open menu refresh only on a server layout, not when the stock changes while it is open (no stock-change event on the bar yet).
- A long-press that completes while the menu is open is dropped (the blocker covers the bar, so only a press started before the menu opened can do this); one that completes during the 100 ms close fade opens the menu after the fade.
- `OnZoneExit` writes to the UI outside `Update` on purpose (EC-CUI-6: the blocker must be gone before the zone unloads) — the one exception to the control manifest's Presentation rule, recorded in the story.
- Placeholder icons only (manual run 2026-12-02): the red count badge at 1 (AC-AB-04, story 007b) is hard to read on the harness's solid-red potion squares; recheck when real potion icons land. Not a story 008 defect.
- Project Settings allow portrait auto-rotation (`defaultScreenOrientation: 4`, portrait flags on) although the game is landscape-only; outside this story, to be fixed separately.

## Sign-off

| Role | Name | Date | Verdict |
|---|---|---|---|
| UX / lead | user | 2026-12-03 | PASS (Editor + Device Simulator run 2026-12-02; device-only rows → TD-124) |
