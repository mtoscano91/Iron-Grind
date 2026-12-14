# Evidence: player HP and MP bars (AC-9, manual run)

**Spec**: `design/quick-specs/player-resource-bars-2026-12-14.md`
**Type**: UI (manual walkthrough; AC-1 to AC-8 are covered by EditMode tests)
**Date**: 2026-12-14
**Tester**: user (main Editor, ClientBootstrap scene, mouse input); logs read by Claude
**Build**: client `82b0075` (amber HP bar); zone 1 pid 8220, no server change
**Result**: PARTIAL. The low-health alert and the death state were not reached.

| Check | Result | Evidence |
|-------|--------|----------|
| Layout clear of the debug buttons, both numbers visible | **PASS** | `hp-mp-bar.png` (325 / 440 and 170 / 220). No target is selected in it. |
| Bars follow damage, healing and skill use | **PASS (user)** | "Everything is working as intended." Log: HP 420 to 273, refilled to 440 / 440 at 20:42:26Z, then down to 155; MP 220 to 20 in 50-point steps. |
| MP bar flashes red when a skill fails for lack of mana | **PASS** | The user saw a red glow on the MP bar; one `InsufficientMana` rejection at 20:43:12.694Z with MP at 20 / 220. |
| Low-health alert (HP at 30% or less) | **NOT RUN** | Lowest HP was 155 / 440 (35%); the alert starts at 132. Covered by EditMode tests only. |
| HP at 0 while dead, then refilled | **NOT RUN** | The player did not die. Covered by EditMode tests only. |
| Errors | None | No exceptions in the client or zone log. |

## Findings

- The user expected a red HP bar. The amber came from the art bible. Changed to HP Red `#B3262E` after the run; low health keeps the brighter `#E84040`.

## Still to check

- The HP Red bar, and whether the change to the brighter red at low health is noticeable.
- The low-health alert and the death state in play.
