using System;
using System.Buffers.Binary;
using UnityEngine;

namespace IronGrind.Networking
{
    /// <summary>
    /// Body-level codec for <see cref="MobEnteredZone"/> (22-byte body, little-endian; networking-wire-protocol.md
    /// <c>MobEnteredZone</c>). No allocation. The position is clamped to +-327.67 m per axis by
    /// <see cref="WireFixedPointCodec.EncodePosition"/>, which logs one aggregated warning when it clamps.
    /// </summary>
    public static class MobEnteredZoneCodec
    {
        /// <summary>Writes the 22-byte body at offset 0 of <paramref name="destination"/>; returns 22.</summary>
        /// <param name="destination">At least <see cref="MobEnteredZone.BodySize"/> bytes.</param>
        /// <param name="entityId">The raw entity id of the new mob (never 0).</param>
        /// <param name="mobTypeId">The mob type registry key (as <c>EntityState.mobTypeId</c>).</param>
        /// <param name="position">The spawn position in metres.</param>
        /// <param name="facingAngle">Facing in tenths of a degree, 0-3599.</param>
        /// <param name="currentHP">Current HP.</param>
        /// <param name="maxHP">Max HP.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="destination"/> is too short.</exception>
        /// <example>
        /// <code>
        /// Span&lt;byte&gt; body = stackalloc byte[MobEnteredZone.BodySize];
        /// MobEnteredZoneCodec.WriteBody(body, mob.RawValue, 7, new Vector3(12.75f, 0f, -85.23f), 900, 120, 120);
        /// </code>
        /// </example>
        public static int WriteBody(Span<byte> destination, uint entityId, ushort mobTypeId, Vector3 position,
            short facingAngle, int currentHP, int maxHP)
        {
            if (destination.Length < MobEnteredZone.BodySize)
            {
                throw new ArgumentOutOfRangeException(nameof(destination),
                    $"MobEnteredZone body needs {MobEnteredZone.BodySize} bytes, got {destination.Length}.");
            }

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(0, 4), entityId);
            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(4, 2), mobTypeId);
            WireFixedPointCodec.EncodePosition(destination.Slice(6, WireFixedPointCodec.PositionWireSize), position);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(12, 2), facingAngle);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(14, 4), currentHP);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(18, 4), maxHP);
            return MobEnteredZone.BodySize;
        }

        /// <summary>
        /// Attempts to decode the body. Returns <see langword="false"/> (all outputs zero) if <paramref name="body"/>
        /// is not exactly <see cref="MobEnteredZone.BodySize"/> bytes, the entity id is 0, or the facing angle is
        /// outside 0-<see cref="MobEnteredZone.MaxFacingAngle"/>.
        /// </summary>
        /// <param name="body">The body bytes.</param>
        /// <param name="entityId">The decoded raw entity id.</param>
        /// <param name="mobTypeId">The decoded mob type id.</param>
        /// <param name="position">The decoded position in metres (centimetre precision).</param>
        /// <param name="facingAngle">The decoded facing in tenths of a degree.</param>
        /// <param name="currentHP">The decoded current HP.</param>
        /// <param name="maxHP">The decoded max HP.</param>
        /// <returns>True when the body is valid.</returns>
        public static bool TryReadBody(ReadOnlySpan<byte> body, out uint entityId, out ushort mobTypeId,
            out Vector3 position, out short facingAngle, out int currentHP, out int maxHP)
        {
            entityId = 0;
            mobTypeId = 0;
            position = default;
            facingAngle = 0;
            currentHP = 0;
            maxHP = 0;

            if (body.Length != MobEnteredZone.BodySize)
            {
                return false;
            }

            uint id = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(0, 4));
            short facing = BinaryPrimitives.ReadInt16LittleEndian(body.Slice(12, 2));
            if (id == 0 || facing < 0 || facing > MobEnteredZone.MaxFacingAngle)
            {
                return false;
            }

            entityId = id;
            mobTypeId = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(4, 2));
            position = WireFixedPointCodec.DecodePosition(body.Slice(6, WireFixedPointCodec.PositionWireSize));
            facingAngle = facing;
            currentHP = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(14, 4));
            maxHP = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(18, 4));
            return true;
        }
    }
}
