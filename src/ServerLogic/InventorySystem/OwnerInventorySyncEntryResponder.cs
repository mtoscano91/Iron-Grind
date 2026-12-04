using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.InventorySystem
{
    /// <summary>
    /// <see cref="IZoneEntryResponder"/> decorator that gives the joining client its bag: once per zone entry and once per
    /// token reconnect it calls <see cref="IOwnerInventorySyncSession.OnSessionReadySent"/>, which enqueues one
    /// <c>InventoryFullSync</c> (Client State Mirror Story 003, TD-118).
    /// </summary>
    /// <remarks>
    /// <para>Both calls go to the inner responder first; the sync follows the inner
    /// <see cref="SendSkillCooldownSnapshot"/>, so it comes after <c>SessionReady</c> and before anything an outer decorator
    /// (the action bar layout push) sends.</para>
    /// <para>The character comes from the connection directory (filled before the responder runs). A client the directory
    /// does not know is skipped silently. Tick thread only; never throws (a fault is logged once).</para>
    /// </remarks>
    public sealed class OwnerInventorySyncEntryResponder : IZoneEntryResponder
    {
        private const string LOG_PREFIX = "[OwnerInventorySyncEntryResponder]";

        private readonly IZoneEntryResponder _inner;
        private readonly IOwnerInventorySyncSession _sender;
        private readonly IConnectionCharacterDirectory _directory;
        private bool _loggedFault;

        /// <summary>Creates the decorator.</summary>
        /// <param name="inner">The wrapped responder.</param>
        /// <param name="sender">The owner sync sender that receives the session-ready call.</param>
        /// <param name="directory">Connection to character.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public OwnerInventorySyncEntryResponder(IZoneEntryResponder inner, IOwnerInventorySyncSession sender,
            IConnectionCharacterDirectory directory)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
        }

        /// <inheritdoc/>
        public void SendSessionReady(uint clientId)
        {
            _inner.SendSessionReady(clientId);
        }

        /// <inheritdoc/>
        public void SendSkillCooldownSnapshot(uint clientId, EntityID entityId)
        {
            _inner.SendSkillCooldownSnapshot(clientId, entityId);
            try
            {
                if (_directory.TryGetCharacterId(clientId, out CharacterID character))
                {
                    _sender.OnSessionReadySent(clientId, character);
                }
            }
            catch (Exception ex)
            {
                if (!_loggedFault)
                {
                    _loggedFault = true;
                    Debug.LogError($"{LOG_PREFIX} FullSyncThrew: {ex.GetType().Name}: {ex.Message} (logged once).");
                }
            }
        }
    }
}
