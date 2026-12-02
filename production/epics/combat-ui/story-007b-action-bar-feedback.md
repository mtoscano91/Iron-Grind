# Story 007b: Action Bar Taps and Feedback — Tap Recognition, Animations, Toasts, Strings

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete (2026-12-02)
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27
> **Estimate**: 9 h (split from Story 007 at story readiness 2026-12-02; +1 h for the pure recognizer + its test, readiness 2026-12-02)

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-14, 16, 18; `design/ux/action-bar.md` States → Blocked taps, Server rejections (potions), Transitions & Animations, Localization, AC-AB-05, AC-AB-06, AC-AB-16
**Requirement**: `TR-cui-005` (skill tap feedback), `TR-cui-006` (potion feedback), `TR-cui-004` (500 ms / 8 dp / `PointerCancelEvent` press thresholds, shared with Story 008)
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-008: Combat UI Framework (+ Amendment A1); ADR-005: UI Toolkit
**ADR Decision Summary**: pointer events with the Unity 6.0 names; the presenter drains queued inputs in `Update()`; message handlers never write VisualElements; positional animation via `style.translate`.

**Engine**: Unity 6.3 LTS | **Risk**: MEDIUM
**Engine Notes**: Pointer events (`PointerDownEvent` / `PointerMoveEvent` / `PointerUpEvent` / `PointerCancelEvent`) and pointer capture with the 6.0 API; no `PreventDefault()` / `ExecuteDefaultAction…`. `[SerializeField]` on fields only.

**Control Manifest Rules (this layer)**:
- Required: UI Toolkit only; `PickingMode.Ignore` on every overlay leaf (toast, flash overlays, X overlay); positional animation via `style.translate`
- Forbidden: `VisualElement.transform` setter; writing VisualElements from message handlers; deprecated event names
- Guardrail: tap path and feedback add no per-frame allocation (Story 007 perf marker stays ≤ 0.3 ms)

---

## Acceptance Criteria

- [x] **AC-1 Tap recognition**: two parts.
  - **Logic** — `SlotPressRecognizer` (`src/Foundation/CombatUI/`, SharedAllowList, no UnityEngine types): `Down(pointerId, timeMs, x, y)`, `Move(pointerId, x, y)`, `Up(pointerId, timeMs, x, y)` → bool tap, `Cancel(pointerId)`. Tap = up within < 500 ms of down and every position (move and up) < 8 dp from the down position; a move ≥ 8 dp or `Cancel` ends the press (a later up returns false); held ≥ 500 ms = no tap (Story 008 adds the long-press here). One recognizer per slot, state per `pointerId`, so two fingers on two slots are independent. Thresholds are constants (`TAP_MAX_MS = 500`, `TAP_SLOP_DP = 8`).
  - **Adapter** — `SlotPressInput` (`src/Client/UI/CombatUI/`) registers `PointerDownEvent` / `PointerMoveEvent` / `PointerUpEvent` / `PointerCancelEvent` (+ `PointerCaptureOutEvent` → `Cancel`) on each slot, captures the pointer on down, and feeds the recognizer. **Clock**: the event's `timestamp` (ms). **dp**: `evt.position` in panel units — the Combat UI panel uses `ConstantPixelSize` like the HUD, so 1 dp = 1 panel unit, as in `SkillBarConstants`. A tap calls `ActionBarTapPipeline.OnSlotTapped(slotIndex)`. The slot root is pickable; its children (icon, arc, labels, overlays) are `PickingMode.Ignore`.
  - Slot press animation: scale 0.95 → 1.0, 80 ms (Reduce Motion: none).
