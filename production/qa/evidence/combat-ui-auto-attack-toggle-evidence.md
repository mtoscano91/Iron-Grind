# Evidence — Combat UI Story 009: Auto-Attack Toggle

> **Story**: `production/epics/combat-ui/story-009-auto-attack-toggle.md`
> **Type**: UI (manual walkthrough + screenshots; sign-off required)
> **Status**: Run 2026-12-03 — all manual rows PASS (user confirmed; values from Editor.log). Fix during the run: beats no longer pulse the toggle while Dead / Respawning (edge row "dying while ON"). Screenshots not attached.

## Setup

1. Open `Assets/Scenes/DevHarness/ActionBarHarness.unity` (if missing: Tools → HUD → **Bootstrap Combat UI Action Bar**, then **Add Action Bar Test Harness**).
2. Game view: iPhone SE landscape (667 × 375), Scale at its minimum (memory `reference_hud_harness_game_view`).
3. Enter Play Mode. Buttons are top-left; press **"Page"** until the **Story 009** page shows (007 → 007b → 008 → 009 → 007). The on-screen log is bottom-left (also in the Console with `[ActionBarHarness]`).
4. The toggle starts OFF (the client owns the flag). The NPC button is a harness stand-in ("Shop"): only its position rule is built (story Implementation Notes).

## Automated part

| Check | Result |
|---|---|
| `tests/EditMode/CombatUI/AutoAttackToggle_tests.cs` (model: flag + one send per tap, dead tap, visual matrix; curves; animator incl. restarts and Reduce Motion; controller = the presenter per-frame logic: same-frame visual, several taps per frame, queue cap, dead outline, Reduce Motion tap, beat serial at start / while OFF / after re-wire; view classes) | PASS — 47/47 (whole suite `!Database` 9932/9932, 20:59:57Z 2026-12-03, batch), incl. `test_auto_attack_controller_beat_while_dead_is_consumed_without_pulse` |

## Manual checks

**Reset between rows:** press "009 Preset: mixed bar"; turn Dead, Reduce Motion, combat, prohibited, town and auto beat off unless the row says otherwise.

