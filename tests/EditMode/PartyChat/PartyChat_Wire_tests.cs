using System;
using System.Collections.Generic;
using System.Text;
using IronGrind.Networking;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.PartyChat
{
    /// <summary>
    /// Party Chat Story 001: PartyChatRequest / PartyChatMessage / PartyChatRejected / PartyChatThrottled - ids,
    /// registry rows, round trips, chatText limits and malformed-body decoding.
    /// </summary>
    [TestFixture]
    internal sealed class PartyChat_Wire_Tests
    {
        private const ushort ROD_MIN = 0xE000;
        private const ushort ROD_MAX = 0xEFFF;
        private const uint SENDER_ENTITY_ID = 0x01020304u;
        private const string SHORT_NAME = "A";
        private const int MAX_TEXT = 384;
        private const int MAX_NAME = 24;
        private const int CLIENT_TO_SERVER_HEADER_BYTES = 14; // ADR-014: 14-byte client-to-server header (envelope + SenderEntityID) counted by MAX_INBOUND_MESSAGE_BYTES

        private static byte[] Pattern(int length)
        {
            var bytes = new byte[length];
            for (int i = 0; i < length; i++)
            {
                bytes[i] = (byte)('a' + (i % 26));
            }

            return bytes;
        }

        private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

        private static byte[] RequestBody(int declared, int actual)
        {
            var body = new byte[2 + actual];
            body[0] = (byte)(declared & 0xFF);
            body[1] = (byte)(declared >> 8);
            for (int i = 0; i < actual; i++)
            {
                body[2 + i] = (byte)'a';
            }

            return body;
        }

        private static byte[] MessageBody(int nameLen, int declaredText, int actualText)
        {
            var body = new byte[4 + 2 + nameLen + 2 + actualText];
            body[4] = (byte)(nameLen & 0xFF);
            body[5] = (byte)(nameLen >> 8);
            for (int i = 0; i < nameLen; i++)
            {
                body[6 + i] = (byte)'n';
            }

            int p = 6 + nameLen;
            body[p] = (byte)(declaredText & 0xFF);
            body[p + 1] = (byte)(declaredText >> 8);
            return body;
        }

        // ---- AC-1 ids and registry ----

        [TestCase(PartyChatRequest.MessageTypeId, "PartyChatRequest", MessageDirection.ClientToServer)]
        [TestCase(PartyChatMessage.MessageTypeId, "PartyChatMessage", MessageDirection.ServerToParty)]
        [TestCase(PartyChatRejected.MessageTypeId, "PartyChatRejected", MessageDirection.ServerToOwningClient)]
        [TestCase(PartyChatThrottled.MessageTypeId, "PartyChatThrottled", MessageDirection.ServerToOwningClient)]
        public void test_party_chat_registry_row_matches_story(ushort id, string name, MessageDirection direction)
        {
            // Cap exemption is not a registry field: it is the isCapExempt argument at outbox enqueue. AddPriority rows
            // are the priority path; the chat senders (Story 004) must enqueue with isCapExempt = false.
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(id, out MessageRoutingEntry entry));

            Assert.GreaterOrEqual(id, ROD_MIN);
            Assert.LessOrEqual(id, ROD_MAX);
            Assert.AreEqual(name, entry.MessageName);
            Assert.AreEqual(DesignPillar.SocialSignals, entry.Pillars);
            Assert.AreEqual(direction, entry.Direction);
            Assert.AreEqual(NetworkChannel.ReliableOrdered, entry.Channel);
            Assert.AreEqual(MessageDeliveryContext.PriorityPath, entry.DeliveryContext);
        }

        [Test]
        public void test_party_chat_constants_equal_ids()
        {
            Assert.AreEqual((ushort)0xE191, PartyChatRequest.MessageTypeId);
            Assert.AreEqual((ushort)0xE192, PartyChatMessage.MessageTypeId);
            Assert.AreEqual((ushort)0xE193, PartyChatRejected.MessageTypeId);
            Assert.AreEqual((ushort)0xE194, PartyChatThrottled.MessageTypeId);
        }

        [Test]
        public void test_party_chat_ids_are_distinct_in_rod_range_and_unique_in_the_registry()
        {
            ushort[] ids =
            {
                PartyChatRequest.MessageTypeId, PartyChatMessage.MessageTypeId,
                PartyChatRejected.MessageTypeId, PartyChatThrottled.MessageTypeId
            };
            var seen = new HashSet<ushort>();
            foreach (ushort id in ids)
            {
                Assert.IsTrue(seen.Add(id), "duplicate id 0x" + id.ToString("X4"));
                Assert.GreaterOrEqual(id, ROD_MIN);
                Assert.LessOrEqual(id, ROD_MAX);
            }

            var counts = new Dictionary<ushort, int>();
            foreach (MessageRoutingEntry row in MessageRoutingRegistry.AllEntries)
            {
                counts.TryGetValue(row.MessageTypeId, out int n);
                counts[row.MessageTypeId] = n + 1;
            }

            foreach (ushort id in ids)
            {
                Assert.AreEqual(1, counts[id], "0x" + id.ToString("X4") + " must have exactly one registry row");
            }
        }

        // ---- AC-2 round trips ----

        [Test]
        public void test_party_chat_request_golden_bytes_and_round_trip()
        {
            var buffer = new byte[PartyChatRequest.MaxBodySize];

            Assert.IsTrue(PartyChatRequest.TryWrite(Utf8("hi"), buffer, out int written));

            Assert.AreEqual(4, written);
            CollectionAssert.AreEqual(new byte[] { 2, 0, (byte)'h', (byte)'i' }, buffer.AsSpan(0, written).ToArray());
            Assert.IsTrue(PartyChatRequest.TryRead(buffer.AsSpan(0, written), out ReadOnlySpan<byte> text));
            CollectionAssert.AreEqual(Utf8("hi"), text.ToArray());
        }

        [Test]
        public void test_party_chat_request_golden_bytes_for_384_byte_text_are_little_endian()
        {
            byte[] text = Pattern(MAX_TEXT);
            var buffer = new byte[PartyChatRequest.MaxBodySize];

            Assert.IsTrue(PartyChatRequest.TryWrite(text, buffer, out int written));

            Assert.AreEqual(2 + MAX_TEXT, written);
            Assert.AreEqual(0x80, buffer[0]); // 384 = 0x0180, little-endian
            Assert.AreEqual(0x01, buffer[1]);
            CollectionAssert.AreEqual(text, buffer.AsSpan(2, MAX_TEXT).ToArray());
        }

        [Test]
        public void test_party_chat_request_destination_one_byte_short_fails_and_exact_fits()
        {
            byte[] text = Utf8("hello");
            var shortDestination = new byte[2 + text.Length - 1];
            var exactDestination = new byte[2 + text.Length];

            Assert.IsFalse(PartyChatRequest.TryWrite(text, shortDestination, out int written));
            Assert.AreEqual(0, written);
            CollectionAssert.AreEqual(new byte[shortDestination.Length], shortDestination);

            Assert.IsTrue(PartyChatRequest.TryWrite(text, exactDestination, out written));
            Assert.AreEqual(exactDestination.Length, written);
        }

        [Test]
        public void test_party_chat_request_encode_over_limit_or_short_destination_fails_and_writes_nothing()
        {
            var buffer = new byte[PartyChatRequest.MaxBodySize + 8];
            var small = new byte[5];

            Assert.IsFalse(PartyChatRequest.TryWrite(new byte[MAX_TEXT + 1], buffer, out int written));
            Assert.AreEqual(0, written);
            CollectionAssert.AreEqual(new byte[buffer.Length], buffer);

            Assert.IsFalse(PartyChatRequest.TryWrite(new byte[4], small, out written));
            Assert.AreEqual(0, written);
            CollectionAssert.AreEqual(new byte[5], small);
        }

        [TestCase(1)]
        [TestCase(MAX_NAME)]
        public void test_party_chat_message_round_trip_with_name_length(int nameLength)
        {
            string name = new string('n', nameLength);
            byte[] text = Utf8("hello party");
            var buffer = new byte[PartyChatMessage.MaxBodySize];

            Assert.IsTrue(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, name, text, buffer, out int written));

            Assert.AreEqual(4 + 2 + nameLength + 2 + text.Length, written);
            Assert.IsTrue(PartyChatMessage.TryRead(buffer.AsSpan(0, written), out uint id, out string readName,
                out ReadOnlySpan<byte> readText));
            Assert.AreEqual(SENDER_ENTITY_ID, id);
            Assert.AreEqual(name, readName);
            CollectionAssert.AreEqual(text, readText.ToArray());
        }

        [Test]
        public void test_party_chat_message_name_of_24_bytes_from_multibyte_chars_round_trips()
        {
            string name = new string('é', MAX_NAME / 2); // 12 chars, 24 UTF-8 bytes
            var buffer = new byte[PartyChatMessage.MaxBodySize];

            Assert.IsTrue(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, name, Utf8("x"), buffer, out int written));

            Assert.AreEqual(4 + 2 + MAX_NAME + 2 + 1, written);
            Assert.IsTrue(PartyChatMessage.TryRead(buffer.AsSpan(0, written), out _, out string readName, out _));
            Assert.AreEqual(name, readName);
        }

        [Test]
        public void test_party_chat_message_null_name_encodes_as_empty()
        {
            byte[] text = Utf8("hi");
            var buffer = new byte[PartyChatMessage.MaxBodySize];

            Assert.IsTrue(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, null, text, buffer, out int written));

            Assert.AreEqual(PartyChatMessage.MinBodySize + text.Length, written);
            Assert.IsTrue(PartyChatMessage.TryRead(buffer.AsSpan(0, written), out _, out string readName, out _));
            Assert.AreEqual(string.Empty, readName);
        }

        [Test]
        public void test_party_chat_message_destination_one_byte_short_fails_and_exact_fits()
        {
            byte[] text = Utf8("hello");
            int size = PartyChatMessage.MinBodySize + SHORT_NAME.Length + text.Length;
            var shortDestination = new byte[size - 1];
            var exactDestination = new byte[size];

            Assert.IsFalse(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, SHORT_NAME, text, shortDestination, out int written));
            Assert.AreEqual(0, written);
            CollectionAssert.AreEqual(new byte[shortDestination.Length], shortDestination);

            Assert.IsTrue(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, SHORT_NAME, text, exactDestination, out written));
            Assert.AreEqual(size, written);
        }

        [Test]
        public void test_party_chat_message_golden_bytes()
        {
            var buffer = new byte[PartyChatMessage.MaxBodySize];

            Assert.IsTrue(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, SHORT_NAME, new byte[] { (byte)'x' }, buffer, out int written));

            CollectionAssert.AreEqual(
                new byte[] { 4, 3, 2, 1, 1, 0, (byte)'A', 1, 0, (byte)'x' }, buffer.AsSpan(0, written).ToArray());
        }

        [Test]
        public void test_party_chat_message_max_size_text_and_name_round_trip_and_fit_budget()
        {
            string name = new string('n', MAX_NAME);
            byte[] text = Pattern(MAX_TEXT);
            var buffer = new byte[PartyChatMessage.MaxBodySize];

            Assert.IsTrue(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, name, text, buffer, out int written));

            Assert.AreEqual(PartyChatMessage.MaxBodySize, written);
            int textCountOffset = 4 + 2 + MAX_NAME;
            Assert.AreEqual(0x80, buffer[textCountOffset]); // 384 = 0x0180, little-endian
            Assert.AreEqual(0x01, buffer[textCountOffset + 1]);
            Assert.IsTrue(PartyChatMessage.TryRead(buffer, out uint id, out string readName, out ReadOnlySpan<byte> readText));
            Assert.AreEqual(SENDER_ENTITY_ID, id);
            Assert.AreEqual(name, readName);
            CollectionAssert.AreEqual(text, readText.ToArray());
        }

        [Test]
        public void test_party_chat_message_encode_over_limits_fails_and_writes_nothing()
        {
            var buffer = new byte[PartyChatMessage.MaxBodySize + 8];

            Assert.IsFalse(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, new string('n', MAX_NAME + 1), new byte[1], buffer, out int written));
            Assert.AreEqual(0, written);
            Assert.IsFalse(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, SHORT_NAME, new byte[MAX_TEXT + 1], buffer, out written));
            Assert.AreEqual(0, written);
            // 13 characters of 2 bytes = 26 UTF-8 bytes: few chars, over the byte limit.
            Assert.IsFalse(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, new string('é', 13), new byte[1], buffer, out written));
            Assert.AreEqual(0, written);
            CollectionAssert.AreEqual(new byte[buffer.Length], buffer);

            var small = new byte[12];
            Assert.IsFalse(PartyChatMessage.TryWrite(SENDER_ENTITY_ID, SHORT_NAME, new byte[10], small, out written));
            Assert.AreEqual(0, written);
            CollectionAssert.AreEqual(new byte[small.Length], small);
        }

        [Test]
        public void test_party_chat_message_body_budgets_hold()
        {
            Assert.LessOrEqual(PartyChatMessage.MaxBodySize, RUBatchWriter.MAX_MESSAGE_BODY_BYTES);
            Assert.LessOrEqual(PartyChatRequest.MaxBodySize + CLIENT_TO_SERVER_HEADER_BYTES,
                InboundDispatchConstants.MAX_INBOUND_MESSAGE_BYTES);
            Assert.AreEqual(400, InboundDispatchConstants.MAX_INBOUND_MESSAGE_BYTES);
            Assert.AreEqual(416, PartyChatMessage.MaxBodySize);
        }

        [TestCase(PartyChatRejectedReason.InvalidEncoding, (byte)0)]
        [TestCase(PartyChatRejectedReason.InvalidContent, (byte)1)]
        [TestCase(PartyChatRejectedReason.MessageEmpty, (byte)2)]
        [TestCase(PartyChatRejectedReason.MessageTooLong, (byte)3)]
        [TestCase(PartyChatRejectedReason.SenderNotEligible, (byte)4)]
        public void test_party_chat_rejected_round_trip_per_reason(PartyChatRejectedReason reason, byte wire)
        {
            var buffer = new byte[PartyChatRejected.BodySize];

            Assert.IsTrue(new PartyChatRejected(reason).Write(buffer));

            Assert.AreEqual(wire, buffer[0]);
            Assert.IsTrue(PartyChatRejected.TryRead(buffer, out PartyChatRejected read));
            Assert.AreEqual(reason, read.Reason);
        }

        [Test]
        public void test_party_chat_rejected_strict_length_and_reason_range()
        {
            Assert.IsFalse(PartyChatRejected.TryRead(ReadOnlySpan<byte>.Empty, out _));
            Assert.IsFalse(PartyChatRejected.TryRead(new byte[] { 0, 0 }, out _));
            Assert.IsFalse(new PartyChatRejected(PartyChatRejectedReason.MessageEmpty).Write(Span<byte>.Empty));
        }

        [TestCase((byte)5)]
        [TestCase((byte)6)]
        [TestCase((byte)128)]
        [TestCase((byte)254)]
        [TestCase((byte)255)]
        public void test_party_chat_rejected_undefined_reason_byte_is_malformed(byte reason)
        {
            Assert.IsFalse(PartyChatRejected.TryRead(new[] { reason }, out _));
        }

        [Test]
        public void test_party_chat_rejected_write_touches_only_the_first_byte()
        {
            var buffer = new byte[4];

            Assert.IsTrue(new PartyChatRejected(PartyChatRejectedReason.MessageTooLong).Write(buffer));

            CollectionAssert.AreEqual(new byte[] { 3, 0, 0, 0 }, buffer);
        }

        [Test]
        public void test_party_chat_throttled_empty_body_strict_length()
        {
            Assert.AreEqual(0, PartyChatThrottled.BodySize);
            Assert.IsTrue(new PartyChatThrottled().Write(Span<byte>.Empty));
            Assert.IsTrue(PartyChatThrottled.TryRead(ReadOnlySpan<byte>.Empty, out _));
            Assert.IsFalse(PartyChatThrottled.TryRead(new byte[1], out _));
            Assert.IsFalse(PartyChatThrottled.TryRead(new byte[2], out _));

            var buffer = new byte[3];
            Assert.IsTrue(new PartyChatThrottled().Write(buffer));
            CollectionAssert.AreEqual(new byte[3], buffer);
        }

        // ---- AC-3 chatText ----

        [Test]
        public void test_party_chat_request_384_ascii_bytes_decodes()
        {
            byte[] body = RequestBody(MAX_TEXT, MAX_TEXT);

            Assert.IsTrue(PartyChatRequest.TryRead(body, out ReadOnlySpan<byte> text));
            Assert.AreEqual(MAX_TEXT, text.Length);
        }

        [Test]
        public void test_party_chat_request_128_three_byte_codepoints_decodes()
        {
            byte[] text = Utf8(new string('€', PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS));
            var buffer = new byte[PartyChatRequest.MaxBodySize];

            Assert.AreEqual(MAX_TEXT, text.Length);
            Assert.IsTrue(PartyChatRequest.TryWrite(text, buffer, out int written));
            Assert.IsTrue(PartyChatRequest.TryRead(buffer.AsSpan(0, written), out ReadOnlySpan<byte> read));
            CollectionAssert.AreEqual(text, read.ToArray());
        }

        [Test]
        public void test_party_chat_request_count_zero_decodes_to_empty_text()
        {
            Assert.IsTrue(PartyChatRequest.TryRead(new byte[] { 0, 0 }, out ReadOnlySpan<byte> text));
            Assert.AreEqual(0, text.Length);
        }

        [Test]
        public void test_party_chat_constants_keep_byte_cap_at_least_three_per_codepoint()
        {
            Assert.GreaterOrEqual(PartyChatWireConstants.PARTY_CHAT_MAX_BYTES, PartyChatWireConstants.PARTY_CHAT_MAX_CODEPOINTS * 3);
            Assert.AreEqual(24, PartyChatWireConstants.PARTY_CHAT_MAX_NAME_BYTES);
        }

        // ---- AC-4 malformed ----

        [Test]
        public void test_party_chat_request_declared_over_limit_is_malformed()
        {
            Assert.IsFalse(PartyChatRequest.TryRead(RequestBody(MAX_TEXT + 1, MAX_TEXT + 1), out ReadOnlySpan<byte> text));
            Assert.AreEqual(0, text.Length);
        }

        [Test]
        public void test_party_chat_request_short_body_is_malformed()
        {
            Assert.IsFalse(PartyChatRequest.TryRead(RequestBody(10, 5), out _));
            Assert.IsFalse(PartyChatRequest.TryRead(RequestBody(MAX_TEXT, MAX_TEXT - 1), out _));
        }

        [Test]
        public void test_party_chat_request_padded_body_is_malformed()
        {
            Assert.IsFalse(PartyChatRequest.TryRead(RequestBody(5, 10), out _));
            Assert.IsFalse(PartyChatRequest.TryRead(RequestBody(MAX_TEXT, MAX_TEXT + 1), out _));
            Assert.IsFalse(PartyChatRequest.TryRead(new byte[] { 0, 0, (byte)'a' }, out _));
        }

        [Test]
        public void test_party_chat_request_body_under_two_bytes_is_malformed()
        {
            Assert.IsFalse(PartyChatRequest.TryRead(ReadOnlySpan<byte>.Empty, out _));
            Assert.IsFalse(PartyChatRequest.TryRead(new byte[1], out _));
        }

        [Test]
        public void test_party_chat_request_declared_ushort_max_is_malformed_without_throwing()
        {
            Assert.DoesNotThrow(() => Assert.IsFalse(PartyChatRequest.TryRead(RequestBody(ushort.MaxValue, 3), out _)));
        }

        [Test]
        public void test_party_chat_message_name_length_over_limit_is_malformed()
        {
            byte[] body = MessageBody(MAX_NAME + 1, 1, 1);

            Assert.IsFalse(PartyChatMessage.TryRead(body, out uint id, out string name, out ReadOnlySpan<byte> text));
            Assert.AreEqual(0u, id);
            Assert.AreEqual(string.Empty, name);
            Assert.AreEqual(0, text.Length);
        }

        [Test]
        public void test_party_chat_message_text_length_over_limit_is_malformed()
        {
            byte[] body = MessageBody(1, MAX_TEXT + 1, MAX_TEXT + 1);

            Assert.IsFalse(PartyChatMessage.TryRead(body, out _, out _, out _));
        }

        [Test]
        public void test_party_chat_message_short_body_is_malformed()
        {
            Assert.IsFalse(PartyChatMessage.TryRead(MessageBody(1, 10, 5), out _, out _, out _));
        }

        [Test]
        public void test_party_chat_message_padded_body_is_malformed()
        {
            Assert.IsFalse(PartyChatMessage.TryRead(MessageBody(1, 5, 10), out uint id, out string name,
                out ReadOnlySpan<byte> text));
            Assert.AreEqual(0u, id);
            Assert.AreEqual(string.Empty, name);
            Assert.AreEqual(0, text.Length);
        }

        [Test]
        public void test_party_chat_message_truncated_bodies_never_throw()
        {
            byte[] valid = MessageBody(3, 4, 4);

            for (int length = 0; length < valid.Length; length++)
            {
                int captured = length;
                Assert.DoesNotThrow(() =>
                    Assert.IsFalse(PartyChatMessage.TryRead(valid.AsSpan(0, captured), out _, out _, out _)));
            }

            Assert.IsTrue(PartyChatMessage.TryRead(valid, out _, out _, out _));
        }
    }
}
