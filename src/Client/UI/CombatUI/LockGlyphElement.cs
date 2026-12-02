using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// A small padlock drawn with Painter2D (Locked slot, CR-CUI-14). Placeholder art until a lock icon sprite exists;
    /// static geometry, drawn once (no per-frame repaint). Non-interactive.
    /// </summary>
    public sealed class LockGlyphElement : VisualElement
    {
        private static readonly Color LockColor = new Color(0.91f, 0.90f, 0.87f, 1f);   // --color-primary-text #E8E6DF

        /// <summary>Creates the glyph.</summary>
        public LockGlyphElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        private static void Draw(MeshGenerationContext ctx)
        {
            Rect r = ctx.visualElement.contentRect;
            if (r.width <= 0f || r.height <= 0f)
            {
                return;
            }

            Painter2D p = ctx.painter2D;
            float bodyTop = r.height * 0.45f;
            float shackleRadius = r.width * 0.28f;

            p.fillColor = LockColor;
            p.BeginPath();
            p.MoveTo(new Vector2(r.width * 0.1f, bodyTop));
            p.LineTo(new Vector2(r.width * 0.9f, bodyTop));
            p.LineTo(new Vector2(r.width * 0.9f, r.height));
            p.LineTo(new Vector2(r.width * 0.1f, r.height));
            p.ClosePath();
            p.Fill();

            p.strokeColor = LockColor;
            p.lineWidth = Mathf.Max(1.5f, r.width * 0.12f);
            p.BeginPath();
            p.Arc(new Vector2(r.width * 0.5f, bodyTop), shackleRadius, Angle.Degrees(180f), Angle.Degrees(360f),
                ArcDirection.Clockwise);
            p.Stroke();
        }
    }
}
