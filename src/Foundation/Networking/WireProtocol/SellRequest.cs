using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Client-to-server shop sale request, <b>wire name <c>SellRequest</c></b>:
    /// <c>{ uint requestId; byte slotIndex; uint itemId; byte quantity; }</c> - 10-byte body, R-OD priority path.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE182</c> (NPC Shop Story 003). The decoder checks length only: slotIndex 20 and
    /// quantity 0 decode, so the handler can answer <see cref="RejectedInvalidSlot"/> or
    /// <see cref="RejectedInvalidQuantity"/> (npc-shop.md CR-SHOP-7). <c>itemId</c> is the client's view of the slot
    /// (stale-render guard, <see cref="RejectedItemMismatch"/>).
    /// </remarks>
    public readonly struct SellRequest
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE182;

        /// <summary>Wire size of the body: 4 + 1 + 4 + 1 = 10 bytes.</summary>
        public const int BodySize = 10;

        /// <summary>Per-session request counter (shared with buy), echoed in the result or rejection.</summary>
        public readonly uint RequestId;

        /// <summary>Inventory slot; not range-checked here (the server enforces 0..19).</summary>
        public readonly byte SlotIndex;

        /// <summary>ItemID the client believes occupies the slot.</summary>
        public readonly uint ItemId;

        /// <summary>Units to sell; not range-checked here (the server enforces 1..stack count).</summary>
        public readonly byte Quantity;

        /// <summary>Creates the message.</summary>
        public SellRequest(uint requestId, byte slotIndex, uint itemId, byte quantity)
        {
            RequestId = requestId;
            SlotIndex = slotIndex;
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
            destination[4] = SlotIndex;
            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(5, 4), ItemId);
            destination[9] = Quantity;
            return true;
        }

        /// <summary>Reads a body; false (no throw) only if it is shorter than <see cref="BodySize"/>.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out SellRequest message)
        {
            message = default;
            if (source.Length < BodySize)
            {
                return false;
            }

            message = new SellRequest(
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4)),
                source[4],
                BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(5, 4)),
                source[9]);
            return true;
        }
    }
}
