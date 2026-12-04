using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>One player the self resource stream sends to: the entity whose stats are read and the client that receives them.</summary>
    public readonly struct SelfResourceRecipient
    {
        /// <summary>Creates a recipient.</summary>
        /// <param name="entity">The player's entity.</param>
        /// <param name="clientId">The player's connection id.</param>
        public SelfResourceRecipient(EntityID entity, uint clientId)
        {
            Entity = entity;
            ClientId = clientId;
        }

        /// <summary>The player's entity.</summary>
        public EntityID Entity { get; }

        /// <summary>The player's connection id.</summary>
        public uint ClientId { get; }
    }

    /// <summary>Seam: which players are in the zone right now and which client each belongs to.</summary>
    public interface ISelfResourceRecipientSource
    {
        /// <summary>Copies the players currently in the zone (with a live connection) into <paramref name="destination"/>. Allocation-free.</summary>
        /// <param name="destination">Receives the recipients; extra players beyond its length are not copied.</param>
        /// <returns>The number of recipients written.</returns>
        int CopyRecipients(Span<SelfResourceRecipient> destination);
    }

    /// <summary>
    /// Production <see cref="ISelfResourceRecipientSource"/>: every occupied player slot of the <see cref="ZoneSlotPool"/>
    /// whose connection has sent its <c>ZoneEntryAck</c> (<see cref="ZoneEntryReclamation.IsAcked"/>), except a disconnected session.
    /// </summary>
    /// <remarks>
    /// The ack gate matters: the client's session forwards non-session messages only once it is Entered (after its
    /// <c>ZoneEntryAck</c>) and drops them before that (Client State Mirror Story 001). A first send while the slot is still
    /// entering would be dropped and, with no later change, never repeated. Gated on the ack, the first send goes out in the
    /// first tick after it. A reconnect clears the ack (<see cref="ZoneEntryReclamation.RebindClient"/>), so the record is
    /// swept and the next ack sends afresh.
    /// </remarks>
    public sealed class PoolSelfResourceRecipientSource : ISelfResourceRecipientSource
    {
        private readonly ZoneSlotPool _pool;
        private readonly ZoneEntryReclamation _reclamation;

        /// <summary>Creates the source.</summary>
        /// <param name="pool">The zone's slot pool.</param>
        /// <param name="reclamation">The zone's entry tracker, which knows which connections have acked their entry.</param>
        /// <exception cref="ArgumentNullException"><paramref name="pool"/> or <paramref name="reclamation"/> is null.</exception>
        public PoolSelfResourceRecipientSource(ZoneSlotPool pool, ZoneEntryReclamation reclamation)
        {
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            _reclamation = reclamation ?? throw new ArgumentNullException(nameof(reclamation));
        }

        /// <inheritdoc />
        public int CopyRecipients(Span<SelfResourceRecipient> destination)
        {
            int count = 0;
            int max = _pool.MaxPlayers;
            for (int slot = 0; slot < max && count < destination.Length; slot++)
            {
                if (_pool.TryGetPlayerAtSlot(slot, out EntityID entity, out uint clientId)
                    && _pool.TryGetPlayer(entity, out ZonePlayerSlot player)
                    && player.State != ZoneSessionState.Disconnected_SessionActive
                    && _reclamation.IsAcked(clientId))
                {
                    destination[count++] = new SelfResourceRecipient(entity, clientId);
                }
            }

            return count;
        }
    }

    /// <summary>
    /// The self resource stream (Client State Mirror Story 002, TR-cui-010). Once per tick <see cref="Run"/> reads each
    /// player's HP, MP and maxima and sends one <see cref="SelfResourceUpdate"/> to that player's own client, through the
    /// R-U batch, when any of the four values differs from the last one sent, when the player has no record yet (just
    /// acked its entry) or is on a different connection than the record's, or when <see cref="RefreshTicks"/> have passed
    /// since the last send.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not an event hook: reading the values once per tick covers every change source (damage, cast cost, regeneration,
    /// potion, level-up, respawn) and gives at most one message per player per tick. A record of a player not seen in a
    /// run is forgotten at the end of that run, so a re-entry sends afresh.
    /// </para>
    /// <para>
    /// The refresh (user decision 2026-12-04): the R-U batch may drop this category under overflow, and the record already
    /// holds the dropped values, so without it a player idle at full HP / MP could keep stale values on the client. A
    /// resend every <see cref="SELF_RESOURCE_REFRESH_TICKS"/> (5 s) bounds that staleness at about 4 bytes per second
    /// per player. Records start at different ticks, so refreshes are spread over the interval.
    /// </para>
    /// <para>Storage is sized at construction; steady state allocates nothing. Tick thread only.</para>
    /// </remarks>
    public sealed class SelfResourceStreamStep : IZoneSimulationStep
    {
        /// <summary>Log prefix.</summary>
        public const string LOG_PREFIX = "[SelfResourceStream] ";

        /// <summary>Seconds between refreshes of unchanged values (tuning knob; networking-wire-protocol.md SelfResourceUpdate).</summary>
        public const int SELF_RESOURCE_REFRESH_SECONDS = 5;

        /// <summary>The refresh interval in server ticks: <see cref="SELF_RESOURCE_REFRESH_SECONDS"/> × <see cref="ServerTickLoop.TICK_RATE_HZ"/> (100 at 20 Hz).</summary>
        public const int SELF_RESOURCE_REFRESH_TICKS = SELF_RESOURCE_REFRESH_SECONDS * ServerTickLoop.TICK_RATE_HZ;

        private readonly IZoneEntityStatReader _stats;
        private readonly ISelfResourceRecipientSource _recipients;
        private readonly IRUBatchCollector _collector;
        private readonly int _capacity;
        private readonly uint _refreshTicks;
        private readonly SelfResourceRecipient[] _buffer;
        private readonly Dictionary<uint, int> _index;
        private readonly uint[] _keys;
        private readonly uint[] _clients;
        private readonly uint[] _sentTick;
        private readonly int[] _lastHp;
        private readonly int[] _lastMaxHp;
        private readonly int[] _lastMp;
        private readonly int[] _lastMaxMp;
        private readonly uint[] _stamp;
        private uint _run;
        private int _count;
        private bool _loggedError;

        /// <summary>Creates the step and pre-sizes the record storage.</summary>
        /// <param name="stats">HP, MP and maxima of the players.</param>
        /// <param name="recipients">Which players are in the zone and their clients.</param>
        /// <param name="collector">The R-U batch intake.</param>
        /// <param name="zoneCapacity">The zone's player capacity (at least 1); the recipient buffer and the record storage have this size.</param>
        /// <param name="refreshTicks">Ticks between refreshes of unchanged values (at least 1); defaults to <see cref="SELF_RESOURCE_REFRESH_TICKS"/>.</param>
        /// <exception cref="ArgumentNullException">A reference argument is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="zoneCapacity"/> or <paramref name="refreshTicks"/> is below 1.</exception>
        public SelfResourceStreamStep(IZoneEntityStatReader stats, ISelfResourceRecipientSource recipients,
            IRUBatchCollector collector, int zoneCapacity, int refreshTicks = SELF_RESOURCE_REFRESH_TICKS)
        {
            _stats = stats ?? throw new ArgumentNullException(nameof(stats));
            _recipients = recipients ?? throw new ArgumentNullException(nameof(recipients));
            _collector = collector ?? throw new ArgumentNullException(nameof(collector));
            if (zoneCapacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(zoneCapacity), zoneCapacity, "zoneCapacity must be at least 1.");
            }

            if (refreshTicks < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(refreshTicks), refreshTicks, "refreshTicks must be at least 1.");
            }

            _capacity = zoneCapacity;
            _refreshTicks = (uint)refreshTicks;
            _buffer = new SelfResourceRecipient[zoneCapacity];
            _index = new Dictionary<uint, int>(zoneCapacity);
            _keys = new uint[zoneCapacity];
            _clients = new uint[zoneCapacity];
            _sentTick = new uint[zoneCapacity];
            _lastHp = new int[zoneCapacity];
            _lastMaxHp = new int[zoneCapacity];
            _lastMp = new int[zoneCapacity];
            _lastMaxMp = new int[zoneCapacity];
            _stamp = new uint[zoneCapacity];
        }

        /// <summary>The number of per-player records currently kept.</summary>
        public int RecordCount => _count;

        /// <summary>Ticks between refreshes of unchanged values.</summary>
        public int RefreshTicks => (int)_refreshTicks;

        /// <inheritdoc />
        public void Run(uint currentTick, float deltaTime)
        {
            _run++;
            _loggedError = false;
            try
            {
                int count = _recipients.CopyRecipients(_buffer);
                for (int i = 0; i < count; i++)
                {
                    Process(_buffer[i], currentTick);
                }
            }
            catch (Exception ex)
            {
                LogErrorOnce(EntityID.Invalid, ex);
            }
            finally
            {
                Sweep();
            }
        }

        // A player that returns early (a throwing read) is not stamped, so the sweep forgets it and the next good read sends afresh.
        private void Process(SelfResourceRecipient recipient, uint tick)
        {
            int hp;
            int maxHp;
            int mp;
            int maxMp;
            try
            {
                hp = ResourceWireValue.ToWire(_stats.GetCurrentHP(recipient.Entity));
                maxHp = Math.Max(0, _stats.GetEffectiveStat(recipient.Entity, StatID.MaxHP));
                mp = ResourceWireValue.ToWire(_stats.GetCurrentMP(recipient.Entity));
                maxMp = Math.Max(0, _stats.GetEffectiveStat(recipient.Entity, StatID.MaxMP));
            }
            catch (Exception ex)
            {
                LogErrorOnce(recipient.Entity, ex);
                return;
            }

            if (Track(recipient, tick, hp, maxHp, mp, maxMp))
            {
                Send(recipient.ClientId, hp, maxHp, mp, maxMp);
            }
        }

        // Stamps the player and decides whether to send: no record, another connection, any value differs, or the
        // refresh interval has passed (uint subtraction is wrap-safe). Records what is sent.
        private bool Track(SelfResourceRecipient recipient, uint tick, int hp, int maxHp, int mp, int maxMp)
        {
            uint key = recipient.Entity.RawValue;
            if (_index.TryGetValue(key, out int slot))
            {
                _stamp[slot] = _run;
                bool same = _clients[slot] == recipient.ClientId && hp == _lastHp[slot] && maxHp == _lastMaxHp[slot]
                    && mp == _lastMp[slot] && maxMp == _lastMaxMp[slot];
                if (same && tick - _sentTick[slot] < _refreshTicks)
                {
                    return false;
                }

                Store(slot, recipient.ClientId, tick, hp, maxHp, mp, maxMp);
                return true;
            }

            // Defensive only: the recipient buffer and the storage share one size and unseen records are swept every
            // run, so a new key always finds room. If it ever did not, the player is sent to without being remembered.
            if (_count >= _capacity)
            {
                return true;
            }

            slot = _count++;
            _keys[slot] = key;
            _stamp[slot] = _run;
            Store(slot, recipient.ClientId, tick, hp, maxHp, mp, maxMp);
            _index.Add(key, slot);
            return true;
        }

        private void Store(int slot, uint clientId, uint tick, int hp, int maxHp, int mp, int maxMp)
        {
            _clients[slot] = clientId;
            _sentTick[slot] = tick;
            _lastHp[slot] = hp;
            _lastMaxHp[slot] = maxHp;
            _lastMp[slot] = mp;
            _lastMaxMp[slot] = maxMp;
        }

        private void Send(uint clientId, int hp, int maxHp, int mp, int maxMp)
        {
            var update = new SelfResourceUpdate(hp, maxHp, mp, maxMp);
            Span<byte> body = stackalloc byte[SelfResourceUpdate.BodySize];
            BatchSubMessageCodec.WriteSelfResourceUpdateBody(body, in update);
            _collector.Enqueue(clientId, RUBatchCategory.SelfResourceUpdate, SelfResourceUpdate.MessageTypeId, body);
        }

        // Drops every record not stamped in this run (swap-remove, no allocation).
        private void Sweep()
        {
            for (int i = _count - 1; i >= 0; i--)
            {
                if (_stamp[i] == _run)
                {
                    continue;
                }

                _index.Remove(_keys[i]);
                int last = _count - 1;
                if (i != last)
                {
                    _keys[i] = _keys[last];
                    _stamp[i] = _stamp[last];
                    Store(i, _clients[last], _sentTick[last], _lastHp[last], _lastMaxHp[last], _lastMp[last], _lastMaxMp[last]);
                    _index[_keys[i]] = i;
                }

                _count = last;
            }
        }

        private void LogErrorOnce(EntityID entity, Exception ex)
        {
            if (_loggedError)
            {
                return;
            }

            _loggedError = true;
            Debug.LogError(LOG_PREFIX + "stat or recipient read threw for " + entity + ": " + ex.GetType().Name + ": "
                + ex.Message + " (logged once per run).");
        }
    }
}
