#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.Tests.EditMode.Navigation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.Currency
{
    /// <summary>
    /// Currency Story 008 (TR-currency-004): <c>GoldSyncEvent</c> reaches the owning client in its R-U batch after every
    /// successful gold mutation — the batch step's typed list (AC-1), the sink (AC-2 to AC-4) and the composed zone
    /// (AC-2, AC-3, AC-5).
    /// </summary>
    [TestFixture]
    internal sealed class Currency_GoldSyncOutbound_Tests
    {
        private const uint ZONE_RAW = 7u;
        private const uint CLIENT_OWNER = 11u;
        private const uint CLIENT_BYSTANDER = 12u;
        private const uint CHAR_OWNER = 501u;
        private const uint CHAR_BYSTANDER = 502u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const int MAX_PLAYERS = 4;
        private const int MAX_MOBS = 4;
        private const uint START_BALANCE = 500u;

        private readonly List<NavCompositionRig> _rigs = new List<NavCompositionRig>();

        [TearDown]
        public void TearDown()
        {
            foreach (NavCompositionRig rig in _rigs)
            {
                rig.Destroy();
            }

            _rigs.Clear();
        }

        // ---- fakes ----

        private sealed class FakeTicks : IServerTickSource
        {
            public uint ServerTickNumber => 1u;
        }

        private sealed class NullPoolListener : IZoneSlotPoolListener
        {
            public void OnOccupiedPlayerSlotsChanged(int occupied, uint serverTick) { }

            public void OnEntityIDCounterExhausted(uint serverTick) { }
        }

        private sealed class RecordingSeam : IClientMessageSendSeam
        {
            public readonly List<(uint ClientId, byte[] Data)> Sent = new List<(uint, byte[])>();

            public void Send(uint clientId, ReadOnlySpan<byte> message, NetworkChannel channel)
            {
                Sent.Add((clientId, message.ToArray()));
            }
        }

        private sealed class RecordingCollector : IGoldSyncEventCollector
        {
            public readonly List<(uint ClientId, GoldSyncEvent Event)> Events = new List<(uint, GoldSyncEvent)>();
            public bool Throw;

            public void EnqueueGoldSyncEvent(uint clientId, in GoldSyncEvent goldSyncEvent)
            {
                if (Throw)
                {
                    throw new InvalidOperationException("collector broke");
                }

                Events.Add((clientId, goldSyncEvent));
            }
        }

        // ---- helpers ----

        private static ZoneID Zone => new ZoneID(ZONE_RAW);

        private static ZoneSlotPool NewPool()
        {
            return new ZoneSlotPool(Zone, new FakeTicks(), new NullPoolListener(), MAX_PLAYERS, MAX_MOBS);
        }

        private static void AddPlayer(ZoneSlotPool pool, uint character, uint client)
        {
            Assert.IsTrue(pool.TryAllocatePlayer(pool.Zone, new CharacterID(character), new AccountID(character + ACCOUNT_OFFSET),
                client, out _, out _));
        }

        private static GoldSyncEvent Sync(uint character, uint balance, uint version)
        {
            return new GoldSyncEvent(new CharacterID(character), balance, version, GoldTransactionReason.MonsterDrop);
        }

        // Every GoldSyncEvent sub-message in the R-U batches sent to `client`, in order.
        private static List<GoldSyncEvent> GoldSyncsTo(IEnumerable<(uint ClientId, byte[] Data)> sent, uint client)
        {
            var result = new List<GoldSyncEvent>();
            foreach ((uint to, byte[] data) in sent)
            {
                if (to != client || !BatchHeaderCodec.TryRead(data, out ServerMessageEnvelope envelope, out ushort count)
                    || envelope.MessageTypeId != RUBatchWriter.TICK_BATCH_RU)
                {
                    continue;
                }

                int offset = BatchHeaderCodec.HeaderSize;
                for (int i = 0; i < count; i++)
                {
                    var span = new ReadOnlySpan<byte>(data, offset, data.Length - offset);
                    Assert.IsTrue(BatchSubMessageFraming.TryReadHeader(span, out ushort bodySize, out ushort type));
                    if (type == GoldSyncEvent.MessageTypeId)
                    {
                        Assert.IsTrue(BatchSubMessageCodec.TryReadGoldSyncEvent(span, out GoldSyncEvent gold, out _));
                        result.Add(gold);
                    }

                    offset += BatchSubMessageFraming.SubMessageHeaderSize + bodySize;
                }
            }

            return result;
        }

        private static List<(uint, byte[])> SentOf(NavCompositionRig rig)
        {
            var sent = new List<(uint, byte[])>();
            foreach ((uint to, byte[] data, NetworkChannel _) in rig.Net.Seam.Sent)
            {
                sent.Add((to, data));
            }

            return sent;
        }

        private NavCompositionRig StartedRig()
        {
            var rig = new NavCompositionRig();
            _rigs.Add(rig);
            rig.Start();
            Assert.IsTrue(rig.Comp.IsTickRunning, "startup must reach the tick");
            return rig;
        }

        // A player slot, a connected client and a registered balance; no entry completion (no movement spawn).
        private static void Admit(NavCompositionRig rig, uint character, uint client)
        {
            AddPlayer(rig.Comp.ZoneInstancing.Pool, character, client);
            rig.Net.ClientListener.AddClient(client);
            rig.Comp.ZoneCurrency.RegisterCharacter(new CharacterID(character), START_BALANCE);
        }

        // ---- AC-1: the batch step ----

        [Test]
        public void test_gold_sync_batch_step_writes_an_enqueued_event_into_the_clients_batch()
        {
            // Arrange
            var seam = new RecordingSeam();
            var outbox = new ClientMessageOutbox(seam);
            outbox.AddClient(CLIENT_OWNER);
            var step = new RUBatchOutboundStep(seam, outbox, MAX_PLAYERS);

            // Act
            step.EnqueueGoldSyncEvent(CLIENT_OWNER, Sync(CHAR_OWNER, 650u, 4u));
            step.Flush(3u);

            // Assert
            List<GoldSyncEvent> events = GoldSyncsTo(seam.Sent, CLIENT_OWNER);
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(new CharacterID(CHAR_OWNER), events[0].CharacterId);
            Assert.AreEqual(650u, events[0].NewBalance);
            Assert.AreEqual(4u, events[0].Version);
            Assert.AreEqual(GoldTransactionReason.MonsterDrop, events[0].Reason);
            Assert.AreEqual(BatchHeaderCodec.HeaderSize + GoldSyncEvent.BatchSize, seam.Sent[0].Data.Length, "one 17-byte sub-message");
        }

        [Test]
        public void test_gold_sync_batch_step_pending_list_is_cleared_by_the_flush()
        {
            // Arrange
            var seam = new RecordingSeam();
            var outbox = new ClientMessageOutbox(seam);
            outbox.AddClient(CLIENT_OWNER);
            var step = new RUBatchOutboundStep(seam, outbox, MAX_PLAYERS);
            step.EnqueueGoldSyncEvent(CLIENT_OWNER, Sync(CHAR_OWNER, 650u, 4u));
            step.Flush(3u);
            seam.Sent.Clear();

            // Act
            step.Flush(4u);

            // Assert
            Assert.AreEqual(0, seam.Sent.Count, "nothing pending on the next tick");
        }

        [Test]
        public void test_gold_sync_batch_step_unknown_client_gets_nothing_silently()
        {
            // Arrange
            var seam = new RecordingSeam();
            var step = new RUBatchOutboundStep(seam, new ClientMessageOutbox(seam), MAX_PLAYERS);

            // Act
            step.EnqueueGoldSyncEvent(CLIENT_OWNER, Sync(CHAR_OWNER, 650u, 4u));
            step.Flush(3u);

            // Assert
            Assert.AreEqual(0, seam.Sent.Count);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_gold_sync_batch_step_events_over_the_bound_are_dropped_with_one_warning()
        {
            // Arrange
            var seam = new RecordingSeam();
            var outbox = new ClientMessageOutbox(seam);
            outbox.AddClient(CLIENT_OWNER);
            var step = new RUBatchOutboundStep(seam, outbox, MAX_PLAYERS);
            LogAssert.Expect(LogType.Warning, new Regex(@"BatchFull: clientId=11 - type 0x0520 dropped \(gold sync table full\)"));

            // Act
            for (int i = 0; i <= RUBatchOutboundStep.RU_MAX_PENDING_MESSAGES + 1; i++)
            {
                step.EnqueueGoldSyncEvent(CLIENT_OWNER, Sync(CHAR_OWNER, 600u, (uint)i));
            }

            // Assert: exactly one warning for the two over the bound (no flush: the writer's own overflow is not under test)
            LogAssert.NoUnexpectedReceived();
        }

        // ---- AC-2 to AC-4: the sink ----

        [Test]
        public void test_gold_sync_outbound_queues_the_event_for_the_owners_client()
        {
            // Arrange
            ZoneSlotPool pool = NewPool();
            AddPlayer(pool, CHAR_OWNER, CLIENT_OWNER);
            AddPlayer(pool, CHAR_BYSTANDER, CLIENT_BYSTANDER);
            var collector = new RecordingCollector();
            var sink = new GoldSyncOutbound(pool, collector);

            // Act
            sink.OnGoldSync(new GoldSyncEventArgs(new CharacterID(CHAR_OWNER), 650u, 4u, GoldTransactionReason.ItemSell));

            // Assert
            Assert.AreEqual(1, collector.Events.Count);
            Assert.AreEqual(CLIENT_OWNER, collector.Events[0].ClientId, "only the owner's client");
            Assert.AreEqual(650u, collector.Events[0].Event.NewBalance);
            Assert.AreEqual(4u, collector.Events[0].Event.Version);
            Assert.AreEqual(GoldTransactionReason.ItemSell, collector.Events[0].Event.Reason);
        }

        [Test]
        public void test_gold_sync_outbound_character_not_in_the_zone_sends_nothing_and_logs_nothing()
        {
            // Arrange
            var collector = new RecordingCollector();
            var sink = new GoldSyncOutbound(NewPool(), collector);

            // Act
            sink.OnGoldSync(new GoldSyncEventArgs(new CharacterID(CHAR_OWNER), 650u, 4u, GoldTransactionReason.MonsterDrop));

            // Assert
            Assert.AreEqual(0, collector.Events.Count);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_gold_sync_outbound_every_mutation_is_sent_in_raise_order()
        {
            // Arrange
            ZoneSlotPool pool = NewPool();
            AddPlayer(pool, CHAR_OWNER, CLIENT_OWNER);
            var collector = new RecordingCollector();
            var gold = new CurrencySystem();
            gold.RegisterCharacter(new CharacterID(CHAR_OWNER), START_BALANCE);
            Assert.IsTrue(gold.TryGetState(new CharacterID(CHAR_OWNER), out _, out uint version));
            gold.OnGoldSync += new GoldSyncOutbound(pool, collector).OnGoldSync;

            // Act
            Assert.IsTrue(gold.AddGold(new CharacterID(CHAR_OWNER), 50u, GoldTransactionReason.MonsterDrop).Success);
            Assert.IsTrue(gold.TrySpendGold(new CharacterID(CHAR_OWNER), 30u, GoldTransactionReason.ItemPurchase).Success);

            // Assert
            Assert.AreEqual(2, collector.Events.Count, "no coalescing");
            Assert.AreEqual(version + 1u, collector.Events[0].Event.Version);
            Assert.AreEqual(START_BALANCE + 50u, collector.Events[0].Event.NewBalance);
            Assert.AreEqual(version + 2u, collector.Events[1].Event.Version);
            Assert.AreEqual(START_BALANCE + 20u, collector.Events[1].Event.NewBalance, "absolute, not a delta");
            Assert.AreEqual(GoldTransactionReason.ItemPurchase, collector.Events[1].Event.Reason);
        }

        [Test]
        public void test_gold_sync_outbound_restore_sends_nothing()
        {
            // Arrange
            ZoneSlotPool pool = NewPool();
            AddPlayer(pool, CHAR_OWNER, CLIENT_OWNER);
            var collector = new RecordingCollector();
            var gold = new CurrencySystem();
            gold.OnGoldSync += new GoldSyncOutbound(pool, collector).OnGoldSync;

            // Act
            gold.RestoreCharacter(new CharacterID(CHAR_OWNER), 900u, 12u);

            // Assert
            Assert.AreEqual(0, collector.Events.Count);
        }

        [Test]
        public void test_gold_sync_outbound_a_throwing_collector_is_logged_not_thrown()
        {
            // Arrange
            ZoneSlotPool pool = NewPool();
            AddPlayer(pool, CHAR_OWNER, CLIENT_OWNER);
            var sink = new GoldSyncOutbound(pool, new RecordingCollector { Throw = true });
            LogAssert.Expect(LogType.Error, new Regex(@"\[GoldSyncOutbound\] GoldSyncNotQueued: charId=.*version=4"));

            // Act / Assert
            Assert.DoesNotThrow(() =>
                sink.OnGoldSync(new GoldSyncEventArgs(new CharacterID(CHAR_OWNER), 650u, 4u, GoldTransactionReason.MonsterDrop)));
        }

        [Test]
        public void test_gold_sync_outbound_rejects_null_arguments()
        {
            Assert.Throws<ArgumentNullException>(() => new GoldSyncOutbound(null, new RecordingCollector()));
            Assert.Throws<ArgumentNullException>(() => new GoldSyncOutbound(NewPool(), null));
        }

        // ---- AC-2, AC-3, AC-5: the composed zone ----

        [Test]
        public void test_gold_sync_composition_mutation_reaches_only_the_owners_next_batch()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            Admit(rig, CHAR_OWNER, CLIENT_OWNER);
            Admit(rig, CHAR_BYSTANDER, CLIENT_BYSTANDER);
            Assert.IsTrue(rig.Comp.ZoneCurrency.TryGetState(new CharacterID(CHAR_OWNER), out _, out uint version));
            rig.Net.Seam.Sent.Clear();

            // Act
            Assert.IsTrue(rig.Comp.ZoneCurrency.AddGold(new CharacterID(CHAR_OWNER), 50u, GoldTransactionReason.MonsterDrop).Success);
            rig.Net.FireTick();

            // Assert
            List<GoldSyncEvent> owner = GoldSyncsTo(SentOf(rig), CLIENT_OWNER);
            Assert.AreEqual(1, owner.Count);
            Assert.AreEqual(new CharacterID(CHAR_OWNER), owner[0].CharacterId);
            Assert.AreEqual(START_BALANCE + 50u, owner[0].NewBalance);
            Assert.AreEqual(version + 1u, owner[0].Version);
            Assert.AreEqual(GoldTransactionReason.MonsterDrop, owner[0].Reason);
            Assert.AreEqual(0, GoldSyncsTo(SentOf(rig), CLIENT_BYSTANDER).Count, "the bystander gets none");
        }

        [Test]
        public void test_gold_sync_composition_registration_and_restore_send_nothing()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            rig.Net.Seam.Sent.Clear();

            // Act
            Admit(rig, CHAR_OWNER, CLIENT_OWNER);
            rig.Comp.ZoneCurrency.RestoreCharacter(new CharacterID(CHAR_OWNER), 900u, 12u);
            rig.Net.FireTick();

            // Assert
            Assert.AreEqual(0, GoldSyncsTo(SentOf(rig), CLIENT_OWNER).Count);
            Assert.IsNotNull(rig.Comp.GoldSyncOutbound);
        }

        // ---- code review (2026-11-25): wire order, writer eviction, composed AC-4 / AC-5, no connected client ----

        private const byte CLASS_ZERO = 0;

        // The sub-message types of every R-U batch sent to `client`, in order.
        private static List<ushort> SubMessageTypesTo(IEnumerable<(uint ClientId, byte[] Data)> sent, uint client)
        {
            var types = new List<ushort>();
            foreach ((uint to, byte[] data) in sent)
            {
                if (to != client || !BatchHeaderCodec.TryRead(data, out ServerMessageEnvelope envelope, out ushort count)
                    || envelope.MessageTypeId != RUBatchWriter.TICK_BATCH_RU)
                {
                    continue;
                }

                int offset = BatchHeaderCodec.HeaderSize;
                for (int i = 0; i < count; i++)
                {
                    Assert.IsTrue(BatchSubMessageFraming.TryReadHeader(new ReadOnlySpan<byte>(data, offset, data.Length - offset),
                        out ushort bodySize, out ushort type));
                    types.Add(type);
                    offset += BatchSubMessageFraming.SubMessageHeaderSize + bodySize;
                }
            }

            return types;
        }

        private static RUBatchOutboundStep NewStep(RecordingSeam seam)
        {
            var outbox = new ClientMessageOutbox(seam);
            outbox.AddClient(CLIENT_OWNER);
            return new RUBatchOutboundStep(seam, outbox, MAX_PLAYERS);
        }

        private static int GoldThatFits => (RUBatchWriter.MAX_MESSAGE_BODY_BYTES - BatchHeaderCodec.HeaderSize) / GoldSyncEvent.BatchSize;

        [Test]
        public void test_gold_sync_batch_step_writes_gold_in_the_wire_protocol_priority_position()
        {
            // Arrange: queued in reverse priority order
            var seam = new RecordingSeam();
            RUBatchOutboundStep step = NewStep(seam);
            step.Enqueue(CLIENT_OWNER, RUBatchCategory.HitCheckResult, HitCheckResult.MessageTypeId, new byte[HitCheckResult.BodySize]);
            step.EnqueueGoldSyncEvent(CLIENT_OWNER, Sync(CHAR_OWNER, 650u, 4u));
            step.Enqueue(CLIENT_OWNER, RUBatchCategory.SkillCastResult, SkillCastResult.MessageTypeId, new byte[SkillCastResult.BodySize]);
            step.EnqueueDamageEvent(CLIENT_OWNER, new DamageEvent(new EntityID(1u), new EntityID(2u), 5, false, default));

            // Act
            step.Flush(3u);

            // Assert: damage, SkillCastResult, GoldSyncEvent, HitCheckResult (networking-wire-protocol.md batch order)
            CollectionAssert.AreEqual(
                new[] { DamageEvent.MessageTypeId, SkillCastResult.MessageTypeId, GoldSyncEvent.MessageTypeId, HitCheckResult.MessageTypeId },
                SubMessageTypesTo(seam.Sent, CLIENT_OWNER));
        }

        [Test]
        public void test_gold_sync_batch_step_as_many_as_fit_are_all_written_in_order()
        {
            // Arrange
            var seam = new RecordingSeam();
            RUBatchOutboundStep step = NewStep(seam);
            for (int i = 0; i < GoldThatFits; i++)
            {
                step.EnqueueGoldSyncEvent(CLIENT_OWNER, Sync(CHAR_OWNER, 600u, (uint)i));
            }

            // Act
            step.Flush(3u);

            // Assert
            List<GoldSyncEvent> events = GoldSyncsTo(seam.Sent, CLIENT_OWNER);
            Assert.AreEqual(29, GoldThatFits, "(512 - 12) / 17");
            Assert.AreEqual(GoldThatFits, events.Count);
            for (int i = 0; i < events.Count; i++)
            {
                Assert.AreEqual((uint)i, events[i].Version, "call order kept");
            }
        }

        [Test]
        public void test_gold_sync_batch_step_more_gold_than_one_batch_holds_evicts_the_gold_category()
        {
            // Arrange: one more than fits; eviction is atomic per category
            var seam = new RecordingSeam();
            RUBatchOutboundStep step = NewStep(seam);
            for (int i = 0; i <= GoldThatFits; i++)
            {
                step.EnqueueGoldSyncEvent(CLIENT_OWNER, Sync(CHAR_OWNER, 600u, (uint)i));
            }

            LogAssert.Expect(LogType.Warning, new Regex(@"\[RUBatchWriter\] BatchOverflow: clientId=11"));

            // Act
            step.Flush(3u);

            // Assert
            Assert.AreEqual(0, GoldSyncsTo(seam.Sent, CLIENT_OWNER).Count, "the whole category is evicted (MCR-4 deferred, D5)");
        }

        [Test]
        public void test_gold_sync_composition_two_mutations_in_one_tick_give_two_events_in_order()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            Admit(rig, CHAR_OWNER, CLIENT_OWNER);
            var charId = new CharacterID(CHAR_OWNER);
            Assert.IsTrue(rig.Comp.ZoneCurrency.TryGetState(charId, out _, out uint version));
            rig.Net.Seam.Sent.Clear();

            // Act
            Assert.IsTrue(rig.Comp.ZoneCurrency.AddGold(charId, 50u, GoldTransactionReason.MonsterDrop).Success);
            Assert.IsTrue(rig.Comp.ZoneCurrency.TrySpendGold(charId, 30u, GoldTransactionReason.ItemPurchase).Success);
            rig.Net.FireTick();

            // Assert
            List<GoldSyncEvent> events = GoldSyncsTo(SentOf(rig), CLIENT_OWNER);
            Assert.AreEqual(2, events.Count);
            Assert.AreEqual(version + 1u, events[0].Version);
            Assert.AreEqual(START_BALANCE + 50u, events[0].NewBalance);
            Assert.AreEqual(version + 2u, events[1].Version);
            Assert.AreEqual(START_BALANCE + 20u, events[1].NewBalance);
            Assert.AreEqual(GoldTransactionReason.ItemPurchase, events[1].Reason);
        }

        [Test]
        public void test_gold_sync_composition_loaded_record_applied_sends_no_gold_sync()
        {
            // Arrange
            var rig = new NavCompositionRig();
            _rigs.Add(rig);
            var registry = new IronGrind.LevelingSystem.ClassRegistry();
            registry.RegisterClass(CLASS_ZERO, new IronGrind.LevelingSystem.ClassDefinition(0, 0, 0, 0, 0));
            rig.Comp.ClassRegistryOverride = registry;
            rig.Start();
            Assert.IsTrue(rig.Comp.IsTickRunning);
            ZoneSlotPool pool = rig.Comp.ZoneInstancing.Pool;
            Assert.IsTrue(pool.TryAllocatePlayer(pool.Zone, new CharacterID(CHAR_OWNER), new AccountID(CHAR_OWNER + ACCOUNT_OFFSET),
                CLIENT_OWNER, out _, out EntityID entity));
            rig.Net.ClientListener.AddClient(CLIENT_OWNER);
            CharacterRecord record = CharacterStubDefaults.CreateRecord(new AccountID(CHAR_OWNER + ACCOUNT_OFFSET),
                new CharacterID(CHAR_OWNER), CLASS_ZERO);
            rig.Net.Seam.Sent.Clear();

            // Act
            Assert.AreEqual(CharacterLoadCode.Success, rig.Comp.PersistenceService.ApplyLoadedRecord(entity, record));
            rig.Net.FireTick();

            // Assert
            Assert.IsTrue(rig.Comp.ZoneCurrency.TryGetState(new CharacterID(CHAR_OWNER), out _, out _), "gold restored");
            Assert.AreEqual(0, GoldSyncsTo(SentOf(rig), CLIENT_OWNER).Count, "the handshake carries the gold seed, not GoldSyncEvent");
        }

        [Test]
        public void test_gold_sync_composition_player_without_a_connected_client_gets_nothing_silently()
        {
            // Arrange: a slot whose client the outbox does not know (a ghost's case)
            NavCompositionRig rig = StartedRig();
            AddPlayer(rig.Comp.ZoneInstancing.Pool, CHAR_OWNER, CLIENT_OWNER);
            rig.Comp.ZoneCurrency.RegisterCharacter(new CharacterID(CHAR_OWNER), START_BALANCE);
            rig.Net.Seam.Sent.Clear();
            int problems = 0;
            Application.LogCallback count = (condition, stack, type) =>
            {
                if (type != LogType.Log)
                {
                    problems++;
                }
            };

            // Act
            Application.logMessageReceived += count;
            try
            {
                Assert.IsTrue(rig.Comp.ZoneCurrency.AddGold(new CharacterID(CHAR_OWNER), 50u, GoldTransactionReason.MonsterDrop).Success);
                rig.Net.FireTick();
            }
            finally
            {
                Application.logMessageReceived -= count;
            }

            // Assert (startup info lines are not counted: only warnings and errors from the mutation and its tick)
            Assert.AreEqual(0, GoldSyncsTo(SentOf(rig), CLIENT_OWNER).Count);
            Assert.AreEqual(0, problems, "no warning or error");
        }
    }
}
#endif
