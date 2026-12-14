using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// The zone's closed-connection input (TD-132, quick spec <c>design/quick-specs/ghost-entry-on-disconnect-2026-12-14.md</c>
    /// rules 1, 3 and 4): a closed transport of an entered, <c>Connected</c> client makes its session a ghost on the next tick.
    /// </summary>
    /// <remarks>
    /// <para><b>Record in the callback, act on the tick.</b> <see cref="RemoveClient"/> runs inside the transport callback and
    /// only records the connection id. <see cref="Drain"/> runs on the tick (wiring step, after the entry reclamation and the
    /// logout drain, before <c>EvaluateTimeouts</c>).</para>
    /// <para><b>Matched by connection.</b> A record whose connection holds no player slot is dropped: the slot was released
    /// (entering slots are reclaimed first, CR-ZI-17) or a reconnect already bound it to a newer connection.</para>
    /// <para><b>Session end in flight.</b> The record is kept and checked again each tick. When the end succeeds the slot is gone
    /// and the record is dropped; when it fails the session is still <c>Connected</c> and becomes a ghost then.</para>
    /// <para>Tick thread only (except <see cref="RemoveClient"/>). <see cref="Drain"/> allocates nothing.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var closes = new ZoneConnectionCloseIntake(pool, ends.IsEndInFlight, (account, tick) =&gt; sessions.GhostOnTransportClose(account, tick));
    /// // transport listener fan-out: closes.RemoveClient(clientId);   each tick: closes.Drain(currentTick);
    /// </code>
    /// </example>
    internal sealed class ZoneConnectionCloseIntake : IClientConnectionListener
    {
        private const string LOG_PREFIX = "[ZoneConnectionCloseIntake]";

        private readonly ZoneSlotPool _pool;
        private readonly Func<uint, bool> _isEndInFlight;
        private readonly Func<uint, uint, bool> _ghost;
        private readonly List<uint> _recorded;

        /// <summary>Creates the intake.</summary>
        /// <param name="pool">The slot pool; a connection's account is read from its player slot.</param>
        /// <param name="isEndInFlight">True while a session end of the account is in flight.</param>
        /// <param name="ghost">Makes the account's <c>Connected</c> session a ghost at the given tick; false when it is in another state.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ZoneConnectionCloseIntake(ZoneSlotPool pool, Func<uint, bool> isEndInFlight, Func<uint, uint, bool> ghost)
        {
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            _isEndInFlight = isEndInFlight ?? throw new ArgumentNullException(nameof(isEndInFlight));
            _ghost = ghost ?? throw new ArgumentNullException(nameof(ghost));
            _recorded = new List<uint>(pool.MaxPlayers);
        }

        /// <summary>Closed connections recorded and not yet settled.</summary>
        public int PendingCount => _recorded.Count;

        /// <inheritdoc/>
        public void AddClient(uint clientId) { }

        /// <summary>Records one closed connection (transport callback; records only).</summary>
        /// <param name="clientId">The connection that closed.</param>
        public void RemoveClient(uint clientId)
        {
            _recorded.Add(clientId);
        }

        /// <summary>Applies the recorded closes; one waiting on a session end stays recorded.</summary>
        /// <param name="currentTick">The tick being run; the session TTL starts here.</param>
        public void Drain(uint currentTick)
        {
            int kept = 0;
            for (int i = 0; i < _recorded.Count; i++)
            {
                uint clientId = _recorded[i];
                if (!TryFindAccount(_pool, clientId, out uint accountId))
                {
                    continue;
                }

                if (_isEndInFlight(accountId))
                {
                    _recorded[kept++] = clientId;
                    continue;
                }

                if (_ghost(accountId, currentTick))
                {
                    Debug.Log($"{LOG_PREFIX} Connection of client {clientId} closed; account {accountId} is a ghost from tick {currentTick}.");
                }
            }

            _recorded.RemoveRange(kept, _recorded.Count - kept);
        }

        /// <summary>Finds the account of the player slot <paramref name="clientId"/> holds. Scans the player slots; no allocation.</summary>
        /// <param name="pool">The slot pool.</param>
        /// <param name="clientId">The connection.</param>
        /// <param name="accountId">The slot's account, or 0.</param>
        /// <returns>False when the connection holds no player slot.</returns>
        internal static bool TryFindAccount(ZoneSlotPool pool, uint clientId, out uint accountId)
        {
            for (int i = 0; i < pool.MaxPlayers; i++)
            {
                if (pool.TryGetPlayerAtSlot(i, out EntityID id, out uint slotClient) && slotClient == clientId
                    && pool.TryGetPlayer(id, out ZonePlayerSlot slot))
                {
                    accountId = slot.Account.RawValue;
                    return true;
                }
            }

            accountId = 0u;
            return false;
        }
    }
}
