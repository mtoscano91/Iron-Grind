using System;
using UnityEngine;
using UnityEngine.UIElements;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.SkillSystem;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The action bar binding menu (Combat UI Story 008; combat-ui.md CR-CUI-12 / CR-CUI-13, action-bar.md Component
    /// Inventory, Transitions &amp; Animations): a fullscreen transparent blocker (<see cref="PickingMode.Position"/>) and the
    /// icon-grid panel — title, caption, 10 skill cells, "Potions" header, 6 potion cells or "No potions in your bag.",
    /// [Empty slot] and [Open bag].
    /// </summary>
    /// <remarks>
    /// <para>Built once (presenter wiring, i.e. on enable) as the last child of the document root, outside the safe-area
    /// root, so the blocker covers the whole screen and the panel is above the bar. Kept <c>visible: false</c> (never
    /// <c>display: none</c>) while closed, so its layout and size stay known for <see cref="Place"/> (CR-CUI-13); while closed
    /// every element is also <see cref="PickingMode.Ignore"/>, so the hidden menu never takes a world tap.</para>
    /// <para>Pointer callbacks only report a cell id through <c>onTap</c> (<see cref="OUTSIDE"/>, <see cref="EMPTY_SLOT"/>,
    /// <see cref="OPEN_BAG"/> or 0 to <see cref="BindingMenuModel.CELL_COUNT"/> − 1); the presenter queues it and calls the
    /// write methods from its <c>Update</c>. Cells reuse <see cref="ActionSlotView"/> (icon, lock, tier chip, stock badge).</para>
    /// </remarks>
    public sealed class BindingMenuView : IDisposable
    {
        /// <summary>Tap on the blocker (outside the panel).</summary>
        public const int OUTSIDE = -1;

        /// <summary>Tap on [Empty slot].</summary>
        public const int EMPTY_SLOT = -2;

        /// <summary>Tap on [Open bag].</summary>
        public const int OPEN_BAG = -3;

        internal const string CLASS_CELL_SELECTED = "binding-menu__cell--selected";
        private const float UNCHANGED_EPSILON = 0.01f;

        private enum Phase : byte { Hidden, Open, Closing }

        private readonly Action<int> _onTap;
        private readonly VisualElement _layer;
        private readonly VisualElement _blocker;
        private readonly VisualElement _panel;
        private readonly Label _title;
        private readonly Label _caption;
        private readonly Label _noPotions;
        private readonly Button _emptyButton;
        private readonly Button _openBagButton;
        private readonly VisualElement[] _cellRoots = new VisualElement[BindingMenuModel.CELL_COUNT];
        private readonly ActionSlotView[] _cells = new ActionSlotView[BindingMenuModel.CELL_COUNT];
        private readonly EventCallback<ClickEvent>[] _cellClicks = new EventCallback<ClickEvent>[BindingMenuModel.CELL_COUNT];
        private readonly EventCallback<ClickEvent> _blockerClick;
        private readonly Action _emptyClicked;
        private readonly Action _openBagClicked;

        private Phase _phase = Phase.Hidden;
        private double _phaseStartMs;
        private float _renderedOpacity = -1f;
        private float _renderedScale = -1f;
        private Vector2 _renderedPosition = new Vector2(float.NaN, float.NaN);
        private int _selectedCell = -1;
        private bool _disposed;

        /// <summary>Builds the menu as the last child of <paramref name="documentRoot"/>, hidden.</summary>
        /// <param name="documentRoot">The UIDocument's root (fullscreen).</param>
        /// <param name="styleSource">
        /// The element holding the UXML's stylesheets (the parent of <c>CombatUI_Root</c>). When it is not
        /// <paramref name="documentRoot"/>, its sheets are copied onto the menu layer, so the menu gets the theme variables and
        /// the <c>.binding-menu*</c> / <c>.action-slot*</c> rules whichever element Unity attached them to (review 2026-12-02).
        /// </param>
        /// <param name="onTap">Receives the tapped cell id (see the class remarks).</param>
        /// <exception cref="ArgumentNullException"><paramref name="documentRoot"/> or <paramref name="onTap"/> is null.</exception>
        public BindingMenuView(VisualElement documentRoot, VisualElement styleSource, Action<int> onTap)
        {
            if (documentRoot == null) throw new ArgumentNullException(nameof(documentRoot));
            _onTap = onTap ?? throw new ArgumentNullException(nameof(onTap));

            // Containers never pick (gaps fall through to the panel when open, and to the world when closed).
            _layer = new VisualElement { name = "BindingMenuLayer", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("binding-menu-layer");
            // Entity Display Story 009: while open, a touch on the menu or its blocker does not start the joystick / camera drag.
            _layer.AddToClassList(IronGrind.Client.Movement.UiToolkitHitTest.TOUCH_BLOCKER_CLASS);
            _blocker = new VisualElement { name = "BindingMenuBlocker" };
            _blocker.AddToClassList("binding-menu__blocker");
            _panel = new VisualElement { name = "BindingMenu" };
            _panel.AddToClassList("binding-menu");

            _title = Text("binding-menu__title");
            _caption = Text("binding-menu__caption");
            var skillGrid = new VisualElement { pickingMode = PickingMode.Ignore };
            skillGrid.AddToClassList("binding-menu__grid");
            Label potionsHeader = Text("binding-menu__header");
            potionsHeader.text = ActionBarStrings.MENU_POTIONS_HEADER;
            var potionGrid = new VisualElement { pickingMode = PickingMode.Ignore };
            potionGrid.AddToClassList("binding-menu__grid");
            _noPotions = Text("binding-menu__no-potions");
            _noPotions.text = ActionBarStrings.MENU_NO_POTIONS;
            var buttonRow = new VisualElement { pickingMode = PickingMode.Ignore };
            buttonRow.AddToClassList("binding-menu__buttons");
            _emptyButton = new Button { text = ActionBarStrings.MENU_EMPTY_SLOT };
            _emptyButton.AddToClassList("binding-menu__button");
            _openBagButton = new Button { text = ActionBarStrings.MENU_OPEN_BAG };
            _openBagButton.AddToClassList("binding-menu__button");

            BuildCells(skillGrid, potionGrid);
            potionGrid.Add(_noPotions);
            _blockerClick = evt => Report(OUTSIDE, evt);
            _blocker.RegisterCallback(_blockerClick);
            _emptyClicked = () => ReportButton(EMPTY_SLOT);
            _openBagClicked = () => ReportButton(OPEN_BAG);
            _emptyButton.clicked += _emptyClicked;
            _openBagButton.clicked += _openBagClicked;

            buttonRow.Add(_emptyButton);
            buttonRow.Add(_openBagButton);
            _panel.Add(_title);
            _panel.Add(_caption);
            _panel.Add(skillGrid);
            _panel.Add(potionsHeader);
            _panel.Add(potionGrid);
            _panel.Add(buttonRow);
            _layer.Add(_blocker);
            _layer.Add(_panel);
            CopyStyleSheets(styleSource, documentRoot, _layer);
            documentRoot.Add(_layer);

            SetInteractive(false);
            _layer.visible = false;
        }

        private void BuildCells(VisualElement skillGrid, VisualElement potionGrid)
        {
            var arcColor = new Color(1f, 1f, 1f, 0f);   // menu cells never show a cooldown arc
            for (int cell = 0; cell < BindingMenuModel.CELL_COUNT; cell++)
            {
                var root = new VisualElement();
                root.AddToClassList("binding-menu__cell");
                _cells[cell] = new ActionSlotView(root, arcColor);
                var selection = new VisualElement { pickingMode = PickingMode.Ignore };
                selection.AddToClassList("binding-menu__selection");
                root.Add(selection);
                int id = cell;
                _cellClicks[cell] = evt => Report(id, evt);
                root.RegisterCallback(_cellClicks[cell]);
                _cellRoots[cell] = root;
                (cell < BindingMenuModel.MAX_SKILLS ? skillGrid : potionGrid).Add(root);
            }
        }

        private static void CopyStyleSheets(VisualElement source, VisualElement documentRoot, VisualElement layer)
        {
            if (source == null || source == documentRoot)
            {
                return;   // the sheets are on the document root: the layer inherits them as its child
            }

            for (int i = 0; i < source.styleSheets.count; i++)
            {
                layer.styleSheets.Add(source.styleSheets[i]);
            }
        }

        /// <summary>True while open or fading out (drawn).</summary>
        public bool IsVisible => _phase != Phase.Hidden;

        /// <summary>True while open and taking taps.</summary>
        public bool IsOpen => _phase == Phase.Open;

        /// <summary>The panel (harness measurements).</summary>
        public VisualElement Panel => _panel;

        /// <summary>The fullscreen blocker (harness checks, AC-6).</summary>
        public VisualElement Blocker => _blocker;

        /// <summary>The caption label (harness checks).</summary>
        public Label Caption => _caption;

        /// <summary>Writes the content of <paramref name="model"/>: title, cells, potions row; clears the caption and selection.</summary>
        public void Render(BindingMenuModel model, string title, IActionSlotPresentationSource presentation,
            ILocalSkillStateView skills)
        {
            _title.text = title;
            for (int i = 0; i < BindingMenuModel.MAX_SKILLS; i++)
            {
                bool shown = i < model.SkillCount;
                _cellRoots[i].style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
                if (shown)
                {
                    SkillID id = model.GetSkill(i);
                    ActionSlotView cell = _cells[i];
                    cell.SetIcon(presentation.GetSkillIcon(id));
                    cell.SetTier(null);
                    cell.SetStock(-1);
                    cell.SetState(skills.IsUnlocked(id) ? ActionSlotVisualState.Ready : ActionSlotVisualState.Locked, 0, 0f);
                }
            }

            for (int i = 0; i < BindingMenuModel.MAX_POTIONS; i++)
            {
                int cellIndex = BindingMenuModel.PotionCell(i);
                bool shown = i < model.PotionCount;
                _cellRoots[cellIndex].style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
                if (shown)
                {
                    ItemID id = model.GetPotion(i);
                    int stock = model.GetPotionStock(i);
                    ActionSlotView cell = _cells[cellIndex];
                    cell.SetIcon(presentation.GetItemIcon(id));
                    cell.SetTier(presentation.GetPotionTierLabel(id));
                    cell.SetStock(stock);
                    cell.SetState(stock > 0 ? ActionSlotVisualState.Ready : ActionSlotVisualState.OutOfStock, 0, 0f);
                }
            }

            _noPotions.style.display = model.ShowNoPotions ? DisplayStyle.Flex : DisplayStyle.None;
            SetSelected(model.SelectedCell);
        }

        /// <summary>Moves the selection ring to <paramref name="cell"/> (−1: none).</summary>
        public void SetSelected(int cell)
        {
            if (_selectedCell >= 0)
            {
                _cellRoots[_selectedCell].RemoveFromClassList(CLASS_CELL_SELECTED);
            }

            _selectedCell = cell >= 0 && cell < BindingMenuModel.CELL_COUNT ? cell : -1;
            if (_selectedCell >= 0)
            {
                _cellRoots[_selectedCell].AddToClassList(CLASS_CELL_SELECTED);
            }
        }

        /// <summary>Sets the caption line (may wrap: the menu grows upward).</summary>
        public void SetCaption(string text) => _caption.text = text ?? string.Empty;

        /// <summary>Shows the menu and starts the open animation (fade + scale 0.96 → 1.0; Reduce Motion: fade).</summary>
        public void Open(double nowMs)
        {
            _phase = Phase.Open;
            _phaseStartMs = nowMs;
            SetInteractive(true);
            _layer.visible = true;
        }

        /// <summary>
        /// Starts the 100 ms close fade. Taps pass through at once (blocker and cells stop picking); the menu is hidden
        /// when the fade ends.
        /// </summary>
        public void BeginClose(double nowMs)
        {
            if (_phase != Phase.Open)
            {
                return;
            }

            _phase = Phase.Closing;
            _phaseStartMs = nowMs;
            SetInteractive(false);
        }

        /// <summary>Hides the menu and its blocker at once (zone exit, EC-CUI-6; re-wire).</summary>
        public void HideNow()
        {
            _phase = Phase.Hidden;
            SetInteractive(false);
            _layer.visible = false;
            SetSelected(-1);
        }

        /// <summary>Writes this frame's open / close animation values (only on change). Nothing when hidden.</summary>
        public void Tick(double nowMs, bool reduceMotion)
        {
            if (_phase == Phase.Hidden)
            {
                return;
            }

            float elapsed = (float)(nowMs - _phaseStartMs);
            float opacity;
            float scale;
            if (_phase == Phase.Open)
            {
                opacity = ActionBarFeedbackMotion.MenuOpenOpacity(elapsed, reduceMotion);
                scale = ActionBarFeedbackMotion.MenuOpenScale(elapsed, reduceMotion);
            }
            else
            {
                if (elapsed >= SkillBarConstants.MENU_CLOSE_MS)
                {
                    HideNow();
                    return;
                }

                opacity = ActionBarFeedbackMotion.MenuCloseOpacity(elapsed);
                scale = 1f;
            }

            if (opacity != _renderedOpacity)
            {
                _renderedOpacity = opacity;
                _panel.style.opacity = opacity;
            }

            if (scale != _renderedScale)
            {
                _renderedScale = scale;
                _panel.style.scale = new StyleScale(new Scale(new Vector2(scale, scale)));
            }
        }

        /// <summary>
        /// Places the panel above <paramref name="slotWorld"/>, clamped inside <paramref name="safeWorld"/> + 8 dp
        /// (<see cref="BindingMenuPlacement"/>; both rects in panel space). Uses the panel's current layout size, so a
        /// wrapped caption moves it up. Writes only on change.
        /// </summary>
        public void Place(Rect slotWorld, Rect safeWorld)
        {
            Vector2 size = _panel.layout.size;
            if (float.IsNaN(size.x) || float.IsNaN(size.y))
            {
                return;   // no layout pass yet
            }

            Vector2 world = BindingMenuPlacement.Compute(slotWorld, size, safeWorld,
                SkillBarConstants.MENU_EDGE_MARGIN_DP, SkillBarConstants.MENU_SLOT_GAP_DP);
            Vector2 local = world - _layer.worldBound.position;
            if (Mathf.Abs(local.x - _renderedPosition.x) < UNCHANGED_EPSILON
                && Mathf.Abs(local.y - _renderedPosition.y) < UNCHANGED_EPSILON)
            {
                return;
            }

            _renderedPosition = local;
            _panel.style.left = local.x;
            _panel.style.top = local.y;
        }

        /// <summary>Unregisters the callbacks and removes the menu from the tree.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int cell = 0; cell < BindingMenuModel.CELL_COUNT; cell++)
            {
                _cellRoots[cell].UnregisterCallback(_cellClicks[cell]);
                _cells[cell].Dispose();
            }

            _blocker.UnregisterCallback(_blockerClick);
            _emptyButton.clicked -= _emptyClicked;
            _openBagButton.clicked -= _openBagClicked;
            _layer.RemoveFromHierarchy();
        }

        private void Report(int id, ClickEvent evt)
        {
            evt.StopPropagation();   // the tap never reaches anything behind the menu
            if (_phase == Phase.Open)
            {
                _onTap(id);
            }
        }

        private void ReportButton(int id)
        {
            if (_phase == Phase.Open)
            {
                _onTap(id);
            }
        }

        private void SetInteractive(bool on)
        {
            PickingMode mode = on ? PickingMode.Position : PickingMode.Ignore;
            _blocker.pickingMode = mode;
            _panel.pickingMode = mode;   // a tap on the panel's padding is not "outside"
            _emptyButton.pickingMode = mode;
            _openBagButton.pickingMode = mode;
            for (int cell = 0; cell < BindingMenuModel.CELL_COUNT; cell++)
            {
                _cellRoots[cell].pickingMode = mode;
            }
        }

        private static Label Text(string className)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.AddToClassList(className);
            return label;
        }
    }
}
