using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Client-to-server shop purchase request, <b>wire name <c>BuyRequest</c></b>:
    /// <c>{ uint requestId; uint itemId; byte quantity; }</c> - 9-byte body, R-OD priority path.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE180</c> (NPC Shop Story 003). The decoder checks length only: quantity 0 decodes,
    /// so the handler can answer <see cref="RejectedInvalidQuantity"/> (npc-shop.md CR-SHOP-5 step 2). The server dedups on
    /// <c>(charId, messageType, requestId)</c> (ADR-001 A1).
    /// </remarks>
    public readonly struct BuyRequest
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE180;

        /// <summary>Wire size of the body: 4 + 4 + 1 = 9 bytes.</summary>
        public const int BodySize = 9;

        /// <summary>Per-session request counter, echoed in the result or rejection.</summary>
        public readonly uint RequestId;

        /// <summary>ItemID of the catalog item to buy.</summary>
        public readonly uint ItemId;

        /// <summary>Units to buy; not range-checked here (the server enforces 1..99).</summary>
        public readonly byte Quantity;

        /// <summary>Creates the message.</summary>
        public BuyRequest(uint requestId, uint itemId, byte quantity)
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

        /// <summary>Reads a body; false (no throw) only if it is shorter than <see cref="BodySize"/>.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out BuyRequest message)
        {
            message = default;
            if (source.Length < BodySize)
            {
                return false;
            }

            message = new BuyRequest(
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4)),
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(4, 4)),
                source[8]);
            return true;
        }
    }
}
