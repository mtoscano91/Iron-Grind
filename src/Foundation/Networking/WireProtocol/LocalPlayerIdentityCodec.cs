using System;
using System.Buffers.Binary;
using IronGrind.CharacterStats;

namespace IronGrind.Networking
{
    /// <summary>Little-endian body codec for <see cref="LocalPlayerIdentity"/> (Client State Mirror Story 014). Allocation free.</summary>
    public static class LocalPlayerIdentityCodec
    {
        /// <summary>Writes the 4-byte body.</summary>
        /// <param name="destination">At least <see cref="LocalPlayerIdentity.BodySize"/> bytes.</param>
        /// <param name="message">The message.</param>
        /// <returns>The number of bytes written (<see cref="LocalPlayerIdentity.BodySize"/>).</returns>
        public static int WriteBody(Span<byte> destination, in LocalPlayerIdentity message)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(destination, message.EntityId.RawValue);
            return LocalPlayerIdentity.BodySize;
        }

        /// <summary>Reads the body strictly: the length must be exactly 4 and the entity id must not be 0.</summary>
        /// <param name="body">The body bytes (after the envelope).</param>
        /// <param name="message">The decoded message; default on failure.</param>
        /// <returns>True when the body is valid.</returns>
        public static bool TryReadBody(ReadOnlySpan<byte> body, out LocalPlayerIdentity message)
        {
            message = default;
            if (body.Length != LocalPlayerIdentity.BodySize)
            {
                return false;
            }

            uint raw = BinaryPrimitives.ReadUInt32LittleEndian(body);
            if (raw == 0u)
            {
                return false;
            }

            message = new LocalPlayerIdentity(new EntityID(raw));
            return true;
        }
    }
}
