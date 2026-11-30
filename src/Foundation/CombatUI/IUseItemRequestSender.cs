using IronGrind.CharacterStats;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Sends a <c>UseItemRequest</c> to the server (Combat UI Story 004). Called only by
    /// <see cref="PotionClientCooldowns.TryUse"/>, which owns the <c>requestId</c> counter (Story 005).
    /// </summary>
    public interface IUseItemRequestSender
    {
        /// <summary>Sends a use request for <paramref name="itemId"/> with quantity 1.</summary>
        /// <param name="requestId">Per-zone-session request id; the server's <c>UseItemResult</c> / <c>UseItemRejected</c> echo it.</param>
        /// <param name="itemId">The potion to use.</param>
        void SendUseItemRequest(uint requestId, ItemID itemId);
    }
}
