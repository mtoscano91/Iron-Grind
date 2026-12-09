using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Mirrors;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.PartySystem;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>Client State Mirror Story 011: the client chat state and local cooldown line (party-chat-panel.md Gap A / OQ-PCP-1).</summary>
    [TestFixture]
    internal sealed class ClientChatState_Tests
    {
        private const uint LOCAL_ID = 7u;
        private const uint OTHER_ID = 9u;
        private const uint SERVER_TICK = 500u;
        private const uint PARTY = 40u;
        private const uint OTHER_PARTY = 41u;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private const int HISTORY = ClientChatState.CHAT_HISTORY_DISPLAY_COUNT;
        private const double TIMEOUT = ClientChatState.OWN_LINE_ECHO_TIMEOUT_SECONDS;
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

        private FakeTransport _transport;
        private FakeLogin _login;
        private ClientZoneSession _session;
        private FakeClock _clock;
        private ClientPartyStateMirror _party;
        private ClientChatState _chat;
        private int _changed;

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _login = new FakeLogin();
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, new FakeClock(), null);
            _clock = new FakeClock { Now = 0.0 };
            _party = new ClientPartyStateMirror(_clock);
            _changed = 0;
            _chat = new ClientChatState(_session, _clock, _party);
            _chat.Changed += () => _changed++;
        }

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

        /// <summary>Enters the zone with <see cref="LOCAL_ID"/> as the local player.</summary>
        private void Enter()
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            _transport.Listener.OnConnected();
            _transport.Listener.OnMessageReceived(Identity(LOCAL_ID));
            _transport.Listener.OnMessageReceived(Fragment(Player(LOCAL_ID), Player(OTHER_ID)));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
            Assert.That(_session.LocalEntityId, Is.EqualTo(LOCAL_ID));
        }

        private static byte[] Chat(uint senderId, string name, string text)
        {
            var body = new byte[PartyChatMessage.MaxBodySize];
            Assert.That(PartyChatMessage.TryWrite(senderId, name, Encoding.UTF8.GetBytes(text), body, out int written), Is.True);
            return body.AsSpan(0, written).ToArray();
        }

        private static byte[] Rejected(PartyChatRejectedReason reason)
        {
            var body = new byte[PartyChatRejected.BodySize];
            Assert.That(new PartyChatRejected(reason).Write(body), Is.True);
            return body;
        }

        private static readonly byte[] ThrottledBody = new byte[0];

        private static PartyMemberSlot Member(uint character)
            => new PartyMemberSlot(character, 100u + character, 10, PartyMemberStatus.Online, true);

        private static byte[] PartyState(uint partyId, uint sequence, bool solo, int members)
        {
            var slots = new PartyMemberSlot[PartyStateUpdate.SlotCount];
            for (int i = 0; i < members; i++)
            {
                slots[i] = Member((uint)i + 1u);
            }

            var update = new PartyStateUpdate(partyId, sequence, solo, (byte)members, 0, 0, slots[0], slots[1], slots[2], slots[3]);
            var body = new byte[PartyStateUpdate.BodySize];
            Assert.That(update.Write(body), Is.True);
            return body;
        }

        private static byte[] Disband(uint partyId)
        {
            var body = new byte[PartyDisbanded.BodySize];
            new PartyDisbanded(partyId).Write(body);
            return body;
        }

        private void Receive(byte[] body) => _chat.OnPartyChatMessage(SERVER_TICK, body);
        private void Echo(string text) => Receive(Chat(LOCAL_ID, "Me", text));
        private void Reject(PartyChatRejectedReason reason) => _chat.OnPartyChatRejected(SERVER_TICK, Rejected(reason));
        private void Throttle() => _chat.OnPartyChatThrottled(SERVER_TICK, ThrottledBody);
        private void ApplyParty(byte[] state) => _party.OnPartyStateUpdate(SERVER_TICK, state);
        private ChatLine Last => _chat.GetLine(_chat.Count - 1);

        private void ResetCount() => _changed = 0;

        // ---------- construction ----------

        [Test]
        public void test_chat_state_ctor_null_argument_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ClientChatState(null, _clock, _party));
            Assert.Throws<ArgumentNullException>(() => new ClientChatState(_session, null, _party));
            Assert.Throws<ArgumentNullException>(() => new ClientChatState(_session, _clock, null));
        }

        [Test]
        public void test_chat_state_new_instance_is_empty_and_get_line_throws()
        {
            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _chat.GetLine(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _chat.GetLine(-1));
        }

        [Test]
        public void test_chat_state_implements_local_chat_line_sink()
        {
            Assert.That(_chat, Is.InstanceOf<ILocalChatLineSink>());
            Assert.That(_chat, Is.InstanceOf<IClientZoneExitListener>());
        }

        // ---------- AC Buffer ----------

        [Test]
        public void test_chat_state_member_message_appends_line_with_sender_and_raises_once()
        {
            Enter();

            Receive(Chat(OTHER_ID, "Bob", "pull now"));

            Assert.That(_chat.Count, Is.EqualTo(1));
            ChatLine line = _chat.GetLine(0);
            Assert.That(line.Kind, Is.EqualTo(ChatLineKind.Member));
            Assert.That(line.SenderEntityId, Is.EqualTo(OTHER_ID));
            Assert.That(line.SenderName, Is.EqualTo("Bob"));
            Assert.That(line.Text, Is.EqualTo("pull now"));
            Assert.That(line.OwnState, Is.EqualTo(ChatOwnLineState.None));
            Assert.That(line.FailKind, Is.EqualTo(ChatFailKind.None));
            Assert.That(line.LineId, Is.EqualTo(1u));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_utf8_text_decoded()
        {
            Enter();

            Receive(Chat(OTHER_ID, "Bob", "¡hola ñ €"));

            Assert.That(Last.Text, Is.EqualTo("¡hola ñ €"));
        }

        [Test]
        public void test_chat_state_51_messages_keeps_newest_50_and_drops_first()
        {
            Enter();

            for (int i = 0; i <= HISTORY; i++)
            {
                Receive(Chat(OTHER_ID, "Bob", "m" + i));
            }

            Assert.That(_chat.Count, Is.EqualTo(HISTORY));
            Assert.That(_chat.GetLine(0).Text, Is.EqualTo("m1"));
            Assert.That(_chat.GetLine(HISTORY - 1).Text, Is.EqualTo("m" + HISTORY));
            Assert.That(_changed, Is.EqualTo(HISTORY + 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _chat.GetLine(HISTORY));
        }

        [Test]
        public void test_chat_state_line_ids_increase_and_are_not_reused_after_clear()
        {
            Enter();
            Receive(Chat(OTHER_ID, "Bob", "a"));
            _chat.AddLocalLine("b");
            uint own = _chat.AddOwnLine("c");

            Assert.That(_chat.GetLine(0).LineId, Is.EqualTo(1u));
            Assert.That(_chat.GetLine(1).LineId, Is.EqualTo(2u));
            Assert.That(own, Is.EqualTo(3u));

            _chat.Clear();
            _chat.AddLocalLine("d");

            Assert.That(Last.LineId, Is.EqualTo(4u));
        }

        // ---------- AC Local line ----------

        [Test]
        public void test_chat_state_add_local_line_appends_local_line_without_sender()
        {
            ILocalChatLineSink sink = _chat;

            sink.AddLocalLine("Fireball is on cooldown.");

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Local));
            Assert.That(Last.Text, Is.EqualTo("Fireball is on cooldown."));
            Assert.That(Last.SenderEntityId, Is.EqualTo(0u));
            Assert.That(Last.SenderName, Is.EqualTo(string.Empty));
            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.None));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_local_line_is_not_waiting_for_an_answer()
        {
            Enter();
            _chat.AddLocalLine("Fireball is on cooldown.");
            ResetCount();

            Reject(PartyChatRejectedReason.MessageEmpty);
            Echo("Fireball is on cooldown.");

            Assert.That(_chat.GetLine(0).Kind, Is.EqualTo(ChatLineKind.Local));
            Assert.That(_chat.GetLine(0).FailKind, Is.EqualTo(ChatFailKind.None));
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Member)); // the echo matched nothing
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_null_text_throws()
        {
            Assert.Throws<ArgumentNullException>(() => _chat.AddLocalLine(null));
            Assert.Throws<ArgumentNullException>(() => _chat.AddOwnLine(null));
            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.That(_changed, Is.EqualTo(0));
        }

        // ---------- AC Own lines ----------

        [Test]
        public void test_chat_state_add_own_line_is_sending_and_raises_once()
        {
            uint id = _chat.AddOwnLine("hi");

            Assert.That(Last.LineId, Is.EqualTo(id));
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Own));
            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(Last.Text, Is.EqualTo("hi"));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_echo_marks_own_line_sent_with_echo_sender_and_adds_no_line()
        {
            Enter();
            _chat.AddOwnLine("hi");
            ResetCount();

            Echo("hi");

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Own));
            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sent));
            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.None));
            Assert.That(Last.SenderEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(Last.SenderName, Is.EqualTo("Me"));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [TestCase(PartyChatRejectedReason.InvalidEncoding)]
        [TestCase(PartyChatRejectedReason.InvalidContent)]
        [TestCase(PartyChatRejectedReason.MessageEmpty)]
        [TestCase(PartyChatRejectedReason.MessageTooLong)]
        [TestCase(PartyChatRejectedReason.SenderNotEligible)]
        public void test_chat_state_rejection_fails_own_line_with_reason(PartyChatRejectedReason reason)
        {
            _chat.AddOwnLine("hi");
            ResetCount();

            Reject(reason);

            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Failed));
            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.Rejected));
            Assert.That(Last.RejectedReason, Is.EqualTo(reason));
            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_throttle_fails_own_line_as_throttled()
        {
            _chat.AddOwnLine("hi");
            ResetCount();

            Throttle();

            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Failed));
            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.Throttled));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_tick_before_timeout_keeps_sending()
        {
            _clock.Now = 5.0;
            _chat.AddOwnLine("hi");
            ResetCount();

            _clock.Now = 5.0 + 9.99;
            _chat.Tick();

            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_tick_at_timeout_fails_no_answer_once()
        {
            _chat.AddOwnLine("hi");
            ResetCount();

            _clock.Now = TIMEOUT;
            _chat.Tick();
            _chat.Tick();

            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Failed));
            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.NoAnswer));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_tick_with_nothing_waiting_raises_nothing()
        {
            _chat.AddLocalLine("x");
            ResetCount();

            _clock.Now = 100.0;
            _chat.Tick();

            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_late_echo_after_no_answer_marks_sent()
        {
            Enter();
            _chat.AddOwnLine("hi");
            _clock.Now = TIMEOUT;
            _chat.Tick();
            ResetCount();

            Echo("hi");

            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sent));
            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.None));
            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_late_rejection_after_no_answer_replaces_reason()
        {
            _chat.AddOwnLine("hi");
            _clock.Now = TIMEOUT;
            _chat.Tick();
            ResetCount();

            Reject(PartyChatRejectedReason.MessageTooLong);

            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.Rejected));
            Assert.That(Last.RejectedReason, Is.EqualTo(PartyChatRejectedReason.MessageTooLong));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_late_throttle_after_no_answer_replaces_reason()
        {
            _chat.AddOwnLine("hi");
            _clock.Now = TIMEOUT;
            _chat.Tick();

            Throttle();

            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.Throttled));
        }

        [Test]
        public void test_chat_state_answered_line_leaves_queue()
        {
            Enter();
            _chat.AddOwnLine("hi");
            Reject(PartyChatRejectedReason.MessageEmpty);
            ResetCount();

            Throttle();
            _clock.Now = 100.0;
            _chat.Tick();
            Echo("hi");

            Assert.That(_chat.GetLine(0).FailKind, Is.EqualTo(ChatFailKind.Rejected));
            Assert.That(_chat.Count, Is.EqualTo(2)); // the echo found no waiting line
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Member));
            Assert.That(_changed, Is.EqualTo(1));
        }

        // ---------- AC Ordering ----------

        [Test]
        public void test_chat_state_rejection_fails_oldest_and_leaves_newer_sending()
        {
            _chat.AddOwnLine("A");
            _chat.AddOwnLine("B");

            Reject(PartyChatRejectedReason.InvalidContent);

            Assert.That(_chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Failed));
            Assert.That(_chat.GetLine(1).OwnState, Is.EqualTo(ChatOwnLineState.Sending));
        }

        [Test]
        public void test_chat_state_echo_of_newer_text_marks_newer_and_oldest_still_waits()
        {
            Enter();
            _chat.AddOwnLine("A");
            _chat.AddOwnLine("B");

            Echo("B");

            Assert.That(_chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(_chat.GetLine(1).OwnState, Is.EqualTo(ChatOwnLineState.Sent));

            Reject(PartyChatRejectedReason.MessageEmpty);

            Assert.That(_chat.GetLine(0).FailKind, Is.EqualTo(ChatFailKind.Rejected));
        }

        [Test]
        public void test_chat_state_echo_with_two_same_texts_marks_the_older()
        {
            Enter();
            _chat.AddOwnLine("gg");
            _chat.AddOwnLine("gg");

            Echo("gg");

            Assert.That(_chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sent));
            Assert.That(_chat.GetLine(1).OwnState, Is.EqualTo(ChatOwnLineState.Sending));
        }

        [Test]
        public void test_chat_state_echo_text_compared_ordinally()
        {
            Enter();
            _chat.AddOwnLine("hi");

            Echo("HI");

            Assert.That(_chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Member));
        }

        [Test]
        public void test_chat_state_late_echo_lands_on_timed_out_line_not_next()
        {
            // AC-PCP-06: A's echo held 12 s; A fails at 10 s; B is sent; A's echo then a rejection fail B, not A
            Enter();
            _chat.AddOwnLine("A");
            _clock.Now = TIMEOUT;
            _chat.Tick();
            _clock.Now = 11.0;
            _chat.AddOwnLine("B");

            _clock.Now = 12.0;
            Echo("A");
            Reject(PartyChatRejectedReason.MessageTooLong);

            Assert.That(_chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sent));
            Assert.That(_chat.GetLine(1).FailKind, Is.EqualTo(ChatFailKind.Rejected));
        }

        [Test]
        public void test_chat_state_own_echo_with_empty_queue_appended_as_member_line()
        {
            Enter();

            Echo("from another device");

            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Member));
            Assert.That(Last.SenderEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_echo_while_local_id_zero_appended_as_member_line()
        {
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
            _chat.AddOwnLine("hi");

            Receive(Chat(0u, "Me", "hi"));

            Assert.That(_chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Member));
            Assert.That(_chat.Count, Is.EqualTo(2));
        }

        [Test]
        public void test_chat_state_other_member_same_text_does_not_match_own_line()
        {
            Enter();
            _chat.AddOwnLine("hi");

            Receive(Chat(OTHER_ID, "Bob", "hi"));

            Assert.That(_chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Member));
        }

        [Test]
        public void test_chat_state_answer_with_empty_queue_ignored()
        {
            _chat.AddLocalLine("x");
            ResetCount();

            Reject(PartyChatRejectedReason.MessageEmpty);
            Throttle();

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(_changed, Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- AC Buffer drop while waiting ----------

        [Test]
        public void test_chat_state_dropped_waiting_line_keeps_placeholder_for_rejection()
        {
            Enter();
            _chat.AddOwnLine("A");
            for (int i = 0; i < HISTORY; i++)
            {
                Receive(Chat(OTHER_ID, "Bob", "m" + i));
            }

            _chat.AddOwnLine("B");
            ResetCount();

            Reject(PartyChatRejectedReason.MessageEmpty);

            Assert.That(Last.Text, Is.EqualTo("B"));
            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(_changed, Is.EqualTo(0)); // used up on A's placeholder; nothing visible changed
        }

        [Test]
        public void test_chat_state_dropped_waiting_line_keeps_placeholder_for_echo()
        {
            Enter();
            _chat.AddOwnLine("same");
            for (int i = 0; i < HISTORY; i++)
            {
                Receive(Chat(OTHER_ID, "Bob", "m" + i));
            }

            _chat.AddOwnLine("same");
            ResetCount();

            Echo("same");

            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(_chat.Count, Is.EqualTo(HISTORY));
            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_dropped_waiting_line_placeholder_ignored_by_tick_and_zone_exit()
        {
            Enter();
            _chat.AddOwnLine("A");
            for (int i = 0; i < HISTORY; i++)
            {
                Receive(Chat(OTHER_ID, "Bob", "m" + i));
            }

            ResetCount();

            _clock.Now = TIMEOUT;
            _chat.Tick();
            _chat.Tick();
            _chat.OnZoneExit();

            Assert.That(_changed, Is.EqualTo(0));
            _chat.AddOwnLine("B");
            Echo("B");
            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sent));
        }

        [Test]
        public void test_chat_state_own_lines_in_wrapped_ring_update_the_right_index()
        {
            Enter();
            for (int i = 0; i < HISTORY + 5; i++)
            {
                Receive(Chat(OTHER_ID, "Bob", "m" + i));
            }

            _chat.AddOwnLine("A");
            Reject(PartyChatRejectedReason.MessageTooLong);
            _chat.AddOwnLine("B");
            Echo("B");

            Assert.That(_chat.Count, Is.EqualTo(HISTORY));
            Assert.That(_chat.GetLine(HISTORY - 2).Text, Is.EqualTo("A"));
            Assert.That(_chat.GetLine(HISTORY - 2).FailKind, Is.EqualTo(ChatFailKind.Rejected));
            Assert.That(_chat.GetLine(HISTORY - 1).Text, Is.EqualTo("B"));
            Assert.That(_chat.GetLine(HISTORY - 1).OwnState, Is.EqualTo(ChatOwnLineState.Sent));
            Assert.That(_chat.GetLine(HISTORY - 3).Kind, Is.EqualTo(ChatLineKind.Member));
        }

        // ---------- AC Change event: raised after the change, reentrancy ----------

        [Test]
        public void test_chat_state_changed_handler_sees_sent_state_on_echo()
        {
            Enter();
            _chat.AddOwnLine("hi");
            ChatOwnLineState seen = ChatOwnLineState.None;
            _chat.Changed += () => seen = Last.OwnState;

            Echo("hi");

            Assert.That(seen, Is.EqualTo(ChatOwnLineState.Sent));
        }

        [Test]
        public void test_chat_state_changed_handler_sees_no_answer_on_tick()
        {
            _chat.AddOwnLine("hi");
            ChatFailKind seen = ChatFailKind.None;
            _chat.Changed += () => seen = Last.FailKind;

            _clock.Now = TIMEOUT;
            _chat.Tick();

            Assert.That(seen, Is.EqualTo(ChatFailKind.NoAnswer));
        }

        [Test]
        public void test_chat_state_changed_handler_sees_empty_state_on_clear()
        {
            _chat.AddLocalLine("x");
            int seen = -1;
            _chat.Changed += () => seen = _chat.Count;

            _chat.Clear();

            Assert.That(seen, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_changed_handler_on_zone_exit_sees_queue_already_empty()
        {
            _chat.AddOwnLine("hi");
            _chat.Changed += () => Reject(PartyChatRejectedReason.MessageEmpty);

            _chat.OnZoneExit();

            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.NoAnswer)); // the reject inside the handler found no waiting line
        }

        [Test]
        public void test_chat_state_changed_handler_adding_line_keeps_state_consistent()
        {
            Enter();
            _chat.AddOwnLine("hi");
            int calls = 0;
            _chat.Changed += () =>
            {
                if (calls++ == 0)
                {
                    _chat.AddLocalLine("Fireball is on cooldown.");
                }
            };
            ResetCount();

            Echo("hi");

            Assert.That(_changed, Is.EqualTo(2));
            Assert.That(_chat.Count, Is.EqualTo(2));
            Assert.That(_chat.GetLine(0).OwnState, Is.EqualTo(ChatOwnLineState.Sent));
            Assert.That(_chat.GetLine(0).LineId, Is.EqualTo(1u));
            Assert.That(_chat.GetLine(1).Kind, Is.EqualTo(ChatLineKind.Local));
            Assert.That(_chat.GetLine(1).LineId, Is.EqualTo(2u));
        }

        // ---------- AC Party end ----------

        [Test]
        public void test_chat_state_party_to_solo_clears()
        {
            ApplyParty(PartyState(PARTY, 1u, false, 2));
            _chat.AddLocalLine("x");
            _chat.AddOwnLine("y");
            ResetCount();

            ApplyParty(PartyState(PARTY, 2u, true, 1));

            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.That(_changed, Is.EqualTo(1));

            // the queue went too
            _chat.AddOwnLine("z");
            Reject(PartyChatRejectedReason.MessageEmpty);
            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.Rejected));
        }

        [Test]
        public void test_chat_state_disband_clears_once()
        {
            ApplyParty(PartyState(PARTY, 1u, false, 2));
            _chat.AddLocalLine("x");
            ResetCount();

            _party.OnPartyDisbanded(SERVER_TICK, Disband(PARTY));

            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_new_party_id_clears()
        {
            ApplyParty(PartyState(PARTY, 1u, false, 2));
            _chat.AddLocalLine("x");
            ResetCount();

            ApplyParty(PartyState(OTHER_PARTY, 1u, false, 3));

            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_same_party_update_keeps_lines()
        {
            ApplyParty(PartyState(PARTY, 1u, false, 2));
            _chat.AddLocalLine("x");
            ResetCount();

            ApplyParty(PartyState(PARTY, 2u, false, 3));

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_first_party_seen_keeps_lines()
        {
            _chat.AddLocalLine("Reconnected to party chat.");
            ResetCount();

            ApplyParty(PartyState(PARTY, 1u, false, 2));

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_party_zone_exit_then_same_party_keeps_lines()
        {
            ApplyParty(PartyState(PARTY, 1u, false, 2));
            _chat.AddLocalLine("x");
            ResetCount();

            _party.OnZoneExit();
            _chat.OnZoneExit();
            ApplyParty(PartyState(PARTY, 1u, false, 2));

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_party_end_with_empty_chat_raises_nothing()
        {
            ApplyParty(PartyState(PARTY, 1u, false, 2));

            ApplyParty(PartyState(PARTY, 2u, true, 1));

            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_first_party_seen_solo_clears()
        {
            _chat.AddLocalLine("x");
            ResetCount();

            ApplyParty(PartyState(PARTY, 1u, true, 1));

            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_disband_of_other_party_keeps_lines()
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientPartyStateMirror\] ignoring PartyDisbanded for party 41 \(cached 40\)"));
            ApplyParty(PartyState(PARTY, 1u, false, 2));
            _chat.AddLocalLine("x");
            ResetCount();

            _party.OnPartyDisbanded(SERVER_TICK, Disband(OTHER_PARTY));

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_new_party_after_disband_clears_disbanded_line()
        {
            ApplyParty(PartyState(PARTY, 1u, false, 2));
            _party.OnPartyDisbanded(SERVER_TICK, Disband(PARTY));
            _chat.AddLocalLine("Party has disbanded.");
            ResetCount();

            ApplyParty(PartyState(OTHER_PARTY, 1u, false, 2));

            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_clear_forgets_party_so_reconnected_line_survives_other_party()
        {
            ApplyParty(PartyState(PARTY, 1u, false, 2));
            _party.OnZoneExit();
            _chat.Clear();
            _chat.AddLocalLine("Reconnected to party chat.");
            ResetCount();

            ApplyParty(PartyState(OTHER_PARTY, 1u, false, 2));

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(_changed, Is.EqualTo(0));
        }

        // ---------- AC Zone exit ----------

        [Test]
        public void test_chat_state_zone_exit_keeps_lines_and_fails_sending_lines()
        {
            Enter();
            _chat.AddLocalLine("x");
            _chat.AddOwnLine("A");
            _chat.AddOwnLine("B");
            Echo("A");
            ResetCount();

            _chat.OnZoneExit();

            Assert.That(_chat.Count, Is.EqualTo(3));
            Assert.That(_chat.GetLine(1).OwnState, Is.EqualTo(ChatOwnLineState.Sent));
            Assert.That(_chat.GetLine(2).OwnState, Is.EqualTo(ChatOwnLineState.Failed));
            Assert.That(_chat.GetLine(2).FailKind, Is.EqualTo(ChatFailKind.NoAnswer));
            Assert.That(_changed, Is.EqualTo(1));
        }

        [Test]
        public void test_chat_state_zone_exit_empties_queue_so_later_answers_ignored()
        {
            _chat.AddOwnLine("A");
            _chat.OnZoneExit();
            ResetCount();

            Reject(PartyChatRejectedReason.MessageEmpty);

            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.NoAnswer));
            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_zone_exit_with_nothing_sending_raises_nothing()
        {
            _chat.AddLocalLine("x");
            _chat.AddOwnLine("A");
            _clock.Now = TIMEOUT;
            _chat.Tick();
            ResetCount();

            _chat.OnZoneExit();

            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_zone_exit_then_echo_of_no_answer_line_appended_as_member()
        {
            Enter();
            _chat.AddOwnLine("hi");
            _chat.OnZoneExit();

            Echo("hi");

            Assert.That(_chat.Count, Is.EqualTo(2));
            Assert.That(_chat.GetLine(0).FailKind, Is.EqualTo(ChatFailKind.NoAnswer));
            Assert.That(_chat.GetLine(1).Kind, Is.EqualTo(ChatLineKind.Member));
        }

        [Test]
        public void test_chat_state_clear_then_late_echo_appended_as_member()
        {
            Enter();
            _chat.AddOwnLine("hi");
            _chat.Clear();

            Echo("hi");

            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(Last.Kind, Is.EqualTo(ChatLineKind.Member));
        }

        [Test]
        public void test_chat_state_clear_empties_and_raises_once_then_nothing()
        {
            _chat.AddLocalLine("x");
            _chat.AddOwnLine("A");
            ResetCount();

            _chat.Clear();
            _chat.Clear();

            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.That(_changed, Is.EqualTo(1));

            _chat.AddOwnLine("B");
            Reject(PartyChatRejectedReason.MessageEmpty);
            Assert.That(Last.FailKind, Is.EqualTo(ChatFailKind.Rejected)); // A's queue entry went with the clear
        }

        [Test]
        public void test_chat_state_buffer_wraps_after_clear()
        {
            Enter();
            for (int i = 0; i < HISTORY + 5; i++)
            {
                Receive(Chat(OTHER_ID, "Bob", "a" + i));
            }

            _chat.Clear();
            for (int i = 0; i < HISTORY + 1; i++)
            {
                Receive(Chat(OTHER_ID, "Bob", "b" + i));
            }

            Assert.That(_chat.Count, Is.EqualTo(HISTORY));
            Assert.That(_chat.GetLine(0).Text, Is.EqualTo("b1"));
            Assert.That(Last.Text, Is.EqualTo("b" + HISTORY));
        }

        // ---------- AC Malformed ----------

        [Test]
        public void test_chat_state_malformed_bodies_warn_once_per_type()
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientChatState\] ignoring a malformed PartyChatMessage body \(3 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientChatState\] ignoring a malformed PartyChatRejected body \(2 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientChatState\] ignoring a malformed PartyChatThrottled body \(1 bytes\)"));
            _chat.AddOwnLine("A");
            ResetCount();

            for (int i = 0; i < 2; i++)
            {
                _chat.OnPartyChatMessage(SERVER_TICK, new byte[3]);
                _chat.OnPartyChatRejected(SERVER_TICK, new byte[2]);
                _chat.OnPartyChatThrottled(SERVER_TICK, new byte[1]);
            }

            LogAssert.NoUnexpectedReceived();
            Assert.That(_chat.Count, Is.EqualTo(1));
            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sending));
            Assert.That(_changed, Is.EqualTo(0));

            // valid messages are still handled after the warnings
            Receive(Chat(OTHER_ID, "Bob", "ok"));
            Throttle();
            Assert.That(_chat.Count, Is.EqualTo(2));
            Assert.That(_chat.GetLine(0).FailKind, Is.EqualTo(ChatFailKind.Throttled));
            Assert.That(_changed, Is.EqualTo(2));
        }

        [Test]
        public void test_chat_state_chat_message_with_wrong_text_length_is_malformed()
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientChatState\] ignoring a malformed PartyChatMessage body"));
            byte[] padded = Chat(OTHER_ID, "Bob", "hi");
            Array.Resize(ref padded, padded.Length + 1); // text length no longer matches the remaining bytes

            Receive(padded);

            Assert.That(_chat.Count, Is.EqualTo(0));
            Assert.That(_changed, Is.EqualTo(0));
        }

        [Test]
        public void test_chat_state_rejection_with_undefined_reason_is_malformed()
        {
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientChatState\] ignoring a malformed PartyChatRejected body \(1 bytes\)"));
            _chat.AddOwnLine("A");

            _chat.OnPartyChatRejected(SERVER_TICK, new byte[] { 200 });

            Assert.That(Last.OwnState, Is.EqualTo(ChatOwnLineState.Sending));
        }

        // ---------- AC No allocation ----------

        [Test]
        public void test_chat_state_tick_and_answers_do_not_allocate()
        {
            // Arrange: A at 0 and B at 5 waiting; warm up each path once
            _chat.AddOwnLine("A");
            _clock.Now = 5.0;
            _chat.AddOwnLine("B");
            _chat.AddOwnLine("C");
            _chat.AddOwnLine("D");
            byte[] rejected = Rejected(PartyChatRejectedReason.MessageEmpty);
            _clock.Now = TIMEOUT;
            _chat.Tick(); // A expires (warm-up)

            // Act / Assert
            _clock.Now = TIMEOUT + 1.0;
            Assert.That(() => _chat.Tick(), Is.Not.AllocatingGCMemory()); // nothing expires
            _clock.Now = 5.0 + TIMEOUT;
            Assert.That(() => _chat.Tick(), Is.Not.AllocatingGCMemory()); // B, C, D expire
            Assert.That(_chat.GetLine(1).FailKind, Is.EqualTo(ChatFailKind.NoAnswer));
            Assert.That(() => _chat.OnPartyChatRejected(SERVER_TICK, rejected), Is.Not.AllocatingGCMemory());
            Assert.That(() => _chat.OnPartyChatThrottled(SERVER_TICK, ThrottledBody), Is.Not.AllocatingGCMemory());
            Assert.That(_chat.GetLine(0).FailKind, Is.EqualTo(ChatFailKind.Rejected));
            Assert.That(_chat.GetLine(1).FailKind, Is.EqualTo(ChatFailKind.Throttled));
            Assert.That(() => _chat.OnPartyChatRejected(SERVER_TICK, rejected), Is.Not.AllocatingGCMemory()); // C
            Assert.That(() => _chat.OnZoneExit(), Is.Not.AllocatingGCMemory());
            Assert.That(() => _chat.OnPartyChatThrottled(SERVER_TICK, ThrottledBody), Is.Not.AllocatingGCMemory()); // empty queue
        }
    }
}
