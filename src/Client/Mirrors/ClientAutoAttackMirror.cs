using System;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The local player's auto-attack context: in combat and the beat counter (Client State Mirror Story 006,
    /// TR-cui-010). Presenters read <see cref="ILocalAutoAttackView"/> only; the mirror never writes to the server.
    /// </summary>
    /// <remarks>
    /// <para>In combat starts from the snapshot's local entry; after that it is true while the local
    /// <see cref="CycleTimerBroadcast"/> value changes between samples. <see cref="BeatSerial"/> goes up each time a
    /// sample is lower than the one before (a cycle reset) and is never reset, not even on zone exit. Nothing counts
    /// before a snapshot sets the first sample. <see cref="IsProhibited"/> is always false (no buff messages yet).</para>
    /// <para>The mirror does not register itself with the dispatcher: composition (story 012) wires the handler and the
    /// snapshot event. A malformed body is ignored and logged once per mirror.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var autoAttack = new ClientAutoAttackMirror(session);
    /// dispatcher.Register(CycleTimerBroadcast.MessageTypeId, autoAttack.OnCycleTimerBroadcast);
    /// dispatcher.AddZoneExitListener(autoAttack);
    /// session.SnapshotAssembled += autoAttack.OnSnapshotAssembled;
    /// </code>
    /// </example>
    public sealed class ClientAutoAttackMirror : ILocalAutoAttackView, IClientZoneExitListener
    {
        private readonly ClientZoneSession _session;
        private bool _hasPrevious;
        private ushort _previous;
        private bool _warnedMalformed;

        /// <summary>Creates the mirror.</summary>
        /// <param name="session">The session whose <see cref="ClientZoneSession.LocalEntityId"/> names the local entry.</param>
        /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
        public ClientAutoAttackMirror(ClientZoneSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
        }

        /// <inheritdoc/>
        public bool IsInCombat { get; private set; }

        /// <inheritdoc/>
        public bool IsProhibited => false;

        /// <inheritdoc/>
        public int BeatSerial { get; private set; }

        /// <summary>Handler for <see cref="CycleTimerBroadcast.MessageTypeId"/> (body without the sub-message framing).</summary>
        /// <param name="serverTick">The batch's server tick (unused).</param>
        /// <param name="body">The 6-byte body: entity id, cycle timer (0 to 10,000), little-endian.</param>
        public void OnCycleTimerBroadcast(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!BatchSubMessageCodec.TryReadCycleTimerBroadcastBody(body, out CycleTimerBroadcast message))
            {
                if (!_warnedMalformed)
                {
                    _warnedMalformed = true;
                    Debug.LogWarning("[ClientAutoAttackMirror] ignoring a malformed CycleTimerBroadcast body (" + body.Length + " bytes); logged once");
                }

                return;
            }

            if (!_hasPrevious || message.EntityId.RawValue != _session.LocalEntityId)
            {
                return;
            }

            ushort value = message.CycleTimer;
            IsInCombat = value != _previous;
            if (value < _previous)
            {
                BeatSerial++;
            }

            _previous = value;
        }

        /// <summary>Handler for <see cref="ClientZoneSession.SnapshotAssembled"/>: takes in combat and the first cycle sample from the local entry.</summary>
        /// <param name="buffer">The assembled snapshot buffer.</param>
        /// <param name="length">The payload length within <paramref name="buffer"/>.</param>
        public void OnSnapshotAssembled(byte[] buffer, int length)
        {
            if (buffer == null || !SnapshotLocalState.TryFindLocal(new ReadOnlySpan<byte>(buffer, 0, length), _session.LocalEntityId, out EntityState local))
            {
                return;
            }

            IsInCombat = local.IsInCombat;
            _previous = local.CycleTimer;
            _hasPrevious = true;
        }

        /// <inheritdoc/>
        public void OnZoneExit()
        {
            IsInCombat = false;
            _hasPrevious = false;
            _previous = 0;
        }
    }
}
