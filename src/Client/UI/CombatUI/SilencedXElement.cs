using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The "X" drawn over a slot for 500 ms on a <c>Silenced</c> rejection (Combat UI Story 007b AC-3; combat-ui.md
    /// CR-CUI-18). Placeholder art drawn with Painter2D; static geometry, drawn once. Non-interactive, hidden by default.
    /// </summary>
    public sealed class SilencedXElement : VisualElement
    {
        /// <summary>Element name inside each slot.</summary>
        public const string ELEMENT_NAME = "SlotSilencedX";

        private static readonly Color XColor = new Color(0.91f, 0.90f, 0.87f, 1f);   // --color-primary-text #E8E6DF

        /// <summary>Creates the element (hidden).</summary>
        public SilencedXElement()
        {
            name = ELEMENT_NAME;
            pickingMode = PickingMode.Ignore;
            style.display = DisplayStyle.None;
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
            p.strokeColor = XColor;
            p.lineWidth = Mathf.Max(2f, r.width * 0.12f);
            p.lineCap = LineCap.Round;
            float inset = r.width * 0.2f;

            p.BeginPath();
            p.MoveTo(new Vector2(inset, inset));
            p.LineTo(new Vector2(r.width - inset, r.height - inset));
            p.MoveTo(new Vector2(r.width - inset, inset));
            p.LineTo(new Vector2(inset, r.height - inset));
            p.Stroke();
        }
    }
}
