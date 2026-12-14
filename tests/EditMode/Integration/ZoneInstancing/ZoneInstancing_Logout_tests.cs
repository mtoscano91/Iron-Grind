using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Session;
using IronGrind.Currency;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.Tests.EditMode.CharacterPersistence;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is =UnityEngine.TestTools.Constraints.Is;
using PendingPurchaseRecord = IronGrind.CharacterPersistence.PendingPurchaseRecord;

namespace IronGrind.Tests.EditMode.Integration.ZoneInstancing
{
    /// <summary>
    /// TD-103 (quick spec <c>design/quick-specs/client-logout-2026-12-11.md</c>): the zone's <see cref="LogoutRequest"/>
    /// handling through the real <see cref="ZoneInstancingWiring"/>, <see cref="ConnectionStateMachine"/> and
    /// <see cref="SessionEndCoordinator"/>, over fake persistence / outbox / party / disconnector; ticks are advanced by hand.
    /// AC-2..AC-6 and AC-9 (client-side AC-1, AC-7, AC-8 are in <c>ClientZoneSession_tests</c>).
    /// </summary>
    [TestFixture]
    internal sealed class ZoneInstancing_Logout_Tests
    {
        private const uint ZONE_RAW = 7u;
        private const int HZ = 20;
        private const uint HEARTBEAT_TIMEOUT_TICKS = 10u * HZ;
        private const uint ACCOUNT_OFFSET = 900u;
        private const uint CLIENT_A = 1u;
        private const uint OBSERVER = 4u;
        private const uint UNKNOWN_CLIENT = 77u;
        private static readonly TimeSpan DRAIN_TIMEOUT = TimeSpan.FromMilliseconds(200);
        private static readonly Regex UnexpectedLogout = new Regex("UnexpectedLogoutRequest");

        private static ZoneID Zone => new ZoneID(ZONE_RAW);

        private struct P
        {
            public EntityID Entity;
            public CharacterID Character;
            public uint Client;
            public uint Account;
        }

        private sealed class FakeTicks : IServerTickSource
        {
            public uint Now;

            public uint ServerTickNumber => Now;
        }

        private sealed class FakeOutbox : IClientMessageOutbox
        {
            public readonly List<(uint Client, ushort Type, byte[] Body)> Sent = new List<(uint, ushort, byte[])>();

            public void Enqueue(uint clientId, ushort messageTypeId, ReadOnlySpan<byte> body, bool isCapExempt)
            {
                Sent.Add((clientId, messageTypeId, body.ToArray()));
            }

            public List<PlayerLeftZone> LeftFor(uint client)
            {
                var result = new List<PlayerLeftZone>();
                foreach ((uint c, ushort t, byte[] b) in Sent)
                {
                    if (c == client && t == PlayerLeftZone.MessageTypeId)
                    {
                        Assert.IsTrue(PlayerLeftZoneCodec.TryReadBody(b, out PlayerLeftZone message));
                        result.Add(message);
                    }
                }

                return result;
            }
        }

        private sealed class FakeDispatcher : IInboundRequestDispatcher
        {
            public void Register(InboundRequestDescriptor descriptor, InboundRequestHandler handler) { }

            public void RegisterConnectionLevel(ConnectionMessageDescriptor descriptor, IConnectionMessageSink sink) { }

            public void Seal() { }

            public bool AddConnection(uint clientId) => true;

            public void RemoveConnection(uint clientId) { }

            public void DispatchTick(uint currentTick) { }

            public int HeldCount(CharacterID charId) => 0;
        }

        private sealed class FakeDisconnector : IInboundTransportDisconnector
        {
            public readonly List<ulong> Closed = new List<ulong>();

            public void DisconnectClient(ulong transportClientId) => Closed.Add(transportClientId);
        }

        private sealed class FakeApplier : ILoadedRecordApplier
        {
            public CharacterLoadCode ApplyLoadedRecord(EntityID entityId, CharacterRecord record) => CharacterLoadCode.Success;
        }

        private sealed class FakeParty : IPartyZonePresence
        {
            public int Exits;

