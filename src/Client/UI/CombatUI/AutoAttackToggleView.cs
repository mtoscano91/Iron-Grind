using UnityEngine;
using UnityEngine.UIElements;
using IronGrind.CombatUI;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The auto-attack toggle's look (Combat UI Story 009): wraps the UXML Button <c>AutoAttackToggle</c> and builds its
    /// children (sword glyph, prohibited diamond, red outline). Writes only on change; the scale uses
    /// <c>style.scale</c>, never the <c>transform</c> setter. All children ignore picking, so the Button is the tap target.
    /// </summary>
    public sealed class AutoAttackToggleView
    {
        /// <summary>Class on the Button while ON (gold border).</summary>
        public const string CLASS_ON = "auto-attack-toggle--on";

        /// <summary>Class on the Button while ON and prohibited (Ash border).</summary>
        public const string CLASS_PROHIBITED = "auto-attack-toggle--prohibited";

        /// <summary>Class on the Button, with <see cref="CLASS_ON"/>, while ON without a target (dimmed gold border).</summary>
        public const string CLASS_NO_TARGET = "auto-attack-toggle--no-target";

        /// <summary>Class of the red outline child.</summary>
        public const string CLASS_OUTLINE = "auto-attack-toggle__outline";

        /// <summary>Modifier class on the outline while it shows.</summary>
        public const string CLASS_OUTLINE_ON = "auto-attack-toggle__outline--on";

        private readonly Button _button;
        private readonly SwordGlyphElement _glyph;
        private readonly DiamondMarkElement _diamond;
        private readonly VisualElement _outline;
        private AutoAttackToggleVisual _visual = AutoAttackToggleVisual.Off;
        private bool _hasVisual;
        private float _scale = 1f;
        private bool _outlineOn;

        /// <summary>Builds the children inside <paramref name="button"/>.</summary>
        public AutoAttackToggleView(Button button)
        {
            _button = button;
            _glyph = new SwordGlyphElement();
            _glyph.AddToClassList("auto-attack-toggle__glyph");
            _diamond = new DiamondMarkElement();
            _diamond.AddToClassList("auto-attack-toggle__diamond");
            _diamond.style.display = DisplayStyle.None;
            _outline = new VisualElement { pickingMode = PickingMode.Ignore };
            _outline.AddToClassList(CLASS_OUTLINE);

            _button.Add(_glyph);
            _button.Add(_diamond);
            _button.Add(_outline);
        }

        /// <summary>The Button (tap target).</summary>
        public Button Button => _button;

        /// <summary>The sword glyph (tests).</summary>
        public SwordGlyphElement Glyph => _glyph;

        /// <summary>The prohibited diamond (tests).</summary>
        public DiamondMarkElement Diamond => _diamond;

        /// <summary>The red outline child (tests).</summary>
        public VisualElement Outline => _outline;

        /// <summary>The scale last applied (1.0 at rest; harness peak log).</summary>
        public float Scale => _scale;

        /// <summary>The look last applied.</summary>
        public AutoAttackToggleVisual Visual => _visual;

        /// <summary>Applies <paramref name="visual"/>; touches the tree only when it changed.</summary>
        public void SetVisual(AutoAttackToggleVisual visual)
        {
            if (_hasVisual && visual == _visual)
            {
                return;
            }

            _hasVisual = true;
            _visual = visual;
            bool on = visual != AutoAttackToggleVisual.Off;
            bool prohibited = visual == AutoAttackToggleVisual.OnProhibited;
            _button.EnableInClassList(CLASS_ON, on && !prohibited);
            _button.EnableInClassList(CLASS_PROHIBITED, prohibited);
            _button.EnableInClassList(CLASS_NO_TARGET, visual == AutoAttackToggleVisual.OnNoTarget);
            _glyph.Filled = on;
            _diamond.style.display = prohibited ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Sets the Button scale with <c>style.scale</c>; only when it changed.</summary>
        public void SetScale(float scale)
        {
            if (Mathf.Approximately(scale, _scale))
            {
                return;
            }

            _scale = scale;
            _button.style.scale = new StyleScale(new Scale(new Vector3(scale, scale, 1f)));
        }

        /// <summary>Shows or hides the red outline; only when it changed.</summary>
        public void SetOutline(bool on)
        {
            if (on == _outlineOn)
            {
                return;
            }

            _outlineOn = on;
            _outline.EnableInClassList(CLASS_OUTLINE_ON, on);
        }
    }
}
