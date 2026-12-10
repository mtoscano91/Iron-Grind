using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.CharacterStats;
using IronGrind.Client.Entities;
using IronGrind.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>
    /// Entity Display Story 006: per-tick positions (<c>EntityPositionUpdate</c>, <c>SelfPositionUpdate</c>), newest tick wins,
    /// facing from the move direction above <c>FACING_MIN_MOVE_M</c>, <see cref="LastServerPositionSource"/> and
    /// <see cref="EntityDisplayConfig"/>.
    /// </summary>
    [TestFixture]
    internal sealed class ClientEntityPositions_Tests
    {
        private const uint L = RegistrySessionKit.LOCAL;
        private const uint P = 50u;
        private const uint M = 100u;
        private const uint UNKNOWN = 999u;
        private const ushort MOB_TYPE = 7;
        private const int ALLOCATION_ROUNDS = 1000;
        private const float EPSILON = 0.0001f;

        private sealed class FakeLocalFacing : ILocalFacingSource
        {
            public float YawDeg { get; set; }
        }

        private RegistrySessionKit _kit;
        private ClientEntityRegistry _registry;
        private FakeLocalFacing _localFacing;
        private LastServerPositionSource _source;
        private List<string> _events;
        private uint _base;

        [SetUp]
        public void SetUp()
        {
            _kit = new RegistrySessionKit();
            _kit.ConnectWithIdentity();
            Build(EntityDisplayConfig.DEFAULT_FACING_MIN_MOVE_M);
        }

        // A registry with the given threshold, the local player L, remote P (facing 90°) and mob M (facing 180°).
        private void Build(float facingMinMoveM)
        {
            _registry = new ClientEntityRegistry(_kit.Session, facingMinMoveM);
            _localFacing = new FakeLocalFacing { YawDeg = 10f };
            _source = new LastServerPositionSource(_registry, _localFacing);
            byte[] snapshot = RegistrySessionKit.Snapshot(
                RegistrySessionKit.Player(L, 0, 0, 100, 100, false, "Local", 1, facing: 450),
                RegistrySessionKit.Player(P, 200, 300, 100, 100, false, "Remote", 1, facing: 900),
                RegistrySessionKit.Mob(M, MOB_TYPE, -100, 50, 60, 60, facing: 1800));
            _registry.OnSnapshotAssembled(snapshot, snapshot.Length);
            _base = Get(P).PositionTick;
            _events = new List<string>();
            _registry.Added += id => _events.Add("Added(" + id + ")");
            _registry.Removed += id => _events.Add("Removed(" + id + ")");
            _registry.StateChanged += id => _events.Add("StateChanged(" + id + ")");
        }

        private ClientEntity Get(uint id)
        {
            Assert.IsTrue(_registry.TryGet(id, out ClientEntity entity), "entity " + id + " present");
            return entity;
        }

        private static byte[] Position(uint id, short x, short y, short z)
        {
            var subMessage = new byte[EntityPositionUpdate.BatchSize];
            BatchSubMessageCodec.WriteEntityPositionUpdate(subMessage, new EntityPositionUpdate(new EntityID(id), x, y, z));
            return subMessage.AsSpan(BatchSubMessageFraming.SubMessageHeaderSize).ToArray();
        }

        private static byte[] Self(uint id, short x, short y, short z)
        {
            var body = new byte[SelfPositionUpdate.BodySize];
            BatchSubMessageCodec.WriteSelfPositionUpdateBody(body, new SelfPositionUpdate(new EntityID(id), x, y, z));
            return body;
        }

        private float FacingOf(uint id)
        {
            Assert.IsTrue(_source.TryGetRenderPose(id, out _, out float facing));
            return facing;
        }

        // ------------------------------------------------------------------ AC-1: EntityPositionUpdate

        [Test]
        public void test_clientEntityPositions_position_update_stores_metres_and_tick_and_ignores_older_or_equal_ticks()
        {
            // Act: tick base+10
            _registry.OnEntityPositionUpdate(_base + 10u, Position(P, 150, 0, -200));

            // Assert
            ClientEntity p = Get(P);
            Assert.That(Vector3.Distance(p.Position, new Vector3(1.5f, 0f, -2.0f)), Is.LessThan(EPSILON));
            Assert.That(p.PositionTick, Is.EqualTo(_base + 10u));

            // Act: an older tick, then the same tick again
            _registry.OnEntityPositionUpdate(_base + 9u, Position(P, 900, 0, 900));
            _registry.OnEntityPositionUpdate(_base + 10u, Position(P, 900, 0, 900));

            // Assert: unchanged
            Assert.That(Vector3.Distance(Get(P).Position, new Vector3(1.5f, 0f, -2.0f)), Is.LessThan(EPSILON));
            Assert.That(Get(P).PositionTick, Is.EqualTo(_base + 10u));
        }

        [Test]
        public void test_clientEntityPositions_snapshot_tick_update_is_ignored()
        {
            // Act: the snapshot's own tick is not newer
            _registry.OnEntityPositionUpdate(_base, Position(P, 900, 0, 900));

            // Assert
            Assert.That(Get(P).Position, Is.EqualTo(new Vector3(2f, 0f, 3f)));
        }

        [Test]
        public void test_clientEntityPositions_unknown_id_is_silent_and_positions_raise_no_events()
        {
            // Act
            _registry.OnEntityPositionUpdate(_base + 1u, Position(UNKNOWN, 1, 2, 3));
            _registry.OnEntityPositionUpdate(_base + 1u, Position(M, 300, 0, 300));
            _registry.OnSelfPositionUpdate(_base + 1u, Self(L, 100, 0, 100));

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.That(_registry.Count, Is.EqualTo(3));
            Assert.IsFalse(_registry.TryGet(UNKNOWN, out _));
            Assert.That(_events, Is.Empty, "per-tick positions raise no event");
        }

        [Test]
        public void test_clientEntityPositions_malformed_position_bodies_warn_once_per_type()
        {
            // Arrange
            var bad = new byte[3];
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientEntityRegistry\] dropping a malformed EntityPositionUpdate \(3 bytes\)"));
            LogAssert.Expect(LogType.Warning, new Regex(@"\[ClientEntityRegistry\] dropping a malformed SelfPositionUpdate \(3 bytes\)"));

            // Act
            for (int i = 0; i < 3; i++)
            {
                _registry.OnEntityPositionUpdate(_base + 1u, bad);
                _registry.OnSelfPositionUpdate(_base + 1u, bad);
            }

            // Assert
            LogAssert.NoUnexpectedReceived();
            Assert.That(Get(P).PositionTick, Is.EqualTo(_base));
        }

        // ------------------------------------------------------------------ AC-2: SelfPositionUpdate

        [Test]
        public void test_clientEntityPositions_self_update_moves_the_local_player_and_another_id_warns_once()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex(@"SelfPositionDirectionViolation: SelfPositionUpdate for entity 50, local entity is 42"));

            // Act
            _registry.OnSelfPositionUpdate(_base + 5u, Self(L, 250, 10, -50));
            for (int i = 0; i < 3; i++)
            {
                _registry.OnSelfPositionUpdate(_base + 6u + (uint)i, Self(P, 999, 0, 999));
            }

            // Assert
            LogAssert.NoUnexpectedReceived();
            ClientEntity local = Get(L);
            Assert.That(Vector3.Distance(local.Position, new Vector3(2.5f, 0.1f, -0.5f)), Is.LessThan(EPSILON));
            Assert.That(local.PositionTick, Is.EqualTo(_base + 5u));
            Assert.That(Get(P).Position, Is.EqualTo(new Vector3(2f, 0f, 3f)), "the violating update is not applied to P");
        }

        [Test]
        public void test_clientEntityPositions_self_direction_warning_rearms_after_zone_exit()
        {
            // Arrange
            LogAssert.Expect(LogType.Warning, new Regex("SelfPositionDirectionViolation"));
            _registry.OnSelfPositionUpdate(_base + 1u, Self(P, 0, 0, 0));
            _registry.OnZoneExit();

            // Act
            LogAssert.Expect(LogType.Warning, new Regex("SelfPositionDirectionViolation"));
            _registry.OnSelfPositionUpdate(_base + 2u, Self(P, 0, 0, 0));
            _registry.OnSelfPositionUpdate(_base + 3u, Self(P, 0, 0, 0));

            // Assert
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void test_clientEntityPositions_older_uu_packet_after_a_newer_self_update_is_ignored()
        {
            // Act: R-U self update at base+5, then a late U-U packet for the local player at base+4
            _registry.OnSelfPositionUpdate(_base + 5u, Self(L, 300, 0, 300));
            _registry.OnEntityPositionUpdate(_base + 4u, Position(L, -300, 0, -300));

            // Assert
            Assert.That(Get(L).Position, Is.EqualTo(new Vector3(3f, 0f, 3f)));
            Assert.That(Get(L).PositionTick, Is.EqualTo(_base + 5u));
        }

        // ------------------------------------------------------------------ AC-3: facing

        [Test]
        public void test_clientEntityPositions_remote_facing_follows_moves_clockwise_from_plus_z()
        {
            Assert.That(FacingOf(P), Is.EqualTo(90f).Within(EPSILON), "snapshot facing");

            // A vertical-only move has no XZ length: facing kept
            _registry.OnEntityPositionUpdate(_base + 1u, Position(P, 200, 50, 300));
            Assert.That(FacingOf(P), Is.EqualTo(90f).Within(EPSILON));

            // +1 m along +X → 90° (east)
            _registry.OnEntityPositionUpdate(_base + 2u, Position(P, 300, 50, 300));
            Assert.That(FacingOf(P), Is.EqualTo(90f).Within(EPSILON));

            // +1 m along +Z → 0°
            _registry.OnEntityPositionUpdate(_base + 3u, Position(P, 300, 50, 400));
            Assert.That(FacingOf(P), Is.EqualTo(0f).Within(EPSILON));

            // −1 m along X → 270° (atan2's −90° wrapped)
            _registry.OnEntityPositionUpdate(_base + 4u, Position(P, 200, 50, 400));
            Assert.That(FacingOf(P), Is.EqualTo(270f).Within(EPSILON));

            // −1 m along Z → 180°
            _registry.OnEntityPositionUpdate(_base + 5u, Position(P, 200, 50, 300));
            Assert.That(FacingOf(P), Is.EqualTo(180f).Within(EPSILON));
        }

        [Test]
        public void test_clientEntityPositions_mob_keeps_its_entry_facing_until_it_moves()
        {
            // Arrange: a mob announced facing 45°
            _registry.OnMobEnteredZone(_base + 1u, RegistrySessionKit.MobEntered(M + 1u, MOB_TYPE, Vector3.zero, 450, 60, 60));
            Assert.That(FacingOf(M + 1u), Is.EqualTo(45f).Within(EPSILON));

            // Act: moves along −Z
            _registry.OnEntityPositionUpdate(_base + 2u, Position(M + 1u, 0, 0, -100));

            // Assert
            Assert.That(FacingOf(M + 1u), Is.EqualTo(180f).Within(EPSILON));
        }

        [Test]
        public void test_clientEntityPositions_negative_wire_facing_is_wrapped_to_0_360()
        {
            // Arrange: the server encodes atan2 in (−1800, 1800] tenths
            byte[] snapshot = RegistrySessionKit.Snapshot(RegistrySessionKit.Player(P, 0, 0, 100, 100, false, "Remote", 1, facing: -900));
            _registry.OnSnapshotAssembled(snapshot, snapshot.Length);

            // Assert
            Assert.That(Get(P).FacingDegrees, Is.EqualTo(270f).Within(EPSILON));
        }

        // ------------------------------------------------------------------ AC-3b: local facing

        [Test]
        public void test_clientEntityPositions_local_facing_comes_from_the_local_facing_source_at_call_time()
        {
            // Arrange
            _localFacing.YawDeg = 135f;

            // Act: the local player moves along +Z (a remote entity would turn to 0°)
            _registry.OnSelfPositionUpdate(_base + 1u, Self(L, 0, 0, 500));

            // Assert
            Assert.That(FacingOf(L), Is.EqualTo(135f));
            Assert.That(Get(L).FacingDegrees, Is.EqualTo(45f).Within(EPSILON), "registry keeps the snapshot facing for L");

            // Act: input turns
            _localFacing.YawDeg = 45f;

            // Assert: read at call time
            Assert.That(FacingOf(L), Is.EqualTo(45f));
        }

        // ------------------------------------------------------------------ AC-4: position source

        [Test]
        public void test_clientEntityPositions_position_source_returns_the_stored_pose_and_false_for_unknown()
        {
            // Act
            _registry.OnEntityPositionUpdate(_base + 1u, Position(M, -100, 20, 150));
            bool found = _source.TryGetRenderPose(M, out Vector3 position, out float facing);
            bool unknown = _source.TryGetRenderPose(UNKNOWN, out Vector3 unknownPosition, out float unknownFacing);

            // Assert
            Assert.IsTrue(found);
            Assert.That(Vector3.Distance(position, Get(M).Position), Is.LessThan(EPSILON));
            Assert.That(facing, Is.EqualTo(Get(M).FacingDegrees));
            Assert.That(facing, Is.EqualTo(0f).Within(EPSILON), "moved +Z");
            Assert.IsFalse(unknown);
            Assert.That(unknownPosition, Is.EqualTo(Vector3.zero));
            Assert.That(unknownFacing, Is.EqualTo(0f));
        }

        [Test]
        public void test_clientEntityPositions_position_source_rejects_null_arguments()
        {
            Assert.Throws<ArgumentNullException>(() => new LastServerPositionSource(null, _localFacing));
            Assert.Throws<ArgumentNullException>(() => new LastServerPositionSource(_registry, null));
        }

        // ------------------------------------------------------------------ AC-5: FACING_MIN_MOVE_M from config

        [Test]
        public void test_clientEntityPositions_facing_threshold_comes_from_the_constructor_value()
        {
            // Arrange: 0.5 m
            Build(0.5f);

            // Act: 0.3 m along +Z (below), then a further 0.6 m along −X (above)
            _registry.OnEntityPositionUpdate(_base + 1u, Position(P, 200, 0, 330));
            float afterSmall = FacingOf(P);
            _registry.OnEntityPositionUpdate(_base + 2u, Position(P, 140, 0, 330));

            // Assert
            Assert.That(afterSmall, Is.EqualTo(90f).Within(EPSILON), "0.3 m is not more than 0.5 m");
            Assert.That(FacingOf(P), Is.EqualTo(270f).Within(EPSILON));
        }

        [Test]
        public void test_clientEntityPositions_config_default_and_clamp()
        {
            var config = ScriptableObject.CreateInstance<EntityDisplayConfig>();
            try
            {
                Assert.That(config.ResolveFacingMinMoveM(), Is.EqualTo(EntityDisplayConfig.DEFAULT_FACING_MIN_MOVE_M));
                Assert.That(EntityDisplayConfig.DEFAULT_FACING_MIN_MOVE_M, Is.EqualTo(0.01f));
                Assert.That(EntityDisplayConfig.ClampFacingMinMoveM(float.NaN), Is.EqualTo(EntityDisplayConfig.DEFAULT_FACING_MIN_MOVE_M));
                Assert.That(EntityDisplayConfig.ClampFacingMinMoveM(-1f), Is.EqualTo(EntityDisplayConfig.FACING_MIN_MOVE_M_MIN));
                Assert.That(EntityDisplayConfig.ClampFacingMinMoveM(5f), Is.EqualTo(EntityDisplayConfig.FACING_MIN_MOVE_M_MAX));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(config);
            }
        }

        // ------------------------------------------------------------------ AC-6: allocation

        [Test]
        public void test_clientEntityPositions_position_handlers_and_render_pose_allocate_nothing()
        {
            // Arrange: bodies prebuilt; ticks rise every call so every update is applied
            byte[] remoteA = Position(P, 100, 0, 100);
            byte[] remoteB = Position(P, 200, 0, 300);
            byte[] selfA = Self(L, 10, 0, 10);
            byte[] selfB = Self(L, 20, 0, 20);
            _events = null;
            uint tick = _base;
            float sink = 0f;
            void Round()
            {
                _registry.OnEntityPositionUpdate(++tick, remoteA);
                _registry.OnEntityPositionUpdate(++tick, remoteB);
                _registry.OnSelfPositionUpdate(++tick, selfA);
                _registry.OnSelfPositionUpdate(++tick, selfB);
                _source.TryGetRenderPose(P, out Vector3 position, out float facing);
                _source.TryGetRenderPose(L, out _, out float localFacing);
                sink += position.x + facing + localFacing;
            }

            Round();

            // Act / Assert
            Assert.That(() =>
            {
                for (int i = 0; i < ALLOCATION_ROUNDS; i++)
                {
                    Round();
                }
            }, Is.Not.AllocatingGCMemory());
            Assert.That(Get(P).PositionTick, Is.EqualTo(tick - 2u), "updates were applied");
            Assert.That(sink, Is.Not.NaN);
        }

        // ------------------------------------------------------------------ codec

        [Test]
        public void test_clientEntityPositions_position_body_codec_round_trips_and_rejects_a_short_body()
        {
            Assert.IsTrue(BatchSubMessageCodec.TryReadEntityPositionUpdateBody(Position(P, 150, -5, -200), out EntityPositionUpdate decoded));
            Assert.That(decoded, Is.EqualTo(new EntityPositionUpdate(new EntityID(P), 150, -5, -200)));
            Assert.IsFalse(BatchSubMessageCodec.TryReadEntityPositionUpdateBody(new byte[EntityPositionUpdate.BodySize - 1], out _));
        }
    }
}