            public bool TryGetFormalParty(CharacterID character, out PartyID party)
            {
                party = new PartyID(1u);
                return true;
            }

            public void NotifyZoneEntry(PartyID party, EntityID entityId, ZoneID zone) { }

            public void NotifyZoneExit(PartyID party, EntityID entityId) => Exits++;
        }

        private sealed class NoOpSink : IConnectionMessageSink
        {
            public void OnConnectionMessage(uint clientId, ushort messageTypeId, EntityID senderEntityId, ReadOnlySpan<byte> body) { }
        }

        /// <summary>Saves complete when the test calls <see cref="Complete"/> (or at once when <see cref="AutoResult"/> is set).</summary>
        private sealed class FakePersistence : ICharacterPersistence, ICharacterSessionRelease
        {
            public readonly List<(CharacterID Id, SessionEndReason Reason, TaskCompletionSource<CharacterSaveResult> Source)> Saves =
                new List<(CharacterID, SessionEndReason, TaskCompletionSource<CharacterSaveResult>)>();

            public CharacterSaveResult? AutoResult = CharacterSaveResult.Success;

            public Task<CharacterSaveResult> SaveSession(CharacterID id, SessionEndReason reason, CancellationToken ct) => Save(id, reason);

            public Task<CharacterSaveResult> SaveSession(CharacterID id, SessionEndReason reason, float hpOverride, CancellationToken ct) => Save(id, reason);

            private Task<CharacterSaveResult> Save(CharacterID id, SessionEndReason reason)
            {
                var source = new TaskCompletionSource<CharacterSaveResult>();
                Saves.Add((id, reason, source));
                if (AutoResult.HasValue)
                {
                    source.SetResult(AutoResult.Value);
                }

                return source.Task;
            }

            public void Complete(int index, CharacterSaveResult result) => Saves[index].Source.SetResult(result);

            public int CountReason(SessionEndReason reason)
            {
                int n = 0;
                foreach ((CharacterID _, SessionEndReason r, TaskCompletionSource<CharacterSaveResult> _) in Saves)
                {
                    if (r == reason)
                    {
                        n++;
                    }
                }

                return n;
            }

            public bool ReleaseSession(CharacterID id, out EntityID entityId)
            {
                entityId = EntityID.Invalid;
                return false;
            }

            public Task<CharacterLoadResult> LoadCharacter(CharacterID id, AccountID ownerAccountID, CancellationToken ct) => throw new NotSupportedException();

            public Task<CharacterSaveResult> SaveIrreversibleOutcome(CharacterID id, IrreversibleOutcomeTrigger trigger, CancellationToken ct) => throw new NotSupportedException();

            public Task CreateStub(AccountID accountId, CharacterID characterId, byte classType, CancellationToken ct) => throw new NotSupportedException();

            public Task<PendingPurchaseBeginResult> BeginPurchase(CharacterID charId, PendingPurchaseRecord record, uint goldBalance, uint goldVersion, CancellationToken ct) => throw new NotSupportedException();

            public Task<CharacterSaveResult> CompletePurchase(long purchaseId, CharacterID charId, CancellationToken ct) => throw new NotSupportedException();

            public Task<CharacterSaveResult> RefundPurchase(long purchaseId, CharacterID charId, uint goldBalance, uint goldVersion, CancellationToken ct) => throw new NotSupportedException();

            public Task<IReadOnlyList<PendingPurchaseRecord>> LoadOutstandingPurchases(CharacterID charId, CancellationToken ct) => throw new NotSupportedException();
        }

        private FakeTicks _ticks;
        private FakeOutbox _outbox;
        private FakePersistence _persistence;
        private FakeParty _party;
        private FakeDisconnector _disconnector;
        private TickCompletionQueue _queue;
        private RecordingConnectionActivitySink _sink;
        private ConnectionStateMachine _machine;
        private ZoneInstancingWiring _wiring;
        private uint _nextCharacter;

