# Evidence — Combat UI Story 007: Action Bar Presenter and Layout

> **Story**: `production/epics/combat-ui/story-007-action-bar-presenter.md`
> **Type**: UI (manual walkthrough + screenshots + profiler capture; sign-off required)
> **Status**: Manual pass done 2026-12-02 (Editor, Unity 6000.3.10f1). Open: AC-7 Profiler GC Alloc column + iPhone SE 3 run (tech debt).

## Setup

1. Open a scratch scene (or `Assets/Scenes/SampleScene.unity`).
2. Tools → HUD → **Bootstrap Combat UI Action Bar** (creates `SkillBar_PanelSettings.asset`, `CombatUIConfig.asset`, the `CombatUI_ActionBar` GameObject).
3. Tools → HUD → **Add Action Bar Test Harness**. Save the scene.
4. Game view: iPhone SE landscape (667 × 375), Scale at its minimum (memory `reference_hud_harness_game_view` — a higher Scale crops the bottom of the view).
5. Enter Play Mode. Debug buttons are top-left (wrapping into columns above the bar); the bar is bottom-right. Every preset resets skills, potion timers and stock first.

## Automated part

| Check | Result |
|---|---|
| `tests/EditMode/CombatUI/LocalActionBarLayout_tests.cs` (AC-4 model) | PASS — 11/11 |
| `tests/EditMode/CombatUI/CombatUIConfig_tests.cs` (AC-6) | PASS — 8/8 |
| `tests/EditMode/CombatUI/ActionBarRenderRules_tests.cs` (AC-3 smoothing, flash rule) | PASS — 22/22 |
| `tests/EditMode/CombatUI/ActionSlotView_tests.cs` (AC-2 slot looks, arc clamp) | PASS — 28/28 (whole suite `!Database` 9733/9733, 2026-12-02) |

## Manual checks

| AC | Steps | Expected | Result / screenshot |
|---|---|---|---|
| AC-1 Layout | "Log rects" collapsed, then [+] and "Log rects" again | S1–S4 x 375–607 y 315–367 and [+] x 615–659 y 319–363 (±1 dp), **identical in both logs** (primary row static); S5–S8 y 255–307 in the expanded log; `sortingOrder 1` | PASS — 667×375: collapsed and expanded logs both S1–S4 x 375–607 y 315–367, [+] x 615–659 y 319–363; expanded S5–S8 y 255–307; sortingOrder 1. (A first run at 667×735 gave the same bottom-right offsets.) |
| AC-1 Notch | **Device Simulator** (Window → General → Device Simulator; the Game view presets do not apply `Screen.safeArea`), iPhone 14 Pro, landscape left then landscape right (rotate while in Play Mode) | Nothing under the island or home indicator in either orientation; the bar moves with the safe area after rotation | PASS — user: nothing under the island or home indicator in either landscape; bar follows the safe area after rotation. |
| AC-2 States | "Preset: mixed bar" (S2 cools 30 s); "HP Medium stock 12 / 1 / 0"; "S8 lock / unlock"; "Dead on / off"; "Unknown skill id on S1"; "Unknown potion id on S2" | Ready, cooldown (50% + grey + arc + seconds), tier chip, stock (red at 1, "0" + 30%), empty outline, lock + 50%, whole bar 50%, placeholder + **one** warning per unknown id (later presses of the same id log nothing) | PASS — user visual check; log: one warning each for skill 999 and potion 9999. |
| AC-3 Arc | "Arcs: start + log 60 frames" (one press: arcs preset, S1 2 s cooldown, HP Small used, then the log) | Console: S1 decreases every frame (no 3-frame plateaus = no 20 Hz stepping), S3 = S6 on every line, S7 (out of stock, shared HP timer) shows the same arc as S3 (OutOfStockOnCooldown); arcs hidden at 0 | PASS — 60 lines t 1.225–1.526: S1 0.9932 → 0.8387, lower on every line, continuous across ticks (tick 1026→1027: 0.9288 → 0.9250); S3 = S6 = S7 on every line (0.9993 → 0.9845). |
| AC-3 Flashes | After AC-3 timers end; then "HP Medium stock 12 / 1 / 0" until 0 → 12 (restock on S7) | Rim flash on S1 / S3 / S6 at cooldown end; restock flash on S7; no flash on S7 when its cooldown ends at stock 0; no flash under Reduce Motion (brightness only) | PASS — user visual check. |
| AC-4 Expand | Tap [+] / [−]; Reduce Motion on, repeat | Console transition run → end ≤ 160 ms in / ≤ 100 ms out (Reduce Motion: no slide, 120 ms in); S1–S4 static | PASS — expand 157 / 155 / 151 ms, collapse 92 / 86 / 95 / 89 ms; Reduce Motion fade only, 117 ms in / 97 ms out; S1–S4 static (user). Fixed during the pass: a hidden translate transition after each collapse (FinishCollapse now clears the transition first). |
| AC-4 Send | "Toggle x5 in 200 ms" | Console: "1 SetActionBarLayout sent (expected 1)" with the final flag | PASS — 4 bursts at 300 ms debounce, each "1 SetActionBarLayout sent (expected 1)" carrying the final flag. |
| AC-4 Server | "Server push: flip expanded"; "Collapse, server expand at 50 ms" | Flip applied with no animation; second: "sends 0, expanded=True, display=Flex, collapsePending=False" | PASS — "sends 0 (expected 0), expanded=True, display=Flex, collapsePending=False" (3 runs). |
| AC-4 Guard | Expanded, then "Collapse, swallow TransitionEnd" | "Swallowed ..." then "display=None, collapsePending=False" (EC-CUI-5 guard) | PASS — "Lost TransitionEnd: display=None, collapsePending=False (expected None / False)" (2 runs). |
| AC-5 Reduce Motion | "Reduce Motion on / off" with AC-3 / AC-4, and "Dead on / off" | As above; with Reduce Motion on, Dead → 50% is instant (no 150 ms fade) | PASS — log: Reduce Motion expand / collapse is opacity only; user: Dead → 50% instant. |
| AC-6 Config | Edit `CombatUIConfig.asset` (expand 300, opacity 0.4, debounce 1000), re-enter Play Mode; then an out-of-range value | Values used; one clamp warning | PASS — expand 300 → 292 / 299 ms; debounce 1000 → back-to-back bursts merged into one send; opacity 0.95 → one warning "CooldownOverlayOpacity 0.95 is outside 0.4-0.9; using 0.9". Asset restored to 300 / 160 / 100 / 0.7 / 2000. |
| AC-7 Perf | "Preset: 8 cooling down", then "Profile 600 frames"; Profiler window (Hierarchy, GC Alloc column) on `CombatUI.ActionBar.Update` **and** the UI Toolkit repaint / `UIR` rows | Console avg ≤ 0.3 ms; 0 B in the presenter marker and in the repaint rows (the Console's whole-frame GC line includes the Editor and harness, so it is context only) | PARTIAL — Console: avg 0.0209 ms max 0.365 ms, and avg 0.0210 ms max 0.107 ms over 600 frames (budget 0.3). Profiler GC Alloc column not checked → tech debt with AC-7 Device. |
| AC-7 Device | iPhone SE 3 run | ≤ 0.3 ms, 60 fps, 0 B | Waits for the iOS build — tech debt if still open at `/story-done` |

## Sign-off

- [x] User sign-off 2026-12-02 (visual checks AC-1 notch, AC-2, AC-3 flashes, AC-4/5 confirmed by the user; log checks read from Editor.log)
