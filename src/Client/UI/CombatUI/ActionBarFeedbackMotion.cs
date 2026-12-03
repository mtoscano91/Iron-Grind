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
        /// Auto-attack toggle tap punch (Story 009): 1.0 → <see cref="SkillBarConstants.TOGGLE_PUNCH_PEAK_SCALE"/> at half
        /// time → 1.0 at <see cref="SkillBarConstants.TOGGLE_PUNCH_MS"/>; 1.0 outside and for NaN.
        /// </summary>
        public static float TogglePunchScale(float elapsedMs) =>
            Triangle(elapsedMs, SkillBarConstants.TOGGLE_PUNCH_MS, SkillBarConstants.TOGGLE_PUNCH_PEAK_SCALE);

        /// <summary>
        /// Auto-attack toggle beat pulse (Story 009): 1.0 → <see cref="SkillBarConstants.BEAT_PULSE_PEAK_SCALE"/> at half
        /// time → 1.0 at <see cref="SkillBarConstants.BEAT_PULSE_MS"/>; 1.0 outside and for NaN.
        /// </summary>
        public static float BeatPulseScale(float elapsedMs) =>
            Triangle(elapsedMs, SkillBarConstants.BEAT_PULSE_MS, SkillBarConstants.BEAT_PULSE_PEAK_SCALE);

        private static float Triangle(float elapsedMs, int durationMs, float peak)
        {
            if (!(elapsedMs >= 0f) || elapsedMs >= durationMs)
            {
                return 1f;
            }

            float t = elapsedMs / durationMs;
            return 1f + (peak - 1f) * (1f - Math.Abs(2f * t - 1f));
        }

        /// <summary>
        /// Slot bound pop (Story 008): 1.0 → <see cref="SkillBarConstants.BIND_POP_PEAK_SCALE"/> at half time → 1.0 at
        /// <see cref="SkillBarConstants.BIND_POP_MS"/> (linear both ways); 1.0 outside and for NaN.
        /// </summary>
        public static float BindPopScale(float elapsedMs)
        {
            if (!(elapsedMs >= 0f) || elapsedMs >= SkillBarConstants.BIND_POP_MS)
            {
                return 1f;
            }

            float t = elapsedMs / SkillBarConstants.BIND_POP_MS;
            float triangle = 1f - Math.Abs(2f * t - 1f);
            return 1f + (SkillBarConstants.BIND_POP_PEAK_SCALE - 1f) * triangle;
        }

        /// <summary>
        /// Binding menu opacity <paramref name="sinceOpenMs"/> after it opened: ease-out over
        /// <see cref="SkillBarConstants.MENU_OPEN_MS"/>, or linear over
        /// <see cref="SkillBarConstants.MENU_OPEN_REDUCE_MOTION_FADE_MS"/> with Reduce Motion; 1 after (and for NaN).
        /// </summary>
        public static float MenuOpenOpacity(float sinceOpenMs, bool reduceMotion)
        {
            if (reduceMotion)
            {
                return Progress(sinceOpenMs, SkillBarConstants.MENU_OPEN_REDUCE_MOTION_FADE_MS);
            }

            return EaseOut(Progress(sinceOpenMs, SkillBarConstants.MENU_OPEN_MS));
        }

        /// <summary>
        /// Binding menu scale <paramref name="sinceOpenMs"/> after it opened: <see cref="SkillBarConstants.MENU_OPEN_START_SCALE"/>
        /// → 1.0 ease-out over <see cref="SkillBarConstants.MENU_OPEN_MS"/>; always 1.0 with Reduce Motion.
        /// </summary>
        public static float MenuOpenScale(float sinceOpenMs, bool reduceMotion)
        {
            if (reduceMotion)
            {
                return 1f;
            }

            float t = EaseOut(Progress(sinceOpenMs, SkillBarConstants.MENU_OPEN_MS));
            return SkillBarConstants.MENU_OPEN_START_SCALE + (1f - SkillBarConstants.MENU_OPEN_START_SCALE) * t;
        }

        /// <summary>Binding menu opacity <paramref name="sinceCloseMs"/> after it started closing: 1 → 0 linear over <see cref="SkillBarConstants.MENU_CLOSE_MS"/>.</summary>
        public static float MenuCloseOpacity(float sinceCloseMs) => 1f - Progress(sinceCloseMs, SkillBarConstants.MENU_CLOSE_MS);

        private static float Progress(float elapsedMs, int durationMs)
        {
            if (float.IsNaN(elapsedMs) || elapsedMs >= durationMs)
            {
                return 1f;
            }

            return elapsedMs <= 0f ? 0f : elapsedMs / durationMs;
        }

        private static float EaseOut(float t) => 1f - (1f - t) * (1f - t);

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
