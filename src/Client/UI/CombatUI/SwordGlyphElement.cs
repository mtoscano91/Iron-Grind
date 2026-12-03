using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// A sword drawn with Painter2D, tilted 45 degrees (Combat UI Story 009). Placeholder art until a sprite exists.
    /// <see cref="Filled"/> true = filled sword (auto-attack ON); false = outline stroke only (OFF), so the two states
    /// differ by shape, not colour alone (AC-2). Redrawn only when <see cref="Filled"/> changes. Non-interactive.
    /// </summary>
    public sealed class SwordGlyphElement : VisualElement
    {
        // Upright sword polygons in a unit box (y down): blade, guard, grip, pommel.
        private static readonly Vector2[][] Parts =
        {
            new[] { new Vector2(0.50f, 0.00f), new Vector2(0.60f, 0.12f), new Vector2(0.60f, 0.62f), new Vector2(0.40f, 0.62f), new Vector2(0.40f, 0.12f) },
            new[] { new Vector2(0.22f, 0.62f), new Vector2(0.78f, 0.62f), new Vector2(0.78f, 0.71f), new Vector2(0.22f, 0.71f) },
            new[] { new Vector2(0.45f, 0.71f), new Vector2(0.55f, 0.71f), new Vector2(0.55f, 0.89f), new Vector2(0.45f, 0.89f) },
            new[] { new Vector2(0.41f, 0.89f), new Vector2(0.59f, 0.89f), new Vector2(0.59f, 1.00f), new Vector2(0.41f, 1.00f) },
        };

        private static readonly Color GlyphColor = new Color(0.91f, 0.90f, 0.87f, 1f);   // --color-primary-text #E8E6DF
        private const float TILT_COS = 0.70710678f;
        private const float TILT_SIN = 0.70710678f;
        private const float OUTLINE_WIDTH = 1.5f;

        private bool _filled;

        /// <summary>Creates the glyph (outline).</summary>
        public SwordGlyphElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        /// <summary>True draws the filled sword (ON); false draws the outline only (OFF). Repaints only on change.</summary>
        public bool Filled
        {
            get => _filled;
            set
            {
                if (_filled == value)
                {
                    return;
                }

                _filled = value;
                MarkDirtyRepaint();
            }
        }

        private void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            float size = Mathf.Min(r.width, r.height);
            if (size <= 0f)
            {
                return;
            }

            Painter2D p = ctx.painter2D;
            p.fillColor = GlyphColor;
            p.strokeColor = GlyphColor;
            p.lineWidth = OUTLINE_WIDTH;
            p.lineJoin = LineJoin.Miter;
            Vector2 origin = new Vector2(r.width * 0.5f, r.height * 0.5f);

            foreach (Vector2[] part in Parts)
            {
                p.BeginPath();
                for (int i = 0; i < part.Length; i++)
                {
                    Vector2 local = (part[i] - new Vector2(0.5f, 0.5f)) * size;
                    var rotated = new Vector2(local.x * TILT_COS - local.y * TILT_SIN, local.x * TILT_SIN + local.y * TILT_COS);
                    Vector2 point = origin + rotated;
                    if (i == 0) p.MoveTo(point);
                    else p.LineTo(point);
                }

                p.ClosePath();
                if (_filled) p.Fill();
                else p.Stroke();
            }
        }
    }
}
