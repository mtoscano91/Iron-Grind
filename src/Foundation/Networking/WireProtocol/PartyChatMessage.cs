using System;
using System.Buffers.Binary;
using System.Text;

namespace IronGrind.Networking
{
    /// <summary>
    /// Server-to-party chat relay, <b>wire name <c>PartyChatMessage</c></b>:
    /// <c>{ uint senderEntityId; string senderName; ushort textByteCount; byte[] textBytes; }</c>, R-OD priority path.
    /// The name is the standard string (ushort byte count, at most 24 UTF-8 bytes); the text is <c>chatText</c>.
    /// </summary>
    /// <remarks>
    /// <see cref="MessageTypeId"/> <c>0xE192</c> (Party Chat Story 001). Unlike <see cref="PartyInviteReceived"/>, an
    /// over-long name fails the encode instead of being cut: the server takes the name from the session registry and a
    /// silent cut would hide a bad registry value. Body size is 8 to 416 bytes.
    /// </remarks>
    public static class PartyChatMessage
    {
        /// <summary>Wire <c>MessageTypeID</c>.</summary>
        public const ushort MessageTypeId = 0xE192;

        /// <summary>Smallest body (empty name, empty text): 4 + 2 + 0 + 2 = 8 bytes.</summary>
        public const int MinBodySize = 4 + WireStringCodec.LengthPrefixSize + PartyChatWireConstants.TEXT_LENGTH_PREFIX_SIZE;

        /// <summary>Largest body: 4 + (2 + 24) + 2 + 384 = 416 bytes.</summary>
        public const int MaxBodySize = MinBodySize + PartyChatWireConstants.PARTY_CHAT_MAX_NAME_BYTES
            + PartyChatWireConstants.PARTY_CHAT_MAX_BYTES;

        /// <summary>
        /// Writes the body at offset 0. False (nothing written, <paramref name="written"/> 0) if the name is over 24 UTF-8
        /// bytes, the text over 384 bytes, or the destination too small. A null name encodes as empty. The raw validated
        /// text bytes are copied as they are. No allocation.
        /// </summary>
        public static bool TryWrite(uint senderEntityId, string senderName, ReadOnlySpan<byte> text,
            Span<byte> destination, out int written)
        {
            written = 0;
            senderName ??= string.Empty;
            if (text.Length > PartyChatWireConstants.PARTY_CHAT_MAX_BYTES
                || senderName.Length > PartyChatWireConstants.PARTY_CHAT_MAX_NAME_BYTES)
            {
                return false;
            }

            int nameBytes = Encoding.UTF8.GetByteCount(senderName);
            if (nameBytes > PartyChatWireConstants.PARTY_CHAT_MAX_NAME_BYTES)
            {
                return false;
            }

            int size = MinBodySize + nameBytes + text.Length;
            if (destination.Length < size)
            {
                return false;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(0, 4), senderEntityId);
            int offset = WireStringCodec.WriteString(destination, 4, senderName, PartyChatWireConstants.PARTY_CHAT_MAX_NAME_BYTES);
            BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(offset, 2), (ushort)text.Length);
            text.CopyTo(destination.Slice(offset + 2));
            written = size;
            return true;
        }

        /// <summary>
        /// Reads a body. False (no throw; id 0, name <see cref="string.Empty"/>, empty text) on truncation anywhere, a name length over 24, a text length over
        /// 384, or a text length that differs from the remaining bytes (short or padded). The name allocates a string
        /// (client side only); the text is a slice of <paramref name="body"/>.
        /// </summary>
        public static bool TryRead(ReadOnlySpan<byte> body, out uint senderEntityId, out string senderName,
            out ReadOnlySpan<byte> text)
        {
            senderEntityId = 0;
            senderName = string.Empty;
            text = ReadOnlySpan<byte>.Empty;

            if (body.Length < MinBodySize
                || !WireStringCodec.TryReadString(body, 4, PartyChatWireConstants.PARTY_CHAT_MAX_NAME_BYTES,
                    out string name, out int offset)
                || body.Length - offset < PartyChatWireConstants.TEXT_LENGTH_PREFIX_SIZE)
            {
                return false;
            }

            int count = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(offset, 2));
            offset += 2;
            if (count > PartyChatWireConstants.PARTY_CHAT_MAX_BYTES || count != body.Length - offset)
            {
                return false;
            }

            senderEntityId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(0, 4));
            senderName = name;
            text = body.Slice(offset, count);
            return true;
        }
    }
}
