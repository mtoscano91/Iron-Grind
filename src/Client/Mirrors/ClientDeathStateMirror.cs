using System;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The one client-side "local player is dead" state (Client State Mirror Story 009, TR-cui-010; death-overlay.md
    /// Gap B / OQ-DO-3). Every presenter that blocks input reads <see cref="ILocalDeathStateView"/> from this one instance.
    /// </summary>
    /// <remarks>
    /// <para>Two states. <see cref="IsDead"/> is the panel state: true from <c>DeathStateEntered</c> (or a snapshot
    /// marking the local player dead) until <c>RespawnConfirmed</c> arrives at time T. <see cref="IsDeadOrRespawning"/>
    /// is the input state: true over the same span plus <see cref="RESPAWN_INPUT_BLOCK_SECONDS"/> after T, cleared by
    /// the first <see cref="Tick"/> at or past T + 0.7 s (death-overlay.md respawn timeline: "T + 0.7 s — touch input
    /// returns"). The death overlay times its gold ring from this constant.</para>
    /// <para>Only <c>DeathStateEntered</c>, <c>RespawnConfirmed</c> and the snapshot change the state; both messages
    /// apply only when their entity id is <see cref="ClientZoneSession.LocalEntityId"/>, never while it is 0 (before the
    /// identity). <c>EntityDied</c> / <c>EntityRespawned</c> are not handled here. A mismatched id or a malformed body is
    /// ignored and logged once per message type per mirror. Zone exit resets both states to alive; the next entry's snapshot decides.</para>
    /// <para>The mirror does not register itself: composition (story 012) wires the two handlers, the snapshot event and
    /// the exit listener, and calls <see cref="Tick"/> each <c>Update</c> after the dispatcher drain. Single-threaded,
    /// allocation free after the first warnings.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var death = new ClientDeathStateMirror(session, clock);
    /// dispatcher.Register(DeathStateEntered.MessageTypeId, death.OnDeathStateEntered);
    /// dispatcher.Register(RespawnConfirmed.MessageTypeId, death.OnRespawnConfirmed);
    /// dispatcher.AddZoneExitListener(death);
    /// session.SnapshotAssembled += death.OnSnapshotAssembled;
    /// // each Update: dispatcher.Drain(); death.Tick();
    /// </code>
    /// </example>
    public sealed class ClientDeathStateMirror : ILocalDeathStateView, IClientZoneExitListener
    {
        /// <summary>
        /// Seconds after <c>RespawnConfirmed</c> before input returns (death-overlay.md respawn timeline: the gold pulse
        /// ring ends at T + 0.7 s). The overlay spec owns the value.
        /// </summary>
        public const double RESPAWN_INPUT_BLOCK_SECONDS = 0.7;

        private readonly ClientZoneSession _session;
        private readonly IClientSessionClock _clock;
        private bool _isDead;
        private bool _isDeadOrRespawning;
        private bool _windowPending;
        private double _respawnTime;
        private bool _warnedEnteredMalformed;
        private bool _warnedConfirmedMalformed;
        private bool _warnedEnteredOtherId;
        private bool _warnedConfirmedOtherId;

        /// <summary>Creates the mirror, alive.</summary>
        /// <param name="session">The session whose <see cref="ClientZoneSession.LocalEntityId"/> is the local player.</param>
        /// <param name="clock">Monotonic clock for the input block after respawn.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ClientDeathStateMirror(ClientZoneSession session, IClientSessionClock clock)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <inheritdoc/>
        public bool IsDeadOrRespawning => _isDeadOrRespawning;

        /// <summary>
        /// The panel state: true from death until <c>RespawnConfirmed</c> (T). Client only; the death overlay epic reads
        /// it from this class.
        /// </summary>
        public bool IsDead => _isDead;

        /// <inheritdoc/>
        public event Action DeathStateChanged;

        /// <summary>Raised after <see cref="IsDead"/> changed.</summary>
        public event Action DeadChanged;

        /// <summary>Handler for <see cref="DeathStateEntered.MessageTypeId"/>: the local player died.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnDeathStateEntered(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!DeathStateEnteredCodec.TryReadBody(body, out uint entityId, out _))
            {
                if (!_warnedEnteredMalformed)
                {
                    _warnedEnteredMalformed = true;
                    Warn("a malformed DeathStateEntered body (" + body.Length + " bytes)");
                }

                return;
            }

            if (_session.LocalEntityId == 0u || entityId != _session.LocalEntityId)
            {
                if (!_warnedEnteredOtherId)
                {
                    _warnedEnteredOtherId = true;
                    Warn("DeathStateEntered for entity " + entityId + " (local " + _session.LocalEntityId + ")");
                }

                return;
            }

            Set(true, true);
        }

        /// <summary>
        /// Handler for <see cref="RespawnConfirmed.MessageTypeId"/>: clears <see cref="IsDead"/> now and starts the input
        /// block. Ignored while <see cref="IsDead"/> is false (alive, or already inside the block).
        /// </summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnRespawnConfirmed(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!RespawnConfirmedCodec.TryReadBody(body, out uint entityId))
            {
                if (!_warnedConfirmedMalformed)
                {
                    _warnedConfirmedMalformed = true;
                    Warn("a malformed RespawnConfirmed body (" + body.Length + " bytes)");
                }

                return;
            }

            if (_session.LocalEntityId == 0u || entityId != _session.LocalEntityId)
            {
                if (!_warnedConfirmedOtherId)
                {
                    _warnedConfirmedOtherId = true;
                    Warn("RespawnConfirmed for entity " + entityId + " (local " + _session.LocalEntityId + ")");
                }

                return;
            }

            if (!_isDead)
            {
                return;
            }

            _respawnTime = _clock.Now;
            _windowPending = true;
            Set(false, true);
        }

        /// <summary>
        /// Handler for <see cref="ClientZoneSession.SnapshotAssembled"/>: the local entry's <c>isInDeadState</c> sets both
        /// states and ends any pending input block (snapshots come only at entry, after the zone exit reset). No local
        /// entry changes nothing.
        /// </summary>
        /// <param name="buffer">The assembled snapshot buffer.</param>
        /// <param name="length">The payload length within <paramref name="buffer"/>.</param>
        public void OnSnapshotAssembled(byte[] buffer, int length)
        {
            if (buffer == null || !SnapshotLocalState.TryFindLocal(new ReadOnlySpan<byte>(buffer, 0, length), _session.LocalEntityId, out EntityState local))
            {
                return;
            }

            Set(local.IsInDeadState, local.IsInDeadState);
        }

        /// <summary>
        /// Advances the input block: once <see cref="RESPAWN_INPUT_BLOCK_SECONDS"/> have passed since
        /// <c>RespawnConfirmed</c>, <see cref="IsDeadOrRespawning"/> becomes false. Call once per frame.
        /// </summary>
        public void Tick()
        {
            if (_windowPending && _clock.Now - _respawnTime >= RESPAWN_INPUT_BLOCK_SECONDS)
            {
                Set(false, false);
            }
        }

        /// <inheritdoc/>
        public void OnZoneExit()
        {
            Set(false, false);
        }

        // Any explicit state change ends a pending input block; events fire after both values are set.
        private void Set(bool isDead, bool isDeadOrRespawning)
        {
            if (!(isDead == false && isDeadOrRespawning))
            {
                _windowPending = false;
            }

            bool deadChanged = _isDead != isDead;
            bool inputChanged = _isDeadOrRespawning != isDeadOrRespawning;
            _isDead = isDead;
            _isDeadOrRespawning = isDeadOrRespawning;

            if (deadChanged)
            {
                DeadChanged?.Invoke();
            }

            if (inputChanged)
            {
                DeathStateChanged?.Invoke();
            }
        }

        // Callers check and set their once-flag first, so the message string is only built the first time.
        private static void Warn(string what)
        {
            Debug.LogWarning("[ClientDeathStateMirror] ignoring " + what + "; logged once");
        }
    }
}
