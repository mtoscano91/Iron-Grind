using System;
using System.Buffers.Binary;
using System.Text.RegularExpressions;
using IronGrind.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>
    /// EditMode unit tests for Entity Display Story 001: <see cref="MobEnteredZone"/> and <see cref="MobLeftZone"/>
    /// codecs and routing rows (quick spec <c>design/quick-specs/mob-lifecycle-messages-2026-12-10.md</c> R1, R3, R7).
    /// </summary>
    [TestFixture]
    internal sealed class MobLifecycleCodec_Tests
    {
        private const uint ENTITY = 0x01020304u;
        private const ushort MOB_TYPE = 7;
        private const short FACING = 900;
        private const int CURRENT_HP = 85;
        private const int MAX_HP = 120;
        private const float POSITION_TOLERANCE = 0.005f;
        private static readonly Vector3 Position = new Vector3(12.75f, 1.5f, -85.23f);

        // ---- AC-1: MobEnteredZone round trip ----

        [Test]
        public void test_mob_lifecycle_entered_round_trip_returns_input_and_body_size()
        {
            // Arrange
            var body = new byte[MobEnteredZone.BodySize];

            // Act
            int written = MobEnteredZoneCodec.WriteBody(body, ENTITY, MOB_TYPE, Position, FACING, CURRENT_HP, MAX_HP);
            bool read = MobEnteredZoneCodec.TryReadBody(body, out uint id, out ushort type, out Vector3 pos,
                out short facing, out int hp, out int maxHp);

            // Assert
            Assert.AreEqual(22, written);
            Assert.IsTrue(read);
            Assert.AreEqual(ENTITY, id);
            Assert.AreEqual(MOB_TYPE, type);
            Assert.AreEqual(Position.x, pos.x, POSITION_TOLERANCE);
            Assert.AreEqual(Position.y, pos.y, POSITION_TOLERANCE);
            Assert.AreEqual(Position.z, pos.z, POSITION_TOLERANCE);
            Assert.AreEqual(FACING, facing);
            Assert.AreEqual(CURRENT_HP, hp);
            Assert.AreEqual(MAX_HP, maxHp);
        }

        [TestCase(1u, (ushort)0, 327.67f, 0f, 327.67f, (short)0, 0, 0)]
        [TestCase(uint.MaxValue, ushort.MaxValue, -327.67f, 0f, -327.67f, (short)3599, int.MaxValue, int.MaxValue)]
        [TestCase(1u, ushort.MaxValue, -327.67f, 327.67f, 0f, (short)0, int.MaxValue, 0)]
        [TestCase(uint.MaxValue, (ushort)0, 0f, -327.67f, 327.67f, (short)3599, 0, int.MaxValue)]
        public void test_mob_lifecycle_entered_round_trip_at_edge_values_returns_input(
            uint entityId, ushort mobTypeId, float x, float y, float z, short facingAngle, int currentHP, int maxHP)
        {
            // Arrange
            var body = new byte[MobEnteredZone.BodySize];
            var position = new Vector3(x, y, z);

            // Act
            MobEnteredZoneCodec.WriteBody(body, entityId, mobTypeId, position, facingAngle, currentHP, maxHP);
            bool read = MobEnteredZoneCodec.TryReadBody(body, out uint id, out ushort type, out Vector3 pos,
                out short facing, out int hp, out int maxHp);

            // Assert
            Assert.IsTrue(read);
            Assert.AreEqual(entityId, id);
            Assert.AreEqual(mobTypeId, type);
            Assert.AreEqual(x, pos.x, POSITION_TOLERANCE);
            Assert.AreEqual(y, pos.y, POSITION_TOLERANCE);
            Assert.AreEqual(z, pos.z, POSITION_TOLERANCE);
            Assert.AreEqual(facingAngle, facing);
            Assert.AreEqual(currentHP, hp);
            Assert.AreEqual(maxHP, maxHp);
        }

        [Test]
        public void test_mob_lifecycle_entered_bytes_are_little_endian_in_field_order()
        {
            // Arrange
            var body = new byte[MobEnteredZone.BodySize];

            // Act
            MobEnteredZoneCodec.WriteBody(body, ENTITY, 0x0A0B, new Vector3(0.01f, 0.02f, 0.03f), 0x0102, 0x11223344,
                0x55667788);

            // Assert
            CollectionAssert.AreEqual(new byte[]
            {
                0x04, 0x03, 0x02, 0x01, // entityId
                0x0B, 0x0A,             // mobTypeId
                0x01, 0x00, 0x02, 0x00, 0x03, 0x00, // posX, posY, posZ (x100)
                0x02, 0x01,             // facingAngle
                0x44, 0x33, 0x22, 0x11, // currentHP
                0x88, 0x77, 0x66, 0x55, // maxHP
            }, body);
        }

        [Test]
        public void test_mob_lifecycle_entered_position_over_range_is_clamped_with_one_warning()
        {
            // Arrange
            var body = new byte[MobEnteredZone.BodySize];
            LogAssert.Expect(LogType.Warning, new Regex(@"\[WireFixedPointCodec\] EncodePosition"));

            // Act
            MobEnteredZoneCodec.WriteBody(body, ENTITY, MOB_TYPE, new Vector3(400f, 0f, -400f), FACING, CURRENT_HP,
                MAX_HP);

            // Assert
            Assert.AreEqual(32767, BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(6, 2)));
            Assert.AreEqual(-32767, BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(10, 2)));
            Assert.IsTrue(MobEnteredZoneCodec.TryReadBody(body, out _, out _, out Vector3 decoded, out _, out _, out _));
            Assert.AreEqual(327.67f, decoded.x, POSITION_TOLERANCE);
            Assert.AreEqual(-327.67f, decoded.z, POSITION_TOLERANCE);
            LogAssert.NoUnexpectedReceived();
        }

        [TestCase(-5, 3)]
        [TestCase(int.MinValue, int.MinValue)]
        [TestCase(500, 100)]
        public void test_mob_lifecycle_entered_hp_values_pass_through_unvalidated(int currentHP, int maxHP)
        {
            // Arrange: quick spec R1 makes only length, id and facing malformed; HP is the server's value as sent.
            var body = new byte[MobEnteredZone.BodySize];
            MobEnteredZoneCodec.WriteBody(body, ENTITY, MOB_TYPE, Position, FACING, currentHP, maxHP);

            // Act
            bool read = MobEnteredZoneCodec.TryReadBody(body, out _, out _, out _, out _, out int hp, out int maxHp);

            // Assert
            Assert.IsTrue(read);
            Assert.AreEqual(currentHP, hp);
            Assert.AreEqual(maxHP, maxHp);
        }

        [Test]
        public void test_mob_lifecycle_entered_short_destination_throws()
        {
            // Arrange
            var body = new byte[MobEnteredZone.BodySize - 1];

            // Act / Assert
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                MobEnteredZoneCodec.WriteBody(body, ENTITY, MOB_TYPE, Position, FACING, CURRENT_HP, MAX_HP));
        }

        // ---- AC-2: MobLeftZone round trip ----

        [TestCase(1u)]
        [TestCase(ENTITY)]
        [TestCase(uint.MaxValue)]
        public void test_mob_lifecycle_left_round_trip_returns_input_and_body_size(uint entityId)
        {
            // Arrange
            var body = new byte[MobLeftZone.BodySize];

            // Act
            int written = MobLeftZoneCodec.WriteBody(body, entityId);
            bool read = MobLeftZoneCodec.TryReadBody(body, out uint id);

            // Assert
            Assert.AreEqual(4, written);
            Assert.IsTrue(read);
            Assert.AreEqual(entityId, id);
        }

        [Test]
        public void test_mob_lifecycle_left_bytes_are_little_endian()
        {
            // Arrange
            var body = new byte[MobLeftZone.BodySize];

            // Act
            MobLeftZoneCodec.WriteBody(body, ENTITY);

            // Assert
            CollectionAssert.AreEqual(new byte[] { 0x04, 0x03, 0x02, 0x01 }, body);
        }

        [Test]
        public void test_mob_lifecycle_left_short_destination_throws()
        {
            // Arrange
            var body = new byte[MobLeftZone.BodySize - 1];

            // Act / Assert
            Assert.Throws<ArgumentOutOfRangeException>(() => MobLeftZoneCodec.WriteBody(body, ENTITY));
        }

        // ---- AC-3: malformed bodies rejected ----

        [TestCase(0)]
        [TestCase(21)]
        [TestCase(23)]
        public void test_mob_lifecycle_entered_wrong_length_is_rejected_with_zero_outputs(int length)
        {
            // Arrange
            var body = new byte[length];
            if (length >= 4)
            {
                body[0] = 1; // a non-zero id, so only the length can fail
            }

            // Act
            bool read = MobEnteredZoneCodec.TryReadBody(body, out uint id, out ushort type, out Vector3 pos,
                out short facing, out int hp, out int maxHp);

            // Assert
            Assert.IsFalse(read);
            AssertEnteredOutputsZero(id, type, pos, facing, hp, maxHp);
        }

        [Test]
        public void test_mob_lifecycle_entered_entity_id_zero_is_rejected_with_zero_outputs()
        {
            // Arrange
            var body = new byte[MobEnteredZone.BodySize];
            MobEnteredZoneCodec.WriteBody(body, 0u, MOB_TYPE, Position, FACING, CURRENT_HP, MAX_HP);

            // Act
            bool read = MobEnteredZoneCodec.TryReadBody(body, out uint id, out ushort type, out Vector3 pos,
                out short facing, out int hp, out int maxHp);

            // Assert
            Assert.IsFalse(read);
            AssertEnteredOutputsZero(id, type, pos, facing, hp, maxHp);
        }

        [TestCase((short)3600)]
        [TestCase((short)-1)]
        [TestCase(short.MinValue)]
        [TestCase(short.MaxValue)]
        public void test_mob_lifecycle_entered_facing_out_of_range_is_rejected_with_zero_outputs(short facingAngle)
        {
            // Arrange
            var body = new byte[MobEnteredZone.BodySize];
            MobEnteredZoneCodec.WriteBody(body, ENTITY, MOB_TYPE, Position, facingAngle, CURRENT_HP, MAX_HP);

            // Act
            bool read = MobEnteredZoneCodec.TryReadBody(body, out uint id, out ushort type, out Vector3 pos,
                out short facing, out int hp, out int maxHp);

            // Assert
            Assert.IsFalse(read);
            AssertEnteredOutputsZero(id, type, pos, facing, hp, maxHp);
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(5)]
        public void test_mob_lifecycle_left_wrong_length_is_rejected_with_zero_output(int length)
        {
            // Arrange
            var body = new byte[length];
            if (length >= 1)
            {
                body[0] = 1;
            }

            // Act
            bool read = MobLeftZoneCodec.TryReadBody(body, out uint id);

            // Assert
            Assert.IsFalse(read);
            Assert.AreEqual(0u, id);
        }

        [Test]
        public void test_mob_lifecycle_left_entity_id_zero_is_rejected()
        {
            // Arrange
            var body = new byte[MobLeftZone.BodySize];

            // Act
            bool read = MobLeftZoneCodec.TryReadBody(body, out uint id);

            // Assert
            Assert.IsFalse(read);
            Assert.AreEqual(0u, id);
        }

        // ---- AC-4 / AC-5: routing entries and id block ----

        [Test]
        public void test_mob_lifecycle_message_type_ids_are_the_assigned_values()
        {
            // Arrange / Act: constants only.

            // Assert
            Assert.AreEqual(0xE1B0, MobEnteredZone.MessageTypeId);
            Assert.AreEqual(0xE1B1, MobLeftZone.MessageTypeId);
            Assert.AreEqual(22, MobEnteredZone.BodySize);
            Assert.AreEqual(4, MobLeftZone.BodySize);
        }

        [TestCase((ushort)0xE1B0, nameof(MobEnteredZone))]
        [TestCase((ushort)0xE1B1, nameof(MobLeftZone))]
        public void test_mob_lifecycle_routing_is_priority_path_to_all_zone_clients_with_social_signals(
            ushort messageTypeId, string name)
        {
            // Act
            bool has = MessageRoutingRegistry.TryGetEntry(messageTypeId, out MessageRoutingEntry entry);

            // Assert
            Assert.IsTrue(has);
            Assert.AreEqual(name, entry.MessageName);
            Assert.AreEqual(NetworkChannel.ReliableOrdered, entry.Channel);
            Assert.AreEqual(MessageDeliveryContext.PriorityPath, entry.DeliveryContext);
            Assert.AreEqual(MessageDirection.ServerToAllZoneClients, entry.Direction);
            Assert.AreEqual(DesignPillar.SocialSignals, entry.Pillars);
        }

        [Test]
        public void test_mob_lifecycle_reserved_block_holds_only_the_two_assigned_messages()
        {
            // Guards the 0xE1B0-0xE1BF reservation (quick spec R7) against an unrelated message taking an id in it.
            // A story that adds the next mob lifecycle message there updates this test: move its start past the new id.

            // Arrange / Act / Assert: 0xE1B2-0xE1BF stay free for later mob lifecycle messages.
            for (int id = 0xE1B2; id <= 0xE1BF; id++)
            {
                Assert.IsFalse(MessageRoutingRegistry.TryGetEntry((ushort)id, out _), $"0x{id:X4} is reserved");
            }
        }

        // ---- AC-6: no allocation ----

        [Test]
        public void test_mob_lifecycle_codecs_encode_and_decode_allocate_nothing()
        {
            // Arrange
            var entered = new byte[MobEnteredZone.BodySize];
            var left = new byte[MobLeftZone.BodySize];
            MobEnteredZoneCodec.WriteBody(entered, ENTITY, MOB_TYPE, Position, FACING, CURRENT_HP, MAX_HP);
            MobLeftZoneCodec.WriteBody(left, ENTITY);

            // Act / Assert
            Assert.That(() =>
            {
                for (int i = 0; i < 1000; i++)
                {
                    MobEnteredZoneCodec.WriteBody(entered, ENTITY, MOB_TYPE, Position, FACING, CURRENT_HP, MAX_HP);
                    MobEnteredZoneCodec.TryReadBody(entered, out _, out _, out _, out _, out _, out _);
                    MobLeftZoneCodec.WriteBody(left, ENTITY);
                    MobLeftZoneCodec.TryReadBody(left, out _);
                }
            }, Is.Not.AllocatingGCMemory());
        }

        private static void AssertEnteredOutputsZero(uint id, ushort type, Vector3 pos, short facing, int hp, int maxHp)
        {
            Assert.AreEqual(0u, id);
            Assert.AreEqual(0, type);
            Assert.AreEqual(Vector3.zero, pos);
            Assert.AreEqual(0, facing);
            Assert.AreEqual(0, hp);
            Assert.AreEqual(0, maxHp);
        }
    }
}
