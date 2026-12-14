# Evidence: target frame and auto-run button (AC-9, manual run)

**Spec**: `design/quick-specs/target-frame-2026-12-14.md`
**Type**: UI (manual walkthrough; AC-1 to AC-8 are covered by EditMode tests)
**Date**: 2026-12-14
**Tester**: user (main Editor, ClientBootstrap scene, mouse input); logs read by Claude
**Build**: client `307d924`; zone server built from `3981f46` (no server change since)

| Check | Result | Evidence |
|-------|--------|----------|
| The frame follows a fight | **PASS** | User: "health bar and auto-run button work". Client log 17:18:35Z to 17:19:26Z: four targets from full health to dead, one Enraged (82 HP). |
| A tap deselects | **PASS** | 17:23:45.285Z and 17:23:47.047Z `target frame tapped: deselect sent`, each followed by `target cleared` within 0.04 s. User: "deselecting worked as intended". |
| Auto-run button at the bottom left | **PASS (user)** | User's report; the button is not logged. |
| Errors | None | No exceptions in the client or zone log. |

## Limits

- Screenshot added later the same day, from the tap-to-target run: `health-bar.png`.
- Mouse input in the Editor; not tried on a device or with touch.

## Finding

The user expected to select and switch mobs by tapping them in the world, which was not built. Follow-up: `design/quick-specs/tap-to-target-2026-12-14.md`.
