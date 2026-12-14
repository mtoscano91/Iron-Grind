using System;
using System.Collections.Generic;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UIElements;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The action bar presenter (Combat UI Story 007; ADR-008 Decision 2 + Amendment A1): renders the eight
    /// <see cref="ActionSlotState"/>s, the 60 fps cooldown arcs, the bar-wide Disabled look and the S5–S8 expand / collapse,
    /// and owns the story-006 <see cref="ActionBarTapPipeline"/> (layout send debounce).
    /// </summary>
    /// <remarks>
    /// <para>View events only set flags or update the pipeline model; every VisualElement write happens in
    /// <see cref="Update"/> (control manifest: no VisualElement writes from message handlers). Slot states are re-derived
    /// every frame with <see cref="ActionSlotStateModel.Fill"/> into a preallocated array and written only on change, so a
    /// steady frame allocates nothing in this update.</para>
    /// <para>Skill arcs interpolate between server ticks with <see cref="Time.time"/> (CR-CUI-19); potion arcs use the
    /// potion timers, which the owner of <see cref="PotionClientCooldowns"/> ticks every frame.</para>
    /// <para>Lifecycle: <see cref="Initialize"/> keeps its arguments; after the GameObject is disabled and enabled again
    /// the presenter re-wires itself on its next <see cref="Update"/> (the UIDocument rebuilds its tree on enable). The
    /// safe area is re-applied whenever <see cref="Screen.safeArea"/> or the screen size changes (rotation, late inset).</para>
    /// <para>Taps and feedback (Story 007b): each slot has a <see cref="SlotPressInput"/>; a tap is queued and sent through
    /// <see cref="ActionBarTapPipeline.OnSlotTapped"/> in <see cref="Update"/>. Server results
    /// (<see cref="OnSkillCastResult"/>, <see cref="OnUseItemRejected"/>) update the pipeline at once and queue the
    /// decision. Every decision is rendered in <see cref="Update"/> by <see cref="ActionBarFeedbackRules"/>: slot effects on
    /// the tapped slot, or for a server result on every slot bound to that skill / potion; one toast or chat line per
    /// decision. Strings are formatted once per decision, never per frame.</para>
    /// <para>Binding menu (Story 008, CR-CUI-11 to 13): each frame <see cref="SlotPressInput.Tick"/> completes presses held
    /// 500 ms and the slot rings follow <see cref="SlotPressRecognizer.RingProgress"/>; a long-press on any slot (also while
    /// Dead) opens the <see cref="BindingMenuView"/> built with the tree. Menu taps are queued and resolved by
    /// <see cref="BindingMenuModel"/> in <see cref="Update"/>; a bind goes through
    /// <see cref="LocalActionBarLayout.SetSlot"/> and the story 006 debounced layout send. A server layout refreshes an open
    /// menu; <see cref="OnZoneExit"/> dismisses it at once (EC-CUI-6).</para>
    /// </remarks>
    [RequireComponent(typeof(UIDocument))]
    public sealed class SkillBarPresenter : MonoBehaviour
    {
        /// <summary>Profiler marker around the per-frame bar update (AC-7 budget: ≤ 0.3 ms, 0 B).</summary>
        public const string PROFILER_MARKER_NAME = "CombatUI.ActionBar.Update";

        private const string ROOT_NAME = "CombatUI_Root";
        private const string BAR_NAME = "ActionBar";
        private const string EXPANDED_ROW_NAME = "ExpandedRow";
        private const string TOGGLE_NAME = "ExpandToggle";
        private const string TOAST_NAME = "ActionBarToast";
        private const int INPUT_QUEUE_CAPACITY = 16;
        private const int MENU_TAP_QUEUE_CAPACITY = 4;
        private const string SLOT_NAME_PREFIX = "Slot";
        private const string CLASS_BAR_DISABLED = "action-bar--disabled";
        private const string CLASS_BAR_NO_MOTION = "action-bar--no-motion";
        private const string TOGGLE_EXPAND_TEXT = "+";
        private const string TOGGLE_COLLAPSE_TEXT = "−";

        private static readonly ProfilerMarker UpdateMarker = new ProfilerMarker(PROFILER_MARKER_NAME);

        [Header("Wiring (ADR-008) — assigned by Tools/HUD/Bootstrap Combat UI Action Bar, or manually")]
        [SerializeField] private UIDocument _uiDocument;
        [SerializeField] private CombatUIConfig _config;

        private readonly ActionSlotState[] _states = new ActionSlotState[ActionBarLayout.SLOT_COUNT];
        private readonly ActionSlot[] _renderedSlots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
        private readonly ActionSlotVisualState[] _previousBase = new ActionSlotVisualState[ActionBarLayout.SLOT_COUNT];
        private readonly bool[] _hasRendered = new bool[ActionBarLayout.SLOT_COUNT];
        private readonly ActionSlotView[] _slots = new ActionSlotView[ActionBarLayout.SLOT_COUNT];
        private readonly HashSet<ulong> _warnedUnknown = new HashSet<ulong>();
        private readonly SlotPressInput[] _inputs = new SlotPressInput[ActionBarLayout.SLOT_COUNT];
        private readonly SlotFeedbackAnimator[] _animators = new SlotFeedbackAnimator[ActionBarLayout.SLOT_COUNT];
        private readonly int[] _tapQueue = new int[INPUT_QUEUE_CAPACITY];
        private readonly ToastState _toastState = new ToastState();
        private ActionBarTapDecision[] _decisionQueue = new ActionBarTapDecision[INPUT_QUEUE_CAPACITY];
        private int[] _decisionSlots = new int[INPUT_QUEUE_CAPACITY];
        private ActionBarTapDecision[] _drainingDecisions = new ActionBarTapDecision[INPUT_QUEUE_CAPACITY];
        private int[] _drainingSlots = new int[INPUT_QUEUE_CAPACITY];
        private readonly HashSet<byte> _warnedFeedback = new HashSet<byte>();
        private Action<int> _onSlotTap;                  // cached once (Wire), so a re-wire allocates no new delegates
        private Action<int, bool> _onSlotPressChanged;
        private Action<int> _onSlotLongPress;
        private Action<int> _onMenuTap;
        private readonly BindingMenuModel _menuModel = new BindingMenuModel();
        private readonly int[] _menuTapQueue = new int[MENU_TAP_QUEUE_CAPACITY];
        private readonly string[] _menuTitles = BuildMenuTitles();
        private BindingMenuView _menuView;
        private int _menuTapCount;
        private int _menuSlot = -1;
        private int _pendingLongPressSlot = -1;
        private bool _menuRefreshPending;
        private Rect _safeRectPanel;

        // Auto-attack toggle (Story 009)
        private const string AUTO_ATTACK_TOGGLE_NAME = "AutoAttackToggle";
        private AutoAttackToggleController _autoAttack;
        private AutoAttackToggleView _autoAttackToggleView;
        private Button _autoAttackButton;
        private Action _onAutoAttackClicked;

        private Wiring _wiring;
        private VisualElement _root;
        private VisualElement _bar;
        private Button _toggle;
        private Label _toast;
        private int _tapCount;
        private int _decisionCount;
        private ExpandRowAnimator _expandAnimator;
        private LocalActionBarLayout _layout;
        private ActionBarTapPipeline _pipeline;
        private CombatUISettings _settings = CombatUISettings.Defaults;

        private bool _initialized;
        private bool _rewirePending;
        private bool _serverLayoutPending;
        private bool _localExpandPending;
        private bool _deathDirty;
        private bool _renderedToggleExpanded;
        private bool _renderedNoMotion;
        private bool _safeAreaApplied;
        private Rect _appliedSafeArea;
        private int _appliedScreenWidth;
        private int _appliedScreenHeight;
        private uint _lastTick;
        private float _lastTickTime;

        /// <summary>The local layout copy the pipeline and this presenter read (Story 007b / 008 edit through it).</summary>
        public LocalActionBarLayout Layout => _layout;

        /// <summary>The tap pipeline (Story 007b sends taps through it).</summary>
        public ActionBarTapPipeline Pipeline => _pipeline;

        /// <summary>The clamped tuning values in use.</summary>
        public CombatUISettings Settings => _settings;

        /// <summary>The expand / collapse animator (harness checks).</summary>
        public ExpandRowAnimator ExpandAnimator => _expandAnimator;

        /// <summary>Slot view <paramref name="index"/> (0–7; harness measurements).</summary>
        public ActionSlotView GetSlotView(int index) => _slots[index];

        /// <summary>The toast label (harness checks).</summary>
        public Label Toast => _toast;

        /// <summary>Raised in <see cref="Update"/> for each recognized tap with the pipeline's decision (DevHarness log).</summary>
        public event Action<int, ActionBarTapDecision> TapProcessed;

        /// <summary>The client-owned auto-attack flag and tap logic (Story 009). Null until <see cref="InitializeAutoAttack"/>.</summary>
        public AutoAttackToggleModel AutoAttack => _autoAttack?.Model;

        /// <summary>Raised in <see cref="Update"/> for each auto-attack toggle tap with its outcome (Story 009; DevHarness log).</summary>
        public event Action<AutoAttackTapOutcome> AutoAttackTapped;

        /// <summary>The auto-attack toggle's view (Story 009; harness measurements). Null before the tree is wired.</summary>
        public AutoAttackToggleView AutoAttackToggle => _autoAttackToggleView;

        /// <summary>
        /// Wires the auto-attack toggle (Combat UI Story 009). Call once, before or after <see cref="Initialize"/>; until
        /// it is called the toggle is hidden. The ON / OFF flag starts OFF and is owned by the client, so a second call
        /// (which would silently reset it to OFF after an ON was sent) is refused.
        /// </summary>
        /// <param name="view">Combat / prohibited / beat context (fake in the harness).</param>
        /// <param name="sender">Sends <c>SetAutoAttack</c>.</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        /// <exception cref="InvalidOperationException">Already called.</exception>
        public void InitializeAutoAttack(ILocalAutoAttackView view, IAutoAttackRequestSender sender)
        {
            if (view == null)
            {
                throw new ArgumentNullException(nameof(view));
            }

            if (sender == null)
            {
                throw new ArgumentNullException(nameof(sender));
            }

            if (_autoAttack != null)
            {
                throw new InvalidOperationException("InitializeAutoAttack has already been called.");
            }

            _autoAttack = new AutoAttackToggleController(new AutoAttackToggleModel(sender), view);
            _autoAttack.Tapped += RaiseAutoAttackTapped;
            if (_autoAttackButton != null)
            {
                _autoAttackButton.style.display = DisplayStyle.Flex;
            }
        }

        /// <summary>The binding menu view (Story 008; harness measurements). Null before <see cref="Initialize"/>.</summary>
        public BindingMenuView BindingMenu => _menuView;

        /// <summary>The binding menu content and selection (Story 008; harness checks).</summary>
        public BindingMenuModel BindingMenuModel => _menuModel;

        /// <summary>Raised in <see cref="Update"/> when the binding menu opens, with the slot index (DevHarness log).</summary>
        public event Action<int> BindingMenuOpened;

        /// <summary>
        /// Raised in <see cref="Update"/> when the binding menu changed a slot, with the slot index and its new binding
        /// (after the layout send was scheduled; DevHarness log).
        /// </summary>
        public event Action<int, ActionSlot> SlotBound;

        /// <summary>
        /// [Open bag] was tapped (action-bar.md Interaction Map): the menu closed; the owner opens the Inventory screen
        /// (Inventory UI epic). Raised in <see cref="Update"/>.
        /// </summary>
        public event Action OpenInventoryRequested;

        /// <summary>
        /// Opens the binding menu for slot <paramref name="slotIndex"/> in the next <see cref="Update"/>, as a long-press
        /// would (DevHarness: Device Simulator clamp checks without a mouse hold). Ignored while the menu is showing.
        /// </summary>
        public void OpenBindingMenu(int slotIndex)
        {
            if (_initialized && slotIndex >= 0 && slotIndex < ActionBarLayout.SLOT_COUNT)
            {
                OnSlotLongPress(slotIndex);
            }
        }

        /// <summary>
        /// Zone exit (EC-CUI-6): dismisses the binding menu and its fullscreen blocker at once, before the zone unloads,
        /// drops any pending long-press, and cancels the presses in flight so a finger still held cannot open the menu in
        /// the next zone. A direct VisualElement write outside <see cref="Update"/> on purpose (the one exception to the
        /// control manifest's "writes in Update" rule, recorded in Story 008): the zone may unload before the next frame,
        /// and a blocker left behind would take every touch in the new zone.
        /// </summary>
        public void OnZoneExit()
        {
            if (!_initialized)
            {
                return;
            }

            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                _inputs[i].CancelAllPresses();
            }

            DismissContextMenu();
        }

        /// <summary>
        /// Wires the presenter. Safe to call again: a previous wiring is torn down first. The bar takes the server view's
        /// expanded flag with no animation.
        /// </summary>
        /// <param name="serverBar">The server layout view (zone entry push, corrections).</param>
        /// <param name="skills">Skill unlock / cooldown state.</param>
        /// <param name="potions">Potion timers, stock and the <c>UseItemRequest</c> path (Story 005); ticked by its owner.</param>
        /// <param name="death">Dead / respawning flag (whole bar Disabled).</param>
        /// <param name="targets">Target view for the pipeline.</param>
        /// <param name="party">Party view for the pipeline.</param>
        /// <param name="resources">HP / MP view for the pipeline.</param>
        /// <param name="items">Item definitions (potion effect type, names).</param>
        /// <param name="skillSender">Sends <c>SkillCastRequest</c>.</param>
        /// <param name="skillPrediction">Optimistic skill cooldown.</param>
        /// <param name="layoutSender">Sends <c>SetActionBarLayout</c>.</param>
        /// <param name="clock">The client's current server tick.</param>
        /// <param name="reduceMotion">Motion reduction setting.</param>
        /// <param name="presentation">Icons, names and tier chips.</param>
        /// <param name="chatLines">Local chat lines (party cooldown line, Story 007b).</param>
        /// <param name="mpBarFlash">HUD MP bar flash (<c>InsufficientMana</c>, Story 007b).</param>
        /// <param name="bindingMenu">Class skills and potion items for the binding menu (Story 008).</param>
        /// <exception cref="ArgumentNullException">Any dependency is null.</exception>
        public void Initialize(ILocalActionBarView serverBar, ILocalSkillStateView skills, PotionClientCooldowns potions,
            ILocalDeathStateView death, ILocalTargetView targets, ILocalPartyView party, ILocalResourceView resources,
            IItemDatabase items, ISkillCastRequestSender skillSender, ISkillCooldownPrediction skillPrediction,
            IActionBarLayoutSender layoutSender, IClientTickClock clock, IReduceMotionSource reduceMotion,
            IActionSlotPresentationSource presentation, ILocalChatLineSink chatLines, IMpBarFlashSink mpBarFlash,
            IBindingMenuCatalog bindingMenu)
        {
            var wiring = new Wiring(serverBar, skills, potions, death, targets, party, resources, items, skillSender,
                skillPrediction, layoutSender, clock, reduceMotion, presentation, chatLines, mpBarFlash, bindingMenu);
            Wire(wiring);
        }

        /// <summary>
        /// A <c>SkillCastResult</c> (CR-CUI-18): updates the pipeline now (optimistic cooldown revert) and queues the
        /// decision; its feedback is rendered in the next <see cref="Update"/> on every slot bound to the skill. Ignored
        /// before <see cref="Initialize"/> and between <c>OnDisable</c> and the re-wire on the next <see cref="Update"/>:
        /// the re-wire builds a new pipeline, so a result for a request sent before the disable has no prediction left to
        /// revert (accepted; the next server cooldown snapshot corrects the arc).
        /// </summary>
        public void OnSkillCastResult(SkillID skillId, bool accepted, SkillCastRejectionCode code)
        {
            if (_initialized)
            {
                EnqueueDecision(_pipeline.OnSkillCastResult(skillId, accepted, code), -1);
            }
        }

        /// <summary>
        /// A <c>UseItemRejected</c> (action-bar.md Server rejections): updates the pipeline now (potion prediction cleared)
        /// and queues the decision; its feedback is rendered in the next <see cref="Update"/> on every slot bound to the
        /// potion. Ignored before <see cref="Initialize"/> and between <c>OnDisable</c> and the re-wire (see
        /// <see cref="OnSkillCastResult"/>).
        /// </summary>
        public void OnUseItemRejected(uint requestId, UseItemRejectedReason reason)
        {
            if (_initialized)
            {
                EnqueueDecision(_pipeline.OnUseItemRejected(requestId, reason), -1);
            }
        }

        /// <summary>
        /// Queues <paramref name="decision"/> for rendering in the next <see cref="Update"/> (DevHarness, AC-7).
        /// <paramref name="slotIndex"/> 0–7 animates that slot; −1 uses the server-result rule (every slot bound to the
        /// decision's skill / potion).
        /// </summary>
        public void ShowFeedback(in ActionBarTapDecision decision, int slotIndex)
        {
            if (_initialized)
            {
                EnqueueDecision(decision, slotIndex);
            }
        }

        /// <summary>
        /// Flips the expanded flag locally (CR-CUI-7) and schedules the debounced <c>SetActionBarLayout</c>. Also allowed
        /// while Dead: like long-press binding, arranging the bar is harmless while waiting. Model change only; the
        /// animation starts in the next <see cref="Update"/>.
        /// </summary>
        public void ToggleExpanded()
        {
            if (_initialized && _layout.SetExpanded(!_layout.Layout.BarIsExpanded))
            {
                _pipeline.OnLocalLayoutEdited(_layout.Layout);
            }
        }

        private void OnEnable()
        {
            if (_wiring != null && !_initialized)
            {
                _rewirePending = true;   // the UIDocument may not have rebuilt its tree yet; re-wire in Update
            }
        }

        private void OnDisable() => Shutdown();

        private void Update()
        {
            if (_rewirePending)
            {
                _rewirePending = false;
                Wire(_wiring);
            }

            if (!_initialized)
            {
                return;
            }

            using (UpdateMarker.Auto())
            {
                double nowMs = NowMs();
                bool reduceMotion = _wiring.ReduceMotion.IsReduceMotionOn;
                RefreshSafeArea();
                DrainInputs();
                DrainTaps(nowMs, reduceMotion);
                TickLongPress(nowMs);
                DrainMenu(nowMs, reduceMotion);
                DrainDecisions(nowMs, reduceMotion);
                _pipeline.Tick(Time.unscaledDeltaTime);
                RenderSlots();
                TickFeedback(nowMs, reduceMotion);
                TickAutoAttack(nowMs, reduceMotion);
                TickMenu(nowMs, reduceMotion);
            }
        }

        private static double NowMs() => Time.unscaledTimeAsDouble * 1000.0;

        private void Wire(Wiring wiring)
        {
            Shutdown();   // unsubscribes the previous wiring's views and tears down its tree hooks first

            _wiring = wiring;
            _onSlotTap ??= EnqueueTap;
            _onSlotPressChanged ??= OnSlotPressChanged;
            _onSlotLongPress ??= OnSlotLongPress;
            _onMenuTap ??= EnqueueMenuTap;
            _settings = _config != null ? _config.Resolve() : CombatUISettings.Defaults;
            if (_config == null)
            {
                Debug.LogWarning("[SkillBarPresenter] No CombatUIConfig assigned; using the documented defaults.");
            }

            _layout = new LocalActionBarLayout(wiring.ServerBar);
            _layout.LayoutChanged += OnLayoutChanged;
            wiring.Death.DeathStateChanged += OnDeathStateChanged;
            _pipeline = new ActionBarTapPipeline(_layout, wiring.Skills, wiring.Death, wiring.Targets, wiring.Party,
                wiring.Resources, wiring.Items, wiring.Potions, wiring.SkillSender, wiring.SkillPrediction,
                wiring.LayoutSender, _settings.LayoutSendDebounceMs);

            QueryTree();
            BuildSlots();
            ResetRenderState();
            _initialized = true;
        }

        private void QueryTree()
        {
            if (_uiDocument == null)
            {
                _uiDocument = GetComponent<UIDocument>();
            }

            VisualElement docRoot = _uiDocument.rootVisualElement;
            _root = docRoot.Q<VisualElement>(ROOT_NAME);
            _bar = docRoot.Q<VisualElement>(BAR_NAME);
            VisualElement expandedRow = docRoot.Q<VisualElement>(EXPANDED_ROW_NAME);
            _toggle = docRoot.Q<Button>(TOGGLE_NAME);
            _toast = docRoot.Q<Label>(TOAST_NAME);
            if (_root == null || _bar == null || expandedRow == null || _toggle == null || _toast == null)
            {
                throw new InvalidOperationException(
                    "[SkillBarPresenter] The UIDocument is missing CombatUI_Root, ActionBar, ExpandedRow, ExpandToggle or " +
                    "ActionBarToast (expected UI_ActionBar.uxml).");
            }

            _root.pickingMode = PickingMode.Ignore;
            _toast.pickingMode = PickingMode.Ignore;
            _toast.style.display = DisplayStyle.None;
            _toastState.Hide();
            _toggle.clicked += ToggleExpanded;
            _expandAnimator = new ExpandRowAnimator(expandedRow);
            QueryAutoAttackToggle(docRoot);

            // Pre-created on every wiring (i.e. on enable, CR-CUI-13), hidden; last child of the document root so the
            // blocker covers the whole screen, outside the safe-area root.
            _menuView = new BindingMenuView(docRoot, _root.parent, _onMenuTap);
        }

        private void BuildSlots()
        {
            VisualElement docRoot = _uiDocument.rootVisualElement;
            var arcColor = new Color(1f, 1f, 1f, _settings.CooldownOverlayOpacity);
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                VisualElement slotRoot = docRoot.Q<VisualElement>(SLOT_NAME_PREFIX + i);
                if (slotRoot == null)
                {
                    throw new InvalidOperationException($"[SkillBarPresenter] The UIDocument has no element '{SLOT_NAME_PREFIX}{i}'.");
                }

                _slots[i]?.Dispose();
                slotRoot.Clear();
                _slots[i] = new ActionSlotView(slotRoot, arcColor);
                _animators[i] = new SlotFeedbackAnimator(_slots[i]);
                _inputs[i] ??= new SlotPressInput(i, _onSlotTap, _onSlotLongPress, _onSlotPressChanged);   // reused across re-wires
                _inputs[i].Attach(slotRoot);
            }
        }

        private void ResetRenderState()
        {
            bool expanded = _layout.Layout.BarIsExpanded;
            _expandAnimator.Snap(expanded);
            _renderedToggleExpanded = !expanded;   // forces the first toggle label write
            _renderedNoMotion = !_wiring.ReduceMotion.IsReduceMotionOn;
            _deathDirty = true;
            _serverLayoutPending = false;
            _localExpandPending = false;
            _lastTick = _wiring.Clock.CurrentTick;
            _lastTickTime = Time.time;
            Array.Clear(_hasRendered, 0, _hasRendered.Length);
        }

        private void RefreshSafeArea()
        {
            Rect safeArea = Screen.safeArea;
            if (_safeAreaApplied && safeArea == _appliedSafeArea
                && Screen.width == _appliedScreenWidth && Screen.height == _appliedScreenHeight)
            {
                return;
            }

            if (_root.panel == null)
            {
                return;   // not attached yet; retried next frame
            }

            HudSafeAreaApplier.Apply(_root);   // same safe area + 8 dp interior margin as the HUD document (CR-HUD-17)

            // The binding menu clamps to the same safe area, in panel space (top-left origin; y flipped like the applier).
            IPanel panel = _root.panel;
            Vector2 topLeft = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(safeArea.xMin, Screen.height - safeArea.yMax));
            Vector2 bottomRight = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(safeArea.xMax, Screen.height - safeArea.yMin));
            _safeRectPanel = Rect.MinMaxRect(topLeft.x, topLeft.y, bottomRight.x, bottomRight.y);
            _safeAreaApplied = true;
            _appliedSafeArea = safeArea;
            _appliedScreenWidth = Screen.width;
            _appliedScreenHeight = Screen.height;
        }

        private void OnLayoutChanged()
        {
            if (_layout.LastChangeSource == ActionBarLayoutChangeSource.Server)
            {
                // Pipeline first, in event order: a local edit made after this push in the same frame keeps its send.
                _pipeline.OnServerLayoutApplied(_layout.Layout);
                _serverLayoutPending = true;
                _localExpandPending = false;
                _menuRefreshPending = true;   // an open binding menu refreshes "On S{m}" and the own potion cell
            }
            else
            {
                _localExpandPending = true;
            }
        }

        private void OnDeathStateChanged() => _deathDirty = true;

        private void DrainInputs()
        {
            ApplyExpandedChange();
            ApplyToggleLabel();
            ApplyBarClasses();
        }

        private void ApplyExpandedChange()
        {
            bool expanded = _layout.Layout.BarIsExpanded;
            if (_localExpandPending)
            {
                // A local edit (possibly after a server push this frame) animates to the current flag.
                _localExpandPending = false;
                _serverLayoutPending = false;
                if (expanded == _expandAnimator.IsExpanded)
                {
                    return;
                }

                bool reduce = _wiring.ReduceMotion.IsReduceMotionOn;
                if (expanded)
                {
                    _expandAnimator.Expand(_settings.ExpandAnimationDurationMs, reduce);
                }
                else
                {
                    _expandAnimator.Collapse(_settings.CollapseAnimationDurationMs, reduce);
                }
            }
            else if (_serverLayoutPending)
            {
                _serverLayoutPending = false;   // a server layout is applied without animation
                if (expanded != _expandAnimator.IsExpanded || _expandAnimator.IsCollapsePending)
                {
                    _expandAnimator.Snap(expanded);
                }
            }
        }

        private void ApplyToggleLabel()
        {
            bool expanded = _layout.Layout.BarIsExpanded;
            if (expanded != _renderedToggleExpanded)
            {
                _renderedToggleExpanded = expanded;
                _toggle.text = expanded ? TOGGLE_COLLAPSE_TEXT : TOGGLE_EXPAND_TEXT;
            }
        }

        private void ApplyBarClasses()
        {
            bool noMotion = _wiring.ReduceMotion.IsReduceMotionOn;
            if (noMotion != _renderedNoMotion)
            {
                _renderedNoMotion = noMotion;
                _bar.EnableInClassList(CLASS_BAR_NO_MOTION, noMotion);
            }

            if (_deathDirty)
            {
                _deathDirty = false;
                _bar.EnableInClassList(CLASS_BAR_DISABLED, _wiring.Death.IsDeadOrRespawning);
            }
        }

        private void RenderSlots()
        {
            uint tick = _wiring.Clock.CurrentTick;
            float now = Time.time;
            if (tick != _lastTick)
            {
                _lastTick = tick;
                _lastTickTime = now;
            }

            float alpha = ActionBarRenderRules.TickAlpha(now, _lastTickTime, NgoSharedSettings.TICK_RATE);
            ActionBarLayout layout = _layout.Layout;
            ActionSlotStateModel.Fill(in layout, _wiring.Skills, _wiring.Potions, _wiring.Death, _wiring.Items, tick, _states);

            bool reduceMotion = _wiring.ReduceMotion.IsReduceMotionOn;
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                RenderSlot(i, tick, alpha, reduceMotion);
            }
        }

        private void RenderSlot(int i, uint tick, float alpha, bool reduceMotion)
        {
            ActionSlotState state = _states[i];
            ActionSlotView view = _slots[i];
            ActionSlot slot = state.Slot;

            bool bindingChanged = !_hasRendered[i] || !slot.Equals(_renderedSlots[i]);
            if (bindingChanged)
            {
                ApplyBinding(view, slot);
                _renderedSlots[i] = slot;
            }

            float fraction = state.Fraction;
            if (slot.Kind == ActionSlotKind.Skill && fraction > 0f)
            {
                var skillId = new SkillID(slot.Id);
                fraction = ActionBarRenderRules.SmoothSkillFraction(_wiring.Skills.GetCooldownExpiryTick(skillId),
                    _wiring.Skills.GetCooldownTicks(skillId), tick, alpha, fraction);
            }

            view.SetState(state.BaseState, state.CountdownSeconds, fraction);
            view.SetStock(slot.Kind == ActionSlotKind.Potion ? _wiring.Potions.GetStock(new ItemID(slot.Id)) : -1);

            // Cooldown ended / restocked → one rim flash; Reduce Motion keeps only the brightness change.
            if (!bindingChanged && !reduceMotion && ActionBarRenderRules.IsReadyAfterWait(_previousBase[i], state.BaseState))
            {
                view.FlashReady(SkillBarConstants.READY_FLASH_MS);
            }

            _previousBase[i] = state.BaseState;
            _hasRendered[i] = true;
        }

        private void ApplyBinding(ActionSlotView view, ActionSlot slot)
        {
            IActionSlotPresentationSource presentation = _wiring.Presentation;
            switch (slot.Kind)
            {
                case ActionSlotKind.Skill:
                {
                    Sprite icon = presentation.GetSkillIcon(new SkillID(slot.Id));
                    if (icon == null) WarnUnknownOnce(slot, "skill icon");
                    view.SetIcon(icon);
                    view.SetTier(null);
                    break;
                }
                case ActionSlotKind.Potion:
                {
                    var itemId = new ItemID(slot.Id);
                    Sprite icon = presentation.GetItemIcon(itemId);
                    if (icon == null) WarnUnknownOnce(slot, "item icon");
                    view.SetIcon(icon);
                    view.SetTier(presentation.GetPotionTierLabel(itemId));
                    break;
                }
                default:
                    view.SetIcon(null);
                    view.SetTier(null);
                    break;
            }
        }

        // ---- Taps and feedback (Story 007b) ---------------------------------------------------------------------

        private void EnqueueTap(int slotIndex)
        {
            if (_tapCount == INPUT_QUEUE_CAPACITY)
            {
                Debug.LogWarning($"[SkillBarPresenter] Tap queue full; dropped a tap on S{slotIndex + 1}.");
                return;
            }

            _tapQueue[_tapCount++] = slotIndex;
        }

        private void OnSlotPressChanged(int slotIndex, bool pressed) =>
            _animators[slotIndex]?.SetPressed(pressed, NowMs());   // records a time only; written in Update

        private void EnqueueDecision(in ActionBarTapDecision decision, int slotIndex)
        {
            if (decision.Kind != ActionBarTapDecisionKind.Feedback)
            {
                return;   // sent or ignored: nothing to render (the press scale already played)
            }

            if (_decisionCount == INPUT_QUEUE_CAPACITY)
            {
                Debug.LogWarning($"[SkillBarPresenter] Feedback queue full; dropped {decision.Feedback}.");
                return;
            }

            _decisionQueue[_decisionCount] = decision;
            _decisionSlots[_decisionCount] = slotIndex;
            _decisionCount++;
        }

        private void DrainTaps(double nowMs, bool reduceMotion)
        {
            // Take the count first: if a sender, sink or subscriber throws, the next frame must not replay sent taps.
            int count = _tapCount;
            _tapCount = 0;
            uint tick = _wiring.Clock.CurrentTick;
            for (int i = 0; i < count; i++)
            {
                int slotIndex = _tapQueue[i];
                ActionBarTapDecision decision = _pipeline.OnSlotTapped(slotIndex, tick);
                if (decision.Kind == ActionBarTapDecisionKind.Feedback)
                {
                    RenderDecision(in decision, slotIndex, nowMs, reduceMotion);
                }

                TapProcessed?.Invoke(slotIndex, decision);
            }
        }

        private void DrainDecisions(double nowMs, bool reduceMotion)
        {
            // Swap buffers first: a sink that queues feedback while this drains writes the other buffer (rendered next
            // frame), and an exception never replays what was already rendered.
            int count = _decisionCount;
            _decisionCount = 0;
            (_decisionQueue, _drainingDecisions) = (_drainingDecisions, _decisionQueue);
            (_decisionSlots, _drainingSlots) = (_drainingSlots, _decisionSlots);
            for (int i = 0; i < count; i++)
            {
                RenderDecision(in _drainingDecisions[i], _drainingSlots[i], nowMs, reduceMotion);
            }
        }

        private void RenderDecision(in ActionBarTapDecision decision, int slotIndex, double nowMs, bool reduceMotion)
        {
            ActionBarFeedbackResponse response = ActionBarFeedbackRules.Resolve(decision.Feedback);
            if (!response.Known)
            {
                if (_warnedFeedback.Add((byte)decision.Feedback))
                {
                    Debug.LogWarning($"[SkillBarPresenter] No response for ActionBarFeedback value {(byte)decision.Feedback}.");
                }

                return;
            }

            if (response.Effects != SlotFeedbackEffects.None)
            {
                PlayEffects(response.Effects, in decision, slotIndex, nowMs, reduceMotion);
            }

            if (response.FlashMpBar)
            {
                _wiring.MpBarFlash.FlashMpBar(SkillBarConstants.MP_BAR_FLASH_MS);
            }

            if (response.TextTarget == FeedbackTextTarget.None)
            {
                return;
            }

            string text = ActionBarFeedbackText.Build(in response, in decision, _wiring.Presentation, _wiring.Items);
            if (response.TextTarget == FeedbackTextTarget.Toast)
            {
                _toastState.Show(text, nowMs, _settings.ToastDurationMs);   // replaces the showing toast (no queue)
                _toast.text = _toastState.Text;
                _toast.style.display = DisplayStyle.Flex;
            }
            else
            {
                _wiring.ChatLines.AddLocalLine(text);
            }
        }

        private void PlayEffects(SlotFeedbackEffects effects, in ActionBarTapDecision decision, int slotIndex, double nowMs,
            bool reduceMotion)
        {
            if (slotIndex >= 0 && slotIndex < ActionBarLayout.SLOT_COUNT)
            {
                _animators[slotIndex].Play(effects, nowMs, reduceMotion);
                return;
            }

            // Server result: every slot bound to that skill / potion (a collapsed S5–S8 slot animates out of sight).
            ActionBarLayout layout = _layout.Layout;
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                ActionSlot slot = layout[i];
                if (ActionBarFeedbackRules.IsServerResultTarget(in slot, in decision))
                {
                    _animators[i].Play(effects, nowMs, reduceMotion);
                }
            }
        }

        private void TickFeedback(double nowMs, bool reduceMotion)
        {
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                _animators[i].Tick(nowMs, reduceMotion);
            }

            if (_toastState.Tick(nowMs))
            {
                _toast.style.display = DisplayStyle.None;
            }
        }

        // ---- Auto-attack toggle (Story 009) ----------------------------------------------------------------------

        private void QueryAutoAttackToggle(VisualElement docRoot)
        {
            _autoAttackButton = docRoot.Q<Button>(AUTO_ATTACK_TOGGLE_NAME);
            if (_autoAttackButton == null)
            {
                Debug.LogError($"[SkillBarPresenter] The UIDocument has no '{AUTO_ATTACK_TOGGLE_NAME}' button (expected UI_ActionBar.uxml); the auto-attack toggle is unavailable.");
                return;
            }

            _autoAttackToggleView = new AutoAttackToggleView(_autoAttackButton);
            _onAutoAttackClicked ??= EnqueueAutoAttackTap;
            _autoAttackButton.clicked += _onAutoAttackClicked;
            _autoAttack?.Reset();   // re-wire: drop stale taps / animations, re-read the beat serial (no stale pulse)
            _autoAttackButton.style.display = _autoAttack != null ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void EnqueueAutoAttackTap() => _autoAttack?.EnqueueTap();

        private void RaiseAutoAttackTapped(AutoAttackTapOutcome outcome) => AutoAttackTapped?.Invoke(outcome);

        private void TickAutoAttack(double nowMs, bool reduceMotion)
        {
            if (_autoAttackToggleView == null || _autoAttack == null)
            {
                return;
            }

            AutoAttackToggleFrame frame = _autoAttack.Tick(nowMs, reduceMotion, _wiring.Death.IsDeadOrRespawning,
                _wiring.Targets.HostileTargetId != 0u);
            _autoAttackToggleView.SetVisual(frame.Visual);   // same frame as the tap (AC-7)
            _autoAttackToggleView.SetScale(frame.Scale);
            _autoAttackToggleView.SetOutline(frame.Outline);
        }

        // ---- Long-press binding menu (Story 008) -----------------------------------------------------------------

        private void OnSlotLongPress(int slotIndex)
        {
            if (_pendingLongPressSlot < 0)
            {
                _pendingLongPressSlot = slotIndex;   // opened in Update; a second long-press in the same frame is dropped
            }
        }

        private void EnqueueMenuTap(int cell)
        {
            if (_menuTapCount < MENU_TAP_QUEUE_CAPACITY)
            {
                _menuTapQueue[_menuTapCount++] = cell;
            }
        }

        private void TickLongPress(double nowMs)
        {
            long pressNowMs = SlotPressInput.NowMs();
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                _inputs[i].Tick(pressNowMs);   // may report a long-press (OnSlotLongPress)
                _slots[i].SetRingProgress(_inputs[i].Recognizer.RingProgress(pressNowMs));
            }

            int slot = _pendingLongPressSlot;
            if (slot < 0)
            {
                return;
            }

            if (_menuView.IsVisible && !_menuView.IsOpen)
            {
                return;   // closing (100 ms fade): keep it pending and open once the fade ends (review 2026-12-02)
            }

            _pendingLongPressSlot = -1;
            if (!_menuView.IsVisible)
            {
                OpenMenu(slot, nowMs);   // while the menu is open the blocker covers the bar: a long-press then is dropped
            }
        }

        private void OpenMenu(int slotIndex, double nowMs)
        {
            ActionBarLayout layout = _layout.Layout;
            if (slotIndex >= ActionBarLayout.SLOT_COUNT / 2 && !layout.BarIsExpanded)
            {
                return;   // S5–S8 collapsed under the finger: nothing to set
            }

            _menuModel.Open(slotIndex, in layout, _wiring.BindingMenu, _wiring.Skills, _wiring.Potions);
            _menuView.Render(_menuModel, _menuTitles[slotIndex], _wiring.Presentation, _wiring.Skills);
            _menuView.SetCaption(string.Empty);
            _menuView.Open(nowMs);
            _menuSlot = slotIndex;
            _menuTapCount = 0;
            _menuRefreshPending = false;
            BindingMenuOpened?.Invoke(slotIndex);
        }

        private void DrainMenu(double nowMs, bool reduceMotion)
        {
            if (_menuRefreshPending)
            {
                _menuRefreshPending = false;
                if (_menuModel.IsOpen)
                {
                    RefreshMenu(nowMs);
                }
            }

            int count = _menuTapCount;   // count first: a throwing subscriber never replays a tap
            _menuTapCount = 0;
            for (int i = 0; i < count && _menuModel.IsOpen; i++)
            {
                HandleMenuTap(_menuTapQueue[i], nowMs, reduceMotion);
            }
        }

        private void RefreshMenu(double nowMs)
        {
            ActionBarLayout layout = _layout.Layout;
            if (_menuModel.SlotIndex >= ActionBarLayout.SLOT_COUNT / 2 && !layout.BarIsExpanded)
            {
                CloseMenu(nowMs);   // the server collapsed the row the menu belongs to
                return;
            }

            _menuModel.Refresh(in layout, _wiring.BindingMenu, _wiring.Skills, _wiring.Potions);
            _menuView.Render(_menuModel, _menuTitles[_menuModel.SlotIndex], _wiring.Presentation, _wiring.Skills);
            _menuView.SetCaption(_menuModel.SelectedCell >= 0 ? BuildCaption(in layout) : string.Empty);
        }

        private void HandleMenuTap(int cell, double nowMs, bool reduceMotion)
        {
            ActionBarLayout layout = _layout.Layout;
            switch (cell)
            {
                case BindingMenuView.OUTSIDE:
                    CloseMenu(nowMs);
                    return;
                case BindingMenuView.OPEN_BAG:
                    CloseMenu(nowMs);
                    OpenInventoryRequested?.Invoke();
                    return;
                case BindingMenuView.EMPTY_SLOT:
                    ApplyMenuTap(_menuModel.TapEmptySlot(in layout), in layout, nowMs, reduceMotion);
                    return;
                default:
                    ApplyMenuTap(_menuModel.TapCell(cell, in layout), in layout, nowMs, reduceMotion);
                    return;
            }
        }

        private void ApplyMenuTap(in BindingMenuTap tap, in ActionBarLayout layout, double nowMs, bool reduceMotion)
        {
            switch (tap.Kind)
            {
                case BindingMenuTapKind.Selected:
                    _menuView.SetSelected(_menuModel.SelectedCell);
                    _menuView.SetCaption(BuildCaption(in layout));   // allocates once per selection, never per frame
                    break;
                case BindingMenuTapKind.Bind:
                {
                    int slot = _menuModel.SlotIndex;
                    CloseMenu(nowMs);
                    if (_layout.SetSlot(slot, tap.Binding))
                    {
                        _pipeline.OnLocalLayoutEdited(_layout.Layout);   // story 006 debounced SetActionBarLayout
                        _animators[slot].PlayBindPop(nowMs, reduceMotion);
                        SlotBound?.Invoke(slot, tap.Binding);
                    }

                    break;
                }
                case BindingMenuTapKind.CloseNoChange:
                    CloseMenu(nowMs);
                    break;
            }
        }

        private string BuildCaption(in ActionBarLayout layout) =>
            BindingMenuCaption.Build(_menuModel.SelectedBinding, _menuModel.SlotIndex, in layout, _wiring.Skills,
                _wiring.Potions, _wiring.Presentation, _wiring.Items);

        private void CloseMenu(double nowMs)
        {
            _menuModel.Close();
            _menuView.BeginClose(nowMs);   // 100 ms fade; taps pass through at once
        }

        private void TickMenu(double nowMs, bool reduceMotion)
        {
            if (!_menuView.IsVisible)
            {
                return;
            }

            _menuView.Tick(nowMs, reduceMotion);
            if (_menuView.IsVisible && _menuSlot >= 0 && _safeAreaApplied)
            {
                _menuView.Place(_slots[_menuSlot].Root.worldBound, _safeRectPanel);
            }
        }

        private void DismissContextMenu()
        {
            _menuModel.Close();
            _menuView?.HideNow();
            _menuTapCount = 0;
            _pendingLongPressSlot = -1;
            _menuRefreshPending = false;
        }

        private static string[] BuildMenuTitles()
        {
            var titles = new string[ActionBarLayout.SLOT_COUNT];
            for (int i = 0; i < titles.Length; i++)
            {
                titles[i] = ActionBarStrings.MenuTitle(i);
            }

            return titles;
        }

        private void WarnUnknownOnce(ActionSlot slot, string what)
        {
            ulong key = ((ulong)slot.Kind << 32) | slot.Id;
            if (_warnedUnknown.Add(key))
            {
                Debug.LogWarning($"[SkillBarPresenter] No {what} for {slot.Kind} id {slot.Id}; showing the placeholder.");
            }
        }

        private void Shutdown()
        {
            if (_layout != null)
            {
                _layout.LayoutChanged -= OnLayoutChanged;
                _layout.Dispose();
                _layout = null;
            }

            if (_wiring != null)
            {
                _wiring.Death.DeathStateChanged -= OnDeathStateChanged;
            }

            if (_toggle != null)
            {
                _toggle.clicked -= ToggleExpanded;
                _toggle = null;
            }

            if (_autoAttackButton != null)
            {
                _autoAttackButton.clicked -= _onAutoAttackClicked;
                _autoAttackButton = null;
            }

            _autoAttackToggleView = null;
            _autoAttack?.Reset();

            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                _inputs[i]?.Detach();     // unregisters, releases any live pointer capture, drops presses in flight
                _animators[i]?.Reset();   // snaps the old tree's slot back to rest (harmless if that tree is detached)
                _animators[i] = null;
            }

            _toastState.Hide();
            if (_toast != null)
            {
                _toast.style.display = DisplayStyle.None;
                _toast = null;
            }

            DismissContextMenu();
            _menuView?.Dispose();   // removed from the old tree; the next wiring builds a new one
            _menuView = null;
            _menuSlot = -1;

            _tapCount = 0;
            _decisionCount = 0;
            _expandAnimator?.Dispose();
            _expandAnimator = null;
            _pipeline = null;
            _initialized = false;
            _safeAreaApplied = false;
            _serverLayoutPending = false;
            _localExpandPending = false;
        }

        /// <summary>The <see cref="Initialize"/> arguments, kept for the re-wire after disable / enable.</summary>
        private sealed class Wiring
        {
            public readonly ILocalActionBarView ServerBar;
            public readonly ILocalSkillStateView Skills;
            public readonly PotionClientCooldowns Potions;
            public readonly ILocalDeathStateView Death;
            public readonly ILocalTargetView Targets;
            public readonly ILocalPartyView Party;
            public readonly ILocalResourceView Resources;
            public readonly IItemDatabase Items;
            public readonly ISkillCastRequestSender SkillSender;
            public readonly ISkillCooldownPrediction SkillPrediction;
            public readonly IActionBarLayoutSender LayoutSender;
            public readonly IClientTickClock Clock;
            public readonly IReduceMotionSource ReduceMotion;
            public readonly IActionSlotPresentationSource Presentation;
            public readonly ILocalChatLineSink ChatLines;
            public readonly IMpBarFlashSink MpBarFlash;
            public readonly IBindingMenuCatalog BindingMenu;

            public Wiring(ILocalActionBarView serverBar, ILocalSkillStateView skills, PotionClientCooldowns potions,
                ILocalDeathStateView death, ILocalTargetView targets, ILocalPartyView party, ILocalResourceView resources,
                IItemDatabase items, ISkillCastRequestSender skillSender, ISkillCooldownPrediction skillPrediction,
                IActionBarLayoutSender layoutSender, IClientTickClock clock, IReduceMotionSource reduceMotion,
                IActionSlotPresentationSource presentation, ILocalChatLineSink chatLines, IMpBarFlashSink mpBarFlash,
                IBindingMenuCatalog bindingMenu)
            {
                BindingMenu = bindingMenu ?? throw new ArgumentNullException(nameof(bindingMenu));
                ChatLines = chatLines ?? throw new ArgumentNullException(nameof(chatLines));
                MpBarFlash = mpBarFlash ?? throw new ArgumentNullException(nameof(mpBarFlash));
                ServerBar = serverBar ?? throw new ArgumentNullException(nameof(serverBar));
                Skills = skills ?? throw new ArgumentNullException(nameof(skills));
                Potions = potions ?? throw new ArgumentNullException(nameof(potions));
                Death = death ?? throw new ArgumentNullException(nameof(death));
                Targets = targets ?? throw new ArgumentNullException(nameof(targets));
                Party = party ?? throw new ArgumentNullException(nameof(party));
                Resources = resources ?? throw new ArgumentNullException(nameof(resources));
                Items = items ?? throw new ArgumentNullException(nameof(items));
                SkillSender = skillSender ?? throw new ArgumentNullException(nameof(skillSender));
                SkillPrediction = skillPrediction ?? throw new ArgumentNullException(nameof(skillPrediction));
                LayoutSender = layoutSender ?? throw new ArgumentNullException(nameof(layoutSender));
                Clock = clock ?? throw new ArgumentNullException(nameof(clock));
                ReduceMotion = reduceMotion ?? throw new ArgumentNullException(nameof(reduceMotion));
                Presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
            }
        }
    }
}
