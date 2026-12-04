using IronGrind.Currency;

namespace IronGrind.InventorySystem
{
    /// <summary>
    /// The connection side of the owner inventory sync: which client a character's bag goes to. The zone entry decorator
    /// (<see cref="OwnerInventorySyncEntryResponder"/>) calls <see cref="OnSessionReadySent"/> and the connection listener
    /// (<see cref="OwnerInventorySyncSessionListener"/>) calls <see cref="OnClientDisconnected"/>
    /// (Client State Mirror Story 003, TD-118). <see cref="OwnerInventorySyncSender"/> implements it. Tick thread only.
    /// </summary>
    public interface IOwnerInventorySyncSession
    {
        /// <summary>
        /// Records that <paramref name="characterId"/>'s zone entry completed on <paramref name="clientId"/> and sends the
        /// client one <c>InventoryFullSync</c> (deferred while a hold is open). Replaces an earlier mapping of either id.
        /// </summary>
        /// <param name="clientId">The connection that completed the zone entry.</param>
        /// <param name="characterId">The character that connection controls.</param>
        void OnSessionReadySent(uint clientId, CharacterID characterId);

        /// <summary>Forgets <paramref name="clientId"/>: later bag changes send nothing to it. An unknown id does nothing.</summary>
        /// <param name="clientId">The connection that closed.</param>
        void OnClientDisconnected(uint clientId);
    }
}
