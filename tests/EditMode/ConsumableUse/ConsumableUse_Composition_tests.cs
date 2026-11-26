#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.NpcInteraction;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.ServerLogic.ConsumableUse;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.Tests.EditMode.CharacterStats;
using IronGrind.Tests.EditMode.DeathAndRespawn;
using IronGrind.Tests.EditMode.EquipmentSystem;
using IronGrind.Tests.EditMode.Integration.EnhancementSystem;
using IronGrind.Tests.EditMode.ItemDatabase;
using IronGrind.Tests.EditMode.Navigation;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using ZoneStats = IronGrind.CharacterStats.CharacterStats;

namespace IronGrind.Tests.EditMode.ConsumableUse
{
    /// <summary>
    /// Consumable Use Story 006 (TR-cus-007): the use service composed into the zone server. AC-1 getters, AC-2
    /// registration and the held-during-write path, AC-3 guard-chain drops, AC-4 the session-authority composite and the
    /// release listener, AC-6 the CharacterStats adapter.
    /// </summary>
    [TestFixture]
    internal sealed class ConsumableUse_Composition_Tests
    {
        private const uint FIRST_CHARACTER = 9300u;
        private const uint ACCOUNT_OFFSET = 60000u;
        private const uint REQUEST_ID = 21u;
        private const int MAX_HP = 100;
        private const int MAX_MP = 40;
        private const float COOLDOWN_SECONDS = 30f;
        private const uint CLIENT = 1u;
        private const uint STRANGER_CLIENT = 2u;
        private const uint NOT_READY_CLIENT = 3u;
        private const uint FIRST_TICK = 100u;
        private const float STARTING_RESOURCE = 10f;
        private const float NORMAL_MAX = 500f;
        private const int START_QUANTITY = 3;
        private const byte MAX_ENHANCEMENT = 10;
        private const uint CONTROL_REQUEST_ID = 22u;
        // The tag's wire-independent enum value is pinned (boundary value: tags are appended, never renumbered).
        private const int USE_ITEM_TAG_VALUE = 17;
        // AC-6 adapter values: start below max, restore within max, then restore far past max to show the clamp.
        private const float ADAPTER_START_HP = 60f;
        private const float ADAPTER_START_MP = 30f;
        private const float HP_RESTORE = 25f;
        private const float MP_RESTORE = 5f;
        private const float OVERFLOW_RESTORE = 1000f;

        private readonly List<NavCompositionRig> _rigs = new List<NavCompositionRig>();
        private readonly List<ItemDefinition> _definitions = new List<ItemDefinition>();
        private uint _nextCharacter;
        private double _now;

        [SetUp]
        public void SetUp()
        {
            _nextCharacter = FIRST_CHARACTER;
            _now = 0.0;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (NavCompositionRig rig in _rigs) rig.Destroy();
            _rigs.Clear();
            foreach (ItemDefinition definition in _definitions) UnityEngine.Object.DestroyImmediate(definition);
            _definitions.Clear();
        }

        // ---- fakes and helpers ----

        private sealed class TownHub : ITownHubQuery
        {
            public bool IsInTownHub(CharacterID charId) => true;
        }

        private sealed class RecordingDispatcher : IInboundRequestDispatcher
        {
            public readonly List<InboundRequestDescriptor> Descriptors = new List<InboundRequestDescriptor>();

            public void Register(InboundRequestDescriptor descriptor, InboundRequestHandler handler) => Descriptors.Add(descriptor);

            public void RegisterConnectionLevel(ConnectionMessageDescriptor descriptor, IConnectionMessageSink sink) { }

            public void Seal() { }

            public bool AddConnection(uint clientId) => true;

            public void RemoveConnection(uint clientId) { }

            public void DispatchTick(uint currentTick) { }

            public int HeldCount(CharacterID charId) => 0;
        }

        private sealed class RecordingAuthority : IZoneSessionAuthority
        {
            private readonly string _name;
            private readonly List<string> _log;
            private readonly bool _throws;

