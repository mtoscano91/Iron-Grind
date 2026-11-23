using System;
using System.Collections.Generic;
using IronGrind.Networking;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.NpcShop
{
    /// <summary>
    /// NPC Shop Story 003: the 14 shop wire messages (BuyRequest, BuyResult, SellRequest, SellResult and the 10
    /// shared-schema rejections) - ids, body sizes, round trips, golden bytes, length-only decoding and registry rows.
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_WireMessages_Tests
    {
        private const ushort ROD_MIN = 0xE000;
        private const ushort ROD_MAX = 0xEFFF;

        /// <summary>One rejection codec, so the 10 identical schemas run through one set of tests.</summary>
        internal sealed class RejectionCodec
        {
            public readonly string Name;
            public readonly ushort Id;
            public readonly int BodySize;
            public readonly Func<uint, byte[], bool> Write;
            public readonly Func<byte[], uint?> Read;

            public RejectionCodec(string name, ushort id, int bodySize, Func<uint, byte[], bool> write, Func<byte[], uint?> read)
            {
                Name = name;
                Id = id;
                BodySize = bodySize;
                Write = write;
                Read = read;
            }

            public override string ToString() => Name;
        }

        private static readonly RejectionCodec[] Rejections =
        {
            new RejectionCodec(nameof(RejectedNoNPCSession), RejectedNoNPCSession.MessageTypeId, RejectedNoNPCSession.BodySize,
                (r, b) => new RejectedNoNPCSession(r).Write(b),
                b => RejectedNoNPCSession.TryRead(b, out RejectedNoNPCSession m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedInvalidQuantity), RejectedInvalidQuantity.MessageTypeId, RejectedInvalidQuantity.BodySize,
                (r, b) => new RejectedInvalidQuantity(r).Write(b),
                b => RejectedInvalidQuantity.TryRead(b, out RejectedInvalidQuantity m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedItemNotInCatalog), RejectedItemNotInCatalog.MessageTypeId, RejectedItemNotInCatalog.BodySize,
                (r, b) => new RejectedItemNotInCatalog(r).Write(b),
                b => RejectedItemNotInCatalog.TryRead(b, out RejectedItemNotInCatalog m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedInsufficientFunds), RejectedInsufficientFunds.MessageTypeId, RejectedInsufficientFunds.BodySize,
                (r, b) => new RejectedInsufficientFunds(r).Write(b),
                b => RejectedInsufficientFunds.TryRead(b, out RejectedInsufficientFunds m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedInventoryFull), RejectedInventoryFull.MessageTypeId, RejectedInventoryFull.BodySize,
                (r, b) => new RejectedInventoryFull(r).Write(b),
                b => RejectedInventoryFull.TryRead(b, out RejectedInventoryFull m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedRateLimited), RejectedRateLimited.MessageTypeId, RejectedRateLimited.BodySize,
                (r, b) => new RejectedRateLimited(r).Write(b),
                b => RejectedRateLimited.TryRead(b, out RejectedRateLimited m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedInvalidSlot), RejectedInvalidSlot.MessageTypeId, RejectedInvalidSlot.BodySize,
                (r, b) => new RejectedInvalidSlot(r).Write(b),
                b => RejectedInvalidSlot.TryRead(b, out RejectedInvalidSlot m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedItemMismatch), RejectedItemMismatch.MessageTypeId, RejectedItemMismatch.BodySize,
                (r, b) => new RejectedItemMismatch(r).Write(b),
                b => RejectedItemMismatch.TryRead(b, out RejectedItemMismatch m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedSlotLocked), RejectedSlotLocked.MessageTypeId, RejectedSlotLocked.BodySize,
                (r, b) => new RejectedSlotLocked(r).Write(b),
                b => RejectedSlotLocked.TryRead(b, out RejectedSlotLocked m) ? m.RequestId : (uint?)null),
            new RejectionCodec(nameof(RejectedUnsellable), RejectedUnsellable.MessageTypeId, RejectedUnsellable.BodySize,
                (r, b) => new RejectedUnsellable(r).Write(b),
                b => RejectedUnsellable.TryRead(b, out RejectedUnsellable m) ? m.RequestId : (uint?)null),
        };

        private static readonly ushort[] AllIds =
        {
            BuyRequest.MessageTypeId, BuyResult.MessageTypeId, SellRequest.MessageTypeId, SellResult.MessageTypeId,
            RejectedNoNPCSession.MessageTypeId, RejectedInvalidQuantity.MessageTypeId, RejectedItemNotInCatalog.MessageTypeId,
            RejectedInsufficientFunds.MessageTypeId, RejectedInventoryFull.MessageTypeId, RejectedRateLimited.MessageTypeId,
            RejectedInvalidSlot.MessageTypeId, RejectedItemMismatch.MessageTypeId, RejectedSlotLocked.MessageTypeId,
            RejectedUnsellable.MessageTypeId
        };

        // ---- AC-1 ids ----

        [Test]
        public void test_wire_messages_ids_match_the_ac1_block()
        {
            Assert.AreEqual((ushort)0xE180, BuyRequest.MessageTypeId);
            Assert.AreEqual((ushort)0xE181, BuyResult.MessageTypeId);
            Assert.AreEqual((ushort)0xE182, SellRequest.MessageTypeId);
            Assert.AreEqual((ushort)0xE183, SellResult.MessageTypeId);
            Assert.AreEqual((ushort)0xE184, RejectedNoNPCSession.MessageTypeId);
            Assert.AreEqual((ushort)0xE185, RejectedInvalidQuantity.MessageTypeId);
            Assert.AreEqual((ushort)0xE186, RejectedItemNotInCatalog.MessageTypeId);
            Assert.AreEqual((ushort)0xE187, RejectedInsufficientFunds.MessageTypeId);
            Assert.AreEqual((ushort)0xE188, RejectedInventoryFull.MessageTypeId);
            Assert.AreEqual((ushort)0xE189, RejectedRateLimited.MessageTypeId);
            Assert.AreEqual((ushort)0xE18A, RejectedInvalidSlot.MessageTypeId);
            Assert.AreEqual((ushort)0xE18B, RejectedItemMismatch.MessageTypeId);
            Assert.AreEqual((ushort)0xE18C, RejectedSlotLocked.MessageTypeId);
            Assert.AreEqual((ushort)0xE18D, RejectedUnsellable.MessageTypeId);
        }

        [Test]
        public void test_wire_messages_ids_are_distinct_in_rod_range_and_unique_in_the_registry()
        {
            var seen = new HashSet<ushort>();
            foreach (ushort id in AllIds)
            {
                Assert.IsTrue(seen.Add(id), "duplicate id 0x" + id.ToString("X4"));
                Assert.GreaterOrEqual(id, ROD_MIN);
                Assert.LessOrEqual(id, ROD_MAX);
            }

            Assert.AreEqual(14, seen.Count);

            var counts = new Dictionary<ushort, int>();
            foreach (MessageRoutingEntry row in MessageRoutingRegistry.AllEntries)
            {
                counts.TryGetValue(row.MessageTypeId, out int n);
                counts[row.MessageTypeId] = n + 1;
            }

            foreach (ushort id in AllIds)
            {
                Assert.AreEqual(1, counts[id], "0x" + id.ToString("X4") + " must have exactly one registry row");
            }
        }

        // ---- AC-2 body sizes, round trips, golden bytes ----

        [Test]
        public void test_wire_messages_body_sizes_match_the_wire_gdd()
        {
            Assert.AreEqual(9, BuyRequest.BodySize);
            Assert.AreEqual(13, BuyResult.BodySize);
            Assert.AreEqual(10, SellRequest.BodySize);
            Assert.AreEqual(17, SellResult.BodySize);
            foreach (RejectionCodec codec in Rejections)
            {
                Assert.AreEqual(4, codec.BodySize, codec.Name);
            }
        }

        [Test]
        public void test_wire_messages_buy_request_golden_bytes_and_round_trip()
        {
            var buffer = new byte[BuyRequest.BodySize];

            Assert.IsTrue(new BuyRequest(0x01020304u, 0x0A0B0C0Du, 7).Write(buffer));

            CollectionAssert.AreEqual(new byte[] { 0x04, 0x03, 0x02, 0x01, 0x0D, 0x0C, 0x0B, 0x0A, 0x07 }, buffer);
            Assert.IsTrue(BuyRequest.TryRead(buffer, out BuyRequest read));
            Assert.AreEqual(0x01020304u, read.RequestId);
            Assert.AreEqual(0x0A0B0C0Du, read.ItemId);
            Assert.AreEqual((byte)7, read.Quantity);
        }

        [Test]
        public void test_wire_messages_buy_request_max_values_round_trip()
        {
            var buffer = new byte[BuyRequest.BodySize];

            Assert.IsTrue(new BuyRequest(uint.MaxValue, uint.MaxValue, byte.MaxValue).Write(buffer));
            Assert.IsTrue(BuyRequest.TryRead(buffer, out BuyRequest read));

            Assert.AreEqual(uint.MaxValue, read.RequestId);
            Assert.AreEqual(uint.MaxValue, read.ItemId);
            Assert.AreEqual(byte.MaxValue, read.Quantity);
        }

        [Test]
        public void test_wire_messages_buy_result_golden_bytes_and_round_trip()
        {
            var buffer = new byte[BuyResult.BodySize];

            Assert.IsTrue(new BuyResult(0x01020304u, 0x0A0B0C0Du, 99, 0x11223344u).Write(buffer));

            CollectionAssert.AreEqual(new byte[]
            {
                0x04, 0x03, 0x02, 0x01, 0x0D, 0x0C, 0x0B, 0x0A, 0x63, 0x44, 0x33, 0x22, 0x11
            }, buffer);
            Assert.IsTrue(BuyResult.TryRead(buffer, out BuyResult read));
            Assert.AreEqual(0x01020304u, read.RequestId);
            Assert.AreEqual(0x0A0B0C0Du, read.ItemId);
            Assert.AreEqual((byte)99, read.Quantity);
            Assert.AreEqual(0x11223344u, read.NewGoldBalance);
        }

        [Test]
        public void test_wire_messages_buy_result_max_values_round_trip()
        {
            var buffer = new byte[BuyResult.BodySize];

            Assert.IsTrue(new BuyResult(uint.MaxValue, uint.MaxValue, byte.MaxValue, uint.MaxValue).Write(buffer));
            Assert.IsTrue(BuyResult.TryRead(buffer, out BuyResult read));

            Assert.AreEqual(uint.MaxValue, read.RequestId);
            Assert.AreEqual(uint.MaxValue, read.ItemId);
            Assert.AreEqual(byte.MaxValue, read.Quantity);
            Assert.AreEqual(uint.MaxValue, read.NewGoldBalance);
        }

        [Test]
        public void test_wire_messages_sell_request_golden_bytes_and_round_trip()
        {
            var buffer = new byte[SellRequest.BodySize];

            Assert.IsTrue(new SellRequest(0x01020304u, 19, 0x0A0B0C0Du, 5).Write(buffer));

            CollectionAssert.AreEqual(new byte[] { 0x04, 0x03, 0x02, 0x01, 0x13, 0x0D, 0x0C, 0x0B, 0x0A, 0x05 }, buffer);
            Assert.IsTrue(SellRequest.TryRead(buffer, out SellRequest read));
            Assert.AreEqual(0x01020304u, read.RequestId);
            Assert.AreEqual((byte)19, read.SlotIndex);
            Assert.AreEqual(0x0A0B0C0Du, read.ItemId);
            Assert.AreEqual((byte)5, read.Quantity);
        }

        [Test]
        public void test_wire_messages_sell_request_max_values_round_trip()
        {
            var buffer = new byte[SellRequest.BodySize];

            Assert.IsTrue(new SellRequest(uint.MaxValue, byte.MaxValue, uint.MaxValue, byte.MaxValue).Write(buffer));
            Assert.IsTrue(SellRequest.TryRead(buffer, out SellRequest read));

            Assert.AreEqual(uint.MaxValue, read.RequestId);
            Assert.AreEqual(byte.MaxValue, read.SlotIndex);
            Assert.AreEqual(uint.MaxValue, read.ItemId);
            Assert.AreEqual(byte.MaxValue, read.Quantity);
        }

        [Test]
        public void test_wire_messages_sell_result_golden_bytes_and_round_trip()
        {
            var buffer = new byte[SellResult.BodySize];

            Assert.IsTrue(new SellResult(0x01020304u, 0x0A0B0C0Du, 3, 0x00000096u, 0x11223344u).Write(buffer));

            CollectionAssert.AreEqual(new byte[]
            {
                0x04, 0x03, 0x02, 0x01, 0x0D, 0x0C, 0x0B, 0x0A, 0x03, 0x96, 0x00, 0x00, 0x00, 0x44, 0x33, 0x22, 0x11
            }, buffer);
            Assert.IsTrue(SellResult.TryRead(buffer, out SellResult read));
            Assert.AreEqual(0x01020304u, read.RequestId);
            Assert.AreEqual(0x0A0B0C0Du, read.ItemId);
            Assert.AreEqual((byte)3, read.QuantitySold);
            Assert.AreEqual(0x96u, read.GoldEarned);
            Assert.AreEqual(0x11223344u, read.NewGoldBalance);
        }

        [Test]
        public void test_wire_messages_sell_result_max_values_round_trip()
        {
            var buffer = new byte[SellResult.BodySize];

            Assert.IsTrue(new SellResult(uint.MaxValue, uint.MaxValue, byte.MaxValue, uint.MaxValue, uint.MaxValue).Write(buffer));
            Assert.IsTrue(SellResult.TryRead(buffer, out SellResult read));

            Assert.AreEqual(uint.MaxValue, read.RequestId);
            Assert.AreEqual(uint.MaxValue, read.ItemId);
            Assert.AreEqual(byte.MaxValue, read.QuantitySold);
            Assert.AreEqual(uint.MaxValue, read.GoldEarned);
            Assert.AreEqual(uint.MaxValue, read.NewGoldBalance);
        }

        [TestCaseSource(nameof(Rejections))]
        public void test_wire_messages_rejection_golden_bytes_and_round_trip(RejectionCodec codec)
        {
            var buffer = new byte[codec.BodySize];

            Assert.IsTrue(codec.Write(0x01020304u, buffer));

            CollectionAssert.AreEqual(new byte[] { 0x04, 0x03, 0x02, 0x01 }, buffer);
            Assert.AreEqual(0x01020304u, codec.Read(buffer));
        }

        [TestCaseSource(nameof(Rejections))]
        public void test_wire_messages_rejection_max_and_zero_request_id_round_trip(RejectionCodec codec)
        {
            var buffer = new byte[codec.BodySize];

            Assert.IsTrue(codec.Write(uint.MaxValue, buffer));
            Assert.AreEqual(uint.MaxValue, codec.Read(buffer));
            Assert.IsTrue(codec.Write(0u, buffer));
            Assert.AreEqual(0u, codec.Read(buffer));
        }

        // ---- AC-3 malformed bodies and length-only decoding ----

        [Test]
        public void test_wire_messages_buy_and_sell_one_byte_short_returns_false()
        {
            Assert.IsFalse(BuyRequest.TryRead(new byte[BuyRequest.BodySize - 1], out _));
            Assert.IsFalse(BuyResult.TryRead(new byte[BuyResult.BodySize - 1], out _));
            Assert.IsFalse(SellRequest.TryRead(new byte[SellRequest.BodySize - 1], out _));
            Assert.IsFalse(SellResult.TryRead(new byte[SellResult.BodySize - 1], out _));
            Assert.IsFalse(BuyRequest.TryRead(ReadOnlySpan<byte>.Empty, out _));
        }

        [TestCaseSource(nameof(Rejections))]
        public void test_wire_messages_rejection_one_byte_short_returns_false(RejectionCodec codec)
        {
            Assert.IsNull(codec.Read(new byte[codec.BodySize - 1]));
            Assert.IsNull(codec.Read(Array.Empty<byte>()));
        }

        [Test]
        public void test_wire_messages_buy_request_quantity_0_decodes_unchanged()
        {
            var buffer = new byte[BuyRequest.BodySize];
            Assert.IsTrue(new BuyRequest(1u, 2u, 0).Write(buffer));

            Assert.IsTrue(BuyRequest.TryRead(buffer, out BuyRequest read));

            Assert.AreEqual((byte)0, read.Quantity);
            Assert.AreEqual(1u, read.RequestId);
        }

        [Test]
        public void test_wire_messages_sell_request_slot_20_and_quantity_0_decode_unchanged()
        {
            var buffer = new byte[SellRequest.BodySize];
            Assert.IsTrue(new SellRequest(1u, 20, 2u, 0).Write(buffer));

            Assert.IsTrue(SellRequest.TryRead(buffer, out SellRequest read));

            Assert.AreEqual((byte)20, read.SlotIndex);
            Assert.AreEqual((byte)0, read.Quantity);
        }

        [Test]
        public void test_wire_messages_buy_and_sell_result_quantity_0_decode_unchanged()
        {
            var buy = new byte[BuyResult.BodySize];
            var sell = new byte[SellResult.BodySize];
            Assert.IsTrue(new BuyResult(1u, 2u, 0, 3u).Write(buy));
            Assert.IsTrue(new SellResult(1u, 2u, 0, 0u, 3u).Write(sell));

            Assert.IsTrue(BuyResult.TryRead(buy, out BuyResult buyRead));
            Assert.IsTrue(SellResult.TryRead(sell, out SellResult sellRead));

            Assert.AreEqual((byte)0, buyRead.Quantity);
            Assert.AreEqual((byte)0, sellRead.QuantitySold);
        }

        [Test]
        public void test_wire_messages_buy_and_sell_longer_body_reads_the_first_body_size_bytes_and_writes_no_further()
        {
            const byte SENTINEL = 0xAA;
            var buyRequest = Filled(BuyRequest.BodySize + 3, SENTINEL);
            var buyResult = Filled(BuyResult.BodySize + 3, SENTINEL);
            var sellRequest = Filled(SellRequest.BodySize + 3, SENTINEL);
            var sellResult = Filled(SellResult.BodySize + 3, SENTINEL);

            Assert.IsTrue(new BuyRequest(5u, 6u, 7).Write(buyRequest));
            Assert.IsTrue(new BuyResult(5u, 6u, 7, 8u).Write(buyResult));
            Assert.IsTrue(new SellRequest(5u, 19, 6u, 7).Write(sellRequest));
            Assert.IsTrue(new SellResult(5u, 6u, 7, 8u, 9u).Write(sellResult));

            AssertTail(buyRequest, BuyRequest.BodySize, SENTINEL);
            AssertTail(buyResult, BuyResult.BodySize, SENTINEL);
            AssertTail(sellRequest, SellRequest.BodySize, SENTINEL);
            AssertTail(sellResult, SellResult.BodySize, SENTINEL);

            Assert.IsTrue(BuyRequest.TryRead(buyRequest, out BuyRequest br));
            Assert.AreEqual(5u, br.RequestId);
            Assert.AreEqual(6u, br.ItemId);
            Assert.AreEqual((byte)7, br.Quantity);
            Assert.IsTrue(BuyResult.TryRead(buyResult, out BuyResult bres));
            Assert.AreEqual(5u, bres.RequestId);
            Assert.AreEqual(8u, bres.NewGoldBalance);
            Assert.IsTrue(SellRequest.TryRead(sellRequest, out SellRequest sr));
            Assert.AreEqual((byte)19, sr.SlotIndex);
            Assert.AreEqual((byte)7, sr.Quantity);
            Assert.IsTrue(SellResult.TryRead(sellResult, out SellResult sres));
            Assert.AreEqual(8u, sres.GoldEarned);
            Assert.AreEqual(9u, sres.NewGoldBalance);
        }

        [TestCaseSource(nameof(Rejections))]
        public void test_wire_messages_rejection_longer_body_reads_the_first_4_bytes_and_writes_no_further(RejectionCodec codec)
        {
            const byte SENTINEL = 0xAA;
            var buffer = Filled(codec.BodySize + 3, SENTINEL);

            Assert.IsTrue(codec.Write(0x01020304u, buffer));

            AssertTail(buffer, codec.BodySize, SENTINEL);
            Assert.AreEqual(0x01020304u, codec.Read(buffer));
        }

        [Test]
        public void test_wire_messages_short_destination_write_returns_false_and_writes_nothing()
        {
            var small = new byte[3];
            var buyRequest = new byte[BuyRequest.BodySize - 1];
            var buyResult = new byte[BuyResult.BodySize - 1];
            var sellRequest = new byte[SellRequest.BodySize - 1];
            var sellResult = new byte[SellResult.BodySize - 1];

            Assert.IsFalse(new BuyRequest(1u, 2u, 3).Write(buyRequest));
            Assert.IsFalse(new BuyResult(1u, 2u, 3, 4u).Write(buyResult));
            Assert.IsFalse(new SellRequest(1u, 2, 3u, 4).Write(sellRequest));
            Assert.IsFalse(new SellResult(1u, 2u, 3, 4u, 5u).Write(sellResult));
            foreach (RejectionCodec codec in Rejections)
            {
                Assert.IsFalse(codec.Write(0xFFFFFFFFu, small), codec.Name);
            }

            CollectionAssert.AreEqual(new byte[buyRequest.Length], buyRequest);
            CollectionAssert.AreEqual(new byte[buyResult.Length], buyResult);
            CollectionAssert.AreEqual(new byte[sellRequest.Length], sellRequest);
            CollectionAssert.AreEqual(new byte[sellResult.Length], sellResult);
            CollectionAssert.AreEqual(new byte[3], small);
        }

        [Test]
        public void test_wire_messages_sell_request_and_result_read_hand_written_golden_bytes()
        {
            byte[] sellRequest = { 0x04, 0x03, 0x02, 0x01, 0x13, 0x0D, 0x0C, 0x0B, 0x0A, 0x05 };
            byte[] sellResult =
            {
                0x04, 0x03, 0x02, 0x01, 0x0D, 0x0C, 0x0B, 0x0A, 0x03, 0x96, 0x00, 0x00, 0x00, 0x44, 0x33, 0x22, 0x11
            };

            Assert.IsTrue(SellRequest.TryRead(sellRequest, out SellRequest request));
            Assert.IsTrue(SellResult.TryRead(sellResult, out SellResult result));

            Assert.AreEqual(0x01020304u, request.RequestId);
            Assert.AreEqual((byte)19, request.SlotIndex);
            Assert.AreEqual(0x0A0B0C0Du, request.ItemId);
            Assert.AreEqual((byte)5, request.Quantity);
            Assert.AreEqual(0x01020304u, result.RequestId);
            Assert.AreEqual(0x0A0B0C0Du, result.ItemId);
            Assert.AreEqual((byte)3, result.QuantitySold);
            Assert.AreEqual(0x96u, result.GoldEarned);
            Assert.AreEqual(0x11223344u, result.NewGoldBalance);
        }

        private static byte[] Filled(int length, byte value)
        {
            var bytes = new byte[length];
            for (int i = 0; i < length; i++)
            {
                bytes[i] = value;
            }

            return bytes;
        }

        private static void AssertTail(byte[] buffer, int bodySize, byte sentinel)
        {
            for (int i = bodySize; i < buffer.Length; i++)
            {
                Assert.AreEqual(sentinel, buffer[i], "byte " + i + " past the body was written");
            }
        }

        // ---- AC-4 routing ----

        [TestCase((ushort)0xE180, MessageDirection.ClientToServer, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE181, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE182, MessageDirection.ClientToServer, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE183, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE184, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE185, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE186, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE187, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE188, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE189, MessageDirection.ServerToOwningClient, DesignPillar.Infrastructure)]
        [TestCase((ushort)0xE18A, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE18B, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE18C, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        [TestCase((ushort)0xE18D, MessageDirection.ServerToOwningClient, DesignPillar.EarnedPower)]
        public void test_wire_messages_registry_row_has_priority_path_direction_and_pillar(
            ushort id, MessageDirection direction, DesignPillar pillar)
        {
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(id, out MessageRoutingEntry entry));

            Assert.AreEqual(direction, entry.Direction);
            Assert.AreEqual(pillar, entry.Pillars);
            Assert.AreEqual(MessageDeliveryContext.PriorityPath, entry.DeliveryContext);
            Assert.AreEqual(NetworkChannel.ReliableOrdered, entry.Channel);
            Assert.IsFalse(entry.IsMcr3Exception);
        }

        [Test]
        public void test_wire_messages_registry_rows_are_named_after_their_types()
        {
            AssertRowName(BuyRequest.MessageTypeId, nameof(BuyRequest));
            AssertRowName(BuyResult.MessageTypeId, nameof(BuyResult));
            AssertRowName(SellRequest.MessageTypeId, nameof(SellRequest));
            AssertRowName(SellResult.MessageTypeId, nameof(SellResult));
            foreach (RejectionCodec codec in Rejections)
            {
                Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(codec.Id, out MessageRoutingEntry row), codec.Name);
                Assert.AreEqual(codec.Name, row.MessageName);
            }
        }

        private static void AssertRowName(ushort id, string name)
        {
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(id, out MessageRoutingEntry row), name);
            Assert.AreEqual(name, row.MessageName);
        }
    }
}
