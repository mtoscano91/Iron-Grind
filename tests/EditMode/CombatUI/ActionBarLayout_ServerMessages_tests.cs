using System;
using System.Collections.Generic;
using System.Reflection;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.ActionBar;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.Tests.EditMode.CharacterPersistence;
using NUnit.Framework;
using UnityEngine;
using K = IronGrind.Tests.EditMode.CombatUI.ActionBarPersistenceKit;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 003 (TR-cui-007): the server side of the layout messages. AC-1 apply, AC-2 correct + push to the
    /// sender only, AC-3 malformed, AC-4 rate limit, AC-5 push at zone entry / reconnect after SessionReady (and after
    /// InventoryFullSync with <see cref="OwnerInventorySyncSender"/> composed in the test, TD-118), AC-6 no DB write.
    /// </summary>
    [TestFixture]
    internal sealed class ActionBarLayout_ServerMessages_Tests
    {
        private const uint CLIENT_A = 1u;
        private const uint CLIENT_B = 2u;
        private const uint ENTITY_A_RAW = 501u;
        private const uint CHARACTER_A_RAW = 9001u;
        private const ushort SESSION_READY_MARKER = 0x0001; // test-only stand-in: the SessionReady codec is pending (OQ-NC-SER-2)
        private const ushort COOLDOWN_SNAPSHOT_MARKER = 0x0002;
        private const byte MAX_ENHANCEMENT_LEVEL = 10;
        private const string LOG_TAG = "[ActionBar]";

        private static readonly EntityID ENTITY_A = new EntityID(ENTITY_A_RAW);
        private static readonly CharacterID CHARACTER_A = new CharacterID(CHARACTER_A_RAW);

        private MvpItemFixture _items;
        private ActionBarLayoutStore _store;
        private RecordingOutbox _outbox;
        private FakeClassSource _classes;
        private ActionBarLayoutRateLimiter _limiter;
        private ActionBarLayoutRequestHandler _handler;
        private double _now;
        private readonly List<string> _logs = new List<string>();

        // ---- fakes ----

        private sealed class RecordingOutbox : IClientMessageOutbox
        {
            public readonly List<(uint ClientId, ushort Type, byte[] Body)> Sent = new List<(uint, ushort, byte[])>();

            public void Enqueue(uint clientId, ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
            {
                Sent.Add((clientId, messageTypeId, body.ToArray()));
            }

            public int CountOf(ushort type)
            {
                int n = 0;
                foreach (var s in Sent) n += s.Type == type ? 1 : 0;
                return n;
            }

            public int IndexOf(ushort type, int from = 0)
            {
                for (int i = from; i < Sent.Count; i++)
                {
                    if (Sent[i].Type == type) return i;
                }

                return -1;
            }
        }

        private sealed class FakeClassSource : IActionBarClassSource
        {
            public byte ClassType = K.WARRIOR;
            public bool Known = true;

            public bool TryGetClassType(EntityID entityId, out byte classType)
            {
                classType = Known ? ClassType : (byte)0;
                return Known;
            }
        }

        /// <summary>The innermost responder: records SessionReady and the cooldown snapshot as marker messages.</summary>
        private sealed class MarkerResponder : IZoneEntryResponder
        {
            private readonly IClientMessageOutbox _outbox;

            public MarkerResponder(IClientMessageOutbox outbox) => _outbox = outbox;

            public void SendSessionReady(uint clientId) => _outbox.Enqueue(clientId, SESSION_READY_MARKER, ReadOnlySpan<byte>.Empty, false);

            public void SendSkillCooldownSnapshot(uint clientId, EntityID entityId) =>
                _outbox.Enqueue(clientId, COOLDOWN_SNAPSHOT_MARKER, ReadOnlySpan<byte>.Empty, false);
        }

        /// <summary>Models the TD-118 composition: the owner sync runs right after SessionReady, inside the layout responder.</summary>
        private sealed class InventorySyncResponder : IZoneEntryResponder
        {
            private readonly IZoneEntryResponder _inner;
            private readonly OwnerInventorySyncSender _sync;
            private readonly IConnectionCharacterDirectory _directory;

            public InventorySyncResponder(IZoneEntryResponder inner, OwnerInventorySyncSender sync, IConnectionCharacterDirectory directory)
            {
                _inner = inner;
                _sync = sync;
                _directory = directory;
            }

            public void SendSessionReady(uint clientId)
            {
                _inner.SendSessionReady(clientId);
                if (_directory.TryGetCharacterId(clientId, out CharacterID character))
                {
                    _sync.OnSessionReadySent(clientId, character);
                }
            }

            public void SendSkillCooldownSnapshot(uint clientId, EntityID entityId) => _inner.SendSkillCooldownSnapshot(clientId, entityId);
        }

        // ---- setup ----

        [SetUp]
        public void SetUp()
        {
            _items = new MvpItemFixture();
            _store = new ActionBarLayoutStore();
            _outbox = new RecordingOutbox();
            _classes = new FakeClassSource();
            _now = 0.0;
            _limiter = new ActionBarLayoutRateLimiter(() => _now);
            var resolver = new ActionBarLayoutResolver(K.BuildRegistry(), new K.FakeSkillSource(), _items.Database);
            _handler = new ActionBarLayoutRequestHandler(_store, resolver, _classes, _outbox, _limiter);
            _logs.Clear();
            Application.logMessageReceived += RecordLog;
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= RecordLog;
            _items.Dispose();
        }

        private void RecordLog(string condition, string stackTrace, LogType type)
        {
            if (condition.Contains(LOG_TAG)) _logs.Add(condition);
        }

        private static InboundRequestContext Context(uint clientId = CLIENT_A) =>
            new InboundRequestContext(clientId, ENTITY_A, CHARACTER_A, SetActionBarLayout.MessageTypeId, 10u, 10u, false);

        private void Send(ActionBarLayout layout, uint clientId = CLIENT_A)
        {
            _handler.HandleRequest(Context(clientId), K.Encode(layout));
        }

        private ActionBarLayout Stored()
        {
            Assert.IsTrue(_store.TryGet(CHARACTER_A, out ActionBarLayout layout), "the store holds a layout");
            return layout;
        }

        private static ActionBarLayout ValidLayout() =>
            K.Layout(true, K.Skill(K.SKILL_L1), K.Skill(K.SKILL_L10), K.Potion(K.HP_SMALL), K.Potion(K.MP_SMALL));

        // ---- AC-1 apply ----

        [Test]
        public void test_action_bar_valid_layout_replaces_the_store_and_sends_nothing()
        {
            // Arrange
            _store.Set(CHARACTER_A, ActionBarLayout.Default);
            ActionBarLayout layout = ValidLayout();

            // Act
            Send(layout);

            // Assert
            Assert.AreEqual(layout, Stored());
            Assert.AreEqual(0, _outbox.Sent.Count, "no outbound message for a valid layout");
            Assert.AreEqual(0, _logs.Count, "no log for a valid layout");
        }

        [Test]
        public void test_action_bar_valid_layout_is_accepted_with_no_life_or_zone_state_consulted()
        {
            // Arrange: the handler depends on no death, combat or town source, so Dead / Respawning / town / combat
            // characters are treated like Alive ones (AC-1). Prove it structurally, then apply twice (last wins).
            foreach (FieldInfo field in typeof(ActionBarLayoutRequestHandler).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            {
                string name = field.FieldType.FullName ?? string.Empty;
                StringAssert.DoesNotContain("Death", name, field.Name);
                StringAssert.DoesNotContain("Combat", name, field.Name);
                StringAssert.DoesNotContain("TownHub", name, field.Name);
            }

            ActionBarLayout first = ValidLayout();
            ActionBarLayout second = K.Layout(false, K.Potion(K.HP_MEDIUM));

            // Act
            Send(first);
            Send(second);

            // Assert
            Assert.AreEqual(second, Stored(), "full-state replace: last wins");
        }

        // ---- AC-2 correct ----

        [Test]
        public void test_action_bar_invalid_slots_become_empty_and_the_corrected_layout_goes_to_the_sender_only()
        {
            // Arrange: S2 holds another class's skill, S5 a removed item, S6 a scroll; S0 and S7 (locked skill) are kept.
            ActionBarLayout sent = K.Layout(false, K.Skill(K.SKILL_L1), ActionSlot.Empty, K.Skill(K.OTHER_CLASS_SKILL),
                ActionSlot.Empty, ActionSlot.Empty, K.Potion(K.REMOVED_ITEM), K.Potion(K.SCROLL), K.Skill(K.SKILL_L10));
            ActionBarLayout expected = K.Layout(false, K.Skill(K.SKILL_L1), ActionSlot.Empty, ActionSlot.Empty,
                ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, ActionSlot.Empty, K.Skill(K.SKILL_L10));

            // Act
            Send(sent);

            // Assert
            Assert.AreEqual(expected, Stored());
            Assert.AreEqual(1, _outbox.Sent.Count, "one push");
            Assert.AreEqual(CLIENT_A, _outbox.Sent[0].ClientId, "to the sender's client only");
            Assert.AreEqual(ActionBarLayoutMessage.MessageTypeId, _outbox.Sent[0].Type);
            Assert.AreEqual(ActionBarLayout.BODY_SIZE, _outbox.Sent[0].Body.Length);
            Assert.AreEqual(expected, K.Decode(_outbox.Sent[0].Body), "the push carries the corrected layout");
            Assert.AreEqual(0, _outbox.Sent.FindAll(s => s.ClientId == CLIENT_B).Count, "no other client");
            Assert.AreEqual(1, _logs.Count, "one log line per corrected message, not one per slot");
            StringAssert.Contains("corrections=3", _logs[0]);
        }

        [Test]
        public void test_action_bar_invalid_flag_byte_is_reset_to_collapsed_and_pushed()
        {
            // Arrange
            byte[] body = K.Encode(ValidLayout());
            body[ActionBarLayout.BODY_SIZE - 1] = 7; // the expanded flag byte: only 0 and 1 are valid

            // Act
            _handler.HandleRequest(Context(), body);

            // Assert
            Assert.IsFalse(Stored().BarIsExpanded);
            Assert.AreEqual(1, _outbox.CountOf(ActionBarLayoutMessage.MessageTypeId));
            StringAssert.Contains("corrections=1", _logs[0]);
        }

        // ---- AC-3 malformed ----

        [Test]
        public void test_action_bar_40_byte_body_is_dropped_with_one_malformed_log_and_the_layout_unchanged()
        {
            // Arrange
            ActionBarLayout before = ValidLayout();
            _store.Set(CHARACTER_A, before);
            var shortBody = new byte[ActionBarLayout.BODY_SIZE - 1];

            // Act
            _handler.HandleRequest(Context(), shortBody);

            // Assert
            Assert.AreEqual(before, Stored());
            Assert.AreEqual(0, _outbox.Sent.Count);
            Assert.AreEqual(1, _logs.Count);
            StringAssert.Contains("SetActionBarLayoutMalformed", _logs[0]);
        }

        [Test]
        public void test_action_bar_registration_bounds_the_body_at_41_bytes_with_an_unlimited_tag_and_no_hold()
        {
            // Arrange
            var recorder = new RecordingDispatcher();

            // Act
            ActionBarLayoutInboundRegistration.Register(recorder, _handler);

            // Assert: a longer body is dropped by the dispatcher (MaxBodyBytes), a shorter one by the handler.
            Assert.AreEqual(1, recorder.Descriptors.Count);
            InboundRequestDescriptor descriptor = recorder.Descriptors[0];
            Assert.AreEqual(SetActionBarLayout.MessageTypeId, descriptor.MessageTypeId);
            Assert.AreEqual(RpcTypeTag.SetActionBarLayout, descriptor.RpcTypeTag);
            Assert.AreEqual(ActionBarLayout.BODY_SIZE, (int)descriptor.MaxBodyBytes);
            Assert.IsFalse(descriptor.HeldDuringIrreversibleWrite, "no dedup, no irreversible write");
            Assert.IsFalse(CrossCuttingRpcGuardChain.IsRateLimited(RpcTypeTag.SetActionBarLayout), "the handler owns the limit");
            Assert.Throws<ArgumentNullException>(() => ActionBarLayoutInboundRegistration.Register(null, _handler));
            Assert.Throws<ArgumentNullException>(() => ActionBarLayoutInboundRegistration.Register(recorder, null));
        }

        [Test]
        public void test_action_bar_unknown_class_leaves_the_layout_unchanged_pushes_it_back_and_logs_once()
        {
            // Arrange
            ActionBarLayout held = K.Layout(false, K.Potion(K.HP_SMALL));
            _store.Set(CHARACTER_A, held);
            _classes.Known = false;

            // Act: two messages.
            Send(ValidLayout());
            Send(ValidLayout());

            // Assert
            Assert.AreEqual(held, Stored());
            Assert.AreEqual(2, _outbox.CountOf(ActionBarLayoutMessage.MessageTypeId), "the held layout goes back each time");
            Assert.AreEqual(CLIENT_A, _outbox.Sent[0].ClientId);
            Assert.AreEqual(held, K.Decode(_outbox.Sent[0].Body));
            Assert.AreEqual(1, _logs.Count, "logged once per handler");
            StringAssert.Contains("SetActionBarLayoutNoClass", _logs[0]);
        }

        [Test]
        public void test_action_bar_unknown_class_with_no_held_layout_pushes_the_empty_layout()
        {
            // Arrange
            _classes.Known = false;

            // Act
            Send(ValidLayout());

            // Assert
            Assert.IsFalse(_store.TryGet(CHARACTER_A, out _), "nothing stored");
            Assert.AreEqual(ActionBarLayout.Default, K.Decode(_outbox.Sent[0].Body));
        }

        [Test]
        public void test_action_bar_valid_expanded_layout_round_trips_the_flag_without_correction()
        {
            // Arrange
            ActionBarLayout layout = K.Layout(true, K.Skill(K.SKILL_L5));

            // Act
            Send(layout);

            // Assert
            Assert.IsTrue(Stored().BarIsExpanded);
            Assert.AreEqual(0, _outbox.Sent.Count);
        }

        // ---- fault path ----

        private sealed class ThrowingStore : IActionBarLayoutStore
        {
            public bool Throw = true;
            public readonly ActionBarLayoutStore Inner = new ActionBarLayoutStore();

            public bool TryGet(CharacterID id, out ActionBarLayout layout) => Inner.TryGet(id, out layout);

            public void Set(CharacterID id, ActionBarLayout layout)
            {
                if (Throw) throw new InvalidOperationException("store failure (test)");
                Inner.Set(id, layout);
            }

            public bool Remove(CharacterID id) => Inner.Remove(id);
        }

        [Test]
        public void test_action_bar_handler_fault_is_logged_once_and_a_later_call_still_works()
        {
            // Arrange
            var store = new ThrowingStore();
            var resolver = new ActionBarLayoutResolver(K.BuildRegistry(), new K.FakeSkillSource(), _items.Database);
            var handler = new ActionBarLayoutRequestHandler(store, resolver, _classes, _outbox, _limiter);
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("SetActionBarLayoutThrew"));

            // Act: two faults (only one error), then a healthy call after the window.
            Assert.DoesNotThrow(() => handler.HandleRequest(Context(), K.Encode(ValidLayout())));
            Assert.DoesNotThrow(() => handler.HandleRequest(Context(), K.Encode(ValidLayout())));
            store.Throw = false;
            handler.HandleRequest(Context(), K.Encode(ValidLayout()));

            // Assert
            Assert.AreEqual(1, _logs.FindAll(l => l.Contains("SetActionBarLayoutThrew")).Count);
            Assert.IsTrue(store.Inner.TryGet(CHARACTER_A, out ActionBarLayout stored));
            Assert.AreEqual(ValidLayout(), stored);
        }

        // ---- AC-4 rate limit ----

        [Test]
        public void test_action_bar_ten_messages_within_one_second_apply_only_the_first_four()
        {
            // Arrange: message i holds HP potion in slot i (i < 8), and a skill in slot 0 for i >= 8.
            var layouts = new ActionBarLayout[10];
            for (int i = 0; i < layouts.Length; i++)
            {
                var slots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
                slots[i % ActionBarLayout.SLOT_COUNT] = i < ActionBarLayout.SLOT_COUNT ? K.Potion(K.HP_SMALL) : K.Skill(K.SKILL_L1);
                layouts[i] = new ActionBarLayout(slots, false);
            }

            var applied = new List<int>();

            // Act
            for (int i = 0; i < layouts.Length; i++)
            {
                _now = i * 0.1;
                Send(layouts[i]);
                if (_store.TryGet(CHARACTER_A, out ActionBarLayout now) && now == layouts[i]) applied.Add(i);
            }

            // Assert
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, applied);
            Assert.AreEqual(layouts[3], Stored());
            Assert.AreEqual(0, _logs.Count, "extras are dropped silently");
            Assert.AreEqual(0, _outbox.Sent.Count);
        }

        [Test]
        public void test_action_bar_four_at_zero_and_four_at_1_01_seconds_all_apply()
        {
            // Arrange
            int accepted = 0;

            // Act
            for (int burst = 0; burst < 2; burst++)
            {
                _now = burst == 0 ? 0.0 : 1.01;
                for (int i = 0; i < ActionBarLayoutRateLimiter.LAYOUT_MESSAGES_PER_SECOND_MAX; i++)
                {
                    var slots = new ActionSlot[ActionBarLayout.SLOT_COUNT];
                    slots[(burst * 4) + i] = K.Potion(K.HP_SMALL);
                    var layout = new ActionBarLayout(slots, false);
                    Send(layout);
                    accepted += Stored() == layout ? 1 : 0;
                }
            }

            // Assert
            Assert.AreEqual(8, accepted);
        }

        [Test]
        public void test_action_bar_malformed_messages_count_against_the_limit_and_a_limited_message_logs_nothing()
        {
            // Arrange: four malformed bodies at t = 0 use the whole window (the limit is checked before the decode).
            for (int i = 0; i < ActionBarLayoutRateLimiter.LAYOUT_MESSAGES_PER_SECOND_MAX; i++)
            {
                _handler.HandleRequest(Context(), new byte[ActionBarLayout.BODY_SIZE - 1]);
            }

            int logsBefore = _logs.Count;

            // Act
            Send(ValidLayout());

            // Assert
            Assert.AreEqual(4, logsBefore, "one malformed log each");
            Assert.IsFalse(_store.TryGet(CHARACTER_A, out _), "the fifth message was dropped");
            Assert.AreEqual(logsBefore, _logs.Count, "dropped silently");
        }

        [Test]
        public void test_action_bar_rate_limit_is_per_character()
        {
            // Arrange
            var characterB = new CharacterID(CHARACTER_A_RAW + 1u);
            for (int i = 0; i < ActionBarLayoutRateLimiter.LAYOUT_MESSAGES_PER_SECOND_MAX; i++) Send(ValidLayout());
            var contextB = new InboundRequestContext(CLIENT_B, ENTITY_A, characterB, SetActionBarLayout.MessageTypeId, 10u, 10u, false);

            // Act
            _handler.HandleRequest(contextB, K.Encode(ValidLayout()));

            // Assert
            Assert.IsTrue(_store.TryGet(characterB, out ActionBarLayout stored), "B's message is applied");
            Assert.AreEqual(ValidLayout(), stored);
        }

        [Test]
        public void test_action_bar_rate_limiter_window_boundary_and_release()
        {
            // Arrange
            var limiter = new ActionBarLayoutRateLimiter(() => _now);
            for (int i = 0; i < ActionBarLayoutRateLimiter.LAYOUT_MESSAGES_PER_SECOND_MAX; i++) Assert.IsTrue(limiter.TryAcquire(CHARACTER_A));

            // Act / Assert: just inside the window: dropped; exactly one window old: no longer counts.
            _now = 0.999;
            Assert.IsFalse(limiter.TryAcquire(CHARACTER_A));
            _now = 1.0;
            Assert.IsTrue(limiter.TryAcquire(CHARACTER_A));

            // Release drops the window: a full burst is accepted again at once.
            limiter.Release(CHARACTER_A);
            Assert.AreEqual(0, limiter.TrackedCharacterCount);
            for (int i = 0; i < ActionBarLayoutRateLimiter.LAYOUT_MESSAGES_PER_SECOND_MAX; i++) Assert.IsTrue(limiter.TryAcquire(CHARACTER_A));
            Assert.AreEqual(4, ActionBarLayoutRateLimiter.LAYOUT_MESSAGES_PER_SECOND_MAX, "server config value 4/s");
        }

        // ---- AC-5 push ----

        [Test]
        public void test_action_bar_layout_is_pushed_once_at_entry_and_once_at_reconnect_after_session_ready()
        {
            // Arrange
            ActionBarLayout held = ValidLayout();
            _store.Set(CHARACTER_A, held);
            var directory = new ZoneConnectionCharacterDirectory();
            directory.Add(CLIENT_A, CHARACTER_A);
            var responder = new ActionBarLayoutEntryResponder(new MarkerResponder(_outbox), _store, directory, _outbox);

            // Act 1: zone entry (ZoneEntryCompletion's call order).
            responder.SendSessionReady(CLIENT_A);
            responder.SendSkillCooldownSnapshot(CLIENT_A, ENTITY_A);

            // Assert 1
            Assert.AreEqual(1, _outbox.CountOf(ActionBarLayoutMessage.MessageTypeId));
            int ready = _outbox.IndexOf(SESSION_READY_MARKER);
            int push = _outbox.IndexOf(ActionBarLayoutMessage.MessageTypeId);
            Assert.Less(ready, push, "after SessionReady");
            Assert.AreEqual(CLIENT_A, _outbox.Sent[push].ClientId);
            Assert.AreEqual(held, K.Decode(_outbox.Sent[push].Body));

            // Act 2: same-zone token reconnect on a new connection.
            directory.Remove(CLIENT_A);
            directory.Add(CLIENT_B, CHARACTER_A);
            int before = _outbox.Sent.Count;
            responder.SendSessionReady(CLIENT_B);
            responder.SendSkillCooldownSnapshot(CLIENT_B, ENTITY_A);

            // Assert 2
            Assert.AreEqual(2, _outbox.CountOf(ActionBarLayoutMessage.MessageTypeId), "once per entry");
            int ready2 = _outbox.IndexOf(SESSION_READY_MARKER, before);
            int push2 = _outbox.IndexOf(ActionBarLayoutMessage.MessageTypeId, before);
            Assert.Less(ready2, push2);
            Assert.AreEqual(CLIENT_B, _outbox.Sent[push2].ClientId);
        }

        [Test]
        public void test_action_bar_layout_push_follows_inventory_full_sync_when_the_owner_sync_is_composed()
        {
            // Arrange: TD-118 composition modelled in the test (the live zone does not compose the sender yet).
            var inventory = new InventoryService(_items.Database, () => 0u, MAX_ENHANCEMENT_LEVEL);
            inventory.RegisterCharacter(CHARACTER_A);
            using var sync = new OwnerInventorySyncSender(inventory, _outbox);
            _store.Set(CHARACTER_A, ValidLayout());
            var directory = new ZoneConnectionCharacterDirectory();
            directory.Add(CLIENT_A, CHARACTER_A);
            var responder = new ActionBarLayoutEntryResponder(
                new InventorySyncResponder(new MarkerResponder(_outbox), sync, directory), _store, directory, _outbox);

            // Act
            responder.SendSessionReady(CLIENT_A);
            responder.SendSkillCooldownSnapshot(CLIENT_A, ENTITY_A);

            // Assert: SessionReady -> InventoryFullSync -> ActionBarLayout (outbox order).
            int ready = _outbox.IndexOf(SESSION_READY_MARKER);
            int fullSync = _outbox.IndexOf(InventoryFullSync.MessageTypeId);
            int push = _outbox.IndexOf(ActionBarLayoutMessage.MessageTypeId);
            Assert.GreaterOrEqual(fullSync, 0, "the full sync was sent (no hold open)");
            Assert.Less(ready, fullSync);
            Assert.Less(fullSync, push);
            Assert.AreEqual(1, _outbox.CountOf(ActionBarLayoutMessage.MessageTypeId));
        }

        [Test]
        public void test_action_bar_entry_without_a_held_layout_pushes_the_empty_layout_and_skips_unknown_clients()
        {
            // Arrange
            var directory = new ZoneConnectionCharacterDirectory();
            directory.Add(CLIENT_A, CHARACTER_A);
            var responder = new ActionBarLayoutEntryResponder(new MarkerResponder(_outbox), _store, directory, _outbox);

            // Act
            responder.SendSkillCooldownSnapshot(CLIENT_A, ENTITY_A);
            responder.SendSkillCooldownSnapshot(CLIENT_B, ENTITY_A);

            // Assert
            Assert.AreEqual(1, _outbox.CountOf(ActionBarLayoutMessage.MessageTypeId), "client B is not in the directory");
            Assert.AreEqual(ActionBarLayout.Default, K.Decode(_outbox.Sent[_outbox.IndexOf(ActionBarLayoutMessage.MessageTypeId)].Body));
        }

        // ---- AC-6 no DB ----

        [Test]
        public void test_action_bar_handler_has_no_path_to_persistence()
        {
            // Arrange / Act: every dependency the handler holds.
            var dependencyTypes = new List<Type>();
            foreach (FieldInfo field in typeof(ActionBarLayoutRequestHandler).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            {
                dependencyTypes.Add(field.FieldType);
            }

            // Assert: no persistence service, record store or write queue can be reached, so no save call is possible.
            foreach (Type type in dependencyTypes)
            {
                Assert.IsFalse(typeof(CharacterPersistenceService).IsAssignableFrom(type), type.Name);
                Assert.IsFalse(typeof(ICharacterRecordStore).IsAssignableFrom(type), type.Name);
                Assert.IsFalse(typeof(CharacterWriteQueue).IsAssignableFrom(type), type.Name);
            }

            // And a handled message changes only the in-memory store.
            Send(ValidLayout());
            Assert.AreEqual(ValidLayout(), Stored());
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
    }
}
