using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.PlayerResources
{
    /// <summary>
    /// One bar of the player's panel: a track, a fill and the <c>current / max</c> number on it (design/ux/hud.md Player
    /// Resource Cluster). The fill is scaled on X (ADR-005). It never takes a touch.
    /// </summary>
    public sealed class PlayerResourceBar
    {
        /// <summary>Class of every bar.</summary>
        public const string CLASS_BAR = "resource-bar";

        /// <summary>Modifier that removes the fill's transition, for a change that shows at once.</summary>
        public const string CLASS_INSTANT = "resource-bar--instant";

        private readonly VisualElement _fill;
        private readonly Label _number;

        /// <summary>Builds the bar, empty and without a number.</summary>
        /// <param name="name">Element name.</param>
        /// <param name="modifierClass">Class that sets the bar's size, color and timing.</param>
        internal PlayerResourceBar(string name, string modifierClass)
        {
            Root = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            Root.AddToClassList(CLASS_BAR);
            Root.AddToClassList(modifierClass);
            _fill = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
            _fill.AddToClassList("resource-bar__fill");
            _number = new Label { pickingMode = PickingMode.Ignore };
            _number.AddToClassList("resource-bar__number");
            Root.Add(_fill);
            Root.Add(_number);
            Set(0, 0, true);
        }

        /// <summary>The bar's track.</summary>
        public VisualElement Root { get; }

        /// <summary>The filled part, from 0 to 1.</summary>
        public float Fill { get; private set; }

        /// <summary>The number shown; empty while the maximum is not known.</summary>
        public string NumberText => _number.text;

        /// <summary>The fill element (tests).</summary>
        internal VisualElement FillElement => _fill;

        /// <summary>Filled part of a bar: 0 while the maximum is not known (hud.md F-HUD-1).</summary>
        /// <param name="current">Current value.</param>
        /// <param name="max">Maximum value.</param>
        /// <returns>A value from 0 to 1.</returns>
        public static float FillOf(int current, int max) => max > 0 ? Mathf.Clamp01((float)current / max) : 0f;

        /// <summary>Shows new values. The number changes at once.</summary>
        /// <param name="current">Current value; negative reads as 0.</param>
        /// <param name="max">Maximum value; 0 or less shows an empty bar without a number.</param>
        /// <param name="instant">True moves the fill at once, without its transition.</param>
        internal void Set(int current, int max, bool instant)
        {
            Fill = FillOf(current, max);
            // Set together with the scale: the style pass reads both, so this change alone is instant or animated.
            Root.EnableInClassList(CLASS_INSTANT, instant);
            _fill.style.scale = new StyleScale(new Scale(new Vector3(Fill, 1f, 1f)));
            _number.text = max > 0
                ? Math.Max(0, current).ToString(CultureInfo.InvariantCulture) + " / " + max.ToString(CultureInfo.InvariantCulture)
                : string.Empty;
        }
    }
}
