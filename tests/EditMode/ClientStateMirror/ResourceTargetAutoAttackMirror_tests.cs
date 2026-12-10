using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Mirrors;
using IronGrind.Client.Requests;
using IronGrind.Client.Session;
using IronGrind.Currency;
using IronGrind.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>Client State Mirror Story 006: the resource, target and auto-attack mirrors.</summary>
    [TestFixture]
    internal sealed class ResourceTargetAutoAttackMirror_Tests
    {
        private const uint LOCAL_ID = 7u;
        private const uint OTHER_PLAYER_ID = 9u;
        private const uint MOB_ID = 20u;
        private const uint SERVER_TICK = 500u;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        private sealed class FakeTransport : IZoneClientTransport
        {
            public IZoneClientTransportListener Listener;
            public void SetListener(IZoneClientTransportListener listener) { Listener = listener; }
            public void Start(string host, ushort port) { }
            public void Stop() { }
            public int SendCount;
            public void Send(ReadOnlySpan<byte> message) { SendCount++; }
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
        private ClientTargetSelection _selection;
        private ClientTargetRequestSender _sender;
        private ClientResourceMirror _resources;
        private ClientTargetMirror _targets;
        private ClientAutoAttackMirror _autoAttack;

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _login = new FakeLogin();
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, new FakeClock(), null);
            _selection = new ClientTargetSelection();
            _sender = new ClientTargetRequestSender(_session, _selection);
            _resources = new ClientResourceMirror(_session);
            _targets = new ClientTargetMirror(_session, _selection);
            _autoAttack = new ClientAutoAttackMirror(_session);
            _session.SnapshotAssembled += _resources.OnSnapshotAssembled;
            _session.SnapshotAssembled += _targets.OnSnapshotAssembled;
            _session.SnapshotAssembled += _autoAttack.OnSnapshotAssembled;
        }

        // ---------- builders ----------

        private static EntityState Player(uint id, int hp, int maxHp, int mp, int maxMp, bool inCombat, ushort cycle)
            => EntityState.CreatePlayer(new EntityID(id), 0, 0, 0, 0, 0, 0, 32767, hp, maxHp, inCombat, false, cycle, 0,
                "P" + id, 1, mp, maxMp, 0, false, 0u);

        private static EntityState Mob(uint id)
            => EntityState.CreateMob(new EntityID(id), 0, 0, 0, 0, 0, 0, 32767, 30, 30, false, 0, 0, 1);

        private static byte[] Snapshot(params EntityState[] entries)
        {
            var buffer = new byte[1024];
            int offset = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                offset += EntityStateCodec.WriteBody(buffer.AsSpan(offset), entries[i]);
            }

            return buffer.AsSpan(0, offset).ToArray();
        }

        private static byte[] Identity(uint id)
        {
            var message = new byte[LocalPlayerIdentity.WireSize];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(LocalPlayerIdentity.MessageTypeId, 1u, SERVER_TICK));
            LocalPlayerIdentityCodec.WriteBody(message.AsSpan(ENVELOPE), new LocalPlayerIdentity(new EntityID(id)));
            return message;
        }

        private static byte[] Fragment(byte[] payload)
        {
            var message = new byte[ENVELOPE + ZoneStateSnapshotFragment.HeaderSize + payload.Length];
            MessageEnvelopeCodec.Write(message, new ServerMessageEnvelope(ZoneStateSnapshotFragment.MessageTypeId, 2u, SERVER_TICK));
            ZoneStateSnapshotFragmentCodec.WriteBody(message.AsSpan(ENVELOPE), new ZoneStateSnapshotFragment(100u, 1, 0), payload);
            return message;
        }

        private void EnterWith(byte[] snapshotPayload, uint localId = LOCAL_ID)
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            _transport.Listener.OnConnected();
            _transport.Listener.OnMessageReceived(Identity(localId));
            _transport.Listener.OnMessageReceived(Fragment(snapshotPayload));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
        }

        private void EnterDefault(bool inCombat = false, ushort cycle = 0)
        {
            EnterWith(Snapshot(Player(LOCAL_ID, 80, 100, 30, 60, inCombat, cycle),
                Player(OTHER_PLAYER_ID, 1, 2, 3, 4, false, 0), Mob(MOB_ID)));
        }

        private static byte[] SelfBody(int hp, int maxHp, int mp, int maxMp)
        {
            var body = new byte[SelfResourceUpdate.BodySize];
            BatchSubMessageCodec.WriteSelfResourceUpdateBody(body, new SelfResourceUpdate(hp, maxHp, mp, maxMp));
            return body;
        }

        private static byte[] CycleBody(uint id, ushort value)
        {
            var framed = new byte[CycleTimerBroadcast.BatchSize];
            BatchSubMessageCodec.WriteCycleTimerBroadcast(framed, new CycleTimerBroadcast(new EntityID(id), value));
            return framed.AsSpan(BatchSubMessageFraming.SubMessageHeaderSize).ToArray();
        }

        private static byte[] DiedBody(uint id)
        {
            var body = new byte[EntityDied.BodySize];
            EntityDiedCodec.WriteBody(body, id);
            return body;
        }

        private static byte[] MobLeftBody(uint id)
        {
            var body = new byte[MobLeftZone.BodySize];
            MobLeftZoneCodec.WriteBody(body, id);
            return body;
        }

        private static byte[] LeftBody(uint id)
        {
            var body = new byte[PlayerLeftZone.BodySize];
            PlayerLeftZoneCodec.WriteBody(body, new PlayerLeftZone(new EntityID(id), DisconnectType.Graceful));
            return body;
        }

        private static byte[] JoinedBody(uint id)
        {
            var message = new PlayerJoinedZone(new EntityID(id), "Newbie", 1, 0, 0, 0);
            var body = new byte[PlayerJoinedZoneCodec.GetBodySize(message)];
            PlayerJoinedZoneCodec.WriteBody(body, message);
            return body;
        }

        private void Cycle(uint id, ushort value) => _autoAttack.OnCycleTimerBroadcast(SERVER_TICK, CycleBody(id, value));

        // ---------- local entity ----------

        [Test]
        public void test_mirrors_local_entity_resources_come_from_the_local_snapshot_entry_and_reset_on_exit()
        {
            // Arrange
            var dispatcher = new ClientMessageDispatcher();
            dispatcher.AddZoneExitListener(_resources);
            _session.SetMessageDispatcher(dispatcher);

            // Act
            EnterDefault();

            // Assert
            Assert.That(_targets.LocalPlayerEntityId, Is.EqualTo(LOCAL_ID));
            Assert.That(_resources.CurrentHP, Is.EqualTo(80));
            Assert.That(_resources.MaxHP, Is.EqualTo(100));

            // Act
            _session.Leave();

            // Assert
            Assert.That(_targets.LocalPlayerEntityId, Is.EqualTo(0u));
            Assert.That(_resources.CurrentHP, Is.EqualTo(0));
        }

        // ---------- resources ----------

        [Test]
        public void test_resource_mirror_before_any_value_reads_zero()
        {
            Assert.That(_resources.CurrentHP, Is.EqualTo(0));
            Assert.That(_resources.MaxHP, Is.EqualTo(0));
            Assert.That(_resources.CurrentMP, Is.EqualTo(0));
            Assert.That(_resources.MaxMP, Is.EqualTo(0));
        }

        [Test]
        public void test_resource_mirror_snapshot_sets_all_four_then_update_replaces_them()
        {
            EnterDefault();

            Assert.That(_resources.CurrentHP, Is.EqualTo(80));
            Assert.That(_resources.MaxHP, Is.EqualTo(100));
            Assert.That(_resources.CurrentMP, Is.EqualTo(30));
            Assert.That(_resources.MaxMP, Is.EqualTo(60));

            _resources.OnSelfResourceUpdate(SERVER_TICK, SelfBody(70, 100, 40, 60));

            Assert.That(_resources.CurrentHP, Is.EqualTo(70));
            Assert.That(_resources.MaxHP, Is.EqualTo(100));
            Assert.That(_resources.CurrentMP, Is.EqualTo(40));
            Assert.That(_resources.MaxMP, Is.EqualTo(60));
        }

        [Test]
        public void test_resource_mirror_update_maps_each_field_to_its_own_value()
        {
            _resources.OnSelfResourceUpdate(SERVER_TICK, SelfBody(11, 22, 33, 44));

            Assert.That(_resources.CurrentHP, Is.EqualTo(11));
            Assert.That(_resources.MaxHP, Is.EqualTo(22));
            Assert.That(_resources.CurrentMP, Is.EqualTo(33));
            Assert.That(_resources.MaxMP, Is.EqualTo(44));
        }

        [Test]
        public void test_resource_mirror_snapshot_while_local_id_is_zero_leaves_values_at_zero()
        {
            // Arrange: the session has not entered, so LocalEntityId is 0 (a snapshot holds an entity with a real id)
            byte[] snapshot = Snapshot(Player(LOCAL_ID, 80, 100, 30, 60, true, 400));

            // Act
            _resources.OnSnapshotAssembled(snapshot, snapshot.Length);
            _autoAttack.OnSnapshotAssembled(snapshot, snapshot.Length);
            Cycle(LOCAL_ID, 9000);
            Cycle(LOCAL_ID, 100);

            // Assert
            Assert.That(_session.LocalEntityId, Is.EqualTo(0u));
            Assert.That(_resources.CurrentHP, Is.EqualTo(0));
            Assert.That(_resources.MaxMP, Is.EqualTo(0));
            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(0));
            Assert.That(_autoAttack.IsInCombat, Is.False);
        }

        [Test]
        public void test_resource_mirror_truncated_snapshot_keeps_players_before_the_cut_and_misses_the_local_entry_after_it()
        {
            // Arrange: entry 1 (player 9) is whole, entry 2 (the local player) is cut short
            EnterDefault();
            _resources.OnZoneExit();
            _targets.OnZoneExit();
            byte[] whole = Snapshot(Player(OTHER_PLAYER_ID, 1, 2, 3, 4, false, 0), Player(LOCAL_ID, 80, 100, 30, 60, false, 0));
            int firstLength = Snapshot(Player(OTHER_PLAYER_ID, 1, 2, 3, 4, false, 0)).Length;
            int cutLength = firstLength + 5;

            // Act
            _resources.OnSnapshotAssembled(whole, cutLength);
            _targets.OnSnapshotAssembled(whole, cutLength);
            _sender.SendSetTarget(OTHER_PLAYER_ID);

            // Assert
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID));
            Assert.That(_resources.CurrentHP, Is.EqualTo(0));
            Assert.That(_resources.MaxHP, Is.EqualTo(0));
        }

        [Test]
        public void test_resource_mirror_body_one_byte_short_is_ignored_and_warns_once()
        {
            EnterDefault();
            LogAssert.Expect(LogType.Warning, new Regex("malformed SelfResourceUpdate"));

            _resources.OnSelfResourceUpdate(SERVER_TICK, new byte[SelfResourceUpdate.BodySize - 1]);

            Assert.That(_resources.CurrentHP, Is.EqualTo(80));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_mirrors_reconnect_with_a_different_local_id_uses_the_new_identity()
        {
            // Arrange: a session is single-use (Begin only works once), so a reconnect is a new session with new mirrors
            EnterDefault();
            _session.Leave();
            SetUp();

            // Act: the new snapshot holds 7 as a Mob (not a player, so a selection of 7 must go hostile) and 8 as the local player
            EnterWith(Snapshot(Mob(LOCAL_ID), Player(8u, 55, 66, 77, 88, false, 0)), 8u);
            _sender.SendSetTarget(LOCAL_ID);

            // Assert
            Assert.That(_targets.LocalPlayerEntityId, Is.EqualTo(8u));
            Assert.That(_resources.CurrentHP, Is.EqualTo(55));
            Assert.That(_resources.MaxMP, Is.EqualTo(88));
            Assert.That(_targets.HostileTargetId, Is.EqualTo(LOCAL_ID));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_resource_mirror_malformed_body_is_ignored_and_warns_once()
        {
            EnterDefault();
            LogAssert.Expect(LogType.Warning, new Regex("malformed SelfResourceUpdate"));

            _resources.OnSelfResourceUpdate(SERVER_TICK, new byte[3]);
            _resources.OnSelfResourceUpdate(SERVER_TICK, new byte[5]);

            Assert.That(_resources.CurrentHP, Is.EqualTo(80));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_resource_mirror_zone_exit_clears_the_values()
        {
            EnterDefault();

            _resources.OnZoneExit();

            Assert.That(_resources.CurrentHP, Is.EqualTo(0));
            Assert.That(_resources.MaxHP, Is.EqualTo(0));
            Assert.That(_resources.CurrentMP, Is.EqualTo(0));
            Assert.That(_resources.MaxMP, Is.EqualTo(0));
        }

        // ---------- target selection signal (story 004 class) ----------

        [Test]
        public void test_target_selection_serial_counts_each_successful_send_including_the_same_id()
        {
            EnterDefault();
            Assert.That(_selection.SelectionSerial, Is.EqualTo(0));

            _sender.SendSetTarget(7u);
            _sender.SendSetTarget(7u);

            Assert.That(_selection.SelectionSerial, Is.EqualTo(2));
        }

        // ---------- target slots ----------

        [Test]
        public void test_target_mirror_selection_goes_to_the_slot_by_player_or_not_and_zero_clears_both()
        {
            EnterDefault();

            _sender.SendSetTarget(MOB_ID);
            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));

            _sender.SendSetTarget(OTHER_PLAYER_ID);
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID));
            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));

            _sender.SendSetTarget(0u);
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));
            Assert.That(_targets.HostileTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_target_mirror_local_player_selection_goes_to_friendly()
        {
            EnterDefault();

            _sender.SendSetTarget(LOCAL_ID);

            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(LOCAL_ID));
        }

        [Test]
        public void test_target_mirror_player_joined_zone_makes_the_id_a_known_player()
        {
            EnterDefault();

            _targets.OnPlayerJoinedZone(SERVER_TICK, JoinedBody(11u));
            _sender.SendSetTarget(11u);

            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(11u));
            Assert.That(_targets.HostileTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_target_mirror_entity_died_clears_only_the_slot_holding_the_id()
        {
            EnterDefault();
            _sender.SendSetTarget(OTHER_PLAYER_ID);
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID), "view read applies the selection");
            _sender.SendSetTarget(MOB_ID);

            _targets.OnEntityDied(SERVER_TICK, DiedBody(5u));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID));

            _targets.OnEntityDied(SERVER_TICK, DiedBody(OTHER_PLAYER_ID));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));
            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
        }

        [Test]
        public void test_target_mirror_player_left_zone_clears_the_slot_and_forgets_the_player()
        {
            EnterDefault();
            _sender.SendSetTarget(OTHER_PLAYER_ID);

            _targets.OnPlayerLeftZone(SERVER_TICK, LeftBody(OTHER_PLAYER_ID));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));

            _sender.SendSetTarget(OTHER_PLAYER_ID);
            Assert.That(_targets.HostileTargetId, Is.EqualTo(OTHER_PLAYER_ID));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_target_mirror_two_selections_without_a_read_between_fill_both_slots()
        {
            EnterDefault();

            _sender.SendSetTarget(MOB_ID);
            _sender.SendSetTarget(OTHER_PLAYER_ID);

            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID));
        }

        [Test]
        public void test_target_mirror_clear_then_select_without_a_read_between_keeps_only_the_new_hostile_target()
        {
            EnterDefault();
            _sender.SendSetTarget(OTHER_PLAYER_ID);
            _sender.SendSetTarget(MOB_ID);

            _sender.SendSetTarget(0u);
            _sender.SendSetTarget(MOB_ID);

            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_target_mirror_player_left_zone_for_the_local_id_clears_the_friendly_slot()
        {
            EnterDefault();
            _sender.SendSetTarget(LOCAL_ID);

            _targets.OnPlayerLeftZone(SERVER_TICK, LeftBody(LOCAL_ID));

            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_target_mirror_player_joined_zone_with_id_zero_is_ignored_without_a_warning()
        {
            EnterDefault();

            byte[] zeroId = JoinedBody(1u); // the codec refuses to write id 0, so zero the id bytes by hand
            zeroId.AsSpan(0, WireIdCodec.EntityIdWireSize).Clear();
            _targets.OnPlayerJoinedZone(SERVER_TICK, zeroId);
            _sender.SendSetTarget(MOB_ID);

            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_target_mirror_a_mob_target_is_not_cleared_by_other_deaths()
        {
            EnterDefault();
            _sender.SendSetTarget(MOB_ID);

            _targets.OnEntityDied(SERVER_TICK, DiedBody(OTHER_PLAYER_ID));
            _targets.OnPlayerLeftZone(SERVER_TICK, LeftBody(OTHER_PLAYER_ID));

            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
        }

        [Test]
        public void test_target_mirror_malformed_bodies_are_ignored_and_warn_once_per_type()
        {
            EnterDefault();
            LogAssert.Expect(LogType.Warning, new Regex("malformed PlayerJoinedZone"));
            LogAssert.Expect(LogType.Warning, new Regex("malformed PlayerLeftZone"));
            LogAssert.Expect(LogType.Warning, new Regex("malformed EntityDied"));

            _targets.OnPlayerJoinedZone(SERVER_TICK, new byte[2]);
            _targets.OnPlayerJoinedZone(SERVER_TICK, new byte[2]);
            _targets.OnPlayerLeftZone(SERVER_TICK, new byte[2]);
            _targets.OnPlayerLeftZone(SERVER_TICK, new byte[2]);
            _targets.OnEntityDied(SERVER_TICK, new byte[2]);
            _targets.OnEntityDied(SERVER_TICK, new byte[2]);

            LogAssert.NoUnexpectedReceived();
        }

        // ---------- in combat ----------

        [Test]
        public void test_auto_attack_mirror_in_combat_follows_the_local_cycle_timer_changes()
        {
            EnterDefault(false, 0);
            Assert.That(_autoAttack.IsInCombat, Is.False);

            Cycle(LOCAL_ID, 0);
            Assert.That(_autoAttack.IsInCombat, Is.False, "first sample equals the snapshot's timer");
            Cycle(LOCAL_ID, 500);
            Cycle(LOCAL_ID, 1000);
            Assert.That(_autoAttack.IsInCombat, Is.True);

            Cycle(LOCAL_ID, 1000);
            Assert.That(_autoAttack.IsInCombat, Is.False);
        }

        [Test]
        public void test_auto_attack_mirror_snapshot_in_combat_flag_is_taken_and_other_entities_change_nothing()
        {
            EnterDefault(true, 400);
            Assert.That(_autoAttack.IsInCombat, Is.True);

            Cycle(OTHER_PLAYER_ID, 9000);
            Cycle(OTHER_PLAYER_ID, 100);

            Assert.That(_autoAttack.IsInCombat, Is.True);
            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(0));
        }

        // ---------- beat ----------

        [Test]
        public void test_auto_attack_mirror_a_drop_counts_one_beat()
        {
            EnterDefault(false, 9000);

            Cycle(LOCAL_ID, 9500);
            Cycle(LOCAL_ID, 0);

            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(1));
        }

        [Test]
        public void test_auto_attack_mirror_a_lost_packet_still_counts_the_drop_once()
        {
            EnterDefault(false, 9000);
            Cycle(LOCAL_ID, 9500);
            int before = _autoAttack.BeatSerial;

            Cycle(LOCAL_ID, 500);

            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(before + 1));
        }

        [Test]
        public void test_auto_attack_mirror_rising_samples_count_no_beat()
        {
            EnterDefault(false, 0);
            Cycle(LOCAL_ID, 500);
            int before = _autoAttack.BeatSerial;

            Cycle(LOCAL_ID, 1000);

            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(before));
        }

        [Test]
        public void test_auto_attack_mirror_equal_sample_after_a_drop_keeps_the_beat_serial()
        {
            EnterDefault(false, 9000);
            Cycle(LOCAL_ID, 100);
            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(1));

            Cycle(LOCAL_ID, 100);

            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(1));
            Assert.That(_autoAttack.IsInCombat, Is.False);
        }

        [Test]
        public void test_auto_attack_mirror_two_byte_entity_id_is_read_in_wire_order()
        {
            // Arrange: local id 0x0102 and a cycle timer of 0x1234 pin the byte order of both fields
            EnterWith(Snapshot(Player(0x0102u, 80, 100, 30, 60, false, 0)), 0x0102u);

            // Act
            Cycle(0x0102u, 0x1234);
            Assert.That(_autoAttack.IsInCombat, Is.True);
            Cycle(0x0102u, 0x1233);

            // Assert
            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(1));
            Assert.That(_autoAttack.IsInCombat, Is.True);
        }

        [Test]
        public void test_auto_attack_mirror_body_one_byte_short_is_ignored_and_warns_once()
        {
            EnterDefault(false, 9000);
            LogAssert.Expect(LogType.Warning, new Regex("malformed CycleTimerBroadcast"));

            _autoAttack.OnCycleTimerBroadcast(SERVER_TICK, new byte[CycleTimerBroadcast.BodySize - 1]);

            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_auto_attack_mirror_first_sample_below_the_snapshot_timer_counts()
        {
            EnterDefault(false, 9000);

            Cycle(LOCAL_ID, 100);

            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(1));
        }

        [Test]
        public void test_auto_attack_mirror_nothing_counts_before_a_snapshot()
        {
            Cycle(LOCAL_ID, 9000);
            Cycle(LOCAL_ID, 100);

            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(0));
            Assert.That(_autoAttack.IsInCombat, Is.False);
        }

        [Test]
        public void test_auto_attack_mirror_is_prohibited_is_always_false()
        {
            EnterDefault(true, 5000);

            Assert.That(_autoAttack.IsProhibited, Is.False);
        }

        [Test]
        public void test_auto_attack_mirror_malformed_body_is_ignored_and_warns_once()
        {
            EnterDefault();
            LogAssert.Expect(LogType.Warning, new Regex("malformed CycleTimerBroadcast"));

            _autoAttack.OnCycleTimerBroadcast(SERVER_TICK, new byte[2]);
            _autoAttack.OnCycleTimerBroadcast(SERVER_TICK, new byte[2]);

            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(0));
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- zone exit reset ----------

        [Test]
        public void test_mirrors_zone_exit_resets_values_but_not_the_beat_serial()
        {
            // Arrange
            EnterDefault(false, 9000);
            Cycle(LOCAL_ID, 100);
            _sender.SendSetTarget(OTHER_PLAYER_ID);
            _sender.SendSetTarget(MOB_ID);
            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(1));
            Assert.That(_autoAttack.IsInCombat, Is.True);

            // Act
            _resources.OnZoneExit();
            _targets.OnZoneExit();
            _autoAttack.OnZoneExit();

            // Assert
            Assert.That(_resources.CurrentHP, Is.EqualTo(0));
            Assert.That(_resources.MaxHP, Is.EqualTo(0));
            Assert.That(_resources.CurrentMP, Is.EqualTo(0));
            Assert.That(_resources.MaxMP, Is.EqualTo(0));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));
            Assert.That(_targets.HostileTargetId, Is.EqualTo(0u));
            Assert.That(_autoAttack.IsInCombat, Is.False);
            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(1));

            // no beat counting until the next snapshot
            Cycle(LOCAL_ID, 9000);
            Cycle(LOCAL_ID, 10);
            Assert.That(_autoAttack.BeatSerial, Is.EqualTo(1));
        }

        [Test]
        public void test_mirrors_next_snapshot_after_exit_sets_the_values_again_and_forgets_old_known_players()
        {
            // Arrange
            byte[] snapshot = Snapshot(Player(LOCAL_ID, 80, 100, 30, 60, true, 400), Mob(MOB_ID));
            EnterWith(Snapshot(Player(LOCAL_ID, 1, 2, 3, 4, false, 0), Player(OTHER_PLAYER_ID, 1, 1, 1, 1, false, 0)));
            _resources.OnZoneExit();
            _targets.OnZoneExit();
            _autoAttack.OnZoneExit();

            // Act
            _resources.OnSnapshotAssembled(snapshot, snapshot.Length);
            _targets.OnSnapshotAssembled(snapshot, snapshot.Length);
            _autoAttack.OnSnapshotAssembled(snapshot, snapshot.Length);
            _sender.SendSetTarget(OTHER_PLAYER_ID);

            // Assert
            Assert.That(_resources.CurrentHP, Is.EqualTo(80));
            Assert.That(_autoAttack.IsInCombat, Is.True);
            Assert.That(_targets.HostileTargetId, Is.EqualTo(OTHER_PLAYER_ID), "9 is not in the new snapshot, so it is not a known player");
        }

        [Test]
        public void test_target_mirror_a_selection_made_before_the_exit_is_cleared_and_not_reapplied_after_the_next_snapshot()
        {
            // Arrange: the selection is applied at once, then the exit clears it
            EnterDefault();
            _sender.SendSetTarget(MOB_ID);
            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));

            // Act
            _targets.OnZoneExit();
            byte[] snapshot = Snapshot(Player(LOCAL_ID, 80, 100, 30, 60, false, 0), Mob(MOB_ID));
            _targets.OnSnapshotAssembled(snapshot, snapshot.Length);

            // Assert
            Assert.That(_targets.HostileTargetId, Is.EqualTo(0u));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(0u));
        }

        // ---------- mob death / removal (Entity Display Story 007, TR-ent-006) ----------

        [Test]
        public void test_target_mirror_entity_died_for_the_hostile_mob_clears_the_hostile_slot()
        {
            EnterDefault();
            _sender.SendSetTarget(OTHER_PLAYER_ID);
            _sender.SendSetTarget(MOB_ID);
            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));

            _targets.OnEntityDied(SERVER_TICK, DiedBody(MOB_ID));

            Assert.That(_targets.HostileTargetId, Is.EqualTo(0u));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID));
        }

        [Test]
        public void test_target_mirror_mob_left_zone_for_the_hostile_mob_clears_the_hostile_slot()
        {
            EnterDefault();
            _sender.SendSetTarget(OTHER_PLAYER_ID);
            _sender.SendSetTarget(MOB_ID);

            _targets.OnMobLeftZone(SERVER_TICK, MobLeftBody(MOB_ID));

            Assert.That(_targets.HostileTargetId, Is.EqualTo(0u));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID));
        }

        [Test]
        public void test_target_mirror_death_or_removal_of_another_mob_leaves_both_slots()
        {
            EnterDefault();
            _sender.SendSetTarget(OTHER_PLAYER_ID);
            _sender.SendSetTarget(MOB_ID);

            _targets.OnEntityDied(SERVER_TICK, DiedBody(MOB_ID + 1u));
            _targets.OnMobLeftZone(SERVER_TICK, MobLeftBody(MOB_ID + 1u));

            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID));
        }

        [Test]
        public void test_target_mirror_mob_left_zone_with_the_friendly_id_leaves_the_friendly_slot()
        {
            EnterDefault();
            _sender.SendSetTarget(OTHER_PLAYER_ID);

            _targets.OnMobLeftZone(SERVER_TICK, MobLeftBody(OTHER_PLAYER_ID));

            Assert.That(_targets.FriendlyTargetId, Is.EqualTo(OTHER_PLAYER_ID));
        }

        [Test]
        public void test_target_mirror_malformed_mob_left_zone_is_ignored_and_warns_once()
        {
            EnterDefault();
            _sender.SendSetTarget(MOB_ID);
            LogAssert.Expect(LogType.Warning, new Regex("malformed MobLeftZone"));

            _targets.OnMobLeftZone(SERVER_TICK, new byte[3]);
            _targets.OnMobLeftZone(SERVER_TICK, new byte[5]);
            _targets.OnMobLeftZone(SERVER_TICK, new byte[MobLeftZone.BodySize]); // id 0

            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_target_mirror_retargeting_a_dying_mob_holds_it_until_mob_left_zone()
        {
            // Arrange: the mob died; during the death linger the player taps its corpse again
            EnterDefault();
            _sender.SendSetTarget(MOB_ID);
            _targets.OnEntityDied(SERVER_TICK, DiedBody(MOB_ID));

            // Act
            _sender.SendSetTarget(MOB_ID);

            // Assert: the slot shows the dead mob (the server ignores it) until the mob is removed
            Assert.That(_targets.HostileTargetId, Is.EqualTo(MOB_ID));
            _targets.OnMobLeftZone(SERVER_TICK, MobLeftBody(MOB_ID));
            Assert.That(_targets.HostileTargetId, Is.EqualTo(0u));
        }

        [Test]
        public void test_target_mirror_clearing_a_dead_or_removed_mob_sends_no_deselect()
        {
            EnterDefault();
            _sender.SendSetTarget(MOB_ID);
            int serial = _selection.SelectionSerial;
            int sends = _transport.SendCount;

            _targets.OnEntityDied(SERVER_TICK, DiedBody(MOB_ID));
            _targets.OnMobLeftZone(SERVER_TICK, MobLeftBody(MOB_ID));
            _sender.SendSetTarget(MOB_ID + 1u);
            _targets.OnMobLeftZone(SERVER_TICK, MobLeftBody(MOB_ID + 1u));

            Assert.That(_targets.HostileTargetId, Is.EqualTo(0u));
            Assert.That(_selection.SelectionSerial, Is.EqualTo(serial + 1), "only the explicit SetTarget was sent");
            Assert.That(_selection.LastSentTargetId, Is.EqualTo(MOB_ID + 1u));
            Assert.That(_transport.SendCount, Is.EqualTo(sends + 1));
        }

        // ---------- no allocation ----------

        [Test]
        public void test_mirrors_steady_state_handlers_do_not_allocate()
        {
            // Arrange: warm up every path once so the known-player set and any caches have grown
            EnterDefault();
            byte[] self = SelfBody(70, 100, 40, 60);
            byte[] cycleLocal = CycleBody(LOCAL_ID, 500);
            byte[] cycleLocalLow = CycleBody(LOCAL_ID, 100);
            byte[] cycleOther = CycleBody(OTHER_PLAYER_ID, 500);
            byte[] died = DiedBody(MOB_ID);
            byte[] mobLeft = MobLeftBody(MOB_ID);
            byte[] left = LeftBody(OTHER_PLAYER_ID);
            byte[] joined = JoinedBody(OTHER_PLAYER_ID);
            _resources.OnSelfResourceUpdate(SERVER_TICK, self);
            _autoAttack.OnCycleTimerBroadcast(SERVER_TICK, cycleLocal);
            _targets.OnEntityDied(SERVER_TICK, died);
            _targets.OnMobLeftZone(SERVER_TICK, mobLeft);
            _targets.OnPlayerLeftZone(SERVER_TICK, left);
            _targets.OnPlayerJoinedZone(SERVER_TICK, joined);
            _sender.SendSetTarget(MOB_ID);
            _sender.SendSetTarget(OTHER_PLAYER_ID);
            _ = _targets.HostileTargetId;
            _ = _targets.FriendlyTargetId;

            // Act / Assert
            Assert.That(() => _resources.OnSelfResourceUpdate(SERVER_TICK, self), Is.Not.AllocatingGCMemory());
            Assert.That(() => _autoAttack.OnCycleTimerBroadcast(SERVER_TICK, cycleLocalLow), Is.Not.AllocatingGCMemory());
            Assert.That(() => _autoAttack.OnCycleTimerBroadcast(SERVER_TICK, cycleOther), Is.Not.AllocatingGCMemory());
            Assert.That(() => _targets.OnEntityDied(SERVER_TICK, died), Is.Not.AllocatingGCMemory());
            Assert.That(() => _targets.OnMobLeftZone(SERVER_TICK, mobLeft), Is.Not.AllocatingGCMemory());
            Assert.That(() => _targets.OnPlayerLeftZone(SERVER_TICK, left), Is.Not.AllocatingGCMemory());
            Assert.That(() => _targets.OnPlayerJoinedZone(SERVER_TICK, joined), Is.Not.AllocatingGCMemory());
            Assert.That(() => _sender.SendSetTarget(OTHER_PLAYER_ID), Is.Not.AllocatingGCMemory());
            Assert.That(() => { _ = _targets.FriendlyTargetId; }, Is.Not.AllocatingGCMemory());
            Assert.That(() => { _ = _targets.HostileTargetId; }, Is.Not.AllocatingGCMemory());
        }
    }
}
