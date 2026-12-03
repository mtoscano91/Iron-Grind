using UnityEngine;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Where the binding menu goes (Combat UI Story 008 AC-4; combat-ui.md CR-CUI-13, action-bar.md Layout Zones): above
    /// the pressed slot, centred on its top edge, then clamped inside the safe area with a margin on all four sides.
    /// Pure; all values are panel units (dp).
    /// </summary>
    public static class BindingMenuPlacement
    {
        /// <summary>
        /// The menu's top-left corner. Horizontal: centred on <paramref name="slot"/>, kept within
        /// [safe.xMin + margin, safe.xMax − margin − width]. Vertical: bottom edge <paramref name="gap"/> above the slot's
        /// top, kept within [safe.yMin + margin, safe.yMax − margin − height]. When the menu is larger than the area, the
        /// left / top limit wins (CR-CUI-13 clamps the top edge first).
        /// </summary>
        /// <param name="slot">The pressed slot's rect (y down).</param>
        /// <param name="menuSize">The menu's current size (a wrapped caption makes it taller: it grows upward).</param>
        /// <param name="safe">The safe area rect.</param>
        /// <param name="margin">Distance kept from the safe area edges (<see cref="SkillBarConstants.MENU_EDGE_MARGIN_DP"/>).</param>
        /// <param name="gap">Distance between the slot's top and the menu's bottom (<see cref="SkillBarConstants.MENU_SLOT_GAP_DP"/>).</param>
        public static Vector2 Compute(Rect slot, Vector2 menuSize, Rect safe, float margin, float gap)
        {
            float x = slot.center.x - menuSize.x * 0.5f;
            float y = slot.yMin - gap - menuSize.y;
            return new Vector2(
                Clamp(x, safe.xMin + margin, safe.xMax - margin - menuSize.x),
                Clamp(y, safe.yMin + margin, safe.yMax - margin - menuSize.y));
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value > max) value = max;
            return value < min ? min : value;   // min last: it wins when the menu does not fit
        }
    }
}