            public RecordingAuthority(string name, List<string> log, bool throws = false)
            {
                _name = name;
                _log = log;
                _throws = throws;
            }

            public void GrantSession(uint clientId, EntityID entityId)
            {
                _log.Add(_name + ":" + clientId + ":" + entityId.RawValue);
                if (_throws) throw new InvalidOperationException("member broke");
            }
        }

        private sealed class FakeStats : IConsumableStats
        {
            public readonly Dictionary<EntityID, float> Hp = new Dictionary<EntityID, float>();

            public void ApplyRegen(EntityID entityId, float amount) => Hp[entityId] = Math.Min(NORMAL_MAX, Hp[entityId] + amount);

            public void ApplyManaRegen(EntityID entityId, float amount) { }

            public float GetCurrentHP(EntityID entityId) => Hp[entityId];

            public float GetCurrentMP(EntityID entityId) => 0f;

            public float GetMaxHP(EntityID entityId) => NORMAL_MAX;

            public float GetMaxMP(EntityID entityId) => NORMAL_MAX;
        }

        private NavCompositionRig StartedRig()
        {
            var rig = new NavCompositionRig();
            _rigs.Add(rig);
            rig.Comp.TownHubQueryOverride = new TownHub();
            rig.Comp.NpcShopClockOverride = () => _now;
            rig.Start();
            Assert.IsTrue(rig.Comp.IsTickRunning, "startup must reach the tick");
            return rig;
        }

        private EntityID AddPlayer(NavCompositionRig rig, out CharacterID character, out uint raw)
        {
            ZoneInstancingWiring wiring = rig.Comp.ZoneInstancing;
            raw = _nextCharacter++;
            character = new CharacterID(raw);
            Assert.IsTrue(wiring.Pool.TryAllocatePlayer(wiring.Pool.Zone, character, new AccountID(raw + ACCOUNT_OFFSET), raw,
                out byte slot, out EntityID player));
            rig.Comp.Movement.SeedForTesting(slot, player, new Vector3(5f, 0f, 5f), 0);
            return player;
        }

        private static object FieldNamed(object owner, string name)
        {
            Assert.IsNotNull(owner);
            FieldInfo field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, owner.GetType().Name + " has no field " + name);
            return field.GetValue(owner);
        }

        private static ShopRequestBeginResult Begin(ShopRequestCache cache, CharacterID character)
        {
            return cache.TryBegin(character, UseItemRequest.MessageTypeId, REQUEST_ID, out _, out _);
        }

        private static byte[] RequestBody(uint requestId, uint itemId)
        {
            var body = new byte[UseItemRequest.BodySize];
            new UseItemRequest(requestId, itemId, 1).Write(body);
            return body;
        }

        /// <summary>Real service over fakes, registered on a real dispatcher harness (AC-2 / AC-3).</summary>
        private sealed class ServiceRig
        {
            public InboundDispatchHarness Harness;
            public InventoryService Inventory;
            public ConsumableCooldowns Cooldowns;
            public FakeStats Stats;
            public RecordingClientMessageOutbox Outbox;
            public ItemDefinition Potion;
            public CharacterID Character;
            public EntityID Entity;
            public uint Tick = FIRST_TICK;
            public uint Sequence = 1u;
        }

