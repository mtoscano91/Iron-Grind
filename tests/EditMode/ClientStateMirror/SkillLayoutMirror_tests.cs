using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Authentication;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Client.Catalog;
using IronGrind.Client.Mirrors;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.SkillSystem;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>Client State Mirror Story 007: the skill state mirror and the action bar layout mirror.</summary>
    [TestFixture]
    internal sealed class SkillLayoutMirror_Tests
    {
        private const uint LOCAL_ID = 7u;
        private const uint OTHER_PLAYER_ID = 9u;
        private const uint SERVER_TICK = 500u;
        private const int ENVELOPE = ServerMessageEnvelope.WireSize;
        private static readonly byte[] Token = { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };

        private static readonly SkillID S1 = new SkillID(101u); // unlock 1
        private static readonly SkillID S2 = new SkillID(102u); // unlock 5
        private static readonly SkillID S3 = new SkillID(103u); // unlock 10
        private static readonly SkillID Outside = new SkillID(999u);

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
            private readonly Dictionary<uint, SkillCatalogEntry> _entries = new Dictionary<uint, SkillCatalogEntry>();

            public FakeSkillCatalog Add(SkillID id, int unlockLevel, int cooldownTicks, TargetConstraint constraint)
            {
                _entries[id.Value] = new SkillCatalogEntry(id, "Skill" + id.Value, unlockLevel, cooldownTicks, constraint);
                return this;
            }

            public bool TryGetSkill(SkillID id, out SkillCatalogEntry entry) => _entries.TryGetValue(id.Value, out entry);
        }

        private FakeTransport _transport;
        private FakeLogin _login;
        private ClientZoneSession _session;
        private ClientSkillStateMirror _skills;
        private ClientActionBarLayoutMirror _layout;
        private readonly List<(SkillID Skill, bool Accepted, SkillCastRejectionCode Code)> _results =
            new List<(SkillID, bool, SkillCastRejectionCode)>();

        [SetUp]
        public void SetUp()
        {
            _transport = new FakeTransport();
            _login = new FakeLogin();
            _session = new ClientZoneSession(new ClientZoneSessionConfig { GatewayBaseUrl = "https://127.0.0.1:8443" },
                _login, _transport, new FakeClock(), null);
            var source = new FakeSkillCatalog()
                .Add(S1, 1, 40, TargetConstraint.SingleHostile)
                .Add(S2, 5, 80, TargetConstraint.SingleFriendly)
                .Add(S3, 10, 120, TargetConstraint.SingleHostile);
            _skills = new ClientSkillStateMirror(_session, new ClientSkillCatalog(source), new[] { S1, S2, S3 });
            _session.SnapshotAssembled += _skills.OnSnapshotAssembled;
            _results.Clear();
            _skills.LocalCastResult += (skill, accepted, code) => _results.Add((skill, accepted, code));
            _layout = new ClientActionBarLayoutMirror();
        }

        // ---------- builders ----------

        private static EntityState Player(uint id, int level)
            => EntityState.CreatePlayer(new EntityID(id), 0, 0, 0, 0, 0, 0, 32767, 50, 100, false, false, 0, 0,
                "P" + id, level, 10, 20, 0, false, 0u);

        private static byte[] EntitySnapshot(params EntityState[] entries)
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

        private void EnterWith(byte[] snapshotPayload)
        {
            _session.Begin("alice", "pw");
            _login.Complete();
            _transport.Listener.OnConnected();
            _transport.Listener.OnMessageReceived(Identity(LOCAL_ID));
            _transport.Listener.OnMessageReceived(Fragment(snapshotPayload));
            Assert.That(_session.State, Is.EqualTo(ClientZoneSessionState.Entered));
        }

        private void EnterAtLevel(int level) => EnterWith(EntitySnapshot(Player(LOCAL_ID, level), Player(OTHER_PLAYER_ID, 30)));

        private static byte[] CooldownSnapshotBody(params (SkillID Skill, uint Expiry)[] entries)
        {
            var snapshot = new SkillCooldownSnapshot();
            for (int i = 0; i < entries.Length; i++)
            {
                snapshot.SetEntry(i, new SkillCooldownEntry(entries[i].Skill.Value, entries[i].Expiry));
            }

            var body = new byte[SkillCooldownSnapshot.BodySize];
            SkillCooldownSnapshotCodec.WriteBody(body, in snapshot);
            return body;
        }

        private static byte[] UpdateBody(SkillID skill, uint expiry)
        {
            var body = new byte[SkillCooldownUpdate.BodySize];
            SkillCooldownUpdateCodec.WriteBody(body, new SkillCooldownUpdate(skill.Value, expiry));
            return body;
        }

        private static byte[] UnlockBody(SkillID skill)
        {
            var body = new byte[SkillUnlockNotification.BodySize];
            SkillUnlockNotificationCodec.WriteBody(body, new SkillUnlockNotification(skill));
            return body;
        }

        private static byte[] ResultBody(in SkillCastResult result)
        {
            var body = new byte[SkillCastResult.BodySize];
            SkillCastResultCodec.WriteBody(body, in result);
            return body;
        }

        private static byte[] AcceptedBody(SkillID skill, uint caster)
            => ResultBody(SkillCastResult.Accepted(skill.Value, caster, 20u, 10, 0, false, false, 40));

        private static byte[] RejectedBody(SkillID skill, uint caster, byte code)
            => ResultBody(SkillCastResult.Rejected(skill.Value, caster, 20u, code));

        private static ActionBarLayout SampleLayout(bool expanded)
            => new ActionBarLayout(new ActionSlot(ActionSlotKind.Skill, 101u), new ActionSlot(ActionSlotKind.Skill, 102u),
                ActionSlot.Empty, new ActionSlot(ActionSlotKind.Potion, 5u), ActionSlot.Empty, ActionSlot.Empty,
                ActionSlot.Empty, ActionSlot.Empty, expanded);

        private static byte[] LayoutBody(in ActionBarLayout layout)
        {
            var body = new byte[ActionBarLayout.BODY_SIZE];
            ActionBarLayoutBodyCodec.Write(body, in layout);
            return body;
        }

        // ---------- unlocked at entry ----------

        [Test]
        public void test_snapshot_level3_unlocks_only_skills_at_or_below_level()
        {
            // Act
            EnterAtLevel(3);

            // Assert
            Assert.That(_skills.IsUnlocked(S1), Is.True);
            Assert.That(_skills.IsUnlocked(S2), Is.False);
            Assert.That(_skills.IsUnlocked(S3), Is.False);
        }

        [Test]
        public void test_snapshot_level_equal_to_unlock_level_unlocks_skill()
        {
            // Act
            EnterAtLevel(5);

            // Assert
            Assert.That(_skills.IsUnlocked(S1), Is.True);
            Assert.That(_skills.IsUnlocked(S2), Is.True);
            Assert.That(_skills.IsUnlocked(S3), Is.False);
        }

        [Test]
        public void test_snapshot_without_local_entity_locks_all_and_warns_once()
        {
            // Arrange
            byte[] noLocal = EntitySnapshot(Player(OTHER_PLAYER_ID, 30));
            LogAssert.Expect(LogType.Warning, new Regex("no local entity in the snapshot"));

            // Act
            EnterWith(noLocal);
            _skills.OnSnapshotAssembled(noLocal, noLocal.Length);

            // Assert
            Assert.That(_skills.IsUnlocked(S1), Is.False);
            Assert.That(_skills.IsUnlocked(S2), Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_snapshot_without_local_entity_clears_previous_unlocks()
        {
            // Arrange
            EnterAtLevel(30);
            byte[] noLocal = EntitySnapshot(Player(OTHER_PLAYER_ID, 30));
            LogAssert.Expect(LogType.Warning, new Regex("no local entity in the snapshot"));

            // Act
            _skills.OnSnapshotAssembled(noLocal, noLocal.Length);

            // Assert
            Assert.That(_skills.IsUnlocked(S1), Is.False);
        }

        [Test]
        public void test_skill_outside_class_reads_locked_without_data()
        {
            // Act
            EnterAtLevel(30);

            // Assert
            Assert.That(_skills.IsUnlocked(Outside), Is.False);
            Assert.That(_skills.HasCooldownData(Outside), Is.False);
            Assert.That(_skills.GetCooldownExpiryTick(Outside), Is.EqualTo(0u));
        }

        [Test]
        public void test_static_half_delegates_to_catalog()
        {
            // Assert
            Assert.That(_skills.GetUnlockLevel(S2), Is.EqualTo(5));
            Assert.That(_skills.GetCooldownTicks(S2), Is.EqualTo(80));
            Assert.That(_skills.GetTargetConstraint(S2), Is.EqualTo(TargetConstraint.SingleFriendly));
        }

        // ---------- cooldown snapshot ----------

        [Test]
        public void test_cooldown_snapshot_sets_listed_skills_and_skips_padding()
        {
            // Arrange
            EnterAtLevel(5);

            // Act
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, CooldownSnapshotBody((S1, 100u), (S2, 0u)));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(100u));
            Assert.That(_skills.HasCooldownData(S1), Is.True);
            Assert.That(_skills.HasCooldownData(S2), Is.True);
            Assert.That(_skills.GetCooldownExpiryTick(S2), Is.EqualTo(0u));
            Assert.That(_skills.HasCooldownData(S3), Is.False);
        }

        [Test]
        public void test_cooldown_snapshot_nonzero_expiry_unlocks_level_locked_skill()
        {
            // Arrange
            EnterAtLevel(5);

            // Act
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, CooldownSnapshotBody((S3, 200u)));

            // Assert
            Assert.That(_skills.IsUnlocked(S3), Is.True);
            Assert.That(_skills.GetCooldownExpiryTick(S3), Is.EqualTo(200u));
        }

        [Test]
        public void test_cooldown_snapshot_zero_expiry_does_not_unlock()
        {
            // Arrange
            EnterAtLevel(5);

            // Act
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, CooldownSnapshotBody((S3, 0u)));

            // Assert
            Assert.That(_skills.IsUnlocked(S3), Is.False);
        }

        [Test]
        public void test_cooldown_snapshot_malformed_body_dropped_and_logged_once()
        {
            // Arrange
            EnterAtLevel(5);
            LogAssert.Expect(LogType.Warning, new Regex("malformed SkillCooldownSnapshot"));

            // Act
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, new byte[SkillCooldownSnapshot.BodySize - 1]);
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, new byte[SkillCooldownSnapshot.BodySize - 1]);

            // Assert
            Assert.That(_skills.HasCooldownData(S1), Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_cooldown_snapshot_entry_outside_class_ignored_and_logged_once()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("ignoring skill id 999"));

            // Act
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, CooldownSnapshotBody((Outside, 300u), (S1, 100u)));
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, CooldownSnapshotBody((Outside, 300u)));

            // Assert
            Assert.That(_skills.HasCooldownData(Outside), Is.False);
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(100u));
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- cooldown update / stale rule ----------

        [Test]
        public void test_cooldown_update_sets_expiry_and_data()
        {
            // Act
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 150u));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(150u));
            Assert.That(_skills.HasCooldownData(S1), Is.True);
        }

        [Test]
        public void test_accepted_cast_result_alone_sets_no_expiry()
        {
            // Arrange
            EnterAtLevel(5);

            // Act
            _skills.OnSkillCastResult(SERVER_TICK, AcceptedBody(S1, LOCAL_ID));

            // Assert
            Assert.That(_skills.HasCooldownData(S1), Is.False);
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(0u));
        }

        [Test]
        public void test_update_from_older_tick_is_ignored()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 150u));

            // Act
            _skills.OnSkillCooldownUpdate(9u, UpdateBody(S1, 300u));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(150u));
        }

        [Test]
        public void test_update_from_newer_tick_with_lower_expiry_applies()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 150u));

            // Act
            _skills.OnSkillCooldownUpdate(12u, UpdateBody(S1, 120u));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(120u));
        }

        [Test]
        public void test_update_from_same_tick_applies()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 150u));

            // Act
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 175u));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(175u));
        }

        [Test]
        public void test_update_after_tick_wraparound_applies()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(uint.MaxValue - 1u, UpdateBody(S1, 150u));

            // Act
            _skills.OnSkillCooldownUpdate(2u, UpdateBody(S1, 40u));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(40u));
        }

        [Test]
        public void test_snapshot_older_than_update_is_ignored_per_skill()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(20u, UpdateBody(S1, 150u));

            // Act
            _skills.OnSkillCooldownSnapshot(15u, CooldownSnapshotBody((S1, 90u), (S2, 60u)));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(150u));
            Assert.That(_skills.GetCooldownExpiryTick(S2), Is.EqualTo(60u));
        }

        [Test]
        public void test_cooldown_update_malformed_body_dropped_and_logged_once()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("malformed SkillCooldownUpdate"));

            // Act
            _skills.OnSkillCooldownUpdate(10u, new byte[SkillCooldownUpdate.BodySize + 1]);
            _skills.OnSkillCooldownUpdate(10u, new byte[SkillCooldownUpdate.BodySize - 1]);

            // Assert
            Assert.That(_skills.HasCooldownData(S1), Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- unlock ----------

        [Test]
        public void test_two_unlock_notifications_in_one_drain_both_unlock()
        {
            // Arrange
            EnterAtLevel(1);

            // Act
            _skills.OnSkillUnlockNotification(SERVER_TICK, UnlockBody(S2));
            _skills.OnSkillUnlockNotification(SERVER_TICK, UnlockBody(S3));

            // Assert
            Assert.That(_skills.IsUnlocked(S2), Is.True);
            Assert.That(_skills.IsUnlocked(S3), Is.True);
        }

        [Test]
        public void test_unlock_unknown_skill_ignored_and_logged_once()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("ignoring skill id 999"));

            // Act
            _skills.OnSkillUnlockNotification(SERVER_TICK, UnlockBody(Outside));
            _skills.OnSkillUnlockNotification(SERVER_TICK, UnlockBody(Outside));

            // Assert
            Assert.That(_skills.IsUnlocked(Outside), Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_unlock_malformed_body_dropped_and_logged_once()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("malformed SkillUnlockNotification"));

            // Act
            _skills.OnSkillUnlockNotification(SERVER_TICK, new byte[3]);
            _skills.OnSkillUnlockNotification(SERVER_TICK, new byte[5]);

            // Assert
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- cast result hook ----------

        [Test]
        public void test_local_accepted_cast_raises_one_event()
        {
            // Arrange
            EnterAtLevel(5);

            // Act
            _skills.OnSkillCastResult(SERVER_TICK, AcceptedBody(S1, LOCAL_ID));

            // Assert
            Assert.That(_results.Count, Is.EqualTo(1));
            Assert.That(_results[0].Skill, Is.EqualTo(S1));
            Assert.That(_results[0].Accepted, Is.True);
            Assert.That((byte)_results[0].Code, Is.EqualTo(0));
        }

        [Test]
        public void test_local_rejected_on_cooldown_raises_code()
        {
            // Arrange
            EnterAtLevel(5);

            // Act
            _skills.OnSkillCastResult(SERVER_TICK, RejectedBody(S2, LOCAL_ID, (byte)SkillCastRejectionCode.OnCooldown));

            // Assert
            Assert.That(_results.Count, Is.EqualTo(1));
            Assert.That(_results[0].Skill, Is.EqualTo(S2));
            Assert.That(_results[0].Accepted, Is.False);
            Assert.That(_results[0].Code, Is.EqualTo(SkillCastRejectionCode.OnCooldown));
        }

        [Test]
        public void test_other_caster_result_raises_nothing()
        {
            // Arrange
            EnterAtLevel(5);

            // Act
            _skills.OnSkillCastResult(SERVER_TICK, AcceptedBody(S1, OTHER_PLAYER_ID));

            // Assert
            Assert.That(_results, Is.Empty);
        }

        [Test]
        public void test_result_before_local_identity_raises_nothing()
        {
            // Act: no entry yet, LocalEntityId is 0; a result with caster 0 must not match.
            _skills.OnSkillCastResult(SERVER_TICK, AcceptedBody(S1, 0u));

            // Assert
            Assert.That(_results, Is.Empty);
        }

        [Test]
        public void test_unknown_rejection_code_passed_through()
        {
            // Arrange
            EnterAtLevel(5);

            // Act
            _skills.OnSkillCastResult(SERVER_TICK, RejectedBody(S1, LOCAL_ID, 200));

            // Assert
            Assert.That(_results.Count, Is.EqualTo(1));
            Assert.That((byte)_results[0].Code, Is.EqualTo(200));
        }

        [Test]
        public void test_cast_result_malformed_body_dropped_and_logged_once()
        {
            // Arrange
            EnterAtLevel(5);
            LogAssert.Expect(LogType.Warning, new Regex("malformed SkillCastResult"));

            // Act
            _skills.OnSkillCastResult(SERVER_TICK, new byte[SkillCastResult.BodySize - 1]);
            _skills.OnSkillCastResult(SERVER_TICK, new byte[SkillCastResult.BodySize - 1]);

            // Assert
            Assert.That(_results, Is.Empty);
            LogAssert.NoUnexpectedReceived();
        }

        // ---------- prediction ----------

        [Test]
        public void test_predict_without_data_then_revert_restores_no_data()
        {
            // Act
            _skills.Predict(S1, 500u);

            // Assert
            Assert.That(_skills.HasCooldownData(S1), Is.True);
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(500u));

            // Act
            _skills.Revert(S1);

            // Assert
            Assert.That(_skills.HasCooldownData(S1), Is.False);
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(0u));
        }

        [Test]
        public void test_revert_after_server_update_keeps_server_value()
        {
            // Arrange
            _skills.Predict(S1, 500u);
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 450u));

            // Act
            _skills.Revert(S1);

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(450u));
            Assert.That(_skills.HasCooldownData(S1), Is.True);
        }

        [Test]
        public void test_revert_without_predict_changes_nothing()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 150u));

            // Act
            _skills.Revert(S1);
            _skills.Revert(S2);

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(150u));
            Assert.That(_skills.HasCooldownData(S2), Is.False);
        }

        [Test]
        public void test_predict_over_server_value_then_revert_restores_server_value()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 150u));

            // Act
            _skills.Predict(S1, 900u);
            _skills.Predict(S1, 950u);
            _skills.Revert(S1);

            // Assert: the state before the first prediction comes back.
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(150u));
            Assert.That(_skills.HasCooldownData(S1), Is.True);
        }

        [Test]
        public void test_batch_order_result_revert_update_gives_update_value()
        {
            // Arrange: the pipeline predicted, then an OnCooldown rejection and its companion update arrive in one batch.
            EnterAtLevel(5);
            _skills.LocalCastResult += (skill, accepted, code) =>
            {
                if (!accepted)
                {
                    _skills.Revert(skill);
                }
            };
            _skills.Predict(S1, 500u);

            // Act
            _skills.OnSkillCastResult(SERVER_TICK, RejectedBody(S1, LOCAL_ID, (byte)SkillCastRejectionCode.OnCooldown));
            _skills.OnSkillCooldownUpdate(SERVER_TICK, UpdateBody(S1, 620u));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(620u));
            Assert.That(_skills.HasCooldownData(S1), Is.True);
        }

        [Test]
        public void test_stale_server_value_does_not_replace_prediction()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(20u, UpdateBody(S1, 150u));
            _skills.Predict(S1, 500u);

            // Act
            _skills.OnSkillCooldownUpdate(19u, UpdateBody(S1, 300u));
            _skills.Revert(S1);

            // Assert: the stale update was ignored, so the prediction still stood and Revert restored 150.
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(150u));
        }

        [Test]
        public void test_predict_skill_outside_class_is_ignored()
        {
            // Act
            _skills.Predict(Outside, 500u);

            // Assert
            Assert.That(_skills.HasCooldownData(Outside), Is.False);
        }

        // ---------- zone exit ----------

        [Test]
        public void test_zone_exit_clears_skill_state_and_predictions()
        {
            // Arrange
            EnterAtLevel(5);
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, CooldownSnapshotBody((S1, 100u), (S2, 0u)));
            _skills.OnSkillCooldownUpdate(SERVER_TICK + 1u, UpdateBody(S2, 700u));
            _skills.Predict(S3, 800u);

            // Act
            _skills.OnZoneExit();
            _skills.Revert(S3);

            // Assert
            Assert.That(_skills.IsUnlocked(S1), Is.False);
            Assert.That(_skills.IsUnlocked(S2), Is.False);
            Assert.That(_skills.HasCooldownData(S1), Is.False);
            Assert.That(_skills.HasCooldownData(S2), Is.False);
            Assert.That(_skills.HasCooldownData(S3), Is.False);
            Assert.That(_skills.GetCooldownExpiryTick(S3), Is.EqualTo(0u));
        }

        [Test]
        public void test_zone_exit_clears_stored_ticks_so_next_entry_low_tick_applies()
        {
            // Arrange
            _skills.OnSkillCooldownUpdate(1000u, UpdateBody(S1, 1100u));

            // Act
            _skills.OnZoneExit();
            _skills.OnSkillCooldownSnapshot(5u, CooldownSnapshotBody((S1, 60u)));

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(60u));
        }

        // ---------- layout ----------

        [Test]
        public void test_layout_before_any_message_is_default()
        {
            // Assert
            Assert.That(_layout.Layout, Is.EqualTo(ActionBarLayout.Default));
        }

        [Test]
        public void test_layout_message_replaces_layout_and_raises_once()
        {
            // Arrange
            int raised = 0;
            _layout.LayoutChanged += () => raised++;
            ActionBarLayout expected = SampleLayout(true);

            // Act
            _layout.OnActionBarLayoutMessage(SERVER_TICK, LayoutBody(in expected));

            // Assert
            Assert.That(_layout.Layout, Is.EqualTo(expected));
            Assert.That(raised, Is.EqualTo(1));
        }

        [Test]
        public void test_equal_layout_message_raises_again()
        {
            // Arrange
            int raised = 0;
            _layout.LayoutChanged += () => raised++;
            byte[] body = LayoutBody(SampleLayout(false));

            // Act
            _layout.OnActionBarLayoutMessage(SERVER_TICK, body);
            _layout.OnActionBarLayoutMessage(SERVER_TICK, body);

            // Assert
            Assert.That(raised, Is.EqualTo(2));
        }

        [Test]
        public void test_local_layout_over_mirror_sees_server_change()
        {
            // Arrange
            using var local = new LocalActionBarLayout(_layout);
            ActionBarLayout expected = SampleLayout(true);

            // Act
            _layout.OnActionBarLayoutMessage(SERVER_TICK, LayoutBody(in expected));

            // Assert
            Assert.That(local.Layout, Is.EqualTo(expected));
            Assert.That(local.LastChangeSource, Is.EqualTo(ActionBarLayoutChangeSource.Server));
        }

        [Test]
        public void test_layout_malformed_body_dropped_and_logged_once()
        {
            // Arrange
            int raised = 0;
            _layout.LayoutChanged += () => raised++;
            LogAssert.Expect(LogType.Warning, new Regex("malformed ActionBarLayoutMessage"));

            // Act
            _layout.OnActionBarLayoutMessage(SERVER_TICK, new byte[ActionBarLayout.BODY_SIZE - 1]);
            _layout.OnActionBarLayoutMessage(SERVER_TICK, new byte[ActionBarLayout.BODY_SIZE + 1]);

            // Assert
            Assert.That(raised, Is.EqualTo(0));
            Assert.That(_layout.Layout, Is.EqualTo(ActionBarLayout.Default));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_layout_invalid_slot_blanked_and_logged_once()
        {
            // Arrange: slot 2 holds kind 9 (above Potion).
            byte[] body = LayoutBody(SampleLayout(false));
            body[2 * 5] = 9;
            LogAssert.Expect(LogType.Warning, new Regex("blanked structurally invalid slots"));

            // Act
            _layout.OnActionBarLayoutMessage(SERVER_TICK, body);
            _layout.OnActionBarLayoutMessage(SERVER_TICK, body);

            // Assert
            Assert.That(_layout.Layout[2], Is.EqualTo(ActionSlot.Empty));
            Assert.That(_layout.Layout[0], Is.EqualTo(new ActionSlot(ActionSlotKind.Skill, 101u)));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_layout_kept_across_skill_zone_exit()
        {
            // Arrange
            ActionBarLayout expected = SampleLayout(true);
            _layout.OnActionBarLayoutMessage(SERVER_TICK, LayoutBody(in expected));

            // Act
            _skills.OnZoneExit();

            // Assert
            Assert.That(_layout.Layout, Is.EqualTo(expected));
            Assert.That(_layout.Layout.BarIsExpanded, Is.True);
        }

        // ---------- review follow-ups ----------

        private ClientSkillStateMirror MirrorWith(params SkillID[] classSkills)
        {
            var source = new FakeSkillCatalog()
                .Add(S1, 1, 40, TargetConstraint.SingleHostile)
                .Add(S2, 5, 80, TargetConstraint.SingleFriendly);
            return new ClientSkillStateMirror(_session, new ClientSkillCatalog(source), classSkills);
        }

        [Test]
        public void test_snapshot_after_zone_exit_unlocks_again()
        {
            // Arrange
            EnterAtLevel(5);
            _skills.OnZoneExit();
            Assert.That(_skills.IsUnlocked(S1), Is.False);
            byte[] snapshot = EntitySnapshot(Player(LOCAL_ID, 5));

            // Act
            _skills.OnSnapshotAssembled(snapshot, snapshot.Length);

            // Assert
            Assert.That(_skills.IsUnlocked(S1), Is.True);
            Assert.That(_skills.IsUnlocked(S2), Is.True);
            Assert.That(_skills.IsUnlocked(S3), Is.False);
        }

        [Test]
        public void test_more_than_ten_class_skills_keeps_ten_and_warns()
        {
            // Arrange
            var ids = new SkillID[11];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = new SkillID(201u + (uint)i);
            }

            LogAssert.Expect(LogType.Warning, new Regex("more than 10 skills"));

            // Act
            ClientSkillStateMirror mirror = MirrorWith(ids);
            mirror.Predict(ids[9], 500u);
            mirror.Predict(ids[10], 500u);

            // Assert
            Assert.That(mirror.HasCooldownData(ids[9]), Is.True);
            Assert.That(mirror.HasCooldownData(ids[10]), Is.False);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_invalid_and_duplicate_class_skills_are_skipped()
        {
            // Arrange: ten distinct ids plus an Invalid entry and a duplicate; neither uses a slot, so no warning.
            var ids = new List<SkillID> { SkillID.Invalid, S1, S1 };
            for (uint i = 0; i < 9; i++)
            {
                ids.Add(new SkillID(301u + i));
            }

            // Act
            ClientSkillStateMirror mirror = MirrorWith(ids.ToArray());
            mirror.Predict(SkillID.Invalid, 500u);
            mirror.Predict(new SkillID(309u), 600u);

            // Assert
            Assert.That(mirror.HasCooldownData(SkillID.Invalid), Is.False);
            Assert.That(mirror.IsUnlocked(SkillID.Invalid), Is.False);
            Assert.That(mirror.GetCooldownExpiryTick(new SkillID(309u)), Is.EqualTo(600u));
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_duplicate_class_skill_does_not_hide_later_skill()
        {
            // Arrange
            ClientSkillStateMirror mirror = MirrorWith(S1, S1, S2);
            _session.SnapshotAssembled += mirror.OnSnapshotAssembled;

            // Act
            EnterAtLevel(5);

            // Assert
            Assert.That(mirror.IsUnlocked(S1), Is.True);
            Assert.That(mirror.IsUnlocked(S2), Is.True);
        }

        [Test]
        public void test_constructor_null_arguments_throw()
        {
            // Arrange
            var catalog = new ClientSkillCatalog(new FakeSkillCatalog());
            var skills = new[] { S1 };

            // Act / Assert
            Assert.Throws<ArgumentNullException>(() => new ClientSkillStateMirror(null, catalog, skills));
            Assert.Throws<ArgumentNullException>(() => new ClientSkillStateMirror(_session, null, skills));
            Assert.Throws<ArgumentNullException>(() => new ClientSkillStateMirror(_session, catalog, null));
        }

        [Test]
        public void test_stale_snapshot_entry_with_expiry_does_not_unlock()
        {
            // Arrange
            EnterAtLevel(5);
            _skills.OnSkillCooldownUpdate(20u, UpdateBody(S3, 0u));

            // Act
            _skills.OnSkillCooldownSnapshot(15u, CooldownSnapshotBody((S3, 200u)));

            // Assert
            Assert.That(_skills.IsUnlocked(S3), Is.False);
            Assert.That(_skills.GetCooldownExpiryTick(S3), Is.EqualTo(0u));
        }

        [Test]
        public void test_predict_after_server_value_reverts_to_that_value()
        {
            // Arrange
            _skills.Predict(S1, 500u);
            _skills.OnSkillCooldownUpdate(10u, UpdateBody(S1, 150u));

            // Act
            _skills.Predict(S1, 900u);
            _skills.Revert(S1);

            // Assert
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(150u));
            Assert.That(_skills.HasCooldownData(S1), Is.True);
        }

        [Test]
        public void test_cooldown_snapshot_replaces_prediction()
        {
            // Arrange
            _skills.Predict(S1, 500u);

            // Act
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, CooldownSnapshotBody((S1, 0u)));
            _skills.Revert(S1);

            // Assert
            Assert.That(_skills.HasCooldownData(S1), Is.True);
            Assert.That(_skills.GetCooldownExpiryTick(S1), Is.EqualTo(0u));
        }

        [Test]
        public void test_snapshot_assembled_with_null_buffer_locks_all_and_warns()
        {
            // Arrange
            EnterAtLevel(5);
            LogAssert.Expect(LogType.Warning, new Regex("no local entity in the snapshot"));

            // Act
            _skills.OnSnapshotAssembled(null, 0);

            // Assert
            Assert.That(_skills.IsUnlocked(S1), Is.False);
        }

        [Test]
        public void test_layout_blanking_keeps_expanded_flag_and_raises_once()
        {
            // Arrange: slot 2 holds kind 9, slot 7 is Empty with a non-zero id.
            int raised = 0;
            _layout.LayoutChanged += () => raised++;
            byte[] body = LayoutBody(SampleLayout(true));
            body[2 * 5] = 9;
            body[7 * 5 + 1] = 42;
            LogAssert.Expect(LogType.Warning, new Regex("blanked structurally invalid slots"));

            // Act
            _layout.OnActionBarLayoutMessage(SERVER_TICK, body);

            // Assert
            Assert.That(raised, Is.EqualTo(1));
            Assert.That(_layout.Layout.BarIsExpanded, Is.True);
            Assert.That(_layout.Layout[2], Is.EqualTo(ActionSlot.Empty));
            Assert.That(_layout.Layout[7], Is.EqualTo(ActionSlot.Empty));
            Assert.That(_layout.Layout[3], Is.EqualTo(new ActionSlot(ActionSlotKind.Potion, 5u)));
        }

        // ---------- allocation ----------

        [Test]
        public void test_handlers_and_prediction_do_not_allocate_in_steady_state()
        {
            // Arrange
            EnterAtLevel(5);
            byte[] snapshot = CooldownSnapshotBody((S1, 100u), (S2, 0u));
            byte[] update = UpdateBody(S1, 150u);
            byte[] unlock = UnlockBody(S3);
            byte[] localResult = AcceptedBody(S1, LOCAL_ID);
            byte[] otherResult = AcceptedBody(S1, OTHER_PLAYER_ID);
            byte[] layout = LayoutBody(SampleLayout(true));
            _layout.LayoutChanged += () => { };
            _skills.OnSkillCooldownSnapshot(SERVER_TICK, snapshot);
            _skills.OnSkillCooldownUpdate(SERVER_TICK, update);
            _skills.OnSkillUnlockNotification(SERVER_TICK, unlock);
            _skills.OnSkillCastResult(SERVER_TICK, localResult);
            _skills.OnSkillCastResult(SERVER_TICK, otherResult);
            _skills.Predict(S2, 900u);
            _skills.Revert(S2);
            _layout.OnActionBarLayoutMessage(SERVER_TICK, layout);
            _ = _skills.IsUnlocked(S1);
            _ = _skills.HasCooldownData(S1);
            _ = _skills.GetCooldownExpiryTick(S1);
            _results.Capacity = 64;

            // Act / Assert
            Assert.That(() => _skills.OnSkillCooldownSnapshot(SERVER_TICK, snapshot), Is.Not.AllocatingGCMemory());
            Assert.That(() => _skills.OnSkillCooldownUpdate(SERVER_TICK, update), Is.Not.AllocatingGCMemory());
            Assert.That(() => _skills.OnSkillUnlockNotification(SERVER_TICK, unlock), Is.Not.AllocatingGCMemory());
            Assert.That(() => _skills.OnSkillCastResult(SERVER_TICK, localResult), Is.Not.AllocatingGCMemory());
            Assert.That(() => _skills.OnSkillCastResult(SERVER_TICK, otherResult), Is.Not.AllocatingGCMemory());
            Assert.That(() => _skills.Predict(S2, 900u), Is.Not.AllocatingGCMemory());
            Assert.That(() => _skills.Revert(S2), Is.Not.AllocatingGCMemory());
            Assert.That(() => _layout.OnActionBarLayoutMessage(SERVER_TICK, layout), Is.Not.AllocatingGCMemory());
            Assert.That(() => { _ = _skills.IsUnlocked(S1); _ = _skills.GetCooldownExpiryTick(S1); }, Is.Not.AllocatingGCMemory());
        }
    }
}
