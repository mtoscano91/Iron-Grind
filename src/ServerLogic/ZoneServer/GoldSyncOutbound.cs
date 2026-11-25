using System;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// Sends <see cref="GoldSyncEvent"/> to the owning client after every successful gold mutation (Currency Story 008;
    /// currency-system.md Rule 2 and "Client sync"; TR-currency-004). The composition subscribes <see cref="OnGoldSync"/>
    /// to the zone currency's <c>OnGoldSync</c> once at S5.
    /// </summary>
    /// <remarks>
    /// <para>Per event: the character's player slot in this zone → its client id → one R-U sub-message through
    /// <see cref="IGoldSyncEventCollector"/>, with the absolute balance, the new version and the reason. A character with
    /// no slot in the zone is skipped silently. A ghost's client is unknown to the outbox, so the collector drops it
    /// silently too; the session handshake carries the gold seed on reconnect (EC-CS-6). Every mutation is sent, in raise
    /// order (D3: no coalescing). The restore on load raises no <c>OnGoldSync</c>, so nothing is sent then.</para>
    /// <para>MCR-4 forced R-OD delivery after repeated overflow drops is not implemented (D5, deferred).</para>
    /// <para>Lives in <c>ZoneServer/</c>, not <c>Currency/</c>: it reads the zone slot pool, a higher layer than the
    /// Currency foundation. Tick thread only (D6); never throws; allocates nothing.</para>
    /// </remarks>
    public sealed class GoldSyncOutbound
    {
        private const string LOG_PREFIX = "[GoldSyncOutbound]";

        private readonly ZoneSlotPool _pool;
        private readonly IGoldSyncEventCollector _collector;

        /// <summary>Creates the sink.</summary>
        /// <param name="pool">The zone's slot pool (character → player slot → client).</param>
        /// <param name="collector">The R-U batch step.</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public GoldSyncOutbound(ZoneSlotPool pool, IGoldSyncEventCollector collector)
        {
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            _collector = collector ?? throw new ArgumentNullException(nameof(collector));
        }

        /// <summary>The <c>OnGoldSync</c> handler: queues the event for the owner's client, if the owner is in the zone.</summary>
        /// <param name="args">The mutation's new balance, version and reason.</param>
        public void OnGoldSync(GoldSyncEventArgs args)
        {
            try
            {
                if (!_pool.TryFindPlayerByCharacter(args.CharacterID, out EntityID entity)
                    || !_pool.TryGetPlayer(entity, out ZonePlayerSlot player))
                {
                    return;
                }

                var goldSync = new GoldSyncEvent(args.CharacterID, args.NewBalance, args.Version, args.Reason);
                _collector.EnqueueGoldSyncEvent(player.ClientId, in goldSync);
            }
            catch (Exception exception)
            {
                Debug.LogError($"{LOG_PREFIX} GoldSyncNotQueued: charId={args.CharacterID} version={args.Version} - {exception}");
            }
        }
    }
}
