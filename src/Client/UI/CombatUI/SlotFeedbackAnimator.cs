using UnityEngine;
using UnityEngine.UIElements;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Drives the feedback animations of one action slot (Combat UI Story 007b AC-1 / AC-3; action-bar.md Transitions &amp;
    /// Animations): press scale, lock pulse, red outline (blocked tap), red / purple tint flash, X overlay, lock tint.
    /// </summary>
    /// <remarks>
    /// <para><see cref="SetPressed"/> and <see cref="Play"/> only record times; <see cref="Tick"/> (from the presenter's
    /// <c>Update</c>) writes the elements, and only when a value changes, so an idle slot costs no writes. Scale motion uses
    /// <c>style.scale</c> (control manifest; never <c>VisualElement.transform</c>).</para>
    /// <para>Blocked taps show a red outline (<see cref="SkillBarConstants.RED_OUTLINE_MS"/>) for everyone: no shake (user
    /// decision 2026-12-02). Reduce Motion: no press scale; the lock pulse becomes a lock tint flash. Colour effects
    /// (outline, flashes) stay. Turning Reduce Motion on mid-animation stops the motion at once.</para>
    /// </remarks>
    public sealed class SlotFeedbackAnimator
    {
        private const double OFF = double.NegativeInfinity;

        private readonly ActionSlotView _view;

        private bool _pressing;
        private double _releaseMs = OFF;
        private double _lockPulseStartMs = OFF;
        private double _lockTintEndMs = OFF;
        private double _redFlashEndMs = OFF;
        private double _purpleFlashEndMs = OFF;
        private double _silencedXEndMs = OFF;
        private double _outlineEndMs = OFF;
        private double _popStartMs = OFF;
        private double _brightEndMs = OFF;

        private float _renderedScale = 1f;
        private bool _renderedBright;
        private float _renderedLockScale = 1f;
        private bool _renderedRed;
        private bool _renderedPurple;
        private bool _renderedX;
        private bool _renderedOutline;
        private bool _active;   // false once everything is back at rest: Tick returns at once (8 slots, every frame)

        /// <summary>Animates <paramref name="view"/>.</summary>
        public SlotFeedbackAnimator(ActionSlotView view)
        {
            _view = view;
        }

        /// <summary>A press went down (scale <see cref="SkillBarConstants.PRESS_SCALE"/>) or ended (return over 80 ms).</summary>
        public void SetPressed(bool pressed, double nowMs)
        {
            if (_pressing && !pressed)
            {
                _releaseMs = nowMs;
            }

            _pressing = pressed;
            _active = true;
        }

        /// <summary>Starts <paramref name="effects"/> at <paramref name="nowMs"/>; a newer tint flash replaces the older one.</summary>
        public void Play(SlotFeedbackEffects effects, double nowMs, bool reduceMotion)
        {
            _active = true;
            if ((effects & SlotFeedbackEffects.RedOutline) != 0)
            {
                _outlineEndMs = nowMs + SkillBarConstants.RED_OUTLINE_MS;   // same with or without Reduce Motion
            }

            if ((effects & SlotFeedbackEffects.LockPulse) != 0)
            {
                if (reduceMotion) _lockTintEndMs = nowMs + SkillBarConstants.LOCK_PULSE_MS;
                else _lockPulseStartMs = nowMs;
            }

            if ((effects & SlotFeedbackEffects.RedFlash) != 0)
            {
                _redFlashEndMs = nowMs + SkillBarConstants.RED_FLASH_MS;
                _purpleFlashEndMs = OFF;
            }

            if ((effects & SlotFeedbackEffects.SilencedFlash) != 0)
            {
                _purpleFlashEndMs = nowMs + SkillBarConstants.SILENCED_FLASH_MS;
                _redFlashEndMs = OFF;
                _silencedXEndMs = nowMs + SkillBarConstants.SILENCED_X_MS;
            }
        }

        /// <summary>
        /// The slot was just bound from the binding menu (Story 008 AC-3): pop 1.0 → 1.1 → 1.0 over
        /// <see cref="SkillBarConstants.BIND_POP_MS"/>; with Reduce Motion a brightness pulse of the same length instead.
        /// </summary>
        public void PlayBindPop(double nowMs, bool reduceMotion)
        {
            _active = true;
            if (reduceMotion) _brightEndMs = nowMs + SkillBarConstants.BIND_POP_MS;
            else _popStartMs = nowMs;
        }

        /// <summary>Writes this frame's values (only those that changed); returns at once when the slot is at rest.</summary>
        public void Tick(double nowMs, bool reduceMotion)
        {
            if (!_active)
            {
                return;
            }

            ApplyMotion(nowMs, reduceMotion);
            ApplyOverlays(nowMs);
            // Rendered values alone are not enough: a lock pulse starts at scale 1.
            _active = _pressing || _renderedScale != 1f || _renderedLockScale != 1f
                      || _view.LockGlyph.Tinted || _renderedRed || _renderedPurple || _renderedX || _renderedOutline
                      || _renderedBright || HasPendingTimer(nowMs);
        }

        private bool HasPendingTimer(double nowMs) =>
            nowMs < _releaseMs + SkillBarConstants.PRESS_RETURN_MS
            || nowMs < _lockPulseStartMs + SkillBarConstants.LOCK_PULSE_MS
            || nowMs < _lockTintEndMs || nowMs < _redFlashEndMs || nowMs < _purpleFlashEndMs
            || nowMs < _silencedXEndMs || nowMs < _outlineEndMs
            || nowMs < _popStartMs + SkillBarConstants.BIND_POP_MS || nowMs < _brightEndMs;

        /// <summary>
        /// Stops everything and snaps the slot back to rest (presenter re-wire). Writes to the slot's elements even when
        /// their tree is already detached from the panel, which is harmless.
        /// </summary>
        public void Reset()
        {
            _pressing = false;
            _releaseMs = _lockPulseStartMs = _lockTintEndMs = OFF;
            _redFlashEndMs = _purpleFlashEndMs = _silencedXEndMs = _outlineEndMs = OFF;
            _popStartMs = _brightEndMs = OFF;
            _active = true;
            Tick(0d, true);
        }

        private void ApplyMotion(double nowMs, bool reduceMotion)
        {
            float scale = reduceMotion ? 1f
                : _pressing ? SkillBarConstants.PRESS_SCALE
                : ActionBarFeedbackMotion.PressReturnScale((float)(nowMs - _releaseMs))
                  * ActionBarFeedbackMotion.BindPopScale((float)(nowMs - _popStartMs));
            if (scale != _renderedScale)
            {
                _renderedScale = scale;
                _view.Root.style.scale = new StyleScale(new Scale(new Vector2(scale, scale)));
            }

            float lockScale = reduceMotion ? 1f : ActionBarFeedbackMotion.LockPulseScale((float)(nowMs - _lockPulseStartMs));
            if (lockScale != _renderedLockScale)
            {
                _renderedLockScale = lockScale;
                _view.LockGlyph.style.scale = new StyleScale(new Scale(new Vector2(lockScale, lockScale)));
            }

            _view.LockGlyph.Tinted = nowMs < _lockTintEndMs;
        }

        private void ApplyOverlays(double nowMs)
        {
            bool red = nowMs < _redFlashEndMs;
            if (red != _renderedRed)
            {
                _renderedRed = red;
                _view.Tint.EnableInClassList(ActionSlotView.CLASS_TINT_RED, red);
            }

            bool purple = nowMs < _purpleFlashEndMs;
            if (purple != _renderedPurple)
            {
                _renderedPurple = purple;
                _view.Tint.EnableInClassList(ActionSlotView.CLASS_TINT_PURPLE, purple);
            }

            bool x = nowMs < _silencedXEndMs;
            if (x != _renderedX)
            {
                _renderedX = x;
                _view.SilencedX.style.display = x ? DisplayStyle.Flex : DisplayStyle.None;
            }

            bool bright = nowMs < _brightEndMs;
            if (bright != _renderedBright)
            {
                _renderedBright = bright;
                _view.Tint.EnableInClassList(ActionSlotView.CLASS_TINT_BRIGHT, bright);
            }

            bool outline = nowMs < _outlineEndMs;
            if (outline != _renderedOutline)
            {
                _renderedOutline = outline;
                _view.Outline.EnableInClassList(ActionSlotView.CLASS_OUTLINE_ON, outline);
            }
        }
    }
}
