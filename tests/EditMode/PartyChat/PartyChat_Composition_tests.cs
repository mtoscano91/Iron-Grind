#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.NpcInteraction;
using IronGrind.PartySystem;
using IronGrind.ServerLogic.PartyChat;
using IronGrind.ServerLogic.PartySystem;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.Tests.EditMode.DeathAndRespawn;
using IronGrind.Tests.EditMode.Navigation;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.PartyChat
{
    /// <summary>
    /// Party Chat Story 006 (TR-pc-006): the chat service composed into the zone server. AC-1 registration and the
    /// request-to-message path, AC-2 composition and defaults, AC-3 the slot-release listener, AC-4 the unlimited
    /// guard-chain tag, AC-5 the 386-byte bound.
    /// </summary>
    [TestFixture]
    internal sealed class PartyChat_Composition_Tests
    {
        private const uint CLIENT_A = 1u;
        private const uint CLIENT_B = 2u;
        private const uint FIRST_TICK = 100u;
        private const uint FIRST_ZONE_CHARACTER = 9500u;
        private const uint ACCOUNT_OFFSET = 70000u;
        private const uint UNKNOWN_ENTITY_RAW = 0x00FFFFFFu;
        private const int PARTY_CHAT_TAG_VALUE = 18;
        private const int MAX_BODY_BYTES = 386;
        private const int OVERSIZE_BODY_BYTES = 387;
        private const int EURO_SIGN_BYTES = 3;
        private const int EURO_SIGN_COUNT = 128; // 128 code points x 3 bytes = 384 text bytes, the maximum
        private const int OVERRIDE_RATE_MAX = 3;
        private const double OVERRIDE_WINDOW_SECONDS = 20.0;
        private const string NAME_MISSING_WARNING = "ChatSenderNameMissing";

        private readonly List<NavCompositionRig> _rigs = new List<NavCompositionRig>();
        private uint _nextCharacter;
        private double _now;

        [SetUp]
        public void SetUp()
        {
            _nextCharacter = FIRST_ZONE_CHARACTER;
            _now = 0.0;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (NavCompositionRig rig in _rigs) rig.Destroy();
            _rigs.Clear();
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

        private sealed class FakeNames : ICharacterNameLookup
        {
            public bool TryGetCharacterName(CharacterID id, out string name)
            {
                name = "Name" + id.RawValue;
                return true;
            }
        }

        private sealed class FakeClients : IPartyClientResolver
        {
            public bool TryGetClient(CharacterID character, out uint clientId)
            {
                clientId = character.RawValue - InboundDispatchHarness.CharacterOf(0u).RawValue;
                return true;
            }
        }

        private sealed class RecordingOutbox : IClientMessageOutbox
        {
            public readonly List<(uint ClientId, ushort Type)> Sent = new List<(uint, ushort)>();

            public void Enqueue(uint clientId, ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
            {
                Sent.Add((clientId, messageTypeId));
            }

            public int CountOf(ushort type)
            {
                int count = 0;
                foreach ((uint _, ushort sentType) in Sent)
                {
                    if (sentType == type) count++;
                }

                return count;
            }
        }

        /// <summary>Real dispatcher and guard chain, a real registry with a two-member party, the real chat service over fakes.</summary>
        private sealed class ChatRig
        {
            public InboundDispatchHarness Harness;
            public RecordingOutbox Outbox;
            public PartyChatService Service;
            public PartyChatThrottle Throttle;
            public uint Tick = FIRST_TICK;
            public uint Sequence = 1u;
        }

        private ChatRig BuildChatRig(bool registerOnDispatcher = true)
        {
            var rig = new ChatRig { Outbox = new RecordingOutbox() };
            var registry = new PartyRegistry(PartySystemConfigValues.Defaults);
            CharacterID leader = InboundDispatchHarness.CharacterOf(CLIENT_A);
            CharacterID member = InboundDispatchHarness.CharacterOf(CLIENT_B);
            Assert.AreEqual(PartyRegistryResult.Ok, registry.RegisterPlayer(leader, InboundDispatchHarness.EntityOf(CLIENT_A), out _));
            Assert.AreEqual(PartyRegistryResult.Ok, registry.RegisterPlayer(member, InboundDispatchHarness.EntityOf(CLIENT_B), out _));
            Assert.AreEqual(PartyRegistryResult.Ok, registry.TryCreateParty(leader, out PartyID partyId));
            Assert.AreEqual(PartyRegistryResult.Ok, registry.TryAddMember(partyId, member));

            rig.Throttle = new PartyChatThrottle(() => _now, PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT,
                PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT);
            rig.Service = new PartyChatService(new PartyRegistryChatReader(registry), new FakeNames(), new FakeClients(),
                rig.Throttle, rig.Outbox);
            rig.Harness = new InboundDispatchHarness(true, null, MessageRoutingRegistry.TryGetEntry);
            if (registerOnDispatcher)
            {
                PartyChatInboundRegistration.Register(rig.Harness.Dispatcher, rig.Service);
            }

            rig.Harness.Dispatcher.Seal();
            rig.Harness.AddClient(CLIENT_A);
            rig.Harness.AddClient(CLIENT_B);
            return rig;
        }

        private static byte[] TextBody(string text)
        {
            var buffer = new byte[PartyChatRequest.MaxBodySize];
            Assert.IsTrue(PartyChatRequest.TryWrite(Encoding.UTF8.GetBytes(text), buffer, out int written));
            var body = new byte[written];
            Array.Copy(buffer, body, written);
            return body;
        }

        private static void SendChat(ChatRig rig, uint client, byte[] body)
        {
            rig.Harness.SendRequest(client, PartyChatRequest.MessageTypeId, rig.Sequence++, body);
        }

        private static PartyChatService NewServiceOverFakes()
        {
            return new PartyChatService(new PartyRegistryChatReader(new PartyRegistry(PartySystemConfigValues.Defaults)),
                new FakeNames(), new FakeClients(), new PartyChatThrottle(() => 0.0, PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT,
                    PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT), new RecordingOutbox());
        }

        private NavCompositionRig StartedRig(Action<NavCompositionRig> configure = null, bool withDeathAndRespawn = false)
        {
            var rig = new NavCompositionRig();
            _rigs.Add(rig);
            rig.Comp.TownHubQueryOverride = new TownHub();
            rig.Comp.NpcShopClockOverride = () => _now;
            if (withDeathAndRespawn)
            {
                rig.Comp.RespawnProviderOverride = new RespawnStubs.Points();
            }

            configure?.Invoke(rig);
            rig.Start();
            Assert.IsTrue(rig.Comp.IsTickRunning, "startup must reach the tick");
            return rig;
        }

        private EntityID AddPlayer(NavCompositionRig rig, out CharacterID character, out uint raw, bool inRegistry = false)
        {
            ZoneSlotPool pool = rig.Comp.ZoneInstancing.Pool;
            raw = _nextCharacter++;
            character = new CharacterID(raw);
            Assert.IsTrue(pool.TryAllocatePlayer(pool.Zone, character, new AccountID(raw + ACCOUNT_OFFSET), raw,
                out _, out EntityID player));
            Assert.IsTrue(rig.Net.Dispatcher.AddConnection(raw));
            rig.Net.ClientListener.AddClient(raw);
            rig.Comp.GuardChain.RegisterEntityOwnership(raw, player);
            rig.Comp.GuardChain.MarkSessionReady(raw);
            rig.Comp.ZoneInstancing.Directory.Add(raw, character);
            if (inRegistry)
            {
                Assert.AreEqual(PartyRegistryResult.Ok, rig.Comp.PartyRegistry.RegisterPlayer(character, player, out _));
            }

            return player;
        }

        private static object FieldNamed(object owner, string name)
        {
            Assert.IsNotNull(owner);
            FieldInfo field = owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, owner.GetType().Name + " has no field " + name);
            return field.GetValue(owner);
        }

        private static int IndexOf(IReadOnlyList<IZoneSlotReleaseListener> listeners, object target)
        {
            for (int i = 0; i < listeners.Count; i++)
            {
                if (ReferenceEquals(listeners[i], target)) return i;
            }

            return -1;
        }

        /// <summary>AC-3 order, relative: chat listener before the guard-chain authority, the authority before Combat, Combat last.</summary>
        private static void AssertReleaseOrder(NavCompositionRig rig)
        {
            var composite = (CompositeZoneSlotReleaseListener)FieldNamed(rig.Comp.ZoneInstancing.Pool, "_releaseListener");
            IReadOnlyList<IZoneSlotReleaseListener> listeners = composite.Listeners;
            int chat = IndexOf(listeners, rig.Comp.PartyChatSessionListener);
            int guardChain = IndexOf(listeners, rig.Comp.SessionAuthority);
            int combat = IndexOf(listeners, rig.Comp.AutoAttackCombat);

            Assert.GreaterOrEqual(chat, 0, "the chat listener is in the release composite");
            Assert.GreaterOrEqual(guardChain, 0, "the guard-chain authority is in the release composite");
            Assert.Less(chat, guardChain, "chat throttle state is dropped before the guard-chain removal");
            Assert.Less(guardChain, combat);
            Assert.AreEqual(listeners.Count - 1, combat, "Combat stays last");
        }

        private static void SendChatThroughZoneIntake(NavCompositionRig rig, uint client, EntityID sender, string text, uint sequence = 1u)
        {
            byte[] body = TextBody(text);
            var message = new byte[ClientEntityMessageEnvelope.WireSize + body.Length];
            var envelope = new ClientEntityMessageEnvelope(PartyChatRequest.MessageTypeId, sequence,
                rig.Comp.TickLoop.ServerTickNumber, sender.RawValue);
            MessageEnvelopeCodec.Write(message, in envelope);
            body.CopyTo(message, ClientEntityMessageEnvelope.WireSize);
            Assert.IsTrue(rig.Net.Intake.TryAccept(client, message));
        }

        private static int SentToClientOfType(NavCompositionRig rig, uint client, ushort type)
        {
            int count = 0;
            foreach ((uint to, byte[] data, NetworkChannel _) in rig.Net.Seam.Sent)
            {
                if (to == client && MessageEnvelopeCodec.TryRead(data, out ServerMessageEnvelope envelope)
                    && envelope.MessageTypeId == type)
                {
                    count++;
                }
            }

            return count;
        }

        // ---- AC-1: registration ----

        [Test]
        public void test_party_chat_registration_rejects_null_arguments()
        {
            Assert.Throws<ArgumentNullException>(() => PartyChatInboundRegistration.Register(null, NewServiceOverFakes()));
            Assert.Throws<ArgumentNullException>(() => PartyChatInboundRegistration.Register(new RecordingDispatcher(), null));
        }

        [Test]
        public void test_party_chat_registration_is_rod_not_held_with_its_own_unlimited_tag_and_386_byte_bound()
        {
            var recorder = new RecordingDispatcher();

            PartyChatInboundRegistration.Register(recorder, NewServiceOverFakes());

            Assert.AreEqual(1, recorder.Descriptors.Count);
            InboundRequestDescriptor descriptor = recorder.Descriptors[0];
            Assert.AreEqual(PartyChatRequest.MessageTypeId, descriptor.MessageTypeId);
            Assert.AreEqual(RpcTypeTag.PartyChatRequest, descriptor.RpcTypeTag);
            Assert.AreEqual(MAX_BODY_BYTES, (int)descriptor.MaxBodyBytes);
            Assert.AreEqual(PartyChatRequest.MaxBodySize, (int)descriptor.MaxBodyBytes);
            Assert.IsFalse(descriptor.HeldDuringIrreversibleWrite);
            Assert.AreEqual(PARTY_CHAT_TAG_VALUE, (int)RpcTypeTag.PartyChatRequest);
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(PartyChatRequest.MessageTypeId, out MessageRoutingEntry entry));
            Assert.AreEqual(MessageDirection.ClientToServer, entry.Direction);
        }

        [Test]
        public void test_party_chat_registration_does_not_seal_the_dispatcher()
        {
            var harness = new InboundDispatchHarness(true, null, MessageRoutingRegistry.TryGetEntry);

            PartyChatInboundRegistration.Register(harness.Dispatcher, NewServiceOverFakes());

            // A second registration after the first still works only while the dispatcher is unsealed.
            Assert.DoesNotThrow(() => harness.Dispatcher.Seal());
        }

        [Test]
        public void test_party_chat_request_through_the_dispatcher_relays_a_message_to_every_party_member()
        {
            ChatRig rig = BuildChatRig();

            SendChat(rig, CLIENT_A, TextBody("hello"));
            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            Assert.AreEqual(2, rig.Outbox.CountOf(PartyChatMessage.MessageTypeId), "sender and member each get one");
            CollectionAssert.AreEquivalent(new[] { CLIENT_A, CLIENT_B }, ClientsOf(rig.Outbox, PartyChatMessage.MessageTypeId));
        }

        private static List<uint> ClientsOf(RecordingOutbox outbox, ushort type)
        {
            var clients = new List<uint>();
            foreach ((uint clientId, ushort sentType) in outbox.Sent)
            {
                if (sentType == type) clients.Add(clientId);
            }

            return clients;
        }

        [Test]
        public void test_party_chat_request_through_the_composed_zone_reaches_the_party_member_as_a_party_chat_message()
        {
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out CharacterID charA, out uint clientA, inRegistry: true);
            AddPlayer(rig, out CharacterID charB, out uint clientB, inRegistry: true);
            Assert.AreEqual(PartyRegistryResult.Ok, rig.Comp.PartyRegistry.TryCreateParty(charA, out PartyID partyId));
            Assert.AreEqual(PartyRegistryResult.Ok, rig.Comp.PartyRegistry.TryAddMember(partyId, charB));
            LogAssert.Expect(LogType.Warning, new Regex(NAME_MISSING_WARNING));

            SendChatThroughZoneIntake(rig, clientA, a, "hello");
            rig.Net.FireTick();

            Assert.AreEqual(1, SentToClientOfType(rig, clientB, PartyChatMessage.MessageTypeId), "the member receives the relay");
            Assert.AreEqual(1, SentToClientOfType(rig, clientA, PartyChatMessage.MessageTypeId), "the sender receives its own relay");
            Assert.AreEqual(1, rig.Comp.PartyChatThrottle.TrackedCharacterCount, "the relay was recorded");
        }

        // ---- AC-2: composition ----

        [Test]
        public void test_party_chat_composition_exposes_service_throttle_and_listener_with_default_limits()
        {
            NavCompositionRig rig = StartedRig();

            Assert.IsNotNull(rig.Comp.PartyChat);
            Assert.IsNotNull(rig.Comp.PartyChatThrottle);
            Assert.IsNotNull(rig.Comp.PartyChatSessionListener);
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, rig.Comp.PartyChatThrottle.RateMax);
            Assert.AreEqual(5, rig.Comp.PartyChatThrottle.RateMax);
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT, rig.Comp.PartyChatThrottle.WindowSeconds);
            Assert.AreEqual(10.0, rig.Comp.PartyChatThrottle.WindowSeconds);
            Assert.AreSame(rig.Comp.PartyChatThrottle, FieldNamed(rig.Comp.PartyChat, "_throttle"));
            Assert.IsTrue(((InboundRequestDispatcher)rig.Net.Dispatcher).IsRegistered(PartyChatRequest.MessageTypeId));
            Assert.Contains(nameof(PartyChatService), rig.Observed);
        }

        [Test]
        public void test_party_chat_composition_uses_the_override_limits_when_set()
        {
            NavCompositionRig rig = StartedRig(r =>
            {
                r.Comp.PartyChatRateMaxOverride = OVERRIDE_RATE_MAX;
                r.Comp.PartyChatRateWindowSecondsOverride = OVERRIDE_WINDOW_SECONDS;
            });

            Assert.AreEqual(OVERRIDE_RATE_MAX, rig.Comp.PartyChatThrottle.RateMax);
            Assert.AreEqual(OVERRIDE_WINDOW_SECONDS, rig.Comp.PartyChatThrottle.WindowSeconds);
        }

        [Test]
        public void test_party_chat_composition_override_rate_max_throttles_after_that_many_relays()
        {
            // Arrange
            NavCompositionRig rig = StartedRig(r => r.Comp.PartyChatRateMaxOverride = OVERRIDE_RATE_MAX);
            var sender = new CharacterID(FIRST_ZONE_CHARACTER);

            // Act
            for (int i = 0; i < OVERRIDE_RATE_MAX - 1; i++)
            {
                rig.Comp.PartyChatThrottle.RecordRelay(sender);
            }

            bool throttledBeforeLast = rig.Comp.PartyChatThrottle.IsThrottled(sender);
            rig.Comp.PartyChatThrottle.RecordRelay(sender);

            // Assert
            Assert.IsFalse(throttledBeforeLast, "two relays are below the override limit of three");
            Assert.IsTrue(rig.Comp.PartyChatThrottle.IsThrottled(sender), "the fourth request is throttled");
        }

        [Test]
        public void test_party_chat_composition_adds_no_tick_step()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();

            // Act
            var names = new List<string>();
            foreach (IZoneSimulationStep step in rig.Comp.SimulationSteps)
            {
                names.Add(step.GetType().Name);
            }

            // Assert: the phase-three list is exactly the one before Party Chat (EnemyAI_Composition_tests QA 1).
            CollectionAssert.AreEqual(new[]
            {
                "ZoneInstancingWiring", "NavigationPhaseStep", "MobSpawningPhaseStep", "StatusEffectsService",
                "MovementService", "EnemyAISystem", "AutoAttackCombatSystem", "SkillCastStep", "GatewayLinkPump",
                "PartyTickStep", "SelfResourceStreamStep", "EntityHealthSelfPositionStep", "MobPositionIntegrationStep"
            }, names, "chat is event-driven");
            foreach (IZoneSimulationStep step in rig.Comp.SimulationSteps)
            {
                Assert.AreNotSame(rig.Comp.PartyChat, step);
                Assert.AreNotSame(rig.Comp.PartyChatThrottle, step);
                Assert.AreNotSame(rig.Comp.PartyChatSessionListener, step);
            }
        }

        [Test]
        public void test_party_chat_composition_throttle_uses_the_shared_clock_override()
        {
            NavCompositionRig rig = StartedRig();
            var sender = new CharacterID(FIRST_ZONE_CHARACTER);
            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT; i++)
            {
                rig.Comp.PartyChatThrottle.RecordRelay(sender);
            }

            Assert.IsTrue(rig.Comp.PartyChatThrottle.IsThrottled(sender));
            _now += PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT;

            Assert.IsFalse(rig.Comp.PartyChatThrottle.IsThrottled(sender), "the window elapsed on the injected clock");
        }

        // ---- AC-3: session end ----

        [Test]
        public void test_party_chat_listener_rejects_null_arguments()
        {
            var throttle = new PartyChatThrottle(() => 0.0, PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT,
                PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT);

            Assert.Throws<ArgumentNullException>(() => new PartyChatSessionListener(null, null));
            Assert.Throws<ArgumentNullException>(() => new PartyChatSessionListener(throttle, null));
        }

        [Test]
        public void test_party_chat_listener_null_throttle_with_a_real_pool_throws()
        {
            NavCompositionRig rig = StartedRig();

            Assert.Throws<ArgumentNullException>(() => new PartyChatSessionListener(null, rig.Comp.ZoneInstancing.Pool));
        }

        [Test]
        public void test_party_chat_slot_release_drops_only_that_characters_throttle_state()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out CharacterID charA, out _);
            AddPlayer(rig, out CharacterID charB, out _);
            rig.Comp.PartyChatThrottle.RecordRelay(charA);
            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT; i++)
            {
                rig.Comp.PartyChatThrottle.RecordRelay(charB);
            }

            Assert.AreEqual(2, rig.Comp.PartyChatThrottle.TrackedCharacterCount);

            // Act
            Assert.IsTrue(rig.Comp.ZoneInstancing.Pool.ReleasePlayer(a));

            // Assert
            Assert.AreEqual(1, rig.Comp.PartyChatThrottle.TrackedCharacterCount);
            Assert.IsTrue(rig.Comp.PartyChatThrottle.IsThrottled(charB), "B's window is untouched by A's release");
        }

        [Test]
        public void test_party_chat_slot_release_of_a_player_who_never_chatted_changes_nothing()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out _, out _);
            AddPlayer(rig, out CharacterID charB, out _);
            rig.Comp.PartyChatThrottle.RecordRelay(charB);

            // Act
            Assert.IsTrue(rig.Comp.ZoneInstancing.Pool.ReleasePlayer(a));

            // Assert
            Assert.AreEqual(1, rig.Comp.PartyChatThrottle.TrackedCharacterCount);
        }

        [Test]
        public void test_party_chat_listener_second_release_of_the_same_entity_is_a_no_op()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out CharacterID charA, out _);
            AddPlayer(rig, out CharacterID charB, out _);
            rig.Comp.PartyChatThrottle.RecordRelay(charA);
            rig.Comp.PartyChatThrottle.RecordRelay(charB);
            Assert.IsTrue(rig.Comp.ZoneInstancing.Pool.ReleasePlayer(a));

            // Act: the slot is gone, so the listener finds no player for the entity.
            Assert.DoesNotThrow(() => rig.Comp.PartyChatSessionListener.BeforeRelease(a));

            // Assert
            Assert.AreEqual(1, rig.Comp.PartyChatThrottle.TrackedCharacterCount);
        }

        [Test]
        public void test_party_chat_listener_ignores_a_mob_entity()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            ZoneSlotPool pool = rig.Comp.ZoneInstancing.Pool;
            AddPlayer(rig, out CharacterID charA, out _);
            rig.Comp.PartyChatThrottle.RecordRelay(charA);
            Assert.IsTrue(pool.TryAllocateMob(pool.Zone, out _, out EntityID mob));

            // Act
            Assert.DoesNotThrow(() => rig.Comp.PartyChatSessionListener.BeforeRelease(mob));

            // Assert
            Assert.AreEqual(1, rig.Comp.PartyChatThrottle.TrackedCharacterCount);
        }

        private sealed class ThrowingSessionState : IPartyChatSessionState
        {
            public void Release(CharacterID charId) => throw new InvalidOperationException("boom");
        }

        [Test]
        public void test_party_chat_listener_release_that_throws_logs_release_failed_and_does_not_throw()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out _, out _);
            var listener = new PartyChatSessionListener(new ThrowingSessionState(), rig.Comp.ZoneInstancing.Pool);
            LogAssert.Expect(LogType.Error, new Regex(@"\[PartyChatSessionListener\] ReleaseFailed: .*InvalidOperationException: boom"));

            // Act / Assert
            Assert.DoesNotThrow(() => listener.BeforeRelease(a));
        }

        [Test]
        public void test_party_chat_throttle_is_the_listeners_session_state()
        {
            Assert.IsInstanceOf<IPartyChatSessionState>(new PartyChatThrottle(() => 0.0,
                PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT, PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT));
        }

        [Test]
        public void test_party_chat_session_grant_without_release_keeps_the_throttle_state_across_a_reconnect()
        {
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out CharacterID charA, out uint rawA);
            rig.Comp.PartyChatThrottle.RecordRelay(charA);

            // The reconnect path grants a session on the existing slot; it never releases it.
            rig.Comp.CompositeSessionAuthority.GrantSession(rawA, a);

            Assert.AreEqual(1, rig.Comp.PartyChatThrottle.TrackedCharacterCount);
        }

        [Test]
        public void test_party_chat_listener_ignores_an_unknown_entity_without_throwing()
        {
            NavCompositionRig rig = StartedRig();
            AddPlayer(rig, out CharacterID charA, out _);
            rig.Comp.PartyChatThrottle.RecordRelay(charA);

            Assert.DoesNotThrow(() => rig.Comp.PartyChatSessionListener.BeforeRelease(new EntityID(UNKNOWN_ENTITY_RAW)));

            Assert.AreEqual(1, rig.Comp.PartyChatThrottle.TrackedCharacterCount);
        }

        [Test]
        public void test_party_chat_composition_release_composite_contains_the_listener_before_combat()
        {
            NavCompositionRig rig = StartedRig();
            Assert.IsNull(rig.Comp.DeathAndRespawn, "this rig has the branch without death-and-respawn");

            AssertReleaseOrder(rig);
        }

        [Test]
        public void test_party_chat_composition_release_composite_with_death_and_respawn_contains_the_listener_before_combat()
        {
            NavCompositionRig rig = StartedRig(withDeathAndRespawn: true);
            Assert.IsNotNull(rig.Comp.DeathAndRespawn, "this rig has the death-and-respawn branch");

            AssertReleaseOrder(rig);
        }

        // ---- AC-4: guard chain ----

        [Test]
        public void test_party_chat_tag_is_not_rate_limited_by_the_guard_chain()
        {
            Assert.IsFalse(CrossCuttingRpcGuardChain.IsRateLimited(RpcTypeTag.PartyChatRequest));
        }

        [Test]
        public void test_party_chat_five_requests_in_one_tick_are_all_relayed_and_the_sixth_is_throttled_by_the_throttle()
        {
            ChatRig rig = BuildChatRig();

            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT; i++)
            {
                SendChat(rig, CLIENT_A, TextBody("hi"));
            }

            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT * 2, rig.Outbox.CountOf(PartyChatMessage.MessageTypeId),
                "five relays, each to two members");
            Assert.AreEqual(0, rig.Outbox.CountOf(PartyChatThrottled.MessageTypeId), "the guard chain rejected none");

            SendChat(rig, CLIENT_A, TextBody("hi"));
            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            Assert.AreEqual(1, rig.Outbox.CountOf(PartyChatThrottled.MessageTypeId), "the chat throttle owns the limit");
        }

        [Test]
        public void test_party_chat_six_requests_in_one_tick_through_the_composed_zone_relay_five_and_throttle_one()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out CharacterID charA, out uint clientA, inRegistry: true);
            AddPlayer(rig, out CharacterID charB, out uint clientB, inRegistry: true);
            Assert.AreEqual(PartyRegistryResult.Ok, rig.Comp.PartyRegistry.TryCreateParty(charA, out PartyID partyId));
            Assert.AreEqual(PartyRegistryResult.Ok, rig.Comp.PartyRegistry.TryAddMember(partyId, charB));
            int requests = PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT + 1;
            for (int i = 0; i < PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT; i++)
            {
                // The rig's persistence has no names: one warning per relay (EC-PC-7), none for the throttled request.
                LogAssert.Expect(LogType.Warning, new Regex(NAME_MISSING_WARNING));
            }

            // Act
            for (int i = 0; i < requests; i++)
            {
                SendChatThroughZoneIntake(rig, clientA, a, "hi", (uint)(i + 1));
            }

            rig.Net.FireTick();

            // Assert
            Assert.AreEqual(PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT,
                SentToClientOfType(rig, clientB, PartyChatMessage.MessageTypeId), "five relays reach the member");
            Assert.AreEqual(1, SentToClientOfType(rig, clientA, PartyChatThrottled.MessageTypeId), "the sixth is throttled by the service");
            Assert.AreEqual(0, SentToClientOfType(rig, clientA, RejectedRateLimited.MessageTypeId), "the guard chain rate-limited none");
        }

        // ---- AC-5: size bound ----

        [Test]
        public void test_party_chat_request_of_386_bytes_is_handled()
        {
            ChatRig rig = BuildChatRig();
            var buffer = new byte[PartyChatRequest.MaxBodySize];
            byte[] text = Encoding.UTF8.GetBytes(new string('€', EURO_SIGN_COUNT));
            Assert.AreEqual(EURO_SIGN_COUNT * EURO_SIGN_BYTES, text.Length);
            Assert.IsTrue(PartyChatRequest.TryWrite(text, buffer, out int written));
            Assert.AreEqual(MAX_BODY_BYTES, written);

            SendChat(rig, CLIENT_A, buffer);
            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            // 128 code points is the content maximum too, so the service relays it to both members.
            Assert.AreEqual(2, rig.Outbox.CountOf(PartyChatMessage.MessageTypeId), "the 386-byte request was relayed");
            Assert.AreEqual(0, rig.Outbox.CountOf(PartyChatRejected.MessageTypeId));
            Assert.AreEqual(0, rig.Outbox.CountOf(PartyChatThrottled.MessageTypeId));
        }

        [Test]
        public void test_party_chat_request_of_387_bytes_is_dropped_by_the_dispatcher_and_the_handler_is_not_called()
        {
            ChatRig rig = BuildChatRig();
            LogAssert.Expect(LogType.Warning, new Regex("body longer than MaxBodyBytes"));

            SendChat(rig, CLIENT_A, new byte[OVERSIZE_BODY_BYTES]);
            rig.Harness.Dispatcher.DispatchTick(rig.Tick++);

            Assert.AreEqual(0, rig.Outbox.Sent.Count, "no relay and no rejection: the handler never ran");
            Assert.AreEqual(0, rig.Throttle.TrackedCharacterCount);
        }
    }
}
#endif
