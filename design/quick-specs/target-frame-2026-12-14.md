# Quick Design Spec: Target frame and auto-run button position

**Type**: Addition
**System**: HUD
**GDD Reference**: `design/gdd/hud.md` — CR-HUD-11, CR-HUD-19, CR-HUD-20; `design/ux/hud.md` — Target Frame, Auto-Run Toggle
**Date**: 2026-12-14
**Estimated Implementation**: ~5 h

## Change Summary

Builds the target frame the HUD design already describes, with a health number and without the level badge. Moves the auto-run button to its designed place at the bottom left.

## Motivation

Found in the mob healing play test: the player cannot see the target's health, and the auto-run button sits on the right edge, where it overlaps the auto-attack button by a few units on a small iPhone.

## New Rules

### Target frame

1. A 180 × 52 dp panel at the top center, 8 dp below the safe area. Panel Dark background, 1 dp Panel Border.
2. **Row 1**: the mob's name, 13 sp. A name that does not fit ends in "…".
3. **Row 2**: health bar, Danger Alert `#E84040` fill, 14 dp tall, with `current / max` centered on it in 10 sp. The UX spec has an 8 dp bar without a number; the bar is taller so the number is readable (user decision 2026-12-14).
4. **No level badge** until mobs have levels (user decision 2026-12-14).
5. Shown while a hostile target is selected, known to the client and alive, and the local player is not dead or respawning. Hidden otherwise, in the same frame.
6. The values come from the client's entity registry (`EntityHealthUpdate`). If updates stop, the last known health stays.
7. A tap anywhere on the frame deselects: it sends `SetTarget` with target 0. The server stops auto-attacking; the toggle stays on and its border dims. The frame stops the camera drag under it.
8. Appears with a 100 ms slide down (12 dp) and fade. No motion with Reduce Motion. Hides at once.
9. **Names** come from a display name per mob type in `EntityVisualCatalog`. A type without a name shows "Monster".

### Auto-run button

10. Bottom left: 8 dp from the left and 72 dp from the bottom of the safe area. Same size and look as today.
11. The joystick does not start within 44 dp of the button's center. Such a touch does nothing.

## Out of Scope

The player's own HP, MP and charge bars (still placeholders), the buff tray, tapping mobs in the world to select them, and health bars over mobs.

## Affected Systems

| System | Impact | Action Required |
|--------|--------|-----------------|
| HUD | New target frame | Code; UX spec updated |
| Movement | Button position, joystick exclusion | Code |
| Entity Display | Display name per mob type | Code and asset |
| Server | None | No rebuild |

## Acceptance Criteria

- [x] AC-1: Selecting a living mob shows the frame with its name, health number and bar fill.
- [x] AC-2: A health change updates the number and the fill in the same frame; an unchanged frame does no work and allocates nothing.
- [x] AC-3: The frame hides when the mob dies or leaves, when the target is cleared, and while the local player is dead.
- [x] AC-4: A tap sends one `SetTarget(0)`, and the frame hides.
- [x] AC-5: Switching targets shows the new mob's values at once, without replaying the slide.
- [x] AC-6: An unnamed mob type shows "Monster". Every mob in the shipped roster has a name.
- [x] AC-7: The frame survives a rebuild of the HUD document.
- [x] AC-8: The joystick does not start within 44 dp of the auto-run button, and still starts elsewhere on the left half.
- [x] AC-9 (manual): in the ClientBootstrap scene the frame follows a fight, tapping it deselects, and the auto-run button is at the bottom left, clear of the auto-attack button. PASS 2026-12-14, `production/qa/evidence/target-frame-evidence.md`.
- [x] No regression: the EditMode suite passes (`!Database`): 10879 passed / 0 failed, 2026-12-14.

## GDD Update Required?

Yes, applied with this spec: `design/ux/hud.md` Target Frame (bar height, number, no badge yet).
