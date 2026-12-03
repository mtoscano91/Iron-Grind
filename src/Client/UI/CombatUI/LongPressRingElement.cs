using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The long-press progress ring around one action slot (Combat UI Story 008 AC-1; action-bar.md Interaction Map): a
    /// <see cref="SkillBarConstants.LONG_PRESS_RING_STROKE_DP"/> stroke tracing the slot's outline clockwise from 12
    /// o'clock through <see cref="Progress"/> of its perimeter. Painter2D <c>generateVisualContent</c>, like the cooldown arc.
    /// </summary>
    /// <remarks>
    /// Sized by USS a few dp outside the slot (<c>.action-slot__ring</c>); the stroke colour is the element's resolved
    /// <c>color</c> (<c>--color-primary-text</c>). Non-interactive. Hidden (nothing drawn) at 0. Same with Reduce Motion:
    /// the ring is information, not motion. Allocates nothing per frame.
    /// </remarks>
    public sealed class LongPressRingElement : VisualElement
    {
        private float _progress;

        /// <summary>Creates the ring.</summary>
        public LongPressRingElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += DrawRing;
        }

        /// <summary>Fill in [0, 1] (NaN → 0); a different value repaints.</summary>
        public float Progress
        {
            get => _progress;
            set
            {
                float clamped = !(value > 0f) ? 0f : (value > 1f ? 1f : value);
                if (clamped == _progress)
                {
                    return;
                }

                _progress = clamped;
                MarkDirtyRepaint();
            }
        }

        private void DrawRing(MeshGenerationContext ctx)
        {
            if (_progress <= 0f)
            {
                return;
            }

            float half = SkillBarConstants.LONG_PRESS_RING_STROKE_DP * 0.5f;
            Rect r = contentRect;
            float left = half, top = half, right = r.width - half, bottom = r.height - half;
            float w = right - left, h = bottom - top;
            if (w <= 0f || h <= 0f)
            {
                return;
            }

            Painter2D painter = ctx.painter2D;
            painter.strokeColor = resolvedStyle.color;
            painter.lineWidth = SkillBarConstants.LONG_PRESS_RING_STROKE_DP;
            painter.lineJoin = LineJoin.Miter;
            painter.lineCap = LineCap.Butt;

            // Perimeter from top-centre, clockwise: half top edge, right, bottom, left, half top edge.
            float cx = left + w * 0.5f;
            float remaining = _progress * (2f * w + 2f * h);
            painter.BeginPath();
            painter.MoveTo(new Vector2(cx, top));
            remaining = Segment(painter, new Vector2(cx, top), new Vector2(right, top), remaining);
            remaining = Segment(painter, new Vector2(right, top), new Vector2(right, bottom), remaining);
            remaining = Segment(painter, new Vector2(right, bottom), new Vector2(left, bottom), remaining);
            remaining = Segment(painter, new Vector2(left, bottom), new Vector2(left, top), remaining);
            Segment(painter, new Vector2(left, top), new Vector2(cx, top), remaining);
            if (_progress >= 1f)
            {
                painter.ClosePath();   // full ring: join the ends at 12 o'clock (no butt-cap notch)
            }

            painter.Stroke();
        }

        private static float Segment(Painter2D painter, Vector2 from, Vector2 to, float remaining)
        {
            if (remaining <= 0f)
            {
                return 0f;
            }

            float length = Vector2.Distance(from, to);
            if (remaining >= length)
            {
                painter.LineTo(to);
                return remaining - length;
            }

            painter.LineTo(Vector2.Lerp(from, to, remaining / length));
            return 0f;
        }
    }
}
