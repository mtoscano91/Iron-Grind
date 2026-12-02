namespace IronGrind.CombatUI
{
    /// <summary>
    /// The player's motion-reduction setting (design/accessibility-requirements.md; action-bar.md Transitions &amp;
    /// Animations, Reduce Motion column). Combat UI Story 007.
    /// </summary>
    /// <remarks>
    /// Read when each animation starts, so a change applies to the next animation. No settings screen exists yet
    /// (action-bar.md OQ-AB-7); the DevHarness provides a toggle.
    /// </remarks>
    public interface IReduceMotionSource
    {
        /// <summary>True when motion should be reduced (fades instead of slides, no shake or punch).</summary>
        bool IsReduceMotionOn { get; }
    }
}
