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
using IronGrind.Tests.EditMode.CharacterPersistence;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// Client State Mirror Story 014 through the real <see cref="ZoneServerComposition"/> (<see cref="WiRig"/>): each client's
    /// first message of the entry is its own <c>LocalPlayerIdentity</c>, before its first snapshot fragment, and a token
    /// reconnect sends it again to the new connection before the snapshot.
    /// </summary>
    [TestFixture]
    internal sealed class LocalPlayerIdentity_Composition_Tests
    {
        private const uint CLIENT_ONE = 11u;
        private const uint CLIENT_TWO = 12u;
        private const uint CLIENT_RECONNECT = 21u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const uint SKILL_ID = 300u;
        private const byte CLASS_WARRIOR = 0;

        private MvpItemFixture _items;
        private SkillDatabase _database;
        private WiRig _rig;
        private readonly Dictionary<EntityID, byte> _slots = new Dictionary<EntityID, byte>();
        private bool _entered;
        private bool _navMeshExpected;

        private sealed class FakeRespawn : ITownRespawnPointProvider
        {
            public Vector3 GetTownRespawnPoint(ZoneID zone) { return Vector3.zero; }
        }

        [SetUp]
        public void SetUp()
        {
            _items = new MvpItemFixture();
            _slots.Clear();
            _entered = false;
            _navMeshExpected = false;
        }

        [TearDown]
        public void TearDown()
        {
            if (_rig != null)
            {
                // As OwnerInventorySync_Composition_tests: the full RunTeardown logs a SaveSession error here, so only Skill teardown runs.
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

            _items.Dispose();
        }

        private void StartRig()
        {
            var skill = new SkillDefinition { ID = SKILL_ID, UnlockLevel = 1, CooldownTicks = 40, TargetConstraint = TargetConstraint.Self };
            var registry = new ClassRegistry();
            registry.RegisterClass(CLASS_WARRIOR, new ClassDefinition(0, 0, 0, 0, 0, new[] { SKILL_ID }));
            _database = ScriptableObject.CreateInstance<SkillDatabase>();
            _database.SetForTesting(new[] { skill });

            _rig = new WiRig();
            _rig.Comp.ClassRegistryOverride = registry;
            _rig.Comp.SkillDatabaseOverride = _database;
            _rig.Comp.RespawnProviderOverride = new FakeRespawn();
            _rig.Comp.ItemDatabaseOverride = _items.Database;
            SuRig.Drive(_rig.Comp.Start(SuRig.ARGS));
        }

        private void Tick()
        {
            if (_entered && !_navMeshExpected)
            {
                _navMeshExpected = true;
                LogAssert.Expect(LogType.Error, new Regex("NavMesh unavailable"));
            }

            _rig.Net.FireTick();
        }

        private EntityID Admit(uint client)
        {
            ZoneSlotPool pool = _rig.Comp.ZoneInstancing.Pool;
            Assert.IsTrue(pool.TryAllocatePlayer(pool.Zone, new CharacterID(client), new AccountID(client + ACCOUNT_OFFSET), client,
                out byte slot, out EntityID id));
            _slots[id] = slot;
            Connect(client, id);
            CharacterRecord record = CharacterStubDefaults.CreateRecord(new AccountID(client + ACCOUNT_OFFSET), new CharacterID(client), CLASS_WARRIOR);
            Assert.AreEqual(CharacterLoadCode.Success, _rig.Comp.PersistenceService.ApplyLoadedRecord(id, record));
            LevelingService leveling = _rig.Comp.ZoneLeveling;
            leveling.RegisterPlayerEntity(id);
            leveling.InitializeAtL1(id, CLASS_WARRIOR);
            return id;
        }

        private void Connect(uint client, EntityID id)
        {
            Assert.IsTrue(_rig.Net.Dispatcher.AddConnection(client));
            _rig.Net.ClientListener.AddClient(client);
            _rig.Comp.GuardChain.RegisterEntityOwnership(client, id);
            _rig.Comp.GuardChain.MarkSessionReady(client);
        }

        private List<KeyValuePair<ushort, byte[]>> SentTo(uint client)
        {
            var result = new List<KeyValuePair<ushort, byte[]>>();
            foreach ((uint to, byte[] data, NetworkChannel _) in _rig.Net.Seam.Sent)
            {
                if (to == client && MessageEnvelopeCodec.TryRead(data, out ServerMessageEnvelope envelope))
                {
                    result.Add(new KeyValuePair<ushort, byte[]>(envelope.MessageTypeId, data.AsSpan(ServerMessageEnvelope.WireSize).ToArray()));
                }
            }

            return result;
        }

        private static int CountOf(List<KeyValuePair<ushort, byte[]>> sent, ushort type)
        {
            int count = 0;
            foreach (KeyValuePair<ushort, byte[]> message in sent)
            {
                count += message.Key == type ? 1 : 0;
            }

            return count;
        }

        private static int IndexOf(List<KeyValuePair<ushort, byte[]>> sent, ushort type)
        {
            for (int i = 0; i < sent.Count; i++)
            {
                if (sent[i].Key == type)
                {
                    return i;
                }
            }

            return -1;
        }

        private void EnterZone(uint client, EntityID id)
        {
            _rig.Comp.ZoneInstancing.EntryCompletion.OnPlayerAdmitted(client, _slots[id], id);
            _entered = true;
            Tick();
        }

        private static void AssertOwnIdentityFirst(List<KeyValuePair<ushort, byte[]>> sent, EntityID expected)
        {
            Assert.That(CountOf(sent, LocalPlayerIdentity.MessageTypeId), Is.EqualTo(1), "exactly one identity");
            int identity = IndexOf(sent, LocalPlayerIdentity.MessageTypeId);
            int fragment = IndexOf(sent, ZoneStateSnapshotFragment.MessageTypeId);
            Assert.That(fragment, Is.GreaterThanOrEqualTo(0), "the snapshot was sent");
            Assert.That(identity, Is.LessThan(fragment), "the identity precedes the first fragment");
            Assert.That(LocalPlayerIdentityCodec.TryReadBody(sent[identity].Value, out LocalPlayerIdentity read), Is.True);
            Assert.That(read.EntityId, Is.EqualTo(expected));
        }

        [Test]
        public void test_local_identity_composition_each_client_gets_its_own_identity_before_its_first_snapshot_fragment()
        {
            // Arrange
            StartRig();
            EntityID one = Admit(CLIENT_ONE);
            EntityID two = Admit(CLIENT_TWO);

            // Act
            EnterZone(CLIENT_ONE, one);
            EnterZone(CLIENT_TWO, two);

            // Assert
            AssertOwnIdentityFirst(SentTo(CLIENT_ONE), one);
            AssertOwnIdentityFirst(SentTo(CLIENT_TWO), two);
            Assert.That(one, Is.Not.EqualTo(two));
        }

        [Test]
        public void test_local_identity_composition_token_reconnect_sends_it_again_to_the_new_connection_before_the_snapshot()
        {
            // Arrange
            StartRig();
            EntityID owner = Admit(CLIENT_ONE);
            EnterZone(CLIENT_ONE, owner);
            _rig.Net.ClientListener.RemoveClient(CLIENT_ONE);
            Connect(CLIENT_RECONNECT, owner);
            _rig.Net.Seam.Sent.Clear();

            // Act
            Assert.IsTrue(_rig.Comp.ZoneInstancing.EntryCompletion.OnPlayerReconnected(CLIENT_RECONNECT, _slots[owner], owner));
            Tick();

            // Assert
            AssertOwnIdentityFirst(SentTo(CLIENT_RECONNECT), owner);
            Assert.That(CountOf(SentTo(CLIENT_ONE), LocalPlayerIdentity.MessageTypeId), Is.EqualTo(0), "nothing to the old connection");
        }
    }
}
