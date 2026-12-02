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
        private HarnessFeedbackLog _log;
        private Button _feedbackSlotButton;
        private Button _feedbackValueButton;
        private int _feedbackSlot = 1;   // S2 (QA AC-3)
        private int _feedbackIndex;
        private int _stockCycleIndex;
        private bool _swallowTransitionEnd;
        private int _arcLogFramesLeft;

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
                _senders, _clock, _reduceMotion, _presentation, _log, _log);
            _presenter.TapProcessed += (slot, decision) =>
                _log.Append($"Tap S{slot + 1} -> {decision.Kind} {decision.Feedback}");

            HookExpandedRowTransitions();
            PresetMixed();
            BuildButtons();
        }

        private void Update()
        {
            _potions?.Tick(Time.deltaTime);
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
        }

        private void RegisterPlaceholderArt()
        {
            Color[] skillColors =
            {
                new Color(0.75f, 0.30f, 0.25f), new Color(0.80f, 0.55f, 0.20f), new Color(0.35f, 0.60f, 0.30f),
                new Color(0.30f, 0.45f, 0.75f), new Color(0.55f, 0.35f, 0.70f), new Color(0.25f, 0.65f, 0.65f),
                new Color(0.70f, 0.70f, 0.30f), new Color(0.60f, 0.40f, 0.40f),
            };
            for (uint id = 1; id <= 8; id++)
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
        /// Two button pages (Story 007 / Story 007b), switched by the "Page" button at the top of each, so every column
        /// fits a 667 × 375 Game view at Scale 1x. The 007b page repeats the shared buttons its evidence rows use.
        /// </summary>
        private void BuildButtons()
        {
            VisualElement page007 = MakeButtonColumn();
            VisualElement page007b = MakeButtonColumn();
            page007b.style.display = DisplayStyle.None;
            page007.Add(MakeButton("Page: Story 007 → 007b", () => ShowPage(page007b, page007)));
            page007b.Add(MakeButton("Page: Story 007b → 007", () => ShowPage(page007, page007b)));

            AddStory007Buttons(page007);
            AddStory007bButtons(page007b);
            _docRoot.Add(page007);
            _docRoot.Add(page007b);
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
