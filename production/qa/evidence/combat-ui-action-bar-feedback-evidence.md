# Evidence — Combat UI Story 007b: Action Bar Taps and Feedback

> **Story**: `production/epics/combat-ui/story-007b-action-bar-feedback.md`
> **Type**: UI (manual walkthrough + screenshots / screen recordings; sign-off required)
> **Status**: Run 1 done 2026-12-02 (Editor, log read from Editor.log). Slot shake removed after run 1 (user decision 2026-12-02: red outline 200 ms for everyone). Run 2 done 2026-12-03 (Story 009 TD-123 rows, user confirmed). Run 3 done 2026-12-03: AC-1 Tap press dip and AC-3 Each value PASS (user). All rows PASS; signed off.

## Setup

1. Open `Assets/Scenes/DevHarness/ActionBarHarness.unity` (Story 007 harness scene; if missing: Tools → HUD → **Bootstrap Combat UI Action Bar**, then **Add Action Bar Test Harness**).
2. Game view: iPhone SE landscape (667 × 375), Scale at its minimum (memory `reference_hud_harness_game_view`).
3. Enter Play Mode. Debug buttons are top-left on two pages: press **"Page: Story 007 → 007b"** first (the 007b page also has "Preset: mixed bar", "Dead on / off", "Reduce Motion on / off" and "Profile"); the on-screen log is bottom-left (taps, requests, chat lines, MP bar flashes — also in the Console with `[ActionBarHarness]`).
4. Harness world: solo by default, no target, every fake skill is `Self`-targeted (so a ready skill tap sends a `SkillCastRequest`).

## Automated part

| Check | Result |
|---|---|
| `tests/EditMode/CombatUI/SlotPressRecognizer_tests.cs` (AC-1 thresholds, required) | PASS — 19/19 |
| `tests/EditMode/CombatUI/ActionBarFeedback_tests.cs` (AC-2 server-result slot matching, AC-3 response table, AC-4 strings + name resolution + fallbacks, AC-5 toast replace / timer, motion curves, animator incl. Reduce Motion and boundaries) | PASS — 57/57 (whole suite `!Database` 9809/9809, 17:13:23Z 2026-12-02) |

## Manual checks

**Reset between rows:** press "Preset: mixed bar (AC-2)" before each row unless the row says otherwise — the "007b Server …" and "… cooldown toast" buttons rewrite S1 / S3 / S6. "Preset: mixed" gives S1 Skill 1, S2 Skill 2 (30 s cooldown), S3 HP Small, S4 HP Medium (stock 1), S5 Skill 3, S6 MP Medium (stock 0), S7 empty, S8 Skill 8 **locked** (Lv 12), bar expanded, solo.

