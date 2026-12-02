# Story 007b: Action Bar Taps and Feedback — Tap Recognition, Animations, Toasts, Strings

> **Epic**: Combat UI (Action Bar)
> **Status**: Ready
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27
> **Estimate**: 8 h (split from Story 007 at story readiness 2026-12-02)

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-14, 16, 18; `design/ux/action-bar.md` States → Blocked taps, Server rejections (potions), Transitions & Animations, Localization, AC-AB-05, AC-AB-06, AC-AB-16
**Requirement**: `TR-cui-001` (tap → action), `TR-cui-002` (cooldown feedback)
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

- [ ] **AC-1 Tap recognition**: a new `SlotPressRecognizer` (`src/Client/UI/CombatUI/`) on each slot: pointer down → up within < 500 ms and < 8 dp movement = tap → `ActionBarTapPipeline.OnSlotTapped(slotIndex)`; ≥ 8 dp movement or `PointerCancelEvent` = no tap; a hold ≥ 500 ms = no tap (Story 008 adds the long-press on the same recognizer). Two fingers on two slots are independent. Slot press animation: scale 0.95 → 1.0, 80 ms (Reduce Motion: none).
- [ ] **AC-2 Decision wiring**: the presenter renders every `ActionBarTapDecision` returned by `OnSlotTapped`, `OnSkillCastResult` and `OnUseItemRejected`, queued and drained in `Update()` (no VisualElement writes from the message path).
- [ ] **AC-3 Feedback → response**, one row per `ActionBarFeedback` value (strings exact, English, from `ActionBarStrings`):

  | Value | Response |
  |---|---|
  | `None`, `Silent` | nothing |
  | `EmptySlotHint` | toast "Hold to set this slot." |
  | `LockedPulse` | lock-icon pulse 1.0 → 1.2 → 1.0, 200 ms (Reduce Motion: lock tint flash) + toast "Unlocks at Level {X}." (X = decision `UnlockLevel`) |
  | `Shake` | shake ±4 dp horizontal, 3 cycles, 180 ms (Reduce Motion: red outline 200 ms); no toast |
  | `CooldownLine` | line "{name} is on cooldown." to `ILocalChatLineSink` (party); no shake, no toast |
  | `CooldownToast` | toast "{name} is on cooldown." (solo); no shake |
  | `SelectTarget` | toast "Select a target" |
  | `NoPotionsLeft` | shake + toast "No potions left." |
  | `NoPotionsLeftToast` | toast "No potions left." (no shake) |
  | `FullHp` / `FullMp` | shake + toast "Already at full HP." / "Already at full MP." |
  | `NoMpToRestore` | toast "You have no MP to restore." |
  | `SomethingWentWrong` | toast "Something went wrong. Try again." |
  | `NoValidTarget` | toast "No valid target" |
  | `OutOfRange` | toast "Target out of range" |
  | `InsufficientManaFlash` | slot red flash 300 ms + `IMpBarFlashSink.FlashMpBar(500 ms)`; no toast |
  | `SilencedFlash` | slot purple tint flash 300 ms + X overlay 500 ms + toast "Cannot cast while silenced" |
  | `ServerErrorToast` | toast "Server error" |
  | unknown value | nothing + one warning |

  `{name}` = `IActionSlotPresentationSource.GetSkillName` for a skill, `IItemDatabase` `DisplayName` for a potion. Flash colours come from `USS_HUD_Theme.uss` tokens (add Red / Purple flash tokens if missing). Under Reduce Motion, flashes stay (colour, no motion); shake, pulse and press scale are replaced as listed.
- [ ] **AC-4 Strings**: `ActionBarStrings` (`src/Client/UI/CombatUI/ActionBarStrings.cs`) holds every string above as a `const string`, the two templates with named placeholders `{X}` / `{name}` filled by one `Format` helper (no word-order assumptions). No localization system exists yet; this class is the single place a future string table replaces.
- [ ] **AC-5 Toast**: one toast element over the bar in the Combat UI UXML (`PickingMode.Ignore`), visible for `CombatUIConfig.ToastDurationMs` (2000), wraps to two lines and never truncates, ≥ 14 sp. A new toast replaces the showing one and restarts the timer (no queue).
- [ ] **AC-6 Sinks**: `ILocalChatLineSink.AddLocalLine(string)` and `IMpBarFlashSink.FlashMpBar(int durationMs)` live in `src/Foundation/CombatUI/` (SharedAllowList); the harness implements both as an on-screen log. The chat panel and HUD composition implement them later.
- [ ] **AC-7 Harness**: harness buttons fire each decision of AC-3 on a chosen slot, toggle solo / party and Reduce Motion, and let a mouse click / drag exercise AC-1.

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

- **AC-1 Tap**: Setup: harness. Verify: 499 ms → tap; 500 ms → no tap; 9 dp drift → no tap; simulated `PointerCancelEvent` → no tap; two slots pressed together → two taps. Pass: all five (fake sender / pipeline log).
- **AC-3 Feedback**: Setup: harness fires each value on S2. Verify: screen recording + toast text. Pass: each row as listed; no shake on `CooldownLine` / `CooldownToast` / `NoPotionsLeftToast`; Reduce Motion replacements correct.
- **AC-4 Strings**: Pass: optional EditMode test — every `ActionBarFeedback` value with a toast maps to a non-empty string; templates fill `{X}` / `{name}`.
- **AC-5 Toast**: Setup: fire two toasts 500 ms apart; fire a long string. Pass: second replaces the first and lasts 2 s; long string wraps to two lines, no ellipsis.
- **AC-6 Sinks**: Pass: party `CooldownLine` and `InsufficientManaFlash` appear in the harness log.

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/combat-ui-action-bar-feedback-evidence.md` (screen recordings / screenshots per feedback value) — sign-off required. Optional EditMode test `tests/EditMode/CombatUI/ActionBarStrings_tests.cs`.

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 006 (Complete), Story 007
- Unlocks: Story 008
