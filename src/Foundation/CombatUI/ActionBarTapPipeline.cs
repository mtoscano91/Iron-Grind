using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Decides what an action bar tap or a server result does (Combat UI Story 006): runs the client pre-checks in GDD order
    /// (combat-ui.md CR-CUI-16, action-bar.md Blocked taps), sends the request (CR-CUI-17, consumable-use-system.md Rule 3
    /// Step 2), maps rejections to feedback (CR-CUI-18, action-bar.md Server rejections), keeps the once-per-cooldown memory,
    /// and debounces <c>SetActionBarLayout</c> (quick spec rules 4–5). The presenter (Story 007) only renders the returned
    /// <see cref="ActionBarTapDecision"/>.
    /// </summary>
    /// <remarks>
    /// All game state is read from the views; the only state kept here is the once-per-cooldown memory and the pending layout
    /// send. Not thread-safe; call from the main thread. <see cref="Tick"/> allocates nothing.
    /// </remarks>
    public sealed class ActionBarTapPipeline
    {
        /// <summary>Smallest allowed <c>LayoutSendDebounceMs</c> (quick spec Tuning Knobs).</summary>
        public const int LAYOUT_SEND_DEBOUNCE_MS_MIN = 100;

        /// <summary>Largest allowed <c>LayoutSendDebounceMs</c> (quick spec Tuning Knobs).</summary>
        public const int LAYOUT_SEND_DEBOUNCE_MS_MAX = 1000;

        private const int FIRST_EXPANDED_SLOT = 4;          // S5 (index 4) to S8 need the expanded row (CR-CUI-10)
        private const float MILLISECONDS_PER_SECOND = 1000f;

        private readonly ILocalActionBarView _bar;
        private readonly ILocalSkillStateView _skills;
        private readonly ILocalDeathStateView _death;
        private readonly ILocalTargetView _targets;
        private readonly ILocalPartyView _party;
        private readonly ILocalResourceView _resources;
        private readonly IItemDatabase _items;
        private readonly PotionClientCooldowns _potions;
        private readonly ISkillCastRequestSender _skillSender;
        private readonly ISkillCooldownPrediction _skillPrediction;
        private readonly IActionBarLayoutSender _layoutSender;
        private readonly float _debounceSeconds;

        private readonly Dictionary<SkillID, uint> _skillLinedExpiry =
            new Dictionary<SkillID, uint>(ActionBarLayout.SLOT_COUNT);
        private readonly bool[] _potionLined = new bool[PotionClientCooldowns.EFFECT_TYPE_COUNT];

        private ActionBarLayout _pendingLayout;
        private bool _layoutSendPending;
        private float _layoutSendRemaining;

        /// <summary>Creates the pipeline.</summary>
        /// <param name="bar">The local bar layout (slots and expanded flag).</param>
        /// <param name="skills">Skill unlock, cooldown, unlock level and target constraint.</param>
        /// <param name="death">The dead / respawning flag.</param>
        /// <param name="targets">Hostile, friendly and own entity ids.</param>
        /// <param name="party">Party membership (chat line vs toast; solo self-target).</param>
        /// <param name="resources">HP / MP for the potion "already full" check.</param>
        /// <param name="items">Potion <c>ConsumableData</c> (effect type).</param>
        /// <param name="potions">Potion timers, stock and the <c>UseItemRequest</c> path (Story 005).</param>
        /// <param name="skillSender">Sends <c>SkillCastRequest</c>.</param>
        /// <param name="skillPrediction">Writes / reverts the optimistic skill cooldown.</param>
        /// <param name="layoutSender">Sends <c>SetActionBarLayout</c>.</param>
        /// <param name="layoutSendDebounceMs">
        /// <c>LayoutSendDebounceMs</c>, from config (default 300), between <see cref="LAYOUT_SEND_DEBOUNCE_MS_MIN"/> and
        /// <see cref="LAYOUT_SEND_DEBOUNCE_MS_MAX"/> inclusive.
        /// </param>
        /// <exception cref="ArgumentNullException">Any dependency is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="layoutSendDebounceMs"/> is outside 100–1000.</exception>
        public ActionBarTapPipeline(ILocalActionBarView bar, ILocalSkillStateView skills, ILocalDeathStateView death,
            ILocalTargetView targets, ILocalPartyView party, ILocalResourceView resources, IItemDatabase items,
            PotionClientCooldowns potions, ISkillCastRequestSender skillSender, ISkillCooldownPrediction skillPrediction,
            IActionBarLayoutSender layoutSender, int layoutSendDebounceMs)
        {
            _bar = bar ?? throw new ArgumentNullException(nameof(bar));
            _skills = skills ?? throw new ArgumentNullException(nameof(skills));
            _death = death ?? throw new ArgumentNullException(nameof(death));
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _party = party ?? throw new ArgumentNullException(nameof(party));
            _resources = resources ?? throw new ArgumentNullException(nameof(resources));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _potions = potions ?? throw new ArgumentNullException(nameof(potions));
            _skillSender = skillSender ?? throw new ArgumentNullException(nameof(skillSender));
            _skillPrediction = skillPrediction ?? throw new ArgumentNullException(nameof(skillPrediction));
            _layoutSender = layoutSender ?? throw new ArgumentNullException(nameof(layoutSender));
            if (layoutSendDebounceMs < LAYOUT_SEND_DEBOUNCE_MS_MIN || layoutSendDebounceMs > LAYOUT_SEND_DEBOUNCE_MS_MAX)
            {
                throw new ArgumentOutOfRangeException(nameof(layoutSendDebounceMs), layoutSendDebounceMs,
                    "LayoutSendDebounceMs must be between 100 and 1000.");
            }

            _debounceSeconds = layoutSendDebounceMs / MILLISECONDS_PER_SECOND;
        }

        /// <summary>True while a debounced <c>SetActionBarLayout</c> is waiting to be sent.</summary>
        public bool IsLayoutSendPending => _layoutSendPending;

        /// <summary>
        /// Decides one tap on slot <paramref name="slotIndex"/> (0–7 = S1–S8). S5–S8 while collapsed → Ignored (CR-CUI-10).
        /// Each call is independent, so two taps in one frame each send their own request (EC-CUI-7).
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="slotIndex"/> is outside 0–7.</exception>
        public ActionBarTapDecision OnSlotTapped(int slotIndex, uint clientCurrentTick)
        {
            if (slotIndex < 0 || slotIndex >= ActionBarLayout.SLOT_COUNT)
            {
                throw new ArgumentOutOfRangeException(nameof(slotIndex), slotIndex, "Slot index must be 0-7.");
            }

            ActionBarLayout layout = _bar.Layout;
            if (slotIndex >= FIRST_EXPANDED_SLOT && !layout.BarIsExpanded)
            {
                return ActionBarTapDecision.Ignored;
            }

            ActionSlot slot = layout[slotIndex];
            switch (slot.Kind)
            {
                case ActionSlotKind.Skill:
                    return TapSkill(slot, clientCurrentTick);
                case ActionSlotKind.Potion:
                    return TapPotion(slot);
                default:
                    return Feedback(ActionBarFeedback.EmptySlotHint);
            }
        }

        /// <summary>
        /// <c>SkillCastResult</c> for <paramref name="skillId"/> (matched by skill, EC-CUI-9). Accepted → Silent. Rejected →
        /// the optimistic cooldown is reverted and <paramref name="code"/> maps to its CR-CUI-18 feedback.
        /// </summary>
        public ActionBarTapDecision OnSkillCastResult(SkillID skillId, bool accepted, SkillCastRejectionCode code)
        {
            if (accepted)
            {
                return Feedback(ActionBarFeedback.Silent);
            }

            _skillPrediction.Revert(skillId);
            switch (code)
            {
                case SkillCastRejectionCode.InvalidSkill:
                    UnityEngine.Debug.LogWarning($"[ActionBarTapPipeline] SkillCastResult InvalidSkill for skill {skillId.Value}.");
                    return Feedback(ActionBarFeedback.Silent);
                case SkillCastRejectionCode.SkillLocked:
                    return new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, ActionBarFeedback.LockedPulse, skillId,
                        ItemID.None, _skills.GetUnlockLevel(skillId));
                case SkillCastRejectionCode.OnCooldown:
                    return SkillCooldownLine(skillId);
                case SkillCastRejectionCode.InvalidTarget:
                    return Feedback(ActionBarFeedback.NoValidTarget, skillId);
                case SkillCastRejectionCode.OutOfRange:
                    return Feedback(ActionBarFeedback.OutOfRange, skillId);
                case SkillCastRejectionCode.InsufficientMana:
                    return Feedback(ActionBarFeedback.InsufficientManaFlash, skillId);
                case SkillCastRejectionCode.ServerError:
                    return Feedback(ActionBarFeedback.ServerErrorToast, skillId);
                case SkillCastRejectionCode.Silenced:
                    return Feedback(ActionBarFeedback.SilencedFlash, skillId);
                case SkillCastRejectionCode.CasterNotAlive:
                    return Feedback(ActionBarFeedback.Shake, skillId);
                default:
                    UnityEngine.Debug.LogWarning(
                        $"[ActionBarTapPipeline] SkillCastResult with unknown rejection code {(byte)code} for skill {skillId.Value}.");
                    return Feedback(ActionBarFeedback.ServerErrorToast, skillId);
            }
        }

        /// <summary>
        /// <c>UseItemRejected</c>: clears the potion prediction (<see cref="PotionClientCooldowns.OnRejected"/>) and maps
        /// <paramref name="reason"/> to its action-bar.md Server rejections feedback. Unknown request → Silent.
        /// </summary>
        public ActionBarTapDecision OnUseItemRejected(uint requestId, UseItemRejectedReason reason)
        {
            if (!_potions.OnRejected(requestId, reason, out ItemID itemId))
            {
                return Feedback(ActionBarFeedback.Silent);
            }

            switch (reason)
            {
                case UseItemRejectedReason.RejectedNoItem:
                    return Feedback(ActionBarFeedback.NoPotionsLeftToast, itemId);
                case UseItemRejectedReason.RejectedInvalidTarget:
                    return Feedback(ActionBarFeedback.NoMpToRestore, itemId);
                case UseItemRejectedReason.RejectedOnCooldown:
                    // An item removed from the database since the tap has no effect type → silent.
                    return TryGetEffectIndex(itemId, out int index)
                        ? PotionCooldownLine(index, itemId)
                        : Feedback(ActionBarFeedback.Silent);
                case UseItemRejectedReason.CharacterDead:
                    return Feedback(ActionBarFeedback.Shake, itemId);
                case UseItemRejectedReason.RejectedRateLimited:
                    return Feedback(ActionBarFeedback.Silent);
                default:   // RejectedInvalidItem, ServerError, any future code
                    return Feedback(ActionBarFeedback.SomethingWentWrong, itemId);
            }
        }

        /// <summary>
        /// A local bar edit (bind, clear, expand / collapse): stores <paramref name="layout"/> and restarts the debounce, so
        /// one <c>SetActionBarLayout</c> goes out <c>LayoutSendDebounceMs</c> after the last edit (quick spec rule 4).
        /// </summary>
        public void OnLocalLayoutEdited(in ActionBarLayout layout)
        {
            _pendingLayout = layout;
            _layoutSendPending = true;
            _layoutSendRemaining = _debounceSeconds;
        }

        /// <summary>A layout pushed by the server was applied: cancels any pending send and schedules nothing (rule 5).</summary>
        /// <param name="layout">The applied layout. Not used here (the presenter applies it); kept so both layout inputs read alike.</param>
        public void OnServerLayoutApplied(in ActionBarLayout layout)
        {
            _layoutSendPending = false;
            _layoutSendRemaining = 0f;
        }

        /// <summary>
        /// Advances the debounce by <paramref name="deltaSeconds"/>; sends the pending layout once when it elapses.
        /// A negative, NaN or infinite delta is ignored.
        /// </summary>
        public void Tick(float deltaSeconds)
        {
            if (!_layoutSendPending || !(deltaSeconds >= 0f) || float.IsInfinity(deltaSeconds))
            {
                return;
            }

            _layoutSendRemaining -= deltaSeconds;
            if (_layoutSendRemaining > 0f)
            {
                return;
            }

            _layoutSendPending = false;
            _layoutSendRemaining = 0f;
            _layoutSender.SendLayout(in _pendingLayout);
        }

        private ActionBarTapDecision TapSkill(ActionSlot slot, uint clientCurrentTick)
        {
            var skillId = new SkillID(slot.Id);
            bool isDead = _death.IsDeadOrRespawning;
            ActionSlotState state = ActionSlotStateModel.DeriveSkill(slot, _skills.IsUnlocked(skillId),
                _skills.HasCooldownData(skillId), _skills.GetCooldownExpiryTick(skillId), _skills.GetCooldownTicks(skillId),
                clientCurrentTick, isDead);

            if (state.BaseState == ActionSlotVisualState.Locked)
            {
                return new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, ActionBarFeedback.LockedPulse, skillId,
                    ItemID.None, _skills.GetUnlockLevel(skillId));
            }

            if (isDead)
            {
                return Feedback(ActionBarFeedback.Shake, skillId);
            }

            if (state.BaseState == ActionSlotVisualState.OnCooldown)
            {
                return SkillCooldownLine(skillId);
            }

            if (!TryResolveTarget(_skills.GetTargetConstraint(skillId), out uint targetId))
            {
                return Feedback(ActionBarFeedback.SelectTarget, skillId);
            }

            _skillSender.SendSkillCastRequest(skillId, targetId);
            int cooldownTicks = _skills.GetCooldownTicks(skillId);
            if (cooldownTicks > 0)
            {
                _skillPrediction.Predict(skillId, unchecked(clientCurrentTick + (uint)cooldownTicks));
            }

            return new ActionBarTapDecision(ActionBarTapDecisionKind.SentSkillCast, ActionBarFeedback.None, skillId,
                ItemID.None, 0);
        }

        private ActionBarTapDecision TapPotion(ActionSlot slot)
        {
            var itemId = new ItemID(slot.Id);
            if (_death.IsDeadOrRespawning)
            {
                return Feedback(ActionBarFeedback.Shake, itemId);
            }

            if (!_items.TryGetItem(itemId, out ItemDefinition item) || item == null || item.ConsumableData == null
                || !PotionClientCooldowns.TryGetEffectIndex(item.ConsumableData.EffectType, out int index))
            {
                UnityEngine.Debug.LogWarning($"[ActionBarTapPipeline] Potion slot item {itemId.RawValue} has no usable ConsumableData.");
                return Feedback(ActionBarFeedback.SomethingWentWrong, itemId);
            }

            EffectType effectType = item.ConsumableData.EffectType;
            if (_potions.GetCooldownRemaining(effectType) > 0f)
            {
                return PotionCooldownLine(index, itemId);
            }

            if (_potions.GetStock(itemId) <= 0)
            {
                return Feedback(ActionBarFeedback.NoPotionsLeft, itemId);
            }

            return TryRefuseFullResource(effectType, itemId, out ActionBarTapDecision refused)
                ? refused
                : SendPotion(index, itemId);
        }

        /// <summary>
        /// Rule 3 Step 1(b): HP potion at full HP → FullHp; MP potion with no MP pool (MaxMP ≤ 0, EC-14) → NoMpToRestore;
        /// MP potion at full MP → FullMp.
        /// </summary>
        private bool TryRefuseFullResource(EffectType effectType, ItemID itemId, out ActionBarTapDecision decision)
        {
            if (effectType == EffectType.RestoreHP && _resources.CurrentHP >= _resources.MaxHP)
            {
                decision = Feedback(ActionBarFeedback.FullHp, itemId);
                return true;
            }

            if (effectType == EffectType.RestoreMP && _resources.MaxMP <= 0)
            {
                decision = Feedback(ActionBarFeedback.NoMpToRestore, itemId);
                return true;
            }

            if (effectType == EffectType.RestoreMP && _resources.CurrentMP >= _resources.MaxMP)
            {
                decision = Feedback(ActionBarFeedback.FullMp, itemId);
                return true;
            }

            decision = default;
            return false;
        }

        private ActionBarTapDecision SendPotion(int index, ItemID itemId)
        {
            switch (_potions.TryUse(itemId))
            {
                case PotionUseOutcome.Sent:
                    _potionLined[index] = false;   // a new cooldown may write its line again
                    return new ActionBarTapDecision(ActionBarTapDecisionKind.SentUseItem, ActionBarFeedback.None,
                        SkillID.Invalid, itemId, 0);
                case PotionUseOutcome.OnCooldown:
                    // Safety net only: TapPotion already checked the type timer, so this needs a timer change in between.
                    return PotionCooldownLine(index, itemId);
                default:
                    // InvalidItem: e.g. CooldownSeconds 0 / NaN in the item data.
                    UnityEngine.Debug.LogWarning($"[ActionBarTapPipeline] TryUse refused potion {itemId.RawValue} as invalid.");
                    return Feedback(ActionBarFeedback.SomethingWentWrong, itemId);
            }
        }

        private bool TryResolveTarget(TargetConstraint constraint, out uint targetId)
        {
            switch (constraint)
            {
                case TargetConstraint.Self:
                    targetId = _targets.LocalPlayerEntityId;
                    return true;
                case TargetConstraint.SingleFriendly:
                    targetId = _targets.FriendlyTargetId;
                    if (targetId != 0u)
                    {
                        return true;
                    }

                    if (!_party.IsInParty)
                    {
                        targetId = _targets.LocalPlayerEntityId;   // solo: auto-select self (CR-CUI-16 check 6)
                        return true;
                    }

                    return false;
                case TargetConstraint.SingleHostile:
                    targetId = _targets.HostileTargetId;
                    return targetId != 0u;
                default:
                    UnityEngine.Debug.LogWarning($"[ActionBarTapPipeline] Unknown TargetConstraint {(byte)constraint}; cast refused.");
                    targetId = 0u;
                    return false;
            }
        }

        /// <remarks>
        /// Keyed by the skill's expiry tick: a new cooldown has a new expiry. After a <c>Revert</c> the expiry may be the old
        /// one (or 0 without data), so a server <c>OnCooldown</c> for the same cooldown stays silent — intended. The map gets
        /// one entry per skill ever tapped on cooldown (bounded by the class's skill count).
        /// </remarks>
        private ActionBarTapDecision SkillCooldownLine(SkillID skillId)
        {
            uint expiry = _skills.GetCooldownExpiryTick(skillId);
            if (_skillLinedExpiry.TryGetValue(skillId, out uint lined) && lined == expiry)
            {
                return Feedback(ActionBarFeedback.Silent, skillId);
            }

            _skillLinedExpiry[skillId] = expiry;
            return Feedback(CooldownFeedback(), skillId);
        }

        private ActionBarTapDecision PotionCooldownLine(int index, ItemID itemId)
        {
            if (_potionLined[index])
            {
                return Feedback(ActionBarFeedback.Silent, itemId);
            }

            _potionLined[index] = true;
            return Feedback(CooldownFeedback(), itemId);
        }

        private ActionBarFeedback CooldownFeedback() =>
            _party.IsInParty ? ActionBarFeedback.CooldownLine : ActionBarFeedback.CooldownToast;

        private bool TryGetEffectIndex(ItemID itemId, out int index)
        {
            index = -1;
            return _items.TryGetItem(itemId, out ItemDefinition item) && item != null && item.ConsumableData != null
                && PotionClientCooldowns.TryGetEffectIndex(item.ConsumableData.EffectType, out index);
        }

        private static ActionBarTapDecision Feedback(ActionBarFeedback feedback) =>
            new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, feedback, SkillID.Invalid, ItemID.None, 0);

        private static ActionBarTapDecision Feedback(ActionBarFeedback feedback, SkillID skillId) =>
            new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, feedback, skillId, ItemID.None, 0);

        private static ActionBarTapDecision Feedback(ActionBarFeedback feedback, ItemID itemId) =>
            new ActionBarTapDecision(ActionBarTapDecisionKind.Feedback, feedback, SkillID.Invalid, itemId, 0);
    }
}
