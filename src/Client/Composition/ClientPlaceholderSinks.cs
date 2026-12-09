using IronGrind.CombatUI;

namespace IronGrind.Client.Composition
{
    /// <summary>
    /// Placeholder <see cref="IMpBarFlashSink"/> that does nothing. Placeholder for the HUD epic, which will flash the real
    /// MP bar (Client State Mirror Story 012).
    /// </summary>
    public sealed class NoOpMpBarFlashSink : IMpBarFlashSink
    {
        /// <inheritdoc/>
        public void FlashMpBar(int durationMs)
        {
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
