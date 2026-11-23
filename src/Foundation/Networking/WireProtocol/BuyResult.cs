using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-owning-client purchase success, <b>wire name <c>BuyResult</c></b>:
    /// <c>{ uint requestId; uint itemId; byte quantity; uint newGoldBalance; }</c> - 13-byte body, R-OD priority path.
    /// Success only; failures use the shop rejection messages.
    /// </summary>
    /// <remarks><see cref="MessageTypeId"/> <c>0xE181</c> (NPC Shop Story 003). The decoder checks length only.</remarks>
    public readonly struct BuyResult
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE181;

        /// <summary>Wire size of the body: 4 + 4 + 1 + 4 = 13 bytes.</summary>
        public const int BodySize = 13;

        /// <summary>Echoes <see cref="BuyRequest.RequestId"/>.</summary>
        public readonly uint RequestId;

        /// <summary>Purchased item (echoes the request).</summary>
        public readonly uint ItemId;

        /// <summary>Purchased quantity (echoes the request).</summary>
        public readonly byte Quantity;

        /// <summary>Authoritative gold balance after the debit.</summary>
        public readonly uint NewGoldBalance;

        /// <summary>Creates the message.</summary>
        public BuyResult(uint requestId, uint itemId, byte quantity, uint newGoldBalance)
        {
            RequestId = requestId;
            ItemId = itemId;
            Quantity = quantity;
            NewGoldBalance = newGoldBalance;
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
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(9, 4), NewGoldBalance);
            return true;
        }

        /// <summary>Reads a body; false (no throw) only if it is shorter than <see cref="BodySize"/>.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out BuyResult message)
        {
            message = default;
            if (source.Length < BodySize)
            {
                return false;
            }

            message = new BuyResult(
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(4, 4)),
                source[8],
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(9, 4)));
            return true;
        }
    }
}
