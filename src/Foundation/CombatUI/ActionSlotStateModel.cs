using System;
using IronGrind.CharacterStats;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Derives the state of each action bar slot from the layout and the local view inputs (combat-ui.md States and
    /// Transitions; Combat UI Story 004). Static, pure (no logging, no stored state) and allocation-free.
    /// </summary>
    /// <example>
    /// <code>
    /// Span&lt;ActionSlotState&gt; states = stackalloc ActionSlotState[ActionBarLayout.SLOT_COUNT];
    /// ActionSlotStateModel.Fill(bar.Layout, skills, potions, death, items, nowTick, states);
    /// </code>
    /// </example>
    public static class ActionSlotStateModel
    {
        /// <summary>
        /// State of a skill slot. Not unlocked: Locked (no fraction). No cooldown data yet: Ready (CR-CUI-20, EC-CUI-4).
        /// Otherwise OnCooldown while the F-CUI-1 fraction is above 0, else Ready (a wrap trips
        /// <see cref="ActionSlotState.WrapWarning"/> and is Ready). <paramref name="isDead"/> sets State to Disabled.
        /// </summary>
        public static ActionSlotState DeriveSkill(ActionSlot slot, bool isUnlocked, bool hasCooldownData,
            uint cooldownExpiryTick, int cooldownTicks, uint clientCurrentTick, bool isDead)
        {
            ActionSlotVisualState baseState;
            float fraction = 0f;
            int countdown = 0;
            bool wrap = false;

            if (!isUnlocked)
            {
                baseState = ActionSlotVisualState.Locked;
            }
            else if (!hasCooldownData)
            {
                baseState = ActionSlotVisualState.Ready;
            }
            else
            {
                long remaining = CooldownFraction.SkillRemainingTicks(cooldownExpiryTick, clientCurrentTick);
                fraction = CooldownFraction.SkillFromRemaining(remaining, cooldownTicks, out wrap);
                if (fraction > 0f)
                {
                    baseState = ActionSlotVisualState.OnCooldown;
                    countdown = CooldownFraction.SkillCountdownSeconds(remaining);
                }
                else
                {
                    baseState = ActionSlotVisualState.Ready;
                }
            }

            return Build(slot, baseState, fraction, countdown, wrap, isDead);
        }

        /// <summary>
        /// State of a potion slot. The timer is running when the potion fraction is above 0; stock above 0 gives
        /// Ready / OnCooldown, otherwise OutOfStock / OutOfStockOnCooldown.
        /// </summary>
        public static ActionSlotState DerivePotion(ActionSlot slot, int stock, float cooldownRemaining,
            float cooldownDurationAtUse, bool isDead)
        {
            float fraction = CooldownFraction.Potion(cooldownRemaining, cooldownDurationAtUse);
            bool timer = fraction > 0f;
            int countdown = timer ? CooldownFraction.PotionCountdownSeconds(cooldownRemaining) : 0;

            ActionSlotVisualState baseState;
            if (stock > 0)
            {
                baseState = timer ? ActionSlotVisualState.OnCooldown : ActionSlotVisualState.Ready;
            }
            else
            {
                baseState = timer ? ActionSlotVisualState.OutOfStockOnCooldown : ActionSlotVisualState.OutOfStock;
            }

            return Build(slot, baseState, fraction, countdown, false, isDead);
        }

        /// <summary>
        /// Fills <paramref name="destination"/> with the state of all eight slots.
        /// A potion whose item is missing from <paramref name="items"/> or has no <see cref="ConsumableData"/> uses the stock
        /// from the view and no cooldown (its effect type is unknown). A slot with an unknown kind is treated as Empty.
        /// </summary>
        /// <exception cref="ArgumentException"><paramref name="destination"/> is not exactly 8 long.</exception>
        public static void Fill(in ActionBarLayout layout, ILocalSkillStateView skills, ILocalPotionStateView potions,
            ILocalDeathStateView death, IItemDatabase items, uint clientCurrentTick,
            Span<ActionSlotState> destination)
        {
            if (destination.Length != ActionBarLayout.SLOT_COUNT)
            {
                throw new ArgumentException("Destination must hold exactly 8 slot states.", nameof(destination));
            }

            bool isDead = death.IsDeadOrRespawning;
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                ActionSlot slot = layout[i];
                switch (slot.Kind)
                {
                    case ActionSlotKind.Skill:
                    {
                        var skillId = new SkillID(slot.Id);
                        destination[i] = DeriveSkill(slot, skills.IsUnlocked(skillId), skills.HasCooldownData(skillId),
                            skills.GetCooldownExpiryTick(skillId), skills.GetCooldownTicks(skillId),
                            clientCurrentTick, isDead);
                        break;
                    }

                    case ActionSlotKind.Potion:
                    {
                        var itemId = new ItemID(slot.Id);
                        int stock = potions.GetStock(itemId);
                        float remaining = 0f;
                        float duration = 0f;
                        if (items.TryGetItem(itemId, out ItemDefinition item) && item != null
                            && item.ConsumableData != null)
                        {
                            EffectType effect = item.ConsumableData.EffectType;
                            remaining = potions.GetCooldownRemaining(effect);
                            duration = potions.GetCooldownDurationAtUse(effect);
                        }

                        destination[i] = DerivePotion(slot, stock, remaining, duration, isDead);
                        break;
                    }

                    default:
                        destination[i] = Build(slot, ActionSlotVisualState.Empty, 0f, 0, false, isDead);
                        break;
                }
            }
        }

        private static ActionSlotState Build(ActionSlot slot, ActionSlotVisualState baseState, float fraction,
            int countdown, bool wrap, bool isDead)
        {
            ActionSlotVisualState state = isDead ? ActionSlotVisualState.Disabled : baseState;
            return new ActionSlotState(slot, state, baseState, fraction, countdown, wrap);
        }
    }
}
