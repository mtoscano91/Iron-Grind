#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.NpcInteraction;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.Tests.EditMode.Integration.EnhancementSystem;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.NpcShop
{
    /// <summary>
    /// NPC Shop Story 002: the town hub flag on <see cref="ZoneDefinition"/>, the production
    /// <see cref="ZoneDefinitionSlotTownHubQuery"/>, and the shop session through the real
    /// <see cref="NpcInteractionRequestHandlers"/> and <see cref="NpcInteractionSessionTracker"/> (npc-shop.md
    /// CR-SHOP-3, CR-SHOP-4; AC-NS-01 to 06, 35). The tracker's own lifetime rules are covered by
    /// <c>Enhancement_NpcInteractionSession_integration_tests</c>; these tests check what reaches the client and the
    /// <see cref="NpcInteractionSessionTracker.SessionOpened"/> hook.
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_Session_Tests
    {
        private const string STARTING_ZONE_PATH = "Assets/data/Zones/ZoneDefinition_StartingZone.asset";
        private const uint CLIENT = 1u;
        private const uint ENHANCEMENT_NPC_ID = 7u;
        private const uint SHOP_NPC_ID = 9u;
        private const double LIFETIME = CommitBeforeBroadcastSequencer.SESSION_TTL_SECONDS;

        private static readonly CharacterID Player = new CharacterID(1001u);
        private static readonly Regex NoDefinitionError = new Regex("TownHubQueryNoDefinition");
        private static readonly Regex SubscriberFailedError = new Regex("SessionOpenedSubscriberFailed");
        private static readonly Regex MalformedWarning = new Regex("InboundMessageMalformed");

        private readonly List<ZoneDefinition> _definitions = new List<ZoneDefinition>();
        private ZoneDefinitionSlot _slot;
        private ManualClock _clock;
        private RecordingClientMessageOutbox _outbox;
        private NpcInteractionSessionTracker _tracker;
        private NpcInteractionRequestHandlers _handlers;

        [SetUp]
        public void SetUp()
        {
            _slot = new ZoneDefinitionSlot();
            _slot.Set(NewDefinition(true));
            _clock = new ManualClock();
            _outbox = new RecordingClientMessageOutbox();
            _tracker = new NpcInteractionSessionTracker(new ZoneDefinitionSlotTownHubQuery(_slot), () => _clock.Now, LIFETIME);
            _handlers = new NpcInteractionRequestHandlers(_tracker, _outbox);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (ZoneDefinition definition in _definitions) UnityEngine.Object.DestroyImmediate(definition);
            _definitions.Clear();
        }

        // ---- AC-1: hub flag and production query ----

        [Test]
        public void test_shop_session_starting_zone_asset_is_town_hub_true()
        {
            var definition = AssetDatabase.LoadAssetAtPath<ZoneDefinition>(STARTING_ZONE_PATH);

            Assert.That(definition, Is.Not.Null, STARTING_ZONE_PATH);
            Assert.That(definition.IsTownHub, Is.True);
        }

        [Test]
        public void test_shop_session_new_zone_definition_is_town_hub_defaults_false()
        {
            var definition = ScriptableObject.CreateInstance<ZoneDefinition>();
            _definitions.Add(definition);

            Assert.That(definition.IsTownHub, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void test_shop_session_town_hub_query_loaded_definition_returns_its_flag(bool isTownHub)
        {
            var slot = new ZoneDefinitionSlot();
            slot.Set(NewDefinition(isTownHub));
            var query = new ZoneDefinitionSlotTownHubQuery(slot);

            Assert.That(query.IsInTownHub(Player), Is.EqualTo(isTownHub));
            Assert.That(query.IsInTownHub(new CharacterID(2002u)), Is.EqualTo(isTownHub), "charId is not used");
        }

        [Test]
        public void test_shop_session_town_hub_query_empty_slot_returns_false_and_logs_error()
        {
            var query = new ZoneDefinitionSlotTownHubQuery(new ZoneDefinitionSlot());

            LogAssert.Expect(LogType.Error, NoDefinitionError);
            Assert.That(query.IsInTownHub(Player), Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_shop_session_town_hub_query_empty_slot_logs_error_on_each_call()
        {
            var query = new ZoneDefinitionSlotTownHubQuery(new ZoneDefinitionSlot());

            LogAssert.Expect(LogType.Error, NoDefinitionError);
            LogAssert.Expect(LogType.Error, NoDefinitionError);
            bool first = query.IsInTownHub(Player);
            bool second = query.IsInTownHub(Player);

            LogAssert.NoUnexpectedReceived();
            Assert.That(first, Is.False);
            Assert.That(second, Is.False);
        }

        [Test]
        public void test_shop_session_town_hub_query_null_slot_throws_argument_null()
        {
            Assert.Throws<ArgumentNullException>(() => new ZoneDefinitionSlotTownHubQuery(null));
        }

        [Test]
        public void test_shop_session_town_hub_query_reads_slot_at_call_time()
        {
            Assert.That(_tracker.Open(Player, SHOP_NPC_ID), Is.EqualTo(NpcInteractionOpenResult.NPCInteractionOpened));
            _tracker.Close(Player);

            _slot.Set(NewDefinition(false));

            Assert.That(_tracker.Open(Player, SHOP_NPC_ID), Is.EqualTo(NpcInteractionOpenResult.RejectedNotInTownHub));
        }

        // ---- AC-2 / AC-3: open in and outside the hub ----

        [Test]
        public void test_shop_session_open_in_hub_session_active_and_opened_sent()
        {
            Open(SHOP_NPC_ID);

            Assert.That(_tracker.IsActive(Player), Is.True);
            AssertMessages(NPCInteractionOpened.MessageTypeId);
            Assert.That(_outbox.Messages[0].ClientId, Is.EqualTo(CLIENT));
            Assert.That(_outbox.Messages[0].Body, Is.Empty);
        }

        [Test]
        public void test_shop_session_open_outside_hub_rejected_not_in_town_hub_no_session()
        {
            _slot.Set(NewDefinition(false));

            Open(SHOP_NPC_ID);

            Assert.That(_tracker.IsActive(Player), Is.False);
            AssertMessages(RejectedNotInTownHub.MessageTypeId);
            Assert.That(_outbox.Messages[0].ClientId, Is.EqualTo(CLIENT));
            Assert.That(_outbox.Messages[0].Body, Is.Empty);
        }

        [Test]
        public void test_shop_session_open_no_definition_loaded_rejected_not_in_town_hub_no_session()
        {
            _slot.Clear();

            LogAssert.Expect(LogType.Error, NoDefinitionError);
            Open(SHOP_NPC_ID);

            Assert.That(_tracker.IsActive(Player), Is.False);
            AssertMessages(RejectedNotInTownHub.MessageTypeId);
        }

        // ---- AC-4: replace ----

        [Test]
        public void test_shop_session_open_shop_while_enhancement_session_active_replaces_silently()
        {
            Open(ENHANCEMENT_NPC_ID);
            _clock.Advance(10.0);
            Open(SHOP_NPC_ID);

            Assert.That(_tracker.TryGetActiveNpcId(Player, out uint npcId), Is.True);
            Assert.That(npcId, Is.EqualTo(SHOP_NPC_ID));
            AssertMessages(NPCInteractionOpened.MessageTypeId, NPCInteractionOpened.MessageTypeId);
        }

        [Test]
        public void test_shop_session_replace_restarts_lifetime_from_shop_open()
        {
            Open(ENHANCEMENT_NPC_ID);
            _clock.Now = 10.0;
            Open(SHOP_NPC_ID);

            _clock.Now = 309.9;
            bool activeBeforeExpiry = _tracker.IsActive(Player);
            _clock.Now = 310.0;
            bool activeAtExpiry = _tracker.IsActive(Player);

            Assert.That(activeBeforeExpiry, Is.True);
            Assert.That(activeAtExpiry, Is.False);
        }

        // ---- AC-5: close triggers ----

        [Test]
        public void test_shop_session_close_session_inactive_and_nothing_sent()
        {
            Open(SHOP_NPC_ID);
            int sent = _outbox.Messages.Count;

            _handlers.HandleClose(Context(CloseNPCInteraction.MessageTypeId), ReadOnlySpan<byte>.Empty);

            Assert.That(_tracker.IsActive(Player), Is.False);
            Assert.That(_outbox.Messages.Count, Is.EqualTo(sent));
        }

        [Test]
        public void test_shop_session_zone_transition_session_inactive()
        {
            Open(SHOP_NPC_ID);
            int sent = _outbox.Messages.Count;

            _tracker.NotifyZoneTransition(Player);

            Assert.That(_tracker.IsActive(Player), Is.False);
            Assert.That(_outbox.Messages.Count, Is.EqualTo(sent));
        }

        [TestCase(299.9, true)]
        [TestCase(300.0, false)]
        public void test_shop_session_session_lifetime_from_open_active_only_before_300s(double elapsed, bool expectedActive)
        {
            Open(SHOP_NPC_ID);

            _clock.Now = elapsed;

            Assert.That(_tracker.IsActive(Player), Is.EqualTo(expectedActive));
        }

        [Test]
        public void test_shop_session_reads_and_malformed_open_before_expiry_do_not_extend_lifetime()
        {
            int raised = 0;
            _tracker.SessionOpened += _ => raised++;
            Open(SHOP_NPC_ID);
            _clock.Now = 100.0;
            Assert.That(_tracker.IsActive(Player), Is.True);
            Assert.That(_tracker.TryGetActiveNpcId(Player, out _), Is.True);
            LogAssert.Expect(LogType.Warning, MalformedWarning);
            _handlers.HandleOpen(Context(OpenNPCInteraction.MessageTypeId), new byte[OpenNPCInteraction.BodySize - 1]);

            _clock.Now = 300.0;

            Assert.That(_tracker.IsActive(Player), Is.False);
            AssertMessages(NPCInteractionOpened.MessageTypeId);
            Assert.That(raised, Is.EqualTo(1), "a malformed open does not raise SessionOpened");
        }

        // ---- AC-6: re-open ----

        [Test]
        public void test_shop_session_reopen_same_shop_while_active_opened_sent_and_lifetime_restarts()
        {
            Open(SHOP_NPC_ID);
            _clock.Now = 200.0;
            Open(SHOP_NPC_ID);

            AssertMessages(NPCInteractionOpened.MessageTypeId, NPCInteractionOpened.MessageTypeId);
            _clock.Now = 499.9;
            Assert.That(_tracker.IsActive(Player), Is.True);
            _clock.Now = 500.0;
            Assert.That(_tracker.IsActive(Player), Is.False);
        }

        // ---- AC-7: open hook ----

        [Test]
        public void test_shop_session_session_opened_raised_once_per_successful_open_including_replace_and_reopen()
        {
            var raised = new List<CharacterID>();
            _tracker.SessionOpened += raised.Add;

            Open(SHOP_NPC_ID);
            Open(ENHANCEMENT_NPC_ID);
            Open(ENHANCEMENT_NPC_ID);

            Assert.That(raised, Is.EqualTo(new[] { Player, Player, Player }));
        }

        [Test]
        public void test_shop_session_session_opened_raised_after_session_stored()
        {
            bool activeWhenRaised = false;
            _tracker.SessionOpened += charId => activeWhenRaised = _tracker.IsActive(charId);

            Open(SHOP_NPC_ID);

            Assert.That(activeWhenRaised, Is.True);
        }

        [Test]
        public void test_shop_session_session_opened_not_raised_on_rejected_open()
        {
            int raised = 0;
            _tracker.SessionOpened += _ => raised++;
            _slot.Set(NewDefinition(false));

            Open(SHOP_NPC_ID);

            Assert.That(raised, Is.EqualTo(0));
        }

        [Test]
        public void test_shop_session_session_opened_throwing_subscriber_logged_session_active_and_opened_sent()
        {
            int laterSubscriberCalls = 0;
            _tracker.SessionOpened += _ => throw new InvalidOperationException("subscriber failure");
            _tracker.SessionOpened += _ => laterSubscriberCalls++;

            LogAssert.Expect(LogType.Error, SubscriberFailedError);
            Open(SHOP_NPC_ID);

            LogAssert.NoUnexpectedReceived();
            Assert.That(_tracker.IsActive(Player), Is.True);
            Assert.That(laterSubscriberCalls, Is.EqualTo(1));
            AssertMessages(NPCInteractionOpened.MessageTypeId);
        }

        [Test]
        public void test_shop_session_session_opened_two_throwing_subscribers_log_two_errors_and_third_still_runs()
        {
            int thirdSubscriberCalls = 0;
            _tracker.SessionOpened += _ => throw new InvalidOperationException("first failure");
            _tracker.SessionOpened += _ => throw new InvalidOperationException("second failure");
            _tracker.SessionOpened += _ => thirdSubscriberCalls++;

            LogAssert.Expect(LogType.Error, SubscriberFailedError);
            LogAssert.Expect(LogType.Error, SubscriberFailedError);
            Open(SHOP_NPC_ID);

            LogAssert.NoUnexpectedReceived();
            Assert.That(thirdSubscriberCalls, Is.EqualTo(1));
            Assert.That(_tracker.IsActive(Player), Is.True);
            AssertMessages(NPCInteractionOpened.MessageTypeId);
        }

        [Test]
        public void test_shop_session_session_opened_unsubscribed_handler_not_called()
        {
            int raised = 0;
            Action<CharacterID> handler = _ => raised++;
            _tracker.SessionOpened += handler;
            _tracker.SessionOpened -= handler;

            Open(SHOP_NPC_ID);

            Assert.That(raised, Is.EqualTo(0));
            Assert.That(_tracker.IsActive(Player), Is.True);
        }

        [Test]
        public void test_shop_session_session_opened_reports_each_characters_own_id()
        {
            const uint OTHER_CLIENT = 2u;
            var other = new CharacterID(2002u);
            var raised = new List<CharacterID>();
            _tracker.SessionOpened += raised.Add;

            Open(CLIENT, Player, SHOP_NPC_ID);
            _clock.Now = 50.0;
            Open(OTHER_CLIENT, other, ENHANCEMENT_NPC_ID);

            Assert.That(raised, Is.EqualTo(new[] { Player, other }));
            Assert.That(_tracker.TryGetActiveNpcId(Player, out uint playerNpc), Is.True);
            Assert.That(playerNpc, Is.EqualTo(SHOP_NPC_ID), "the other character's open leaves this session as it was");
            Assert.That(_tracker.TryGetActiveNpcId(other, out uint otherNpc), Is.True);
            Assert.That(otherNpc, Is.EqualTo(ENHANCEMENT_NPC_ID));
            _clock.Now = 300.0;
            Assert.That(_tracker.IsActive(Player), Is.False, "this session's lifetime was not restarted by the other open");
            Assert.That(_tracker.IsActive(other), Is.True);
            Assert.That(_outbox.ForClient(OTHER_CLIENT, NPCInteractionOpened.MessageTypeId).Count, Is.EqualTo(1));
        }

        // ---- helpers ----

        private ZoneDefinition NewDefinition(bool isTownHub)
        {
            var definition = ScriptableObject.CreateInstance<ZoneDefinition>();
            definition.SetIsTownHubForTests(isTownHub);
            _definitions.Add(definition);
            return definition;
        }

        private static InboundRequestContext Context(ushort messageTypeId)
        {
            return Context(messageTypeId, CLIENT, Player);
        }

        private static InboundRequestContext Context(ushort messageTypeId, uint clientId, CharacterID charId)
        {
            return new InboundRequestContext(clientId, new EntityID(clientId), charId, messageTypeId, 0u, 0u, false);
        }

        private void Open(uint npcId)
        {
            Open(CLIENT, Player, npcId);
        }

        private void Open(uint clientId, CharacterID charId, uint npcId)
        {
            var body = new byte[OpenNPCInteraction.BodySize];
            OpenNPCInteractionCodec.WriteBody(body, npcId);
            _handlers.HandleOpen(Context(OpenNPCInteraction.MessageTypeId, clientId, charId), body);
        }

        private void AssertMessages(params ushort[] expectedTypeIds)
        {
            var actual = new List<ushort>();
            foreach (RecordedClientMessage message in _outbox.Messages) actual.Add(message.MessageTypeId);
            Assert.That(actual, Is.EqualTo(expectedTypeIds));
        }
    }
}
#endif
