# Evidence: selection ring (AC-8, manual run)

**Spec**: `design/quick-specs/selection-ring-2026-12-14.md`
**Type**: Visual (manual walkthrough; AC-1 to AC-7 are covered by EditMode tests)
**Date**: 2026-12-14
**Tester**: user (main Editor, ClientBootstrap scene, mouse input); logs read by Claude
**Build**: client `bcaac96` (blue ring); zone 1 pid 14864, no server change

| Check | Result | Evidence |
|-------|--------|----------|
| Ring under the selected mob, moves on a switch, size, no flicker or trailing, hides correctly | **PASS (user)** | "Everything is working as intended", in answer to that checklist. |
| Targets were selected, switched and deselected | **PASS** | Eight `SetTarget sent ... (tap)` lines, 18:55:03Z to 18:55:18Z, over mobs 13 to 16; `target frame tapped` at 18:55:21Z. |
| Errors | None | No exceptions in the client or zone log when read. |

## Limits

- No screenshot was taken.
- The run used the blue ring. The color was changed to red `#E84040` afterwards at the user's request; only the material changed. Red against the orange mob capsules has not been confirmed yet.

## Findings

- The red ring is an exception to the art bible (4.2), which keeps red for "you are losing something". User decision.