        [SetUp]
        public void SetUp()
        {
            _ticks = new FakeTicks();
            _outbox = new FakeOutbox();
            _persistence = new FakePersistence();
            _party = new FakeParty();
            _disconnector = new FakeDisconnector();
            _queue = new TickCompletionQueue();
            _sink = new RecordingConnectionActivitySink(ZoneSlotPool.MAX_PLAYERS_PER_ZONE);
            _machine = new ConnectionStateMachine();
            _nextCharacter = 1000u;
            _wiring = new ZoneInstancingWiring(Zone, _ticks, _queue, new FakeDispatcher(), _outbox, _persistence, _persistence,
                new FakeApplier(), new CharacterMutationGate(), new RecordingInventory(), _disconnector, _ => { },
                new ZoneInstancingWiringOptions
                {
                    TickRateHz = HZ,
                    Equipment = new FakeEquipmentService(),
                    Party = _party,
                    Sessions = _machine,
                    ActivitySink = _sink,
                    Ghosts = new SessionMachineGhostSource(_machine, ZoneSlotPool.MAX_PLAYERS_PER_ZONE),
                });
            _ticks.Now = 0u;
            _wiring.MarkActive(Zone);
        }

        [TearDown]
        public void TearDown()
        {
            _queue.DrainOnShutdown(DRAIN_TIMEOUT);
        }

        // ----- helpers --------------------------------------------------------------------------

        private P AddConnected(uint client, uint tick)
        {
            uint n = _nextCharacter++;
            var character = new CharacterID(n);
            uint account = client + ACCOUNT_OFFSET;
            Assert.IsTrue(_wiring.Pool.TryAllocatePlayer(Zone, character, new AccountID(account), client, out _, out EntityID id));
            _wiring.Pool.SetSessionState(id, ZoneSessionState.Connected);
            _wiring.Directory.Add(client, character);
            _wiring.TickRoster.AddPending(id);
            _machine.EnterConnecting(account, tick);
            _machine.CompleteAuthSuccess(account, n, tick);
            return new P { Entity = id, Character = character, Client = client, Account = account };
        }

        /// <summary>One server tick: the receive callback first (<paramref name="receive"/>), then the wiring step and the queue drain.</summary>
        private void RunTick(uint tick, Action<uint> receive = null)
        {
            _ticks.Now = tick;
            receive?.Invoke(tick);
            _wiring.Run(tick, 0f);
            _queue.Drain(tick);
        }

        private void RecordLogout(uint client)
        {
            _wiring.LogoutIntake.OnConnectionMessage(client, LogoutRequest.MessageTypeId, EntityID.Invalid, ReadOnlySpan<byte>.Empty);
        }

        private bool HasSession(uint account) => _machine.TryGetSessionState(account, out _);

        private SessionState StateOf(uint account)
        {
            Assert.IsTrue(_machine.TryGetSessionState(account, out SessionState state), "session registered");
            return state;
        }

        private InboundRequestDispatcher RealDispatcherWithLogout()
        {
            var dispatcher = new InboundRequestDispatcher(new CrossCuttingRpcGuardChain(), new CharacterMutationGate(),
                new InboundDictionaryDirectory(), _sink, _ticks, MessageRoutingRegistry.TryGetEntry, false);
            NetworkingCoreInboundRegistration.RegisterHeartbeat(dispatcher, new NoOpSink());
            ZoneLogoutIntake.Register(dispatcher, _wiring.LogoutIntake);
            dispatcher.Seal();
            return dispatcher;
        }

        private static byte[] LogoutMessage(uint sequence, uint tick, int extraBodyBytes = 0)
        {
            var message = new byte[LogoutRequest.WireSize + extraBodyBytes];
            MessageEnvelopeCodec.Write(message, LogoutRequest.CreateEnvelope(sequence, tick));
            return message;
        }

        // ----- message and routing -------------------------------------------------------------------

