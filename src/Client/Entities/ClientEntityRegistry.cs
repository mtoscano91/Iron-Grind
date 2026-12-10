using System;
using System.Collections.Generic;
using IronGrind.Client.Session;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Entities
{
    /// <summary>
    /// The client's single store of zone entities (ADR-017 Decision 1; Entity Display Story 005, TR-ent-005). It is the only
    /// client writer of entity state: the entry snapshot, <c>PlayerJoinedZone</c> / <c>PlayerLeftZone</c>,
    /// <c>MobEnteredZone</c> / <c>MobLeftZone</c>, <c>EntityDied</c> / <c>EntityRespawned</c> and <c>EntityHealthUpdate</c>
    /// fill it, and the per-tick positions (<c>EntityPositionUpdate</c>, <c>SelfPositionUpdate</c>; story 006) move it; zone exit
    /// clears it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Snapshot</b>: every decoded <c>EntityState</c> is added or overwritten (players are <see cref="ClientEntityKind.LocalPlayer"/>
    /// when the id is <see cref="ClientZoneSession.LocalEntityId"/>); entities missing from the snapshot are removed, so a
    /// re-request or reconnect snapshot replaces the view. A snapshot that stops decoding part-way applies the entries read
    /// before the bad one and removes nothing. A mob is dead in the snapshot when its HP is 0 and its max HP is above 0.
    /// The snapshot's position tick is the session's last server tick.
    /// </para>
    /// <para>
    /// <b>Messages</b>: an id the registry does not hold is ignored silently for leave, left, died, respawned and HP
    /// (quick spec R4). <c>MobEnteredZone</c> and <c>PlayerJoinedZone</c> for a known id overwrite it (<see cref="StateChanged"/>,
    /// not <see cref="Added"/>). An <c>EntityHealthUpdate</c> for the local player is ignored: its own HP comes from
    /// <c>SelfResourceUpdate</c> (quick spec R6). <c>EntityRespawned</c> clears the dead flag and sets the position; HP waits
    /// for the next HP message. A malformed body is dropped with one warning per message type per registry.
    /// </para>
    /// <para>
    /// <b>Entry gap</b> (quick spec R5): no buffer and no exemption — the session is Entered before any lifecycle message the
    /// server sends after the snapshot reaches the dispatcher (story 005 readiness, ADR-017 note).
    /// </para>
    /// <para>
    /// <b>Positions</b> (story 006, ADR-017 Decisions 2–3): <c>EntityPositionUpdate</c> (U-U position packet) and
    /// <c>SelfPositionUpdate</c> (R-U batch, local player only) store the position in metres with the batch's server tick; an
    /// update whose tick is not newer than the stored one is ignored (the two channels and the packets can reorder). A remote
    /// entity turns to the XZ direction of an update that moves it further than <c>FACING_MIN_MOVE_M</c> on XZ; the local
    /// player's facing is not stored here (<see cref="LastServerPositionSource"/> reads <see cref="ILocalFacingSource"/>). A
    /// <c>SelfPositionUpdate</c> for another id is dropped with one <c>SelfPositionDirectionViolation</c> warning per zone
    /// session (reset at zone exit). Per-tick positions raise no event: views read poses every frame through
    /// <see cref="IEntityPositionSource"/>.
    /// </para>
    /// <para>
    /// <b>Events</b> are raised after the change is committed, once per change (an update that changes nothing raises nothing);
    /// a snapshot raises <see cref="Removed"/>, then <see cref="Added"/>, then <see cref="StateChanged"/>. A throwing subscriber
    /// is logged and does not stop the remaining events (it does stop later subscribers of that one invocation). Handlers
    /// allocate nothing in the steady state, except <c>PlayerJoinedZone</c> (the name string) and the snapshot. The registry
    /// does not register itself: composition (story 009) wires the handlers, the snapshot event and the zone exit listener.
    /// Main thread only.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var entities = new ClientEntityRegistry(session);
    /// session.SnapshotAssembled += entities.OnSnapshotAssembled;
    /// dispatcher.Register(MobEnteredZone.MessageTypeId, entities.OnMobEnteredZone);
    /// dispatcher.AddZoneExitListener(entities);
    /// </code>
    /// </example>
    public sealed class ClientEntityRegistry : IClientEntityRegistry, IClientZoneExitListener
    {
        /// <summary>Log prefix.</summary>
        public const string LOG_PREFIX = "[ClientEntityRegistry] ";

        /// <summary>Initial capacity of the entity storage (a zone holds up to 50 players and its mobs).</summary>
        public const int INITIAL_CAPACITY = 256;

        private const float POSITION_SCALE = 100f;
        private const float FACING_SCALE = 10f;
        private const float FULL_TURN_DEG = 360f;

        // One malformed-body warning per message type.
        private enum Source
        {
            Snapshot = 0,
            PlayerJoinedZone,
            PlayerLeftZone,
            MobEnteredZone,
            MobLeftZone,
            EntityDied,
            EntityRespawned,
            EntityHealthUpdate,
            EntityPositionUpdate,
            SelfPositionUpdate,
            Count,
        }

        private readonly ClientZoneSession _session;
        private readonly Dictionary<uint, ClientEntity> _entities = new Dictionary<uint, ClientEntity>(INITIAL_CAPACITY);
        private readonly Dictionary<uint, string> _names = new Dictionary<uint, string>(INITIAL_CAPACITY);
        private readonly HashSet<uint> _seen = new HashSet<uint>();
        private readonly List<uint> _added = new List<uint>(INITIAL_CAPACITY);
        private readonly List<uint> _changed = new List<uint>(INITIAL_CAPACITY);
        private readonly List<uint> _removed = new List<uint>(INITIAL_CAPACITY);
        private readonly bool[] _warned = new bool[(int)Source.Count];
        private readonly float _facingMinMoveSqr;
        private bool _selfDirectionWarned;

        /// <summary>Creates an empty registry with <see cref="EntityDisplayConfig.DEFAULT_FACING_MIN_MOVE_M"/>.</summary>
        /// <param name="session">The session whose <see cref="ClientZoneSession.LocalEntityId"/> is the local player.</param>
        /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
        public ClientEntityRegistry(ClientZoneSession session)
            : this(session, EntityDisplayConfig.DEFAULT_FACING_MIN_MOVE_M)
        {
        }

        /// <summary>Creates an empty registry.</summary>
        /// <param name="session">The session whose <see cref="ClientZoneSession.LocalEntityId"/> is the local player.</param>
        /// <param name="facingMinMoveM">
        /// <c>FACING_MIN_MOVE_M</c> (<see cref="EntityDisplayConfig.ResolveFacingMinMoveM"/>); clamped with
        /// <see cref="EntityDisplayConfig.ClampFacingMinMoveM"/>.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
        public ClientEntityRegistry(ClientZoneSession session, float facingMinMoveM)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            float threshold = EntityDisplayConfig.ClampFacingMinMoveM(facingMinMoveM);
            _facingMinMoveSqr = threshold * threshold;
        }

        /// <inheritdoc/>
        public int Count => _entities.Count;

        /// <inheritdoc/>
        public event Action<uint> Added;

        /// <inheritdoc/>
        public event Action<uint> Removed;

        /// <inheritdoc/>
        public event Action<uint> StateChanged;

        /// <inheritdoc/>
        public bool TryGet(uint entityId, out ClientEntity entity) => _entities.TryGetValue(entityId, out entity);

        /// <inheritdoc/>
        public string GetName(uint entityId) => _names.TryGetValue(entityId, out string name) ? name : null;

        /// <inheritdoc/>
        /// <exception cref="ArgumentNullException"><paramref name="into"/> is null.</exception>
        public void CopyIds(List<uint> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            foreach (KeyValuePair<uint, ClientEntity> pair in _entities)
            {
                into.Add(pair.Key);
            }
        }

        /// <summary>Handler for <see cref="ClientZoneSession.SnapshotAssembled"/>: replaces the registry's entities with the snapshot's.</summary>
        /// <param name="buffer">The assembled snapshot buffer (concatenated <c>EntityState</c> bodies).</param>
        /// <param name="length">The payload length within <paramref name="buffer"/>.</param>
        public void OnSnapshotAssembled(byte[] buffer, int length)
        {
            if (buffer == null || length < 0 || length > buffer.Length)
            {
                WarnOnce(Source.Snapshot, length);
                return;
            }

            _seen.Clear();
            _added.Clear();
            _changed.Clear();
            _removed.Clear();
            bool complete = ApplySnapshotEntries(new ReadOnlySpan<byte>(buffer, 0, length), _session.LastServerTick);
            if (complete)
            {
                foreach (KeyValuePair<uint, ClientEntity> pair in _entities)
                {
                    if (!_seen.Contains(pair.Key))
                    {
                        _removed.Add(pair.Key);
                    }
                }

                for (int i = 0; i < _removed.Count; i++)
                {
                    _entities.Remove(_removed[i]);
                    _names.Remove(_removed[i]);
                }
            }

            RaiseAll(Removed, _removed);
            RaiseAll(Added, _added);
            RaiseAll(StateChanged, _changed);
        }

        // Adds or overwrites each decoded entry; returns false (after a warning) when an entry fails to decode.
        private bool ApplySnapshotEntries(ReadOnlySpan<byte> snapshot, uint tick)
        {
            int offset = 0;
            while (offset < snapshot.Length)
            {
                if (!EntityStateCodec.TryReadBody(snapshot.Slice(offset), out EntityState state, out int consumed) || consumed <= 0)
                {
                    WarnOnce(Source.Snapshot, snapshot.Length - offset);
                    return false;
                }

                offset += consumed;
                uint id = state.EntityId.RawValue;
                bool isPlayer = state.Type == EntityType.Player;
                var entity = new ClientEntity(id, KindOf(id, isPlayer), isPlayer ? (ushort)0 : state.MobTypeId,
                    ToMetres(state.PosX, state.PosY, state.PosZ), WireFacingDegrees(state.FacingAngle), tick,
                    state.CurrentHp, state.MaxHp,
                    isPlayer ? state.IsInDeadState : state.CurrentHp <= 0 && state.MaxHp > 0,
                    isPlayer ? state.Level : 0);
                string name = isPlayer ? state.CharacterName : null;
                bool known = _entities.TryGetValue(id, out ClientEntity old);
                bool nameChanged = SetName(id, name);
                _entities[id] = entity;
                if (!known)
                {
                    _added.Add(id);
                }
                else if ((nameChanged || !old.SameAs(entity)) && !_seen.Contains(id))
                {
                    _changed.Add(id);
                }

                _seen.Add(id);
            }

            return true;
        }

        /// <summary>Handler for <see cref="PlayerJoinedZone.MessageTypeId"/>: adds the player (or overwrites a known id).</summary>
        /// <param name="serverTick">The server tick (the position's tick).</param>
        /// <param name="body">The message body.</param>
        public void OnPlayerJoinedZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PlayerJoinedZoneCodec.TryReadBody(body, out PlayerJoinedZone message))
            {
                WarnOnce(Source.PlayerJoinedZone, body.Length);
                return;
            }

            uint id = message.EntityId.RawValue;
            bool known = _entities.TryGetValue(id, out ClientEntity old);
            var entity = new ClientEntity(id, KindOf(id, true), 0, ToMetres(message.PosX, message.PosY, message.PosZ),
                known ? old.FacingDegrees : 0f, serverTick, known ? old.CurrentHP : 0, known ? old.MaxHP : 0,
                known && old.IsDead, message.Level);
            bool nameChanged = SetName(id, message.CharacterName);
            Commit(id, known, old, entity, nameChanged);
        }

        /// <summary>Handler for <see cref="PlayerLeftZone.MessageTypeId"/>: removes the player; an unknown id is ignored.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnPlayerLeftZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PlayerLeftZoneCodec.TryReadBody(body, out PlayerLeftZone message))
            {
                WarnOnce(Source.PlayerLeftZone, body.Length);
                return;
            }

            RemoveKnown(message.EntityId.RawValue);
        }

        /// <summary>Handler for <see cref="MobEnteredZone.MessageTypeId"/>: adds the mob alive, or overwrites a known id (idempotent).</summary>
        /// <param name="serverTick">The server tick (the position's tick).</param>
        /// <param name="body">The message body.</param>
        public void OnMobEnteredZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!MobEnteredZoneCodec.TryReadBody(body, out uint id, out ushort mobTypeId, out Vector3 position,
                    out short facingAngle, out int currentHP, out int maxHP))
            {
                WarnOnce(Source.MobEnteredZone, body.Length);
                return;
            }

            bool known = _entities.TryGetValue(id, out ClientEntity old);
            var entity = new ClientEntity(id, ClientEntityKind.Mob, mobTypeId, position, WireFacingDegrees(facingAngle), serverTick,
                currentHP, maxHP, false, 0);
            bool nameChanged = SetName(id, null);
            Commit(id, known, old, entity, nameChanged);
        }

        /// <summary>Handler for <see cref="MobLeftZone.MessageTypeId"/>: removes the mob; an unknown id is ignored.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnMobLeftZone(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!MobLeftZoneCodec.TryReadBody(body, out uint id))
            {
                WarnOnce(Source.MobLeftZone, body.Length);
                return;
            }

            RemoveKnown(id);
        }

        /// <summary>Handler for <see cref="EntityDied.MessageTypeId"/>: marks a known player or mob dead.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnEntityDied(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!EntityDiedCodec.TryReadBody(body, out uint id))
            {
                WarnOnce(Source.EntityDied, body.Length);
                return;
            }

            if (_entities.TryGetValue(id, out ClientEntity old))
            {
                Commit(id, true, old, With(old, old.Position, old.PositionTick, old.CurrentHP, old.MaxHP, true), false);
            }
        }

        /// <summary>Handler for <see cref="EntityRespawned.MessageTypeId"/>: a known entity is alive again at the given position.</summary>
        /// <param name="serverTick">The server tick (the position's tick).</param>
        /// <param name="body">The message body.</param>
        public void OnEntityRespawned(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!EntityRespawnedCodec.TryReadBody(body, out uint id, out Vector3 position))
            {
                WarnOnce(Source.EntityRespawned, body.Length);
                return;
            }

            if (_entities.TryGetValue(id, out ClientEntity old))
            {
                Commit(id, true, old, With(old, position, serverTick, old.CurrentHP, old.MaxHP, false), false);
            }
        }

        /// <summary>
        /// Handler for <see cref="EntityHealthUpdate.MessageTypeId"/> (an R-U batch sub-message): stores a known entity's HP. The
        /// local player's self-slot update is ignored (quick spec R6).
        /// </summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The sub-message body (without the sub-message framing).</param>
        public void OnEntityHealthUpdate(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!BatchSubMessageCodec.TryReadEntityHealthUpdateBody(body, out EntityHealthUpdate message))
            {
                WarnOnce(Source.EntityHealthUpdate, body.Length);
                return;
            }

            uint id = message.EntityId.RawValue;
            if (id == _session.LocalEntityId || !_entities.TryGetValue(id, out ClientEntity old))
            {
                return;
            }

            Commit(id, true, old, With(old, old.Position, old.PositionTick, message.CurrentHP, message.MaxHP, old.IsDead), false);
        }

        /// <summary>
        /// Handler for <see cref="EntityPositionUpdate.MessageTypeId"/> (a U-U position packet sub-message): moves a known entity
        /// when <paramref name="serverTick"/> is newer than its stored tick. Raises no event.
        /// </summary>
        /// <param name="serverTick">The position packet's server tick.</param>
        /// <param name="body">The sub-message body (without the sub-message framing).</param>
        public void OnEntityPositionUpdate(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!BatchSubMessageCodec.TryReadEntityPositionUpdateBody(body, out EntityPositionUpdate message))
            {
                WarnOnce(Source.EntityPositionUpdate, body.Length);
                return;
            }

            ApplyPosition(message.EntityId.RawValue, message.PosX, message.PosY, message.PosZ, serverTick);
        }

        /// <summary>
        /// Handler for <see cref="SelfPositionUpdate.MessageTypeId"/> (an R-U batch sub-message): moves the local player when
        /// <paramref name="serverTick"/> is newer than its stored tick. Another id is dropped with one
        /// <c>SelfPositionDirectionViolation</c> warning per zone session. Raises no event.
        /// </summary>
        /// <param name="serverTick">The R-U batch's server tick.</param>
        /// <param name="body">The sub-message body (without the sub-message framing).</param>
        public void OnSelfPositionUpdate(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!BatchSubMessageCodec.TryReadSelfPositionUpdateBody(body, out SelfPositionUpdate message))
            {
                WarnOnce(Source.SelfPositionUpdate, body.Length);
                return;
            }

            uint id = message.EntityId.RawValue;
            if (id != _session.LocalEntityId)
            {
                if (!_selfDirectionWarned)
                {
                    _selfDirectionWarned = true;
                    Debug.LogWarning(LOG_PREFIX + "SelfPositionDirectionViolation: SelfPositionUpdate for entity " + id
                        + ", local entity is " + _session.LocalEntityId + "; dropped (logged once per zone session)");
                }

                return;
            }

            ApplyPosition(id, message.PosX, message.PosY, message.PosZ, serverTick);
        }

        // Newest tick wins; a remote entity turns towards an XZ move longer than FACING_MIN_MOVE_M.
        private void ApplyPosition(uint id, short x, short y, short z, uint tick)
        {
            if (!_entities.TryGetValue(id, out ClientEntity old) || tick <= old.PositionTick)
            {
                return;
            }

            Vector3 position = ToMetres(x, y, z);
            float facing = old.FacingDegrees;
            if (old.Kind != ClientEntityKind.LocalPlayer)
            {
                float dx = position.x - old.Position.x;
                float dz = position.z - old.Position.z;
                if (dx * dx + dz * dz > _facingMinMoveSqr)
                {
                    facing = YawDegrees(dx, dz);
                }
            }

            _entities[id] = new ClientEntity(old.EntityId, old.Kind, old.MobTypeId, position, facing, tick, old.CurrentHP,
                old.MaxHP, old.IsDead, old.Level);
        }

        // atan2(x, z) in degrees, clockwise from +Z, wrapped to [0, 360) (the CharacterFacing.YawDeg convention).
        private static float YawDegrees(float dx, float dz) => WrapDegrees(Mathf.Atan2(dx, dz) * Mathf.Rad2Deg);

        // Wire tenths of a degree (the server encodes atan2 in (-1800, 1800]) to degrees in [0, 360).
        private static float WireFacingDegrees(short tenths) => WrapDegrees(tenths / FACING_SCALE);

        private static float WrapDegrees(float degrees)
        {
            float wrapped = degrees % FULL_TURN_DEG;
            if (wrapped < 0f)
            {
                wrapped += FULL_TURN_DEG;
            }

            return wrapped >= FULL_TURN_DEG ? wrapped - FULL_TURN_DEG : wrapped;
        }

        /// <summary>
        /// Zone exit: removes every entity, raising <see cref="Removed"/> for each after the registry is empty, and re-arms the
        /// <c>SelfPositionDirectionViolation</c> warning.
        /// </summary>
        public void OnZoneExit()
        {
            _selfDirectionWarned = false;
            _removed.Clear();
            foreach (KeyValuePair<uint, ClientEntity> pair in _entities)
            {
                _removed.Add(pair.Key);
            }

            _entities.Clear();
            _names.Clear();
            RaiseAll(Removed, _removed);
        }

        private ClientEntityKind KindOf(uint id, bool isPlayer)
        {
            if (!isPlayer)
            {
                return ClientEntityKind.Mob;
            }

            return id != 0u && id == _session.LocalEntityId ? ClientEntityKind.LocalPlayer : ClientEntityKind.RemotePlayer;
        }

        private static ClientEntity With(in ClientEntity old, Vector3 position, uint positionTick, int currentHP, int maxHP, bool isDead)
            => new ClientEntity(old.EntityId, old.Kind, old.MobTypeId, position, old.FacingDegrees, positionTick, currentHP, maxHP,
                isDead, old.Level);

        private static Vector3 ToMetres(short x, short y, short z)
            => new Vector3(x / POSITION_SCALE, y / POSITION_SCALE, z / POSITION_SCALE);

        // Stores or drops the name; returns true when it changed (a string allocation happens only in the codec).
        private bool SetName(uint id, string name)
        {
            if (name == null)
            {
                return _names.Remove(id);
            }

            if (_names.TryGetValue(id, out string current) && string.Equals(current, name, StringComparison.Ordinal))
            {
                return false;
            }

            _names[id] = name;
            return true;
        }

        // Writes the entity, then raises Added (new) or StateChanged (anything differs).
        private void Commit(uint id, bool known, in ClientEntity old, in ClientEntity entity, bool nameChanged)
        {
            _entities[id] = entity;
            if (!known)
            {
                Raise(Added, id);
            }
            else if (nameChanged || !old.SameAs(entity))
            {
                Raise(StateChanged, id);
            }
        }

        private void RemoveKnown(uint id)
        {
            if (!_entities.Remove(id))
            {
                return;
            }

            _names.Remove(id);
            Raise(Removed, id);
        }

        private static void RaiseAll(Action<uint> handler, List<uint> ids)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                Raise(handler, ids[i]);
            }
        }

        private static void Raise(Action<uint> handler, uint id)
        {
            if (handler == null)
            {
                return;
            }

            try
            {
                handler(id);
            }
            catch (Exception ex)
            {
                Debug.LogError(LOG_PREFIX + "a subscriber threw for entity " + id + ": " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void WarnOnce(Source source, int length)
        {
            if (_warned[(int)source])
            {
                return;
            }

            _warned[(int)source] = true;
            Debug.LogWarning(LOG_PREFIX + "dropping a malformed " + source + " (" + length + " bytes); logged once per message type");
        }
    }
}
