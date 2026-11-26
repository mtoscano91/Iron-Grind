using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// Client-to-server party chat request, <b>wire name <c>PartyChatRequest</c></b>:
    /// <c>{ ushort textByteCount; byte[] textBytes; }</c> (the <c>chatText</c> type), R-OD priority path.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE191</c> (Party Chat Story 001). The decoder checks lengths only (UTF-8 validity
    /// and content belong to Party Chat Story 002) and yields a slice of the received buffer: no copy, no allocation.
    /// </remarks>
    public static class PartyChatRequest
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE191;

        /// <summary>Smallest body (empty text): the 2-byte count.</summary>
        public const int MinBodySize = PartyChatWireConstants.TEXT_LENGTH_PREFIX_SIZE;

        /// <summary>Largest body: 2 + 384 bytes.</summary>
        public const int MaxBodySize = MinBodySize + PartyChatWireConstants.PARTY_CHAT_MAX_BYTES;

        /// <summary>
        /// Writes the body at offset 0. False (nothing written, <paramref name="written"/> 0) if the text is over 384 bytes
        /// or the destination is shorter than 2 + text length.
        /// </summary>
        public static bool TryWrite(ReadOnlySpan<byte> text, Span<byte> destination, out int written)
        {
            written = 0;
            if (text.Length > PartyChatWireConstants.PARTY_CHAT_MAX_BYTES
                || destination.Length < MinBodySize + text.Length)
            {
                return false;
            }

            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(0, MinBodySize), (ushort)text.Length);
            text.CopyTo(destination.Slice(MinBodySize));
            written = MinBodySize + text.Length;
            return true;
        }

        /// <summary>
        /// Reads a body. False (no throw, <paramref name="text"/> empty) when the body is under 2 bytes, the declared count is
        /// over 384, or the declared count differs from the remaining bytes (short or padded). A count of 0 with a 2-byte
        /// body succeeds with empty text.
        /// </summary>
        public static bool TryRead(ReadOnlySpan<byte> body, out ReadOnlySpan<byte> text)
        {
            text = ReadOnlySpan<byte>.Empty;
            if (body.Length < MinBodySize)
            {
                return false;
            }

            int count = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(0, MinBodySize));
            if (count > PartyChatWireConstants.PARTY_CHAT_MAX_BYTES || count != body.Length - MinBodySize)
            {
                return false;
            }

            text = body.Slice(MinBodySize, count);
            return true;
        }
    }
}
