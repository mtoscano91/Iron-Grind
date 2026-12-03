# Story 009: Auto-Attack Toggle (Zone E, above [+])

> **Epic**: Combat UI (Action Bar)
> **Status**: Complete
> **Layer**: Presentation
> **Type**: UI
> **Manifest Version**: 2026-11-27
> **Estimate**: M (≈ 1 day)

## Context

**GDD**: `design/gdd/combat-ui.md` CR-CUI-1 (amended 2026-11-30); `design/gdd/auto-attack-combat.md` Auto-Attack Toggle Button; `design/ux/action-bar.md` Layout Zones E3, Component Inventory, Accessibility, AC-AB-13, AC-AB-15
**Requirement**: `TR-cui-008`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-005: UI Toolkit (HUD-owned element); ADR-012 request sender
**ADR Decision Summary**: HUD element in UI Toolkit; the tap goes out through a Foundation request sender (`SetAutoAttack`, existing message 0xE050).

**Engine**: Unity 6.3 LTS | **Risk**: MEDIUM
**Engine Notes**: Animation via `style.scale` / USS transitions only.

**Control Manifest Rules (this layer)**:
- Required: `style.scale` for the punch / pulse; Reduce Motion honoured
- Forbidden: `VisualElement.transform` setter

---

## Acceptance Criteria

- [x] 44 dp pill at SE x 615–659, y 263–307, same place collapsed and expanded; ≥ 8 dp from S8 and [+].
- [x] OFF: dark panel, outline sword; ON: filled sword + Gold `#D4AF37` 1 dp border; ON + combat: pulse 1.0 → 1.05 → 1.0 on each beat; ON + prohibited: Ash `#4A4E57` border + diamond mark.
- [x] Tap: scale punch 1.0 → 1.15 → 1.0 (80 ms) and one `SetAutoAttack(on / off)` through a request sender; Reduce Motion: no punch, no beat pulse.
- [x] Disabled (50%) with the bar while `Dead` / `Respawning`; a tap shows the 200 ms red outline (`--color-danger-alert`, same with Reduce Motion) and sends nothing *(user decision 2026-12-03: red outline, not shake — `death-overlay.md` amended)*.
- [x] In town the NPC Interaction button sits left-aligned at x 375 above the top skill row (y 263–307 collapsed, 203–247 expanded) with no overlap with the toggle (AC-AB-15).
- [x] No haptics (user decision 2026-11-30).
- [x] The client owns the ON/OFF flag: a tap flips it, the icon changes in the same frame, and one `SetAutoAttack(new value)` goes out (R-OD, reliable). Combat / prohibited / beat come from the Foundation view and apply only while the flag is ON *(user decision 2026-12-03)*.

---

## Implementation Notes

- ON / OFF is the client's own flag (AC-7). Combat, prohibited and the beat event come from a Foundation view (fake in the harness; real in the Client State Mirror epic). No server → client message carries ON / OFF or prohibited today — only `CycleTimerBroadcast` (fill fraction) and `AutoFaceEvent` exist.
- The NPC button move is a layout change of the existing HUD element spec (`design/ux/hud.md`); if that button isn't built yet, implement only its position rule in the harness layout and note it.
- **Performance**: no measurable impact expected — one element, `style.scale` changes only.

---

## Out of Scope

- Auto-attack server logic (Auto-Attack Combat epic, Complete).
- Building the NPC Interaction button itself (only its position rule in the harness).
- The real auto-attack state view (Client State Mirror epic) and any server → client toggle-state message.

---

## QA Test Cases

- **AC-1 Position**: Setup: harness, collapsed and expanded. Pass: rect within 1 dp; unchanged across states.
- **AC-2 Looks**: Setup: harness sets each state; colourblind modes. Pass: each state distinguishable by icon fill / mark, not colour alone.
- **AC-3 Tap**: Pass: one `SetAutoAttack` per tap (sender fake log); punch visible; none under Reduce Motion.
- **AC-4 Dead**: Setup: harness Dead. Pass: toggle at 50%; tap shows the red outline; sender log empty.
- **AC-5 Town**: Setup: harness town flag + NPC in range. Pass: NPC button at x 375, no overlap (screenshots collapsed / expanded).
- **AC-7 Flag**: Pass: tap OFF → ON sends `SetAutoAttack(true)` and the icon fills the same frame; tap again sends `false`; view combat / prohibited ignored while OFF.
- **TD-123 (carried from 007b)**: on the harness 007b page, run the unrun rows — Reduce Motion, Dead + tap S1, S8 lock pulse, cooldown tap solo / party, alt-tab mid-press, toast while Dead, "Profile 600 frames" — and record them in `production/qa/evidence/combat-ui-action-bar-feedback-evidence.md`.

---

## Test Evidence

**Story Type**: UI
**Required evidence**: `production/qa/evidence/combat-ui-auto-attack-toggle-evidence.md` (screenshots) — sign-off required

**Status**: [x] Created — all rows PASS, sign-off 2026-12-03

---

## Dependencies

- Depends on: Story 007
- Unlocks: None

## Completion Notes
**Completed**: 2026-12-03
**Criteria**: 7/7 passing (manual Play Mode run, user confirmed; AC-6 by grep)
**Deviations**: None blocking. During the manual run, beats were changed to not pulse the toggle while Dead / Respawning (the beat is consumed, so no stale pulse on revival); regression test `test_auto_attack_controller_beat_while_dead_is_consumed_without_pulse`. Outside the story's own files, as agreed at readiness: `design/ux/death-overlay.md`, `design/ux/interaction-patterns.md` (red outline instead of shake for the toggle), and the TD-123 rows in `combat-ui-action-bar-feedback-evidence.md`. Screenshots not attached (advisory for UI). The two 007b rows not on the TD-123 list (AC-1 Tap press dip, AC-3 Each value) passed in a third run the same day.
**Test Evidence**: UI: `production/qa/evidence/combat-ui-auto-attack-toggle-evidence.md`; `tests/EditMode/CombatUI/AutoAttackToggle_tests.cs` 47/47 (suite `!Database` 9932/9932)
**Code Review**: Complete (`/code-review` 2026-12-03, all findings fixed)
