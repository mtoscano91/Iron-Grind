using System;
using System.Collections.Generic;
using IronGrind.Client.Entities;
using IronGrind.Client.Movement;
using IronGrind.Client.Targeting;
using IronGrind.CombatUI;
using IronGrind.MovementSystem;
using NUnit.Framework;
using UnityEngine;

namespace IronGrind.Tests.EditMode.Client
{
    /// <summary>Tap a mob to select it (quick spec <c>tap-to-target-2026-12-14</c>, AC-1 to AC-8).</summary>
    [TestFixture]
    internal sealed class MobTapSelector_Tests
    {
        private const uint MOB_A = 13u;
        private const uint MOB_B = 14u;
        private const uint PLAYER = 50u;
        private const float PIXELS_PER_DP = 2f;
        private const float HALF_MIN_PX = MobTapSelector.MIN_TOUCH_SIZE_DP * PIXELS_PER_DP * 0.5f;
        private static readonly Vector2 Left = new Vector2(400f, 500f);
        private static readonly Vector2 Right = new Vector2(1500f, 500f);
        private static readonly Rect Screen = new Rect(0f, 0f, 1920f, 1080f);

        private FakeWorld _world;
        private FakeHud _hud;
        private List<uint> _sent;
        private MobTapSelector _selector;
        private TouchZoneRouter _router;

        [SetUp]
        public void SetUp()
        {
            _world = new FakeWorld();
            _hud = new FakeHud();
            _sent = new List<uint>();
            _selector = new MobTapSelector(_world, _world, _world, _world, () => PIXELS_PER_DP, id =>
            {
                _sent.Add(id);
                _world.HostileTargetId = id;
            });
            _router = new TouchZoneRouter(MovementTuningValues.Defaults, _hud, null, _selector.TryTap);
        }

        private void Touch(int id, Vector2 position, TouchInputPhase phase = TouchInputPhase.Began)
        {
            _router.ProcessFrame(new[] { new TouchInput(id, phase, position) }, Screen);
        }

        // ---------------------------------------------------------------- AC-1, AC-2, AC-7, AC-8: touch routing

        [Test]
        public void test_mob_tap_on_either_half_selects_and_starts_no_joystick_or_camera_drag()
        {
            _world.Put(MOB_A, Left, 100f);
            _world.Put(MOB_B, Right, 100f);

            Touch(1, Left);
            Assert.IsFalse(_router.Joystick.IsActive);
            Touch(1, Left + new Vector2(90f, 0f), TouchInputPhase.Moved);
            Assert.IsFalse(_router.Joystick.IsActive, "the touch stays used up");
            Touch(2, Right);

            Assert.IsFalse(_router.CameraDragActive);
            CollectionAssert.AreEqual(new[] { MOB_A, MOB_B }, _sent);
        }

        [Test]
        public void test_mob_tap_beside_every_mob_moves_as_before_and_keeps_the_target()
        {
            _world.Put(MOB_A, Left, 100f);
            Touch(1, Left);

            Touch(2, Left + new Vector2(300f, 0f));
            Touch(3, Right);

            Assert.IsTrue(_router.Joystick.IsActive);
            Assert.IsTrue(_router.CameraDragActive);
            Assert.AreEqual(1, _sent.Count);
            Assert.AreEqual(MOB_A, _world.HostileTargetId);
        }

        [Test]
        public void test_mob_tap_second_finger_selects_while_the_first_keeps_the_joystick()
        {
            _world.Put(MOB_A, Right, 100f);
            Touch(1, Left);

            Touch(2, Right);

            Assert.IsTrue(_router.Joystick.IsActive);
            Assert.IsFalse(_router.CameraDragActive);
            CollectionAssert.AreEqual(new[] { MOB_A }, _sent);
        }

        [Test]
        public void test_mob_tap_on_a_hud_element_never_selects_the_mob_behind_it()
        {
            _world.Put(MOB_A, Left, 100f);
            _hud.Covered = true;

            Touch(1, Left);

            Assert.AreEqual(0, _sent.Count);
        }

        // ---------------------------------------------------------------- AC-3 to AC-5: which mob

        [TestCase(HALF_MIN_PX, 0f, true)]
        [TestCase(HALF_MIN_PX + 1f, 0f, false)]
        [TestCase(0f, -HALF_MIN_PX, true)]
        [TestCase(0f, -HALF_MIN_PX - 1f, false)]
        public void test_mob_tap_small_mob_has_a_44_dp_touch_area(float dx, float dy, bool hit)
        {
            _world.Put(MOB_A, Left, 10f);

            Assert.AreEqual(hit, _selector.TryTap(Left + new Vector2(dx, dy)));
        }

        [Test]
        public void test_mob_tap_large_mob_uses_its_own_size()
        {
            _world.Put(MOB_A, Left, 400f);

            Assert.IsTrue(_selector.TryTap(Left + new Vector2(199f, 0f)));
            Assert.IsFalse(_selector.TryTap(Left + new Vector2(201f, 0f)));
        }