        private ServiceRig BuildServiceRig()
        {
            var items = new FakeItemDatabase();
            ItemDefinition potion = null;
            foreach (ItemDefinition definition in MvpItemRecordData.BuildAll())
            {
                _definitions.Add(definition);
                items.Add(definition);
                ConsumableData data = definition.ConsumableData;
                if (potion == null && data != null && data.EffectType == EffectType.RestoreHP) potion = definition;
            }

            Assert.IsNotNull(potion, "test setup: an HP potion record");
            var rig = new ServiceRig { Potion = potion };
            rig.Character = InboundDispatchHarness.CharacterOf(CLIENT);
            rig.Entity = InboundDispatchHarness.EntityOf(CLIENT);
            rig.Inventory = new InventoryService(items, () => 0u, MAX_ENHANCEMENT);
            rig.Inventory.RegisterCharacter(rig.Character);
            var entries = new[] { new InventorySnapshotEntry(0, potion.ItemId.RawValue, START_QUANTITY) };
            Assert.IsTrue(rig.Inventory.ImportSnapshot(rig.Character, new InventorySnapshot(entries)));

            var stats = new FakeStats();
            stats.Hp[rig.Entity] = STARTING_RESOURCE;
            rig.Stats = stats;
            rig.Cooldowns = new ConsumableCooldowns(() => _now);
            rig.Outbox = new RecordingClientMessageOutbox();
            var service = new ConsumableUseService(rig.Inventory, stats, items, new FakePlayerDeathStateReader(), rig.Cooldowns,
                new ShopRequestCache(() => _now), rig.Outbox);

            rig.Harness = new InboundDispatchHarness(true, null, MessageRoutingRegistry.TryGetEntry);
            ConsumableUseInboundRegistration.Register(rig.Harness.Dispatcher, service);
            rig.Harness.Dispatcher.Seal();
            rig.Harness.AddClient(CLIENT);
            return rig;
        }

        private static int Total(ServiceRig rig)
        {
            int total = 0;
            for (int i = 0; i < InventoryConstants.INVENTORY_SLOT_COUNT; i++)
            {
                InventorySlot slot = rig.Inventory.GetSlot(rig.Character, i);
                if (slot.ItemId == rig.Potion.ItemId) total += slot.Quantity;
            }

            return total;
        }

        /// <summary>
        /// Positive control for the AC-3 drops: on the same rig, the owned, session-ready client's request is answered,
        /// so the drop came from the guard chain and not from a rig that answers nothing.
        /// </summary>
        private static void AssertOwnedReadyClientIsAnswered(ServiceRig rig)
        {
            Assert.IsTrue(rig.Harness.SendRequest(CLIENT, UseItemRequest.MessageTypeId, rig.Sequence++,
                RequestBody(CONTROL_REQUEST_ID, rig.Potion.ItemId.RawValue)));
            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            Assert.AreEqual(1, rig.Outbox.Messages.Count, "control: the owned, ready client is answered");
            Assert.AreEqual(UseItemResult.MessageTypeId, rig.Outbox.Messages[0].MessageTypeId);
            Assert.AreEqual(START_QUANTITY - 1, Total(rig));
        }

        private static int IndexOf(IReadOnlyList<IZoneSlotReleaseListener> listeners, object target)
        {
            for (int i = 0; i < listeners.Count; i++)
            {
                if (ReferenceEquals(listeners[i], target)) return i;
            }

            return -1;
        }

        /// <summary>AC-4 release order, relative so an unrelated new listener does not break it: consumable listener
        /// before the guard-chain authority, the guard-chain authority before Combat, Combat last.</summary>
        private static void AssertReleaseOrder(NavCompositionRig rig)
        {
            var composite = (CompositeZoneSlotReleaseListener)FieldNamed(rig.Comp.ZoneInstancing.Pool, "_releaseListener");
            IReadOnlyList<IZoneSlotReleaseListener> listeners = composite.Listeners;
            int consumable = IndexOf(listeners, rig.Comp.ConsumableSessionListener);
            int guardChain = IndexOf(listeners, rig.Comp.SessionAuthority);
            int combat = IndexOf(listeners, rig.Comp.AutoAttackCombat);

            Assert.GreaterOrEqual(consumable, 0, "the consumable listener is in the release composite");
            Assert.GreaterOrEqual(guardChain, 0, "the guard-chain authority is in the release composite");
            Assert.Less(consumable, guardChain, "consumable state is dropped before the guard-chain removal");
            Assert.Less(guardChain, combat, "the guard-chain removal runs before Combat");
            Assert.AreEqual(listeners.Count - 1, combat, "Combat stays last");
        }

        // ---- AC-1: composed ----

