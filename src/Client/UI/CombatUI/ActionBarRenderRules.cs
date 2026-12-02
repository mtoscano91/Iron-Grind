using IronGrind.CombatUI;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Pure per-frame rules of the action bar presenter (Combat UI Story 007), kept separate so they are unit-tested:
    /// tick interpolation for the 60 fps skill arc (CR-CUI-19) and when a slot gets the ready rim flash (action-bar.md
    /// Transitions &amp; Animations).
    /// </summary>
    public static class ActionBarRenderRules
    {
        /// <summary>Largest tick fraction: the interpolation never reaches the next whole tick.</summary>
        public const float MAX_TICK_ALPHA = 0.999f;

        /// <summary>
        /// Fraction of a tick elapsed since the current tick began: <c>(now − tickStartTime) × tickRate</c>, clamped to
        /// [0, <see cref="MAX_TICK_ALPHA"/>]. NaN → 0.
        /// </summary>
        public static float TickAlpha(float now, float tickStartTime, uint tickRate)
        {
            float alpha = (now - tickStartTime) * tickRate;
            if (!(alpha > 0f))
            {
                return 0f;
            }

            return alpha > MAX_TICK_ALPHA ? MAX_TICK_ALPHA : alpha;
        }

        /// <summary>
        /// F-CUI-1 with a fractional tick: <c>(expiry − tick − alpha) / cooldownTicks</c>, never above
        /// <paramref name="modelFraction"/> (the story-004 whole-tick value, which already applies the expiry and wrap
        /// guards) and never below 0. Returns <paramref name="modelFraction"/> when it is ≤ 0 or
        /// <paramref name="cooldownTicks"/> ≤ 0.
        /// </summary>
        public static float SmoothSkillFraction(uint cooldownExpiryTick, int cooldownTicks, uint clientCurrentTick,
            float alpha, float modelFraction)
        {
            if (!(modelFraction > 0f) || cooldownTicks <= 0)
            {
                return modelFraction > 0f ? modelFraction : 0f;
            }

            long remaining = CooldownFraction.SkillRemainingTicks(cooldownExpiryTick, clientCurrentTick);
            float smooth = (remaining - alpha) / cooldownTicks;
            if (smooth > modelFraction)
            {
                smooth = modelFraction;
            }

            return smooth > 0f ? smooth : 0f;
        }

        /// <summary>
        /// True when a slot with an unchanged binding goes to Ready after waiting: cooldown ended (OnCooldown), restocked
        /// (OutOfStock), or both at once (OutOfStockOnCooldown). Out of stock + cooldown → Out of stock gets no flash.
        /// </summary>
        public static bool IsReadyAfterWait(ActionSlotVisualState previous, ActionSlotVisualState current) =>
            current == ActionSlotVisualState.Ready
            && (previous == ActionSlotVisualState.OnCooldown || previous == ActionSlotVisualState.OutOfStock
                || previous == ActionSlotVisualState.OutOfStockOnCooldown);
    }
}
