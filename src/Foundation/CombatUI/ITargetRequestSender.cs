namespace IronGrind.CombatUI
{
    /// <summary>Sends a <c>SetTarget</c> request (message 0xE040, R-OD reliable) when the player selects or clears a target (Client State Mirror Story 004).</summary>
    public interface ITargetRequestSender
    {
        /// <summary>Sends <c>SetTarget</c> for <paramref name="targetEntityId"/>.</summary>
        /// <param name="targetEntityId">The entity to target; 0 clears the target.</param>
        void SendSetTarget(uint targetEntityId);
    }
}
