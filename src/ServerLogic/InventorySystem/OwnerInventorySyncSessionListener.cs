using System;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.InventorySystem
{
    /// <summary>
    /// <see cref="IClientConnectionListener"/> that tells the owner inventory sync (<see cref="IOwnerInventorySyncSession"/>) a connection closed
    /// (<see cref="IOwnerInventorySyncSession.OnClientDisconnected"/>), so a later bag change sends nothing to the old client
    /// (Client State Mirror Story 003, TD-118).
    /// </summary>
    /// <remarks>
    /// Listens to the connection layer, so it runs on every connection close, also when the slot is kept as a ghost (a slot release alone would miss that case). A token
    /// reconnect arrives on a new client id and its entry calls <c>OnSessionReadySent</c>, which replaces the mapping, so a
    /// late <see cref="RemoveClient"/> of the old id does nothing. Tick thread only; never throws (a fault is logged once).
    /// </remarks>
    public sealed class OwnerInventorySyncSessionListener : IClientConnectionListener
    {
        private const string LOG_PREFIX = "[OwnerInventorySyncSessionListener]";

        private readonly IOwnerInventorySyncSession _sender;
        private bool _loggedFault;

        /// <summary>Creates the listener.</summary>
        /// <param name="sender">The sender whose client mapping is dropped.</param>
        /// <exception cref="ArgumentNullException"><paramref name="sender"/> is null.</exception>
        public OwnerInventorySyncSessionListener(IOwnerInventorySyncSession sender)
        {
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        /// <inheritdoc/>
        public void AddClient(uint clientId)
        {
        }

        /// <inheritdoc/>
        public void RemoveClient(uint clientId)
        {
            try
            {
                _sender.OnClientDisconnected(clientId);
            }
            catch (Exception ex)
            {
                if (!_loggedFault)
                {
                    _loggedFault = true;
                    Debug.LogError($"{LOG_PREFIX} DisconnectThrew: client={clientId} - {ex.GetType().Name}: {ex.Message} (logged once).");
                }
            }
        }
    }
}