        [Test]
        public void test_consumable_use_composition_exposes_the_built_pieces_and_a_distinct_use_item_cache()
        {
            NavCompositionRig rig = StartedRig();

            Assert.IsNotNull(rig.Comp.ConsumableCooldowns);
            Assert.IsNotNull(rig.Comp.ConsumableUseRequestCache);
            Assert.IsNotNull(rig.Comp.ConsumableStats);
            Assert.IsInstanceOf<CharacterStatsConsumableStats>(rig.Comp.ConsumableStats);
            Assert.IsNotNull(rig.Comp.ConsumableUse);
            Assert.IsNotNull(rig.Comp.ConsumableSessionListener);
            Assert.IsNotNull(rig.Comp.CompositeSessionAuthority);
            Assert.IsNotNull(rig.Comp.SessionAuthority, "the guard-chain authority getter is kept");
            Assert.AreNotSame(rig.Comp.ShopRequestCache, rig.Comp.ConsumableUseRequestCache);
            Assert.AreSame(rig.Comp.ConsumableUseRequestCache, FieldNamed(rig.Comp.ConsumableUse, "_cache"));
            Assert.AreSame(rig.Comp.ConsumableCooldowns, FieldNamed(rig.Comp.ConsumableUse, "_cooldowns"));
        }

        // ---- AC-2: registered ----

        [Test]
        public void test_consumable_use_composition_dispatcher_has_use_item_request_registered()
        {
            NavCompositionRig rig = StartedRig();

            Assert.IsTrue(((InboundRequestDispatcher)rig.Net.Dispatcher).IsRegistered(UseItemRequest.MessageTypeId));
        }

