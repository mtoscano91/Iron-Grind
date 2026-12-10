using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.Client.Movement
{
    /// <summary>
    /// UI Toolkit implementation of <see cref="IUiHitTest"/> (EC-MOV-4; Movement Story 013): a position is "on a
    /// skill button" when the panel element picked there, or one of its ancestors, has the USS class
    /// <see cref="TOUCH_BLOCKER_CLASS"/>. Allocation-free.
    /// </summary>
    public sealed class UiToolkitHitTest : IUiHitTest
    {
        /// <summary>USS class that marks an element as a touch blocker (auto-run button, future skill buttons).</summary>
        public const string TOUCH_BLOCKER_CLASS = "touch-blocker";

        private VisualElement _root;
        private VisualElement _extraRoot;
        private UIDocument _extraDocument;

        /// <summary>Creates the hit test.</summary>
        /// <param name="root">Any element of the panel (may be null until attached); its <c>panel</c> is read at test time.</param>
        public UiToolkitHitTest(VisualElement root)
        {
            _root = root;
        }

        /// <summary>Retargets the hit test, e.g. after the UIDocument rebuilt its tree on re-enable.</summary>
        /// <param name="root">Any element of the panel, or null.</param>
        public void SetRoot(VisualElement root)
        {
            _root = root;
        }

        /// <summary>
        /// Sets a second panel to test (Entity Display Story 009): the action bar is its own UIDocument on its own Panel
        /// Settings, so the movement HUD's panel never picks its slots. Null removes it; a root on the same panel as
        /// <see cref="SetRoot"/>'s is tested once.
        /// </summary>
        /// <param name="root">Any element of the other panel, or null.</param>
        public void SetExtraRoot(VisualElement root)
        {
            _extraRoot = root;
            _extraDocument = null;
        }

        /// <summary>
        /// Like <see cref="SetExtraRoot"/>, but reads <see cref="UIDocument.rootVisualElement"/> at test time, so a document
        /// that rebuilt its tree (disabled and re-enabled) keeps working. Null removes it.
        /// </summary>
        /// <param name="document">The other panel's document (the action bar), or null.</param>
        public void SetExtraDocument(UIDocument document)
        {
            _extraDocument = document;
            _extraRoot = null;
        }

        /// <summary>True when the element picked at the screen position (bottom-left origin) is a touch blocker.</summary>
        /// <param name="screenPosition">Screen pixels, bottom-left origin.</param>
        /// <returns>True on a touch blocker in either panel; false when no panel is attached.</returns>
        public bool IsOnSkillButton(Vector2 screenPosition)
        {
            IPanel panel = _root?.panel;
            if (IsBlockerAt(panel, screenPosition))
            {
                return true;
            }

            IPanel extra = ExtraPanel;
            return extra != panel && IsBlockerAt(extra, screenPosition);
        }

        // Unity null check on the document: a destroyed document has no panel.
        private IPanel ExtraPanel => _extraDocument != null ? _extraDocument.rootVisualElement?.panel : _extraRoot?.panel;

        /// <summary>True when an extra panel is set and currently attached (tests, diagnostics).</summary>
        internal bool HasExtraPanel => ExtraPanel != null;

        private static bool IsBlockerAt(IPanel panel, Vector2 screenPosition)
        {
            if (panel == null)
            {
                return false;
            }

            Vector2 panelPos = RuntimePanelUtils.ScreenToPanel(panel,
                new Vector2(screenPosition.x, Screen.height - screenPosition.y));
            return HasBlockerInAncestry(panel.Pick(panelPos));
        }

        /// <summary>True when <paramref name="element"/> or one of its ancestors has the touch-blocker class.</summary>
        internal static bool HasBlockerInAncestry(VisualElement element)
        {
            for (VisualElement current = element; current != null; current = current.parent)
            {
                if (current.ClassListContains(TOUCH_BLOCKER_CLASS))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
