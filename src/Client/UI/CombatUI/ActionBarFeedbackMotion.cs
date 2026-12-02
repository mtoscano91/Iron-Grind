using System;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Time → value curves of the slot feedback animations (Combat UI Story 007b AC-1 / AC-3; action-bar.md Transitions
    /// &amp; Animations). Pure and allocation-free; <see cref="SlotFeedbackAnimator"/> applies them.
    /// </summary>
    public static class ActionBarFeedbackMotion
    {
        /// <summary>
        /// Lock pulse scale: 1.0 → <see cref="SkillBarConstants.LOCK_PULSE_PEAK_SCALE"/> at half time → 1.0 at
        /// <see cref="SkillBarConstants.LOCK_PULSE_MS"/> (linear both ways); 1.0 outside.
        /// </summary>
        public static float LockPulseScale(float elapsedMs)
        {
            if (!(elapsedMs >= 0f) || elapsedMs >= SkillBarConstants.LOCK_PULSE_MS)
            {
                return 1f;
            }

            float t = elapsedMs / SkillBarConstants.LOCK_PULSE_MS;
            float triangle = 1f - Math.Abs(2f * t - 1f);
            return 1f + (SkillBarConstants.LOCK_PULSE_PEAK_SCALE - 1f) * triangle;
        }

        /// <summary>
        /// Slot scale <paramref name="sinceReleaseMs"/> after the release: <see cref="SkillBarConstants.PRESS_SCALE"/> at 0 →
        /// 1.0 at <see cref="SkillBarConstants.PRESS_RETURN_MS"/> (linear); 1.0 after, and for NaN.
        /// </summary>
        public static float PressReturnScale(float sinceReleaseMs)
        {
            if (float.IsNaN(sinceReleaseMs) || sinceReleaseMs >= SkillBarConstants.PRESS_RETURN_MS)
            {
                return 1f;
            }

            if (sinceReleaseMs <= 0f)
            {
                return SkillBarConstants.PRESS_SCALE;
            }

            float t = sinceReleaseMs / SkillBarConstants.PRESS_RETURN_MS;
            return SkillBarConstants.PRESS_SCALE + (1f - SkillBarConstants.PRESS_SCALE) * t;
        }
    }
}
