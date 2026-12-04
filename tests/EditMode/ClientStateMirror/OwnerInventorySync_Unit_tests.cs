using System;
using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.Tests.EditMode.CharacterPersistence;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>
    /// Client State Mirror Story 003 (TD-118): <see cref="OwnerInventorySyncEntryResponder"/> and
    /// <see cref="OwnerInventorySyncSessionListener"/> over a real <see cref="InventoryService"/> and
    /// <see cref="OwnerInventorySyncSender"/> with a recording outbox.
    /// </summary>
    [TestFixture]
    internal sealed class OwnerInventorySync_Unit_Tests
    {
        private const uint CLIENT_A = 31u;
        private const uint CLIENT_UNKNOWN = 32u;
        private const uint CHARACTER_RAW = 310u;
        private const uint POTION = MvpItemFixture.HP_POTION_SMALL;
        private const byte MAX_ENHANCEMENT_LEVEL = 10;
        private const ushort INNER_MARKER = 0x7F01;
        private static readonly CharacterID CHARACTER = new CharacterID(CHARACTER_RAW);
        private static readonly EntityID ENTITY = new EntityID(5u);

        private MvpItemFixture _items;
        private InventoryService _inventory;
        private RecordingOutbox _outbox;
        private OwnerInventorySyncSender _sender;
        private ZoneConnectionCharacterDirectory _directory;

        private sealed class RecordingOutbox : IClientMessageOutbox
        {
            public readonly List<(uint Client, ushort Type)> Sent = new List<(uint, ushort)>();
            public bool Throw;

            public void Enqueue(uint clientId, ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
            {
                if (Throw)
                {
                    throw new InvalidOperationException("outbox boom");
                }

                Sent.Add((clientId, messageTypeId));
            }

            public int CountOf(uint client, ushort type)
            {
                int n = 0;
                foreach ((uint c, ushort t) in Sent)
                {
                    n += c == client && t == type ? 1 : 0;
                }

                return n;
            }

            public int IndexOf(ushort type)
            {
                for (int i = 0; i < Sent.Count; i++)
                {
                    if (Sent[i].Type == type)
                    {
                        return i;
                    }
                }

                return -1;
            }
        }

        // Records its calls and enqueues a marker so the order against the full sync is visible in the outbox.
        private sealed class InnerResponder : IZoneEntryResponder
        {
            private readonly RecordingOutbox _outbox;
            public int SessionReadyCalls;
            public int SnapshotCalls;

            public InnerResponder(RecordingOutbox outbox) { _outbox = outbox; }

            public void SendSessionReady(uint clientId) { SessionReadyCalls++; }

            public void SendSkillCooldownSnapshot(uint clientId, EntityID entityId)
            {
                SnapshotCalls++;
                _outbox.Enqueue(clientId, INNER_MARKER, default, false);
            }
        }

        [SetUp]
        public void SetUp()
        {
            _items = new MvpItemFixture();
            _inventory = new InventoryService(_items.Database, () => 0u, MAX_ENHANCEMENT_LEVEL);
            _inventory.RegisterCharacter(CHARACTER);
            _outbox = new RecordingOutbox();
            _sender = new OwnerInventorySyncSender(_inventory, _outbox);
            _directory = new ZoneConnectionCharacterDirectory();
            _directory.Add(CLIENT_A, CHARACTER);
        }

        [TearDown]
        public void TearDown()
        {
            _sender.Dispose();
            _items.Dispose();
        }

        private void ChangeBag()
        {
            Assert.IsTrue(_inventory.Pickup(CHARACTER, new ItemID(POTION), 1).Success);
        }

        // ---- OwnerInventorySyncEntryResponder ----

        [Test]
        public void test_owner_sync_entry_responder_runs_the_inner_snapshot_before_the_full_sync()
        {
            // Arrange
            var inner = new InnerResponder(_outbox);
            var responder = new OwnerInventorySyncEntryResponder(inner, _sender, _directory);

            // Act
            responder.SendSkillCooldownSnapshot(CLIENT_A, ENTITY);

            // Assert
            Assert.That(inner.SnapshotCalls, Is.EqualTo(1));
            Assert.That(_outbox.CountOf(CLIENT_A, InventoryFullSync.MessageTypeId), Is.EqualTo(1), "one full sync");
            Assert.That(_outbox.IndexOf(INNER_MARKER), Is.LessThan(_outbox.IndexOf(InventoryFullSync.MessageTypeId)), "inner first");
        }

        [Test]
        public void test_owner_sync_entry_responder_session_ready_goes_to_the_inner_responder_only()
        {
            // Arrange
            var inner = new InnerResponder(_outbox);
            var responder = new OwnerInventorySyncEntryResponder(inner, _sender, _directory);

            // Act
            responder.SendSessionReady(CLIENT_A);

            // Assert
            Assert.That(inner.SessionReadyCalls, Is.EqualTo(1));
            Assert.That(_outbox.Sent.Count, Is.EqualTo(0), "the full sync waits for the snapshot call");
        }

        [Test]
        public void test_owner_sync_entry_responder_skips_an_unknown_client_silently()
        {
            // Arrange
            var inner = new InnerResponder(_outbox);
            var responder = new OwnerInventorySyncEntryResponder(inner, _sender, _directory);

            // Act
            Assert.DoesNotThrow(() => responder.SendSkillCooldownSnapshot(CLIENT_UNKNOWN, ENTITY));

            // Assert
            Assert.That(inner.SnapshotCalls, Is.EqualTo(1), "the inner responder still ran");
            Assert.That(_outbox.CountOf(CLIENT_UNKNOWN, InventoryFullSync.MessageTypeId), Is.EqualTo(0));
        }

        [Test]
        public void test_owner_sync_entry_responder_logs_a_throwing_sender_once_and_does_not_throw()
        {
            // Arrange: the outbox throws, so the sender's full sync throws.
            var inner = new QuietInner();
            var responder = new OwnerInventorySyncEntryResponder(inner, _sender, _directory);
            _outbox.Throw = true;
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[OwnerInventorySyncEntryResponder\] FullSyncThrew"));

            // Act + Assert: two entries, one log (an unexpected second log would fail the test).
            Assert.DoesNotThrow(() => responder.SendSkillCooldownSnapshot(CLIENT_A, ENTITY));
            Assert.DoesNotThrow(() => responder.SendSkillCooldownSnapshot(CLIENT_A, ENTITY));
            Assert.That(inner.SnapshotCalls, Is.EqualTo(2), "the inner responder ran both times");
        }

        private sealed class QuietInner : IZoneEntryResponder
        {
            public int SnapshotCalls;

            public void SendSessionReady(uint clientId) { }

            public void SendSkillCooldownSnapshot(uint clientId, EntityID entityId) { SnapshotCalls++; }
        }

        [Test]
        public void test_owner_sync_entry_responder_rejects_null_arguments()
        {
            // Arrange
            var inner = new QuietInner();

            // Act + Assert: each null argument is refused.
            Assert.Throws<ArgumentNullException>(() => new OwnerInventorySyncEntryResponder(null, _sender, _directory));
            Assert.Throws<ArgumentNullException>(() => new OwnerInventorySyncEntryResponder(inner, null, _directory));
            Assert.Throws<ArgumentNullException>(() => new OwnerInventorySyncEntryResponder(inner, _sender, null));
        }

        [Test]
        public void test_owner_sync_entry_responder_unregistered_character_gets_an_all_empty_full_sync_without_throwing()
        {
            // Arrange: the directory knows the client, but the character's bag was never registered (a caller bug: production
            // loads the record, which registers the bag, before entry). InventoryService logs that bug per slot read.
            var unregistered = new CharacterID(CHARACTER_RAW + 1u);
            _directory.Add(CLIENT_UNKNOWN, unregistered);
            var responder = new OwnerInventorySyncEntryResponder(new QuietInner(), _sender, _directory);
            // The per-slot error count belongs to InventoryService, not to this decorator; the flag is per test (log scope).
            LogAssert.ignoreFailingMessages = true;

            // Act
            Assert.DoesNotThrow(() => responder.SendSkillCooldownSnapshot(CLIENT_UNKNOWN, ENTITY));

            // Assert: one full sync still goes out, so the client's bag is not left stale.
            Assert.That(_outbox.CountOf(CLIENT_UNKNOWN, InventoryFullSync.MessageTypeId), Is.EqualTo(1));
        }

        // ---- OwnerInventorySyncSessionListener ----

        [Test]
        public void test_owner_sync_session_listener_remove_client_stops_updates_to_that_client()
        {
            // Arrange
            var listener = new OwnerInventorySyncSessionListener(_sender);
            _sender.OnSessionReadySent(CLIENT_A, CHARACTER);
            ChangeBag();
            Assert.That(_outbox.CountOf(CLIENT_A, InventorySlotUpdate.MessageTypeId), Is.EqualTo(1), "positive control");

            // Act
            listener.RemoveClient(CLIENT_A);
            ChangeBag();

            // Assert
            Assert.That(_outbox.CountOf(CLIENT_A, InventorySlotUpdate.MessageTypeId), Is.EqualTo(1), "no second update");
        }

        [Test]
        public void test_owner_sync_session_listener_ignores_add_client_and_an_unknown_client()
        {
            // Arrange
            var listener = new OwnerInventorySyncSessionListener(_sender);
            _sender.OnSessionReadySent(CLIENT_A, CHARACTER);

            // Act
            Assert.DoesNotThrow(() => listener.AddClient(CLIENT_A));
            Assert.DoesNotThrow(() => listener.RemoveClient(CLIENT_UNKNOWN));
            ChangeBag();

            // Assert: the other client's mapping is untouched.
            Assert.That(_outbox.CountOf(CLIENT_A, InventorySlotUpdate.MessageTypeId), Is.EqualTo(1));
        }

        [Test]
        public void test_owner_sync_session_listener_late_remove_of_a_replaced_client_keeps_the_new_mapping()
        {
            // Arrange: the character reconnected on a new client id before the old id's close arrived.
            var listener = new OwnerInventorySyncSessionListener(_sender);
            _sender.OnSessionReadySent(CLIENT_A, CHARACTER);
            _sender.OnSessionReadySent(CLIENT_UNKNOWN, CHARACTER);

            // Act
            listener.RemoveClient(CLIENT_A);
            ChangeBag();

            // Assert
            Assert.That(_outbox.CountOf(CLIENT_UNKNOWN, InventorySlotUpdate.MessageTypeId), Is.EqualTo(1));
            Assert.That(_outbox.CountOf(CLIENT_A, InventorySlotUpdate.MessageTypeId), Is.EqualTo(0));
        }

        [Test]
        public void test_owner_sync_session_listener_logs_a_throwing_session_once_and_does_not_throw()
        {
            // Arrange
            var session = new ThrowingSession();
            var listener = new OwnerInventorySyncSessionListener(session);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[OwnerInventorySyncSessionListener\] DisconnectThrew"));

            // Act: two closes, one log (an unexpected second log would fail the test).
            Assert.DoesNotThrow(() => listener.RemoveClient(CLIENT_A));
            Assert.DoesNotThrow(() => listener.RemoveClient(CLIENT_A));

            // Assert
            Assert.That(session.DisconnectCalls, Is.EqualTo(2), "the session was called both times");
        }

        private sealed class ThrowingSession : IOwnerInventorySyncSession
        {
            public int DisconnectCalls;

            public void OnSessionReadySent(uint clientId, CharacterID characterId) { }

            public void OnClientDisconnected(uint clientId)
            {
                DisconnectCalls++;
                throw new InvalidOperationException("session boom");
            }
        }

        [Test]
        public void test_owner_sync_session_listener_rejects_a_null_sender()
        {
            // Arrange: no session.
            IOwnerInventorySyncSession missing = null;

            // Act + Assert
            Assert.Throws<ArgumentNullException>(() => new OwnerInventorySyncSessionListener(missing));
        }
    }
}