        [Test]
        public void test_logout_request_routing_row_is_client_to_server_reliable_ordered_priority_path()
        {
            Assert.IsTrue(MessageRoutingRegistry.TryGetEntry(LogoutRequest.MessageTypeId, out MessageRoutingEntry entry));

            Assert.AreEqual((ushort)0xE137, LogoutRequest.MessageTypeId);
            Assert.AreEqual(10, LogoutRequest.WireSize);
            Assert.AreEqual(MessageDirection.ClientToServer, entry.Direction);
            Assert.AreEqual(NetworkChannel.ReliableOrdered, entry.Channel);
            Assert.AreEqual(MessageDeliveryContext.PriorityPath, entry.DeliveryContext);
            Assert.AreEqual(ZoneClientDeliveryClass.Reliable, ZoneClientDelivery.ForMessageType(LogoutRequest.MessageTypeId));
        }

        [Test]
        public void test_logout_intake_descriptor_is_connection_level_with_empty_body()
        {
            Assert.AreEqual(LogoutRequest.MessageTypeId, ZoneLogoutIntake.Descriptor.MessageTypeId);
            Assert.AreEqual(0, ZoneLogoutIntake.Descriptor.MaxBodyBytes);
            Assert.IsFalse(ZoneLogoutIntake.Descriptor.CarriesSenderEntityId);
        }

        // ----- AC-2 --------------------------------------------------------------------------------

        [Test]
        public void test_logout_of_connected_account_saves_once_releases_graceful_and_closes_the_connection()
        {
            // Arrange
            P a = AddConnected(CLIENT_A, 0u);
            P observer = AddConnected(OBSERVER, 0u);
            RunTick(1u);

            // Act
            RunTick(2u, _ => RecordLogout(CLIENT_A));

            // Assert
            Assert.AreEqual(1, _persistence.Saves.Count);
            Assert.AreEqual(SessionEndReason.CleanLogout, _persistence.Saves[0].Reason);
            Assert.AreEqual(a.Character, _persistence.Saves[0].Id);
            Assert.IsFalse(_wiring.Pool.TryGetPlayer(a.Entity, out _), "the entity is removed");
            Assert.IsFalse(HasSession(a.Account), "the session is released, no Disconnected_SessionActive");
            List<PlayerLeftZone> left = _outbox.LeftFor(observer.Client);
            Assert.AreEqual(1, left.Count);
            Assert.AreEqual(a.Entity, left[0].EntityId);
            Assert.AreEqual(DisconnectType.Graceful, left[0].DisconnectType);
            Assert.AreEqual(0, _outbox.LeftFor(a.Client).Count, "the leaving client is not told");
            Assert.AreEqual(1, _party.Exits);
            CollectionAssert.AreEqual(new[] { (ulong)CLIENT_A }, _disconnector.Closed);
            Assert.AreEqual(SessionState.Connected, StateOf(observer.Account));
        }

        [Test]
        public void test_logout_leaves_no_ghost_and_no_ttl_save_later()
        {
            P a = AddConnected(CLIENT_A, 0u);
            RunTick(1u, _ => RecordLogout(CLIENT_A));

            for (uint t = 2u; t <= 2u + HEARTBEAT_TIMEOUT_TICKS + 10u; t++)
            {
                RunTick(t);
            }

            Assert.IsFalse(HasSession(a.Account));
            Assert.AreEqual(1, _persistence.Saves.Count);
            Assert.AreEqual(0, _persistence.CountReason(SessionEndReason.SessionTTLExpiry));
        }

        // ----- AC-3 --------------------------------------------------------------------------------

        [Test]
        public void test_logout_failed_save_keeps_session_connected_entity_in_zone_and_connection_open()
        {
            // Arrange
            _persistence.AutoResult = CharacterSaveResult.DatabaseError;
            P a = AddConnected(CLIENT_A, 0u);
            P observer = AddConnected(OBSERVER, 0u);
            LogAssert.Expect(LogType.Warning, new Regex("did not succeed"));
            LogAssert.Expect(LogType.Warning, new Regex("LogoutSaveFailed"));

            // Act
            RunTick(1u, _ => RecordLogout(CLIENT_A));

            // Assert
            Assert.AreEqual(1, _persistence.CountReason(SessionEndReason.CleanLogout));
            Assert.AreEqual(SessionState.Connected, StateOf(a.Account));
            Assert.IsTrue(_wiring.Pool.TryGetPlayer(a.Entity, out _));
            Assert.AreEqual(0, _outbox.LeftFor(observer.Client).Count);
            Assert.AreEqual(0, _disconnector.Closed.Count);
            Assert.AreEqual(0, _party.Exits);
        }

