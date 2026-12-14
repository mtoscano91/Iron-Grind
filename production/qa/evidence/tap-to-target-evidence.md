# Evidence: tap a mob to select it (AC-9, manual run)

**Spec**: `design/quick-specs/tap-to-target-2026-12-14.md`
**Type**: UI / input (manual walkthrough; AC-1 to AC-8 are covered by EditMode tests)
**Date**: 2026-12-14
**Tester**: user (main Editor, ClientBootstrap scene, mouse input); logs and screenshot read by Claude
**Build**: client `ee34581`; zone server built from `3981f46`; zone 1 pid 10360

| Check | Result | Evidence |
|-------|--------|----------|
| A tap selects and switches | **PASS** | Nine `SetTarget sent ... (tap)` lines, 17:57:31Z to 17:59:18Z, over mobs 13, 14, 15, 16, 51 and 53; each new target was set within 0.04 s. |
| Moving keeps the target, joystick still works | **PASS (user)** | "All working as intended". The joystick is not logged. |
| The target frame still deselects | **PASS** | 17:57:38.034Z `target frame tapped`, target cleared 0.03 s later. |
| Moving through a crowd | **Accepted** | User: "difficult to move between mobs, but that's why auto-run is there". |
| Errors | None | No exceptions in the client or zone log; clean logout. |

Screenshot: `health-bar.png` (target frame with a selected Bandicoot; auto-run button bottom left, clear of the auto-attack button). It also serves `target-frame-evidence.md`.

## Limits

- Touching the current target again leaves no log line, so "the attack rhythm is kept" rests on the user's report and AC-5's test.
- Mouse input in the Editor; not tried with fingers on a device, where touch areas matter most.

## Findings

- The risk named in the spec is real: mobs take joystick space in a crowd. The user accepts it for now. Check it again on a phone.
- Nothing in the world shows which mob is selected (see the screenshot). The selection ring is still open in `interaction-patterns.md`.