| AC | Steps | Expected | Result / screenshot |
|---|---|---|---|
| AC-1 Position | "009 Log toggle + NPC rects", bar collapsed; "Expand / collapse"; log again | Toggle x 615–659, y 263–307 in both states (within 1 dp); ≥ 8 dp from S8 (x ≤ 607) and [+] (y ≥ 319) | PASS — rect log (panel px) toggle x 1282–1326 y 638–682 collapsed and expanded (same rect); user confirmed |
| AC-2 OFF | Fresh start | Dark panel, outline sword, default border | PASS — user confirmed (2026-12-03) |
| AC-2 ON | Tap the toggle | Filled sword, gold `#D4AF37` 1 dp border | PASS — user confirmed (2026-12-03) |
| AC-2 ON + combat | "combat on" | As ON; with "Auto beat 1 s on" the toggle pulses on each beat; "Beat once" pulses once. **Pass:** one log line "Toggle scale peak 1.0xx" per beat, with 1.030 ≤ peak ≤ 1.050 (sampled per frame, so a little under 1.05 is normal) | PASS — user confirmed (2026-12-03) |
| AC-2 ON + prohibited | "prohibited on" | Ash `#4A4E57` border + diamond mark bottom-right (clear of the sword); "combat on" at the same time still shows prohibited; beats do not pulse (no "Toggle scale peak" line) | PASS — user confirmed (2026-12-03) |
| AC-2 colourblind | Look at OFF / ON / prohibited in greyscale (or a colourblind filter) | Each state is told apart by sword fill and diamond, not colour alone | PASS — user confirmed (2026-12-03) |
| AC-3 Tap | Tap the toggle OFF → ON → OFF | Log: "SetAutoAttack enabled=True" then "enabled=False" (one line per tap). **Pass:** one "Toggle scale peak" line per tap with 1.100 ≤ peak ≤ 1.150 (punch 1.0 → 1.15 → 1.0 in 80 ms) | PASS — user confirmed (2026-12-03) |
| AC-3 Reduce Motion | "Reduce Motion on", tap; "combat on" + "Beat once" | "SetAutoAttack" lines still sent; **no** "Toggle scale peak" line after the taps or the beat | PASS — user confirmed (2026-12-03) |
| AC-4 Dead | "Dead on" | Toggle dimmed to 50 % with the bar. **Pass:** the toggle looks as dim as S1 (both are children of the dimmed ActionBar) | PASS — user confirmed (2026-12-03) |
| AC-4 Dead tap | While Dead, tap the toggle (also with Reduce Motion on) | Red outline for 200 ms; log "Auto-attack tap -> BlockedDead"; **no** "SetAutoAttack" line; icon unchanged | PASS — user confirmed (2026-12-03) |
| AC-5 Town | "Town + NPC in range on" | "Shop" button left-aligned with S1, 44 dp tall, bottom 8 dp above the top skill row (y 263–307 collapsed, 203–247 expanded on the SE). **Pass:** in the rect log, the NPC xMin equals the S1 xMin (the log is in panel coordinates, so compare to the bar, not a bare 375) and overlap=False in both states | PASS — user confirmed (2026-12-03) |
| AC-6 Haptics | Code review | No haptic API call in the toggle code path (grep -i `Handheld.Vibrate`, `Haptic` in `src/Client/UI/CombatUI` and `src/Foundation/CombatUI`: no hits) | PASS — grep: no hits |
| AC-7 Flag | Tap OFF → ON; set combat / prohibited while OFF | Icon fills in the same frame; sends `true`; tap again sends `false`; combat / prohibited ignored while OFF (no gold, no diamond, no pulse) | PASS — user confirmed (2026-12-03) |
| Perf guardrail | Toggle ON, "combat on", "Auto beat 1 s on", then "009 Profile 600 frames" (on the 009 page) | Presenter marker avg ≤ 0.3 ms, 0 B in the presenter marker | PASS — CombatUI.ActionBar.Update avg 0.0208 ms, max 0.1524 ms over 600 frames (budget 0.3 ms); presenter marker GC 0 B per user check (whole-frame Editor GC avg 20 158 B is Editor + harness) |
| Edge: binding menu open | 009 page "Expand / collapse" if needed; long-press S1 (500 ms) to open the binding menu; tap the toggle | The menu closes (the blocker takes the tap); **no** "Auto-attack tap" or "SetAutoAttack" line | PASS — user confirmed (2026-12-03) |
| Edge: Dead tap mid-punch | Tap the toggle, then within ~80 ms press "Dead on" and tap again (or: Dead on, tap twice quickly) | Second tap: red outline, "BlockedDead", no second send; the first punch may finish under the outline (both allowed) | PASS — user confirmed (2026-12-03) |
| Edge: tap as Dead clears | "Dead on", then "Dead on / off" → off and tap at once | The first tap after Dead clears sends and punches normally (input returns with the bar) | PASS — user confirmed (2026-12-03) |
| Edge: dying while ON | Tap ON, "combat on" + "Auto beat 1 s", then "Dead on" | Flag stays ON, gold border dimmed with the bar, nothing sent (auto-attack-combat.md Rule 4: death is not a toggle-off). **No** "Toggle scale peak" lines while Dead (beats consumed without a pulse); after "Dead off" the pulses resume on the next beat | PASS — user confirmed (2026-12-03) |

## TD-123 carried rows (007b page)

Run each row **exactly as written in** `production/qa/evidence/combat-ui-action-bar-feedback-evidence.md` (the Steps and Expected columns there are the pass conditions), on the harness's Story 007b page, and write the result **in that file's Result cell**. Tick here when done. This list covers every row there that is still empty or marked re-check:

| 007b evidence row (label in that file) | What is still open | Done |
|---|---|---|
| AC-1 Cancel | whole row (alt-tab mid-press) | [x] |
| AC-1 Reduce Motion | whole row (no press scale) | [x] |
| AC-2 Tapped slot | whole row (Dead + tap S1: only S1 outlined, nothing sent) | [x] |
| AC-2 Skill targets / AC-2 Potion targets | the visual re-check noted in their Result cells (flash / outline seen, not only logged) | [x] |
| AC-3 Lock pulse | whole row (S8 lock pulse, motion and Reduce Motion) | [x] |
| AC-3 Unknown | whole row, if its Result cell is still empty | [x] |
| AC-3 Solo / party (real taps) | whole row | [x] |
| AC-3 Reduce Motion | whole row | [x] |
| AC-5 Toast wrap | the "not dimmed when Dead" half (wrap already PASS) | [x] |
| AC-6 Sinks | whole row (chat line + MP bar flash in the log; runs with the two rows it names) | [x] |
| Perf guardrail | whole row ("Preset: 8 cooling down", "Profile 600 frames" on the 007b page) | [x] |

## Sign-off

- [x] Visuals confirmed by: user (Play Mode run, reported "all pass" in session)  Date: 2026-12-03 — screenshots not attached
