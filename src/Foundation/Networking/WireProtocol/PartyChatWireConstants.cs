namespace IronGrind.Networking
{
    /// <summary>
    /// Party Chat wire limits (party-chat.md TK-PC-1, TK-PC-2, and the 24-byte name cap of the standard string).
    /// </summary>
    /// <remarks>
    /// Keep <see cref="PARTY_CHAT_MAX_BYTES"/> at least <see cref="PARTY_CHAT_MAX_CODEPOINTS"/> x 3 (TK-PC-2 must stay
    /// at or above TK-PC-1 x 3), so a message of 128 BMP codepoints (3 bytes each) always fits the byte cap.
    /// </remarks>
    public static class PartyChatWireConstants
    {
        /// <summary>Maximum <c>chatText</c> length in UTF-8 bytes (TK-PC-2).</summary>
        public const int PARTY_CHAT_MAX_BYTES = 384;

        /// <summary>Maximum message length in codepoints (TK-PC-1); enforced by content validation, not the codec.</summary>
        public const int PARTY_CHAT_MAX_CODEPOINTS = 128;

        /// <summary>Maximum sender name length in UTF-8 bytes (equals <see cref="EntityState.MaxNameBytes"/>).</summary>
        public const int PARTY_CHAT_MAX_NAME_BYTES = EntityState.MaxNameBytes;

        /// <summary>Width of the <c>chatText</c> byte-count prefix: a ushort.</summary>
        public const int TEXT_LENGTH_PREFIX_SIZE = 2;
    }
}
