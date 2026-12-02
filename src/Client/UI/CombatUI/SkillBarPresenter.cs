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
    /// <para>Taps on S1–S8 are Story 007b; this story wires only the [+] / [−] toggle.</para>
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

        private Wiring _wiring;
        private VisualElement _root;
        private VisualElement _bar;
        private Button _toggle;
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
        /// <exception cref="ArgumentNullException">Any dependency is null.</exception>
        public void Initialize(ILocalActionBarView serverBar, ILocalSkillStateView skills, PotionClientCooldowns potions,
            ILocalDeathStateView death, ILocalTargetView targets, ILocalPartyView party, ILocalResourceView resources,
            IItemDatabase items, ISkillCastRequestSender skillSender, ISkillCooldownPrediction skillPrediction,
            IActionBarLayoutSender layoutSender, IClientTickClock clock, IReduceMotionSource reduceMotion,
            IActionSlotPresentationSource presentation)
        {
            var wiring = new Wiring(serverBar, skills, potions, death, targets, party, resources, items, skillSender,
                skillPrediction, layoutSender, clock, reduceMotion, presentation);
            Wire(wiring);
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
                RefreshSafeArea();
                DrainInputs();
                _pipeline.Tick(Time.unscaledDeltaTime);
                RenderSlots();
            }
        }

        private void Wire(Wiring wiring)
        {
            Shutdown();   // unsubscribes the previous wiring's views and tears down its tree hooks first

            _wiring = wiring;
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
            if (_root == null || _bar == null || expandedRow == null || _toggle == null)
            {
                throw new InvalidOperationException(
                    "[SkillBarPresenter] The UIDocument is missing CombatUI_Root, ActionBar, ExpandedRow or ExpandToggle " +
                    "(expected UI_ActionBar.uxml).");
            }

            _root.pickingMode = PickingMode.Ignore;
            _toggle.clicked += ToggleExpanded;
            _expandAnimator = new ExpandRowAnimator(expandedRow);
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

            public Wiring(ILocalActionBarView serverBar, ILocalSkillStateView skills, PotionClientCooldowns potions,
                ILocalDeathStateView death, ILocalTargetView targets, ILocalPartyView party, ILocalResourceView resources,
                IItemDatabase items, ISkillCastRequestSender skillSender, ISkillCooldownPrediction skillPrediction,
                IActionBarLayoutSender layoutSender, IClientTickClock clock, IReduceMotionSource reduceMotion,
                IActionSlotPresentationSource presentation)
            {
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
