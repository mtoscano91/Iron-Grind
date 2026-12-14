# Quick Design Spec: Player HP and MP bars

**Type**: Addition
**System**: HUD
**GDD Reference**: `design/gdd/hud.md` — CR-HUD-3, CR-HUD-4, CR-HUD-5, CR-HUD-19; `design/ux/hud.md` — Player Resource Cluster; `design/gdd/combat-ui.md` — `InsufficientMana`
**Date**: 2026-12-14
**Estimated Implementation**: ~4 h

## Change Summary

Shows the player's own HP and MP, which the client already receives but does not draw. Puts the numbers on the bars.

## New Rules

1. A 178 × 46 dp panel at the top left, 8 dp from the safe area: an HP bar (160 × 16 dp, HP Red `#B3262E`; amber until the manual run, then changed by user decision 2026-12-14) above an MP bar (160 × 12 dp, Skill Blue `#2E6EBF`).
2. Both bars carry `current / max`, centered, like the target frame. The UX spec had the HP number to the right of the bar and none for MP; that leaves about 10 dp to the target frame on a small iPhone (user decision 2026-12-14). A dark outline keeps the text readable on the fill.
3. HP slides over 150 ms on damage and changes at once on healing. MP slides over 120 ms both ways. Numbers change at once. With Reduce Motion nothing slides.
4. At 30% HP or less the fill turns Danger Alert `#E84040` and the border pulses in the same red at 2 Hz. With Reduce Motion the border stays lit.
5. The MP bar flashes red for 500 ms when a skill fails for lack of mana.
6. While dead or respawning HP shows 0 and the low-health alert is off. Until the first values arrive, and after leaving the zone, the bars are empty without numbers.
7. The panel never takes a touch, so it blocks neither the camera nor a mob tap, and it lies behind every other HUD element.

## Out of Scope

Name, level, gold, XP bar and charge bar (open question OQ-UX-HUD-1), and the heart, gem and skull icons, which have no art yet. Low health does not rest on color alone: the number and the pulsing border show it too.

## Acceptance Criteria

- [x] AC-1: Both bars show the right fill and `current / max`.
- [x] AC-2: Unknown, negative and too large values are safe.
- [x] AC-3: Damage and mana slide; healing, the first values and Reduce Motion are instant.
- [x] AC-4: The alert is on at 30% or less and off above it; the border pulses at 2 Hz, or stays lit with Reduce Motion.
- [x] AC-5: The MP bar flashes for the duration asked for; a second flash starts it again.
- [x] AC-6: While dead, HP shows 0 without the alert.
- [x] AC-7: No part of the panel takes a touch.
- [x] AC-8: A frame without changes allocates nothing.
- [ ] AC-9 (manual): in the ClientBootstrap scene the numbers are readable, the bars follow damage, healing and skill use, the low-health alert is noticeable, and nothing overlaps. **Partial** 2026-12-14: everything passed except the low-health alert and the death state, which the run never reached (lowest HP 35%); the red bar is also still to be seen. See `production/qa/evidence/player-resource-bars-evidence.md`.
- [x] No regression: the EditMode suite passes (`!Database`): 10936 passed / 0 failed, 2026-12-14.

## GDD Update Required?

Yes, applied with this spec: `design/gdd/hud.md` CR-HUD-3 to CR-HUD-5 and CR-HUD-19; `design/ux/hud.md` Rows 2 and 3. For the red bar: art bible 4.1, 4.2, 4.4 and 4.5, `design/gdd/class-system.md`, `design/ux/party-panel.md`.