        [Test]
        public void test_logout_failed_save_then_drop_takes_the_ghost_path()
        {
            _persistence.AutoResult = CharacterSaveResult.DatabaseError;
            P a = AddConnected(CLIENT_A, 0u);
            LogAssert.Expect(LogType.Warning, new Regex("did not succeed"));
            LogAssert.Expect(LogType.Warning, new Regex("LogoutSaveFailed"));
            RunTick(1u, tick =>
            {
                _sink.OnInboundActivity(CLIENT_A, tick);
                RecordLogout(CLIENT_A);
            });

            // The client gives up after its timeout and goes silent: the heartbeat timeout ghosts it.
            for (uint t = 2u; t <= 1u + HEARTBEAT_TIMEOUT_TICKS; t++)
            {
                RunTick(t);
            }

            Assert.AreEqual(SessionState.Disconnected_SessionActive, StateOf(a.Account));
            Assert.IsTrue(_wiring.Pool.TryGetPlayer(a.Entity, out _));
        }

        // ----- AC-4 --------------------------------------------------------------------------------

        [Test]
        public void test_logout_second_request_while_save_in_flight_starts_no_second_save()
        {
            // Arrange
            _persistence.AutoResult = null;
            P a = AddConnected(CLIENT_A, 0u);

            // Act: two in one tick, one more in the next tick while the save is pending
            RunTick(1u, _ =>
            {
                RecordLogout(CLIENT_A);
                RecordLogout(CLIENT_A);
            });
            RunTick(2u, _ => RecordLogout(CLIENT_A));
            Assert.AreEqual(1, _persistence.Saves.Count, "one save in flight");
            Assert.AreEqual(SessionState.Connected, StateOf(a.Account));
            _persistence.Complete(0, CharacterSaveResult.Success);
            RunTick(3u);

            // Assert
            Assert.AreEqual(1, _persistence.Saves.Count);
            Assert.IsFalse(HasSession(a.Account));
            CollectionAssert.AreEqual(new[] { (ulong)CLIENT_A }, _disconnector.Closed);
        }

        // ----- connection closed during a logout (quick spec ghost-entry-on-disconnect AC-4) ---------

        [TestCase(true)]
        [TestCase(false)]
        public void test_connection_closed_while_the_logout_save_runs_follows_the_save_result(bool saveSucceeds)
        {
            // Arrange: logout and close in the same tick
            _persistence.AutoResult = null;
            P a = AddConnected(CLIENT_A, 0u);
            P observer = AddConnected(OBSERVER, 0u);
            RunTick(1u, _ =>
            {
                RecordLogout(CLIENT_A);
                _wiring.ConnectionCloses.RemoveClient(CLIENT_A);
            });
            RunTick(2u);
            Assert.AreEqual(SessionState.Connected, StateOf(a.Account), "the close waits for the save");
            Assert.AreEqual(1, _wiring.ConnectionCloses.PendingCount);
            if (!saveSucceeds)
            {
                LogAssert.Expect(LogType.Warning, new Regex("did not succeed"));
                LogAssert.Expect(LogType.Warning, new Regex("LogoutSaveFailed"));
            }

            // Act
            _persistence.Complete(0, saveSucceeds ? CharacterSaveResult.Success : CharacterSaveResult.DatabaseError);
            RunTick(3u);
            RunTick(4u);

            // Assert
            Assert.AreEqual(0, _wiring.ConnectionCloses.PendingCount);
            Assert.AreEqual(1, _persistence.Saves.Count);
            List<PlayerLeftZone> left = _outbox.LeftFor(observer.Client);
            if (saveSucceeds)
            {
                Assert.IsFalse(HasSession(a.Account));
                Assert.AreEqual(1, left.Count);
                Assert.AreEqual(DisconnectType.Graceful, left[0].DisconnectType);
            }
            else
            {
                Assert.AreEqual(SessionState.Disconnected_SessionActive, StateOf(a.Account));
                Assert.AreEqual(0, left.Count);
            }
        }

