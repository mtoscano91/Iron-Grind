using System;
using System.Linq;
using System.Text;
using IronGrind.Networking;
using IronGrind.ServerLogic.PartyChat;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.PartyChat
{
    /// <summary>
    /// Party Chat Story 002: content validator ordering (encoding, control, empty, too long), strict UTF-8,
    /// codepoint counting and no mutation of the input (TR-pc-002, CR-PC-3, CR-PC-6).
    /// </summary>
    [TestFixture]
    internal sealed class PartyChat_Validation_Tests
    {
        private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

        private static void AssertRejected(byte[] bytes, PartyChatRejectedReason expected)
        {
            bool ok = PartyChatContentValidator.TryValidate(bytes, out PartyChatRejectedReason reason);
            Assert.IsFalse(ok);
            Assert.AreEqual(expected, reason);
        }

        private static void AssertValid(byte[] bytes)
        {
            bool ok = PartyChatContentValidator.TryValidate(bytes, out _);
            Assert.IsTrue(ok);
        }

        [Test]
        public void Validate_EncodingErrorBeforeControl_ReturnsInvalidEncoding()
        {
            AssertRejected(new byte[] { 0xFF, 0x00 }, PartyChatRejectedReason.InvalidEncoding);
        }

        [Test]
        public void Validate_EncodingErrorAfterControl_ReturnsInvalidEncoding()
        {
            AssertRejected(new byte[] { 0x00, 0xFF }, PartyChatRejectedReason.InvalidEncoding);
        }

        [Test]
        public void Validate_ControlCharAfterText_ReturnsInvalidContent()
        {
            AssertRejected(Utf8("a\u0001"), PartyChatRejectedReason.InvalidContent);
        }

        [Test]
        public void Validate_ControlAndTooLong_ReturnsInvalidContent()
        {
            string text = new string('a', PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS) + "\n";
            Assert.AreEqual(PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS + 1, text.Length);
            AssertRejected(Utf8(text), PartyChatRejectedReason.InvalidContent);
        }

        [TestCase((byte)0x7F)]
        [TestCase((byte)0x1F)]
        [TestCase((byte)0x00)]
        [TestCase((byte)0x0A)]
        [TestCase((byte)0x0D)]
        public void Validate_SingleControlByte_ReturnsInvalidContent(byte value)
        {
            AssertRejected(new[] { value }, PartyChatRejectedReason.InvalidContent);
        }

        [Test]
        public void Validate_Space_IsValid()
        {
            AssertValid(new byte[] { 0x20 });
        }

        [Test]
        public void Validate_C1ControlU0085_IsValid()
        {
            AssertValid(new byte[] { 0xC2, 0x85 });
        }

        [Test]
        public void Validate_EmptySpan_ReturnsMessageEmpty()
        {
            bool ok = PartyChatContentValidator.TryValidate(ReadOnlySpan<byte>.Empty, out PartyChatRejectedReason reason);
            Assert.IsFalse(ok);
            Assert.AreEqual(PartyChatRejectedReason.MessageEmpty, reason);
        }

        [Test]
        public void Validate_Exactly128Codepoints_IsValid()
        {
            AssertValid(Utf8(new string('a', PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS)));
        }

        [Test]
        public void Validate_129Codepoints_ReturnsMessageTooLong()
        {
            AssertRejected(Utf8(new string('a', PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS + 1)), PartyChatRejectedReason.MessageTooLong);
        }

        [TestCase(new byte[] { 0xC3 }, TestName = "Malformed_LoneTwoByteLead")]
        [TestCase(new byte[] { 0xC0, 0xAF }, TestName = "Malformed_OverlongC0")]
        [TestCase(new byte[] { 0xC1, 0xBF }, TestName = "Malformed_OverlongC1")]
        [TestCase(new byte[] { 0xE0, 0x80, 0xAF }, TestName = "Malformed_OverlongThreeByte")]
        [TestCase(new byte[] { 0xE0, 0x9F, 0xBF }, TestName = "Malformed_OverlongThreeByteTopE0")]
        [TestCase(new byte[] { 0xF0, 0x80, 0x80, 0xAF }, TestName = "Malformed_OverlongFourByte")]
        [TestCase(new byte[] { 0xF0, 0x8F, 0xBF, 0xBF }, TestName = "Malformed_OverlongFourByteTopF0")]
        [TestCase(new byte[] { 0xED, 0xA0, 0x80 }, TestName = "Malformed_SurrogateLow")]
        [TestCase(new byte[] { 0xED, 0xBF, 0xBF }, TestName = "Malformed_SurrogateHigh")]
        [TestCase(new byte[] { 0xF4, 0x90, 0x80, 0x80 }, TestName = "Malformed_AboveU10FFFF")]
        [TestCase(new byte[] { 0xF5, 0x80, 0x80, 0x80 }, TestName = "Malformed_LeadF5")]
        [TestCase(new byte[] { 0xFF }, TestName = "Malformed_LeadFF")]
        [TestCase(new byte[] { 0x80 }, TestName = "Malformed_StrayContinuation")]
        [TestCase(new byte[] { 0xC3, 0x28 }, TestName = "Malformed_BadSecondByte")]
        [TestCase(new byte[] { 0xE2, 0x82, 0x28 }, TestName = "Malformed_BadThirdByteOfThree")]
        [TestCase(new byte[] { 0xE2, 0x82, 0xC3 }, TestName = "Malformed_LeadInContinuationSlot")]
        [TestCase(new byte[] { 0xE2, 0x82, 0x61 }, TestName = "Malformed_AsciiInThirdSlot")]
        [TestCase(new byte[] { 0xF0, 0x9F, 0x28, 0x80 }, TestName = "Malformed_BadThirdByteOfFour")]
        [TestCase(new byte[] { 0xF0, 0x9F, 0x98, 0x28 }, TestName = "Malformed_BadFourthByte")]
        [TestCase(new byte[] { 0xF0, 0x9F, 0x98 }, TestName = "Malformed_TruncatedFourByte")]
        [TestCase(new byte[] { 0x61, 0xE2, 0x82 }, TestName = "Malformed_TruncatedThreeByteAfterText")]
        [TestCase(new byte[] { 0x61, 0xC3 }, TestName = "Malformed_TruncatedTwoByteAfterText")]
        public void Validate_MalformedUtf8_ReturnsInvalidEncoding(byte[] bytes)
        {
            AssertRejected(bytes, PartyChatRejectedReason.InvalidEncoding);
        }

        [Test]
        public void Validate_EncodingErrorAfterTooManyCodepoints_ReturnsInvalidEncoding()
        {
            byte[] text = Utf8(new string('a', PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS + 1));
            byte[] bytes = text.Concat(new byte[] { 0xFF }).ToArray();
            AssertRejected(bytes, PartyChatRejectedReason.InvalidEncoding);
        }

        [Test]
        public void Validate_EncodingErrorAfterControlAndTooManyCodepoints_ReturnsInvalidEncoding()
        {
            byte[] text = Utf8(new string('a', PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS + 1) + "\n");
            byte[] bytes = text.Concat(new byte[] { 0xFF }).ToArray();
            AssertRejected(bytes, PartyChatRejectedReason.InvalidEncoding);
        }

        [Test]
        public void Validate_ThreeByteSequenceEndingExactlyAtBufferEnd_IsValid()
        {
            AssertValid(Utf8("a€"));
        }

        [TestCase(new byte[] { 0xED, 0x9F, 0xBF }, TestName = "Boundary_U+D7FF")]
        [TestCase(new byte[] { 0xEE, 0x80, 0x80 }, TestName = "Boundary_U+E000")]
        [TestCase(new byte[] { 0xF4, 0x8F, 0xBF, 0xBF }, TestName = "Boundary_U+10FFFF")]
        [TestCase(new byte[] { 0xC2, 0x80 }, TestName = "Boundary_U+0080")]
        [TestCase(new byte[] { 0xDF, 0xBF }, TestName = "Boundary_U+07FF")]
        [TestCase(new byte[] { 0xE0, 0xA0, 0x80 }, TestName = "Boundary_U+0800")]
        [TestCase(new byte[] { 0xF0, 0x90, 0x80, 0x80 }, TestName = "Boundary_U+10000")]
        public void Validate_BoundaryUtf8Sequences_AreValid(byte[] bytes)
        {
            AssertValid(bytes);
        }

        [Test]
        public void Validate_128ThreeByteCodepoints_IsValidAt384Bytes()
        {
            byte[] bytes = Utf8(string.Concat(Enumerable.Repeat("€", 128)));
            Assert.AreEqual(PartyChatWireConstants.PARTY_CHAT_MAX_BYTES, bytes.Length);
            AssertValid(bytes);
        }

        [Test]
        public void Validate_96FourByteCodepoints_IsValidAt384Bytes()
        {
            byte[] bytes = Utf8(string.Concat(Enumerable.Repeat("\U0001F600", 96)));
            Assert.AreEqual(PartyChatWireConstants.PARTY_CHAT_MAX_BYTES, bytes.Length);
            AssertValid(bytes);
        }

        [Test]
        public void Validate_129ThreeByteCodepoints_ReturnsMessageTooLong()
        {
            AssertRejected(Utf8(string.Concat(Enumerable.Repeat("€", 129))), PartyChatRejectedReason.MessageTooLong);
        }

        [Test]
        public void Validate_128FourByteCodepoints_IsValidAt512Bytes()
        {
            byte[] bytes = Utf8(string.Concat(Enumerable.Repeat("\U0001F600", PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS)));
            Assert.AreEqual(512, bytes.Length); // the validator counts codepoints; the byte cap is the codec's job
            AssertValid(bytes);
        }

        [Test]
        public void Validate_129FourByteCodepoints_ReturnsMessageTooLong()
        {
            AssertRejected(Utf8(string.Concat(Enumerable.Repeat("\U0001F600", PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS + 1))), PartyChatRejectedReason.MessageTooLong);
        }

        [Test]
        public void Validate_128MixedWidthCodepoints_IsValid()
        {
            string[] cycle = { "a", "é", "€", "\U0001F600" };
            string text = string.Concat(Enumerable.Range(0, 128).Select(i => cycle[i % 4]));
            AssertValid(Utf8(text));
        }

        [Test]
        public void Validate_AnyOutcome_DoesNotModifyInput()
        {
            byte[] valid = Utf8(new string('a', 129));
            byte[] validCopy = (byte[])valid.Clone();
            byte[] invalid = { 0x61, 0x00, 0xFF, 0xC3 };
            byte[] invalidCopy = (byte[])invalid.Clone();

            PartyChatContentValidator.TryValidate(valid, out _);
            PartyChatContentValidator.TryValidate(invalid, out _);

            CollectionAssert.AreEqual(validCopy, valid);
            CollectionAssert.AreEqual(invalidCopy, invalid);
        }
    }
}
