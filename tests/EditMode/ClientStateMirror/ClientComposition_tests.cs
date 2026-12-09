using System;
using System.Collections.Generic;
using System.Text;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Composition;
using IronGrind.Client.Mirrors;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.PartySystem;
using IronGrind.SkillSystem;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>Client State Mirror Story 012: the pure client composition builder (dispatcher, mirrors, senders, tick order, dispose).</summary>
    [TestFixture]
    internal sealed class ClientComposition_Tests
    {
        private const uint LOCAL_ID = 7u;
        private const uint OTHER_ID = 9u;
        private const uint SERVER_TICK = 500u;
        private const byte WARRIOR = 1;
        private const byte UNKNOWN_CLASS = 99;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        private sealed class FakeTransport : IZoneClientTransport
        {
            public IZoneClientTransportListener Listener;
            public void SetListener(IZoneClientTransportListener listener) { Listener = listener; }
            public void Start(string host, ushort port) { }
            public void Stop() { }
            public void Send(ReadOnlySpan<byte> message) { }
        }

        private sealed class FakeLogin : IZoneLoginService
        {
            private readonly Queue<Action<LoginResponse>> _pending = new Queue<Action<LoginResponse>>();
            public void Login(string username, string password, byte[] token, Action<LoginResponse> onDone) { _pending.Enqueue(onDone); }
            public void Complete() { _pending.Dequeue()(LoginResponse.ForSuccess((byte[])Token.Clone(), new CharacterID(7u), new ZoneID(3u), 7777)); }
        }

        private sealed class FakeClock : IClientSessionClock
        {
            public double Now { get; set; }
        }

        private sealed class FakeSkillCatalog : ISkillCatalog
        {
            public bool TryGetSkill(SkillID id, out SkillCatalogEntry entry)
            {
                entry = default;
                return false;
            }
        }

        private sealed class FakeClasses : IClassRegistry
        {
            public readonly List<SkillID> Skills = new List<SkillID> { new SkillID(101u), new SkillID(102u), new SkillID(103u) };

            public bool TryGetClass(byte classType, out ClassDefinition definition)
            {
                definition = default;
                return classType == WARRIOR;
            }

            public IReadOnlyList<SkillID> GetClassSkills(byte classType) => classType == WARRIOR ? Skills : new List<SkillID>();
        }

        private sealed class FakeItems : IItemDatabase
        {
            public int Subscribers;
            public bool Ready { get; set; } = true;

            public bool IsReady => Ready;

            public event Action OnDatabaseReady
            {
                add { Subscribers++; }
                remove { Subscribers--; }
            }

            public ItemDefinition GetItem(ItemID id) => null;

            public bool TryGetItem(ItemID id, out ItemDefinition item)
            {
                item = null;
                return false;
            }

            public IReadOnlyList<ItemDefinition> GetItemsByCategory(ItemCategory category) => Array.Empty<ItemDefinition>();
        }

        private FakeTransport _transport;
        private FakeLogin _login;
        private ClientZoneSession _session;
        private FakeClock _clock;
        private FakeClasses _classes;
        private FakeItems _items;
        private ClientComposition _comp;

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _login = new FakeLogin();
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, new FakeClock(), null);
            _clock = new FakeClock { Now = 0.0 };
            _classes = new FakeClasses();
            _items = new FakeItems();
            _comp = Build(WARRIOR);
        }

        [TearDown]
        public void TearDown()
        {
            _comp?.Dispose();
        }

        private ClientComposition Build(byte classType)
            => new ClientComposition(_session, _clock, new FakeSkillCatalog(), _classes, _items, classType);

        // ---------- builders ----------

        private static EntityState Player(uint id)
            => EntityState.CreatePlayer(new EntityID(id), 0, 0, 0, 0, 0, 0, 32767, 50, 100, false, false, 0, 0,
                "P" + id, 1, 10, 20, 0, false, 0u);

        private static byte[] Identity(uint id)
        {
            var message = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, SERVER_TICK));
            LocalPlayerIdentityCodec.WriteBody(message.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(id)));
            return message;
        }

        private static byte[] Fragment(params EntityState[] entries)
        {
            var payload = new byte[1024];
            int length = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                length += EntityStateCodec.WriteBody(payload.AsSpan(length), entries[i]);
            }

            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 2u, SERVER_TICK));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0),
                payload.AsSpan(0, length));
            return message;
        }

        private void Enter()
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            _transport.Listener.OnConnected();
            _transport.Listener.OnMessageReceived(Identity(LOCAL_ID));
            _transport.Listener.OnMessageReceived(Fragment(Player(LOCAL_ID), Player(OTHER_ID)));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
        }

        private static byte[] ChatBody(uint senderId, string name, string text)
        {
            var body = new byte[PartyChatMessage.MaxBodySize];
            Assert.That(PartyChatMessage.TryWrite(senderId, name, Encoding.UTF8.GetBytes(text), body, out int written), Is.True);
            return body.AsSpan(0, written).ToArray();
        }

        private void Receive(ushort typeId, uint tick, byte[] body)
        {
            var message = new byte[ENVELOPE + body.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(typeId, 3u, tick));
            body.CopyTo(message.AsSpan(ENVELOPE));
            _transport.Listener.OnMessageReceived(message);
        }

        private void ReceiveChat(uint senderId, string name, string text)
            => Receive(PartyChatMessage.MessageTypeId, SERVER_TICK, ChatBody(senderId, name, text));

        // ---------- construction ----------

        [Test]
        public void test_composition_builds_every_object_non_null()
        {
            Assert.That(_comp.Dispatcher, Is.Not.Null);
            Assert.That(_comp.SkillCatalog, Is.Not.Null);
            Assert.That(_comp.BindingMenuCatalog, Is.Not.Null);
            Assert.That(_comp.Presentation, Is.Not.Null);
            Assert.That(_comp.TargetSelection, Is.Not.Null);
            Assert.That(_comp.TickClock, Is.Not.Null);
            Assert.That(_comp.MpBarFlash, Is.Not.Null);
            Assert.That(_comp.ReduceMotion, Is.Not.Null);
            Assert.That(_comp.SkillCastSender, Is.Not.Null);
            Assert.That(_comp.UseItemSender, Is.Not.Null);
            Assert.That(_comp.TargetSender, Is.Not.Null);
            Assert.That(_comp.AutoAttackSender, Is.Not.Null);
            Assert.That(_comp.LayoutSender, Is.Not.Null);
            Assert.That(_comp.Potions, Is.Not.Null);
            Assert.That(_comp.Resources, Is.Not.Null);
            Assert.That(_comp.Targets, Is.Not.Null);
            Assert.That(_comp.AutoAttack, Is.Not.Null);
            Assert.That(_comp.Skills, Is.Not.Null);
            Assert.That(_comp.Layout, Is.Not.Null);
            Assert.That(_comp.Inventory, Is.Not.Null);
            Assert.That(_comp.Death, Is.Not.Null);
            Assert.That(_comp.Party, Is.Not.Null);
            Assert.That(_comp.Chat, Is.Not.Null);
        }

        [Test]
        public void test_composition_class_skills_come_from_the_local_class_type()
        {
            Assert.That(_comp.BindingMenuCatalog.ClassSkills, Is.EqualTo(_classes.Skills));
        }

        [Test]
        public void test_composition_unknown_class_does_not_throw_and_has_no_class_skills()
        {
            ClientComposition other = null;

            Assert.DoesNotThrow(() => other = Build(UNKNOWN_CLASS));

            Assert.That(other.BindingMenuCatalog.ClassSkills.Count, Is.EqualTo(0));
            other.Dispose();
        }

        [Test]
        public void test_composition_constructor_rejects_null_arguments()
        {
            var skills = new FakeSkillCatalog();
            Assert.Throws<ArgumentNullException>(() => new ClientComposition(null, _clock, skills, _classes, _items, WARRIOR));
            Assert.Throws<ArgumentNullException>(() => new ClientComposition(_session, null, skills, _classes, _items, WARRIOR));
            Assert.Throws<ArgumentNullException>(() => new ClientComposition(_session, _clock, null, _classes, _items, WARRIOR));
            Assert.Throws<ArgumentNullException>(() => new ClientComposition(_session, _clock, skills, null, _items, WARRIOR));
            Assert.Throws<ArgumentNullException>(() => new ClientComposition(_session, _clock, skills, _classes, null, WARRIOR));
        }

        [Test]
        public void test_composition_wire_presenter_rejects_null()
        {
            Assert.Throws<ArgumentNullException>(() => _comp.WirePresenter(null));
        }

        // ---------- dispatch ----------

        [Test]
        public void test_composition_accepted_message_reaches_mirror_only_after_tick()
        {
            Enter();

            ReceiveChat(OTHER_ID, "Bob", "pull now");

            Assert.That(_comp.Dispatcher.QueuedCount, Is.EqualTo(1));
            Assert.That(_comp.Chat.Count, Is.EqualTo(0));

            _comp.Tick(TICK_DELTA);

            Assert.That(_comp.Dispatcher.QueuedCount, Is.EqualTo(0));
            Assert.That(_comp.Chat.Count, Is.EqualTo(1));
            Assert.That(_comp.Chat.GetLine(0).Text, Is.EqualTo("pull now"));
        }

        [Test]
        public void test_composition_registers_the_three_chat_handlers()
        {
            Enter();

            Receive(PartyChatMessage.MessageTypeId, SERVER_TICK, ChatBody(OTHER_ID, "Bob", "a"));
            Receive(PartyChatRejected.MessageTypeId, SERVER_TICK, new byte[PartyChatRejected.BodySize]);
            Receive(PartyChatThrottled.MessageTypeId, SERVER_TICK, new byte[PartyChatThrottled.BodySize]);

            Assert.That(_comp.Dispatcher.QueuedCount, Is.EqualTo(3));
            Assert.That(_comp.Dispatcher.UnhandledCount, Is.EqualTo(0));
        }

        [Test]
        public void test_composition_zone_exit_reaches_chat_listener()
        {
            Enter();
            _comp.Chat.AddOwnLine("hi");
            Assert.That(_comp.Chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sending));

            _comp.Dispatcher.OnZoneExit();

            Assert.That(_comp.Chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Failed));
        }

        [Test]
        public void test_composition_tick_drains_before_chat_tick()
        {
            Enter();
            _comp.Chat.AddOwnLine("hi");
            ReceiveChat(LOCAL_ID, "Me", "hi");
            _clock.Now = ClientChatState.OWN_LINE_ECHO_TIMEOUT_SECONDS + 1.0;

            _comp.Tick(TICK_DELTA);

            Assert.That(_comp.Chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sent));
        }

        [Test]
        public void test_composition_tick_before_entry_and_after_dispose_does_not_throw()
        {
            Assert.DoesNotThrow(() => _comp.Tick(TICK_DELTA));
            _comp.Dispose();
            Assert.DoesNotThrow(() => _comp.Tick(TICK_DELTA));
        }

        // ---------- clock and sinks ----------

        [Test]
        public void test_composition_session_tick_clock_returns_last_server_tick()
        {
            Enter();
            Assert.That(_comp.TickClock.CurrentTick, Is.EqualTo(_session.LastServerTick));

            Receive(PartyChatMessage.MessageTypeId, 777u, ChatBody(OTHER_ID, "Bob", "x"));

            Assert.That(_comp.TickClock.CurrentTick, Is.EqualTo(777u));
            Assert.That(_comp.TickClock.CurrentTick, Is.EqualTo(_session.LastServerTick));
        }

        [Test]
        public void test_composition_session_tick_clock_advances_with_the_injected_clock()
        {
            // Arrange (Story 013): the composition must hand its own clock to the tick clock.
            const uint ELAPSED_TICKS = 5u;
            Enter();
            uint entryTick = _comp.TickClock.CurrentTick;
            Assert.That(entryTick, Is.EqualTo(SERVER_TICK));

            // Act: only the composition's clock moves (the session's own clock is a separate fake).
            _clock.Now += ELAPSED_TICKS / (double)NgoSharedSettings.TICK_RATE + 1e-9;

            // Assert
            Assert.That(_comp.TickClock.CurrentTick, Is.EqualTo(SERVER_TICK + ELAPSED_TICKS));
        }

        [Test]
        public void test_composition_placeholder_sinks_are_safe()
        {
            Assert.That(_comp.ReduceMotion.IsReduceMotionOn, Is.False);
            Assert.DoesNotThrow(() => _comp.MpBarFlash.FlashMpBar(300));
        }

        // ---------- message builders (story 012 review tests) ----------

        private const float TICK_DELTA = 0.016f;
        private const uint MOB_ID = 20u;
        private const uint SKILL_ID = 101u;
        private const uint POTION_ID = 5u;

        private static byte[] SelfResourceBody(int hp, int maxHp, int mp, int maxMp)
        {
            var body = new byte[SelfResourceUpdate.BodySize];
            BatchSubMessageCodec.WriteSelfResourceUpdateBody(body, new SelfResourceUpdate(hp, maxHp, mp, maxMp));
            return body;
        }

        private static byte[] CycleBody(uint entityId, ushort timer)
        {
            var full = new byte[CycleTimerBroadcast.BatchSize];
            BatchSubMessageCodec.WriteCycleTimerBroadcast(full, new CycleTimerBroadcast(new EntityID(entityId), timer));
            return full.AsSpan(BatchSubMessageFraming.SubMessageHeaderSize).ToArray();
        }

        private static byte[] DeathBody(uint entityId)
        {
            var body = new byte[DeathStateEntered.BodySize];
            DeathStateEnteredCodec.WriteBody(body, entityId, 5);
            return body;
        }

        private static byte[] RespawnBody(uint entityId)
        {
            var body = new byte[RespawnConfirmed.BodySize];
            RespawnConfirmedCodec.WriteBody(body, entityId);
            return body;
        }

        private static byte[] PartyBody()
        {
            var body = new byte[PartyStateUpdate.BodySize];
            var update = new PartyStateUpdate(77u, 1u, false, 2, 0, 0,
                new PartyMemberSlot(1u, LOCAL_ID, 1, PartyMemberStatus.Online, true),
                new PartyMemberSlot(2u, OTHER_ID, 1, PartyMemberStatus.Online, true), default, default);
            Assert.That(update.Write(body), Is.True);
            return body;
        }

        private static byte[] CooldownBody(uint skillId, uint expiry)
        {
            var body = new byte[SkillCooldownUpdate.BodySize];
            SkillCooldownUpdateCodec.WriteBody(body, new SkillCooldownUpdate(skillId, expiry));
            return body;
        }

        private static byte[] CastRejectedBody(uint casterId)
        {
            var body = new byte[SkillCastResult.BodySize];
            SkillCastResultCodec.WriteBody(body, SkillCastResult.Rejected(SKILL_ID, casterId, 0u, (byte)3));
            return body;
        }

        private static byte[] LayoutBody()
        {
            var layout = new ActionBarLayout(new ActionSlot(ActionSlotKind.Skill, SKILL_ID), default, default, default,
                default, default, default, default, true);
            var body = new byte[ActionBarLayout.BODY_SIZE];
            ActionBarLayoutBodyCodec.Write(body, in layout);
            return body;
        }

        private static byte[] SlotUpdateBody(byte slot, uint item, int quantity)
        {
            var entries = new[] { new InventorySlotEntry(slot, new ItemID(item), quantity, 0) };
            var body = new byte[InventorySlotUpdate.GetBodySize(1)];
            InventorySlotUpdateCodec.WriteBody(body, entries);
            return body;
        }

        private static byte[] FullSyncBody(byte slot, uint item, int quantity)
        {
            var entries = new InventorySlotEntry[InventoryConstants.INVENTORY_SLOT_COUNT];
            for (int i = 0; i < entries.Length; i++) entries[i] = new InventorySlotEntry((byte)i, ItemID.None, 0, 0);
            entries[slot] = new InventorySlotEntry(slot, new ItemID(item), quantity, 0);
            var body = new byte[InventoryFullSync.BodySize];
            InventoryFullSyncCodec.WriteBody(body, entries);
            return body;
        }

        private static byte[] EntityDiedBody(uint id)
        {
            var body = new byte[EntityDied.BodySize];
            EntityDiedCodec.WriteBody(body, id);
            return body;
        }

        private static byte[] JoinedBody(uint id)
        {
            var body = new byte[PlayerJoinedZone.MaxBodySize];
            int n = PlayerJoinedZoneCodec.WriteBody(body, new PlayerJoinedZone(new EntityID(id), "Zed", 5, 0, 0, 0));
            return body.AsSpan(0, n).ToArray();
        }

        private void Deliver(ushort typeId, byte[] body)
        {
            Receive(typeId, SERVER_TICK, body);
            _comp.Tick(TICK_DELTA);
        }

        // ---------- every registration ----------

        private static ushort[] RegisteredIds() => new ushort[]
        {
            SelfResourceUpdate.MessageTypeId, PlayerJoinedZone.MessageTypeId, PlayerLeftZone.MessageTypeId,
            EntityDied.MessageTypeId, CycleTimerBroadcast.MessageTypeId, SkillCooldownSnapshot.MessageTypeId,
            SkillUnlockNotification.MessageTypeId, SkillCastResult.MessageTypeId, SkillCooldownUpdate.MessageTypeId,
            ActionBarLayoutMessage.MessageTypeId, InventoryFullSync.MessageTypeId, InventorySlotUpdate.MessageTypeId,
            UseItemResult.MessageTypeId, UseItemRejected.MessageTypeId, DeathStateEntered.MessageTypeId,
            RespawnConfirmed.MessageTypeId, PartyStateUpdate.MessageTypeId, PartyDisbanded.MessageTypeId,
            PartyMemberHealthUpdate.MessageTypeId, PartyInviteReceived.MessageTypeId, PartyChatMessage.MessageTypeId,
            PartyChatRejected.MessageTypeId, PartyChatThrottled.MessageTypeId,
        };

        [Test]
        public void test_composition_registration_table_has_23_distinct_ids()
        {
            Assert.That(RegisteredIds().Length, Is.EqualTo(23));
            Assert.That(new HashSet<ushort>(RegisteredIds()).Count, Is.EqualTo(23));
        }

        // A zero-length body does not mask a missing registration: ClientMessageDispatcher.Accept counts a type with no
        // handler as Unhandled before it looks at the body, while a registered type is queued and the mirror handler
        // treats the malformed body as "warn once and return" (no throw, so HandlerErrorCount stays 0).
        [TestCaseSource(nameof(RegisteredIds))]
        public void test_composition_registered_id_is_not_unhandled(ushort typeId)
        {
            _comp.Dispatcher.Accept(typeId, SERVER_TICK, ReadOnlySpan<byte>.Empty);
            Assert.That(_comp.Dispatcher.QueuedCount, Is.EqualTo(1));

            _comp.Dispatcher.Drain();

            Assert.That(_comp.Dispatcher.UnhandledCount, Is.EqualTo(0));
            Assert.That(_comp.Dispatcher.HandlerErrorCount, Is.EqualTo(0));
        }

        [Test]
        public void test_composition_unregistered_id_is_counted_unhandled_control()
        {
            _comp.Dispatcher.Accept(LocalPlayerIdentity.MessageTypeId, SERVER_TICK, ReadOnlySpan<byte>.Empty);

            Assert.That(_comp.Dispatcher.UnhandledCount, Is.EqualTo(1));
            Assert.That(_comp.Dispatcher.QueuedCount, Is.EqualTo(0));
        }

        // ---------- right handler on the right id ----------

        [Test]
        public void test_composition_self_resource_update_sets_resources()
        {
            Enter();
            Deliver(SelfResourceUpdate.MessageTypeId, SelfResourceBody(30, 90, 4, 12));

            Assert.That(_comp.Resources.CurrentHP, Is.EqualTo(30));
            Assert.That(_comp.Resources.MaxHP, Is.EqualTo(90));
            Assert.That(_comp.Resources.CurrentMP, Is.EqualTo(4));
            Assert.That(_comp.Resources.MaxMP, Is.EqualTo(12));
        }

        [Test]
        public void test_composition_death_and_respawn_messages_drive_death_state()
        {
            Enter();
            Deliver(DeathStateEntered.MessageTypeId, DeathBody(LOCAL_ID));
            Assert.That(_comp.Death.IsDead, Is.True);
            Assert.That(_comp.Death.IsDeadOrRespawning, Is.True);

            Deliver(RespawnConfirmed.MessageTypeId, RespawnBody(LOCAL_ID));

            Assert.That(_comp.Death.IsDead, Is.False);
            Assert.That(_comp.Death.IsDeadOrRespawning, Is.True);
        }

        [Test]
        public void test_composition_party_state_update_creates_party()
        {
            Enter();
            Deliver(PartyStateUpdate.MessageTypeId, PartyBody());

            Assert.That(_comp.Party.HasParty, Is.True);
            Assert.That(_comp.Party.Party.PartyId, Is.EqualTo(77u));
            Assert.That(_comp.Party.IsInParty, Is.True);
        }

        [Test]
        public void test_composition_skill_cooldown_update_sets_skill_cooldown()
        {
            Enter();
            Deliver(SkillCooldownUpdate.MessageTypeId, CooldownBody(SKILL_ID, 900u));

            Assert.That(_comp.Skills.HasCooldownData(new SkillID(SKILL_ID)), Is.True);
            Assert.That(_comp.Skills.GetCooldownExpiryTick(new SkillID(SKILL_ID)), Is.EqualTo(900u));
        }

        [Test]
        public void test_composition_skill_cast_result_raises_local_cast_result()
        {
            Enter();
            int raised = 0;
            SkillID seen = default;
            _comp.Skills.LocalCastResult += (id, accepted, code) => { raised++; seen = id; };

            Deliver(SkillCastResult.MessageTypeId, CastRejectedBody(LOCAL_ID));

            Assert.That(raised, Is.EqualTo(1));
            Assert.That(seen, Is.EqualTo(new SkillID(SKILL_ID)));
        }

        [Test]
        public void test_composition_action_bar_layout_message_sets_layout()
        {
            Enter();
            Deliver(ActionBarLayoutMessage.MessageTypeId, LayoutBody());

            Assert.That(_comp.Layout.Layout[0].Kind, Is.EqualTo(ActionSlotKind.Skill));
            Assert.That(_comp.Layout.Layout[0].Id, Is.EqualTo(SKILL_ID));
            Assert.That(_comp.Layout.Layout.BarIsExpanded, Is.True);
        }

        [Test]
        public void test_composition_inventory_full_sync_and_slot_update_set_bag()
        {
            Enter();
            Deliver(InventoryFullSync.MessageTypeId, FullSyncBody(2, POTION_ID, 4));
            Assert.That(_comp.Inventory.GetBagTotal(new ItemID(POTION_ID)), Is.EqualTo(4));

            Deliver(InventorySlotUpdate.MessageTypeId, SlotUpdateBody(3, POTION_ID, 6));

            Assert.That(_comp.Inventory.GetBagTotal(new ItemID(POTION_ID)), Is.EqualTo(10));
        }

        [Test]
        public void test_composition_cycle_timer_broadcast_sets_auto_attack_in_combat()
        {
            Enter();
            Assert.That(_comp.AutoAttack.IsInCombat, Is.False);

            Deliver(CycleTimerBroadcast.MessageTypeId, CycleBody(LOCAL_ID, 5));

            Assert.That(_comp.AutoAttack.IsInCombat, Is.True);
        }

        [Test]
        public void test_composition_entity_died_clears_hostile_target()
        {
            Enter();
            _comp.TargetSender.SendSetTarget(MOB_ID);
            Assert.That(_comp.Targets.HostileTargetId, Is.EqualTo(MOB_ID));

            Deliver(EntityDied.MessageTypeId, EntityDiedBody(MOB_ID));

            Assert.That(_comp.Targets.HostileTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_composition_player_joined_zone_makes_player_a_friendly_target()
        {
            Enter();
            Deliver(PlayerJoinedZone.MessageTypeId, JoinedBody(50u));

            _comp.TargetSender.SendSetTarget(50u);

            Assert.That(_comp.Targets.FriendlyTargetId, Is.EqualTo(50u));
            Assert.That(_comp.Targets.HostileTargetId, Is.EqualTo(0u));
        }

        // ---------- zone exit fan-out ----------

        [Test]
        public void test_composition_zone_exit_resets_every_listener()
        {
            Enter();
            _comp.Chat.AddOwnLine("hi");
            _comp.TargetSender.SendSetTarget(MOB_ID);
            Receive(SelfResourceUpdate.MessageTypeId, SERVER_TICK, SelfResourceBody(30, 90, 4, 12));
            Receive(DeathStateEntered.MessageTypeId, SERVER_TICK, DeathBody(LOCAL_ID));
            Receive(PartyStateUpdate.MessageTypeId, SERVER_TICK, PartyBody());
            Receive(InventorySlotUpdate.MessageTypeId, SERVER_TICK, SlotUpdateBody(0, POTION_ID, 3));
            Receive(SkillCooldownUpdate.MessageTypeId, SERVER_TICK, CooldownBody(SKILL_ID, 900u));
            Receive(CycleTimerBroadcast.MessageTypeId, SERVER_TICK, CycleBody(LOCAL_ID, 5));
            _comp.Tick(TICK_DELTA);
            Assert.That(_comp.Resources.CurrentHP, Is.EqualTo(30));
            Assert.That(_comp.Death.IsDead, Is.True);
            Assert.That(_comp.Party.HasParty, Is.True);
            Assert.That(_comp.Inventory.GetBagTotal(new ItemID(POTION_ID)), Is.EqualTo(3));
            Assert.That(_comp.Skills.HasCooldownData(new SkillID(SKILL_ID)), Is.True);
            Assert.That(_comp.AutoAttack.IsInCombat, Is.True);
            Assert.That(_comp.Targets.HostileTargetId, Is.EqualTo(MOB_ID));

            _comp.Dispatcher.OnZoneExit();

            Assert.That(_comp.Resources.CurrentHP, Is.EqualTo(0));
            Assert.That(_comp.Resources.MaxHP, Is.EqualTo(0));
            Assert.That(_comp.Death.IsDead, Is.False);
            Assert.That(_comp.Death.IsDeadOrRespawning, Is.False);
            Assert.That(_comp.Party.HasParty, Is.False);
            Assert.That(_comp.Inventory.GetBagTotal(new ItemID(POTION_ID)), Is.EqualTo(0));
            Assert.That(_comp.Skills.HasCooldownData(new SkillID(SKILL_ID)), Is.False);
            Assert.That(_comp.AutoAttack.IsInCombat, Is.False);
            Assert.That(_comp.Targets.HostileTargetId, Is.EqualTo(0u));
            Assert.That(_comp.Chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Failed));
        }

        // ---------- tick order ----------

        // FINDING 4a: a Failed own line CAN become Sent on a later echo (the timed-out wait entry stays in the queue and
        // OnPartyChatMessage still matches it), so the final state alone cannot tell the two orders apart. Changed
        // events can: drain-then-tick gives one event (Sent); tick-then-drain would give two (Failed, then Sent).
        [Test]
        public void test_composition_tick_drain_before_chat_tick_raises_one_changed_event()
        {
            Enter();
            _comp.Chat.AddOwnLine("hi");
            int changed = 0;
            _comp.Chat.Changed += () => changed++;
            ReceiveChat(LOCAL_ID, "Me", "hi");
            _clock.Now = ClientChatState.OWN_LINE_ECHO_TIMEOUT_SECONDS + 1.0;

            _comp.Tick(TICK_DELTA);

            Assert.That(_comp.Chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sent));
            Assert.That(changed, Is.EqualTo(1));
        }

        // FINDING 4b: no observable difference exists. RespawnConfirmed stamps the clock at drain time, so a Tick in the
        // same frame sees 0 s elapsed in either order, and a Tick before the drain has no pending window to end. This is
        // the closest meaningful test: a stale (long past) clock does not end the block in the frame it starts.
        [Test]
        public void test_composition_respawn_block_starts_at_drain_time_not_at_clock_zero()
        {
            Enter();
            Deliver(DeathStateEntered.MessageTypeId, DeathBody(LOCAL_ID));
            _clock.Now = 1000.0;

            Deliver(RespawnConfirmed.MessageTypeId, RespawnBody(LOCAL_ID));
            Assert.That(_comp.Death.IsDeadOrRespawning, Is.True);

            _clock.Now = 1000.0 + ClientDeathStateMirror.RESPAWN_INPUT_BLOCK_SECONDS;
            _comp.Tick(TICK_DELTA);

            Assert.That(_comp.Death.IsDeadOrRespawning, Is.False);
        }

        // ---------- dispose and rebuild ----------

        [Test]
        public void test_composition_after_dispose_snapshot_does_not_reach_mirrors()
        {
            _comp.Dispose();

            Enter();

            Assert.That(_comp.Resources.CurrentHP, Is.EqualTo(0));
            Assert.That(_comp.Resources.MaxHP, Is.EqualTo(0));
        }

        [Test]
        public void test_composition_after_dispose_session_does_not_forward_messages()
        {
            _comp.Dispose();
            Enter();

            ReceiveChat(OTHER_ID, "Bob", "x");

            Assert.That(_comp.Dispatcher.QueuedCount, Is.EqualTo(0));
        }

        [Test]
        public void test_composition_after_dispose_tick_changes_nothing()
        {
            Enter();
            ReceiveChat(OTHER_ID, "Bob", "x");
            Assert.That(_comp.Dispatcher.QueuedCount, Is.EqualTo(1));
            _comp.Dispose();

            _comp.Tick(TICK_DELTA);

            Assert.That(_comp.Dispatcher.QueuedCount, Is.EqualTo(1));
            Assert.That(_comp.Chat.Count, Is.EqualTo(0));
        }

        [Test]
        public void test_composition_rebuild_on_same_session_reaches_new_mirrors_only()
        {
            ClientComposition first = _comp;
            first.Dispose();
            ClientComposition second = Build(WARRIOR);
            _comp = second;

            Enter();
            ReceiveChat(OTHER_ID, "Bob", "x");
            second.Tick(TICK_DELTA);
            first.Tick(TICK_DELTA);

            Assert.That(second.Resources.CurrentHP, Is.EqualTo(50));
            Assert.That(second.Chat.Count, Is.EqualTo(1));
            Assert.That(first.Dispatcher.QueuedCount, Is.EqualTo(0));
            Assert.That(first.Chat.Count, Is.EqualTo(0));
            Assert.That(first.Resources.CurrentHP, Is.EqualTo(0));
            second.Dispose();
        }

        // ---------- dispose ----------

        [Test]
        public void test_composition_dispose_is_idempotent_and_disposes_both_catalogs()
        {
            _comp.Dispose();
            _items.Ready = false;
            _items.Subscribers = 0;
            ClientComposition notReady = Build(WARRIOR);
            int subscribed = _items.Subscribers;

            notReady.Dispose();
            int afterFirst = _items.Subscribers;
            Assert.DoesNotThrow(() => notReady.Dispose());

            Assert.That(subscribed, Is.GreaterThan(0));
            Assert.That(afterFirst, Is.EqualTo(0));
            Assert.That(_items.Subscribers, Is.EqualTo(0));
            _comp = null;
        }
    }
}
