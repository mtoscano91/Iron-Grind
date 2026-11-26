using System;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-owning-client chat rejection, <b>wire name <c>PartyChatRejected</c></b>:
    /// <c>{ byte rejectedReason; }</c> - 1-byte body, R-OD priority path.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE193</c> (Party Chat Story 001). The decoder is strict: any length other than
    /// <see cref="BodySize"/> is malformed, and so is a reason byte above 4 (explicit range guard, CR-NET-7.4).
    /// </remarks>
    public readonly struct PartyChatRejected
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE193;

        /// <summary>Wire size of the body: 1 byte.</summary>
        public const int BodySize = 1;

        /// <summary>Why the message was rejected.</summary>
        public readonly PartyChatRejectedReason Reason;

        /// <summary>Creates the message.</summary>
        public PartyChatRejected(PartyChatRejectedReason reason)
        {
            Reason = reason;
        }

        /// <summary>Writes the body at offset 0; false (nothing written) if the destination is empty.</summary>
        public bool Write(Span<byte> destination)
        {
            if (destination.Length < BodySize)
            {
                return false;
            }

            destination[0] = (byte)Reason;
            return true;
        }

        /// <summary>Reads a body; false (no throw) unless it is exactly 1 byte holding a defined reason.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out PartyChatRejected message)
        {
            message = default;
            if (source.Length != BodySize || source[0] > (byte)PartyChatRejectedReason.SenderNotEligible)
            {
                return false;
            }

            message = new PartyChatRejected((PartyChatRejectedReason)source[0]);
            return true;
        }
    }
}
