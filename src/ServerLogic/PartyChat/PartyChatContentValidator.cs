using System;
using IronGrind.Networking;

namespace IronGrind.ServerLogic.PartyChat
{
    /// <summary>
    /// Server-side content validation for party chat text (party-chat.md CR-PC-3, CR-PC-6; TR-pc-002).
    /// Checks run in a fixed order and the first failure wins: invalid UTF-8, then control characters,
    /// then empty, then too long. The text is never truncated, trimmed or semantically filtered.
    /// </summary>
    public static class PartyChatContentValidator
    {
        /// <summary>
        /// Validates the raw UTF-8 bytes of a chat message. Single pass, zero allocation.
        /// Strict RFC 3629 UTF-8 (no overlongs, no surrogates, max U+10FFFF). Rejected controls are exactly
        /// U+0000-U+001F and U+007F; C1 controls (U+0080-U+009F) are allowed (party-chat.md CR-PC-3, CR-PC-6).
        /// An encoding error anywhere in the buffer wins over a control character (check 1 before check 2).
        /// </summary>
        /// <param name="textBytes">The chatText bytes as received.</param>
        /// <param name="reason">
        /// The rejection reason when this returns false. Undefined when this returns true: read it only on false
        /// (its value on success happens to equal <see cref="PartyChatRejectedReason.InvalidEncoding"/>).
        /// </param>
        /// <returns>True when the text is acceptable; false when rejected.</returns>
        public static bool TryValidate(ReadOnlySpan<byte> textBytes, out PartyChatRejectedReason reason)
        {
            int codepoints = 0;
            bool sawControl = false;
            int i = 0;

            while (i < textBytes.Length)
            {
                if (!TryReadSequence(textBytes, i, out int length))
                {
                    reason = PartyChatRejectedReason.InvalidEncoding;
                    return false;
                }

                byte lead = textBytes[i];
                if (length == 1 && (lead < 0x20 || lead == 0x7F))
                {
                    sawControl = true;
                }

                i += length;
                codepoints++;
            }

            reason = default;
            if (sawControl)
            {
                reason = PartyChatRejectedReason.InvalidContent;
            }
            else if (codepoints == 0)
            {
                reason = PartyChatRejectedReason.MessageEmpty;
            }
            else if (codepoints > PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS)
            {
                reason = PartyChatRejectedReason.MessageTooLong;
            }
            else
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Reads one strict UTF-8 sequence starting at <paramref name="index"/> (RFC 3629 table 3-7).
        /// Returns false for a stray continuation byte, a lead byte C0, C1 or F5-FF, an out-of-range second byte
        /// (overlong, surrogate, above U+10FFFF), a bad later continuation byte, or a sequence cut off by the buffer end.
        /// </summary>
        private static bool TryReadSequence(ReadOnlySpan<byte> bytes, int index, out int length)
        {
            byte lead = bytes[index];
            if (lead < 0x80)
            {
                length = 1;
                return true;
            }

            if (!TryClassifyLead(lead, out length, out byte secondMin, out byte secondMax)
                || index + length > bytes.Length)
            {
                return false;
            }

            byte second = bytes[index + 1];
            if (second < secondMin || second > secondMax)
            {
                return false;
            }

            for (int k = 2; k < length; k++)
            {
                byte next = bytes[index + k];
                if (next < 0x80 || next > 0xBF)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Sequence length and allowed second-byte range for a non-ASCII lead byte; false for invalid leads.
        /// </summary>
        private static bool TryClassifyLead(byte lead, out int length, out byte secondMin, out byte secondMax)
        {
            secondMin = 0x80;
            secondMax = 0xBF;
            if (lead >= 0xC2 && lead <= 0xDF)
            {
                length = 2;
                return true;
            }

            if (lead >= 0xE0 && lead <= 0xEF)
            {
                length = 3;
                if (lead == 0xE0) secondMin = 0xA0; // no 3-byte overlongs
                if (lead == 0xED) secondMax = 0x9F; // no surrogates
                return true;
            }

            if (lead >= 0xF0 && lead <= 0xF4)
            {
                length = 4;
                if (lead == 0xF0) secondMin = 0x90; // no 4-byte overlongs
                if (lead == 0xF4) secondMax = 0x8F; // max U+10FFFF
                return true;
            }

            length = 0;
            return false;
        }
    }
}