        [Test]
        public void test_consumable_use_registration_is_held_rod_with_its_own_unlimited_tag_and_nine_byte_bound()
        {
            var recorder = new RecordingDispatcher();
            var service = new ConsumableUseService(new InventoryService(new FakeItemDatabase(), () => 0u, MAX_ENHANCEMENT),
                new FakeStats(), new FakeItemDatabase(), new FakePlayerDeathStateReader(), new ConsumableCooldowns(() => 0.0),
                new ShopRequestCache(() => 0.0), new RecordingClientMessageOutbox());

            ConsumableUseInboundRegistration.Register(recorder, service);

            Assert.AreEqual(1, recorder.Descriptors.Count);
            InboundRequestDescriptor descriptor = recorder.Descriptors[0];
            Assert.AreEqual(UseItemRequest.MessageTypeId, descriptor.MessageTypeId);
            Assert.AreEqual(RpcTypeTag.UseItemRequest, descriptor.RpcTypeTag);
            Assert.AreEqual(UseItemRequest.BodySize, (int)descriptor.MaxBodyBytes);
            Assert.IsTrue(descriptor.HeldDuringIrreversibleWrite);
            Assert.AreEqual(USE_ITEM_TAG_VALUE, (int)RpcTypeTag.UseItemRequest);
            Assert.IsFalse(CrossCuttingRpcGuardChain.IsRateLimited(RpcTypeTag.UseItemRequest));
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(UseItemRequest.MessageTypeId, out MessageRoutingEntry entry));
            Assert.AreEqual(MessageDirection.ClientToServer, entry.Direction);
        }

        [Test]
        public void test_consumable_use_registration_rejects_null_arguments()
        {
            NavCompositionRig rig = StartedRig();

            Assert.Throws<ArgumentNullException>(() => ConsumableUseInboundRegistration.Register(null, rig.Comp.ConsumableUse));
            Assert.Throws<ArgumentNullException>(() => ConsumableUseInboundRegistration.Register(new RecordingDispatcher(), null));
        }

        [Test]
        public void test_consumable_use_request_is_held_during_an_irreversible_write_then_processed()
        {
            ServiceRig rig = BuildServiceRig();
            rig.Harness.Gate.Close(rig.Character);
            Assert.IsTrue(rig.Harness.SendRequest(CLIENT, UseItemRequest.MessageTypeId, rig.Sequence++,
                RequestBody(REQUEST_ID, rig.Potion.ItemId.RawValue)));

            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);
            Assert.AreEqual(0, rig.Outbox.Messages.Count, "nothing runs while the gate is closed");
            Assert.AreEqual(1, rig.Harness.Dispatcher.HeldCount(rig.Character));
            Assert.AreEqual(START_QUANTITY, Total(rig));

            rig.Harness.Gate.Open(rig.Character);
            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            Assert.AreEqual(1, rig.Outbox.Messages.Count);
            Assert.AreEqual(UseItemResult.MessageTypeId, rig.Outbox.Messages[0].MessageTypeId);
            Assert.AreEqual(START_QUANTITY - 1, Total(rig));
            float expectedHp = Math.Min(NORMAL_MAX, STARTING_RESOURCE + rig.Potion.ConsumableData.EffectMagnitude);
            Assert.AreEqual(expectedHp, rig.Stats.Hp[rig.Entity], "the held request restored HP once released");
            Assert.IsTrue(rig.Cooldowns.IsActive(rig.Character, EffectType.RestoreHP), "the HP cooldown started");
        }

        // ---- AC-3: guarded ----

        [Test]
        public void test_consumable_use_request_with_a_foreign_sender_entity_is_dropped_without_reply_or_state_change()
        {
            ServiceRig rig = BuildServiceRig();
            rig.Harness.AddClient(STRANGER_CLIENT);

            rig.Harness.SendRequestFrom(CLIENT, UseItemRequest.MessageTypeId, rig.Sequence++,
                InboundDispatchHarness.EntityOf(STRANGER_CLIENT).RawValue, RequestBody(REQUEST_ID, rig.Potion.ItemId.RawValue));
            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            Assert.AreEqual(0, rig.Outbox.Messages.Count, "no reply");
            Assert.AreEqual(START_QUANTITY, Total(rig));
            Assert.IsFalse(rig.Cooldowns.IsActive(rig.Character, EffectType.RestoreHP));

            AssertOwnedReadyClientIsAnswered(rig);
        }

        [Test]
        public void test_consumable_use_request_before_session_ready_is_dropped_without_reply_or_state_change()
        {
            ServiceRig rig = BuildServiceRig();
            // Owns an entity but never got SessionReady.
            Assert.IsTrue(rig.Harness.Dispatcher.AddConnection(NOT_READY_CLIENT));
            EntityID notReadyEntity = InboundDispatchHarness.EntityOf(NOT_READY_CLIENT);
            rig.Harness.GuardChain.RegisterEntityOwnership(NOT_READY_CLIENT, notReadyEntity);
            rig.Harness.Directory.Set(NOT_READY_CLIENT, rig.Character);

            rig.Harness.SendRequest(NOT_READY_CLIENT, UseItemRequest.MessageTypeId, rig.Sequence++,
                RequestBody(REQUEST_ID, rig.Potion.ItemId.RawValue));
            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            Assert.AreEqual(0, rig.Outbox.Messages.Count, "no reply");
            Assert.AreEqual(START_QUANTITY, Total(rig));
            Assert.IsFalse(rig.Cooldowns.IsActive(rig.Character, EffectType.RestoreHP));

            AssertOwnedReadyClientIsAnswered(rig);
        }

        // ---- AC-4: composite authority ----

        [Test]
        public void test_composite_session_authority_calls_members_in_order()
        {
            var log = new List<string>();
            var composite = new CompositeZoneSessionAuthority(new RecordingAuthority("guard", log),
                new RecordingAuthority("listener", log));

            composite.GrantSession(7u, new EntityID(42u));

            CollectionAssert.AreEqual(new[] { "guard:7:42", "listener:7:42" }, log);
            Assert.AreEqual(2, composite.Members.Count);
        }

        [Test]
        public void test_composite_session_authority_rejects_a_null_array_or_element()
        {
            var log = new List<string>();

            Assert.Throws<ArgumentNullException>(() => new CompositeZoneSessionAuthority((IZoneSessionAuthority[])null));
            Assert.Throws<ArgumentNullException>(() =>
                new CompositeZoneSessionAuthority(new RecordingAuthority("a", log), null));
        }

        [Test]
        public void test_composite_session_authority_a_throwing_member_is_logged_and_the_next_still_runs()
        {
            var log = new List<string>();
            var composite = new CompositeZoneSessionAuthority(new RecordingAuthority("first", log, throws: true),
                new RecordingAuthority("second", log));
            LogAssert.Expect(LogType.Error, new Regex(@"\[CompositeZoneSessionAuthority\] member 0 \(RecordingAuthority\) threw"));

            Assert.DoesNotThrow(() => composite.GrantSession(1u, new EntityID(2u)));

            CollectionAssert.AreEqual(new[] { "first:1:2", "second:1:2" }, log);
        }

        [Test]
        public void test_consumable_use_composition_entry_and_reclamation_hold_the_composite_guard_chain_first()
        {
            NavCompositionRig rig = StartedRig();
            CompositeZoneSessionAuthority composite = rig.Comp.CompositeSessionAuthority;

            Assert.AreSame(composite, FieldNamed(rig.Comp.ZoneInstancing.EntryCompletion, "_sessionAuthority"));
            Assert.AreSame(composite, FieldNamed(rig.Comp.ZoneInstancing.Reclamation, "_sessionAuthority"));
            Assert.AreSame(rig.Comp.SessionAuthority, composite.Members[0]);
            Assert.AreSame(rig.Comp.ConsumableSessionListener, composite.Members[1]);
        }

        [Test]
        public void test_consumable_use_composition_session_grant_clears_cooldowns_and_the_cache()
        {
            NavCompositionRig rig = StartedRig();
            EntityID player = AddPlayer(rig, out CharacterID character, out uint raw);
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ConsumableUseRequestCache, character));
            Assert.AreEqual(ShopRequestBeginResult.InFlight, Begin(rig.Comp.ConsumableUseRequestCache, character));
            rig.Comp.ConsumableCooldowns.Start(character, EffectType.RestoreHP, COOLDOWN_SECONDS);
            Assert.IsTrue(rig.Comp.ConsumableCooldowns.IsActive(character, EffectType.RestoreHP));

            // The admit path and the token-reconnect path both call the entry completion's authority.
            var entryAuthority = (IZoneSessionAuthority)FieldNamed(rig.Comp.ZoneInstancing.EntryCompletion, "_sessionAuthority");
            entryAuthority.GrantSession(raw, player);

            Assert.IsFalse(rig.Comp.ConsumableCooldowns.IsActive(character, EffectType.RestoreHP), "cooldown cleared on admit");
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ConsumableUseRequestCache, character), "cache cleared");

            rig.Comp.ConsumableCooldowns.Start(character, EffectType.RestoreMP, COOLDOWN_SECONDS);
            var reclamationAuthority = (IZoneSessionAuthority)FieldNamed(rig.Comp.ZoneInstancing.Reclamation, "_sessionAuthority");
            reclamationAuthority.GrantSession(raw, player);
            Assert.IsFalse(rig.Comp.ConsumableCooldowns.IsActive(character, EffectType.RestoreMP), "cooldown cleared on reconnect");
        }

        [Test]
        public void test_consumable_use_composition_slot_release_clears_the_service_state()
        {
            NavCompositionRig rig = StartedRig();
            EntityID player = AddPlayer(rig, out CharacterID character, out _);
            AddPlayer(rig, out CharacterID other, out _);
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ConsumableUseRequestCache, character));
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ConsumableUseRequestCache, other));
            rig.Comp.ConsumableCooldowns.Start(character, EffectType.RestoreHP, COOLDOWN_SECONDS);
            rig.Comp.ConsumableCooldowns.Start(other, EffectType.RestoreHP, COOLDOWN_SECONDS);

            Assert.IsTrue(rig.Comp.ZoneInstancing.Pool.ReleasePlayer(player));

            Assert.IsFalse(rig.Comp.ConsumableCooldowns.IsActive(character, EffectType.RestoreHP));
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ConsumableUseRequestCache, character), "next use is not a duplicate");
            Assert.IsTrue(rig.Comp.ConsumableCooldowns.IsActive(other, EffectType.RestoreHP), "the other player is untouched");
            Assert.AreEqual(ShopRequestBeginResult.InFlight, Begin(rig.Comp.ConsumableUseRequestCache, other));
        }

        [Test]
        public void test_consumable_use_composition_release_composite_contains_the_listener_before_combat()
        {
            NavCompositionRig rig = StartedRig();
            Assert.IsInstanceOf<CompositeZoneSlotReleaseListener>(FieldNamed(rig.Comp.ZoneInstancing.Pool, "_releaseListener"));
            Assert.IsNull(rig.Comp.DeathAndRespawn, "this rig has the branch without death-and-respawn");

            AssertReleaseOrder(rig);
        }

        [Test]
        public void test_consumable_use_composition_release_composite_with_death_and_respawn_contains_the_listener_before_combat()
        {
            var rig = new NavCompositionRig();
            _rigs.Add(rig);
            rig.Comp.TownHubQueryOverride = new TownHub();
            rig.Comp.RespawnProviderOverride = new RespawnStubs.Points();
            rig.Start();
            Assert.IsTrue(rig.Comp.IsTickRunning);
            Assert.IsNotNull(rig.Comp.DeathAndRespawn, "this rig has the death-and-respawn branch");

            AssertReleaseOrder(rig);
        }

        // ---- AC-6: stats adapter ----

        [Test]
        public void test_character_stats_consumable_stats_rejects_a_null_stats()
        {
            Assert.Throws<ArgumentNullException>(() => new CharacterStatsConsumableStats(null));
        }

        [Test]
        public void test_character_stats_consumable_stats_forwards_restores_clamped_to_max_and_reads_current_values()
        {
            ZoneStats stats = CharacterStatsFixture.Create();
            EntityID entity = CharacterStatsFixture.PlayerEntityId;
            stats.SetBaseStat(entity, StatID.MaxHP, MAX_HP);
            stats.SetBaseStat(entity, StatID.MaxMP, MAX_MP);
            stats.SetCurrentHP(entity, ADAPTER_START_HP);
            stats.SetCurrentMP(entity, ADAPTER_START_MP);
            var adapter = new CharacterStatsConsumableStats(stats);

            adapter.ApplyRegen(entity, HP_RESTORE);
            adapter.ApplyManaRegen(entity, MP_RESTORE);

            Assert.AreEqual(ADAPTER_START_HP + HP_RESTORE, adapter.GetCurrentHP(entity));
            Assert.AreEqual(ADAPTER_START_MP + MP_RESTORE, adapter.GetCurrentMP(entity));

            adapter.ApplyRegen(entity, OVERFLOW_RESTORE);
            adapter.ApplyManaRegen(entity, OVERFLOW_RESTORE);

            Assert.AreEqual((float)MAX_HP, adapter.GetCurrentHP(entity), "clamped to max HP");
            Assert.AreEqual((float)MAX_MP, adapter.GetCurrentMP(entity), "clamped to max MP");
        }

        [Test]
        public void test_character_stats_consumable_stats_max_reads_the_int_effective_stat_as_float_without_throwing()
        {
            ZoneStats stats = CharacterStatsFixture.Create();
            EntityID entity = CharacterStatsFixture.PlayerEntityId;
            stats.SetBaseStat(entity, StatID.MaxHP, MAX_HP);
            stats.SetBaseStat(entity, StatID.MaxMP, MAX_MP);
            var adapter = new CharacterStatsConsumableStats(stats);
            float maxHp = 0f;
            float maxMp = 0f;

            Assert.DoesNotThrow(() => maxHp = adapter.GetMaxHP(entity));
            Assert.DoesNotThrow(() => maxMp = adapter.GetMaxMP(entity));

            Assert.AreEqual((float)MAX_HP, maxHp);
            Assert.AreEqual((float)MAX_MP, maxMp);
        }
    }
}
#endif
