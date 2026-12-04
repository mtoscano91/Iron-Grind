using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterStats;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneServer;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// EditMode tests for Client State Mirror Story 002: the <see cref="SelfResourceUpdate"/> codec and routing entry,
    /// the <see cref="SelfResourceStreamStep"/> send rule (with fakes), and the R-U batch write / drop order.
    /// </summary>
    [TestFixture]
    internal sealed class SelfResourceUpdate_Tests
    {
        private const uint CLIENT_A = 11u;
        private const uint CLIENT_B = 12u;
        private const uint ENTITY_A_RAW = 101u;
        private const uint ENTITY_B_RAW = 102u;
        private const int HP = 100;
        private const int MP = 50;
        private const int CAST_COST = 10;
        private const int IDLE_TICKS = 10;
        private const int ZONE_CAPACITY = 8;
        private const uint REFRESH_TICKS = 5u;
        private const uint START_TICK = 1000u;
        private const ushort TYPE_FILLER = 0x0903;
        private const ushort TYPE_POSITION = 0x0904;

        private sealed class FakeStats : IZoneEntityStatReader
        {
            private struct Stat { public float Hp; public float Mp; public int MaxHp; public int MaxMp; }

            private readonly Dictionary<EntityID, Stat> _stats = new Dictionary<EntityID, Stat>();

            public void Set(EntityID entity, float hp, int maxHp, float mp, int maxMp)
                => _stats[entity] = new Stat { Hp = hp, Mp = mp, MaxHp = maxHp, MaxMp = maxMp };

            // A removed entity makes every read throw (KeyNotFoundException).
            public void Remove(EntityID entity) => _stats.Remove(entity);

            public float GetCurrentHP(EntityID entityId) => _stats[entityId].Hp;

            public float GetCurrentMP(EntityID entityId) => _stats[entityId].Mp;

            public int GetEffectiveStat(EntityID entityId, StatID statId)
                => statId == StatID.MaxHP ? _stats[entityId].MaxHp : statId == StatID.MaxMP ? _stats[entityId].MaxMp : 0;
        }

        private sealed class FakeRecipients : ISelfResourceRecipientSource
        {
            private readonly List<SelfResourceRecipient> _players = new List<SelfResourceRecipient>();

            public void Enter(EntityID entity, uint client) => _players.Add(new SelfResourceRecipient(entity, client));

            public void Leave(EntityID entity) => _players.RemoveAll(p => p.Entity == entity);

            public int CopyRecipients(Span<SelfResourceRecipient> destination)
            {
                int count = Math.Min(destination.Length, _players.Count);
                for (int i = 0; i < count; i++)
                {
                    destination[i] = _players[i];
                }

                return count;
            }
        }

        private sealed class ThrowingRecipients : ISelfResourceRecipientSource
        {
            public int CopyRecipients(Span<SelfResourceRecipient> destination) => throw new InvalidOperationException("source down");
        }

        private sealed class Sent
        {
            public uint Client;
            public RUBatchCategory Category;
            public ushort Type;
            public SelfResourceUpdate Update;
        }

        private sealed class RecordingCollector : IRUBatchCollector
        {
            public readonly List<Sent> Messages = new List<Sent>();

            public void Enqueue(uint clientId, RUBatchCategory category, ushort messageTypeId, ReadOnlySpan<byte> body)
            {
                byte[] framed = new byte[SelfResourceUpdate.BatchSize];
                BatchSubMessageFraming.WriteHeader(framed, (ushort)body.Length, messageTypeId);
                body.CopyTo(framed.AsSpan(BatchSubMessageFraming.SubMessageHeaderSize));
                BatchSubMessageCodec.TryReadSelfResourceUpdate(framed, out SelfResourceUpdate update, out _);
                Messages.Add(new Sent { Client = clientId, Category = category, Type = messageTypeId, Update = update });
            }

            public void EnqueueDamageEvent(uint clientId, in DamageEvent damageEvent)
            {
            }
        }

        private FakeStats _stats;
        private FakeRecipients _players;
        private RecordingCollector _collector;
        private SelfResourceStreamStep _step;
        private uint _tick;
        private EntityID _a;
        private EntityID _b;

        [SetUp]
        public void SetUp()
        {
            _stats = new FakeStats();
            _players = new FakeRecipients();
            _collector = new RecordingCollector();
            _step = new SelfResourceStreamStep(_stats, _players, _collector, ZONE_CAPACITY);
            _tick = START_TICK;
            _a = new EntityID(ENTITY_A_RAW);
            _b = new EntityID(ENTITY_B_RAW);
            _stats.Set(_a, HP, HP, MP, MP);
            _stats.Set(_b, HP, HP, MP, MP);
        }

        private void RunTick()
        {
            _step.Run(_tick++, 0.05f);
        }

        // ------------------------------------------------------------------ codec and routing

        [TestCase(0, 0, 0, 0)]
        [TestCase(500, 600, 40, 100)]
        [TestCase(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue)]
        public void test_self_resource_update_codec_round_trips_all_four_fields(int hp, int maxHp, int mp, int maxMp)
        {
            var update = new SelfResourceUpdate(hp, maxHp, mp, maxMp);
            var buffer = new byte[SelfResourceUpdate.BatchSize];

            int written = BatchSubMessageCodec.WriteSelfResourceUpdate(buffer, in update);
            bool ok = BatchSubMessageCodec.TryReadSelfResourceUpdate(buffer, out SelfResourceUpdate decoded, out int bytesRead);

            Assert.That(written, Is.EqualTo(SelfResourceUpdate.BatchSize));
            Assert.That(ok, Is.True);
            Assert.That(bytesRead, Is.EqualTo(SelfResourceUpdate.BatchSize));
            Assert.That(decoded.CurrentHP, Is.EqualTo(hp));
            Assert.That(decoded.MaxHP, Is.EqualTo(maxHp));
            Assert.That(decoded.CurrentMP, Is.EqualTo(mp));
            Assert.That(decoded.MaxMP, Is.EqualTo(maxMp));
            Assert.That(decoded, Is.EqualTo(update));
        }

        [Test]
        public void test_self_resource_update_body_reader_round_trips_the_body()
        {
            var update = new SelfResourceUpdate(11, 22, 33, 44);
            var body = new byte[SelfResourceUpdate.BodySize];
            BatchSubMessageCodec.WriteSelfResourceUpdateBody(body, in update);

            bool ok = BatchSubMessageCodec.TryReadSelfResourceUpdateBody(body, out SelfResourceUpdate decoded);

            Assert.That(ok, Is.True);
            Assert.That(decoded, Is.EqualTo(update));
        }

        [Test]
        public void test_self_resource_update_body_reader_short_body_returns_false()
        {
            bool ok = BatchSubMessageCodec.TryReadSelfResourceUpdateBody(new byte[SelfResourceUpdate.BodySize - 1], out SelfResourceUpdate decoded);

            Assert.That(ok, Is.False);
            Assert.That(decoded, Is.EqualTo(default(SelfResourceUpdate)));
        }

        [Test]
        public void test_cycle_timer_broadcast_body_reader_round_trips_the_body()
        {
            var message = new CycleTimerBroadcast(new EntityID(0x0102u), 0x1234);
            var framed = new byte[CycleTimerBroadcast.BatchSize];
            BatchSubMessageCodec.WriteCycleTimerBroadcast(framed, in message);

            bool ok = BatchSubMessageCodec.TryReadCycleTimerBroadcastBody(framed.AsSpan(BatchSubMessageFraming.SubMessageHeaderSize), out CycleTimerBroadcast decoded);

            Assert.That(ok, Is.True);
            Assert.That(decoded, Is.EqualTo(message));
        }

        [Test]
        public void test_cycle_timer_broadcast_body_reader_short_body_returns_false()
        {
            bool ok = BatchSubMessageCodec.TryReadCycleTimerBroadcastBody(new byte[CycleTimerBroadcast.BodySize - 1], out CycleTimerBroadcast decoded);

            Assert.That(ok, Is.False);
            Assert.That(decoded, Is.EqualTo(default(CycleTimerBroadcast)));
        }

        [Test]
        public void test_self_resource_update_sizes_are_16_body_and_20_batch()
        {
            Assert.That(SelfResourceUpdate.BodySize, Is.EqualTo(16));
            Assert.That(SelfResourceUpdate.BatchSize, Is.EqualTo(20));
            Assert.That(SelfResourceUpdate.MessageTypeId, Is.EqualTo((ushort)0x030B));
        }

        [Test]
        public void test_self_resource_update_short_body_fails_try_read()
        {
            var update = new SelfResourceUpdate(1, 2, 3, 4);
            var buffer = new byte[SelfResourceUpdate.BatchSize];
            BatchSubMessageCodec.WriteSelfResourceUpdate(buffer, in update);

            bool ok = BatchSubMessageCodec.TryReadSelfResourceUpdate(
                new ReadOnlySpan<byte>(buffer, 0, SelfResourceUpdate.BatchSize - 1), out SelfResourceUpdate decoded, out int bytesRead);

            Assert.That(ok, Is.False);
            Assert.That(bytesRead, Is.EqualTo(0));
            Assert.That(decoded, Is.EqualTo(default(SelfResourceUpdate)));
        }

        [Test]
        public void test_self_resource_update_routing_entry_is_owning_client_reliable_unordered_batch_without_mcr3()
        {
            bool found = MessageRoutingRegistry.TryGetEntry(SelfResourceUpdate.MessageTypeId, out MessageRoutingEntry entry);

            Assert.That(found, Is.True);
            Assert.That(entry.MessageName, Is.EqualTo(nameof(SelfResourceUpdate)));
            Assert.That(entry.Channel, Is.EqualTo(NetworkChannel.ReliableUnordered));
            Assert.That(entry.Direction, Is.EqualTo(MessageDirection.ServerToOwningClient));
            Assert.That(entry.DeliveryContext, Is.EqualTo(MessageDeliveryContext.ReliableUnorderedBatch));
            Assert.That(entry.Pillars, Is.EqualTo(DesignPillar.RhythmMastery));
            Assert.That(entry.IsMcr3Exception, Is.False);
            Assert.That((int)RUBatchCategory.SelfResourceUpdate, Is.EqualTo(11));
        }

        // ------------------------------------------------------------------ stream step

        [Test]
        public void test_self_resource_stream_cast_cost_sends_exactly_one_message_with_mp_40_from_50()
        {
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _collector.Messages.Clear();

            _stats.Set(_a, HP, HP, MP - CAST_COST, MP);
            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Client, Is.EqualTo(CLIENT_A));
            Assert.That(_collector.Messages[0].Category, Is.EqualTo(RUBatchCategory.SelfResourceUpdate));
            Assert.That(_collector.Messages[0].Type, Is.EqualTo(SelfResourceUpdate.MessageTypeId));
            Assert.That(_collector.Messages[0].Update.CurrentMP, Is.EqualTo(40));
            Assert.That(_collector.Messages[0].Update.MaxMP, Is.EqualTo(MP));
        }

        [Test]
        public void test_self_resource_stream_two_changes_in_one_tick_send_one_message_with_the_final_values()
        {
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _collector.Messages.Clear();

            _stats.Set(_a, 70f, HP, 45f, MP);
            _stats.Set(_a, 60.9f, HP, 40.5f, MP);
            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Update.CurrentHP, Is.EqualTo(60));
            Assert.That(_collector.Messages[0].Update.CurrentMP, Is.EqualTo(40));
        }

        [Test]
        public void test_self_resource_stream_zone_entry_sends_exactly_one_message_with_current_values()
        {
            _stats.Set(_a, 80f, HP, 30f, MP);
            _players.Enter(_a, CLIENT_A);

            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Client, Is.EqualTo(CLIENT_A));
            Assert.That(_collector.Messages[0].Update, Is.EqualTo(new SelfResourceUpdate(80, HP, 30, MP)));
        }

        [Test]
        public void test_self_resource_stream_idle_ticks_send_nothing_after_the_entry_message()
        {
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _collector.Messages.Clear();

            for (int i = 0; i < IDLE_TICKS; i++)
            {
                RunTick();
            }

            Assert.That(_collector.Messages.Count, Is.EqualTo(0));
        }

        [Test]
        public void test_self_resource_stream_max_change_alone_sends()
        {
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _collector.Messages.Clear();

            _stats.Set(_a, HP, HP + 20, MP, MP + 5);
            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Update.MaxHP, Is.EqualTo(HP + 20));
            Assert.That(_collector.Messages[0].Update.MaxMP, Is.EqualTo(MP + 5));
        }

        [Test]
        public void test_self_resource_stream_leave_then_re_enter_resends_current_values()
        {
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _players.Leave(_a);
            RunTick();
            Assert.That(_step.RecordCount, Is.EqualTo(0), "the record is forgotten at the end of the run that did not see the player");
            _collector.Messages.Clear();

            _players.Enter(_a, CLIENT_A);
            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Update, Is.EqualTo(new SelfResourceUpdate(HP, HP, MP, MP)));
        }

        [Test]
        public void test_self_resource_stream_two_players_each_get_only_their_own_values()
        {
            _stats.Set(_a, HP, HP, MP, MP);
            _stats.Set(_b, 55f, HP, 20f, MP);
            _players.Enter(_a, CLIENT_A);
            _players.Enter(_b, CLIENT_B);
            RunTick();
            _collector.Messages.Clear();

            _stats.Set(_a, HP, HP, MP - CAST_COST, MP);
            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Client, Is.EqualTo(CLIENT_A));
            Assert.That(_collector.Messages[0].Update.CurrentMP, Is.EqualTo(MP - CAST_COST));
        }

        [Test]
        public void test_self_resource_stream_entry_of_two_players_sends_each_their_own_values()
        {
            _stats.Set(_b, 55f, HP, 20f, MP);
            _players.Enter(_a, CLIENT_A);
            _players.Enter(_b, CLIENT_B);

            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(2));
            Sent toA = _collector.Messages.Find(m => m.Client == CLIENT_A);
            Sent toB = _collector.Messages.Find(m => m.Client == CLIENT_B);
            Assert.That(toA.Update.CurrentMP, Is.EqualTo(MP));
            Assert.That(toB.Update.CurrentMP, Is.EqualTo(20));
            Assert.That(toB.Update.CurrentHP, Is.EqualTo(55));
        }

        [Test]
        public void test_self_resource_stream_throwing_stat_read_logs_one_error_and_other_players_still_send()
        {
            var unknown = new EntityID(999u);
            _players.Enter(unknown, CLIENT_B);
            _players.Enter(_a, CLIENT_A);
            LogAssert.Expect(LogType.Error, new Regex(@"\[SelfResourceStream\] stat or recipient read threw"));

            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Client, Is.EqualTo(CLIENT_A));
        }

        [Test]
        public void test_self_resource_stream_after_a_throwing_read_the_next_good_read_resends()
        {
            // Arrange: entry sent, then one tick where A's read throws (the record is not stamped and is swept).
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _stats.Remove(_a);
            LogAssert.Expect(LogType.Error, new Regex(@"\[SelfResourceStream\] stat or recipient read threw"));
            RunTick();
            Assert.That(_step.RecordCount, Is.EqualTo(0), "a player whose read threw is not remembered");
            _collector.Messages.Clear();

            // Act: the read works again with the same values.
            _stats.Set(_a, HP, HP, MP, MP);
            RunTick();

            // Assert
            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Update, Is.EqualTo(new SelfResourceUpdate(HP, HP, MP, MP)));
        }

        [Test]
        public void test_self_resource_stream_throwing_recipient_source_logs_one_error_per_run_and_sends_nothing()
        {
            var step = new SelfResourceStreamStep(_stats, new ThrowingRecipients(), _collector, ZONE_CAPACITY);
            LogAssert.Expect(LogType.Error, new Regex(@"\[SelfResourceStream\] stat or recipient read threw.*source down"));
            LogAssert.Expect(LogType.Error, new Regex(@"\[SelfResourceStream\] stat or recipient read threw.*source down"));

            Assert.DoesNotThrow(() => step.Run(_tick++, 0.05f));
            Assert.DoesNotThrow(() => step.Run(_tick++, 0.05f));

            Assert.That(_collector.Messages.Count, Is.EqualTo(0));
            Assert.That(step.RecordCount, Is.EqualTo(0));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void test_self_resource_stream_a_single_field_change_sends_exactly_one_message(int field)
        {
            // Arrange
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _collector.Messages.Clear();
            float hp = field == 0 ? HP - 1 : HP;
            int maxHp = field == 1 ? HP + 1 : HP;
            float mp = field == 2 ? MP - 1 : MP;
            int maxMp = field == 3 ? MP + 1 : MP;

            // Act
            _stats.Set(_a, hp, maxHp, mp, maxMp);
            RunTick();

            // Assert
            Assert.That(_collector.Messages.Count, Is.EqualTo(1), "field " + field);
            Assert.That(_collector.Messages[0].Update, Is.EqualTo(new SelfResourceUpdate((int)hp, maxHp, (int)mp, maxMp)));
        }

        [Test]
        public void test_self_resource_stream_sub_integer_change_that_floors_equal_sends_nothing()
        {
            _stats.Set(_a, 80.9f, HP, 30.7f, MP);
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _collector.Messages.Clear();

            _stats.Set(_a, 80.1f, HP, 30.2f, MP);
            RunTick();

            Assert.That(_collector.Messages.Count, Is.EqualTo(0));
        }

        [Test]
        public void test_self_resource_stream_same_player_on_a_new_connection_resends_unchanged_values()
        {
            // Arrange: A sent on CLIENT_A; then (between two runs) A is on CLIENT_B with the same values — a reconnect
            // whose rebind and new ack both land between two ticks, so the record is never swept.
            _players.Enter(_a, CLIENT_A);
            RunTick();
            _collector.Messages.Clear();
            _players.Leave(_a);
            _players.Enter(_a, CLIENT_B);

            // Act
            RunTick();

            // Assert
            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Client, Is.EqualTo(CLIENT_B));
            Assert.That(_collector.Messages[0].Update, Is.EqualTo(new SelfResourceUpdate(HP, HP, MP, MP)));
        }

        [Test]
        public void test_self_resource_stream_leave_of_the_first_of_two_players_keeps_the_other_record_intact()
        {
            // Arrange: A and B sent; A leaves, so B's record is moved into A's freed slot (swap-remove).
            _players.Enter(_a, CLIENT_A);
            _players.Enter(_b, CLIENT_B);
            RunTick();
            _players.Leave(_a);
            RunTick();
            Assert.That(_step.RecordCount, Is.EqualTo(1));
            _collector.Messages.Clear();

            // Act + Assert: B idle sends nothing, B changed sends once with the new values.
            RunTick();
            Assert.That(_collector.Messages.Count, Is.EqualTo(0), "B's moved record still matches its values");
            _stats.Set(_b, HP, HP, MP - CAST_COST, MP);
            RunTick();
            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Client, Is.EqualTo(CLIENT_B));
            Assert.That(_collector.Messages[0].Update.CurrentMP, Is.EqualTo(MP - CAST_COST));

            // A re-entering sends afresh.
            _collector.Messages.Clear();
            _players.Enter(_a, CLIENT_A);
            RunTick();
            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
            Assert.That(_collector.Messages[0].Client, Is.EqualTo(CLIENT_A));
        }

        [Test]
        public void test_self_resource_stream_unchanged_values_are_resent_every_refresh_interval()
        {
            // Arrange: a short interval so the test stays small; the production value is SELF_RESOURCE_REFRESH_TICKS.
            var step = new SelfResourceStreamStep(_stats, _players, _collector, ZONE_CAPACITY, (int)REFRESH_TICKS);
            _players.Enter(_a, CLIENT_A);
            step.Run(_tick, 0.05f);
            _collector.Messages.Clear();

            // Act + Assert: nothing for REFRESH_TICKS - 1 ticks, one message on the interval, then quiet again.
            for (uint i = 1; i < REFRESH_TICKS; i++)
            {
                step.Run(_tick + i, 0.05f);
            }

            Assert.That(_collector.Messages.Count, Is.EqualTo(0), "no refresh before the interval");
            step.Run(_tick + REFRESH_TICKS, 0.05f);
            Assert.That(_collector.Messages.Count, Is.EqualTo(1), "one refresh on the interval");
            Assert.That(_collector.Messages[0].Update, Is.EqualTo(new SelfResourceUpdate(HP, HP, MP, MP)));
            step.Run(_tick + REFRESH_TICKS + 1, 0.05f);
            Assert.That(_collector.Messages.Count, Is.EqualTo(1), "the refresh restarts the interval");
        }

        [Test]
        public void test_self_resource_stream_a_change_restarts_the_refresh_interval()
        {
            var step = new SelfResourceStreamStep(_stats, _players, _collector, ZONE_CAPACITY, (int)REFRESH_TICKS);
            _players.Enter(_a, CLIENT_A);
            step.Run(_tick, 0.05f);
            _stats.Set(_a, HP, HP, MP - CAST_COST, MP);
            step.Run(_tick + 2, 0.05f);
            _collector.Messages.Clear();

            step.Run(_tick + REFRESH_TICKS, 0.05f);
            Assert.That(_collector.Messages.Count, Is.EqualTo(0), "the interval counts from the change at tick + 2");
            step.Run(_tick + 2 + REFRESH_TICKS, 0.05f);
            Assert.That(_collector.Messages.Count, Is.EqualTo(1));
        }

        [Test]
        public void test_self_resource_stream_default_refresh_is_five_seconds_of_ticks()
        {
            Assert.That(SelfResourceStreamStep.SELF_RESOURCE_REFRESH_TICKS, Is.EqualTo(5 * ServerTickLoop.TICK_RATE_HZ));
            Assert.That(_step.RefreshTicks, Is.EqualTo(SelfResourceStreamStep.SELF_RESOURCE_REFRESH_TICKS));
        }

        [Test]
        public void test_self_resource_stream_refresh_below_one_throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SelfResourceStreamStep(_stats, _players, _collector, ZONE_CAPACITY, 0));
        }

        [TestCase(float.NaN, 0)]
        [TestCase(-5f, 0)]
        [TestCase(0f, 0)]
        [TestCase(7.9f, 7)]
        [TestCase(float.PositiveInfinity, int.MaxValue)]
        [TestCase(3e9f, int.MaxValue)]
        public void test_resource_wire_value_floors_and_clamps_to_zero_and_int_max(float value, int expected)
        {
            Assert.That(ResourceWireValue.ToWire(value), Is.EqualTo(expected));
        }

        // ------------------------------------------------------------------ batch writer order

        private static ushort[] ReadTypeIds(byte[] buffer, int written)
        {
            Assert.That(BatchHeaderCodec.TryRead(buffer, out _, out ushort count), Is.True);
            var ids = new ushort[count];
            int offset = BatchHeaderCodec.HeaderSize;
            for (int i = 0; i < count; i++)
            {
                Assert.That(BatchSubMessageFraming.TryReadHeader(new ReadOnlySpan<byte>(buffer, offset, written - offset),
                    out ushort bodySize, out ushort type), Is.True);
                ids[i] = type;
                offset += BatchSubMessageFraming.SubMessageHeaderSize + bodySize;
            }

            Assert.That(offset, Is.EqualTo(written));
            return ids;
        }

        [Test]
        public void test_self_resource_batch_writer_writes_it_right_after_party_member_health_update()
        {
            var pending = new List<PendingSubMessage>
            {
                new PendingSubMessage(RUBatchCategory.ConnectionQualityUpdate, TYPE_FILLER, new byte[8]),
                new PendingSubMessage(RUBatchCategory.SelfPositionUpdate, TYPE_POSITION, new byte[8]),
                new PendingSubMessage(RUBatchCategory.SelfResourceUpdate, SelfResourceUpdate.MessageTypeId, new byte[SelfResourceUpdate.BodySize]),
                new PendingSubMessage(RUBatchCategory.PartyMemberHealthUpdate, PartyMemberHealthUpdate.MessageTypeId, new byte[PartyMemberHealthUpdate.BodySize]),
                new PendingSubMessage(RUBatchCategory.EntityHealthUpdate, EntityHealthUpdate.MessageTypeId, new byte[20]),
            };
            var buffer = new byte[ClientBufferSet.BufferSize];

            int written = RUBatchWriter.Write(buffer, 1u, 1u, Array.Empty<DamageEvent>(), Array.Empty<GoldSyncEvent>(), pending, 1u);

            CollectionAssert.AreEqual(
                new[]
                {
                    EntityHealthUpdate.MessageTypeId, PartyMemberHealthUpdate.MessageTypeId, SelfResourceUpdate.MessageTypeId,
                    TYPE_POSITION, TYPE_FILLER
                },
                ReadTypeIds(buffer, written));
        }

        // Header 12 + EntityHealth 24 + SelfResource 20 + Party 24 + filler (4 + payload); the filler is the last category dropped.
        [TestCase(440, false, TestName = "test_self_resource_overflow_evicts_entity_health_first_and_keeps_self_resource_and_party")]
        [TestCase(460, true, TestName = "test_self_resource_overflow_evicts_self_resource_after_entity_health_and_keeps_party")]
        public void test_self_resource_overflow_drop_order(int fillerBytes, bool selfResourceEvicted)
        {
            var pending = new List<PendingSubMessage>
            {
                new PendingSubMessage(RUBatchCategory.EntityHealthUpdate, EntityHealthUpdate.MessageTypeId, new byte[20]),
                new PendingSubMessage(RUBatchCategory.PartyMemberHealthUpdate, PartyMemberHealthUpdate.MessageTypeId, new byte[PartyMemberHealthUpdate.BodySize]),
                new PendingSubMessage(RUBatchCategory.SelfResourceUpdate, SelfResourceUpdate.MessageTypeId, new byte[SelfResourceUpdate.BodySize]),
                new PendingSubMessage(RUBatchCategory.ConnectionQualityUpdate, TYPE_FILLER, new byte[fillerBytes]),
            };
            var buffer = new byte[ClientBufferSet.BufferSize];
            LogAssert.Expect(LogType.Warning, new Regex(@"\[RUBatchWriter\] BatchOverflow"));

            int written = RUBatchWriter.Write(buffer, 1u, 1u, Array.Empty<DamageEvent>(), Array.Empty<GoldSyncEvent>(), pending, 1u);

            Assert.That(written, Is.LessThanOrEqualTo(RUBatchWriter.MAX_MESSAGE_BODY_BYTES));
            ushort[] expected = selfResourceEvicted
                ? new[] { PartyMemberHealthUpdate.MessageTypeId, TYPE_FILLER }
                : new[] { PartyMemberHealthUpdate.MessageTypeId, SelfResourceUpdate.MessageTypeId, TYPE_FILLER };
            CollectionAssert.AreEqual(expected, ReadTypeIds(buffer, written));
        }
    }
}
