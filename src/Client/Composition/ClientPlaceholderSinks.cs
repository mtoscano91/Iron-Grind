using IronGrind.CombatUI;

namespace IronGrind.Client.Composition
{
    /// <summary>
    /// The composition's <see cref="IMpBarFlashSink"/>: passes the flash on to the HUD's MP bar once there is one
    /// (<see cref="SetTarget"/>), and does nothing before that. The composition exists before the HUD is built.
    /// </summary>
    public sealed class MpBarFlashRelay : IMpBarFlashSink
    {
        private IMpBarFlashSink _target;

        /// <summary>Sets the MP bar that flashes.</summary>
        /// <param name="target">The bar, or null to stop passing flashes on.</param>
        public void SetTarget(IMpBarFlashSink target)
        {
            _target = target;
        }

        /// <inheritdoc/>
        public void FlashMpBar(int durationMs)
        {
            _target?.FlashMpBar(durationMs);
        }
    }

    /// <summary>
    /// Placeholder <see cref="IReduceMotionSource"/> that always reports Reduce Motion off. Placeholder for the settings
    /// epic (no settings screen exists yet, action-bar.md OQ-AB-7).
    /// </summary>
    public sealed class ReduceMotionOffSource : IReduceMotionSource
    {
        /// <inheritdoc/>
        public bool IsReduceMotionOn => false;
    }
}
