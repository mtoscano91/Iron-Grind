using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-owning-client consumable use success, <b>wire name <c>UseItemResult</c></b>:
    /// <c>{ uint requestId; uint itemId; int newResourceValue; int newInventoryQuantity; }</c> - 16-byte body,
    /// R-OD priority path.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE18F</c> (Consumable Use Story 001). The decoder is strict: any body
    /// length other than <see cref="BodySize"/> is malformed.
    /// </remarks>
    public readonly struct UseItemResult
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE18F;

        /// <summary>Wire size of the body: 4 + 4 + 4 + 4 = 16 bytes.</summary>
        public const int BodySize = 16;

        /// <summary>Echoes <see cref="UseItemRequest.RequestId"/>.</summary>
        public readonly uint RequestId;

        /// <summary>Consumed item (echoes the request).</summary>
        public readonly uint ItemId;

        /// <summary>Authoritative HP or MP after the restore, floored to an integer (CR-NET-7.2).</summary>
        public readonly int NewResourceValue;

        /// <summary>TOTAL count of the item across all bag slots after the use (not a single stack).</summary>
        public readonly int NewInventoryQuantity;

        /// <summary>Creates the message.</summary>
        public UseItemResult(uint requestId, uint itemId, int newResourceValue, int newInventoryQuantity)
        {
            RequestId = requestId;
            ItemId = itemId;
            NewResourceValue = newResourceValue;
            NewInventoryQuantity = newInventoryQuantity;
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
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(8, 4), NewResourceValue);
            BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(12, 4), NewInventoryQuantity);
            return true;
        }

        /// <summary>Reads a body; false (no throw) unless it is exactly <see cref="BodySize"/> bytes.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out UseItemResult message)
        {
            message = default;
            if (source.Length != BodySize)
            {
                return false;
            }

            message = new UseItemResult(
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(4, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(source.Slice(8, 4)),
                BinaryPrimitives.ReadInt32LittleEndian(source.Slice(12, 4)));
            return true;
        }
    }
}
