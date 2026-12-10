using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.DeathAndRespawn;
using IronGrind.LootTableSystem;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.PartySystem;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.SkillSystem;
using IronGrind.StatusEffects;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using ZoneStats = IronGrind.CharacterStats.CharacterStats;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>
    /// Entity Display Story 004: <see cref="EntityHealthSelfPositionStep"/> with fakes — the RFR-2 EntityHealthUpdate set
    /// (self-slot, non-party live target), the SelfPositionUpdate send / death suppression / respawn resume, the CR-NET-7.2
    /// clamp, and the steady-state allocation.
    /// </summary>
    [TestFixture]
    internal sealed class EntityHealthSelfPositionProducer_Tests
    {
        private const uint CLIENT_A = 11u;
        private const uint CLIENT_B = 12u;
        private const uint TICK = 500u;
        private const int ZONE_CAPACITY = 8;
        private const int STEADY_TICKS = 100;
        private const float DELTA = 0.05f;
        private static readonly EntityID A = new EntityID(101u);
        private static readonly EntityID B = new EntityID(102u);
        private static readonly EntityID C = new EntityID(103u);
        private static readonly EntityID M = new EntityID(5001u);
        private static readonly EntityID M2 = new EntityID(5002u);

        internal sealed class FakeStats : IZoneEntityStatReader
        {
            private readonly Dictionary<EntityID, float> _hp = new Dictionary<EntityID, float>();
            private readonly Dictionary<EntityID, int> _maxHp = new Dictionary<EntityID, int>();

            public void Set(EntityID entity, float hp, int maxHp)
            {
                _hp[entity] = hp;
                _maxHp[entity] = maxHp;
            }

            public float GetCurrentHP(EntityID entityId) => _hp[entityId];

            public float GetCurrentMP(EntityID entityId) => 0f;

            public int GetEffectiveStat(EntityID entityId, StatID statId) => statId == StatID.MaxHP ? _maxHp[entityId] : 0;
        }

        internal sealed class FakeRecipients : ISelfResourceRecipientSource
        {
            private readonly List<SelfResourceRecipient> _players = new List<SelfResourceRecipient>();

            public bool Throw;

            public void Enter(EntityID entity, uint client) => _players.Add(new SelfResourceRecipient(entity, client));

            public void Clear() => _players.Clear();

            public int CopyRecipients(Span<SelfResourceRecipient> destination)
            {
                if (Throw)
                {
                    throw new InvalidOperationException("recipients down");
                }

                int count = Math.Min(destination.Length, _players.Count);
                for (int i = 0; i < count; i++)
                {
                    destination[i] = _players[i];
                }

                return count;
            }
        }

        private sealed class FakeParty : IEntityPartyMembership
        {
            private readonly List<KeyValuePair<EntityID, EntityID>> _pairs = new List<KeyValuePair<EntityID, EntityID>>();

            public void Join(EntityID a, EntityID b) => _pairs.Add(new KeyValuePair<EntityID, EntityID>(a, b));

            public bool AreInSameRealParty(EntityID a, EntityID b)
            {
                for (int i = 0; i < _pairs.Count; i++)
                {
                    if ((_pairs[i].Key == a && _pairs[i].Value == b) || (_pairs[i].Key == b && _pairs[i].Value == a))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private sealed class FakePositions : IZonePlayerPositionReader
        {
            private readonly Dictionary<EntityID, Vector3> _positions = new Dictionary<EntityID, Vector3>();

            public void Set(EntityID id, Vector3 position) => _positions[id] = position;

            public bool TryGetPosition(EntityID id, out Vector3 position) => _positions.TryGetValue(id, out position);
        }

        private sealed class FakeDeath : IPlayerDeathStateReader
        {
            private readonly List<EntityID> _dead = new List<EntityID>();

            public bool Throw;

            public void SetDead(EntityID id, bool dead)
            {
                _dead.Remove(id);
                if (dead)
                {
                    _dead.Add(id);
                }
            }

            public bool IsDead(EntityID id) => Throw ? throw new InvalidOperationException("death reader down") : _dead.Contains(id);

            public bool TryGetRespawnTick(EntityID id, out long respawnTick)
            {
                respawnTick = 0L;
                return _dead.Contains(id);
            }
        }

        private struct Sent
        {
            public uint Client;
            public RUBatchCategory Category;
            public ushort Type;
            public byte[] Body;
        }

        private sealed class RecordingCollector : IRUBatchCollector
        {
            public readonly List<Sent> Messages = new List<Sent>();

            public void Enqueue(uint clientId, RUBatchCategory category, ushort messageTypeId, ReadOnlySpan<byte> body)
                => Messages.Add(new Sent { Client = clientId, Category = category, Type = messageTypeId, Body = body.ToArray() });

            public void EnqueueDamageEvent(uint clientId, in DamageEvent damageEvent)
            {
            }
        }

        private sealed class CountingSeam : IClientMessageSendSeam
        {
            public int Sends;
            public int Bytes;

            public void Send(uint clientId, ReadOnlySpan<byte> message, NetworkChannel channel)
            {
                Sends++;
                Bytes += message.Length;
            }
        }

        private FakeStats _stats;
        private FakeRecipients _recipients;
        private TargetSlotTracker _targets;
        private List<EntityID> _players;
        private List<EntityID> _mobs;
        private ZoneEntityIdView _live;
        private FakeParty _party;
        private FakePositions _positions;
        private FakeDeath _death;
        private RecordingCollector _collector;
        private EntityHealthSelfPositionStep _step;
        private uint _tick;

        [SetUp]
        public void SetUp()
        {
            _stats = new FakeStats();
            _recipients = new FakeRecipients();
            _targets = new TargetSlotTracker();
            _players = new List<EntityID> { A, B, C };
            _mobs = new List<EntityID> { M, M2 };
            _live = new ZoneEntityIdView(_players, _mobs);
            _party = new FakeParty();
            _positions = new FakePositions();
            _death = new FakeDeath();
            _collector = new RecordingCollector();
            _step = NewStep(_collector);
            _tick = TICK;

            _stats.Set(A, 90.6f, 100);
            _stats.Set(B, 70f, 120);
            _stats.Set(C, 50f, 80);
            _stats.Set(M, 42.7f, 60);
            _stats.Set(M2, 10f, 30);
            _positions.Set(A, new Vector3(1.25f, 0f, -3.5f));
            _positions.Set(B, new Vector3(2f, 0f, 2f));
            _positions.Set(C, Vector3.zero);
            _recipients.Enter(A, CLIENT_A);
            _recipients.Enter(B, CLIENT_B);
            _party.Join(A, C);
        }

        private EntityHealthSelfPositionStep NewStep(IRUBatchCollector collector) =>
            new EntityHealthSelfPositionStep(_stats, _recipients, _targets, _live, _party, _positions, _death, collector,
                ZONE_CAPACITY);

        private void RunTick()
        {
            _collector.Messages.Clear();
            _step.Run(_tick++, DELTA);
        }

        private void Target(uint client, EntityID own, EntityID target) =>
            _targets.ProcessSetTarget(client, own, target, _live);

        private List<EntityHealthUpdate> HealthTo(uint client)
        {
            var result = new List<EntityHealthUpdate>();
            foreach (Sent sent in _collector.Messages)
            {
                if (sent.Client != client || sent.Type != EntityHealthUpdate.MessageTypeId)
                {
                    continue;
                }

                Assert.That(sent.Category, Is.EqualTo(RUBatchCategory.EntityHealthUpdate));
                var framed = new byte[EntityHealthUpdate.BatchSize];
                BatchSubMessageFraming.WriteHeader(framed, (ushort)sent.Body.Length, sent.Type);
                sent.Body.CopyTo(framed, BatchSubMessageFraming.SubMessageHeaderSize);
                Assert.IsTrue(BatchSubMessageCodec.TryReadEntityHealthUpdate(framed, out EntityHealthUpdate update, out _));
                result.Add(update);
            }

            return result;
        }

        private List<SelfPositionUpdate> PositionsTo(uint client)
        {
            var result = new List<SelfPositionUpdate>();
            foreach (Sent sent in _collector.Messages)
            {
                if (sent.Client != client || sent.Type != SelfPositionUpdate.MessageTypeId)
                {
                    continue;
                }

                Assert.That(sent.Category, Is.EqualTo(RUBatchCategory.SelfPositionUpdate));
                Assert.IsTrue(BatchSubMessageCodec.TryReadSelfPositionUpdateBody(sent.Body, out SelfPositionUpdate update));
                result.Add(update);
            }

            return result;
        }

        private static List<uint> Ids(List<EntityHealthUpdate> updates)
        {
            var ids = new List<uint>();
            foreach (EntityHealthUpdate update in updates)
            {
                ids.Add(update.EntityId.RawValue);
            }

            return ids;
        }

        // ------------------------------------------------------------------ AC-1 / AC-2: relevance set

        [Test]
        public void test_entityHealth_producer_a_targeting_mob_gets_self_and_mob_and_b_gets_only_self()
        {
            // Arrange
            Target(CLIENT_A, A, M);

            // Act
            RunTick();

            // Assert
            List<EntityHealthUpdate> toA = HealthTo(CLIENT_A);
            CollectionAssert.AreEqual(new[] { A.RawValue, M.RawValue }, Ids(toA));
            Assert.That(toA[0], Is.EqualTo(new EntityHealthUpdate(A, 90, 100)), "self HP floored (ResourceWireValue)");
            Assert.That(toA[1], Is.EqualTo(new EntityHealthUpdate(M, 42, 60)), "mob HP floored");
            CollectionAssert.AreEqual(new[] { B.RawValue }, Ids(HealthTo(CLIENT_B)));
        }

        [Test]
        public void test_entityHealth_producer_no_target_sends_only_the_self_slot()
        {
            RunTick();

            CollectionAssert.AreEqual(new[] { A.RawValue }, Ids(HealthTo(CLIENT_A)));
        }

        [Test]
        public void test_entityHealth_producer_party_member_target_sends_no_target_slot()
        {
            // Arrange: A and C share a real party.
            Target(CLIENT_A, A, C);
            Assert.That(_targets.GetTarget(CLIENT_A), Is.EqualTo(C));

            // Act
            RunTick();

            // Assert
            CollectionAssert.AreEqual(new[] { A.RawValue }, Ids(HealthTo(CLIENT_A)), "separation invariant");
        }

        [Test]
        public void test_entityHealth_producer_self_target_is_refused_and_sends_one_self_entry()
        {
            // Arrange: the tracker refuses a self-target (RFR-5), so the slot stays empty.
            Target(CLIENT_A, A, A);

            // Act
            RunTick();

            // Assert
            CollectionAssert.AreEqual(new[] { A.RawValue }, Ids(HealthTo(CLIENT_A)), "no duplicate self entry");
        }

        [Test]
        public void test_entityHealth_producer_non_party_player_target_sends_that_players_hp()
        {
            Target(CLIENT_A, A, B);

            RunTick();

            List<EntityHealthUpdate> toA = HealthTo(CLIENT_A);
            CollectionAssert.AreEqual(new[] { A.RawValue, B.RawValue }, Ids(toA));
            Assert.That(toA[1], Is.EqualTo(new EntityHealthUpdate(B, 70, 120)));
        }

        [Test]
        public void test_entityHealth_producer_sends_no_party_member_health_update()
        {
            Target(CLIENT_A, A, C);

            RunTick();

            foreach (Sent sent in _collector.Messages)
            {
                Assert.That(sent.Category, Is.Not.EqualTo(RUBatchCategory.PartyMemberHealthUpdate));
                Assert.That(sent.Type, Is.Not.EqualTo(PartyMemberHealthUpdate.MessageTypeId));
            }
        }

        // ------------------------------------------------------------------ AC-3: target change and removal

        [Test]
        public void test_entityHealth_producer_target_change_takes_effect_the_same_tick()
        {
            // Arrange
            Target(CLIENT_A, A, M);
            RunTick();

            // Act: A switches to M2 within tick T
            Target(CLIENT_A, A, M2);
            RunTick();

            // Assert
            CollectionAssert.AreEqual(new[] { A.RawValue, M2.RawValue }, Ids(HealthTo(CLIENT_A)));
        }

        [Test]
        public void test_entityHealth_producer_removed_target_is_skipped_and_the_slot_is_kept()
        {
            // Arrange
            Target(CLIENT_A, A, M);
            RunTick();
            CollectionAssert.Contains(Ids(HealthTo(CLIENT_A)), M.RawValue);

            // Act: M dies and is removed from the zone's live mob list
            _mobs.Remove(M);
            RunTick();
            List<uint> afterRemoval = Ids(HealthTo(CLIENT_A));
            RunTick();
            List<uint> nextTick = Ids(HealthTo(CLIENT_A));

            // Assert
            CollectionAssert.AreEqual(new[] { A.RawValue }, afterRemoval, "no M from its removal tick on");
            CollectionAssert.AreEqual(new[] { A.RawValue }, nextTick);
            Assert.That(_targets.GetTarget(CLIENT_A), Is.EqualTo(M), "the tracker slot is not cleared (story 007 clears the client)");
        }

        // ------------------------------------------------------------------ AC-4: self position

        [Test]
        public void test_selfPosition_producer_sends_own_id_and_fixed_point_position_to_each_client_once()
        {
            RunTick();

            List<SelfPositionUpdate> toA = PositionsTo(CLIENT_A);
            List<SelfPositionUpdate> toB = PositionsTo(CLIENT_B);
            Assert.That(toA.Count, Is.EqualTo(1));
            Assert.That(toA[0], Is.EqualTo(new SelfPositionUpdate(A, 125, 0, -350)));
            Assert.That(toB.Count, Is.EqualTo(1));
            Assert.That(toB[0].EntityId, Is.EqualTo(B), "each client gets only its own position");
        }

        [Test]
        public void test_selfPosition_producer_dead_player_gets_none_and_resumes_the_tick_after_respawn()
        {
            // Arrange: A dies
            _death.SetDead(A, true);

            // Act / Assert: dead (or respawning) → no SelfPositionUpdate, the self HP slot still goes out
            RunTick();
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(0), "Dead");
            CollectionAssert.AreEqual(new[] { A.RawValue }, Ids(HealthTo(CLIENT_A)));
            Assert.That(PositionsTo(CLIENT_B).Count, Is.EqualTo(1), "B unaffected");
            RunTick();
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(0), "still Dead / Respawning");

            // Tick T: the respawn clears the death state (RespawnConfirmed queued this tick) → still none
            _death.SetDead(A, false);
            _positions.Set(A, new Vector3(10f, 0f, 20f));
            RunTick();
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(0), "tick of RespawnConfirmed");

            // Tick T+1: resumes with the respawn coordinates
            RunTick();
            List<SelfPositionUpdate> resumed = PositionsTo(CLIENT_A);
            Assert.That(resumed.Count, Is.EqualTo(1), "T+1");
            Assert.That(resumed[0], Is.EqualTo(new SelfPositionUpdate(A, 1000, 0, 2000)));
        }

        [Test]
        public void test_selfPosition_producer_out_of_range_axis_is_clamped_and_logged()
        {
            // Arrange
            _positions.Set(A, new Vector3(400f, 0f, -400f));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[EntityHealthSelfPosition\] SelfPositionEncodeOverflow"));

            // Act
            RunTick();

            // Assert
            Assert.That(PositionsTo(CLIENT_A)[0], Is.EqualTo(new SelfPositionUpdate(A, 32767, 0, -32767)));
        }

        [Test]
        public void test_selfPosition_producer_player_without_movement_position_gets_none()
        {
            _recipients.Enter(C, 13u);
            var positions = new FakePositions();
            positions.Set(A, Vector3.zero);
            var step = new EntityHealthSelfPositionStep(_stats, _recipients, _targets, _live, _party, positions, _death,
                _collector, ZONE_CAPACITY);

            step.Run(TICK, DELTA);

            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(1));
            Assert.That(PositionsTo(CLIENT_B).Count, Is.EqualTo(0));
            Assert.That(HealthTo(CLIENT_B).Count, Is.EqualTo(1), "HP still sent");
        }

        // ------------------------------------------------------------------ AC-6: allocation

        [Test]
        public void test_entityHealth_producer_steady_state_allocates_nothing_over_100_ticks_through_the_real_ru_batch()
        {
            // Arrange: 2 clients known to the outbox, the real R-U batch step as collector; A targets a mob; warm up once.
            var seam = new CountingSeam();
            var outbox = new ClientMessageOutbox(seam);
            outbox.AddClient(CLIENT_A);
            outbox.AddClient(CLIENT_B);
            var ruBatch = new RUBatchOutboundStep(seam, outbox, ZONE_CAPACITY);
            EntityHealthSelfPositionStep step = NewStep(ruBatch);
            Target(CLIENT_A, A, M);
            step.Run(TICK, DELTA);
            ruBatch.Flush(TICK);
            int warmUpBytes = seam.Bytes;

            // Act / Assert
            Assert.That(() =>
            {
                for (uint t = 1; t <= STEADY_TICKS; t++)
                {
                    step.Run(TICK + t, DELTA);
                    ruBatch.Flush(TICK + t);
                }
            }, Is.Not.AllocatingGCMemory());
            Assert.That(seam.Sends, Is.EqualTo((STEADY_TICKS + 1) * 2), "one batch per client per tick");
            int perTick = 2 * BatchHeaderCodec.HeaderSize + 3 * EntityHealthUpdate.BatchSize + 2 * SelfPositionUpdate.BatchSize;
            Assert.That(warmUpBytes, Is.EqualTo(perTick), "A: 2 HP + position, B: 1 HP + position");
            Assert.That(seam.Bytes, Is.EqualTo((STEADY_TICKS + 1) * perTick));
        }

        // ------------------------------------------------------------------ robustness

        [Test]
        public void test_entityHealth_producer_failing_read_logs_once_and_other_clients_still_get_theirs()
        {
            // Arrange: B's stats are missing → its reads throw
            var stats = new FakeStats();
            stats.Set(A, 90f, 100);
            var step = new EntityHealthSelfPositionStep(stats, _recipients, _targets, _live, _party, _positions, _death,
                _collector, ZONE_CAPACITY);
            LogAssert.Expect(LogType.Error, new Regex(@"\[EntityHealthSelfPosition\] read or enqueue threw"));

            // Act
            step.Run(TICK, DELTA);

            // Assert
            Assert.That(HealthTo(CLIENT_A).Count, Is.EqualTo(1));
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(1));
            Assert.That(HealthTo(CLIENT_B).Count, Is.EqualTo(0));
        }

        [Test]
        public void test_selfPosition_producer_target_read_throwing_while_dead_does_not_resume_early()
        {
            // Arrange: A dead, targeting a listed entity whose stats are missing (its read throws)
            var stats = new FakeStats();
            stats.Set(A, 0f, 100);
            stats.Set(B, 70f, 120);
            var step = new EntityHealthSelfPositionStep(stats, _recipients, _targets, _live, _party, _positions, _death,
                _collector, ZONE_CAPACITY);
            Target(CLIENT_A, A, M);
            _death.SetDead(A, true);
            LogAssert.Expect(LogType.Error, new Regex(@"\[EntityHealthSelfPosition\] read or enqueue threw"));

            // Act 1: last dead tick, the target read throws
            _collector.Messages.Clear();
            step.Run(TICK, DELTA);

            // Assert 1: the self slot still went out
            CollectionAssert.AreEqual(new[] { A.RawValue }, Ids(HealthTo(CLIENT_A)), "a bad target does not suppress the self HP");

            // Act 2: respawn tick (death state cleared) — the death was recorded before the throwing read
            _death.SetDead(A, false);
            _collector.Messages.Clear();
            step.Run(TICK + 1u, DELTA);
            int onRespawnTick = PositionsTo(CLIENT_A).Count;
            _collector.Messages.Clear();
            step.Run(TICK + 2u, DELTA);

            // Assert 2
            Assert.That(onRespawnTick, Is.EqualTo(0), "no early resume on the respawn tick");
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(1), "resumes at T+1");
        }

        [Test]
        public void test_entityHealth_producer_bad_target_does_not_suppress_self_hp_or_position_of_a_live_player()
        {
            // Arrange: A alive, its target's stat read throws
            var stats = new FakeStats();
            stats.Set(A, 90f, 100);
            stats.Set(B, 70f, 120);
            var step = new EntityHealthSelfPositionStep(stats, _recipients, _targets, _live, _party, _positions, _death,
                _collector, ZONE_CAPACITY);
            Target(CLIENT_A, A, M);
            LogAssert.Expect(LogType.Error, new Regex(@"read or enqueue threw for .*KeyNotFoundException"));

            // Act
            step.Run(TICK, DELTA);

            // Assert
            CollectionAssert.AreEqual(new[] { A.RawValue }, Ids(HealthTo(CLIENT_A)));
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(1));
            Assert.That(PositionsTo(CLIENT_B).Count, Is.EqualTo(1));
        }

        [Test]
        public void test_selfPosition_producer_throwing_death_reader_counts_as_dead_and_logs()
        {
            // Arrange
            _death.Throw = true;
            LogAssert.Expect(LogType.Error, new Regex(@"read or enqueue threw for .*death reader down"));

            // Act
            RunTick();

            // Assert: HP still sent, no position for anyone
            Assert.That(HealthTo(CLIENT_A).Count, Is.EqualTo(1));
            Assert.That(HealthTo(CLIENT_B).Count, Is.EqualTo(1));
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(0));
            Assert.That(PositionsTo(CLIENT_B).Count, Is.EqualTo(0));
        }

        [Test]
        public void test_selfPosition_producer_failed_recipient_read_keeps_the_previous_dead_list()
        {
            // Arrange: A dead in run 1
            _death.SetDead(A, true);
            RunTick();
            _death.SetDead(A, false);
            _recipients.Throw = true;
            LogAssert.Expect(LogType.Error, new Regex(@"read or enqueue threw for .*recipients down"));

            // Act: run 2 fails, run 3 is A's first run seen alive, run 4 the next
            RunTick();
            _recipients.Throw = false;
            RunTick();
            int firstAliveRun = PositionsTo(CLIENT_A).Count;
            RunTick();

            // Assert
            Assert.That(firstAliveRun, Is.EqualTo(0), "the failed run did not erase A's death");
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(1));
        }

        [Test]
        public void test_entityHealth_producer_more_recipients_than_capacity_serves_the_first_only()
        {
            var step = new EntityHealthSelfPositionStep(_stats, _recipients, _targets, _live, _party, _positions, _death,
                _collector, zoneCapacity: 1);

            step.Run(TICK, DELTA);

            CollectionAssert.AreEqual(new[] { A.RawValue }, Ids(HealthTo(CLIENT_A)));
            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(1));
            Assert.That(HealthTo(CLIENT_B).Count, Is.EqualTo(0));
            Assert.That(PositionsTo(CLIENT_B).Count, Is.EqualTo(0));
        }

        [Test]
        public void test_entityHealth_producer_dead_but_still_listed_mob_target_sends_zero_hp()
        {
            _stats.Set(M, 0f, 60);
            Target(CLIENT_A, A, M);

            RunTick();

            CollectionAssert.AreEqual(new[] { new EntityHealthUpdate(A, 90, 100), new EntityHealthUpdate(M, 0, 60) },
                HealthTo(CLIENT_A));
        }

        [Test]
        public void test_entityHealth_producer_negative_max_hp_and_nan_hp_are_floored_to_zero()
        {
            _stats.Set(A, float.NaN, -5);
            _stats.Set(B, -12.5f, 120);

            RunTick();

            Assert.That(HealthTo(CLIENT_A)[0], Is.EqualTo(new EntityHealthUpdate(A, 0, 0)));
            Assert.That(HealthTo(CLIENT_B)[0], Is.EqualTo(new EntityHealthUpdate(B, 0, 120)));
        }

        [Test]
        public void test_entityHealth_producer_reconnected_client_id_has_an_empty_target_slot()
        {
            // Arrange: A targeted M on its old connection, then reconnects as a new client id
            Target(CLIENT_A, A, M);
            const uint reconnected = 21u;
            _recipients.Clear();
            _recipients.Enter(A, reconnected);

            // Act
            RunTick();

            // Assert
            CollectionAssert.AreEqual(new[] { A.RawValue }, Ids(HealthTo(reconnected)), "no target on the new connection");
            Assert.That(HealthTo(CLIENT_A).Count, Is.EqualTo(0), "nothing to the old connection");
        }

        [Test]
        public void test_selfPosition_producer_y_axis_and_exact_limits_encode_without_a_warning()
        {
            _positions.Set(A, new Vector3(327.67f, -327.67f, 0f));

            RunTick();

            Assert.That(PositionsTo(CLIENT_A)[0], Is.EqualTo(new SelfPositionUpdate(A, 32767, -32767, 0)));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_selfPosition_producer_clamp_warning_logs_once_until_a_tick_without_one()
        {
            // Arrange: both clients out of range (A on Y), for two ticks
            _positions.Set(A, new Vector3(0f, 500f, 0f));
            _positions.Set(B, new Vector3(-500f, 0f, 0f));
            LogAssert.Expect(LogType.Warning, new Regex("SelfPositionEncodeOverflow"));

            // Act 1
            RunTick();
            SelfPositionUpdate clampedA = PositionsTo(CLIENT_A)[0];
            RunTick();

            // Assert 1: one warning over two ticks and two clients
            LogAssert.NoUnexpectedReceived();
            Assert.That(clampedA, Is.EqualTo(new SelfPositionUpdate(A, 0, 32767, 0)));

            // Act 2: a clean tick, then out of range again
            _positions.Set(A, Vector3.zero);
            _positions.Set(B, Vector3.zero);
            RunTick();
            _positions.Set(A, new Vector3(0f, 500f, 0f));
            LogAssert.Expect(LogType.Warning, new Regex("SelfPositionEncodeOverflow"));
            RunTick();

            // Assert 2
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_selfPosition_producer_non_finite_position_is_not_sent_and_warned()
        {
            _positions.Set(A, new Vector3(float.NaN, 0f, 0f));
            _positions.Set(B, new Vector3(0f, float.PositiveInfinity, 0f));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[EntityHealthSelfPosition\] SelfPositionNonFinite"));

            RunTick();

            Assert.That(PositionsTo(CLIENT_A).Count, Is.EqualTo(0));
            Assert.That(PositionsTo(CLIENT_B).Count, Is.EqualTo(0));
            Assert.That(HealthTo(CLIENT_A).Count, Is.EqualTo(1), "HP unaffected");
        }

        [Test]
        public void test_entityHealth_producer_rejects_null_arguments_and_bad_capacity()
        {
            Assert.Throws<ArgumentNullException>(() => new EntityHealthSelfPositionStep(null, _recipients, _targets, _live, _party, _positions, _death, _collector, 1));
            Assert.Throws<ArgumentNullException>(() => new EntityHealthSelfPositionStep(_stats, null, _targets, _live, _party, _positions, _death, _collector, 1));
            Assert.Throws<ArgumentNullException>(() => new EntityHealthSelfPositionStep(_stats, _recipients, null, _live, _party, _positions, _death, _collector, 1));
            Assert.Throws<ArgumentNullException>(() => new EntityHealthSelfPositionStep(_stats, _recipients, _targets, null, _party, _positions, _death, _collector, 1));
            Assert.Throws<ArgumentNullException>(() => new EntityHealthSelfPositionStep(_stats, _recipients, _targets, _live, null, _positions, _death, _collector, 1));
            Assert.Throws<ArgumentNullException>(() => new EntityHealthSelfPositionStep(_stats, _recipients, _targets, _live, _party, null, _death, _collector, 1));
            Assert.Throws<ArgumentNullException>(() => new EntityHealthSelfPositionStep(_stats, _recipients, _targets, _live, _party, _positions, null, _collector, 1));
            Assert.Throws<ArgumentNullException>(() => new EntityHealthSelfPositionStep(_stats, _recipients, _targets, _live, _party, _positions, _death, null, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EntityHealthSelfPositionStep(_stats, _recipients, _targets, _live, _party, _positions, _death, _collector, 0));
            Assert.Throws<ArgumentNullException>(() => new PartyRegistryEntityPartyMembership(null));
        }
    }

    /// <summary>Entity Display Story 004: <see cref="PartyRegistryEntityPartyMembership"/> over a real <see cref="PartyRegistry"/> (separation invariant source).</summary>
    [TestFixture]
    internal sealed class EntityHealthSelfPositionProducer_PartyTests
    {
        private static readonly EntityID A = new EntityID(101u);
        private static readonly EntityID B = new EntityID(102u);
        private static readonly EntityID C = new EntityID(103u);
        private static readonly EntityID D = new EntityID(104u);
        private static readonly EntityID UNREGISTERED = new EntityID(199u);
        private static readonly EntityID MOB = new EntityID(5001u);

        private PartyRegistry _registry;
        private PartyRegistryEntityPartyMembership _membership;

        [SetUp]
        public void SetUp()
        {
            // A + C in one real party, B and D each in a solo party.
            _registry = new PartyRegistry(PartySystemConfigValues.Defaults);
            Assert.AreEqual(PartyRegistryResult.Ok, _registry.RegisterPlayer(new CharacterID(1u), A, out _));
            Assert.AreEqual(PartyRegistryResult.Ok, _registry.RegisterPlayer(new CharacterID(2u), B, out _));
            Assert.AreEqual(PartyRegistryResult.Ok, _registry.RegisterPlayer(new CharacterID(3u), C, out _));
            Assert.AreEqual(PartyRegistryResult.Ok, _registry.RegisterPlayer(new CharacterID(4u), D, out _));
            Assert.AreEqual(PartyRegistryResult.Ok, _registry.TryCreateParty(new CharacterID(1u), out PartyID party));
            Assert.AreEqual(PartyRegistryResult.Ok, _registry.TryAddMember(party, new CharacterID(3u)));
            _membership = new PartyRegistryEntityPartyMembership(_registry);
        }

        [Test]
        public void test_partyMembership_same_real_party_returns_true_both_ways()
        {
            Assert.IsTrue(_membership.AreInSameRealParty(A, C));
            Assert.IsTrue(_membership.AreInSameRealParty(C, A));
        }

        [Test]
        public void test_partyMembership_solo_parties_and_different_parties_return_false()
        {
            Assert.IsFalse(_membership.AreInSameRealParty(B, D), "two solo players");
            Assert.IsFalse(_membership.AreInSameRealParty(B, B), "the same solo player");
            Assert.IsFalse(_membership.AreInSameRealParty(A, B), "real party vs solo");
        }

        [Test]
        public void test_partyMembership_unregistered_entity_or_mob_returns_false()
        {
            Assert.IsFalse(_membership.AreInSameRealParty(A, UNREGISTERED));
            Assert.IsFalse(_membership.AreInSameRealParty(UNREGISTERED, A));
            Assert.IsFalse(_membership.AreInSameRealParty(A, MOB));
            Assert.IsFalse(_membership.AreInSameRealParty(A, EntityID.Invalid));
        }
    }

    /// <summary>Entity Display Story 004: the <see cref="SelfPositionUpdate"/> codec and routing entry, and the R-U write / drop order (AC-4, AC-5).</summary>
    [TestFixture]
    internal sealed class EntityHealthSelfPositionProducer_WireTests
    {
        private const ushort TYPE_FILLER = 0x0903;
        private static readonly EntityID A = new EntityID(101u);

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

        private static byte[] HealthBody(EntityID id)
        {
            var body = new byte[EntityHealthUpdate.BodySize];
            BatchSubMessageCodec.WriteEntityHealthUpdateBody(body, new EntityHealthUpdate(id, 1, 1));
            return body;
        }

        private static byte[] PositionBody()
        {
            var body = new byte[SelfPositionUpdate.BodySize];
            BatchSubMessageCodec.WriteSelfPositionUpdateBody(body, new SelfPositionUpdate(A, 1, 2, 3));
            return body;
        }

        [Test]
        public void test_selfPosition_codec_round_trips_full_and_body_forms_with_sizes_and_id()
        {
            // Arrange
            var update = new SelfPositionUpdate(A, 125, -1, -350);
            var buffer = new byte[SelfPositionUpdate.BatchSize];

            // Act
            int written = BatchSubMessageCodec.WriteSelfPositionUpdate(buffer, in update);
            bool ok = BatchSubMessageCodec.TryReadSelfPositionUpdate(buffer, out SelfPositionUpdate decoded, out int read);

            // Assert
            Assert.That(SelfPositionUpdate.MessageTypeId, Is.EqualTo((ushort)0x030C));
            Assert.That(SelfPositionUpdate.BodySize, Is.EqualTo(10));
            Assert.That(written, Is.EqualTo(14));
            Assert.IsTrue(ok);
            Assert.That(read, Is.EqualTo(14));
            Assert.That(decoded, Is.EqualTo(update));
            Assert.IsTrue(BatchSubMessageCodec.TryReadSelfPositionUpdateBody(
                new ReadOnlySpan<byte>(buffer, BatchSubMessageFraming.SubMessageHeaderSize, SelfPositionUpdate.BodySize), out decoded));
            Assert.That(decoded, Is.EqualTo(update));
            Assert.IsFalse(BatchSubMessageCodec.TryReadSelfPositionUpdateBody(new byte[SelfPositionUpdate.BodySize - 1], out _));
            Assert.IsFalse(BatchSubMessageCodec.TryReadSelfPositionUpdate(new byte[SelfPositionUpdate.BatchSize - 1], out _, out _));
        }

        [Test]
        public void test_selfPosition_codec_refuses_the_invalid_entity_id()
        {
            LogAssert.Expect(LogType.Warning, new Regex("InvalidIdZeroWrite"));

            Assert.Throws<InvalidOperationException>(() =>
                BatchSubMessageCodec.WriteSelfPositionUpdateBody(new byte[SelfPositionUpdate.BodySize],
                    new SelfPositionUpdate(EntityID.Invalid, 0, 0, 0)));
        }

        [Test]
        public void test_selfPosition_routing_entry_is_reliable_unordered_batch_to_the_owning_client()
        {
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(SelfPositionUpdate.MessageTypeId, out MessageRoutingEntry entry));
            Assert.That(entry.Channel, Is.EqualTo(NetworkChannel.ReliableUnordered));
            Assert.That(entry.Direction, Is.EqualTo(MessageDirection.ServerToOwningClient));
            Assert.That(entry.DeliveryContext, Is.EqualTo(MessageDeliveryContext.ReliableUnorderedBatch));
        }

        [Test]
        public void test_selfPosition_batch_writer_writes_entity_health_before_self_position()
        {
            var pending = new List<PendingSubMessage>
            {
                new PendingSubMessage(RUBatchCategory.SelfPositionUpdate, SelfPositionUpdate.MessageTypeId, PositionBody()),
                new PendingSubMessage(RUBatchCategory.EntityHealthUpdate, EntityHealthUpdate.MessageTypeId, HealthBody(A)),
            };
            var buffer = new byte[ClientBufferSet.BufferSize];

            int written = RUBatchWriter.Write(buffer, 1u, 1u, Array.Empty<DamageEvent>(), Array.Empty<GoldSyncEvent>(), pending, 1u);

            CollectionAssert.AreEqual(new[] { EntityHealthUpdate.MessageTypeId, SelfPositionUpdate.MessageTypeId },
                ReadTypeIds(buffer, written));
        }

        // Header 12 + 2 EHU (2 x 16) + SPU 14 + filler (4 + payload); the filler (ConnectionQualityUpdate) is dropped last.
        // 455: 513 bytes → SelfPositionUpdate evicted (499), EHU kept. 470: both evicted (486).
        [TestCase(455, false, TestName = "test_selfPosition_overflow_drops_self_position_before_entity_health")]
        [TestCase(470, true, TestName = "test_selfPosition_overflow_drops_entity_health_after_self_position")]
        public void test_selfPosition_overflow_drop_order(int fillerBytes, bool healthEvicted)
        {
            var pending = new List<PendingSubMessage>
            {
                new PendingSubMessage(RUBatchCategory.EntityHealthUpdate, EntityHealthUpdate.MessageTypeId, HealthBody(A)),
                new PendingSubMessage(RUBatchCategory.EntityHealthUpdate, EntityHealthUpdate.MessageTypeId, HealthBody(new EntityID(5001u))),
                new PendingSubMessage(RUBatchCategory.SelfPositionUpdate, SelfPositionUpdate.MessageTypeId, PositionBody()),
                new PendingSubMessage(RUBatchCategory.ConnectionQualityUpdate, TYPE_FILLER, new byte[fillerBytes]),
            };
            var buffer = new byte[ClientBufferSet.BufferSize];
            LogAssert.Expect(LogType.Warning, new Regex(@"\[RUBatchWriter\] BatchOverflow"));

            int written = RUBatchWriter.Write(buffer, 1u, 1u, Array.Empty<DamageEvent>(), Array.Empty<GoldSyncEvent>(), pending, 1u);

            Assert.That(written, Is.LessThanOrEqualTo(RUBatchWriter.MAX_MESSAGE_BODY_BYTES));
            ushort[] expected = healthEvicted
                ? new[] { TYPE_FILLER }
                : new[] { EntityHealthUpdate.MessageTypeId, EntityHealthUpdate.MessageTypeId, TYPE_FILLER };
            CollectionAssert.AreEqual(expected, ReadTypeIds(buffer, written));
        }
    }

    /// <summary>
    /// Entity Display Story 004 end-to-end: the real <see cref="ZoneServerComposition"/> (through <see cref="WiRig"/>) with
    /// two admitted, acked clients — each R-U batch carries the client's own EntityHealthUpdate and SelfPositionUpdate (HP
    /// before position); a non-party player target adds that player's HP; nothing before the ack.
    /// </summary>
    [TestFixture]
    internal sealed class EntityHealthSelfPositionProducer_CompositionTests
    {
        private const uint CLIENT_ONE = 11u;
        private const uint CLIENT_TWO = 12u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const byte CLASS_WARRIOR = 0;

        private const int MAX_HP = 100;
        private const int RESPAWN_TICK_GUARD = 10;

        private WiRig _rig;
        private DeathAndRespawnConfig _config;

        // Vector3.zero is the provider's "unresolved" sentinel (the service would retry), so a real town point.
        private static readonly Vector3 TOWN_POINT = new Vector3(3f, 0f, 4f);

        private sealed class FakeRespawn : ITownRespawnPointProvider
        {
            public Vector3 GetTownRespawnPoint(ZoneID zone) { return TOWN_POINT; }
        }

        private sealed class AliveZoneState : IZoneEntityStateSource
        {
            public bool TryGetPlayerState(EntityID id, out ZonePlayerStateView view)
            {
                view = new ZonePlayerStateView(0, 0, 0, 0, 0, 0, 0, 0, 100, 100, 100, 100, 1, false, 0, 0, "p", 0u);
                return true;
            }

            public bool TryGetMobState(EntityID id, out ZoneMobStateView view)
            {
                view = new ZoneMobStateView(0, 0, 0, 0, 0, 0, 0, 0, 100, 100, false, 0);
                return true;
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (_config != null)
            {
                UnityEngine.Object.DestroyImmediate(_config);
                _config = null;
            }

            if (_rig == null)
            {
                return;
            }

            // As SelfResourceUpdate_Composition_tests: the full RunTeardown logs a SaveSession error (no persistence).
            FieldInfo field = typeof(ZoneServerComposition).GetField("_disposables", BindingFlags.Instance | BindingFlags.NonPublic);
            var disposables = (List<IDisposable>)field.GetValue(_rig.Comp);
            for (int i = disposables.Count - 1; i >= 0; i--)
            {
                if (disposables[i] is SkillSystemTeardown teardown)
                {
                    teardown.Dispose();
                }
            }

            _rig = null;
        }

        private void StartRig(float? respawnDelaySeconds = null)
        {
            var registry = new ClassRegistry();
            registry.RegisterClass(CLASS_WARRIOR, new ClassDefinition(0, 0, 0, 0, 0, Array.Empty<uint>()));
            _rig = new WiRig();
            _rig.Comp.ClassRegistryOverride = registry;
            _rig.Comp.RespawnProviderOverride = new FakeRespawn();
            _rig.Comp.EntityStateSourceOverride = new AliveZoneState();
            if (respawnDelaySeconds.HasValue)
            {
                _config = ScriptableObject.CreateInstance<DeathAndRespawnConfig>();
                _config.SetForTests(respawnDelaySeconds.Value, DeathAndRespawnConfigValues.RESPAWN_ANCHOR_RETRY_TICKS_DEFAULT);
                _rig.Comp.DeathAndRespawnConfigOverride = _config;
            }

            SuRig.Drive(_rig.Comp.Start(SuRig.ARGS));
        }

        // Admits both clients, acks them and applies the acks.
        private void StartAndEnterTwo(out EntityID one, out EntityID two, float? respawnDelaySeconds = null)
        {
            StartRig(respawnDelaySeconds);
            one = Admit(CLIENT_ONE);
            two = Admit(CLIENT_TWO);
            LogAssert.Expect(LogType.Error, new Regex("NavMesh unavailable"));
            _rig.Net.FireTick();
            AcknowledgeEntry(CLIENT_ONE);
            AcknowledgeEntry(CLIENT_TWO);
            _rig.Net.FireTick();
        }

        private EntityID Admit(uint client)
        {
            ZoneSlotPool pool = _rig.Comp.ZoneInstancing.Pool;
            Assert.IsTrue(pool.TryAllocatePlayer(pool.Zone, new CharacterID(client), new AccountID(client + ACCOUNT_OFFSET), client,
                out byte slot, out EntityID id));
            Assert.IsTrue(_rig.Net.Dispatcher.AddConnection(client));
            _rig.Net.ClientListener.AddClient(client);
            _rig.Comp.GuardChain.RegisterEntityOwnership(client, id);
            _rig.Comp.GuardChain.MarkSessionReady(client);
            _rig.Comp.ZoneInstancing.Directory.Add(client, new CharacterID(client));
            CharacterRecord record = CharacterStubDefaults.CreateRecord(new AccountID(client + ACCOUNT_OFFSET), new CharacterID(client), CLASS_WARRIOR);
            Assert.AreEqual(CharacterLoadCode.Success, _rig.Comp.PersistenceService.ApplyLoadedRecord(id, record));
            LevelingService leveling = _rig.Comp.ZoneLeveling;
            leveling.RegisterPlayerEntity(id);
            leveling.InitializeAtL1(id, CLASS_WARRIOR);
            _rig.Comp.ZoneInstancing.EntryCompletion.OnPlayerAdmitted(client, slot, id);
            _rig.Comp.ZoneInstancing.Reclamation.RegisterEntering(client, id);
            return id;
        }

        private void AcknowledgeEntry(uint client)
        {
            var body = new byte[ZoneEntryAck.BodySize];
            ZoneEntryAckCodec.WriteBody(body, new ZoneEntryAck(_rig.Comp.ZoneInstancing.Pool.Zone, 0u));
            _rig.Comp.ZoneInstancing.Reclamation.OnConnectionMessage(client, ZoneEntryAck.MessageTypeId, default, body);
        }

        // Every R-U batch sub-message sent to the client since the last Sent.Clear(), in wire order (type, body).
        private List<KeyValuePair<ushort, byte[]>> SubMessagesTo(uint client)
        {
            var result = new List<KeyValuePair<ushort, byte[]>>();
            foreach ((uint to, byte[] data, NetworkChannel _) in _rig.Net.Seam.Sent)
            {
                if (to != client || !MessageEnvelopeCodec.TryRead(data, out ServerMessageEnvelope envelope)
                    || envelope.MessageTypeId != RUBatchWriter.TICK_BATCH_RU)
                {
                    continue;
                }

                Assert.IsTrue(BatchHeaderCodec.TryRead(data, out _, out ushort count));
                int offset = BatchHeaderCodec.HeaderSize;
                for (int i = 0; i < count; i++)
                {
                    Assert.IsTrue(BatchSubMessageFraming.TryReadHeader(new ReadOnlySpan<byte>(data, offset, data.Length - offset),
                        out ushort bodySize, out ushort type));
                    offset += BatchSubMessageFraming.SubMessageHeaderSize;
                    result.Add(new KeyValuePair<ushort, byte[]>(type, new ReadOnlySpan<byte>(data, offset, bodySize).ToArray()));
                    offset += bodySize;
                }
            }

            return result;
        }

        private static List<EntityHealthUpdate> HealthIn(List<KeyValuePair<ushort, byte[]>> messages)
        {
            var result = new List<EntityHealthUpdate>();
            foreach (KeyValuePair<ushort, byte[]> message in messages)
            {
                if (message.Key != EntityHealthUpdate.MessageTypeId)
                {
                    continue;
                }

                var framed = new byte[EntityHealthUpdate.BatchSize];
                BatchSubMessageFraming.WriteHeader(framed, (ushort)message.Value.Length, message.Key);
                message.Value.CopyTo(framed, BatchSubMessageFraming.SubMessageHeaderSize);
                Assert.IsTrue(BatchSubMessageCodec.TryReadEntityHealthUpdate(framed, out EntityHealthUpdate update, out _));
                result.Add(update);
            }

            return result;
        }

        private static List<SelfPositionUpdate> PositionsIn(List<KeyValuePair<ushort, byte[]>> messages)
        {
            var result = new List<SelfPositionUpdate>();
            foreach (KeyValuePair<ushort, byte[]> message in messages)
            {
                if (message.Key == SelfPositionUpdate.MessageTypeId)
                {
                    Assert.IsTrue(BatchSubMessageCodec.TryReadSelfPositionUpdateBody(message.Value, out SelfPositionUpdate update));
                    result.Add(update);
                }
            }

            return result;
        }

        private EntityHealthUpdate ExpectedHealth(EntityID id)
        {
            ZoneStats stats = _rig.Comp.ZoneCharacterStats;
            return new EntityHealthUpdate(id, Mathf.FloorToInt(stats.GetCurrentHP(id)),
                Math.Max(0, stats.GetEffectiveStat(id, StatID.MaxHP)));
        }

        private SelfPositionUpdate ExpectedPosition(EntityID id)
        {
            Assert.IsTrue(_rig.Comp.Movement.TryGetPosition(id, out Vector3 p), "movement registered the player");
            return new SelfPositionUpdate(id, (short)Mathf.RoundToInt(p.x * 100f), (short)Mathf.RoundToInt(p.y * 100f),
                (short)Mathf.RoundToInt(p.z * 100f));
        }

        [Test]
        public void test_entityHealth_composition_acked_clients_get_own_hp_and_position_and_a_non_party_target_adds_its_hp()
        {
            // Arrange: two admitted players; nothing before the ack
            StartRig();
            EntityID one = Admit(CLIENT_ONE);
            EntityID two = Admit(CLIENT_TWO);
            LogAssert.Expect(LogType.Error, new Regex("NavMesh unavailable"));
            _rig.Net.FireTick();
            Assert.That(HealthIn(SubMessagesTo(CLIENT_ONE)).Count, Is.EqualTo(0), "entering: nothing before the ack");
            Assert.That(PositionsIn(SubMessagesTo(CLIENT_ONE)).Count, Is.EqualTo(0));
            AcknowledgeEntry(CLIENT_ONE);
            AcknowledgeEntry(CLIENT_TWO);
            _rig.Net.FireTick(); // applies the acks
            _rig.Net.Seam.Sent.Clear();

            // Act 1: one tick, no targets
            _rig.Net.FireTick();

            // Assert 1
            List<KeyValuePair<ushort, byte[]>> toOne = SubMessagesTo(CLIENT_ONE);
            CollectionAssert.AreEqual(new[] { ExpectedHealth(one) }, HealthIn(toOne));
            CollectionAssert.AreEqual(new[] { ExpectedPosition(one) }, PositionsIn(toOne));
            int healthIndex = toOne.FindIndex(m => m.Key == EntityHealthUpdate.MessageTypeId);
            int positionIndex = toOne.FindIndex(m => m.Key == SelfPositionUpdate.MessageTypeId);
            Assert.Less(healthIndex, positionIndex, "EntityHealthUpdate is written before SelfPositionUpdate");
            List<KeyValuePair<ushort, byte[]>> toTwo = SubMessagesTo(CLIENT_TWO);
            CollectionAssert.AreEqual(new[] { ExpectedHealth(two) }, HealthIn(toTwo));
            CollectionAssert.AreEqual(new[] { ExpectedPosition(two) }, PositionsIn(toTwo));

            // Act 2: client one targets player two (solo parties: not a party member)
            ZoneSlotPool pool = _rig.Comp.ZoneInstancing.Pool;
            var live = new ZoneEntityIdView(pool.GetPlayerEntityIDsInZone(pool.Zone), pool.GetMobEntityIDsInZone(pool.Zone));
            _rig.Comp.TargetSlotTracker.ProcessSetTarget(CLIENT_ONE, one, two, live);
            _rig.Net.Seam.Sent.Clear();
            _rig.Net.FireTick();

            // Assert 2
            CollectionAssert.AreEqual(new[] { ExpectedHealth(one), ExpectedHealth(two) }, HealthIn(SubMessagesTo(CLIENT_ONE)));
            CollectionAssert.AreEqual(new[] { ExpectedHealth(two) }, HealthIn(SubMessagesTo(CLIENT_TWO)), "two has no target");
        }

        [Test]
        public void test_entityHealth_composition_dead_player_gets_no_self_position_and_resumes_the_tick_after_respawn()
        {
            // Arrange: two entered players; client one dies (the real Death and Respawn service, shortest delay)
            StartAndEnterTwo(out EntityID one, out EntityID two, DeathAndRespawnConfigValues.RESPAWN_DELAY_SECONDS_MIN);
            ZoneStats stats = _rig.Comp.ZoneCharacterStats;
            stats.SetBaseStat(one, StatID.MaxHP, MAX_HP);
            stats.SetCurrentHP(one, MAX_HP);
            stats.ApplyDamage(one, MAX_HP * 10f);
            Assert.IsTrue(_rig.Comp.DeathStateReader.IsDead(one), "the production death reader sees the death");
            int limit = DeathAndRespawnConfigValues.ToTicks(DeathAndRespawnConfigValues.RESPAWN_DELAY_SECONDS_MIN) + RESPAWN_TICK_GUARD;

            // Act / Assert: every tick while dead, and the respawn tick itself, carry no SelfPositionUpdate for one
            int ticks = 0;
            do
            {
                Assert.Less(ticks, limit, "still dead after the respawn delay");
                _rig.Net.Seam.Sent.Clear();
                _rig.Net.FireTick();
                ticks++;
                Assert.That(PositionsIn(SubMessagesTo(CLIENT_ONE)).Count, Is.EqualTo(0), $"tick {ticks}: dead or respawn tick");
                Assert.That(HealthIn(SubMessagesTo(CLIENT_ONE)).Count, Is.EqualTo(1), $"tick {ticks}: self HP still sent");
                Assert.That(PositionsIn(SubMessagesTo(CLIENT_TWO)).Count, Is.EqualTo(1), $"tick {ticks}: the other client unaffected");
            }
            while (_rig.Comp.DeathStateReader.IsDead(one));

            _rig.Net.Seam.Sent.Clear();
            _rig.Net.FireTick();

            // Assert: resumes the tick after respawn, at the authoritative respawn position
            CollectionAssert.AreEqual(new[] { new SelfPositionUpdate(one, 300, 0, 400) }, PositionsIn(SubMessagesTo(CLIENT_ONE)),
                "the town point");
            Assert.That(ticks, Is.GreaterThan(1), "the death lasted several ticks");
        }
    }
}
