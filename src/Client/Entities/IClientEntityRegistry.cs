using System;
using System.Collections.Generic;
using UnityEngine;

namespace IronGrind.Client.Entities
{
    /// <summary>What a client-side zone entity is (ADR-017 Key Interfaces).</summary>
    public enum ClientEntityKind : byte
    {
        /// <summary>The player this client controls (its id is <c>ClientZoneSession.LocalEntityId</c>).</summary>
        LocalPlayer,

        /// <summary>Another player in the zone.</summary>
        RemotePlayer,

        /// <summary>A mob.</summary>
        Mob,
    }

    /// <summary>
    /// One zone entity as the client knows it (ADR-017 Key Interfaces; Entity Display Story 005). A value copy: read it
    /// again from <see cref="IClientEntityRegistry.TryGet"/> after <see cref="IClientEntityRegistry.StateChanged"/>.
    /// </summary>
    public readonly struct ClientEntity
    {
        /// <summary>The raw entity id.</summary>
        public readonly uint EntityId;

        /// <summary>Local player, remote player or mob.</summary>
        public readonly ClientEntityKind Kind;

        /// <summary>The mob type id; 0 for players.</summary>
        public readonly ushort MobTypeId;

        /// <summary>The last server position, in metres (wire ×100 cm ÷ 100).</summary>
        public readonly Vector3 Position;

        /// <summary>
        /// Facing in degrees, clockwise from +Z, in [0, 360): wire tenths of a degree ÷ 10, wrapped; for remote entities, then
        /// the direction of the last move (story 006). 0 when the message carried none.
        /// </summary>
        public readonly float FacingDegrees;

        /// <summary>The server tick <see cref="Position"/> came from.</summary>
        public readonly uint PositionTick;

        /// <summary>Current HP.</summary>
        public readonly int CurrentHP;

        /// <summary>Max HP.</summary>
        public readonly int MaxHP;

        /// <summary>True while dead (players: from the snapshot's <c>isInDeadState</c> or <c>EntityDied</c>; mobs: <c>EntityDied</c> or 0 HP in the snapshot).</summary>
        public readonly bool IsDead;

        /// <summary>Player level; 0 for mobs.</summary>
        public readonly int Level;

        /// <summary>Creates an entity value.</summary>
        /// <param name="entityId">The raw entity id.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="mobTypeId">The mob type id (0 for players).</param>
        /// <param name="position">Position in metres.</param>
        /// <param name="facingDegrees">Facing in degrees.</param>
        /// <param name="positionTick">The server tick of the position.</param>
        /// <param name="currentHP">Current HP.</param>
        /// <param name="maxHP">Max HP.</param>
        /// <param name="isDead">Dead flag.</param>
        /// <param name="level">Player level (0 for mobs).</param>
        public ClientEntity(uint entityId, ClientEntityKind kind, ushort mobTypeId, Vector3 position, float facingDegrees,
            uint positionTick, int currentHP, int maxHP, bool isDead, int level)
        {
            EntityId = entityId;
            Kind = kind;
            MobTypeId = mobTypeId;
            Position = position;
            FacingDegrees = facingDegrees;
            PositionTick = positionTick;
            CurrentHP = currentHP;
            MaxHP = maxHP;
            IsDead = isDead;
            Level = level;
        }

        /// <summary>Returns true when every field equals <paramref name="other"/>'s.</summary>
        /// <param name="other">The other value.</param>
        /// <returns>Whether nothing differs.</returns>
        public bool SameAs(in ClientEntity other)
            => EntityId == other.EntityId && Kind == other.Kind && MobTypeId == other.MobTypeId && Position == other.Position
                && FacingDegrees == other.FacingDegrees && PositionTick == other.PositionTick && CurrentHP == other.CurrentHP
                && MaxHP == other.MaxHP && IsDead == other.IsDead && Level == other.Level;

        /// <inheritdoc/>
        public override string ToString()
            => $"ClientEntity({EntityId}, {Kind}, type={MobTypeId}, pos={Position}, facing={FacingDegrees}, tick={PositionTick}, "
                + $"hp={CurrentHP}/{MaxHP}, dead={IsDead}, level={Level})";
    }

    /// <summary>
    /// The read side of the client's one store of zone entities (ADR-017 Decision 1). Events are raised after the change is
    /// committed, so a handler that reads the registry sees the new state.
    /// </summary>
    public interface IClientEntityRegistry
    {
        /// <summary>The number of entities.</summary>
        int Count { get; }

        /// <summary>Reads an entity.</summary>
        /// <param name="entityId">The raw entity id.</param>
        /// <param name="entity">The entity when found.</param>
        /// <returns>True when the entity is known.</returns>
        bool TryGet(uint entityId, out ClientEntity entity);

        /// <summary>A player's display name; null for mobs and unknown ids.</summary>
        /// <param name="entityId">The raw entity id.</param>
        /// <returns>The name, or null.</returns>
        string GetName(uint entityId);

        /// <summary>Clears <paramref name="into"/> and fills it with every entity id (caller-owned list, no allocation once sized).</summary>
        /// <param name="into">The list to fill.</param>
        void CopyIds(List<uint> into);

        /// <summary>An entity was added (id).</summary>
        event Action<uint> Added;

        /// <summary>An entity was removed (id).</summary>
        event Action<uint> Removed;

        /// <summary>An entity's state changed: dead / alive, HP, position from a lifecycle message, name or level (id).</summary>
        event Action<uint> StateChanged;
    }
}
