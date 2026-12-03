using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// A small filled diamond (Combat UI Story 009): the colour-independent "prohibited" mark on the auto-attack toggle
    /// (AC-2). Static geometry, text colour #E8E6DF; painted once per layout. Non-interactive.
    /// </summary>
    public sealed class DiamondMarkElement : VisualElement
    {
        private static readonly Color MarkColor = new Color(0.91f, 0.90f, 0.87f, 1f);   // --color-primary-text #E8E6DF

        /// <summary>Creates the mark.</summary>
        public DiamondMarkElement()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        private void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            if (r.width <= 0f || r.height <= 0f)
            {
                return;
            }

            Painter2D p = ctx.painter2D;
            p.fillColor = MarkColor;
            p.BeginPath();
            p.MoveTo(new Vector2(r.width * 0.5f, 0f));
            p.LineTo(new Vector2(r.width, r.height * 0.5f));
            p.LineTo(new Vector2(r.width * 0.5f, r.height));
            p.LineTo(new Vector2(0f, r.height * 0.5f));
            p.ClosePath();
            p.Fill();
        }
    }
}
