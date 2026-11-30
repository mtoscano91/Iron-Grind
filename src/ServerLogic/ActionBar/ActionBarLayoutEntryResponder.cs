using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>
    /// <see cref="IZoneEntryResponder"/> decorator that sends <c>ActionBarLayout</c> to the joining client once per zone entry
    /// and once per token reconnect (quick spec action-bar-layout-save-2026-11-30 rule 5; Combat UI Story 003; user decision
    /// 2026-11-30, the <c>SkillCooldownSnapshotResponder</c> pattern).
    /// </summary>
    /// <remarks>
    /// <para>Both calls go to the inner responder first; the layout is enqueued after the inner
    /// <see cref="SendSkillCooldownSnapshot"/> returns, so it follows <c>SessionReady</c> and anything an inner decorator
    /// sends with it. An <c>OwnerInventorySyncSender</c> composed into an inner decorator (TD-118, Client State Mirror epic)
    /// therefore puts <c>InventoryFullSync</c> before the layout; under an open enhancement hold that sync is deferred and
    /// the layout arrives first (accepted: the client refreshes potion stock when the sync arrives).</para>
    /// <para>The character comes from the connection directory (filled before the responder runs). A character with no
    /// stored layout gets the all-Empty default; that warning is logged once per instance. A client the directory does not
    /// know is skipped silently. Tick thread only; never throws (a fault is logged once).</para>
    /// </remarks>
    public sealed class ActionBarLayoutEntryResponder : IZoneEntryResponder
    {
        private const string LOG_PREFIX = "[ActionBarLayoutEntryResponder]";

        private readonly IZoneEntryResponder _inner;
        private readonly IActionBarLayoutStore _store;
        private readonly IConnectionCharacterDirectory _directory;
        private readonly IClientMessageOutbox _outbox;
        private bool _loggedFault;
        private bool _loggedNoLayout;

        /// <summary>Creates the decorator.</summary>
        /// <param name="inner">The wrapped responder.</param>
        /// <param name="store">The in-memory layouts.</param>
        /// <param name="directory">Connection to character.</param>
        /// <param name="outbox">The R-OD outbox.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ActionBarLayoutEntryResponder(IZoneEntryResponder inner, IActionBarLayoutStore store,
            IConnectionCharacterDirectory directory, IClientMessageOutbox outbox)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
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
                if (!_directory.TryGetCharacterId(clientId, out CharacterID character))
                {
                    return;
                }

                if (!_store.TryGet(character, out ActionBarLayout layout))
                {
                    layout = ActionBarLayout.Default;
                    if (!_loggedNoLayout)
                    {
                        _loggedNoLayout = true;
                        Debug.LogWarning($"{LOG_PREFIX} no layout held for {character} (client {clientId}); sending the all-Empty layout (logged once).");
                    }
                }

                ActionBarLayoutPush.Send(_outbox, clientId, in layout);
            }
            catch (Exception ex)
            {
                if (!_loggedFault)
                {
                    _loggedFault = true;
                    Debug.LogError($"{LOG_PREFIX} SendLayoutThrew: {ex.GetType().Name}: {ex.Message} (logged once).");
                }
            }
        }
    }
}
