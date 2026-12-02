using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The radial cooldown arc over one action slot (ADR-008 Decision 1, combat-ui.md CR-CUI-19): Painter2D
    /// <c>generateVisualContent</c>, clockwise from 12 o'clock through <see cref="Fraction"/> × 360°.
    /// </summary>
    /// <remarks>
    /// Non-interactive (<see cref="PickingMode.Ignore"/>). The presenter sets <see cref="Fraction"/> every frame while the
    /// slot cools down, which calls <see cref="VisualElement.MarkDirtyRepaint"/>; at 0 the presenter hides the element
    /// (<c>display: none</c>), so nothing is drawn. Allocates nothing per frame.
    /// </remarks>
    public sealed class CooldownArcElement : VisualElement
    {
        private const float TWELVE_O_CLOCK_DEGREES = -90f;   // UI Toolkit y points down: -90° is the top.
        private const float FULL_TURN_DEGREES = 360f;

        private float _fraction;
        private Color _arcColor = Color.white;

        /// <summary>Creates the arc element.</summary>
        public CooldownArcElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += DrawCooldownArc;
        }

        /// <summary>Remaining fraction in [0, 1] (NaN → 0); setting a different value repaints.</summary>
        public float Fraction
        {
            get => _fraction;
            set
            {
                float clamped = !(value > 0f) ? 0f : (value > 1f ? 1f : value);   // NaN and negatives → 0 (nothing drawn)
                if (clamped == _fraction)
                {
                    return;
                }

                _fraction = clamped;
                MarkDirtyRepaint();
            }
        }

        /// <summary>Stroke colour (white at <c>CooldownOverlayOpacity</c>).</summary>
        public Color ArcColor
        {
            get => _arcColor;
            set
            {
                _arcColor = value;
                MarkDirtyRepaint();
            }
        }

        private void DrawCooldownArc(MeshGenerationContext ctx)
        {
            if (_fraction <= 0f)
            {
                return;
            }

            Rect rect = contentRect;
            var center = new Vector2(rect.width * 0.5f, rect.height * 0.5f);
            float radius = Mathf.Min(rect.width, rect.height) * 0.5f - SkillBarConstants.ARC_STROKE_WIDTH * 0.5f;
            if (radius <= 0f)
            {
                return;
            }

            Painter2D painter = ctx.painter2D;
            painter.strokeColor = _arcColor;
            painter.lineWidth = SkillBarConstants.ARC_STROKE_WIDTH;
            painter.lineCap = LineCap.Round;

            painter.BeginPath();
            painter.Arc(center, radius,
                Angle.Degrees(TWELVE_O_CLOCK_DEGREES),
                Angle.Degrees(TWELVE_O_CLOCK_DEGREES + _fraction * FULL_TURN_DEGREES),
                ArcDirection.Clockwise);
            painter.Stroke();
        }
    }
}
