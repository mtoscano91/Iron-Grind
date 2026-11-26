namespace IronGrind.Networking
{
    /// <summary>Reason byte of <see cref="PartyChatRejected"/> (party-chat.md CR-PC-1, CR-PC-3).</summary>
    public enum PartyChatRejectedReason : byte
    {
        /// <summary>Malformed UTF-8 byte sequence (CR-PC-3 check 1).</summary>
        InvalidEncoding = 0,

        /// <summary>Control characters or null bytes (CR-PC-3 check 2).</summary>
        InvalidContent = 1,

        /// <summary>Zero codepoints after validation (CR-PC-3 check 3).</summary>
        MessageEmpty = 2,

        /// <summary>Over 128 codepoints (CR-PC-3 check 4).</summary>
        MessageTooLong = 3,

        /// <summary>Sender status is not Online or Dead (CR-PC-1 step 5).</summary>
        SenderNotEligible = 4
    }
}
