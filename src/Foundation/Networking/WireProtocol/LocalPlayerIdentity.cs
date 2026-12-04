using System;
using IronGrind.CharacterStats;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server to owning client, once per zone entry (Client State Mirror Story 014): the entity id the server minted for
    /// the client's own player (CR-ZI-8 between steps 5 and 6). Sent cap-exempt immediately before the zone snapshot on the
    /// same ordered channel, so it arrives before every snapshot fragment. The client needs it for the sender id of its
    /// request envelopes and for the "receiver asserts entityId == localPlayerEntityId" rules.
    /// </summary>
    public readonly struct LocalPlayerIdentity : IEquatable<LocalPlayerIdentity>
    {
        /// <summary>Wire <c>MessageTypeID</c> (R-OD range, next after <c>ActionBarLayoutMessage</c> 0xE1A1).</summary>
        public const ushort MessageTypeId = 0xE1A2;

        /// <summary>Body size in bytes: one uint32 entity id.</summary>
        public const int BodySize = 4;

        /// <summary>Total wire size: <see cref="ServerMessageEnvelope"/> plus <see cref="BodySize"/> = 14 bytes.</summary>
        public const int WireSize = ServerMessageEnvelope.WireSize + BodySize;

        /// <summary>The client's own player entity id (never <see cref="EntityID.Invalid"/> on the wire).</summary>
        public readonly EntityID EntityId;

        /// <summary>Initializes a new <see cref="LocalPlayerIdentity"/>.</summary>
        /// <param name="entityId">The client's own entity id.</param>
        public LocalPlayerIdentity(EntityID entityId)
        {
            EntityId = entityId;
        }

        /// <inheritdoc/>
        public bool Equals(LocalPlayerIdentity other) => EntityId.Equals(other.EntityId);

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is LocalPlayerIdentity other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => EntityId.GetHashCode();

        /// <summary>Returns true if both identities hold the same entity id.</summary>
        public static bool operator ==(LocalPlayerIdentity left, LocalPlayerIdentity right) => left.Equals(right);

        /// <summary>Returns true if the identities differ.</summary>
        public static bool operator !=(LocalPlayerIdentity left, LocalPlayerIdentity right) => !left.Equals(right);

        /// <inheritdoc/>
        public override string ToString() => $"LocalPlayerIdentity(EntityId={EntityId.RawValue})";
    }
}