- [x] **AC-2 Decision wiring**: the presenter renders every `ActionBarTapDecision` returned by `OnSlotTapped`, `OnSkillCastResult` and `OnUseItemRejected`, queued and drained in `Update()` (no VisualElement writes from the message path). **Target slots**: a decision from `OnSlotTapped` animates the tapped slot. A server-result decision (no slot index) animates **every slot bound to that skill** (`SkillId`) or, for a potion, **every slot bound to that `ItemId`** — the same rule as the potion cooldown arc on every slot of its type; a slot in the collapsed row animates out of sight. Toasts and chat lines are shown once per decision, not once per slot.
- [x] **AC-3 Feedback → response**, one row per `ActionBarFeedback` value (strings exact, English, from `ActionBarStrings`):

  | Value | Response |
  |---|---|
  | `None`, `Silent` | nothing |
  | `EmptySlotHint` | toast "Hold to set this slot." |
  | `LockedPulse` | lock-icon pulse 1.0 → 1.2 → 1.0, 200 ms (Reduce Motion: lock tint flash) + toast "Unlocks at Level {X}." (X = decision `UnlockLevel`) |
  | `Shake` | red outline 200 ms (`--color-danger-alert`), same with Reduce Motion; no toast. *(Amended 2026-12-02 at /story-done, user decision: no slot shake anywhere on the bar; the enum keeps its name.)* |
  | `CooldownLine` | line "{name} is on cooldown." to `ILocalChatLineSink` (party); no outline, no toast |
  | `CooldownToast` | toast "{name} is on cooldown." (solo); no outline |
  | `SelectTarget` | toast "Select a target" |
  | `NoPotionsLeft` | red outline + toast "No potions left." |
  | `NoPotionsLeftToast` | toast "No potions left." (no outline) |
  | `FullHp` / `FullMp` | red outline + toast "Already at full HP." / "Already at full MP." |
  | `NoMpToRestore` | toast "You have no MP to restore." |
  | `SomethingWentWrong` | toast "Something went wrong. Try again." |
  | `NoValidTarget` | toast "No valid target" |
  | `OutOfRange` | toast "Target out of range" |
  | `InsufficientManaFlash` | slot red flash 300 ms + `IMpBarFlashSink.FlashMpBar(500 ms)`; no toast |
  | `SilencedFlash` | slot purple tint flash 300 ms + X overlay 500 ms + toast "Cannot cast while silenced" |
  | `ServerErrorToast` | toast "Server error" |
  | unknown value | nothing + one warning |

  `{name}` = `IActionSlotPresentationSource.GetSkillName` for a skill, `IItemDatabase` `ItemDefinition.DisplayName` for a potion. **Fallback**: if the name is null / empty or the item is not in the database, `CooldownLine` / `CooldownToast` use the fixed strings "That skill is on cooldown." / "That potion is on cooldown." instead of the template. Flash colours come from `USS_HUD_Theme.uss` tokens: red flash and red outline reuse `--color-danger-alert`; add `--color-silenced-flash` (purple). **X overlay**: one `SlotSilencedX` element per slot in `UI_ActionBar.uxml` / built by `ActionSlotView` (`PickingMode.Ignore`, hidden by default, centered over the icon), shown 500 ms by `SilencedFlash`. Under Reduce Motion, flashes and the red outline stay (colour, no motion); the lock pulse and press scale are replaced as listed; the lock tint flash uses the amber `--color-xp-fill`.
- [x] **AC-4 Strings**: `ActionBarStrings` (`src/Client/UI/CombatUI/ActionBarStrings.cs`) holds every string above (including the two fallbacks) as a `const string`, the two templates with named placeholders `{X}` / `{name}` filled by one `Format` helper (no word-order assumptions). No localization system exists yet; this class is the single place a future string table replaces.
- [x] **AC-5 Toast**: one toast element (`ActionBarToast`) over the bar in `Assets/UI/HUD/CombatUI/UI_ActionBar.uxml` (`PickingMode.Ignore`), visible for `CombatUIConfig.ToastDurationMs` (2000), wraps to two lines and never truncates, ≥ 14 sp. A new toast replaces the showing one and restarts the timer (no queue).
- [x] **AC-6 Sinks**: `ILocalChatLineSink.AddLocalLine(string)` and `IMpBarFlashSink.FlashMpBar(int durationMs)` live in `src/Foundation/CombatUI/` (SharedAllowList); the harness implements both as an on-screen log. The chat panel and HUD composition implement them later.
- [x] **AC-7 Harness**: harness buttons fire each decision of AC-3 on a chosen slot, toggle solo / party and Reduce Motion, and let a mouse click / drag exercise AC-1.

---

## Implementation Notes

- Extend the Story 007 presenter; reuse its `CombatUIConfig`, `IReduceMotionSource`, `IActionSlotPresentationSource`.
- Formatting the toast strings allocates; that is fine on taps (not per frame). Do not format in `Update()`.
- `ActionBarFeedback.cs` / `ActionBarTapDecision.cs` doc comments say "Story 007" — point them at Story 007b.

---

## Out of Scope

- Long-press, progress ring, binding menu (Story 008); auto-attack toggle (Story 009); the chat panel and the real MP bar flash (HUD / chat epics); a localization system; rejection sounds (Audio).

---

## QA Test Cases

