using System;
using IronGrind.CharacterStats;

namespace IronGrind.Networking
{
    /// <summary>
    /// R-U batch sub-message carrying the owning player's own server-authoritative position, every tick
    /// (networking-wire-protocol.md <c>SelfPositionUpdate</c>, MessageTypeID 0x030C; Entity Display Story 004, TR-ent-004).
    /// Carried in the R-U batch's <see cref="RUBatchCategory.SelfPositionUpdate"/> category via <c>PendingSubMessage</c>.
    /// Sent to the owning client only, never zone-broadcast.
    /// </summary>
    /// <remarks>
    /// Positions are fixed-point ×100 (centimetres) per CR-NET-7.2; the server clamps each axis to ±327.67 m before
    /// encoding. The receiver asserts <see cref="EntityId"/> equals its own entity (<c>SelfPositionDirectionViolation</c>
    /// on mismatch). Encoded/decoded via <see cref="BatchSubMessageCodec.WriteSelfPositionUpdate"/> /
    /// <see cref="BatchSubMessageCodec.TryReadSelfPositionUpdate"/>.
    /// </remarks>
    /// <example>
    /// <code>
    /// var update = new SelfPositionUpdate(new EntityID(7), posX: 125, posY: 0, posZ: -350);
    /// Span&lt;byte&gt; buffer = stackalloc byte[SelfPositionUpdate.BatchSize];
    /// int written = BatchSubMessageCodec.WriteSelfPositionUpdate(buffer, in update);
    /// </code>
    /// </example>
    public readonly struct SelfPositionUpdate : IEquatable<SelfPositionUpdate>
    {
        /// <summary>Wire size of the body only (excludes the 4-byte sub-message header): 4+2+2+2 = 10 bytes.</summary>
        public const int BodySize = 10;

        /// <summary>Total wire size as an R-U batch sub-message: header + <see cref="BodySize"/> = 14 bytes.</summary>
        public const int BatchSize = BatchSubMessageFraming.SubMessageHeaderSize + BodySize;

        /// <summary>Wire <c>MessageTypeID</c> for <see cref="SelfPositionUpdate"/> (next free in the 0x0301-0x030B combat/HP cluster).</summary>
        public const ushort MessageTypeId = 0x030C;

        /// <summary>The owning player's own entity.</summary>
        public readonly EntityID EntityId;

        /// <summary>X position, fixed-point ×100 (cm).</summary>
        public readonly short PosX;

        /// <summary>Y position, fixed-point ×100 (cm).</summary>
        public readonly short PosY;

        /// <summary>Z position, fixed-point ×100 (cm).</summary>
        public readonly short PosZ;

        /// <summary>Initializes a new <see cref="SelfPositionUpdate"/>.</summary>
        /// <param name="entityId">The owning player's entity.</param>
        /// <param name="posX">X, ×100.</param>
        /// <param name="posY">Y, ×100.</param>
        /// <param name="posZ">Z, ×100.</param>
        public SelfPositionUpdate(EntityID entityId, short posX, short posY, short posZ)
        {
            EntityId = entityId;
            PosX = posX;
            PosY = posY;
            PosZ = posZ;
        }

        /// <inheritdoc/>
        public bool Equals(SelfPositionUpdate other)
            => EntityId == other.EntityId && PosX == other.PosX && PosY == other.PosY && PosZ == other.PosZ;

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is SelfPositionUpdate other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            int h = EntityId.GetHashCode();
            h = (h * 397) ^ PosX.GetHashCode();
            h = (h * 397) ^ PosY.GetHashCode();
            h = (h * 397) ^ PosZ.GetHashCode();
            return h;
        }

        /// <summary>Returns true if both updates have identical field values.</summary>
        public static bool operator ==(SelfPositionUpdate left, SelfPositionUpdate right) => left.Equals(right);

        /// <summary>Returns true if the updates differ in any field.</summary>
        public static bool operator !=(SelfPositionUpdate left, SelfPositionUpdate right) => !left.Equals(right);

        /// <inheritdoc/>
        public override string ToString()
            => $"SelfPositionUpdate(EntityId={EntityId}, PosX={PosX}, PosY={PosY}, PosZ={PosZ})";
    }
}
