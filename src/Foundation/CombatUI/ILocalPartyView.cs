namespace IronGrind.CombatUI
{
    /// <summary>Read-only view of the local player's party membership (Combat UI Story 006).</summary>
    public interface ILocalPartyView
    {
        /// <summary>
        /// True while the local player is in a party: the cooldown message is a chat line (else a toast) and a
        /// <c>SingleFriendly</c> skill without a friendly target is refused (else it targets the player).
        /// </summary>
        bool IsInParty { get; }
    }
}
