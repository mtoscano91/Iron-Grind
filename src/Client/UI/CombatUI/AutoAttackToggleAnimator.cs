using IronGrind.CombatUI;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Timing of the auto-attack toggle's tap punch, beat pulse and red outline (Combat UI Story 009). Pure: no view
    /// access, times are passed in (<c>nowMs</c>), so it is testable without a panel. The presenter applies
    /// <see cref="ScaleAt"/> / <see cref="OutlineAt"/> to <see cref="AutoAttackToggleView"/>.
    /// </summary>
    public sealed class AutoAttackToggleAnimator
    {
        private bool _punching;
        private double _punchStartMs;
        private bool _pulsing;
        private double _pulseStartMs;
        private bool _outlining;
        private double _outlineStartMs;

        /// <summary>Starts (or restarts) the tap punch; nothing with Reduce Motion.</summary>
        public void StartPunch(double nowMs, bool reduceMotion)
        {
            if (reduceMotion)
            {
                return;
            }

            _punching = true;
            _punchStartMs = nowMs;
        }

        /// <summary>
        /// A Beat Event: starts (or restarts) the pulse only when <paramref name="visual"/> is
        /// <see cref="AutoAttackToggleVisual.OnCombat"/> and Reduce Motion is off.
        /// </summary>
        public void OnBeat(double nowMs, bool reduceMotion, AutoAttackToggleVisual visual)
        {
            if (reduceMotion || visual != AutoAttackToggleVisual.OnCombat)
            {
                return;
            }

            _pulsing = true;
            _pulseStartMs = nowMs;
        }

        /// <summary>Starts (or restarts) the 200 ms red outline (same with Reduce Motion).</summary>
        public void StartOutline(double nowMs)
        {
            _outlining = true;
            _outlineStartMs = nowMs;
        }

        /// <summary>The toggle scale at <paramref name="nowMs"/>: the punch wins over the pulse; always 1.0 with Reduce Motion.</summary>
        public float ScaleAt(double nowMs, bool reduceMotion)
        {
            if (reduceMotion)
            {
                _punching = false;
                _pulsing = false;
                return 1f;
            }

            if (_punching)
            {
                float elapsed = (float)(nowMs - _punchStartMs);
                if (elapsed >= SkillBarConstants.TOGGLE_PUNCH_MS)
                {
                    _punching = false;
                }
                else
                {
                    return ActionBarFeedbackMotion.TogglePunchScale(elapsed);
                }
            }

            if (_pulsing)
            {
                float elapsed = (float)(nowMs - _pulseStartMs);
                if (elapsed >= SkillBarConstants.BEAT_PULSE_MS)
                {
                    _pulsing = false;
                }
                else
                {
                    return ActionBarFeedbackMotion.BeatPulseScale(elapsed);
                }
            }

            return 1f;
        }

        /// <summary>True while the red outline shows (on at 0 to 199 ms, off from <see cref="SkillBarConstants.RED_OUTLINE_MS"/>).</summary>
        public bool OutlineAt(double nowMs)
        {
            if (!_outlining)
            {
                return false;
            }

            if (nowMs - _outlineStartMs >= SkillBarConstants.RED_OUTLINE_MS)
            {
                _outlining = false;
                return false;
            }

            return true;
        }

        /// <summary>Stops everything (re-wire).</summary>
        public void Reset()
        {
            _punching = false;
            _pulsing = false;
            _outlining = false;
        }
    }
}
