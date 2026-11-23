using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-owning-client sale success, <b>wire name <c>SellResult</c></b>:
    /// <c>{ uint requestId; uint itemId; byte quantitySold; uint goldEarned; uint newGoldBalance; }</c> - 17-byte body,
    /// R-OD priority path. Success only; failures use the shop rejection messages.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE183</c> (NPC Shop Story 003). The decoder checks length only.
    /// <see cref="GoldEarned"/> may be below price x quantity when the balance was clamped at the gold cap.
    /// </remarks>
    public readonly struct SellResult
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE183;

        /// <summary>Wire size of the body: 4 + 4 + 1 + 4 + 4 = 17 bytes.</summary>
        public const int BodySize = 17;

        /// <summary>Echoes <see cref="SellRequest.RequestId"/>.</summary>
        public readonly uint RequestId;

        /// <summary>Sold item (echoes the request).</summary>
        public readonly uint ItemId;

        /// <summary>Units actually removed from the slot.</summary>
        public readonly byte QuantitySold;

        /// <summary>Gold actually credited.</summary>
        public readonly uint GoldEarned;

        /// <summary>Authoritative gold balance after the credit.</summary>
        public readonly uint NewGoldBalance;

        /// <summary>Creates the message.</summary>
        public SellResult(uint requestId, uint itemId, byte quantitySold, uint goldEarned, uint newGoldBalance)
        {
            RequestId = requestId;
            ItemId = itemId;
            QuantitySold = quantitySold;
            GoldEarned = goldEarned;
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
            destination[8] = QuantitySold;
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(9, 4), GoldEarned);
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(13, 4), NewGoldBalance);
            return true;
        }

        /// <summary>Reads a body; false (no throw) only if it is shorter than <see cref="BodySize"/>.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out SellResult message)
        {
            message = default;
            if (source.Length < BodySize)
            {
                return false;
            }

            message = new SellResult(
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(4, 4)),
                source[8],
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(9, 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(13, 4)));
            return true;
        }
    }
}
