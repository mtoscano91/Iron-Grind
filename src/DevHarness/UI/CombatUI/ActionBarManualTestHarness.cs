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
    /// Manual test harness for the action bar (Combat UI Story 007, AC-8): wires <see cref="SkillBarPresenter"/> to fake
    /// views and adds debug buttons (top-left) that reach every slot state, the arcs, expand / collapse (incl. a lost
    /// <see cref="TransitionEndEvent"/>), Reduce Motion, server layout pushes, the unknown-id placeholder, logs for rects
    /// (AC-1), arc fractions (AC-3), transition timings (AC-4) and a 600-frame profiler sample (AC-7).
    /// Story 007b (AC-7): mouse clicks / drags on the slots go through the real tap recognizer and pipeline; buttons fire
    /// each <see cref="ActionBarFeedback"/> value on a chosen slot, toggle solo / party, send a server
    /// <c>InsufficientMana</c> to a skill on two slots, and exercise the toast; an on-screen log (bottom-left) shows
    /// taps, requests, chat lines and MP bar flashes.
    /// </summary>
    /// <remarks>
    /// Potions are the real item assets (<c>Assets/data/items/consumables</c>, ids 29–34) loaded with the
    /// <c>AssetDatabase</c>; skills are fake ids 1–8 with flat-colour placeholder icons. Every preset resets skills, potion
    /// timers and stock first. Runs after the presenter each frame (<see cref="DefaultExecutionOrderAttribute"/>) so the
    /// profiler and arc samples read this frame's values. Editor only (DevHarness asmdef). Add it with
    /// Tools/HUD/Add Action Bar Test Harness.
    /// </remarks>
    [RequireComponent(typeof(SkillBarPresenter))]
    [DefaultExecutionOrder(100)]
    public sealed class ActionBarManualTestHarness : MonoBehaviour
    {
        private const uint HP_SMALL = 29u, HP_MEDIUM = 30u, HP_LARGE = 31u, MP_SMALL = 32u, MP_MEDIUM = 33u, MP_LARGE = 34u;
        private const uint UNKNOWN_SKILL = 999u;
        private const uint CLASS_SKILL_COUNT = 10u;   // Story 008: the menu lists 10 class skills
        private const uint UNKNOWN_ITEM = 9999u;
        private const int PROFILE_FRAMES = 600;
        private const int ARC_LOG_FRAMES = 60;
        private const int BURST_TOGGLES = 5;
        private const int BURST_SPACING_MS = 40;
        private const int FULL_STOCK = 12;
        private const string POTION_ASSET_FOLDER = "Assets/data/items/consumables";

        private static readonly uint[] PotionIds = { HP_SMALL, HP_MEDIUM, HP_LARGE, MP_SMALL, MP_MEDIUM, MP_LARGE };
        private static readonly int[] StockCycle = { FULL_STOCK, 1, 0 };
        private static readonly int[] ArcLogSlots = { 0, 2, 5, 6 };   // S1, S3, S6, S7 (QA AC-3)
        private const int FEEDBACK_UNLOCK_LEVEL = 12;
        private const int FIRE_ALL_SPACING_MS = 2500;   // toast 2 s + a gap
        private const int TWO_TOASTS_GAP_MS = 500;
        private const int NAME_RESTORE_DELAY_MS = 1000;
        private const int DELAYED_ACTION_MS = 3000;   // Story 008: time to open the menu before a push / zone exit
        private const int MENU_RECT_LOG_DELAY_MS = 150;   // Story 008: the open animation (120 ms) has ended and the menu is placed
        private const ActionBarFeedback UNKNOWN_FEEDBACK = (ActionBarFeedback)200;
        private const string LONG_SKILL_NAME = "Thunderous Whirlwind of the Ninefold Iron Grinder Ascendant";

        private static readonly ActionBarFeedback[] FeedbackValues = BuildFeedbackValues();

        private SkillBarPresenter _presenter;
        private VisualElement _docRoot;
        private HarnessServerBar _serverBar;
        private HarnessSkills _skills;
        private HarnessDeath _death;
        private HarnessClock _clock;
        private HarnessReduceMotion _reduceMotion;
        private HarnessPresentation _presentation;
        private HarnessSenders _senders;
        private IronGrind.ItemDatabase.ItemDatabase _items;
        private PotionClientCooldowns _potions;
        private HarnessWorld _world;
        private HarnessBindingMenuCatalog _catalog;
        private HarnessFeedbackLog _log;
        private Button _feedbackSlotButton;
        private Button _feedbackValueButton;
        private int _feedbackSlot = 1;   // S2 (QA AC-3)
        private int _feedbackIndex;
        private int _stockCycleIndex;
        private bool _swallowTransitionEnd;
        private int _arcLogFramesLeft;
        private bool _longSkillNames;

        private ProfilerRecorder _markerRecorder;
        private ProfilerRecorder _gcRecorder;
        private int _profileFramesLeft;
        private double _profileSumNs;
        private long _profileMaxNs;
        private long _gcSumBytes;
        private long _gcMaxBytes;
        private double _frameSumSeconds;

        private void Start()
        {
            _presenter = GetComponent<SkillBarPresenter>();
            _docRoot = GetComponent<UIDocument>().rootVisualElement;
            CreateFakes();
            RegisterPlaceholderArt();
            CreateFeedbackLog();

            _world = new HarnessWorld();
            _presenter.Initialize(_serverBar, _skills, _potions, _death, _world, _world, _world, _items, _senders, _senders,
                _senders, _clock, _reduceMotion, _presentation, _log, _log, _catalog);
            _autoAttack = new HarnessAutoAttack();
            _presenter.InitializeAutoAttack(_autoAttack, _senders);
            _presenter.AutoAttackTapped += outcome => _log.Append($"Auto-attack tap -> {outcome} (flag {_presenter.AutoAttack.IsOn})");
            HookBindingMenuLogs();
            _presenter.TapProcessed += (slot, decision) =>
                _log.Append($"Tap S{slot + 1} -> {decision.Kind} {decision.Feedback}");

            HookExpandedRowTransitions();
            PresetMixed();
            BuildButtons();
        }

        private void Update()
        {
            _potions?.Tick(Time.deltaTime);
            TickAutoBeat();
            UpdateNpcButton();
            SampleTogglePeak();
            SampleProfiler();
            SampleArcs();
        }

        private void OnDestroy()
        {
            _presentation?.Dispose();
            if (_markerRecorder.Valid) _markerRecorder.Dispose();
            if (_gcRecorder.Valid) _gcRecorder.Dispose();
        }

        private void CreateFakes()
        {
            _serverBar = new HarnessServerBar();
            _skills = new HarnessSkills();
            _death = new HarnessDeath();
            _clock = new HarnessClock();
            _reduceMotion = new HarnessReduceMotion();
            _presentation = new HarnessPresentation();
            _senders = new HarnessSenders();
            _items = LoadPotionDatabase();
            _potions = new PotionClientCooldowns(_items, _senders);
            _catalog = new HarnessBindingMenuCatalog(CLASS_SKILL_COUNT, PotionIds);
        }

        private void RegisterPlaceholderArt()
        {
            Color[] skillColors =
            {
                new Color(0.75f, 0.30f, 0.25f), new Color(0.80f, 0.55f, 0.20f), new Color(0.35f, 0.60f, 0.30f),
                new Color(0.30f, 0.45f, 0.75f), new Color(0.55f, 0.35f, 0.70f), new Color(0.25f, 0.65f, 0.65f),
                new Color(0.70f, 0.70f, 0.30f), new Color(0.60f, 0.40f, 0.40f), new Color(0.45f, 0.70f, 0.45f),
                new Color(0.50f, 0.50f, 0.85f),
            };
            for (uint id = 1; id <= CLASS_SKILL_COUNT; id++)
            {
                _presentation.AddSkill(id, skillColors[id - 1]);
            }

            var hp = new Color(0.85f, 0.20f, 0.20f);
            var mp = new Color(0.20f, 0.35f, 0.90f);
            _presentation.AddPotion(HP_SMALL, hp, "S");
            _presentation.AddPotion(HP_MEDIUM, hp, "M");
            _presentation.AddPotion(HP_LARGE, hp, "L");
            _presentation.AddPotion(MP_SMALL, mp, "S");
            _presentation.AddPotion(MP_MEDIUM, mp, "M");
            _presentation.AddPotion(MP_LARGE, mp, "L");
        }

        // ---- Presets -------------------------------------------------------------------------------------------

        /// <summary>Clears skill state, potion timers / pending requests, restocks every potion and syncs the stock cycle.</summary>
        private void ResetAll()
        {
            _skills.Clear();
            _potions.OnZoneEntry();
            foreach (uint id in PotionIds)
            {
                _potions.SetStock(new ItemID(id), FULL_STOCK);
            }

            _stockCycleIndex = 0;   // StockCycle[0] = FULL_STOCK: the next press gives 1
        }

        /// <summary>action-bar.md wireframe: skills, potions (stock 12 / 1 / 0), empty and locked, every look at once.</summary>
        private void PresetMixed()
        {
            ResetAll();
            _skills.SetUnlocked(new SkillID(8), false, 12);
            _skills.StartCooldown(new SkillID(2), _clock.CurrentTick, (int)(30 * NgoSharedSettings.TICK_RATE));
            _potions.SetStock(new ItemID(HP_MEDIUM), 1);
            _stockCycleIndex = 1;
            _potions.SetStock(new ItemID(MP_MEDIUM), 0);
            Push(Skill(1), Skill(2), Potion(HP_SMALL), Potion(HP_MEDIUM),
                Skill(3), Potion(MP_MEDIUM), ActionSlot.Empty, Skill(8), true);
        }

        /// <summary>QA AC-3: skill on S1, HP potions on S3 + S6 (shared timer), out-of-stock HP Medium on S7.</summary>
        private void PresetArcs()
        {
            ResetAll();
            _potions.SetStock(new ItemID(HP_MEDIUM), 0);
            _stockCycleIndex = 2;
            Push(Skill(1), ActionSlot.Empty, Potion(HP_SMALL), ActionSlot.Empty,
                ActionSlot.Empty, Potion(HP_LARGE), Potion(HP_MEDIUM), ActionSlot.Empty, true);
        }

        /// <summary>
        /// QA AC-3 in one press: the arcs preset, S1 on a 2 s cooldown and HP Small used (S3 + S6), then the arc log, so
        /// the timers are always running while it samples.
        /// </summary>
        private void StartArcsAndLog()
        {
            PresetArcs();
            _skills.StartCooldown(new SkillID(1), _clock.CurrentTick, (int)(2 * NgoSharedSettings.TICK_RATE));
            Debug.Log($"[ActionBarHarness] TryUse HP Small -> {_potions.TryUse(new ItemID(HP_SMALL))}");
            _arcLogFramesLeft = ARC_LOG_FRAMES;
        }

        /// <summary>QA AC-7: eight skills, all on a 30 s cooldown.</summary>
        private void PresetAllCooling()
        {
            ResetAll();
            uint tick = _clock.CurrentTick;
            for (uint id = 1; id <= 8; id++)
            {
                _skills.StartCooldown(new SkillID(id), tick, (int)(30 * NgoSharedSettings.TICK_RATE));
            }

            Push(Skill(1), Skill(2), Skill(3), Skill(4), Skill(5), Skill(6), Skill(7), Skill(8), true);
        }

        private void Push(ActionSlot s0, ActionSlot s1, ActionSlot s2, ActionSlot s3, ActionSlot s4, ActionSlot s5,
            ActionSlot s6, ActionSlot s7, bool expanded) =>
            _serverBar.Push(new ActionBarLayout(s0, s1, s2, s3, s4, s5, s6, s7, expanded));

        private void PushCurrentWith(int slotIndex, ActionSlot replacement, bool expanded)
        {
            ActionBarLayout l = _presenter.Layout.Layout;
            var slots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
            for (int i = 0; i < slots.Length; i++) slots[i] = i == slotIndex ? replacement : l[i];
            _serverBar.Push(new ActionBarLayout(slots, expanded));
        }

        private static ActionSlot Skill(uint id) => new ActionSlot(ActionSlotKind.Skill, id);

        private static ActionSlot Potion(uint id) => new ActionSlot(ActionSlotKind.Potion, id);

        // ---- Buttons -------------------------------------------------------------------------------------------

        /// <summary>
        /// Three button pages (Story 007 / 007b / 008), switched by the "Page" button at the top of each, so every column
        /// fits a 667 × 375 Game view at Scale 1x. The 007b and 008 pages repeat the shared buttons their evidence rows use.
        /// </summary>
        private void BuildButtons()
        {
            VisualElement page007 = MakeButtonColumn();
            VisualElement page007b = MakeButtonColumn();
            VisualElement page008 = MakeButtonColumn();
            page007b.style.display = DisplayStyle.None;
            page008.style.display = DisplayStyle.None;
            VisualElement page009 = MakeButtonColumn();
            page009.style.display = DisplayStyle.None;
            page007.Add(MakeButton("Page: Story 007 → 007b", () => ShowPage(page007b, page007)));
            page007b.Add(MakeButton("Page: Story 007b → 008", () => ShowPage(page008, page007b)));
            page008.Add(MakeButton("Page: Story 008 → 009", () => ShowPage(page009, page008)));
            page009.Add(MakeButton("Page: Story 009 → 007", () => ShowPage(page007, page009)));

            AddStory007Buttons(page007);
            AddStory007bButtons(page007b);
            AddStory008Buttons(page008);
            AddStory009Buttons(page009);
            _docRoot.Add(page007);
            _docRoot.Add(page007b);
            _docRoot.Add(page008);
            _docRoot.Add(page009);
            CreateNpcButton();

            // Keep the binding menu layer above the harness UI, as it is above the HUD in the game: the blocker must
            // catch taps on the buttons too.
            _presenter.BindingMenu?.Panel.parent?.BringToFront();
        }

        private static void ShowPage(VisualElement show, VisualElement hide)
        {
            show.style.display = DisplayStyle.Flex;
            hide.style.display = DisplayStyle.None;
        }

        private static VisualElement MakeButtonColumn() =>
            // Wraps into columns that end above y 248, clear of the bar (y 255-367 on the SE, Game view memory note).
            new VisualElement
            {
                style =
                {
                    position = Position.Absolute, left = 8, top = 8, maxHeight = 240,
                    flexDirection = FlexDirection.Column, flexWrap = Wrap.Wrap, alignContent = Align.FlexStart,
                },
                pickingMode = PickingMode.Ignore,
            };

        private void AddStory007Buttons(VisualElement column)
        {
            column.Add(MakeButton("Preset: mixed bar (AC-2)", PresetMixed));
            column.Add(MakeButton("Preset: arcs S1/S3+S6/S7 (AC-3)", PresetArcs));
            column.Add(MakeButton("Preset: 8 cooling down (AC-7)", PresetAllCooling));
            column.Add(MakeButton("S1 skill: 2 s cooldown", () =>
                _skills.StartCooldown(new SkillID(1), _clock.CurrentTick, (int)(2 * NgoSharedSettings.TICK_RATE))));
            column.Add(MakeButton("Use HP Small (shared HP timer)", () =>
                Debug.Log($"[ActionBarHarness] TryUse HP Small -> {_potions.TryUse(new ItemID(HP_SMALL))}")));
            column.Add(MakeButton("Use MP Small (shared MP timer)", () =>
                Debug.Log($"[ActionBarHarness] TryUse MP Small -> {_potions.TryUse(new ItemID(MP_SMALL))}")));
            column.Add(MakeButton("HP Medium stock: 12 / 1 / 0", CycleStock));
            column.Add(MakeButton("S8 skill: lock / unlock", ToggleLock));
            column.Add(MakeButton("Dead on / off", () => _death.Set(!_death.IsDeadOrRespawning)));
            column.Add(MakeButton("Reduce Motion on / off", ToggleReduceMotion));
            column.Add(MakeButton($"Toggle x{BURST_TOGGLES} in {BURST_TOGGLES * BURST_SPACING_MS} ms", ToggleBurst));
            column.Add(MakeButton("Server push: flip expanded", ServerFlipExpanded));
            column.Add(MakeButton("Collapse, server expand at 50 ms", CollapseThenServerExpand));
            column.Add(MakeButton("Collapse, swallow TransitionEnd", CollapseSwallowingTransitionEnd));
            column.Add(MakeButton("Unknown skill id on S1", () => PushCurrentWith(0, Skill(UNKNOWN_SKILL), _presenter.Layout.Layout.BarIsExpanded)));
            column.Add(MakeButton("Unknown potion id on S2", () => PushCurrentWith(1, Potion(UNKNOWN_ITEM), _presenter.Layout.Layout.BarIsExpanded)));
            column.Add(MakeButton("Log rects (AC-1)", LogRects));
            column.Add(MakeButton($"Arcs: start + log {ARC_LOG_FRAMES} frames (AC-3)", StartArcsAndLog));
            column.Add(MakeButton($"Profile {PROFILE_FRAMES} frames (AC-7)", StartProfile));
        }

        /// <summary>Story 007b: feedback, solo / party, server results, toasts, plus the shared buttons its rows use.</summary>
        private void AddStory007bButtons(VisualElement column)
        {
            column.Add(MakeButton("Preset: mixed bar (AC-2)", PresetMixed));
            column.Add(MakeButton("Dead on / off", () => _death.Set(!_death.IsDeadOrRespawning)));
            column.Add(MakeButton("Reduce Motion on / off", ToggleReduceMotion));
            column.Add(MakeButton($"Profile {PROFILE_FRAMES} frames (AC-7)", StartProfile));
            _feedbackSlotButton = MakeButton(FeedbackSlotLabel(), CycleFeedbackSlot);
            _feedbackValueButton = MakeButton(FeedbackValueLabel(), CycleFeedbackValue);
            column.Add(_feedbackSlotButton);
            column.Add(_feedbackValueButton);
            column.Add(MakeButton("007b Fire feedback", () => Fire(FeedbackValues[_feedbackIndex], _feedbackSlot)));
            column.Add(MakeButton($"007b Fire all ({FIRE_ALL_SPACING_MS / 1000f:F1} s apart)", FireAll));
            column.Add(MakeButton("007b Solo / party", ToggleParty));
            column.Add(MakeButton("007b Server InsufficientMana (S1+S3)", ServerInsufficientManaOnTwoSlots));
            column.Add(MakeButton("007b Server potion reject (S3+S6)", ServerPotionRejectOnTwoSlots));
            column.Add(MakeButton($"007b Two toasts {TWO_TOASTS_GAP_MS} ms apart", TwoToasts));
            column.Add(MakeButton("007b Long-name cooldown toast (S1)", () => CooldownToastWithName(LONG_SKILL_NAME)));
            column.Add(MakeButton("007b No-name cooldown toast (S1)", () => CooldownToastWithName(string.Empty)));
        }

        // ---- Story 009 -----------------------------------------------------------------------------------------

        private const int AUTO_BEAT_INTERVAL_MS = 1000;
        private const float NPC_BUTTON_HEIGHT_DP = 44f;
        private const float NPC_BUTTON_BOTTOM_COLLAPSED_DP = 60f;    // y 263-307 on the SE
        private const float NPC_BUTTON_BOTTOM_EXPANDED_DP = 120f;    // y 203-247 on the SE

        private HarnessAutoAttack _autoAttack;
        private bool _autoBeat;
        private float _nextBeatTime;
        private bool _townFlag;
        private Button _npcButton;
        private bool _npcRenderedExpanded;

        /// <summary>Story 009: auto-attack context fakes, Dead / Reduce Motion, expand and the town NPC button position rule.</summary>
        private void AddStory009Buttons(VisualElement column)
        {
            column.Add(MakeButton("009 Preset: mixed bar", PresetMixed));
            column.Add(MakeButton("009 Auto-attack: combat on / off", () =>
            {
                _autoAttack.InCombat = !_autoAttack.InCombat;
                _log.Append($"View InCombat = {_autoAttack.InCombat}");
            }));
            column.Add(MakeButton("009 Auto-attack: prohibited on / off", () =>
            {
                _autoAttack.Prohibited = !_autoAttack.Prohibited;
                _log.Append($"View Prohibited = {_autoAttack.Prohibited}");
            }));
            column.Add(MakeButton("009 Beat once", () =>
            {
                _autoAttack.Beat();
                _log.Append($"Beat #{_autoAttack.BeatSerial}");
            }));
            column.Add(MakeButton("009 Auto beat 1 s on / off", () =>
            {
                _autoBeat = !_autoBeat;
                _nextBeatTime = Time.time + AUTO_BEAT_INTERVAL_MS / 1000f;
                _log.Append($"Auto beat = {_autoBeat}");
            }));
            column.Add(MakeButton("Dead on / off", () => _death.Set(!_death.IsDeadOrRespawning)));
            column.Add(MakeButton("Reduce Motion on / off", ToggleReduceMotion));
            column.Add(MakeButton("Expand / collapse", _presenter.ToggleExpanded));
            column.Add(MakeButton("009 Town + NPC in range on / off", () =>
            {
                _townFlag = !_townFlag;
                _log.Append($"Town + NPC in range = {_townFlag}");
            }));
            column.Add(MakeButton("009 Log toggle + NPC rects (AC-1 / AC-5)", LogToggleRects));
            column.Add(MakeButton($"009 Profile {PROFILE_FRAMES} frames (toggle ON + auto beat)", StartProfile));
        }

        private float _togglePeak = 1f;

        /// <summary>
        /// Logs the highest toggle scale of each punch / pulse once it is back at 1.0 (AC-2 / AC-3 binary check: an 80 ms
        /// animation is too short to judge by eye). Sampled once per frame, so the logged peak can be a little under the
        /// curve's (punch 1.15, pulse 1.05).
        /// </summary>
        private void SampleTogglePeak()
        {
            AutoAttackToggleView toggle = _presenter != null ? _presenter.AutoAttackToggle : null;
            if (toggle == null)
            {
                return;
            }

            float scale = toggle.Scale;
            if (scale > 1f)
            {
                _togglePeak = Mathf.Max(_togglePeak, scale);
            }
            else if (_togglePeak > 1f)
            {
                _log.Append($"Toggle scale peak {_togglePeak:F3} (punch ≤ 1.150, pulse ≤ 1.050)");
                _togglePeak = 1f;
            }
        }

        private void TickAutoBeat()
        {
            if (_autoBeat && Time.time >= _nextBeatTime)
            {
                _nextBeatTime += AUTO_BEAT_INTERVAL_MS / 1000f;
                _autoAttack.Beat();
            }
        }

        /// <summary>
        /// NPC Interaction button stand-in (position rule only; the real button is not built yet): left-aligned in the bar,
        /// above the top skill row, 44 dp tall; moves up with the expanded row.
        /// </summary>
        private void CreateNpcButton()
        {
            VisualElement bar = _docRoot.Q<VisualElement>("ActionBar");
            _npcButton = new Button { text = "Shop" };
            _npcButton.style.position = Position.Absolute;
            _npcButton.style.left = 0;
            _npcButton.style.height = NPC_BUTTON_HEIGHT_DP;
            _npcButton.style.marginLeft = 0;
            _npcButton.style.marginRight = 0;
            _npcButton.style.marginTop = 0;
            _npcButton.style.marginBottom = 0;
            _npcButton.style.display = DisplayStyle.None;
            _npcRenderedExpanded = !_presenter.Layout.Layout.BarIsExpanded;
            bar.Add(_npcButton);
        }

        private void UpdateNpcButton()
        {
            if (_npcButton == null)
            {
                return;
            }

            DisplayStyle wanted = _townFlag ? DisplayStyle.Flex : DisplayStyle.None;
            if (_npcButton.style.display != wanted)
            {
                _npcButton.style.display = wanted;
            }

            bool expanded = _presenter.Layout.Layout.BarIsExpanded;
            if (expanded != _npcRenderedExpanded)
            {
                _npcRenderedExpanded = expanded;
                _npcButton.style.bottom = expanded ? NPC_BUTTON_BOTTOM_EXPANDED_DP : NPC_BUTTON_BOTTOM_COLLAPSED_DP;
            }
        }

        private void LogToggleRects()
        {
            Rect t = _docRoot.Q<Button>("AutoAttackToggle").worldBound;
            Rect n = _npcButton.worldBound;
            bool overlap = _npcButton.resolvedStyle.display != DisplayStyle.None && t.Overlaps(n);
            _log.Append($"expanded={_presenter.Layout.Layout.BarIsExpanded} toggle x {t.xMin:F0}-{t.xMax:F0} y {t.yMin:F0}-{t.yMax:F0}; " +
                        $"NPC x {n.xMin:F0}-{n.xMax:F0} y {n.yMin:F0}-{n.yMax:F0} shown={_townFlag}; overlap={overlap}");
        }

        // ---- Story 008 -----------------------------------------------------------------------------------------

        /// <summary>Story 008: binding menu presets, programmatic opens, server push / zone exit while open, rect log.</summary>
        private void AddStory008Buttons(VisualElement column)
        {
            column.Add(MakeButton("008 Preset: QA bag (HP S×12, HP M×1, MP M×0 on S6)", PresetBindingBag));
            column.Add(MakeButton("008 Bag: no potions", PresetEmptyBag));
            column.Add(MakeButton("008 Open menu on S1", () => OpenMenuOn(0)));
            column.Add(MakeButton("008 Open menu on S3", () => OpenMenuOn(2)));
            column.Add(MakeButton("008 Open menu on S6", () => OpenMenuOn(5)));
            column.Add(MakeButton("008 Open menu on S8", () => OpenMenuOn(7)));
            column.Add(MakeButton("008 Long skill names (59 chars)", ToggleLongSkillNames));
            // The open menu's blocker also covers these buttons, so every check that needs the menu open is delayed.
            column.Add(MakeButton($"008 Server push in {DELAYED_ACTION_MS / 1000} s (S5 = skill 1)", DelayedServerPush));
            column.Add(MakeButton($"008 Server collapse in {DELAYED_ACTION_MS / 1000} s", DelayedServerCollapse));
            column.Add(MakeButton($"008 Zone exit in {DELAYED_ACTION_MS / 1000} s", DelayedZoneExit));
            column.Add(MakeButton($"008 Log menu rect in {DELAYED_ACTION_MS / 1000} s (AC-4)", () =>
                Delayed("Menu rect log", LogMenuRect)));
            column.Add(MakeButton($"008 Profile in {DELAYED_ACTION_MS / 1000} s (AC-8)", () =>
                Delayed("Profile start", StartProfile)));
            column.Add(MakeButton("Dead on / off", () => _death.Set(!_death.IsDeadOrRespawning)));
            column.Add(MakeButton("Reduce Motion on / off", ToggleReduceMotion));
        }

        private void OpenMenuOn(int slotIndex)
        {
            if (slotIndex >= ActionBarLayout.SLOT_COUNT / 2 && !_presenter.Layout.Layout.BarIsExpanded)
            {
                _log.Append($"S{slotIndex + 1} is collapsed: no menu (expand the bar first)");
                return;
            }

            _presenter.OpenBindingMenu(slotIndex);
        }

        private void Delayed(string what, Action action)
        {
            _log.Append($"{what} in {DELAYED_ACTION_MS} ms: open the menu now");
            _docRoot.schedule.Execute(action).ExecuteLater(DELAYED_ACTION_MS);
        }

        private void DelayedServerCollapse() => Delayed("Server collapse", () =>
        {
            ActionBarLayout l = _presenter.Layout.Layout;
            _serverBar.Push(new ActionBarLayout(l[0], l[1], l[2], l[3], l[4], l[5], l[6], l[7], false));
            _log.Append($"Server push: collapsed; menu visible={_presenter.BindingMenu.IsVisible} " +
                        "(expected False when it was open on S5-S8)");
        });

        private void HookBindingMenuLogs()
        {
            _presenter.BindingMenuOpened += slot =>
            {
                _log.Append($"Binding menu opened on S{slot + 1}");
                _docRoot.schedule.Execute(LogMenuRect).ExecuteLater(MENU_RECT_LOG_DELAY_MS);   // after open + placement
            };
            _presenter.SlotBound += (slot, binding) => _log.Append($"S{slot + 1} bound to {Describe(binding)}");
            _presenter.OpenInventoryRequested += () => _log.Append("Open Inventory requested ([Open bag])");
        }

        private static string Describe(ActionSlot slot) =>
            slot.Kind == ActionSlotKind.Empty ? "Empty" : $"{slot.Kind} {slot.Id}";

        /// <summary>
        /// QA AC-2: HP Small ×12, HP Medium ×1, every other potion 0, MP Medium bound to S6; skills 9 and 10 locked
        /// (levels 20 / 24), skill 8 locked at 12, so the grid shows unlock order and locked cells.
        /// </summary>
        private void PresetBindingBag()
        {
            PresetMixed();
            foreach (uint id in PotionIds)
            {
                _potions.SetStock(new ItemID(id), 0);
            }

            _potions.SetStock(new ItemID(HP_SMALL), FULL_STOCK);
            _potions.SetStock(new ItemID(HP_MEDIUM), 1);
            _skills.SetUnlocked(new SkillID(9), false, 20);
            _skills.SetUnlocked(new SkillID(10), false, 24);
            _skills.SetUnlocked(new SkillID(3), true, 30);   // unlocked but listed late: sort is by unlock level
            _log.Append("Preset: QA bag (HP S 12, HP M 1, MP M 0 on S6; skill 3 at Lv 30)");
        }

        private void PresetEmptyBag()
        {
            PresetMixed();
            foreach (uint id in PotionIds)
            {
                _potions.SetStock(new ItemID(id), 0);
            }

            Push(Skill(1), Skill(2), ActionSlot.Empty, Skill(4), Skill(3), Skill(5), ActionSlot.Empty, Skill(8), true);
            _log.Append("Preset: empty bag, no potion on the bar");
        }

        private void ToggleLongSkillNames()
        {
            _longSkillNames = !_longSkillNames;
            for (uint id = 1; id <= CLASS_SKILL_COUNT; id++)
            {
                _presentation.SetSkillName(id, _longSkillNames ? LONG_SKILL_NAME : null);
            }

            _log.Append($"Long skill names {(_longSkillNames ? "on" : "off")} (select a skill to see the caption wrap)");
        }

        private void DelayedServerPush()
        {
            _log.Append($"Server push in {DELAYED_ACTION_MS} ms: open the menu now");
            _docRoot.schedule.Execute(() =>
            {
                PushCurrentWith(4, Skill(1), true);
                _log.Append("Server push: S5 = skill 1 (expanded)");
            }).ExecuteLater(DELAYED_ACTION_MS);
        }

        private void DelayedZoneExit()
        {
            _log.Append($"Zone exit in {DELAYED_ACTION_MS} ms: open the menu now");
            _docRoot.schedule.Execute(() =>
            {
                _presenter.OnZoneExit();
                BindingMenuView menu = _presenter.BindingMenu;
                _log.Append($"OnZoneExit: menu visible={menu.IsVisible}, blocker picking={menu.Blocker.pickingMode} " +
                            "(expected False / Ignore)");
            }).ExecuteLater(DELAYED_ACTION_MS);
        }

        private void LogMenuRect()
        {
            BindingMenuView menu = _presenter.BindingMenu;
            Rect panel = menu.Panel.worldBound;
            Rect sa = Screen.safeArea;
            IPanel uiPanel = menu.Panel.panel;
            Vector2 tl = RuntimePanelUtils.ScreenToPanel(uiPanel, new Vector2(sa.xMin, Screen.height - sa.yMax));
            Vector2 br = RuntimePanelUtils.ScreenToPanel(uiPanel, new Vector2(sa.xMax, Screen.height - sa.yMin));
            Rect safe = Rect.MinMaxRect(tl.x + SkillBarConstants.MENU_EDGE_MARGIN_DP, tl.y + SkillBarConstants.MENU_EDGE_MARGIN_DP,
                br.x - SkillBarConstants.MENU_EDGE_MARGIN_DP, br.y - SkillBarConstants.MENU_EDGE_MARGIN_DP);
            bool inside = panel.xMin >= safe.xMin - 0.5f && panel.yMin >= safe.yMin - 0.5f
                          && panel.xMax <= safe.xMax + 0.5f && panel.yMax <= safe.yMax + 0.5f;
            _log.Append($"Menu {panel} visible={menu.IsVisible}; safe+8 {safe}; inside={inside}");
        }

        // ---- Story 007b ----------------------------------------------------------------------------------------

        private void CreateFeedbackLog()
        {
            var label = new Label
            {
                pickingMode = PickingMode.Ignore,
                style =
                {
                    position = Position.Absolute, left = 8, bottom = 8, width = 340, fontSize = 11,
                    whiteSpace = WhiteSpace.Normal, color = new Color(0.9f, 0.9f, 0.85f),
                    backgroundColor = new Color(0f, 0f, 0f, 0.55f),
                },
            };
            _docRoot.Add(label);
            _log = new HarnessFeedbackLog(label);
            _senders.Log = _log;
        }

        private string FeedbackSlotLabel() => $"007b Feedback slot: S{_feedbackSlot + 1}";

        private string FeedbackValueLabel()
        {
            ActionBarFeedback value = FeedbackValues[_feedbackIndex];
            string name = value == UNKNOWN_FEEDBACK ? "unknown (200)" : value.ToString();
            return $"007b Feedback: {name}";
        }

        private void CycleFeedbackSlot()
        {
            _feedbackSlot = (_feedbackSlot + 1) % ActionBarLayout.SLOT_COUNT;
            _feedbackSlotButton.text = FeedbackSlotLabel();
        }

        private void CycleFeedbackValue()
        {
            _feedbackIndex = (_feedbackIndex + 1) % FeedbackValues.Length;
            _feedbackValueButton.text = FeedbackValueLabel();
        }

        /// <summary>Renders <paramref name="feedback"/> on <paramref name="slotIndex"/>, with that slot's skill / potion id.</summary>
        private void Fire(ActionBarFeedback feedback, int slotIndex)
        {
            ActionSlot slot = _presenter.Layout.Layout[slotIndex];
            SkillID skill = slot.Kind == ActionSlotKind.Skill ? new SkillID(slot.Id) : SkillID.Invalid;
            ItemID item = slot.Kind == ActionSlotKind.Potion ? new ItemID(slot.Id) : ItemID.None;
            _log.Append($"Fire {feedback} on S{slotIndex + 1} (reduce motion {_reduceMotion.IsReduceMotionOn}, party {_world.IsInParty})");
            _presenter.ShowFeedback(
                new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, feedback, skill, item, FEEDBACK_UNLOCK_LEVEL),
                slotIndex);
        }

        private void FireAll()
        {
            for (int i = 0; i < FeedbackValues.Length; i++)
            {
                ActionBarFeedback value = FeedbackValues[i];
                int slot = _feedbackSlot;
                _docRoot.schedule.Execute(() => Fire(value, slot)).ExecuteLater(i * FIRE_ALL_SPACING_MS);
            }
        }

        private void ToggleParty()
        {
            _world.IsInParty = !_world.IsInParty;
            _log.Append($"In party = {_world.IsInParty} (cooldown taps: {(_world.IsInParty ? "chat line" : "toast")})");
        }

        /// <summary>QA AC-2: skill 1 on S1 and S3; a server InsufficientMana flashes both slots, one MP bar flash.</summary>
        private void ServerInsufficientManaOnTwoSlots()
        {
            ActionBarLayout l = _presenter.Layout.Layout;
            Push(Skill(1), l[1], Skill(1), l[3], l[4], l[5], l[6], l[7], l.BarIsExpanded);
            _log.Append("Server SkillCastResult skill 1 InsufficientMana");
            _presenter.OnSkillCastResult(new SkillID(1), false, SkillCastRejectionCode.InsufficientMana);
        }

        /// <summary>
        /// QA AC-2 potion: HP Small on S3 and S6, a real <c>TryUse</c> (request sent), then a server
        /// <c>UseItemRejected</c> / <c>CharacterDead</c> for that request → both S3 and S6 show the red outline, the shared HP timer clears.
        /// </summary>
        private void ServerPotionRejectOnTwoSlots()
        {
            ActionBarLayout l = _presenter.Layout.Layout;
            Push(l[0], l[1], Potion(HP_SMALL), l[3], l[4], Potion(HP_SMALL), l[6], l[7], true);
            _potions.OnZoneEntry();   // request ids restart at 1 and no timer is running
            _potions.SetStock(new ItemID(HP_SMALL), FULL_STOCK);
            PotionUseOutcome outcome = _potions.TryUse(new ItemID(HP_SMALL));
            const uint FIRST_REQUEST_ID = 1u;
            _log.Append($"TryUse HP Small -> {outcome}; server UseItemRejected #{FIRST_REQUEST_ID} CharacterDead");
            _presenter.OnUseItemRejected(FIRST_REQUEST_ID, UseItemRejectedReason.CharacterDead);
        }

        /// <summary>QA AC-5: the second toast replaces the first and lasts the full duration.</summary>
        private void TwoToasts()
        {
            Fire(ActionBarFeedback.SelectTarget, _feedbackSlot);
            _docRoot.schedule.Execute(() => Fire(ActionBarFeedback.ServerErrorToast, _feedbackSlot))
                .ExecuteLater(TWO_TOASTS_GAP_MS);
        }

        /// <summary>QA AC-4 / AC-5: skill 1 on S1 with <paramref name="name"/> (long → wraps; empty → fallback string).</summary>
        private void CooldownToastWithName(string name)
        {
            ActionBarLayout l = _presenter.Layout.Layout;
            Push(Skill(1), l[1], l[2], l[3], l[4], l[5], l[6], l[7], l.BarIsExpanded);
            _presentation.SetSkillName(1, name);
            Fire(ActionBarFeedback.CooldownToast, 0);
            // The name is read when the decision renders (next Update); restore it well after that, even on a slow frame.
            _docRoot.schedule.Execute(() => _presentation.SetSkillName(1, null)).ExecuteLater(NAME_RESTORE_DELAY_MS);
        }

        private static ActionBarFeedback[] BuildFeedbackValues()
        {
            var values = new List<ActionBarFeedback>((ActionBarFeedback[])Enum.GetValues(typeof(ActionBarFeedback)));
            values.Add(UNKNOWN_FEEDBACK);
            return values.ToArray();
        }

        private void CycleStock()
        {
            _stockCycleIndex = (_stockCycleIndex + 1) % StockCycle.Length;
            _potions.SetStock(new ItemID(HP_MEDIUM), StockCycle[_stockCycleIndex]);
            Debug.Log($"[ActionBarHarness] HP Medium stock = {StockCycle[_stockCycleIndex]}");
        }

        private void ToggleLock()
        {
            var id = new SkillID(8);
            _skills.SetUnlocked(id, !_skills.IsUnlocked(id), 12);
        }

        private void ToggleReduceMotion()
        {
            _reduceMotion.IsReduceMotionOn = !_reduceMotion.IsReduceMotionOn;
            Debug.Log($"[ActionBarHarness] Reduce Motion = {_reduceMotion.IsReduceMotionOn}");
        }

        /// <summary>QA AC-4: five toggles 40 ms apart → exactly one SetActionBarLayout, carrying the final flag.</summary>
        private void ToggleBurst()
        {
            int sentBefore = _senders.LayoutSendCount;
            for (int i = 0; i < BURST_TOGGLES; i++)
            {
                _docRoot.schedule.Execute(_presenter.ToggleExpanded).ExecuteLater(i * BURST_SPACING_MS);
            }

            _docRoot.schedule.Execute(() =>
                Debug.Log($"[ActionBarHarness] Burst done: {_senders.LayoutSendCount - sentBefore} SetActionBarLayout sent " +
                          $"(expected 1), final expanded={_presenter.Layout.Layout.BarIsExpanded}."))
                .ExecuteLater(BURST_TOGGLES * BURST_SPACING_MS + _presenter.Settings.LayoutSendDebounceMs + 200);
        }

        private void ServerFlipExpanded()
        {
            ActionBarLayout l = _presenter.Layout.Layout;
            _serverBar.Push(new ActionBarLayout(l[0], l[1], l[2], l[3], l[4], l[5], l[6], l[7], !l.BarIsExpanded));
        }

        /// <summary>
        /// Local collapse, then a server push with expanded = true 50 ms later. Expected 2 frames after the push: 0
        /// SetActionBarLayout sent (the push cancels the pending send), row expanded and visible, collapse not pending.
        /// </summary>
        private void CollapseThenServerExpand()
        {
            if (!_presenter.Layout.Layout.BarIsExpanded) _presenter.ToggleExpanded();   // start from expanded
            int sentBefore = _senders.LayoutSendCount;
            _presenter.ToggleExpanded();

            _docRoot.schedule.Execute(() =>
            {
                ActionBarLayout l = _presenter.Layout.Layout;
                _serverBar.Push(new ActionBarLayout(l[0], l[1], l[2], l[3], l[4], l[5], l[6], l[7], true));
                int pushFrame = Time.frameCount;
                IVisualElementScheduledItem check = null;
                check = _docRoot.schedule.Execute(() =>
                {
                    if (Time.frameCount < pushFrame + 2) return;
                    check.Pause();
                    VisualElement row = _docRoot.Q<VisualElement>("ExpandedRow");
                    Debug.Log($"[ActionBarHarness] After server push: sends {_senders.LayoutSendCount - sentBefore} (expected 0), " +
                              $"expanded={_presenter.ExpandAnimator.IsExpanded}, display={row.resolvedStyle.display}, " +
                              $"collapsePending={_presenter.ExpandAnimator.IsCollapsePending} (expected True / Flex / False).");
                }).Every(0);
            }).ExecuteLater(50);
        }

        /// <summary>
        /// EC-CUI-5 guard: swallows the row's TransitionEndEvent (stopped at the bar during trickle-down), then collapses.
        /// Expected: the row is hidden after the collapse duration + guard slack anyway, collapse not pending.
        /// </summary>
        private void CollapseSwallowingTransitionEnd()
        {
            if (!_presenter.Layout.Layout.BarIsExpanded)
            {
                Debug.Log("[ActionBarHarness] Expand first, then press this again.");
                return;
            }

            _swallowTransitionEnd = true;
            _presenter.ToggleExpanded();
            int wait = _presenter.Settings.CollapseAnimationDurationMs + SkillBarConstants.COLLAPSE_GUARD_SLACK_MS + 100;
            _docRoot.schedule.Execute(() =>
            {
                _swallowTransitionEnd = false;
                VisualElement row = _docRoot.Q<VisualElement>("ExpandedRow");
                Debug.Log($"[ActionBarHarness] Lost TransitionEnd: display={row.resolvedStyle.display}, " +
                          $"collapsePending={_presenter.ExpandAnimator.IsCollapsePending} (expected None / False).");
            }).ExecuteLater(wait);
        }

        /// <summary>AC-4 timings: logs transition start / end on the expanded row (and swallows the end when asked).</summary>
        private void HookExpandedRowTransitions()
        {
            VisualElement bar = _docRoot.Q<VisualElement>("ActionBar");
            VisualElement row = _docRoot.Q<VisualElement>("ExpandedRow");
            bar.RegisterCallback<TransitionEndEvent>(evt =>
            {
                if (_swallowTransitionEnd && evt.target == row)
                {
                    evt.StopPropagation();
                    Debug.Log("[ActionBarHarness] Swallowed ExpandedRow TransitionEndEvent.");
                }
            }, TrickleDown.TrickleDown);
            row.RegisterCallback<TransitionRunEvent>(evt =>
            {
                if (evt.target == row)
                    Debug.Log($"[ActionBarHarness] ExpandedRow transition run at {Time.realtimeSinceStartup * 1000f:F0} ms " +
                              $"(opacity target {row.style.opacity.value:F1}).");
            });
            row.RegisterCallback<TransitionEndEvent>(evt =>
            {
                if (evt.target == row)
                    Debug.Log($"[ActionBarHarness] ExpandedRow transition end at {Time.realtimeSinceStartup * 1000f:F0} ms.");
            });
        }

        private void LogRects()
        {
            var lines = new System.Text.StringBuilder("[ActionBarHarness] Rects (panel units = dp at ConstantPixelSize; " +
                $"expanded={_presenter.Layout.Layout.BarIsExpanded} — S5-S8 only valid when expanded): ");
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Rect r = _presenter.GetSlotView(i).Root.worldBound;
                lines.Append($"S{i + 1} x {r.xMin:F0}-{r.xMax:F0} y {r.yMin:F0}-{r.yMax:F0}; ");
            }

            Rect t = _docRoot.Q<Button>("ExpandToggle").worldBound;
            PanelSettings ps = GetComponent<UIDocument>().panelSettings;
            lines.Append($"[+] x {t.xMin:F0}-{t.xMax:F0} y {t.yMin:F0}-{t.yMax:F0}; ");
            lines.Append($"panel {_docRoot.worldBound.width:F0}x{_docRoot.worldBound.height:F0}; screen {Screen.width}x{Screen.height}; " +
                         $"safeArea {Screen.safeArea}; sortingOrder {(ps != null ? ps.sortingOrder : -1)} (expected 1); " +
                         $"ZONE_E_WIDTH_DP {SkillBarConstants.ZONE_E_WIDTH_DP}.");
            Debug.Log(lines.ToString());
        }

        private void SampleArcs()
        {
            if (_arcLogFramesLeft <= 0)
            {
                return;
            }

            _arcLogFramesLeft--;
            var line = new System.Text.StringBuilder($"[ActionBarHarness] Arc t={Time.time:F3} tick={_clock.CurrentTick}:");
            foreach (int i in ArcLogSlots)
            {
                CooldownArcElement arc = _presenter.GetSlotView(i).Arc;
                line.Append($" S{i + 1}={arc.Fraction:F4}{(arc.resolvedStyle.display == DisplayStyle.None ? "(hidden)" : "")}");
            }

            Debug.Log(line.ToString());
        }

        private void StartProfile()
        {
            if (_markerRecorder.Valid) _markerRecorder.Dispose();
            if (_gcRecorder.Valid) _gcRecorder.Dispose();
            _markerRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, SkillBarPresenter.PROFILER_MARKER_NAME);
            _gcRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            _profileFramesLeft = PROFILE_FRAMES;
            _profileSumNs = 0;
            _profileMaxNs = 0;
            _gcSumBytes = 0;
            _gcMaxBytes = 0;
            _frameSumSeconds = 0;
            Debug.Log($"[ActionBarHarness] Profiling '{SkillBarPresenter.PROFILER_MARKER_NAME}' for {PROFILE_FRAMES} frames...");
        }

        private void SampleProfiler()
        {
            if (_profileFramesLeft <= 0 || !_markerRecorder.Valid)
            {
                return;
            }

            long ns = _markerRecorder.LastValue;
            _profileSumNs += ns;
            if (ns > _profileMaxNs) _profileMaxNs = ns;
            long gc = _gcRecorder.Valid ? _gcRecorder.LastValue : -1;
            _gcSumBytes += gc;
            if (gc > _gcMaxBytes) _gcMaxBytes = gc;
            _frameSumSeconds += Time.unscaledDeltaTime;
            if (--_profileFramesLeft > 0)
            {
                return;
            }

            Debug.Log($"[ActionBarHarness] {SkillBarPresenter.PROFILER_MARKER_NAME}: avg {_profileSumNs / PROFILE_FRAMES / 1e6:F4} ms, " +
                      $"max {_profileMaxNs / 1e6:F4} ms over {PROFILE_FRAMES} frames (budget 0.3 ms). " +
                      $"Frame time avg {_frameSumSeconds / PROFILE_FRAMES * 1000.0:F2} ms. " +
                      $"GC Allocated In Frame (whole frame, Editor + harness included) avg {_gcSumBytes / PROFILE_FRAMES} B, max {_gcMaxBytes} B — " +
                      "check the presenter marker and the UI Toolkit repaint rows in the Profiler GC Alloc column (budget 0 B).");
            _markerRecorder.Dispose();
            _gcRecorder.Dispose();
        }

        private static IronGrind.ItemDatabase.ItemDatabase LoadPotionDatabase()
        {
            var records = new List<ItemDefinition>();
#if UNITY_EDITOR
            foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:ItemDefinition", new[] { POTION_ASSET_FOLDER }))
            {
                var def = UnityEditor.AssetDatabase.LoadAssetAtPath<ItemDefinition>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                if (def != null && def.ConsumableData != null) records.Add(def);
            }
#endif
            var db = new IronGrind.ItemDatabase.ItemDatabase();
            db.Initialize(records);
            Debug.Log($"[ActionBarHarness] Loaded {records.Count} potion definitions from {POTION_ASSET_FOLDER}.");
            return db;
        }

        private static Button MakeButton(string label, Action onClick)
        {
            var button = new Button(onClick) { text = label };
            button.style.marginBottom = 4;
            button.style.marginRight = 4;
            button.style.paddingLeft = 8;
            button.style.paddingRight = 8;
            button.style.paddingTop = 4;
            button.style.paddingBottom = 4;
            button.style.fontSize = 12;
            return button;
        }
    }
}
