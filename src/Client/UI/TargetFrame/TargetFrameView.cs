using System;
using System.Globalization;
using IronGrind.Client.Movement;
using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.TargetFrame
{
    /// <summary>
    /// The target frame's elements (design/ux/hud.md Target Frame): name, health bar and number. Built in code; styled by the
    /// <c>target-frame</c> classes of <c>USS_CombatUI.uss</c>. The whole frame is the tap target and stops a camera drag.
    /// </summary>
    public sealed class TargetFrameView
    {
        /// <summary>Class of the full-width, untouchable strip that centres the frame.</summary>
        public const string CLASS_ANCHOR = "target-frame-anchor";

        /// <summary>Class of the frame.</summary>
        public const string CLASS_FRAME = "target-frame";

        /// <summary>Modifier on the frame once it has reached its place; the transition runs when it is added.</summary>
        public const string CLASS_SHOWN = "target-frame--shown";

        /// <summary>Modifier on the frame that removes the transition (Reduce Motion).</summary>
        public const string CLASS_NO_MOTION = "target-frame--no-motion";

        private readonly Button _frame;
        private readonly Label _name;
        private readonly VisualElement _fill;
        private readonly Label _health;
        private bool _visible;
        private bool _settled;

        /// <summary>Builds the elements, hidden.</summary>
        /// <param name="onTap">Called on a tap anywhere on the frame.</param>
        /// <exception cref="ArgumentNullException"><paramref name="onTap"/> is null.</exception>
        public TargetFrameView(Action onTap)
        {
            Root = new VisualElement { name = "TargetFrameAnchor", pickingMode = PickingMode.Ignore };
            Root.AddToClassList(CLASS_ANCHOR);

            _frame = new Button(onTap ?? throw new ArgumentNullException(nameof(onTap))) { name = "TargetFrame", text = string.Empty };
            _frame.AddToClassList(CLASS_FRAME);
            _frame.AddToClassList(UiToolkitHitTest.TOUCH_BLOCKER_CLASS);
            _frame.style.display = DisplayStyle.None;

            _name = new Label { pickingMode = PickingMode.Ignore };
            _name.AddToClassList("target-frame__name");
            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            bar.AddToClassList("target-frame__bar");
            _fill = new VisualElement { pickingMode = PickingMode.Ignore };
            _fill.AddToClassList("target-frame__fill");
            _health = new Label { pickingMode = PickingMode.Ignore };
            _health.AddToClassList("target-frame__health");

            bar.Add(_fill);
            bar.Add(_health);
            _frame.Add(_name);
            _frame.Add(bar);
            Root.Add(_frame);
        }

        /// <summary>The element to add to the HUD root.</summary>
        public VisualElement Root { get; }

        /// <summary>The frame itself, the tap target (tests).</summary>
        public Button Frame => _frame;

        /// <summary>True while the frame is shown.</summary>
        public bool IsVisible => _visible;

        /// <summary>The name shown.</summary>
        public string NameText => _name.text;

        /// <summary>The health number shown.</summary>
        public string HealthText => _health.text;

        /// <summary>The filled part of the bar, in percent.</summary>
        public float FillPercent { get; private set; }

        /// <summary>Sets the name.</summary>
        /// <param name="name">The text to show.</param>
        public void SetName(string name)
        {
            _name.text = name;
        }

        /// <summary>Sets the number and the fill. A max of 0 or less (not known yet) shows an empty bar without a number.</summary>
        /// <param name="current">Current health; negative reads as 0.</param>
        /// <param name="max">Maximum health.</param>
        public void SetHealth(int current, int max)
        {
            int shown = Math.Max(0, current);
            FillPercent = max > 0 ? Mathf.Clamp01((float)shown / max) * 100f : 0f;
            _fill.style.width = Length.Percent(FillPercent);
            _health.text = max > 0
                ? shown.ToString(CultureInfo.InvariantCulture) + " / " + max.ToString(CultureInfo.InvariantCulture)
                : string.Empty;
        }

        /// <summary>
        /// Shows the frame. The first call lays it out in its start position; the next one adds <see cref="CLASS_SHOWN"/>, which
        /// runs the slide. Later calls do nothing.
        /// </summary>
        /// <param name="reduceMotion">True puts it in place at once.</param>
        public void Show(bool reduceMotion)
        {
            if (_settled)
            {
                return;
            }

            if (!_visible)
            {
                _visible = true;
                _frame.style.display = DisplayStyle.Flex;
                _frame.EnableInClassList(CLASS_NO_MOTION, reduceMotion);
                if (!reduceMotion)
                {
                    return;
                }
            }

            _settled = true;
            _frame.AddToClassList(CLASS_SHOWN);
        }

        /// <summary>Hides the frame at once.</summary>
        public void Hide()
        {
            if (!_visible)
            {
                return;
            }

            _visible = false;
            _settled = false;
            _frame.style.display = DisplayStyle.None;
            _frame.RemoveFromClassList(CLASS_SHOWN);
        }
    }
}
