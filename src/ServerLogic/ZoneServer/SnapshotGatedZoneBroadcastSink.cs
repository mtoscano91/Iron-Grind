using System;
using System.Collections.Generic;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// The zone-wide send path of the mob lifecycle messages (<c>MobEnteredZone</c>, <c>MobLeftZone</c>, mob
    /// <c>EntityDied</c>; Entity Display Story 003, quick spec R5): <see cref="EnqueueToAllClients"/> reaches only the
    /// clients whose zone state snapshot has been sent, from the moment it was sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why.</b> The outbox holds a client from connect (ADR-015 Decision 1), long before its snapshot. A mob that
    /// spawned in between would reach the joiner before its <c>LocalPlayerIdentity</c> and fragments and again inside
    /// the snapshot. Gated here, a change before the build is only in the snapshot and a change after it is sent after
    /// the last fragment: all these messages share one ordered pipeline per client (every <c>AddPriority</c> row is
    /// <c>ReliableOrdered</c>, one queue and sequence counter per client in <see cref="ClientMessageOutbox"/>), and the
    /// fragments are cap-exempt, so they go first in the flush of their tick.
    /// </para>
    /// <para>
    /// <b>Membership.</b> <see cref="OnSnapshotSent"/> (from <see cref="ZoneSnapshotBuilder"/>) adds a client; a second
    /// snapshot for the same client changes nothing. <see cref="RemoveClient"/> (the transport's connection fan-out)
    /// drops it; <see cref="AddClient"/> does nothing, since connecting is not enough. Clients are sent to in the order
    /// they were added. Other zone-wide messages do not use this sink and still reach a client from connect. A snapshot
    /// re-request (<c>ZoneSnapshotRequestService</c>) keeps the client gated, so a mob announced live between its two
    /// snapshots is also in the second one; the client replaces its entity view from every snapshot (Story 005).
    /// </para>
    /// <para>
    /// Main thread only; not thread-safe. <see cref="RemoveClient"/> arrives from the transport adapter outside the tick, the
    /// other members on the tick. Allocates nothing per send. A <see cref="RemoveClient"/> that arrives during
    /// <see cref="EnqueueToAllClients"/> (a full queue requesting a disconnect) skips that client for the rest of the
    /// walk and takes effect when the walk ends.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var gated = new SnapshotGatedZoneBroadcastSink(outbox, maxPlayers);
    /// snapshotBuilder.SetRecipientListener(gated);
    /// var emitter = new MobLifecycleMessageEmitter(zone, bus, facing, stats, gated);
    /// </code>
    /// </example>
    public sealed class SnapshotGatedZoneBroadcastSink : IZoneClientBroadcastSink, IZoneSnapshotRecipientListener, IClientConnectionListener
    {
        private readonly IClientMessageOutbox _outbox;
        private readonly List<uint> _clients;
        private readonly List<uint> _removedDuringWalk;
        private bool _walking;

        /// <summary>Creates an empty sink.</summary>
        /// <param name="outbox">The zone's outbox; receives one <c>Enqueue</c> per gated client.</param>
        /// <param name="expectedClients">Initial capacity (the zone's player cap); at least 0.</param>
        /// <exception cref="ArgumentNullException"><paramref name="outbox"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="expectedClients"/> is negative.</exception>
        public SnapshotGatedZoneBroadcastSink(IClientMessageOutbox outbox, int expectedClients)
        {
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
            if (expectedClients < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(expectedClients), expectedClients, "must be at least 0");
            }

            _clients = new List<uint>(expectedClients);
            _removedDuringWalk = new List<uint>(expectedClients);
        }

        /// <summary>The number of clients that currently receive the gated messages.</summary>
        public int Count => _clients.Count;

        /// <summary>True when <paramref name="clientId"/> currently receives the gated messages.</summary>
        /// <param name="clientId">The connection id.</param>
        /// <returns>True after its snapshot and before its disconnect.</returns>
        public bool Contains(uint clientId) => _clients.Contains(clientId) && !_removedDuringWalk.Contains(clientId);

        /// <inheritdoc/>
        public void OnSnapshotSent(uint clientId)
        {
            _removedDuringWalk.Remove(clientId);
            if (!_clients.Contains(clientId))
            {
                _clients.Add(clientId);
            }
        }

        /// <summary>Does nothing: a client receives the gated messages only after its snapshot.</summary>
        /// <param name="clientId">The client's connection id.</param>
        public void AddClient(uint clientId)
        {
        }

        /// <summary>Stops sending to the client. An unknown id does nothing.</summary>
        /// <param name="clientId">The client's connection id.</param>
        public void RemoveClient(uint clientId)
        {
            if (_walking)
            {
                if (_clients.Contains(clientId) && !_removedDuringWalk.Contains(clientId))
                {
                    _removedDuringWalk.Add(clientId);
                }

                return;
            }

            _clients.Remove(clientId);
        }

        /// <summary>
        /// Calls <see cref="IClientMessageOutbox.Enqueue"/> once per client whose snapshot has been sent, in the order
        /// they were added. With no such client it does nothing. A client added during the call is not sent to.
        /// </summary>
        /// <param name="messageTypeId">The wire message type.</param>
        /// <param name="body">The encoded body; valid only during the call.</param>
        /// <param name="isCapExempt">True when the message is exempt from the priority-path cap.</param>
        public void EnqueueToAllClients(ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
        {
            bool outermost = !_walking;
            _walking = true;
            try
            {
                int count = _clients.Count;
                for (int i = 0; i < count; i++)
                {
                    uint clientId = _clients[i];
                    if (_removedDuringWalk.Count > 0 && _removedDuringWalk.Contains(clientId))
                    {
                        continue;
                    }

                    _outbox.Enqueue(clientId, messageTypeId, body, isCapExempt);
                }
            }
            finally
            {
                if (outermost)
                {
                    _walking = false;
                    for (int i = 0; i < _removedDuringWalk.Count; i++)
                    {
                        _clients.Remove(_removedDuringWalk[i]);
                    }

                    _removedDuringWalk.Clear();
                }
            }
        }
    }
}