- **AC-1 Tap (automated, required)**: `SlotPressRecognizer_tests.cs`. Verify: up at 499 ms → tap; up at 500 ms → no tap; move 7.9 dp then up → tap; move 8 dp then back and up → no tap; up 8 dp away → no tap; `Cancel` then up → no tap; up without down → no tap; two pointer ids interleaved → two independent taps; a new down after a finished press starts clean. Pass: all.
- **AC-1 Tap (manual)**: Setup: harness. Verify: mouse click on a slot → pipeline log shows `OnSlotTapped(slot)`; click-and-drag off the slot → no tap; press held > 1 s → no tap. Pass: all three.
- **AC-2 Target slots**: Setup: harness, same skill bound on S1 and S3. Verify: fire a server `InsufficientMana` result → both S1 and S3 flash, one MP bar flash in the log; tap S1 with the bar dead → only S1 shows the red outline. Pass: both.
- **AC-3 Feedback**: Setup: harness fires each value on S2. Verify: screen recording + toast text. Pass: each row as listed; no outline on `CooldownLine` / `CooldownToast` / `NoPotionsLeftToast`; Reduce Motion replacements correct.
- **AC-4 Strings**: Pass: optional EditMode test — every `ActionBarFeedback` value with a toast maps to a non-empty string; templates fill `{X}` / `{name}`; null / empty name → fallback string.
- **AC-5 Toast**: Setup: fire two toasts 500 ms apart; fire a long string. Pass: second replaces the first and lasts 2 s; long string wraps to two lines, no ellipsis.
- **AC-6 Sinks**: Pass: party `CooldownLine` and `InsufficientManaFlash` appear in the harness log.

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/combat-ui-action-bar-feedback-evidence.md` (screen recordings / screenshots per feedback value) — sign-off required. **Required** EditMode test `tests/EditMode/CombatUI/SlotPressRecognizer_tests.cs` (AC-1 thresholds). EditMode test `tests/EditMode/CombatUI/ActionBarFeedback_tests.cs` (response table, slot matching, strings, toast, animator).

**Status**: [x] Created 2026-12-02 — runs 1 and 2 recorded; unrun rows → TD-123

---

## Dependencies

- Depends on: Story 006 (Complete), Story 007
- Unlocks: Story 008

---

## Completion Notes

**Completed**: 2026-12-02 — COMPLETE WITH NOTES (lean: QL-TEST-COVERAGE and LP-CODE-REVIEW skipped; `/code-review` done, all findings applied)
**Criteria**: 7/7. Automated: `SlotPressRecognizer_tests.cs` 19/19, `ActionBarFeedback_tests.cs` 56/56; suite (!Database) 9808/9808 (17:45:49Z). Manual (Editor, two runs, Editor.log): real taps S1/S2/S3/S5/S6 through the pipeline; Fire all (19 values + unknown → one warning); server InsufficientMana → one MP flash + red flash on S1 + S3; potion reject → red outline on S3 + S6; party chat line; user confirmed toast text / replace / wrap / no-name fallback, drag and hold, press dip, red / purple flashes + X, red outline. Not run (→ TD-123): Reduce Motion (amber lock, no press dip), Dead + tap, S8 lock pulse, real cooldown tap solo vs party, alt-tab cancel, toast not dimmed when Dead, Profile 600 frames (device perf stays TD-122).
**Deviations** (advisory):
1. **No slot shake** (user decision 2026-12-02, during the manual pass: the shake was not seen and is not wanted): every blocked tap shows a 200 ms red outline (`--color-danger-alert`), with or without Reduce Motion; press dip and lock pulse kept. Amended: AC-3 table above, `design/ux/action-bar.md`, `design/gdd/combat-ui.md` (CR-CUI-16 check 3 + potion checks, CR-CUI-18 `CasterNotAlive`, Visual table, AC-CUI-14), `design/gdd/consumable-use-system.md`, `design/ux/death-overlay.md` (slot rows), `design/ux/interaction-patterns.md` (Shake Feedback "Used In"). The Foundation enum value keeps its name `ActionBarFeedback.Shake` (story 006 API, docs say "red outline"); the client effect is `SlotFeedbackEffects.RedOutline`.
2. Lock tint colour fixed as `--color-xp-fill` (the story gave none); new theme colour `--color-silenced-flash`.
3. Extra public presenter API for the harness: `ShowFeedback(decision, slot)`, `TapProcessed` event, `Toast`.
4. Harness buttons split into two pages ("Page: Story 007 → 007b") so they fit a 667 × 375 Game view at Scale 1x.
**Open question**: the death overlay's auto-attack toggle and bag button (not action bar slots) still use the Shake Feedback pattern — decide when those are built (auto-attack toggle: Story 009).
**Test Evidence**: `production/qa/evidence/combat-ui-action-bar-feedback-evidence.md` (UI); `tests/EditMode/CombatUI/SlotPressRecognizer_tests.cs`, `tests/EditMode/CombatUI/ActionBarFeedback_tests.cs`
**Code Review**: Complete (2026-12-02, CHANGES REQUIRED → all applied)
**Tech debt**: TD-123 (manual rows not run)
