using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-owning-client consumable use rejection, <b>wire name <c>UseItemRejected</c></b>:
    /// <c>{ uint requestId; byte reason; }</c> - 5-byte body, R-OD priority path.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE190</c> (Consumable Use Story 001). The decoder is strict: any body
    /// length other than <see cref="BodySize"/> is malformed, and so is a reason byte that is not a defined
    /// <see cref="UseItemRejectedReason"/> (explicit range guard; <c>Enum.IsDefined</c> is not used, CR-NET-7.4).
    /// </remarks>
    public readonly struct UseItemRejected
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE190;

        /// <summary>Wire size of the body: 4 + 1 = 5 bytes.</summary>
        public const int BodySize = 5;

        /// <summary>Echoes <see cref="UseItemRequest.RequestId"/>.</summary>
        public readonly uint RequestId;

        /// <summary>Why the request was rejected.</summary>
        public readonly UseItemRejectedReason Reason;

        /// <summary>Creates the message.</summary>
        public UseItemRejected(uint requestId, UseItemRejectedReason reason)
        {
            RequestId = requestId;
            Reason = reason;
        }

        /// <summary>
        /// Writes the body at offset 0; false (nothing written) if the destination is shorter than
        /// <see cref="BodySize"/>.
        /// </summary>
        public bool Write(Span<byte> destination)
        {
            if (destination.Length < BodySize)
            {
                return false;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(0, 4), RequestId);
            destination[4] = (byte)Reason;
            return true;
        }

        /// <summary>
        /// Reads a body; false (no throw) unless it is exactly <see cref="BodySize"/> bytes with a defined reason.
        /// </summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out UseItemRejected message)
        {
            message = default;
            if (source.Length != BodySize)
            {
                return false;
            }

            byte raw = source[4];
            if (!(raw <= 5 || raw == 255))
            {
                return false;
            }

            message = new UseItemRejected(
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4)),
                (UseItemRejectedReason)raw);
            return true;
        }
    }
}
