#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.NpcInteraction;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.Tests.EditMode.Integration.EnhancementSystem;
using IronGrind.Tests.EditMode.Navigation;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using ZoneStats = IronGrind.CharacterStats.CharacterStats;

namespace IronGrind.Tests.EditMode.NpcShop
{
    /// <summary>
    /// NPC Shop Story 009 (TR-shop-008): the shop composed into the zone server — catalog resolution (AC-1), the four
    /// inbound requests (AC-2), the session-end listener and the cache reset on open (AC-3), the in-flight set handed to
    /// the reconciler (AC-4) and the one shared tracker (AC-5).
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_Composition_Tests
    {
        private const uint FIRST_CHARACTER = 9100u;
        private const uint ACCOUNT_OFFSET = 50000u;
        private const uint NPC_ID = 4u;
        private const uint REQUEST_ID = 12u;
        private const int MAX_HP = 100;

        private readonly List<NavCompositionRig> _rigs = new List<NavCompositionRig>();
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
            foreach (NavCompositionRig rig in _rigs)
            {
                rig.Destroy();
            }

            _rigs.Clear();
        }

        // ---- fakes and helpers ----

        private sealed class TownHub : ITownHubQuery
        {
            public bool IsInTownHub(CharacterID charId) => true;
        }

        private sealed class CatalogLoader : IZoneStaticDataLoader, IZoneShopCatalogData
        {
            public CatalogLoader(ValidatedNpcShopCatalog catalog)
            {
                LoadedShopCatalog = catalog;
            }

            public ValidatedNpcShopCatalog LoadedShopCatalog { get; }

            public bool LoadAndValidate() => true;
        }

        /// <summary>Records <c>Register</c> calls; every other member is a no-op.</summary>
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

        private EntityID AddPlayer(NavCompositionRig rig, out CharacterID character)
        {
            ZoneInstancingWiring wiring = rig.Comp.ZoneInstancing;
            uint raw = _nextCharacter++;
            character = new CharacterID(raw);
            Assert.IsTrue(wiring.Pool.TryAllocatePlayer(wiring.Pool.Zone, character, new AccountID(raw + ACCOUNT_OFFSET), raw,
                out byte slot, out EntityID player));
            rig.Comp.Movement.SeedForTesting(slot, player, new Vector3(5f, 0f, 5f), 0);
            ZoneStats stats = rig.Comp.ZoneCharacterStats;
            stats.SetBaseStat(player, StatID.MaxHP, MAX_HP);
            stats.SetCurrentHP(player, MAX_HP);
            return player;
        }

        private static ShopRequestBeginResult Begin(ShopRequestCache cache, CharacterID character)
        {
            return cache.TryBegin(character, BuyRequest.MessageTypeId, REQUEST_ID, out _, out _);
        }

