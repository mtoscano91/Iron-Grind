using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-owning-client shop rejection, <b>wire name <c>RejectedInsufficientFunds</c></b>:
    /// the character cannot pay the purchase price (CR-SHOP-5 step 4).
    /// Shared rejection schema <c>{ uint requestId; }</c> - 4-byte body, R-OD priority path.
    /// </summary>
    /// <remarks><see cref="MessageTypeId"/> <c>0xE187</c> (NPC Shop Story 003). The message type is the reason.</remarks>
    public readonly struct RejectedInsufficientFunds
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE187;

        /// <summary>Wire size of the body: 4 bytes.</summary>
        public const int BodySize = 4;

        /// <summary>Echoes the rejected <see cref="BuyRequest"/> or <see cref="SellRequest"/> request id.</summary>
        public readonly uint RequestId;

        /// <summary>Creates the message.</summary>
        public RejectedInsufficientFunds(uint requestId)
        {
            RequestId = requestId;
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
            return true;
        }

        /// <summary>Reads a body; false (no throw) only if it is shorter than <see cref="BodySize"/>.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out RejectedInsufficientFunds message)
        {
            message = default;
            if (source.Length < BodySize)
            {
                return false;
            }

            message = new RejectedInsufficientFunds(BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(0, 4)));
            return true;
        }
    }
}
