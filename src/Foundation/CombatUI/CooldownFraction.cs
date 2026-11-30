using System;
using IronGrind.Networking;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// F-CUI-1, the cooldown sweep fraction (combat-ui.md Formulas; Combat UI Story 004), plus the potion line and the
    /// countdown label seconds. Pure and allocation-free.
    /// </summary>
    /// <example>
    /// <code>
    /// float f = CooldownFraction.Skill(expiryTick, nowTick, cooldownTicks, out bool wrap); // 0.5 halfway
    /// </code>
    /// </example>
    public static class CooldownFraction
    {
        /// <summary>
        /// Ticks left before <paramref name="cooldownExpiryTick"/>, by signed subtraction (no uint underflow).
        /// 0 when expired.
        /// </summary>
        public static long SkillRemainingTicks(uint cooldownExpiryTick, uint clientCurrentTick)
        {
            if (cooldownExpiryTick <= clientCurrentTick)
            {
                return 0L;
            }

            return (long)cooldownExpiryTick - (long)clientCurrentTick;
        }

        /// <summary>
        /// Skill sweep fraction. 0 (overlay hidden) when <paramref name="cooldownTicks"/> is not positive, the cooldown has
        /// expired, or the wrap guard trips (remaining above twice the cooldown; <paramref name="wrapWarning"/> is then true).
        /// </summary>
        public static float Skill(uint cooldownExpiryTick, uint clientCurrentTick, int cooldownTicks, out bool wrapWarning)
        {
            return SkillFromRemaining(SkillRemainingTicks(cooldownExpiryTick, clientCurrentTick), cooldownTicks,
                out wrapWarning);
        }

        /// <summary>
        /// <see cref="Skill"/> for a caller that already holds <see cref="SkillRemainingTicks"/>, so the subtraction is
        /// done once per slot.
        /// </summary>
        public static float SkillFromRemaining(long remaining, int cooldownTicks, out bool wrapWarning)
        {
            wrapWarning = false;
            if (cooldownTicks <= 0)
            {
                return 0f;
            }

            if (remaining <= 0L)
            {
                return 0f;
            }

            if (remaining > cooldownTicks * 2L)
            {
                wrapWarning = true;
                return 0f;
            }

            return Clamp01((float)remaining / (float)cooldownTicks);
        }

        /// <summary>Countdown label seconds for a skill: ceil(remaining / tick rate); 0 when nothing remains.</summary>
        public static int SkillCountdownSeconds(long remainingTicks)
        {
            if (remainingTicks <= 0L)
            {
                return 0;
            }

            long rate = NgoSharedSettings.TICK_RATE;
            return (int)((remainingTicks + rate - 1L) / rate);
        }

        /// <summary>
        /// Potion sweep fraction: clamp01(remaining / durationAtUse); 0 when either input is not positive.
        /// Every slot of one effect type gets the same value.
        /// </summary>
        public static float Potion(float remaining, float durationAtUse)
        {
            if (!(remaining > 0f) || !(durationAtUse > 0f))
            {
                return 0f;
            }

            return Clamp01(remaining / durationAtUse);
        }

        /// <summary>
        /// Countdown label seconds for a potion: ceil(remaining); 0 when nothing remains (or NaN). Clamped to
        /// <see cref="int.MaxValue"/> so corrupt input (+Infinity) cannot produce an undefined cast.
        /// </summary>
        public static int PotionCountdownSeconds(float remaining)
        {
            if (!(remaining > 0f))
            {
                return 0;
            }

            double seconds = Math.Ceiling(remaining);
            return seconds >= int.MaxValue ? int.MaxValue : (int)seconds;
        }

        private static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
    }
}
