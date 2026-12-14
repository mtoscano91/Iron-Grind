# Quick Design Spec: Tap a mob to select it

**Type**: Addition
**System**: Combat targeting (client)
**GDD Reference**: `design/gdd/skill-system.md` — Target Selection (`SingleHostile`); `design/gdd/hud.md` — Target states; `design/ux/interaction-patterns.md` — Enemy Tap-to-Target
**Date**: 2026-12-14
**Estimated Implementation**: ~4 h

## Change Summary

Touching a living mob in the world selects it. Until now only a test button could select one.

## New Rules

1. **Touch-down selects.** A touch that begins on a living mob selects it at once. That touch does not start the joystick or the camera drag. It works on both halves of the screen and while another finger holds the joystick.
2. **UI first.** A touch on a HUD element never selects a mob behind it.
3. **Touch area.** The mob's shape on screen, widened to at least 44 × 44 dp around its center.
4. **Overlap.** When several areas contain the touch, the mob whose center on screen is closest to the finger wins; then the one closest to the camera.
5. **Switch.** Touching another mob changes the target. Touching the current target sends nothing, because the server restarts the attack timer on every selection (auto-attack-combat.md Rule 3).
6. **Not selectable**: dead mobs (decided 2026-12-10), players, mobs behind the camera or outside the screen. While the local player is dead or respawning nothing can be selected.
7. **Empty ground keeps the target.** User decision 2026-12-14; replaces "tapping empty space clears hostile target" in the skill design, because every touch to move would drop the target. The target frame deselects.

## Risk to Watch

Every mob on the left half of the screen takes a piece of the joystick area. If starting the joystick becomes unreliable in crowded fields, limit selection to short taps or shrink the area for distant mobs. Judge it in a play test.

## Out of Scope

Selecting players (needed for healing and the player card), a selection ring or highlight on the mob (ring added later: `selection-ring-2026-12-14.md`), walls hiding a mob, and a "next target" button.

## Acceptance Criteria

- [x] AC-1: A touch on a living mob sends one `SetTarget` with its id, and starts neither joystick nor camera drag.
- [x] AC-2: A touch beside every mob starts the joystick or the camera drag as before and sends nothing.
- [x] AC-3: A mob smaller than 44 dp on screen is hit up to 22 dp from its center.
- [x] AC-4: With overlapping mobs, the center closest to the finger wins.
- [x] AC-5: Touching the current target sends nothing and still does not start the joystick.
- [x] AC-6: Dead mobs, players and mobs behind the camera are never selected. Nothing is selected while the local player is dead.
- [x] AC-7: A touch on a HUD element never selects a mob.
- [x] AC-8: A second finger selects a mob while the first keeps the joystick.
- [x] AC-9 (manual): in the ClientBootstrap scene, mobs can be selected and switched by touch, and moving still works around them. PASS 2026-12-14, `production/qa/evidence/tap-to-target-evidence.md`.
- [x] No regression: the EditMode suite passes (`!Database`): 10893 passed / 0 failed, 2026-12-14.

## GDD Update Required?

Yes, applied with this spec: `skill-system.md` Target Selection (empty space), `interaction-patterns.md` (Enemy Tap-to-Target row).
