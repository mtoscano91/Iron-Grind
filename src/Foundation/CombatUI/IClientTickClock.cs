namespace IronGrind.CombatUI
{
    /// <summary>
    /// The client's current server tick, as used by F-CUI-1 (combat-ui.md) for skill cooldown arcs (Combat UI Story 007).
    /// </summary>
    /// <remarks>
    /// Advances at <c>NgoSharedSettings.TICK_RATE</c>. The action bar presenter interpolates between ticks with
    /// <c>Time.time</c> for the 60 fps arc (ADR-008 Decision 1). Implemented by the Client State Mirror epic from the zone
    /// session; the DevHarness fakes it.
    /// </remarks>
    public interface IClientTickClock
    {
        /// <summary>The newest server tick the client knows.</summary>
        uint CurrentTick { get; }
    }
}
