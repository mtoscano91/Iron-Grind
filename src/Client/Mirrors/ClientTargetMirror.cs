using System;
using System.Collections.Generic;
using IronGrind.Client.Requests;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The local player's hostile and friendly target slots (Client State Mirror Story 006, TR-cui-010). Presenters read
    /// <see cref="ILocalTargetView"/> only; the mirror never writes to the server.
    /// </summary>
    /// <remarks>
    /// <para>Each selection is applied when <see cref="ClientTargetSelection"/> records it (its internal <c>Recorded</c>
    /// event), so two selections between view reads are both kept. It goes to the friendly slot when the id is a known
    /// player (snapshot player entries, <c>PlayerJoinedZone</c>, the local player) and otherwise to the hostile slot; 0
    /// clears both. A selection made before a zone exit is cleared by the exit. <c>EntityDied</c> (players and mobs) and
    /// <c>PlayerLeftZone</c> clear the id from whichever slot holds it; <c>MobLeftZone</c> clears the hostile slot only
    /// (Entity Display Story 007, TR-ent-006). No deselect is sent to the server: it drops an invalid target itself, and a
    /// respawned mob has a new id.</para>
    /// <para>The mirror does not register itself with the dispatcher: composition wires the handlers and the snapshot
    /// event. <c>EntityDied</c>, <c>PlayerJoinedZone</c>, <c>PlayerLeftZone</c> and <c>MobLeftZone</c> also feed the
    /// client entity registry, so composition registers one handler per type that calls both (Entity Display Story 009).
    /// A malformed body is ignored and logged once per message type per mirror.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var targets = new ClientTargetMirror(session, selection);
    /// dispatcher.Register(PlayerJoinedZone.MessageTypeId, targets.OnPlayerJoinedZone);
    /// dispatcher.Register(PlayerLeftZone.MessageTypeId, targets.OnPlayerLeftZone);
    /// dispatcher.AddZoneExitListener(targets);
    /// session.SnapshotAssembled += targets.OnSnapshotAssembled;
    /// // EntityDied and MobLeftZone have other consumers (the entity registry): call targets.OnEntityDied and
    /// // targets.OnMobLeftZone from the one handler registered for each type.
    /// </code>
    /// </example>
    public sealed class ClientTargetMirror : ILocalTargetView, IClientZoneExitListener
    {
        private readonly ClientZoneSession _session;
        private readonly ClientTargetSelection _selection;
        private readonly HashSet<uint> _knownPlayers = new HashSet<uint>();
        private uint _hostile;
        private uint _friendly;
        private bool _warnedJoined;
        private bool _warnedLeft;
        private bool _warnedDied;
        private bool _warnedMobLeft;

        /// <summary>Creates the mirror.</summary>
        /// <param name="session">The session whose <see cref="ClientZoneSession.LocalEntityId"/> is the local player.</param>
        /// <param name="selection">The record of the last target the client sent.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ClientTargetMirror(ClientZoneSession session, ClientTargetSelection selection)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _selection = selection ?? throw new ArgumentNullException(nameof(selection));
            _selection.Recorded += OnSelectionRecorded;
        }

        /// <inheritdoc/>
        public uint HostileTargetId => _hostile;

        /// <inheritdoc/>
        public uint FriendlyTargetId => _friendly;

        /// <inheritdoc/>
        public uint LocalPlayerEntityId => _session.LocalEntityId;

        /// <summary>Handler for <see cref="PlayerJoinedZone.MessageTypeId"/>: remembers the joined player's id.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body; only the leading entity id is read.</param>
        public void OnPlayerJoinedZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            // PlayerJoinedZoneCodec.TryReadBody allocates the name string; the body starts with the 4-byte entity id
            // (PlayerJoinedZoneCodec.WriteBody), so only that is read to keep the handler allocation free.
            if (body.Length < PlayerJoinedZone.MinBodySize)
            {
                WarnOnce(ref _warnedJoined, "PlayerJoinedZone", body.Length);
                return;
            }

            if (SnapshotLocalState.TryReadLeadingEntityId(body, out uint id) && id != 0u)
            {
                _knownPlayers.Add(id);
            }
        }

        /// <summary>Handler for <see cref="PlayerLeftZone.MessageTypeId"/>: forgets the player and clears the slot holding it.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnPlayerLeftZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PlayerLeftZoneCodec.TryReadBody(body, out PlayerLeftZone message))
            {
                WarnOnce(ref _warnedLeft, "PlayerLeftZone", body.Length);
                return;
            }

            uint id = message.EntityId.RawValue;
            _knownPlayers.Remove(id);
            ClearSlots(id);
        }

        /// <summary>Handler for <see cref="EntityDied.MessageTypeId"/>: clears the slot holding the dead entity.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnEntityDied(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!EntityDiedCodec.TryReadBody(body, out uint id))
            {
                WarnOnce(ref _warnedDied, "EntityDied", body.Length);
                return;
            }

            ClearSlots(id);
        }

        /// <summary>
        /// Handler for <see cref="MobLeftZone.MessageTypeId"/>: clears the hostile slot when it holds the removed mob
        /// (covers a missed <c>EntityDied</c>). The friendly slot is never touched.
        /// </summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body (4-byte entity id; length other than 4 or id 0 is malformed).</param>
        public void OnMobLeftZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!MobLeftZoneCodec.TryReadBody(body, out uint id))
            {
                WarnOnce(ref _warnedMobLeft, "MobLeftZone", body.Length);
                return;
            }

            if (_hostile == id)
            {
                _hostile = 0u;
            }
        }

        /// <summary>Handler for <see cref="ClientZoneSession.SnapshotAssembled"/>: remembers every player entry.</summary>
        /// <param name="buffer">The assembled snapshot buffer.</param>
        /// <param name="length">The payload length within <paramref name="buffer"/>.</param>
        public void OnSnapshotAssembled(byte[] buffer, int length)
        {
            if (buffer == null)
            {
                return;
            }

            var snapshot = new ReadOnlySpan<byte>(buffer, 0, length);
            int offset = 0;
            while (offset < snapshot.Length
                && EntityStateCodec.TryReadBody(snapshot.Slice(offset), out EntityState state, out int consumed)
                && consumed > 0)
            {
                if (state.Type == EntityType.Player)
                {
                    _knownPlayers.Add(state.EntityId.RawValue);
                }

                offset += consumed;
            }
        }

        /// <inheritdoc/>
        public void OnZoneExit()
        {
            _hostile = 0u;
            _friendly = 0u;
            _knownPlayers.Clear();
        }

        private void OnSelectionRecorded(uint id)
        {
            if (id == 0u)
            {
                _hostile = 0u;
                _friendly = 0u;
            }
            else if (id == _session.LocalEntityId || _knownPlayers.Contains(id))
            {
                _friendly = id;
            }
            else
            {
                _hostile = id;
            }
        }

        private void ClearSlots(uint id)
        {
            if (_friendly == id)
            {
                _friendly = 0u;
            }

            if (_hostile == id)
            {
                _hostile = 0u;
            }
        }

        private static void WarnOnce(ref bool warned, string messageName, int length)
        {
            if (warned)
            {
                return;
            }

            warned = true;
            Debug.LogWarning("[ClientTargetMirror] ignoring a malformed " + messageName + " body (" + length + " bytes); logged once");
        }
    }
}
