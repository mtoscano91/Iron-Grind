namespace IronGrind.CombatUI
{
    /// <summary>
    /// Read-only view of the local player's auto-attack context (Combat UI Story 009; auto-attack-combat.md Auto-Attack
    /// Toggle Button). The toggle's ON / OFF flag is NOT here: the client owns it (<see cref="AutoAttackToggleModel"/>).
    /// </summary>
    /// <remarks>
    /// The DevHarness provides a fake; the real implementation comes from the Client State Mirror epic. No server to
    /// client message carries the toggle state or the prohibited flag today (only <c>CycleTimerBroadcast</c> and
    /// <c>AutoFaceEvent</c> exist). Polled every frame by the presenter.
    /// </remarks>
    public interface ILocalAutoAttackView
    {
        /// <summary>True while the character is in COMBAT_ACTIVE.</summary>
        bool IsInCombat { get; }

        /// <summary>True while auto-attack is prohibited (for example a safe zone).</summary>
        bool IsProhibited { get; }

        /// <summary>Increments on every Beat Event; the presenter polls it and treats each change as one pulse.</summary>
        int BeatSerial { get; }
    }
}
