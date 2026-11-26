using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Client-to-server consumable use request, <b>wire name <c>UseItemRequest</c></b>:
    /// <c>{ uint requestId; uint itemId; byte quantity; }</c> - 9-byte body, R-OD priority path.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE18E</c> (Consumable Use Story 001). The decoder is strict: any body
    /// length other than <see cref="BodySize"/> is malformed. Quantity validation (must be 1) is server-side.
    /// </remarks>
    public readonly struct UseItemRequest
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE18E;

        /// <summary>Wire size of the body: 4 + 4 + 1 = 9 bytes.</summary>
        public const int BodySize = 9;

        /// <summary>Client-chosen request id, echoed by the response.</summary>
        public readonly uint RequestId;

        /// <summary>Item to consume.</summary>
        public readonly uint ItemId;

        /// <summary>Requested quantity (the server accepts only 1).</summary>
        public readonly byte Quantity;

        /// <summary>Creates the message.</summary>
        public UseItemRequest(uint requestId, uint itemId, byte quantity)
        {
            RequestId = requestId;
            ItemId = itemId;
            Quantity = quantity;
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
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(4, 4), ItemId);
            destination[8] = Quantity;
            return true;
        }

        /// <summary>Reads a body; false (no throw) unless it is exactly <see cref="BodySize"/> bytes.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out UseItemRequest message)
        {
            message = default;
            if (source.Length != BodySize)
            {
                return false;
            }

            message = new UseItemRequest(
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(4, 4)),
                source[8]);
            return true;
        }
    }
}
