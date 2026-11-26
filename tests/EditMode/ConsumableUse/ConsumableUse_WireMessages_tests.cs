using System;
using System.Collections.Generic;
using IronGrind.Networking;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.ConsumableUse
{
    /// <summary>
    /// Consumable Use Story 001: UseItemRequest / UseItemResult / UseItemRejected - ids, body sizes, golden bytes,
    /// round trips, strict-length decoding, reason range guard and registry rows.
    /// </summary>
    [TestFixture]
    internal sealed class ConsumableUse_WireMessages_Tests
    {
        private const ushort ROD_MIN = 0xE000;
        private const ushort ROD_MAX = 0xEFFF;

        private static readonly UseItemRejectedReason[] AllReasons =
        {
            UseItemRejectedReason.CharacterDead, UseItemRejectedReason.RejectedOnCooldown,
            UseItemRejectedReason.RejectedNoItem, UseItemRejectedReason.RejectedInvalidTarget,
            UseItemRejectedReason.RejectedInvalidItem, UseItemRejectedReason.RejectedRateLimited,
            UseItemRejectedReason.ServerError
        };

        // ---- AC-1 UseItemRequest ----

        [Test]
        public void test_use_item_request_golden_bytes_and_round_trip()
        {
            var buffer = new byte[UseItemRequest.BodySize];

            Assert.IsTrue(new UseItemRequest(7u, 29u, 1).Write(buffer));

            CollectionAssert.AreEqual(new byte[] { 7, 0, 0, 0, 29, 0, 0, 0, 1 }, buffer);
            Assert.IsTrue(UseItemRequest.TryRead(buffer, out UseItemRequest read));
            Assert.AreEqual(7u, read.RequestId);
            Assert.AreEqual(29u, read.ItemId);
            Assert.AreEqual((byte)1, read.Quantity);
        }

        [Test]
        public void test_use_item_request_max_values_round_trip()
        {
            var buffer = new byte[UseItemRequest.BodySize];

            Assert.IsTrue(new UseItemRequest(uint.MaxValue, uint.MaxValue, 255).Write(buffer));
            Assert.IsTrue(UseItemRequest.TryRead(buffer, out UseItemRequest read));

            Assert.AreEqual(uint.MaxValue, read.RequestId);
            Assert.AreEqual(uint.MaxValue, read.ItemId);
            Assert.AreEqual((byte)255, read.Quantity);
        }

        [Test]
        public void test_use_item_request_wrong_length_bodies_return_false()
        {
            byte[] longBody = { 7, 0, 0, 0, 29, 0, 0, 0, 1, 9 };

            Assert.IsFalse(UseItemRequest.TryRead(new byte[8], out UseItemRequest shortRead));
            Assert.IsFalse(UseItemRequest.TryRead(longBody, out UseItemRequest longRead));
            Assert.IsFalse(UseItemRequest.TryRead(ReadOnlySpan<byte>.Empty, out UseItemRequest emptyRead));

            Assert.AreEqual(default(UseItemRequest), shortRead);
            Assert.AreEqual(default(UseItemRequest), longRead);
            Assert.AreEqual(default(UseItemRequest), emptyRead);
        }

        [Test]
        public void test_use_item_request_write_into_short_destination_returns_false_and_writes_nothing()
        {
            var buffer = new byte[8];

            Assert.IsFalse(new UseItemRequest(1u, 2u, 3).Write(buffer));

            CollectionAssert.AreEqual(new byte[8], buffer);
        }

        // ---- AC-2 UseItemResult ----

        [Test]
        public void test_use_item_result_golden_bytes_and_round_trip()
        {
            var buffer = new byte[UseItemResult.BodySize];

            Assert.IsTrue(new UseItemResult(7u, 29u, 530, 4).Write(buffer));

            CollectionAssert.AreEqual(new byte[] { 7, 0, 0, 0, 29, 0, 0, 0, 0x12, 0x02, 0, 0, 4, 0, 0, 0 }, buffer);
            Assert.IsTrue(UseItemResult.TryRead(buffer, out UseItemResult read));
            Assert.AreEqual(7u, read.RequestId);
            Assert.AreEqual(29u, read.ItemId);
            Assert.AreEqual(530, read.NewResourceValue);
            Assert.AreEqual(4, read.NewInventoryQuantity);
        }

        [Test]
        public void test_use_item_result_extreme_values_round_trip()
        {
            var buffer = new byte[UseItemResult.BodySize];

            Assert.IsTrue(new UseItemResult(uint.MaxValue, 0u, 0, 0).Write(buffer));
            Assert.IsTrue(UseItemResult.TryRead(buffer, out UseItemResult a));
            Assert.AreEqual(uint.MaxValue, a.RequestId);
            Assert.AreEqual(0u, a.ItemId);
            Assert.AreEqual(0, a.NewResourceValue);
            Assert.AreEqual(0, a.NewInventoryQuantity);

            Assert.IsTrue(new UseItemResult(1u, 1u, int.MaxValue, int.MaxValue).Write(buffer));
            Assert.IsTrue(UseItemResult.TryRead(buffer, out UseItemResult b));
            Assert.AreEqual(1u, b.RequestId);
            Assert.AreEqual(1u, b.ItemId);
            Assert.AreEqual(int.MaxValue, b.NewResourceValue);
            Assert.AreEqual(int.MaxValue, b.NewInventoryQuantity);
        }

        [Test]
        public void test_use_item_result_wrong_length_bodies_return_false()
        {
            byte[] longBody = { 7, 0, 0, 0, 29, 0, 0, 0, 0x12, 0x02, 0, 0, 4, 0, 0, 0, 9 };

            Assert.IsFalse(UseItemResult.TryRead(new byte[15], out UseItemResult shortRead));
            Assert.IsFalse(UseItemResult.TryRead(longBody, out UseItemResult longRead));
            Assert.IsFalse(UseItemResult.TryRead(ReadOnlySpan<byte>.Empty, out UseItemResult emptyRead));

            Assert.AreEqual(default(UseItemResult), shortRead);
            Assert.AreEqual(default(UseItemResult), longRead);
            Assert.AreEqual(default(UseItemResult), emptyRead);
        }

        [Test]
        public void test_use_item_result_negative_values_round_trip_with_twos_complement_bytes()
        {
            // The server never sends a negative value; this pins the codec's signed encoding only.
            var buffer = new byte[UseItemResult.BodySize];

            Assert.IsTrue(new UseItemResult(1u, 2u, -1, int.MinValue).Write(buffer));

            CollectionAssert.AreEqual(new byte[] { 1, 0, 0, 0, 2, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0x80 }, buffer);
            Assert.IsTrue(UseItemResult.TryRead(buffer, out UseItemResult read));
            Assert.AreEqual(-1, read.NewResourceValue);
            Assert.AreEqual(int.MinValue, read.NewInventoryQuantity);
        }

        [Test]
        public void test_use_item_result_write_into_short_destination_returns_false_and_writes_nothing()
        {
            var buffer = new byte[UseItemResult.BodySize - 1];

            Assert.IsFalse(new UseItemResult(7u, 29u, 530, 4).Write(buffer));

            CollectionAssert.AreEqual(new byte[UseItemResult.BodySize - 1], buffer);
        }

        // ---- AC-3 UseItemRejected ----

        [Test]
        public void test_use_item_rejected_every_reason_round_trips()
        {
            var buffer = new byte[UseItemRejected.BodySize];

            foreach (UseItemRejectedReason reason in AllReasons)
            {
                Assert.IsTrue(new UseItemRejected(0x01020304u, reason).Write(buffer), reason.ToString());
                Assert.IsTrue(UseItemRejected.TryRead(buffer, out UseItemRejected read), reason.ToString());
                Assert.AreEqual(0x01020304u, read.RequestId, reason.ToString());
                Assert.AreEqual(reason, read.Reason);
            }
        }

        [Test]
        public void test_use_item_rejected_golden_bytes()
        {
            var buffer = new byte[UseItemRejected.BodySize];

            Assert.IsTrue(new UseItemRejected(0x01020304u, UseItemRejectedReason.ServerError).Write(buffer));

            CollectionAssert.AreEqual(new byte[] { 0x04, 0x03, 0x02, 0x01, 0xFF }, buffer);
        }

        [Test]
        public void test_use_item_rejected_highest_contiguous_reason_golden_bytes()
        {
            var buffer = new byte[UseItemRejected.BodySize];

            Assert.IsTrue(new UseItemRejected(1u, UseItemRejectedReason.RejectedRateLimited).Write(buffer));

            CollectionAssert.AreEqual(new byte[] { 1, 0, 0, 0, 5 }, buffer);
            Assert.IsTrue(UseItemRejected.TryRead(buffer, out UseItemRejected read));
            Assert.AreEqual(UseItemRejectedReason.RejectedRateLimited, read.Reason);
        }

        [TestCase((byte)6)]
        [TestCase((byte)7)]
        [TestCase((byte)128)]
        [TestCase((byte)254)]
        public void test_use_item_rejected_undefined_reason_byte_returns_false(byte reason)
        {
            byte[] body = { 1, 0, 0, 0, reason };

            Assert.IsFalse(UseItemRejected.TryRead(body, out UseItemRejected read));

            Assert.AreEqual(default(UseItemRejected), read);
        }

        [Test]
        public void test_use_item_rejected_wrong_length_bodies_return_false()
        {
            byte[] longBody = { 1, 0, 0, 0, 2, 0 };

            Assert.IsFalse(UseItemRejected.TryRead(new byte[4], out UseItemRejected shortRead));
            Assert.IsFalse(UseItemRejected.TryRead(longBody, out UseItemRejected longRead));
            Assert.IsFalse(UseItemRejected.TryRead(ReadOnlySpan<byte>.Empty, out UseItemRejected emptyRead));

            Assert.AreEqual(default(UseItemRejected), shortRead);
            Assert.AreEqual(default(UseItemRejected), longRead);
            Assert.AreEqual(default(UseItemRejected), emptyRead);
        }

        [Test]
        public void test_use_item_rejected_write_into_short_destination_returns_false_and_writes_nothing()
        {
            var buffer = new byte[UseItemRejected.BodySize - 1];

            Assert.IsFalse(new UseItemRejected(7u, UseItemRejectedReason.RejectedNoItem).Write(buffer));

            CollectionAssert.AreEqual(new byte[UseItemRejected.BodySize - 1], buffer);
        }

        [Test]
        public void test_use_item_rejected_reason_values_match_the_wire_contract()
        {
            Assert.AreEqual((byte)0, (byte)UseItemRejectedReason.CharacterDead);
            Assert.AreEqual((byte)1, (byte)UseItemRejectedReason.RejectedOnCooldown);
            Assert.AreEqual((byte)2, (byte)UseItemRejectedReason.RejectedNoItem);
            Assert.AreEqual((byte)3, (byte)UseItemRejectedReason.RejectedInvalidTarget);
            Assert.AreEqual((byte)4, (byte)UseItemRejectedReason.RejectedInvalidItem);
            Assert.AreEqual((byte)5, (byte)UseItemRejectedReason.RejectedRateLimited);
            Assert.AreEqual((byte)255, (byte)UseItemRejectedReason.ServerError);
        }

        // ---- AC-4 ids, sizes, routing ----

        [Test]
        public void test_use_item_ids_and_body_sizes_match_the_contract()
        {
            Assert.AreEqual((ushort)0xE18E, UseItemRequest.MessageTypeId);
            Assert.AreEqual((ushort)0xE18F, UseItemResult.MessageTypeId);
            Assert.AreEqual((ushort)0xE190, UseItemRejected.MessageTypeId);
            Assert.AreEqual(9, UseItemRequest.BodySize);
            Assert.AreEqual(16, UseItemResult.BodySize);
            Assert.AreEqual(5, UseItemRejected.BodySize);
        }

        [Test]
        public void test_use_item_ids_are_distinct_in_rod_range_and_unique_in_the_registry()
        {
            ushort[] ids = { UseItemRequest.MessageTypeId, UseItemResult.MessageTypeId, UseItemRejected.MessageTypeId };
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

        [TestCase((ushort)0xE18E, nameof(UseItemRequest), MessageDirection.ClientToServer)]
        [TestCase((ushort)0xE18F, nameof(UseItemResult), MessageDirection.ServerToOwningClient)]
        [TestCase((ushort)0xE190, nameof(UseItemRejected), MessageDirection.ServerToOwningClient)]
        public void test_use_item_registry_row_has_priority_path_direction_and_name(
            ushort id, string name, MessageDirection direction)
        {
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(id, out MessageRoutingEntry entry));

            Assert.AreEqual(name, entry.MessageName);
            Assert.AreEqual(direction, entry.Direction);
            Assert.AreEqual(DesignPillar.EarnedPower, entry.Pillars);
            Assert.AreEqual(MessageDeliveryContext.PriorityPath, entry.DeliveryContext);
            Assert.AreEqual(NetworkChannel.ReliableOrdered, entry.Channel);
            Assert.IsFalse(entry.IsMcr3Exception);
        }
    }
}