| AC | Steps | Expected | Result / screenshot |
|---|---|---|---|
| AC-1 Tap | Click S1 (ready skill) | Log: "Tap S1 -> SentSkillCast None" and "SkillCastRequest skill 1"; slot dips to 0.95 and returns over 80 ms | Log PASS (run 1): taps on S1, S2, S5 → SentSkillCast + SkillCastRequest; S6 (MP Medium, stock 0) → "Feedback NoPotionsLeft". Press dip: PASS — user confirmed (run 3, 2026-12-03) |
| AC-1 Drag | Press S1, drag ≥ 8 dp off it, release | No "Tap S1" line; slot returns to 1.0 | PASS — user confirmed (run 1) |
| AC-1 Hold | Press S1, hold > 1 s, release | No "Tap S1" line | PASS — user confirmed (run 1) |
| AC-1 Cancel | Press S1 and, still holding, alt-tab away from the Editor (or release outside the Game view); come back | No "Tap S1" line; S1 back at scale 1.0 (lost capture / `PointerCancelEvent` path) | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-1 Reduce Motion | "Reduce Motion on / off" → on, click S1 | No press scale | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-2 Skill targets | "007b Server InsufficientMana (S1+S3)" | S1 and S3 (both Skill 1) flash red 300 ms; **one** "[MP bar flash] 500 ms" line | Log PASS (run 1): one "[MP bar flash] 500 ms" right after "Server SkillCastResult skill 1 InsufficientMana". Red flash visual: PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-2 Potion targets | "007b Server potion reject (S3+S6)" | Log "TryUse HP Small -> Sent"; S3 and S6 (both HP Small) show the red outline together; the HP arc on them clears | Log PASS (run 1, 14:2x): "TryUse HP Small -> Sent; server UseItemRejected #1 CharacterDead" x2. Outline visual: PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-2 Tapped slot | "Dead on / off" → on, click S1 | Only S1 shows the red outline; log "Tap S1 -> Feedback Shake" (enum name kept) | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-3 Each value | "007b Feedback slot" = S2 (default), then "007b Fire all (2.5 s apart)" — record the screen | Each row of the story AC-3 table: exact toast text; red outline on Shake / NoPotionsLeft / FullHp / FullMp only; **no outline** on CooldownLine / CooldownToast / NoPotionsLeftToast; CooldownLine → "[chat] Skill 2 is on cooldown."; red flash + MP log on InsufficientManaFlash; purple flash + X 500 ms + toast on SilencedFlash; nothing on None / Silent; LockedPulse on S2 shows the toast "Unlocks at Level 12." (S2 has no lock icon, so no pulse is visible — see next row) | PASS — user confirmed (run 3, 2026-12-03, "Fire all" on S2) |
| AC-3 Lock pulse | "Preset: mixed" (bar expanded), press "007b Feedback slot" until it reads S8, cycle "007b Feedback" to LockedPulse, "007b Fire feedback"; then "Reduce Motion on / off" → on and fire again | Motion: lock icon pulses 1.0 → 1.2 → 1.0 in 200 ms + toast "Unlocks at Level 12."; Reduce Motion: no scale, the lock flashes amber (`--color-xp-fill`) for 200 ms + the same toast | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-3 Unknown | Cycle "007b Feedback" to "unknown (200)", fire it **twice** | Nothing on screen; exactly **one** Console warning "No response for ActionBarFeedback value 200" | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-3 Solo / party (real taps) | "Preset: mixed" (S2 cooling, solo), click S2 twice; "Preset: mixed" again, "007b Solo / party" → party, click S2 | Solo: first tap → toast "Skill 2 is on cooldown.", second tap → nothing (once per cooldown); party: chat line "[chat] Skill 2 is on cooldown.", no toast, no shake | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-3 Reduce Motion | Reduce Motion on; on S2 fire Shake, InsufficientManaFlash, SilencedFlash | Shake → the same red outline 200 ms as without Reduce Motion; flashes unchanged | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-4 Strings | "007b No-name cooldown toast (S1)" | Toast "That skill is on cooldown." | PASS — user confirmed (run 1) |
| AC-5 Toast replace | "007b Two toasts 500 ms apart" | "Select a target" replaced by "Server error" after 0.5 s, which then stays 2 s | PASS — user confirmed; log shows the pair fired 3 times (run 1) |
| AC-5 Toast wrap | "007b Long-name cooldown toast (S1)"; then "Dead on / off" → on and repeat | Wraps to two lines, no ellipsis, ≥ 14 sp, over the bar; not dimmed when Dead | Wrap PASS — user confirmed (run 1). Not-dimmed-when-Dead: PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| AC-6 Sinks | AC-3 Solo / party + AC-2 Skill targets rows | Chat line and MP bar flash lines appear in the on-screen log | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |
| Perf guardrail | "Preset: 8 cooling down", "Profile 600 frames" | Presenter marker avg ≤ 0.3 ms (unchanged from Story 007) | PASS — user confirmed (run 2, 2026-12-03, Story 009 TD-123) |

## Sign-off

- [x] Visuals confirmed by: user  Date: 2026-12-03 (runs 1–3; device rows → TD-122)
