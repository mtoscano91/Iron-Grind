using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Body-level codec for <see cref="MobLeftZone"/> (4-byte body, little-endian; networking-wire-protocol.md
    /// <c>MobLeftZone</c>). No allocation.
    /// </summary>
    public static class MobLeftZoneCodec
    {
        /// <summary>Writes the 4-byte body at offset 0 of <paramref name="destination"/>; returns 4.</summary>
        /// <param name="destination">At least <see cref="MobLeftZone.BodySize"/> bytes.</param>
        /// <param name="entityId">The raw entity id of the removed mob (never 0).</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="destination"/> is too short.</exception>
        /// <example>
        /// <code>
        /// Span&lt;byte&gt; body = stackalloc byte[MobLeftZone.BodySize];
        /// MobLeftZoneCodec.WriteBody(body, mob.RawValue);
        /// </code>
        /// </example>
        public static int WriteBody(Span<byte> destination, uint entityId)
        {
            if (destination.Length < MobLeftZone.BodySize)
            {
                throw new ArgumentOutOfRangeException(nameof(destination),
                    $"MobLeftZone body needs {MobLeftZone.BodySize} bytes, got {destination.Length}.");
            }

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(0, 4), entityId);
            return MobLeftZone.BodySize;
        }

        /// <summary>
        /// Attempts to decode the body. Returns <see langword="false"/> (outputs zero) if <paramref name="body"/> is
        /// not exactly <see cref="MobLeftZone.BodySize"/> bytes or the entity id is 0.
        /// </summary>
        /// <param name="body">The body bytes.</param>
        /// <param name="entityId">The decoded raw entity id.</param>
        /// <returns>True when the body is valid.</returns>
        public static bool TryReadBody(ReadOnlySpan<byte> body, out uint entityId)
        {
            entityId = 0;
            if (body.Length != MobLeftZone.BodySize)
            {
                return false;
            }

            uint id = BinaryPrimitives.ReadUInt32LittleEndian(body);
            if (id == 0)
            {
                return false;
            }

            entityId = id;
            return true;
        }
    }
}
