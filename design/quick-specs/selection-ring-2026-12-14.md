# Quick Design Spec: Selection ring

**Type**: Addition
**System**: Combat targeting (client)
**GDD Reference**: `design/ux/interaction-patterns.md` — Enemy Tap-to-Target; `design/quick-specs/tap-to-target-2026-12-14.md`
**Date**: 2026-12-14
**Estimated Implementation**: ~3 h

## Change Summary

A ring on the ground shows which mob is selected. Until now only the target frame at the top of the screen did, and it does not say which of several equal mobs it describes.

## New Rules

1. A flat ring lies on the ground under the selected mob and follows the position where the mob is drawn, in the same frame.
2. It is shown under the same conditions as the target frame: the target is known to the client and alive, and the local player is not dead or respawning. The mob must also be drawn.
3. It moves at once when the target changes. No pulse, spin or fade, so Reduce Motion needs no special case.
4. **Color**: Danger Alert `#E84040`, the red of the health bar in the target frame, so the ring and the frame read as one thing. User decision 2026-12-14 after the manual run (it was UI Interactive Blue `#4A9EE0`). This is an exception to the art bible, which keeps red for "you are losing something" (4.2).
5. **Size**: the mob's half width plus a margin. A larger mob gets a larger ring. The size does not change when the mob turns.
6. One reused object, one mesh, one unlit material, no shadows.

## Tuning Knobs

In `Assets/data/EntityDisplay/EntityDisplayConfig.asset`, except the color, which is the base color of `Assets/Prefabs/Entities/TargetRing.mat`.

| Knob | Default | Range | Effect |
|---|---|---|---|
| Margin | 0.25 m | 0–2 | Gap between the mob's side and the ring's outer edge |
| Thickness | 0.15 | 0.02–1 | Width of the band as a fraction of the ring's radius |
| Height | 0.03 m | 0–0.5 | Raises the ring so the ground does not flicker through |

## Out of Scope

A highlight on the mob's body, a ring for selected players, and fitting the ring to sloped ground.

## Acceptance Criteria

- [x] AC-1: Selecting a mob shows the ring under it.
- [x] AC-2: The ring follows the drawn mob in the same frame.
- [x] AC-3: The ring is hidden with no target, a dead, unknown or undrawn target, and while the local player is dead or respawning.
- [x] AC-4: Switching targets moves the same ring and resizes it to the new mob, whatever way the mob faces.
- [x] AC-5: The ring's mesh faces up and has the configured band width.
- [x] AC-6: A frame without changes allocates nothing.
- [x] AC-7: Config values are clamped. Without a material an error is logged once and no ring is shown.
- [x] AC-8 (manual): in the ClientBootstrap scene the ring is easy to see under normal and elite mobs, does not flicker, and does not trail a moving mob. PASS 2026-12-14 with the blue ring, `production/qa/evidence/selection-ring-evidence.md`; color changed to red afterwards.
- [x] No regression: the EditMode suite passes (`!Database`): 10913 passed / 0 failed, 2026-12-14.

## GDD Update Required?

Only `interaction-patterns.md` (Enemy Tap-to-Target row and the open question "ring or highlight"), applied with this spec.
