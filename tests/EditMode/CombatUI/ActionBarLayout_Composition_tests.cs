#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.NpcInteraction;
using IronGrind.ServerLogic.ActionBar;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.Tests.EditMode.DeathAndRespawn;
using IronGrind.Tests.EditMode.Navigation;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>
    /// Combat UI Story 003 (TR-cui-007) through the composed zone server: the <c>SetActionBarLayout</c> handler is registered
    /// on the real dispatcher, the correction push reaches the sender through the real outbox, the slot-release listener
    /// sits in the release composite and drops the rate-limit window, and no record store write happens (AC-6).
    /// </summary>
    [TestFixture]
    internal sealed class ActionBarLayout_Composition_Tests
    {
        private const uint FIRST_ZONE_CHARACTER = 9700u;
        private const uint ACCOUNT_OFFSET = 70000u;
        private const uint UNKNOWN_ENTITY_RAW = 0x00FFFFFEu;
        private const byte TEST_CLASS = 1;            // the rig's class registry has no skills for it
        private const uint FOREIGN_SKILL_ID = 777u;  // so any skill id is "not a skill of the class" and is corrected

        private readonly List<NavCompositionRig> _rigs = new List<NavCompositionRig>();
        private uint _nextCharacter;
        private uint _sequence;
        private double _now;

        [SetUp]
        public void SetUp()
        {
            _nextCharacter = FIRST_ZONE_CHARACTER;
            _sequence = 1u;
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

        /// <summary>A record store that counts every write (AC-6 persistence fake). Reads find nothing.</summary>
        private sealed class CountingRecordStore : ICharacterRecordStore
        {
            public int Writes;

            public Task<CharacterRecord> FetchAsync(CharacterID id, CancellationToken ct) => Task.FromResult<CharacterRecord>(null);

            public Task<bool> InsertAsync(CharacterRecord record, CancellationToken ct)
            {
                Interlocked.Increment(ref Writes);
                return Task.FromResult(true);
            }

            public Task<int> UpdateAsync(CharacterRecord record, uint expectedSaveVersion, CancellationToken ct)
            {
                Interlocked.Increment(ref Writes);
                return Task.FromResult(1);
            }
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

        private EntityID AddPlayer(NavCompositionRig rig, out CharacterID character, out uint raw)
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
            rig.Comp.ZoneLeveling.RegisterPlayerClassType(player, TEST_CLASS);
            return player;
        }

        private void SendLayoutBody(NavCompositionRig rig, uint client, EntityID sender, byte[] body)
        {
            var message = new byte[ClientEntityMessageEnvelope.WireSize + body.Length];
            var envelope = new ClientEntityMessageEnvelope(SetActionBarLayout.MessageTypeId, _sequence++,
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

        private static IReadOnlyList<IZoneSlotReleaseListener> ReleaseListeners(NavCompositionRig rig)
        {
            FieldInfo field = rig.Comp.ZoneInstancing.Pool.GetType().GetField("_releaseListener", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "ZoneSlotPool has no _releaseListener field");
            return ((CompositeZoneSlotReleaseListener)field.GetValue(rig.Comp.ZoneInstancing.Pool)).Listeners;
        }

        private static int IndexOf(IReadOnlyList<IZoneSlotReleaseListener> listeners, object target)
        {
            for (int i = 0; i < listeners.Count; i++)
            {
                if (ReferenceEquals(listeners[i], target)) return i;
            }

            return -1;
        }

        private static void AssertReleaseOrder(NavCompositionRig rig)
        {
            IReadOnlyList<IZoneSlotReleaseListener> listeners = ReleaseListeners(rig);
            int actionBar = IndexOf(listeners, rig.Comp.ActionBarSessionListener);
            int guardChain = IndexOf(listeners, rig.Comp.SessionAuthority);
            int combat = IndexOf(listeners, rig.Comp.AutoAttackCombat);

            Assert.GreaterOrEqual(actionBar, 0, "the action bar listener is in the release composite");
            Assert.Less(actionBar, guardChain, "the window is dropped before the guard-chain removal");
            Assert.AreEqual(listeners.Count - 1, combat, "Combat stays last");
        }

        private static byte[] Body(ActionBarLayout layout) => ActionBarPersistenceKit.Encode(layout);

        // ---- registration and the push through the composed zone ----

        [Test]
        public void test_action_bar_composition_exposes_handler_limiter_and_listener_with_the_default_limit()
        {
            // Arrange / Act
            NavCompositionRig rig = StartedRig();

            // Assert
            Assert.IsNotNull(rig.Comp.ActionBarLayoutHandler);
            Assert.IsNotNull(rig.Comp.ActionBarLayoutRateLimiter);
            Assert.IsNotNull(rig.Comp.ActionBarSessionListener);
            Assert.AreEqual(ActionBarLayoutRateLimiter.LAYOUT_MESSAGES_PER_SECOND_MAX, rig.Comp.ActionBarLayoutRateLimiter.MaxPerWindow);
        }

        [Test]
        public void test_action_bar_valid_layout_through_the_composed_zone_is_stored_with_no_push()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out CharacterID charA, out uint clientA);
            ActionBarLayout layout = ActionBarPersistenceKit.Layout(true);

            // Act
            SendLayoutBody(rig, clientA, a, Body(layout));
            rig.Net.FireTick();

            // Assert
            Assert.IsTrue(rig.Comp.ActionBarLayouts.TryGet(charA, out ActionBarLayout stored), "the dispatcher reached the handler");
            Assert.AreEqual(layout, stored);
            Assert.AreEqual(0, SentToClientOfType(rig, clientA, ActionBarLayoutMessage.MessageTypeId));
        }

        [Test]
        public void test_action_bar_corrected_layout_through_the_composed_zone_is_pushed_to_the_sender_only()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out CharacterID charA, out uint clientA);
            AddPlayer(rig, out _, out uint clientB);
            ActionBarLayout sent = ActionBarPersistenceKit.Layout(false, ActionBarPersistenceKit.Skill(FOREIGN_SKILL_ID));

            // Act
            SendLayoutBody(rig, clientA, a, Body(sent));
            rig.Net.FireTick();

            // Assert
            Assert.IsTrue(rig.Comp.ActionBarLayouts.TryGet(charA, out ActionBarLayout stored));
            Assert.AreEqual(ActionBarLayout.Default, stored, "the foreign skill became Empty");
            Assert.AreEqual(1, SentToClientOfType(rig, clientA, ActionBarLayoutMessage.MessageTypeId), "one push to the sender");
            Assert.AreEqual(0, SentToClientOfType(rig, clientB, ActionBarLayoutMessage.MessageTypeId), "none to another client");
        }

        [Test]
        public void test_action_bar_entry_responder_wraps_the_cooldown_snapshot_responder()
        {
            // Arrange / Act
            NavCompositionRig rig = StartedRig();

            // Assert
            Assert.IsInstanceOf<ActionBarLayoutEntryResponder>(rig.Comp.EntryResponder.Target);
        }

        // ---- release ----

        [Test]
        public void test_action_bar_release_composite_contains_the_listener_before_the_guard_chain()
        {
            NavCompositionRig rig = StartedRig();
            Assert.IsNull(rig.Comp.DeathAndRespawn, "this rig has the branch without death-and-respawn");

            AssertReleaseOrder(rig);
        }

        [Test]
        public void test_action_bar_release_composite_with_death_and_respawn_contains_the_listener_before_the_guard_chain()
        {
            NavCompositionRig rig = StartedRig(withDeathAndRespawn: true);
            Assert.IsNotNull(rig.Comp.DeathAndRespawn, "this rig has the death-and-respawn branch");

            AssertReleaseOrder(rig);
        }

        [Test]
        public void test_action_bar_slot_release_drops_only_that_characters_rate_limit_window()
        {
            // Arrange: both characters use their full window.
            NavCompositionRig rig = StartedRig();
            EntityID a = AddPlayer(rig, out CharacterID charA, out _);
            AddPlayer(rig, out CharacterID charB, out _);
            ActionBarLayoutRateLimiter limiter = rig.Comp.ActionBarLayoutRateLimiter;
            for (int i = 0; i < ActionBarLayoutRateLimiter.LAYOUT_MESSAGES_PER_SECOND_MAX; i++)
            {
                Assert.IsTrue(limiter.TryAcquire(charA));
                Assert.IsTrue(limiter.TryAcquire(charB));
            }

            // Act
            Assert.IsTrue(rig.Comp.ZoneInstancing.Pool.ReleasePlayer(a));

            // Assert: A's window is gone (accepted at once, same clock); B is still limited.
            Assert.IsTrue(limiter.TryAcquire(charA), "A's window was dropped at release");
            Assert.IsFalse(limiter.TryAcquire(charB), "B's window is untouched");
        }

        [Test]
        public void test_action_bar_listener_ignores_a_mob_and_an_unknown_entity()
        {
            // Arrange
            NavCompositionRig rig = StartedRig();
            ZoneSlotPool pool = rig.Comp.ZoneInstancing.Pool;
            AddPlayer(rig, out CharacterID charA, out _);
            Assert.IsTrue(rig.Comp.ActionBarLayoutRateLimiter.TryAcquire(charA));
            Assert.IsTrue(pool.TryAllocateMob(pool.Zone, out _, out EntityID mob));

            // Act
            Assert.DoesNotThrow(() => rig.Comp.ActionBarSessionListener.BeforeRelease(mob));
            Assert.DoesNotThrow(() => rig.Comp.ActionBarSessionListener.BeforeRelease(new EntityID(UNKNOWN_ENTITY_RAW)));

            // Assert
            Assert.AreEqual(1, rig.Comp.ActionBarLayoutRateLimiter.TrackedCharacterCount);
        }

        [Test]
        public void test_action_bar_listener_rejects_null_arguments()
        {
            NavCompositionRig rig = StartedRig();
            Assert.Throws<ArgumentNullException>(() => new ActionBarSessionListener(null, rig.Comp.ZoneInstancing.Pool));
            Assert.Throws<ArgumentNullException>(() => new ActionBarSessionListener(new ActionBarLayoutRateLimiter(() => 0.0), null));
        }

        // ---- AC-6 no DB ----

        [Test]
        public void test_action_bar_valid_corrected_and_malformed_messages_make_no_record_store_write()
        {
            // Arrange
            var store = new CountingRecordStore();
            NavCompositionRig rig = StartedRig(r => r.Comp.RecordStoreOverride = store);
            EntityID a = AddPlayer(rig, out CharacterID charA, out uint clientA);
            int before = store.Writes;

            // Act: valid, corrected, malformed (40 bytes), one per tick.
            SendLayoutBody(rig, clientA, a, Body(ActionBarPersistenceKit.Layout(true)));
            rig.Net.FireTick();
            SendLayoutBody(rig, clientA, a, Body(ActionBarPersistenceKit.Layout(false, ActionBarPersistenceKit.Skill(FOREIGN_SKILL_ID))));
            rig.Net.FireTick();
            SendLayoutBody(rig, clientA, a, new byte[ActionBarLayout.BODY_SIZE - 1]);
            rig.Net.FireTick();

            // Assert
            Assert.IsTrue(rig.Comp.ActionBarLayouts.TryGet(charA, out _), "the messages were handled");
            Assert.AreEqual(before, store.Writes, "no record store write because of SetActionBarLayout");
        }
    }
}
#endif
