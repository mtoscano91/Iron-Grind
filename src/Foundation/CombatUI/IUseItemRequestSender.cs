using IronGrind.CharacterStats;

namespace IronGrind.CombatUI
{
    /// <summary>Sends a <c>UseItemRequest</c> to the server on a potion slot tap (Combat UI Story 004; tap pipeline Story 006).</summary>
    public interface IUseItemRequestSender
    {
        /// <summary>Sends a use request for <paramref name="itemId"/>.</summary>
        void SendUseItemRequest(ItemID itemId);
    }
}