        // ----- AC-5 --------------------------------------------------------------------------------

        [Test]
        public void test_logout_from_connection_without_slot_changes_nothing_and_warns_once_per_connection()
        {
            P a = AddConnected(CLIENT_A, 0u);
            LogAssert.Expect(LogType.Warning, UnexpectedLogout);

            RunTick(1u, _ => RecordLogout(UNKNOWN_CLIENT));
            RunTick(2u, _ => RecordLogout(UNKNOWN_CLIENT));

            Assert.AreEqual(0, _persistence.Saves.Count);
            Assert.AreEqual(SessionState.Connected, StateOf(a.Account));
            Assert.AreEqual(0, _disconnector.Closed.Count);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_logout_from_a_ghost_account_is_ignored_with_one_warning()
        {
            // Arrange: silent for the heartbeat timeout, so the session is Disconnected_SessionActive
            P a = AddConnected(CLIENT_A, 0u);
            for (uint t = 1u; t <= HEARTBEAT_TIMEOUT_TICKS; t++)
            {
                RunTick(t);
            }

            Assert.AreEqual(SessionState.Disconnected_SessionActive, StateOf(a.Account));
            LogAssert.Expect(LogType.Warning, UnexpectedLogout);

            // Act: recorded without activity (a ghost's activity is ignored anyway)
            RunTick(HEARTBEAT_TIMEOUT_TICKS + 1u, _ => RecordLogout(CLIENT_A));

            // Assert
            Assert.AreEqual(0, _persistence.Saves.Count);
            Assert.AreEqual(SessionState.Disconnected_SessionActive, StateOf(a.Account));
            Assert.IsTrue(_wiring.Pool.TryGetPlayer(a.Entity, out _));
        }

        [Test]
        public void test_logout_with_non_empty_body_is_dropped_by_the_dispatcher()
        {
            // Arrange
            P a = AddConnected(CLIENT_A, 0u);
            InboundRequestDispatcher dispatcher = RealDispatcherWithLogout();
            Assert.IsTrue(dispatcher.AddConnection(CLIENT_A));
            LogAssert.Expect(LogType.Warning, new Regex("0xE137"));

            // Act
            _ticks.Now = 1u;
            dispatcher.TryAccept(CLIENT_A, LogoutMessage(1u, 1u, extraBodyBytes: 1));

            // Assert
            Assert.AreEqual(0, _wiring.LogoutIntake.PendingCount);
            RunTick(1u);
            Assert.AreEqual(0, _persistence.Saves.Count);
            Assert.AreEqual(SessionState.Connected, StateOf(a.Account));
        }

        // ----- AC-6 --------------------------------------------------------------------------------

        [Test]
        public void test_logout_through_the_real_dispatcher_on_the_heartbeat_timeout_tick_is_a_clean_logout()
        {
            // Arrange: last activity at tick 0, so the timeout would fire at tick 200
            P a = AddConnected(CLIENT_A, 0u);
            P observer = AddConnected(OBSERVER, 0u);
            InboundRequestDispatcher dispatcher = RealDispatcherWithLogout();
            Assert.IsTrue(dispatcher.AddConnection(CLIENT_A));
            Assert.IsTrue(dispatcher.AddConnection(OBSERVER));
            for (uint t = 1u; t < HEARTBEAT_TIMEOUT_TICKS; t++)
            {
                RunTick(t, tick =>
                {
                    if (tick % HZ == 0u)
                    {
                        _sink.OnInboundActivity(OBSERVER, tick);
                    }
                });
            }

            Assert.AreEqual(SessionState.Connected, StateOf(a.Account));

            // Act
            RunTick(HEARTBEAT_TIMEOUT_TICKS, tick => Assert.IsTrue(dispatcher.TryAccept(CLIENT_A, LogoutMessage(5u, tick))));

            // Assert
            Assert.AreEqual(1, _persistence.CountReason(SessionEndReason.CleanLogout));
            Assert.IsFalse(HasSession(a.Account), "clean logout, not Disconnected_SessionActive");
            List<PlayerLeftZone> left = _outbox.LeftFor(observer.Client);
            Assert.AreEqual(1, left.Count);
            Assert.AreEqual(DisconnectType.Graceful, left[0].DisconnectType);
        }

        // ----- AC-9 --------------------------------------------------------------------------------

        [Test]
        public void test_logout_drain_with_nothing_pending_allocates_nothing()
        {
            AddConnected(CLIENT_A, 0u);
            RunTick(1u);

            Assert.That(() => _wiring.LogoutIntake.Drain(2u), Is.Not.AllocatingGCMemory());
        }

        // ----- intake bounds ---------------------------------------------------------------------------

        [Test]
        public void test_logout_intake_records_above_capacity_are_dropped_with_one_warning()
        {
            var pool = _wiring.Pool;
            int begins = 0;
            var intake = new ZoneLogoutIntake(pool, _ => true, (_, __) => { begins++; return true; }, _ => { }, capacity: 2);
            LogAssert.Expect(LogType.Warning, new Regex("LogoutRequestOverflow: 1 request"));
            LogAssert.Expect(LogType.Warning, UnexpectedLogout);
            LogAssert.Expect(LogType.Warning, UnexpectedLogout);

            intake.OnConnectionMessage(UNKNOWN_CLIENT, LogoutRequest.MessageTypeId, EntityID.Invalid, ReadOnlySpan<byte>.Empty);
            intake.OnConnectionMessage(UNKNOWN_CLIENT + 1u, LogoutRequest.MessageTypeId, EntityID.Invalid, ReadOnlySpan<byte>.Empty);
            intake.OnConnectionMessage(UNKNOWN_CLIENT + 2u, LogoutRequest.MessageTypeId, EntityID.Invalid, ReadOnlySpan<byte>.Empty);
            Assert.AreEqual(2, intake.PendingCount);
            intake.Drain(1u);

            Assert.AreEqual(0, intake.PendingCount);
            Assert.AreEqual(0, begins);
        }

        [Test]
        public void test_logout_intake_repeats_from_one_connection_do_not_block_another_connection()
        {
            // Arrange
            AddConnected(CLIENT_A, 0u);
            P b = AddConnected(OBSERVER, 0u);
            var started = new List<uint>();
            var intake = new ZoneLogoutIntake(_wiring.Pool, _ => true, (account, __) => { started.Add(account); return true; },
                _ => { }, capacity: 2);

            // Act: more repeats than the capacity, then another client's logout
            for (int i = 0; i < 5; i++)
            {
                intake.OnConnectionMessage(CLIENT_A, LogoutRequest.MessageTypeId, EntityID.Invalid, ReadOnlySpan<byte>.Empty);
            }

            intake.OnConnectionMessage(OBSERVER, LogoutRequest.MessageTypeId, EntityID.Invalid, ReadOnlySpan<byte>.Empty);
            Assert.AreEqual(2, intake.PendingCount);
            intake.Drain(1u);

            // Assert
            Assert.AreEqual(2, started.Count);
            Assert.AreEqual(b.Account, started[1]);
        }

        [Test]
        public void test_logout_intake_throwing_seam_is_logged_and_the_rest_are_still_applied()
        {
            P a = AddConnected(CLIENT_A, 0u);
            P b = AddConnected(OBSERVER, 0u);
            var started = new List<uint>();
            var intake = new ZoneLogoutIntake(_wiring.Pool, _ => true, (account, __) =>
            {
                if (account == a.Account)
                {
                    throw new InvalidOperationException("boom");
                }

                started.Add(account);
                return true;
            }, _ => { }, capacity: 4);
            LogAssert.Expect(LogType.Error, new Regex("logout of client 1 failed"));

            intake.OnConnectionMessage(CLIENT_A, LogoutRequest.MessageTypeId, EntityID.Invalid, ReadOnlySpan<byte>.Empty);
            intake.OnConnectionMessage(OBSERVER, LogoutRequest.MessageTypeId, EntityID.Invalid, ReadOnlySpan<byte>.Empty);
            intake.Drain(1u);

            CollectionAssert.AreEqual(new[] { b.Account }, started);
        }
    }
}
