using System;
using System.Collections.Generic;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// The zone's <see cref="LogoutRequest"/> handling (TD-103, quick spec <c>design/quick-specs/client-logout-2026-12-11.md</c>
    /// rules 3-7): the client's explicit disconnect starts the clean-logout path, and the server closes the transport
    /// when the save succeeds. No reply message is sent.
    /// </summary>
    /// <remarks>
    /// <para><b>Record in the callback, act on the tick.</b> <see cref="OnConnectionMessage"/> runs inside the receive
    /// callback and only records the connection id. <see cref="Drain"/> runs on the tick (wiring step, after the
    /// activity drain and before <c>EvaluateTimeouts</c>): for each recorded connection it finds the player slot,
    /// and when the slot's account is <c>Connected</c> it calls the clean-logout seam
    /// (<see cref="SessionEndCoordinator.BeginCleanLogout"/> in production).</para>
    /// <para><b>Outcomes.</b> Save <c>Success</c>: the coordinator has already removed the entity and sent
    /// <c>PlayerLeftZone(Graceful)</c>; this class then closes the connection. Any other result: one warning, the
    /// connection stays open (the client closes it after <c>LOGOUT_CLOSE_TIMEOUT_SECONDS</c>). A session end already
    /// in flight (a second request, an eviction): ignored. No slot, or an account that is not <c>Connected</c>: one
    /// <c>UnexpectedLogoutRequest</c> warning per connection. A non-empty body never reaches this class: the dispatcher
    /// drops it as malformed (descriptor body limit 0).</para>
    /// <para>Tick thread only (except <see cref="OnConnectionMessage"/>). <see cref="Drain"/> allocates nothing when no
    /// request is recorded; a started logout allocates its result callback.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var intake = new ZoneLogoutIntake(pool, isConnected, ends.BeginCleanLogout, reclamation.CloseConnection, capacity: 64);
    /// ZoneLogoutIntake.Register(dispatcher, intake);
    /// // each tick: intake.Drain(currentTick);
    /// </code>
    /// </example>
    internal sealed class ZoneLogoutIntake : IConnectionMessageSink
    {
        /// <summary>Upper bound of the per-connection warning set; it is cleared when full.</summary>
        internal const int MAX_WARNED_CONNECTIONS = 256;

        private const string LOG_PREFIX = "[ZoneLogoutIntake]";

        /// <summary>The connection-level descriptor: empty body, no sender EntityID.</summary>
        public static readonly ConnectionMessageDescriptor Descriptor = new ConnectionMessageDescriptor(
            LogoutRequest.MessageTypeId, maxBodyBytes: LogoutRequest.BodySize, carriesSenderEntityId: false);

        private readonly ZoneSlotPool _pool;
        private readonly Func<uint, bool> _isConnected;
        private readonly Func<uint, Action<CharacterSaveResult>, bool> _beginCleanLogout;
        private readonly Action<uint> _closeConnection;
        private readonly int _capacity;
        private readonly List<uint> _recorded;
        private readonly HashSet<uint> _warned = new HashSet<uint>();
        private int _overflow;

        /// <summary>Creates the intake.</summary>
        /// <param name="pool">The slot pool; a connection's account is read from its player slot.</param>
        /// <param name="isConnected">True when the account's session is <c>Connected</c>.</param>
        /// <param name="beginCleanLogout">
        /// Starts the clean logout; false when a session end is already in flight. Production:
        /// <see cref="SessionEndCoordinator.BeginCleanLogout"/>.
        /// </param>
        /// <param name="closeConnection">Closes a connection with no message (never throws).</param>
        /// <param name="capacity">Requests recorded per tick at most; extra ones are counted and reported by one warning.</param>
        /// <exception cref="ArgumentNullException">A reference argument is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is below 1.</exception>
        public ZoneLogoutIntake(ZoneSlotPool pool, Func<uint, bool> isConnected,
            Func<uint, Action<CharacterSaveResult>, bool> beginCleanLogout, Action<uint> closeConnection, int capacity)
        {
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            _isConnected = isConnected ?? throw new ArgumentNullException(nameof(isConnected));
            _beginCleanLogout = beginCleanLogout ?? throw new ArgumentNullException(nameof(beginCleanLogout));
            _closeConnection = closeConnection ?? throw new ArgumentNullException(nameof(closeConnection));
            if (capacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), capacity, $"{LOG_PREFIX} capacity must be at least 1.");
            }

            _capacity = capacity;
            _recorded = new List<uint>(capacity);
        }

        /// <summary>Requests recorded and not yet drained.</summary>
        public int PendingCount => _recorded.Count;

        /// <summary>Registers <see cref="Descriptor"/> with <paramref name="intake"/> as its sink. Does not seal the dispatcher.</summary>
        /// <param name="dispatcher">The dispatcher to register on.</param>
        /// <param name="intake">The sink.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public static void Register(IInboundRequestDispatcher dispatcher, ZoneLogoutIntake intake)
        {
            if (dispatcher == null)
            {
                throw new ArgumentNullException(nameof(dispatcher));
            }

            if (intake == null)
            {
                throw new ArgumentNullException(nameof(intake));
            }

            dispatcher.RegisterConnectionLevel(Descriptor, intake);
        }

        /// <summary>Records one <see cref="LogoutRequest"/> (receive callback; records only, never logs). A connection already recorded since the last drain is ignored, so repeats from one client cannot use up the shared capacity.</summary>
        /// <param name="clientId">The connection the message arrived on.</param>
        /// <param name="messageTypeId">Always <see cref="LogoutRequest.MessageTypeId"/>; not inspected.</param>
        /// <param name="senderEntityId">Not carried by this type.</param>
        /// <param name="body">Empty.</param>
        public void OnConnectionMessage(uint clientId, ushort messageTypeId, EntityID senderEntityId, ReadOnlySpan<byte> body)
        {
            if (_recorded.Contains(clientId))
            {
                return;
            }

            if (_recorded.Count >= _capacity)
            {
                if (_overflow < int.MaxValue)
                {
                    _overflow++;
                }

                return;
            }

            _recorded.Add(clientId);
        }

        /// <summary>Applies the recorded requests (quick spec rules 4-7). Never throws.</summary>
        /// <param name="currentTick">The tick being run (logged only).</param>
        public void Drain(uint currentTick)
        {
            if (_overflow > 0)
            {
                Debug.LogWarning($"{LOG_PREFIX} LogoutRequestOverflow: {_overflow} request(s) above {_capacity} per tick dropped at tick {currentTick}.");
                _overflow = 0;
            }

            int count = _recorded.Count;
            if (count == 0)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                try
                {
                    Apply(_recorded[i], currentTick);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LOG_PREFIX} logout of client {_recorded[i]} failed at tick {currentTick}.\n{ex}");
                }
            }

            _recorded.Clear();
        }

        private void Apply(uint clientId, uint currentTick)
        {
            if (!TryGetAccount(clientId, out uint accountId) || !_isConnected(accountId))
            {
                WarnUnexpected(clientId, currentTick);
                return;
            }

            bool started = _beginCleanLogout(accountId, result => OnResult(clientId, accountId, result));
            if (started)
            {
                Debug.Log($"{LOG_PREFIX} Clean logout started for account {accountId} (client {clientId}) at tick {currentTick}.");
            }
        }

        private void OnResult(uint clientId, uint accountId, CharacterSaveResult result)
        {
            if (result != CharacterSaveResult.Success)
            {
                Debug.LogWarning($"{LOG_PREFIX} LogoutSaveFailed: account {accountId} (client {clientId}) result {result}; the session stays Connected and the connection open.");
                return;
            }

            Debug.Log($"{LOG_PREFIX} Clean logout done for account {accountId}; closing client {clientId}.");
            _closeConnection(clientId);
        }

        private bool TryGetAccount(uint clientId, out uint accountId)
        {
            int capacity = _pool.MaxPlayers;
            for (int i = 0; i < capacity; i++)
            {
                if (_pool.TryGetPlayerAtSlot(i, out EntityID id, out uint slotClient) && slotClient == clientId
                    && _pool.TryGetPlayer(id, out ZonePlayerSlot slot))
                {
                    accountId = slot.Account.RawValue;
                    return true;
                }
            }

            accountId = 0u;
            return false;
        }

        private void WarnUnexpected(uint clientId, uint currentTick)
        {
            if (_warned.Contains(clientId))
            {
                return;
            }

            if (_warned.Count >= MAX_WARNED_CONNECTIONS)
            {
                _warned.Clear();
            }

            _warned.Add(clientId);
            Debug.LogWarning($"{LOG_PREFIX} UnexpectedLogoutRequest: client {clientId} has no player slot or its session is not Connected (tick {currentTick}); ignored.");
        }
    }
}
