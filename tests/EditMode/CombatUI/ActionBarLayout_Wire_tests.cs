using System;
using System.Collections.Generic;
using IronGrind.Networking;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 001: ActionBarLayout value types, the shared 41-byte body codec, SetActionBarLayout (0xE1A0)
    /// and ActionBarLayoutMessage (0xE1A1) full-message codecs, and their registry rows.
    /// </summary>
    [TestFixture]
    internal sealed class ActionBarLayout_Wire_Tests
    {
        private const ushort ROD_MIN = 0xE000;
        private const ushort ROD_MAX = 0xEFFF;

        private static ActionSlot Skill(uint id) => new ActionSlot(ActionSlotKind.Skill, id);

        private static ActionSlot Potion(uint id) => new ActionSlot(ActionSlotKind.Potion, id);

        private static ActionBarLayout MixedLayout(bool expanded) => new ActionBarLayout(
            Skill(7), Potion(1001), ActionSlot.Empty, Skill(7), Potion(1002), ActionSlot.Empty, ActionSlot.Empty, Skill(3), expanded);

        private static byte[] ValidBody()
        {
            var body = new byte[ActionBarLayout.BODY_SIZE];
            ActionBarLayoutBodyCodec.Write(body, MixedLayout(true));
            return body;
        }

        // ---- AC-1/2 round trip ----

        [TestCase(true)]
        [TestCase(false)]
        public void test_action_bar_layout_body_round_trip_mixed_layout_is_exact(bool expanded)
        {
            ActionBarLayout layout = MixedLayout(expanded);
            var body = new byte[ActionBarLayout.BODY_SIZE];

            int written = ActionBarLayoutBodyCodec.Write(body, layout);
            bool ok = ActionBarLayoutBodyCodec.TryDecode(body, out ActionBarLayout decoded, out ActionBarStructuralCheck check);

            Assert.AreEqual(41, written);
            Assert.IsTrue(ok);
            Assert.AreEqual(layout, decoded);
            Assert.AreEqual(expanded, decoded.BarIsExpanded);
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Assert.AreEqual(layout[i], decoded[i], "slot " + i);
            }

            Assert.IsTrue(check.IsValid);
        }

        [Test]
        public void test_action_bar_layout_body_round_trip_all_empty_collapsed_is_all_zero_bytes()
        {
            var body = new byte[ActionBarLayout.BODY_SIZE];
            body[0] = 0xFF; // prove Write overwrites

            ActionBarLayoutBodyCodec.Write(body, ActionBarLayout.Default);
            bool ok = ActionBarLayoutBodyCodec.TryDecode(body, out ActionBarLayout decoded);

            Assert.IsTrue(ok);
            Assert.AreEqual(ActionBarLayout.Default, decoded);
            Assert.IsFalse(decoded.BarIsExpanded);
            Assert.That(body, Is.All.EqualTo((byte)0));
        }

        [Test]
        public void test_action_bar_layout_body_round_trip_max_uint_id_is_exact()
        {
            var layout = new ActionBarLayout(Skill(uint.MaxValue), Potion(uint.MaxValue), ActionSlot.Empty, ActionSlot.Empty,
                ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, Skill(uint.MaxValue), true);
            var body = new byte[ActionBarLayout.BODY_SIZE];

            ActionBarLayoutBodyCodec.Write(body, layout);
            bool ok = ActionBarLayoutBodyCodec.TryDecode(body, out ActionBarLayout decoded);

            Assert.IsTrue(ok);
            Assert.AreEqual(uint.MaxValue, decoded[0].Id);
            Assert.AreEqual(layout, decoded);
        }

        [Test]
        public void test_action_bar_layout_body_encoding_is_little_endian_kind_then_id()
        {
            var layout = new ActionBarLayout(Potion(0x01020304u), ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty,
                ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, true);
            var body = new byte[ActionBarLayout.BODY_SIZE];

            ActionBarLayoutBodyCodec.Write(body, layout);

            Assert.That(body.AsSpan(0, 5).ToArray(), Is.EqualTo(new byte[] { 2, 0x04, 0x03, 0x02, 0x01 }));
            Assert.AreEqual(1, body[40]);
        }

        [Test]
        public void test_action_bar_layout_body_write_into_short_destination_throws_and_writes_nothing()
        {
            var body = new byte[ActionBarLayout.BODY_SIZE - 1];

            Assert.Throws<ArgumentException>(() => ActionBarLayoutBodyCodec.Write(body, MixedLayout(true)));

            Assert.That(body, Is.All.EqualTo((byte)0));
        }

        [Test]
        public void test_action_bar_layout_message_write_into_destination_without_room_for_body_throws()
        {
            var shortForSet = new byte[SetActionBarLayout.WireSize - 1];
            var shortForPush = new byte[ActionBarLayoutMessage.WireSize - 1];

            Assert.Throws<ArgumentException>(() => SetActionBarLayoutCodec.Write(shortForSet, 1u, 1u, 1u, MixedLayout(true)));
            Assert.Throws<ArgumentException>(() => ActionBarLayoutMessageCodec.Write(shortForPush, 1u, 1u, MixedLayout(true)));
        }

        [Test]
        public void test_action_bar_layout_slot_indexer_out_of_range_throws()
        {
            ActionBarLayout layout = MixedLayout(false);

            Assert.Throws<ArgumentOutOfRangeException>(() => { var _ = layout[8]; });
            Assert.Throws<ArgumentOutOfRangeException>(() => { var _ = layout[-1]; });
        }

        [Test]
        public void test_action_bar_layout_equality_differs_on_any_slot_or_flag()
        {
            ActionBarLayout a = MixedLayout(true);

            Assert.AreEqual(a, MixedLayout(true));
            Assert.AreEqual(a.GetHashCode(), MixedLayout(true).GetHashCode());
            Assert.AreNotEqual(a, MixedLayout(false));
            Assert.AreNotEqual(a, new ActionBarLayout(Skill(7), Potion(1001), ActionSlot.Empty, Skill(7), Potion(1002),
                ActionSlot.Empty, ActionSlot.Empty, Skill(4), true));
        }

        // ---- AC-3 length ----

        [TestCase(0)]
        [TestCase(40)]
        [TestCase(42)]
        public void test_action_bar_layout_body_wrong_length_is_malformed_without_exception(int length)
        {
            var body = new byte[length];
            bool ok = true;

            Assert.DoesNotThrow(() => ok = ActionBarLayoutBodyCodec.TryDecode(body, out _, out _));

            Assert.IsFalse(ok);
        }

        // ---- AC-4 structure ----

        [Test]
        public void test_action_bar_layout_structural_check_reports_exactly_the_bad_slots_and_flag()
        {
            byte[] body = ValidBody();
            body[2 * 5] = 3;               // slot 2: kind 3
            body[4 * 5] = 0;               // slot 4: Empty ...
            body[4 * 5 + 1] = 5;           // ... with id 5 (clear the upper id bytes left by the fixture)
            body[4 * 5 + 2] = 0;
            body[4 * 5 + 3] = 0;
            body[4 * 5 + 4] = 0;
            body[40] = 2;                  // flag 2

            bool ok = ActionBarLayoutBodyCodec.TryDecode(body, out ActionBarLayout layout, out ActionBarStructuralCheck check);

            Assert.IsTrue(ok, "content problems are not a whole-message reject");
            Assert.IsFalse(check.IsValid);
            Assert.IsTrue(check.FlagInvalid);
            Assert.AreEqual((byte)((1 << 2) | (1 << 4)), check.InvalidSlotMask);
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Assert.AreEqual(i == 2 || i == 4, check.IsSlotInvalid(i), "slot " + i);
            }

            Assert.AreEqual((byte)3, (byte)layout[2].Kind, "raw out-of-range kind is preserved");
            Assert.AreEqual(5u, layout[4].Id);
        }

        [TestCase((byte)2)]
        [TestCase((byte)255)]
        public void test_action_bar_layout_flag_above_one_decodes_collapsed_and_is_reported(byte flag)
        {
            byte[] body = ValidBody();
            body[ActionBarLayout.BODY_SIZE - 1] = flag;

            bool ok = ActionBarLayoutBodyCodec.TryDecode(body, out ActionBarLayout layout, out ActionBarStructuralCheck check);

            Assert.IsTrue(ok);
            Assert.IsFalse(layout.BarIsExpanded);
            Assert.IsTrue(check.FlagInvalid);
            Assert.AreEqual((byte)0, check.InvalidSlotMask);
        }

        [TestCase((byte)3)]
        [TestCase((byte)255)]
        public void test_action_bar_layout_out_of_range_kind_with_id_zero_is_reported(byte kind)
        {
            byte[] body = ValidBody();
            const int slot = 1; // Potion 1001 in the fixture
            body[slot * 5] = kind;
            body[slot * 5 + 1] = 0;
            body[slot * 5 + 2] = 0;
            body[slot * 5 + 3] = 0;
            body[slot * 5 + 4] = 0;

            ActionBarLayoutBodyCodec.TryDecode(body, out ActionBarLayout layout, out ActionBarStructuralCheck check);

            Assert.AreEqual(0u, layout[slot].Id);
            Assert.AreEqual((byte)(1 << slot), check.InvalidSlotMask);
            Assert.IsFalse(check.FlagInvalid);
        }

        [TestCase(0)]
        [TestCase(7)]
        public void test_action_bar_layout_bad_first_or_last_slot_sets_only_its_mask_bit(int slot)
        {
            byte[] body = ValidBody();
            body[slot * 5] = 3;

            ActionBarLayoutBodyCodec.TryDecode(body, out _, out ActionBarStructuralCheck check);

            Assert.AreEqual((byte)(1 << slot), check.InvalidSlotMask);
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                Assert.AreEqual(i == slot, check.IsSlotInvalid(i), "slot " + i);
            }

            Assert.IsFalse(check.IsSlotInvalid(-1));
            Assert.IsFalse(check.IsSlotInvalid(ActionBarLayout.SLOT_COUNT));
        }

        [Test]
        public void test_action_bar_layout_structural_check_valid_layout_reports_nothing()
        {
            bool ok = ActionBarLayoutBodyCodec.TryDecode(ValidBody(), out _, out ActionBarStructuralCheck check);

            Assert.IsTrue(ok);
            Assert.IsTrue(check.IsValid);
            Assert.AreEqual(0, check.InvalidSlotMask);
            Assert.IsFalse(check.FlagInvalid);
        }

        // ---- AC-5 messages ----

        [Test]
        public void test_set_action_bar_layout_constants_match_wire_spec()
        {
            Assert.AreEqual((ushort)0xE1A0, SetActionBarLayout.MessageTypeId);
            Assert.AreEqual(41, SetActionBarLayout.BodySize);
            Assert.AreEqual(55, SetActionBarLayout.WireSize);
            Assert.AreEqual((ushort)0xE1A1, ActionBarLayoutMessage.MessageTypeId);
            Assert.AreEqual(41, ActionBarLayoutMessage.BodySize);
            Assert.AreEqual(51, ActionBarLayoutMessage.WireSize);
        }

        [Test]
        public void test_set_action_bar_layout_codec_round_trip_preserves_envelope_and_layout()
        {
            var buffer = new byte[SetActionBarLayout.WireSize];

            int written = SetActionBarLayoutCodec.Write(buffer, 9u, 1234u, 501u, MixedLayout(true));
            bool ok = SetActionBarLayoutCodec.TryRead(buffer, out ClientEntityMessageEnvelope envelope,
                out ActionBarLayout layout, out ActionBarStructuralCheck check);

            Assert.AreEqual(55, written);
            Assert.IsTrue(ok);
            Assert.AreEqual(SetActionBarLayout.MessageTypeId, envelope.MessageTypeId);
            Assert.AreEqual(9u, envelope.SequenceNumber);
            Assert.AreEqual(MixedLayout(true), layout);
            Assert.IsTrue(check.IsValid);
        }

        [Test]
        public void test_set_action_bar_layout_codec_wrong_type_id_is_rejected()
        {
            var buffer = new byte[SetActionBarLayout.WireSize];
            SetActionBarLayoutCodec.Write(buffer, 1u, 1u, 1u, MixedLayout(false));
            buffer[0] ^= 0x01; // corrupt the type id (low or high byte, either way not 0xE1A0)

            bool ok = SetActionBarLayoutCodec.TryRead(buffer, out _, out _, out _);

            Assert.IsFalse(ok);
        }

        [TestCase(0)]
        [TestCase(13)]
        [TestCase(54)]
        [TestCase(56)]
        public void test_set_action_bar_layout_codec_wrong_total_length_is_malformed_without_exception(int length)
        {
            var good = new byte[SetActionBarLayout.WireSize];
            SetActionBarLayoutCodec.Write(good, 1u, 1u, 1u, MixedLayout(false));
            var buffer = new byte[length];
            Array.Copy(good, buffer, Math.Min(length, good.Length));
            bool ok = true;

            Assert.DoesNotThrow(() => ok = SetActionBarLayoutCodec.TryRead(buffer, out _, out _, out _));

            Assert.IsFalse(ok);
        }

        [Test]
        public void test_set_action_bar_layout_codec_try_read_body_requires_exactly_41_bytes()
        {
            Assert.IsTrue(SetActionBarLayoutCodec.TryReadBody(ValidBody(), out ActionBarLayout layout, out _));
            Assert.AreEqual(MixedLayout(true), layout);
            Assert.IsFalse(SetActionBarLayoutCodec.TryReadBody(new byte[40], out _, out _));
            Assert.IsFalse(SetActionBarLayoutCodec.TryReadBody(new byte[42], out _, out _));
        }

        [Test]
        public void test_action_bar_layout_message_codec_round_trip_preserves_envelope_and_layout()
        {
            var buffer = new byte[ActionBarLayoutMessage.WireSize];

            int written = ActionBarLayoutMessageCodec.Write(buffer, 4u, 777u, MixedLayout(false));
            bool ok = ActionBarLayoutMessageCodec.TryRead(buffer, out ServerMessageEnvelope envelope,
                out ActionBarLayout layout, out ActionBarStructuralCheck check);

            Assert.AreEqual(51, written);
            Assert.IsTrue(ok);
            Assert.AreEqual(ActionBarLayoutMessage.MessageTypeId, envelope.MessageTypeId);
            Assert.AreEqual(4u, envelope.SequenceNumber);
            Assert.AreEqual(777u, envelope.ServerTickNumber);
            Assert.AreEqual(MixedLayout(false), layout);
            Assert.IsTrue(check.IsValid);
        }

        [Test]
        public void test_action_bar_layout_message_codec_wrong_type_id_is_rejected()
        {
            var buffer = new byte[ActionBarLayoutMessage.WireSize];
            ActionBarLayoutMessageCodec.Write(buffer, 1u, 1u, MixedLayout(false));
            buffer[0] ^= 0x01; // low byte of the little-endian id: 0xE1A1 becomes 0xE1A0 (the C->S id)

            bool ok = ActionBarLayoutMessageCodec.TryRead(buffer, out _, out _, out _);

            Assert.IsFalse(ok);
        }

        [TestCase(0)]
        [TestCase(9)]
        [TestCase(50)]
        [TestCase(52)]
        public void test_action_bar_layout_message_codec_wrong_total_length_is_malformed_without_exception(int length)
        {
            var good = new byte[ActionBarLayoutMessage.WireSize];
            ActionBarLayoutMessageCodec.Write(good, 1u, 1u, MixedLayout(false));
            var buffer = new byte[length];
            Array.Copy(good, buffer, Math.Min(length, good.Length));
            bool ok = true;

            Assert.DoesNotThrow(() => ok = ActionBarLayoutMessageCodec.TryRead(buffer, out _, out _, out _));

            Assert.IsFalse(ok);
        }

        // ---- AC-5 registry ----

        [TestCase(SetActionBarLayout.MessageTypeId, "SetActionBarLayout", MessageDirection.ClientToServer)]
        [TestCase(ActionBarLayoutMessage.MessageTypeId, "ActionBarLayoutMessage", MessageDirection.ServerToOwningClient)]
        public void test_action_bar_layout_registry_row_matches_story(ushort id, string name, MessageDirection direction)
        {
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(id, out MessageRoutingEntry entry));

            Assert.GreaterOrEqual(id, ROD_MIN);
            Assert.LessOrEqual(id, ROD_MAX);
            Assert.AreEqual(name, entry.MessageName);
            Assert.AreEqual(DesignPillar.Infrastructure, entry.Pillars);
            Assert.AreEqual(direction, entry.Direction);
            Assert.AreEqual(NetworkChannel.ReliableOrdered, entry.Channel);
            Assert.AreEqual(MessageDeliveryContext.PriorityPath, entry.DeliveryContext);
        }

        [Test]
        public void test_action_bar_layout_ids_are_used_by_exactly_one_registry_row_each()
        {
            var counts = new Dictionary<ushort, int>();
            foreach (MessageRoutingEntry row in MessageRoutingRegistry.AllEntries)
            {
                counts.TryGetValue(row.MessageTypeId, out int n);
                counts[row.MessageTypeId] = n + 1;
            }

            Assert.AreEqual(1, counts[SetActionBarLayout.MessageTypeId]);
            Assert.AreEqual(1, counts[ActionBarLayoutMessage.MessageTypeId]);
        }
    }
}