        private static object FieldNamed(object owner, string name)
        {
            Assert.IsNotNull(owner);
            FieldInfo field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, owner.GetType().Name + " has no field " + name);
            return field.GetValue(owner);
        }

        // ---- AC-1: build ----

        [Test]
        public void test_npc_shop_composition_builds_the_shop_tracker_cache_and_in_flight_set()
        {
            // Arrange / Act
            NavCompositionRig rig = StartedRig();

            // Assert
            Assert.IsNotNull(rig.Comp.NpcShop);
            Assert.IsNotNull(rig.Comp.NpcInteractionSessions);
            Assert.IsNotNull(rig.Comp.ShopRequestCache);
            Assert.IsNotNull(rig.Comp.ShopPurchasesInFlight);
            Assert.AreSame(rig.Comp.NpcShopCatalogOverride, rig.Comp.ShopCatalogInUse);
            Assert.AreEqual(1, rig.Observed.FindAll(n => n == nameof(NpcShopService)).Count, "built once");
        }

        [Test]
        public void test_npc_shop_composition_without_a_catalog_fails_startup_with_the_error()
        {
            // Arrange
            var rig = new WiRig();
            rig.Comp.NpcShopCatalogOverride = null;
            LogAssert.Expect(LogType.Error, ZoneServerComposition.NO_SHOP_CATALOG_ERROR);
            LogAssert.Expect(LogType.Error, new Regex("startup failed at S5"));

            // Act
            SuRig.Drive(rig.Comp.Start(SuRig.ARGS));

            // Assert
            Assert.IsFalse(rig.Comp.IsTickRunning);
            Assert.IsNull(rig.Comp.ShopCatalogInUse);
            Assert.IsNull(rig.Comp.NpcShop);
        }

        [Test]
        public void test_npc_shop_composition_uses_the_s2_loader_catalog_when_there_is_no_override()
        {
            // Arrange
            ValidatedNpcShopCatalog catalog = NpcShopTestCatalog.Empty();
            var rig = new WiRig(staticDataLoader: new CatalogLoader(catalog));
            rig.Comp.NpcShopCatalogOverride = null;

            // Act
            SuRig.Drive(rig.Comp.Start(SuRig.ARGS));

            // Assert
            Assert.IsTrue(rig.Comp.IsTickRunning);
            Assert.AreSame(catalog, rig.Comp.ShopCatalogInUse);
            Assert.AreSame(catalog, FieldNamed(rig.Comp.NpcShop, "_catalog"));
        }

        [Test]
        public void test_npc_shop_composition_catalog_override_wins_over_the_s2_loader()
        {
            // Arrange
            ValidatedNpcShopCatalog overrideCatalog = NpcShopTestCatalog.Empty();
            var rig = new WiRig(staticDataLoader: new CatalogLoader(NpcShopTestCatalog.Empty()));
            rig.Comp.NpcShopCatalogOverride = overrideCatalog;

            // Act
            SuRig.Drive(rig.Comp.Start(SuRig.ARGS));

            // Assert
            Assert.AreSame(overrideCatalog, rig.Comp.ShopCatalogInUse);
        }

        // ---- AC-2: requests ----

        [Test]
        public void test_npc_shop_composition_dispatcher_has_the_four_npc_and_shop_requests_registered()
        {
            // Arrange / Act
            NavCompositionRig rig = StartedRig();
            var dispatcher = (InboundRequestDispatcher)rig.Net.Dispatcher;

            // Assert
            Assert.IsTrue(dispatcher.IsRegistered(OpenNPCInteraction.MessageTypeId), "OpenNPCInteraction");
            Assert.IsTrue(dispatcher.IsRegistered(CloseNPCInteraction.MessageTypeId), "CloseNPCInteraction");
            Assert.IsTrue(dispatcher.IsRegistered(BuyRequest.MessageTypeId), "BuyRequest");
            Assert.IsTrue(dispatcher.IsRegistered(SellRequest.MessageTypeId), "SellRequest");
        }

        [Test]
        public void test_npc_interaction_registration_open_and_close_not_held_with_own_tags_and_bounds()
        {
            // Arrange
            var recorder = new RecordingDispatcher();
            var handlers = new NpcInteractionRequestHandlers(
                new NpcInteractionSessionTracker(new TownHub(), () => 0.0, 1.0), new RecordingClientMessageOutbox());

            // Act
            NpcInteractionInboundRegistration.Register(recorder, handlers);

            // Assert
            Assert.AreEqual(2, recorder.Descriptors.Count);
            Assert.AreEqual(OpenNPCInteraction.MessageTypeId, recorder.Descriptors[0].MessageTypeId);
            Assert.AreEqual(RpcTypeTag.OpenNPCInteraction, recorder.Descriptors[0].RpcTypeTag);
            Assert.AreEqual(4, recorder.Descriptors[0].MaxBodyBytes);
            Assert.IsFalse(recorder.Descriptors[0].HeldDuringIrreversibleWrite);
            Assert.AreEqual(CloseNPCInteraction.MessageTypeId, recorder.Descriptors[1].MessageTypeId);
            Assert.AreEqual(RpcTypeTag.CloseNPCInteraction, recorder.Descriptors[1].RpcTypeTag);
            Assert.AreEqual(0, recorder.Descriptors[1].MaxBodyBytes);
            Assert.IsFalse(recorder.Descriptors[1].HeldDuringIrreversibleWrite);
        }

        [Test]
        public void test_npc_shop_registration_buy_and_sell_held_with_own_unlimited_tags_and_bounds()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            var recorder = new RecordingDispatcher();

            // Act
            NpcShopInboundRegistration.Register(recorder, rig.Comp.NpcShop);

            // Assert
            Assert.AreEqual(2, recorder.Descriptors.Count);
            Assert.AreEqual(BuyRequest.MessageTypeId, recorder.Descriptors[0].MessageTypeId);
            Assert.AreEqual(RpcTypeTag.BuyRequest, recorder.Descriptors[0].RpcTypeTag);
            Assert.AreEqual(9, recorder.Descriptors[0].MaxBodyBytes);
            Assert.IsTrue(recorder.Descriptors[0].HeldDuringIrreversibleWrite, "Buy is held (ADR-014 Decision 1)");
            Assert.AreEqual(SellRequest.MessageTypeId, recorder.Descriptors[1].MessageTypeId);
            Assert.AreEqual(RpcTypeTag.SellRequest, recorder.Descriptors[1].RpcTypeTag);
            Assert.AreEqual(10, recorder.Descriptors[1].MaxBodyBytes);
            Assert.IsTrue(recorder.Descriptors[1].HeldDuringIrreversibleWrite, "Sell is held (ADR-014 Decision 1)");
            Assert.AreEqual(15, (int)RpcTypeTag.BuyRequest);
            Assert.AreEqual(16, (int)RpcTypeTag.SellRequest);
            Assert.IsFalse(CrossCuttingRpcGuardChain.IsRateLimited(RpcTypeTag.BuyRequest), "a held type is never rate-limited");
            Assert.IsFalse(CrossCuttingRpcGuardChain.IsRateLimited(RpcTypeTag.SellRequest));
        }

        [Test]
        public void test_npc_registrations_reject_null_arguments()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            var handlers = new NpcInteractionRequestHandlers(rig.Comp.NpcInteractionSessions, new RecordingClientMessageOutbox());

            // Act / Assert
            Assert.Throws<ArgumentNullException>(() => NpcInteractionInboundRegistration.Register(null, handlers));
            Assert.Throws<ArgumentNullException>(() => NpcInteractionInboundRegistration.Register(new RecordingDispatcher(), null));
            Assert.Throws<ArgumentNullException>(() => NpcShopInboundRegistration.Register(null, rig.Comp.NpcShop));
            Assert.Throws<ArgumentNullException>(() => NpcShopInboundRegistration.Register(new RecordingDispatcher(), null));
        }

        // ---- AC-3: session end and open ----

        [Test]
        public void test_npc_shop_composition_slot_release_ends_the_npc_session_and_clears_the_cache()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID player = AddPlayer(rig, out CharacterID character);
            NpcInteractionSessionTracker tracker = rig.Comp.NpcInteractionSessions;
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(character, NPC_ID));
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ShopRequestCache, character));
            Assert.AreEqual(ShopRequestBeginResult.InFlight, Begin(rig.Comp.ShopRequestCache, character));

            // Act
            Assert.IsTrue(rig.Comp.ZoneInstancing.Pool.ReleasePlayer(player));

            // Assert
            Assert.IsFalse(tracker.IsActive(character), "the NPC session ended");
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ShopRequestCache, character), "the cache entry is gone");
        }

        [Test]
        public void test_npc_shop_composition_release_of_another_player_leaves_the_session()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            AddPlayer(rig, out CharacterID shopper);
            EntityID other = AddPlayer(rig, out _);
            NpcInteractionSessionTracker tracker = rig.Comp.NpcInteractionSessions;
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(shopper, NPC_ID));

            // Act
            Assert.IsTrue(rig.Comp.ZoneInstancing.Pool.ReleasePlayer(other));

            // Assert
            Assert.IsTrue(tracker.IsActive(shopper));
        }

        [Test]
        public void test_npc_shop_slot_release_listener_ignores_an_unknown_entity()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            AddPlayer(rig, out CharacterID shopper);
            NpcInteractionSessionTracker tracker = rig.Comp.NpcInteractionSessions;
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(shopper, NPC_ID));
            var listener = new NpcShopSlotReleaseListener(rig.Comp.ZoneInstancing.Pool, tracker, rig.Comp.ShopRequestCache,
                rig.Comp.NpcShop);

            // Act
            Assert.DoesNotThrow(() => listener.BeforeRelease(new EntityID(999999u)));

            // Assert
            Assert.IsTrue(tracker.IsActive(shopper));
        }

        [Test]
        public void test_npc_shop_slot_release_listener_rejects_null_arguments()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            ZoneSlotPool pool = rig.Comp.ZoneInstancing.Pool;
            NpcInteractionSessionTracker tracker = rig.Comp.NpcInteractionSessions;
            ShopRequestCache cache = rig.Comp.ShopRequestCache;
            NpcShopService shop = rig.Comp.NpcShop;

            // Act / Assert
            Assert.Throws<ArgumentNullException>(() => new NpcShopSlotReleaseListener(null, tracker, cache, shop));
            Assert.Throws<ArgumentNullException>(() => new NpcShopSlotReleaseListener(pool, null, cache, shop));
            Assert.Throws<ArgumentNullException>(() => new NpcShopSlotReleaseListener(pool, tracker, null, shop));
            Assert.Throws<ArgumentNullException>(() => new NpcShopSlotReleaseListener(pool, tracker, cache, null));
            Action<CharacterID> noop = _ => { };
            Assert.Throws<ArgumentNullException>(() => new NpcShopSlotReleaseListener(pool, null, noop, noop));
            Assert.Throws<ArgumentNullException>(() => new NpcShopSlotReleaseListener(pool, noop, null, noop));
            Assert.Throws<ArgumentNullException>(() => new NpcShopSlotReleaseListener(pool, noop, noop, null));
        }

        [Test]
        public void test_npc_shop_slot_release_listener_a_throwing_callee_is_logged_and_the_others_still_run()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID player = AddPlayer(rig, out CharacterID character);
            var calls = new List<string>();
            var listener = new NpcShopSlotReleaseListener(rig.Comp.ZoneInstancing.Pool,
                id => calls.Add("tracker"),
                id => throw new InvalidOperationException("cache broke"),
                id => calls.Add("service:" + (id == character)));
            LogAssert.Expect(LogType.Error, new Regex(@"\[NpcShopSlotReleaseListener\] cache NotifySessionEnded failed"));

            // Act
            Assert.DoesNotThrow(() => listener.BeforeRelease(player));

            // Assert
            CollectionAssert.AreEqual(new[] { "tracker", "service:True" }, calls);
        }

        [Test]
        public void test_npc_shop_composition_without_a_zone_definition_rejects_opens()
        {
            // Arrange: no TownHubQueryOverride and no definition slot (test compositions): an empty slot is queried
            var rig = new NavCompositionRig();
            _rigs.Add(rig);
            rig.Start();
            Assert.IsTrue(rig.Comp.IsTickRunning);
            AddPlayer(rig, out CharacterID character);
            LogAssert.Expect(LogType.Error, new Regex("TownHubQueryNoDefinition"));

            // Act
            NpcInteractionOpenResult result = rig.Comp.NpcInteractionSessions.Open(character, NPC_ID);

            // Assert
            Assert.AreEqual(NpcInteractionOpenResult.RejectedNotInTownHub, result);
            Assert.IsFalse(rig.Comp.NpcInteractionSessions.IsActive(character));
        }

        [Test]
        public void test_npc_shop_composition_open_clears_the_characters_cache_entries()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            AddPlayer(rig, out CharacterID character);
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ShopRequestCache, character));

            // Act
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened,
                rig.Comp.NpcInteractionSessions.Open(character, NPC_ID));

            // Assert
            Assert.AreEqual(ShopRequestBeginResult.New, Begin(rig.Comp.ShopRequestCache, character),
                "SessionOpened → ClearCharacter (the client's counter restarts)");
        }

        [Test]
        public void test_npc_shop_composition_session_lifetime_is_the_session_ttl_on_the_clock_seam()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            AddPlayer(rig, out CharacterID character);
            NpcInteractionSessionTracker tracker = rig.Comp.NpcInteractionSessions;
            Assert.AreEqual(NpcInteractionOpenResult.NPCInteractionOpened, tracker.Open(character, NPC_ID));

            // Act / Assert
            _now = CommitBeforeBroadcastSequencer.SESSION_TTL_SECONDS - 0.5;
            Assert.IsTrue(tracker.IsActive(character), "active before the TTL");
            _now = CommitBeforeBroadcastSequencer.SESSION_TTL_SECONDS;
            Assert.IsFalse(tracker.IsActive(character), "expired at the TTL");
        }

        // ---- AC-4: reconciliation ----

        [Test]
        public void test_npc_shop_composition_reconciler_uses_the_shop_in_flight_set()
        {
            // Arrange / Act
            NavCompositionRig rig = StartedRig();
            PendingPurchaseReconciler reconciler = rig.Comp.ZoneInstancing.Admission.Reconciler;

            // Assert
            Assert.IsNotNull(reconciler, "the production store has purchases, so the zone reconciles");
            Assert.AreSame(rig.Comp.ShopPurchasesInFlight, reconciler.InFlightQuery, "not NoPurchaseInFlight");
            Assert.AreSame(rig.Comp.ShopPurchasesInFlight, FieldNamed(rig.Comp.NpcShop, "_inFlight"),
                "the service fills the set the reconciler reads");
        }

        // ---- AC-5: one shared tracker ----

        [Test]
        public void test_npc_shop_composition_one_tracker_shared_by_the_shop_and_the_listener()
        {
            // Arrange / Act
            NavCompositionRig rig = StartedRig();
            NpcInteractionSessionTracker tracker = rig.Comp.NpcInteractionSessions;

            // Assert
            Assert.AreSame(tracker, FieldNamed(rig.Comp.NpcShop, "_sessions"));
            Assert.AreSame(rig.Comp.ShopRequestCache, FieldNamed(rig.Comp.NpcShop, "_cache"));
        }
    }
}
#endif
