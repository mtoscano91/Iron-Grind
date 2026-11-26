using System;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-owning-client spam throttle notice, <b>wire name <c>PartyChatThrottled</c></b>: empty body,
    /// R-OD priority path.
    /// </summary>
    /// <remarks><see cref="MessageTypeId"/> <c>0xE194</c> (Party Chat Story 001). The decoder accepts only a 0-byte body.</remarks>
    public readonly struct PartyChatThrottled
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE194;

        /// <summary>Wire size of the body: 0 bytes.</summary>
        public const int BodySize = 0;

        /// <summary>Writes the (empty) body; always succeeds.</summary>
        public bool Write(Span<byte> destination)
        {
            return true;
        }

        /// <summary>Reads a body; false (no throw) unless it is empty.</summary>
        public static bool TryRead(ReadOnlySpan<byte> source, out PartyChatThrottled message)
        {
            message = default;
            return source.Length == BodySize;
        }
    }
}
