using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.ActionBar;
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
    /// Client State Mirror Story 003 (TD-118) through the real <see cref="ZoneServerComposition"/> (<see cref="WiRig"/>): a bag
    /// change reaches only the owning client as one <c>InventorySlotUpdate</c>, zone entry sends one <c>InventoryFullSync</c>
    /// before the <c>ActionBarLayout</c>, a closed connection and a disposed zone send nothing.
    /// </summary>
    [TestFixture]
    internal sealed class OwnerInventorySync_Composition_Tests
    {
        private const uint CLIENT_ONE = 11u;
        private const uint CLIENT_TWO = 12u;
        private const uint CLIENT_RECONNECT = 21u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const uint SKILL_ID = 300u;
        private const byte CLASS_WARRIOR = 0;
        private const uint POTION = MvpItemFixture.HP_POTION_SMALL;
        private const int PICKUP_QUANTITY = 2;
        private const int FIRST_SLOT = 0;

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
                // As SelfResourceUpdate_Composition_tests: the full RunTeardown logs a SaveSession error here, so only Skill teardown runs.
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

        // A tick that flushes the outbox. Once a player has entered, Movement holds it and the rig logs its NavMesh error once,
        // on the first tick after that.
        private void Tick()
        {
            if (_entered && !_navMeshExpected)
            {
                _navMeshExpected = true;
                LogAssert.Expect(LogType.Error, new Regex("NavMesh unavailable"));
            }

            _rig.Net.FireTick();
        }

        // A player slot, a live connection, the loaded record (which registers the bag) and level 1, as admission does
        // before the entry completion runs.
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

        private void PickUpPotions(uint character)
        {
            PickupResult result = _rig.Comp.ZoneInventory.Pickup(new CharacterID(character), new ItemID(POTION), PICKUP_QUANTITY);
            Assert.IsTrue(result.Success, "the potions went into the bag: " + result.Reason);
        }

        // The top-level message types sent to `client` since the last Sent.Clear(), in send order, with their bodies.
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

        private static InventorySlotEntry[] SlotEntries(byte[] body)
        {
            var entries = new InventorySlotEntry[InventoryConstants.INVENTORY_SLOT_COUNT];
            Assert.IsTrue(InventorySlotUpdateCodec.TryReadBody(body, entries, out int count));
            var result = new InventorySlotEntry[count];
            Array.Copy(entries, result, count);
            return result;
        }

        // Runs the real zone entry (ZoneEntryCompletion: snapshot, SendSessionReady, SendSkillCooldownSnapshot, grant) and
        // flushes it.
        private void EnterZone(uint client, EntityID id)
        {
            _rig.Comp.ZoneInstancing.EntryCompletion.OnPlayerAdmitted(client, _slots[id], id);
            _entered = true;
            Tick();
        }

        // Runs the real token-path reconnect of the character onto a new connection and flushes it.
        private void Reconnect(uint client, EntityID id)
        {
            Assert.IsTrue(_rig.Comp.ZoneInstancing.EntryCompletion.OnPlayerReconnected(client, _slots[id], id), "reconnect accepted");
            Tick();
        }

        // The zone's R-OD outbox: the first listener of the connection fan-out.
        private ClientMessageOutbox Outbox()
        {
            return (ClientMessageOutbox)((ClientConnectionListenerFanOut)_rig.Net.ClientListener).Listeners[0];
        }

        [Test]
        public void test_owner_inventory_sync_composition_exposes_the_sender_and_listener()
        {
            StartRig();

            Assert.IsNotNull(_rig.Comp.OwnerInventorySync);
            Assert.IsNotNull(_rig.Comp.OwnerInventorySyncSessionListener);
            Assert.IsInstanceOf<ActionBarLayoutEntryResponder>(_rig.Comp.EntryResponder.Target, "the layout decorator is outermost");
        }

        [Test]
        public void test_owner_inventory_sync_composition_bag_change_reaches_only_the_owner_as_one_slot_update()
        {
            // Arrange
            StartRig();
            EntityID owner = Admit(CLIENT_ONE);
            EntityID bystander = Admit(CLIENT_TWO);
            EnterZone(CLIENT_ONE, owner);
            EnterZone(CLIENT_TWO, bystander);
            _rig.Net.Seam.Sent.Clear();

            // Act
            PickUpPotions(CLIENT_ONE);
            Tick();

            // Assert
            List<KeyValuePair<ushort, byte[]>> toOwner = SentTo(CLIENT_ONE);
            Assert.That(CountOf(toOwner, InventorySlotUpdate.MessageTypeId), Is.EqualTo(1), "exactly one update to the owner");
            InventorySlotEntry[] entries = SlotEntries(toOwner[IndexOf(toOwner, InventorySlotUpdate.MessageTypeId)].Value);
            Assert.That(entries.Length, Is.EqualTo(1));
            Assert.That(entries[0].SlotIndex, Is.EqualTo(FIRST_SLOT));
            Assert.That(entries[0].ItemId, Is.EqualTo(new ItemID(POTION)));
            Assert.That(entries[0].Quantity, Is.EqualTo(PICKUP_QUANTITY));
            Assert.That(CountOf(SentTo(CLIENT_TWO), InventorySlotUpdate.MessageTypeId), Is.EqualTo(0), "nothing to the bystander");
            Assert.That(CountOf(SentTo(CLIENT_TWO), InventoryFullSync.MessageTypeId), Is.EqualTo(0), "nothing to the bystander");
        }

        [Test]
        public void test_owner_inventory_sync_composition_zone_entry_sends_one_full_sync_before_the_action_bar_layout()
        {
            // Arrange
            StartRig();
            EntityID owner = Admit(CLIENT_ONE);

            // Act
            EnterZone(CLIENT_ONE, owner);

            // Assert
            // SessionReady has no wire message yet (the inner LoggingZoneEntryResponder stub, TD-104); ZoneEntryCompletion calls
            // SendSessionReady before SendSkillCooldownSnapshot, and the unit tests prove the decorator sends nothing on the
            // former. On the wire: cooldown snapshot, then the full sync, then the layout.
            List<KeyValuePair<ushort, byte[]>> sent = SentTo(CLIENT_ONE);
            int snapshot = IndexOf(sent, SkillCooldownSnapshot.MessageTypeId);
            int fullSync = IndexOf(sent, InventoryFullSync.MessageTypeId);
            int layout = IndexOf(sent, ActionBarLayoutMessage.MessageTypeId);
            Assert.That(CountOf(sent, InventoryFullSync.MessageTypeId), Is.EqualTo(1), "exactly one full sync");
            Assert.That(snapshot, Is.GreaterThanOrEqualTo(0), "the cooldown snapshot was sent");
            Assert.That(layout, Is.GreaterThanOrEqualTo(0), "the layout push was sent");
            Assert.That(snapshot, Is.LessThan(fullSync), "the cooldown snapshot precedes the full sync");
            Assert.That(fullSync, Is.LessThan(layout), "the full sync precedes the layout");
        }

        [Test]
        public void test_owner_inventory_sync_composition_closed_connection_gets_no_further_bag_updates()
        {
            // Arrange
            StartRig();
            EntityID owner = Admit(CLIENT_ONE);
            EnterZone(CLIENT_ONE, owner);
            _rig.Net.Seam.Sent.Clear();

            // Act: the connection closes through the real fan-out. The outbox alone then learns the same id again (no zone
            // entry), so only the sender's own mapping can stop the update.
            _rig.Net.ClientListener.RemoveClient(CLIENT_ONE);
            Outbox().AddClient(CLIENT_ONE);
            PickUpPotions(CLIENT_ONE);
            Tick();

            // Assert
            Assert.That(CountOf(SentTo(CLIENT_ONE), InventorySlotUpdate.MessageTypeId), Is.EqualTo(0), "no update after the close");

            // Positive control: the re-added outbox route delivers once the sender maps the client again.
            _rig.Comp.OwnerInventorySync.OnSessionReadySent(CLIENT_ONE, new CharacterID(CLIENT_ONE));
            Tick();
            Assert.That(CountOf(SentTo(CLIENT_ONE), InventoryFullSync.MessageTypeId), Is.EqualTo(1), "the route itself works");
        }

        [Test]
        public void test_owner_inventory_sync_composition_token_reconnect_sends_a_full_sync_and_later_updates_to_the_new_client_only()
        {
            // Arrange: the first connection entered, then closed.
            StartRig();
            EntityID owner = Admit(CLIENT_ONE);
            EnterZone(CLIENT_ONE, owner);
            _rig.Net.ClientListener.RemoveClient(CLIENT_ONE);
            Connect(CLIENT_RECONNECT, owner);
            _rig.Net.Seam.Sent.Clear();

            // Act: the real token-path reconnect, then a bag change.
            Reconnect(CLIENT_RECONNECT, owner);
            Assert.That(CountOf(SentTo(CLIENT_RECONNECT), InventoryFullSync.MessageTypeId), Is.EqualTo(1), "the reconnect gets one full sync");
            _rig.Net.Seam.Sent.Clear();
            PickUpPotions(CLIENT_ONE);
            Tick();

            // Assert
            Assert.That(CountOf(SentTo(CLIENT_RECONNECT), InventorySlotUpdate.MessageTypeId), Is.EqualTo(1), "the new connection gets the update");
            Assert.That(CountOf(SentTo(CLIENT_ONE), InventorySlotUpdate.MessageTypeId), Is.EqualTo(0), "the old connection gets nothing");
        }

        [Test]
        public void test_owner_inventory_sync_composition_disposed_zone_sends_no_bag_updates()
        {
            // Arrange
            StartRig();
            EntityID owner = Admit(CLIENT_ONE);
            EnterZone(CLIENT_ONE, owner);
            _rig.Net.Seam.Sent.Clear();

            // The sender is registered with the zone's disposables, so the zone teardown disposes it. (The full teardown is not
            // run here: it logs a SaveSession error in this rig, see TearDown.)
            FieldInfo field = typeof(ZoneServerComposition).GetField("_disposables", BindingFlags.Instance | BindingFlags.NonPublic);
            var disposables = (List<IDisposable>)field.GetValue(_rig.Comp);
            CollectionAssert.Contains(disposables, _rig.Comp.OwnerInventorySync, "the zone disposes the sender");

            // Act: dispose the sender as the teardown does, then the bag changes.
            _rig.Comp.OwnerInventorySync.Dispose();
            PickUpPotions(CLIENT_ONE);
            Tick();

            // Assert
            Assert.That(CountOf(SentTo(CLIENT_ONE), InventorySlotUpdate.MessageTypeId), Is.EqualTo(0));
        }
    }
}