        [Test]
        public void test_mob_tap_overlap_goes_to_the_closest_center_then_to_the_nearest_mob()
        {
            _world.Put(MOB_A, Left, 200f, depth: 5f);
            _world.Put(MOB_B, Left + new Vector2(60f, 0f), 200f, depth: 20f);

            _selector.TryTap(Left + new Vector2(40f, 0f));
            Assert.AreEqual(MOB_B, _world.HostileTargetId);

            _world.Put(MOB_B, Left, 200f, depth: 20f);
            _selector.TryTap(Left);
            Assert.AreEqual(MOB_A, _world.HostileTargetId, "same center: nearest to the camera");
        }

        [Test]
        public void test_mob_tap_current_target_uses_the_touch_but_sends_nothing()
        {
            _world.Put(MOB_A, Left, 100f);
            _world.HostileTargetId = MOB_A;

            Touch(1, Left);

            Assert.AreEqual(0, _sent.Count);
            Assert.IsFalse(_router.Joystick.IsActive);
        }

        // ---------------------------------------------------------------- AC-6: never selectable

        [Test]
        public void test_mob_tap_dead_mob_player_and_undrawn_mob_are_not_selectable()
        {
            _world.Put(MOB_A, Left, 100f, dead: true);
            _world.Put(PLAYER, Left, 100f, kind: ClientEntityKind.RemotePlayer);
            _world.Put(MOB_B, Left, 100f);
            _world.Rects.Remove(MOB_B);

            Assert.IsFalse(_selector.TryTap(Left));
            Assert.AreEqual(0, _sent.Count);
        }

        [Test]
        public void test_mob_tap_selects_nothing_while_the_local_player_is_dead()
        {
            _world.Put(MOB_A, Left, 100f);
            _world.IsDeadOrRespawning = true;

            Assert.IsFalse(_selector.TryTap(Left));
        }

        [Test]
        public void test_entity_screen_bounds_projects_in_front_and_refuses_behind_or_off_screen()
        {
            var go = new GameObject("MobTapCamera");
            try
            {
                Camera camera = go.AddComponent<Camera>();
                camera.orthographic = false;
                var size = Vector3.one;

                Assert.IsTrue(EntityViewScreenBounds.TryProject(camera, new Bounds(new Vector3(0f, 0f, 10f), size),
                    out Rect rect, out float depth));
                Assert.AreEqual(10f, depth, 0.001f);
                Assert.AreEqual(camera.pixelRect.center.x, rect.center.x, 1f);
                Assert.AreEqual(camera.pixelRect.center.y, rect.center.y, 1f);
                Assert.Greater(rect.width, 0f);
                Assert.IsFalse(EntityViewScreenBounds.TryProject(camera, new Bounds(new Vector3(0f, 0f, -10f), size), out _, out _));
                Assert.IsFalse(EntityViewScreenBounds.TryProject(camera, new Bounds(new Vector3(500f, 0f, 10f), size), out _, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ---------------------------------------------------------------- fakes

        private sealed class FakeHud : IUiHitTest
        {
            public bool Covered;

            public bool IsOnSkillButton(Vector2 screenPosition) => Covered;
        }

        private sealed class FakeWorld : IClientEntityRegistry, IEntityScreenBounds, ILocalTargetView, ILocalDeathStateView
        {
            public readonly Dictionary<uint, ClientEntity> All = new Dictionary<uint, ClientEntity>();
            public readonly Dictionary<uint, (Rect Rect, float Depth)> Rects = new Dictionary<uint, (Rect Rect, float Depth)>();

            public void Put(uint id, Vector2 center, float size, float depth = 10f, bool dead = false,
                ClientEntityKind kind = ClientEntityKind.Mob)
            {
                All[id] = new ClientEntity(id, kind, 1, Vector3.zero, 0f, 0u, 55, 55, dead, 0);
                Rects[id] = (new Rect(center.x - size * 0.5f, center.y - size * 0.5f, size, size), depth);
            }

            public bool TryGetScreenRect(uint entityId, out Rect rect, out float depth)
            {
                bool found = Rects.TryGetValue(entityId, out (Rect Rect, float Depth) entry);
                rect = entry.Rect;
                depth = entry.Depth;
                return found;
            }

            public uint HostileTargetId { get; set; }

            public uint FriendlyTargetId => 0u;

            public uint LocalPlayerEntityId => 1u;

            public bool IsDeadOrRespawning { get; set; }

            public event Action DeathStateChanged { add { } remove { } }

            public int Count => All.Count;

            public bool TryGet(uint entityId, out ClientEntity entity) => All.TryGetValue(entityId, out entity);

            public string GetName(uint entityId) => string.Empty;

            public void CopyIds(List<uint> into) => into.AddRange(All.Keys);

            public event Action<uint> Added { add { } remove { } }

            public event Action<uint> Removed { add { } remove { } }

            public event Action<uint> StateChanged { add { } remove { } }
        }
    }
}
