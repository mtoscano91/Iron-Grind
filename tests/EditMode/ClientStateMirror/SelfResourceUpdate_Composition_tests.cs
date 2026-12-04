using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.SkillSystem;
using IronGrind.StatusEffects;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// Client State Mirror Story 002 end-to-end: the real <see cref="ZoneServerComposition"/> (through <see cref="WiRig"/>) with
    /// two admitted clients. A skill cast by the first client spends MP; that client's R-U batch carries a
    /// <see cref="SelfResourceUpdate"/> with the reduced MP and the second client's batches carry none for that change.
    /// </summary>
    [TestFixture]
    internal sealed class SelfResourceUpdate_Composition_Tests
    {
        private const uint CLIENT_ONE = 11u;
        private const uint CLIENT_TWO = 12u;
        private const uint CLIENT_THREE = 13u;
        private const uint CLIENT_FOUR = 14u;
        private const uint CLIENT_RECONNECT = 21u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const uint SKILL_ID = 300u;
        private const byte CLASS_WARRIOR = 0;
        private const uint SEQUENCE = 1u;
        private const int MANA_COST = 10;
        private const float MAX_MP = 100f;
        private const float START_MP = 50f;
        private const int COOLDOWN_TICKS = 40;
        private const uint BUFF_RAW = 7u;
        private const uint BUFF_DURATION = 100u;

        private SkillDatabase _database;
        private WiRig _rig;

        private sealed class FakeRespawn : ITownRespawnPointProvider
        {
            public Vector3 GetTownRespawnPoint(ZoneID zone) { return Vector3.zero; }
        }

        // Replaces the logging inner state source: every player and mob alive (as in SkillSystem_Composition_tests).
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
            if (_rig != null)
            {
                // The full RunTeardown logs a SaveSession error here (no persistence), so only the Skill System teardown runs, as in the Skill System rig tests.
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

            if (_database != null)
            {
                UnityEngine.Object.DestroyImmediate(_database);
                _database = null;
            }
        }

        // A live connection that owns the entity: inbound dispatch, the outbox, and the guard chain.
        private void Connect(uint client, EntityID id)
        {
            Assert.IsTrue(_rig.Net.Dispatcher.AddConnection(client));
            _rig.Net.ClientListener.AddClient(client);
            _rig.Comp.GuardChain.RegisterEntityOwnership(client, id);
            _rig.Comp.GuardChain.MarkSessionReady(client);
        }

        private EntityID Admit(uint client)
        {
            ZoneSlotPool pool = _rig.Comp.ZoneInstancing.Pool;
            Assert.IsTrue(pool.TryAllocatePlayer(pool.Zone, new CharacterID(client), new AccountID(client + ACCOUNT_OFFSET), client,
                out byte slot, out EntityID id));
            Connect(client, id);
            _rig.Comp.ZoneInstancing.Directory.Add(client, new CharacterID(client));
            CharacterRecord record = CharacterStubDefaults.CreateRecord(new AccountID(client + ACCOUNT_OFFSET), new CharacterID(client), CLASS_WARRIOR);
            Assert.AreEqual(CharacterLoadCode.Success, _rig.Comp.PersistenceService.ApplyLoadedRecord(id, record));
            // As SkillSystem_Composition_tests.StartWorld: level 1 and the class skill roster, so the cast is accepted.
            LevelingService leveling = _rig.Comp.ZoneLeveling;
            leveling.RegisterPlayerEntity(id);
            leveling.InitializeAtL1(id, CLASS_WARRIOR);
            _rig.Comp.SkillService.OnEntitySpawned(id, ClassType.Warrior);
            _rig.Comp.ZoneInstancing.EntryCompletion.OnPlayerAdmitted(client, slot, id);
            _rig.Comp.ZoneInstancing.Reclamation.RegisterEntering(client, id); // entering until its ZoneEntryAck, as ZoneEntryAdmission does
            _rig.Comp.ZoneCharacterStats.SetBaseStat(id, StatID.MaxMP, (int)MAX_MP);
            _rig.Comp.ZoneCharacterStats.SetCurrentMP(id, START_MP);
            return id;
        }

        private void StartRig()
        {
            var skill = new SkillDefinition
            {
                ID = SKILL_ID,
                UnlockLevel = 1,
                CooldownTicks = COOLDOWN_TICKS,
                ManaCost = MANA_COST,
                TargetConstraint = TargetConstraint.Self,
                SkillEffectType = SkillEffectType.ApplyBuff,
                BuffID = (BuffID)BUFF_RAW,
                BuffDefinition = new BuffDefinition((BuffID)BUFF_RAW, default, BUFF_DURATION, 1f, 0f)
            };
            var registry = new ClassRegistry();
            registry.RegisterClass(CLASS_WARRIOR, new ClassDefinition(0, 0, 0, 0, 0, new[] { SKILL_ID }));
            _database = ScriptableObject.CreateInstance<SkillDatabase>();
            _database.SetForTesting(new[] { skill });

            _rig = new WiRig();
            _rig.Comp.ClassRegistryOverride = registry;
            _rig.Comp.SkillDatabaseOverride = _database;
            _rig.Comp.RespawnProviderOverride = new FakeRespawn();
            _rig.Comp.EntityStateSourceOverride = new AliveZoneState();
            SuRig.Drive(_rig.Comp.Start(SuRig.ARGS));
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

        private static List<SelfResourceUpdate> SelfResourceUpdatesIn(List<KeyValuePair<ushort, byte[]>> messages)
        {
            var updates = new List<SelfResourceUpdate>();
            foreach (KeyValuePair<ushort, byte[]> message in messages)
            {
                if (message.Key != SelfResourceUpdate.MessageTypeId)
                {
                    continue;
                }

                var framed = new byte[SelfResourceUpdate.BatchSize];
                BatchSubMessageFraming.WriteHeader(framed, (ushort)message.Value.Length, message.Key);
                message.Value.CopyTo(framed, BatchSubMessageFraming.SubMessageHeaderSize);
                Assert.IsTrue(BatchSubMessageCodec.TryReadSelfResourceUpdate(framed, out SelfResourceUpdate update, out _));
                updates.Add(update);
            }

            return updates;
        }

        // The client's ZoneEntryAck for this zone: the slot is no longer entering (applied by the next tick).
        private void AcknowledgeEntry(uint client)
        {
            var body = new byte[ZoneEntryAck.BodySize];
            ZoneEntryAckCodec.WriteBody(body, new ZoneEntryAck(_rig.Comp.ZoneInstancing.Pool.Zone, 0u));
            _rig.Comp.ZoneInstancing.Reclamation.OnConnectionMessage(client, ZoneEntryAck.MessageTypeId, default, body);
        }

        private void SendCast(EntityID caster)
        {
            uint tick = _rig.Comp.TickLoop.ServerTickNumber;
            var message = new byte[ClientEntityMessageEnvelope.WireSize + SkillCastRequest.BodySize];
            var envelope = new ClientEntityMessageEnvelope(SkillCastRequest.MessageTypeId, SEQUENCE, tick, caster.RawValue);
            MessageEnvelopeCodec.Write(message, in envelope);
            SkillCastRequestCodec.WriteBody(message.AsSpan(ClientEntityMessageEnvelope.WireSize),
                new SkillCastRequest(caster.RawValue, SKILL_ID, caster.RawValue, tick));
            Assert.IsTrue(_rig.Net.Intake.TryAccept(CLIENT_ONE, message));
        }

        [Test]
        public void test_self_resource_composition_cast_cost_reaches_only_the_casting_client()
        {
            StartRig();
            EntityID caster = Admit(CLIENT_ONE);
            Admit(CLIENT_TWO);
            LogAssert.Expect(LogType.Error, new Regex("NavMesh unavailable"));
            _rig.Net.FireTick();

            // Still entering (no ZoneEntryAck): the client would drop a non-session message before Entered, so none is sent.
            Assert.That(SelfResourceUpdatesIn(SubMessagesTo(CLIENT_ONE)).Count, Is.EqualTo(0), "nothing before the first client's ack");
            Assert.That(SelfResourceUpdatesIn(SubMessagesTo(CLIENT_TWO)).Count, Is.EqualTo(0), "nothing before the second client's ack");
            _rig.Net.Seam.Sent.Clear();
            AcknowledgeEntry(CLIENT_ONE);
            AcknowledgeEntry(CLIENT_TWO);
            _rig.Net.FireTick();

            // Zone entry: each client got its own values once, then a quiet tick sends nothing.
            List<SelfResourceUpdate> entryOne = SelfResourceUpdatesIn(SubMessagesTo(CLIENT_ONE));
            List<SelfResourceUpdate> entryTwo = SelfResourceUpdatesIn(SubMessagesTo(CLIENT_TWO));
            Assert.That(entryOne.Count, Is.EqualTo(1), "one entry message to the first client");
            Assert.That(entryTwo.Count, Is.EqualTo(1), "one entry message to the second client");
            Assert.That(entryOne[0].CurrentMP, Is.EqualTo((int)START_MP));
            _rig.Net.Seam.Sent.Clear();
            _rig.Net.FireTick();
            Assert.That(SelfResourceUpdatesIn(SubMessagesTo(CLIENT_ONE)).Count, Is.EqualTo(0), "no change, nothing sent");
            _rig.Net.Seam.Sent.Clear();

            SendCast(caster);
            _rig.Net.FireTick();

            float mpAfter = _rig.Comp.ZoneCharacterStats.GetCurrentMP(caster);
            Assert.That(mpAfter, Is.LessThan(START_MP), "the cast spent mana");
            List<SelfResourceUpdate> toCaster = SelfResourceUpdatesIn(SubMessagesTo(CLIENT_ONE));
            List<SelfResourceUpdate> toOther = SelfResourceUpdatesIn(SubMessagesTo(CLIENT_TWO));
            Assert.That(toCaster.Count, Is.EqualTo(1), "exactly one update to the caster");
            Assert.That(toCaster[0].CurrentMP, Is.EqualTo(Mathf.FloorToInt(mpAfter)));
            Assert.That(toCaster[0].MaxMP, Is.EqualTo((int)MAX_MP));
            Assert.That(toOther.Count, Is.EqualTo(0), "the second client gets no update for the caster's cost");
        }

        [Test]
        public void test_self_resource_recipient_source_includes_only_acked_players_with_a_live_connection()
        {
            // Arrange: four admitted players; three ack. Of the acked, one is a ghost, one Dead, one Respawning; the
            // fourth never acks.
            StartRig();
            EntityID dead = Admit(CLIENT_ONE);
            EntityID respawning = Admit(CLIENT_TWO);
            EntityID ghost = Admit(CLIENT_THREE);
            Admit(CLIENT_FOUR);
            AcknowledgeEntry(CLIENT_ONE);
            AcknowledgeEntry(CLIENT_TWO);
            AcknowledgeEntry(CLIENT_THREE);
            LogAssert.Expect(LogType.Error, new Regex("NavMesh unavailable"));
            _rig.Net.FireTick(); // applies the acks
            ZoneSlotPool pool = _rig.Comp.ZoneInstancing.Pool;
            Assert.IsTrue(pool.SetSessionState(dead, ZoneSessionState.Dead));
            Assert.IsTrue(pool.SetSessionState(respawning, ZoneSessionState.Respawning));
            Assert.IsTrue(pool.SetSessionState(ghost, ZoneSessionState.Disconnected_SessionActive));
            var source = new PoolSelfResourceRecipientSource(pool, _rig.Comp.ZoneInstancing.Reclamation);
            var buffer = new SelfResourceRecipient[pool.MaxPlayers];

            // Act
            int count = source.CopyRecipients(buffer);

            // Assert: Dead and Respawning included, the ghost and the unacked player skipped.
            var clients = new List<uint>();
            for (int i = 0; i < count; i++)
            {
                clients.Add(buffer[i].ClientId);
            }

            CollectionAssert.AreEquivalent(new[] { CLIENT_ONE, CLIENT_TWO }, clients);
            Assert.That(Array.Find(buffer, r => r.ClientId == CLIENT_ONE).Entity, Is.EqualTo(dead));
            Assert.That(Array.Find(buffer, r => r.ClientId == CLIENT_TWO).Entity, Is.EqualTo(respawning));
        }

        [Test]
        public void test_self_resource_recipient_source_stops_at_the_destination_length_and_rejects_null_arguments()
        {
            StartRig();
            Admit(CLIENT_ONE);
            Admit(CLIENT_TWO);
            AcknowledgeEntry(CLIENT_ONE);
            AcknowledgeEntry(CLIENT_TWO);
            LogAssert.Expect(LogType.Error, new Regex("NavMesh unavailable"));
            _rig.Net.FireTick();
            ZoneSlotPool pool = _rig.Comp.ZoneInstancing.Pool;
            ZoneEntryReclamation reclamation = _rig.Comp.ZoneInstancing.Reclamation;
            var source = new PoolSelfResourceRecipientSource(pool, reclamation);

            Assert.That(source.CopyRecipients(new SelfResourceRecipient[1]), Is.EqualTo(1));
            Assert.Throws<ArgumentNullException>(() => new PoolSelfResourceRecipientSource(null, reclamation));
            Assert.Throws<ArgumentNullException>(() => new PoolSelfResourceRecipientSource(pool, null));
        }

        [Test]
        public void test_self_resource_composition_reconnect_sends_nothing_before_the_new_ack_then_once_to_the_new_connection()
        {
            // Arrange: CLIENT_ONE entered and got its entry update.
            StartRig();
            EntityID player = Admit(CLIENT_ONE);
            AcknowledgeEntry(CLIENT_ONE);
            LogAssert.Expect(LogType.Error, new Regex("NavMesh unavailable"));
            _rig.Net.FireTick();
            Assert.That(SelfResourceUpdatesIn(SubMessagesTo(CLIENT_ONE)).Count, Is.EqualTo(1), "entry update");
            ZoneSlotPool pool = _rig.Comp.ZoneInstancing.Pool;

            // The connection drops: the slot is a ghost and its record is swept.
            Assert.IsTrue(pool.SetSessionState(player, ZoneSessionState.Disconnected_SessionActive));
            _rig.Net.FireTick();
            Assert.That(_rig.Comp.SelfResourceStream.RecordCount, Is.EqualTo(0), "the ghost's record is forgotten");

            // Act 1: the token reconnect rebinds the slot to CLIENT_RECONNECT, which has not acked yet.
            Connect(CLIENT_RECONNECT, player);
            Assert.IsTrue(pool.RebindClient(player, CLIENT_RECONNECT));
            _rig.Comp.ZoneInstancing.Reclamation.RebindClient(CLIENT_ONE, CLIENT_RECONNECT, player);
            _rig.Net.Seam.Sent.Clear();
            _rig.Net.FireTick();

            // Assert 1
            Assert.That(SelfResourceUpdatesIn(SubMessagesTo(CLIENT_RECONNECT)).Count, Is.EqualTo(0), "nothing before the new ack");
            Assert.That(_rig.Comp.SelfResourceStream.RecordCount, Is.EqualTo(0));

            // Act 2: the new connection acks.
            AcknowledgeEntry(CLIENT_RECONNECT);
            _rig.Net.FireTick();

            // Assert 2
            List<SelfResourceUpdate> toNew = SelfResourceUpdatesIn(SubMessagesTo(CLIENT_RECONNECT));
            Assert.That(toNew.Count, Is.EqualTo(1), "exactly one update to the new connection after its ack");
            Assert.That(toNew[0].CurrentMP, Is.EqualTo((int)START_MP));
            Assert.That(SelfResourceUpdatesIn(SubMessagesTo(CLIENT_ONE)).Count, Is.EqualTo(0), "nothing to the old connection");
        }
    }
}
