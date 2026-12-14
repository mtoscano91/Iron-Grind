using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Client.Entities;
using IronGrind.Client.Targeting;
using IronGrind.CombatUI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace IronGrind.Tests.EditMode.CombatUI
{
    /// <summary>Ring under the selected mob (quick spec <c>selection-ring-2026-12-14</c>, AC-1 to AC-7).</summary>
    [TestFixture]
    internal sealed class TargetRing_Tests
    {
        private const uint MOB_A = 13u;
        private const uint MOB_B = 14u;
        private const float MARGIN = 0.25f;
        private const float THICKNESS = 0.2f;
        private const float HEIGHT = 0.05f;
        private const float CAPSULE_HALF_WIDTH = 0.5f;
        private const float TOLERANCE = 0.001f;
        private const string CONFIG_PATH = "Assets/data/EntityDisplay/EntityDisplayConfig.asset";
        private static readonly Vector3 POSITION_A = new Vector3(3f, 1f, -2f);
        private static readonly Vector3 POSITION_B = new Vector3(-4f, 0f, 6f);

        private readonly List<Object> _created = new List<Object>();
        private readonly Dictionary<uint, EntityView> _views = new Dictionary<uint, EntityView>();
        private FakeTargets _targets;
        private FakeEntities _entities;
        private FakeDeath _death;
        private EntityDisplayConfig _config;
        private Material _material;
        private TargetRingController _ring;

        [SetUp]
        public void SetUp()
        {
            _views.Clear();
            _targets = new FakeTargets();
            _entities = new FakeEntities();
            _death = new FakeDeath();
            _material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            _created.Add(_material);
            _config = ScriptableObject.CreateInstance<EntityDisplayConfig>();
            _created.Add(_config);
            _config.SetTargetRing(_material, MARGIN, THICKNESS, HEIGHT);
            _ring = NewController();
        }

        [TearDown]
        public void TearDown()
        {
            _ring.Dispose();
            foreach (Object created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
        }

        private TargetRingController NewController()
            => new TargetRingController(_targets, _entities, _death,
                (uint id, out EntityView view) => _views.TryGetValue(id, out view), _config);

        private EntityView PutMob(uint id, Vector3 position, float scale = 1f, bool dead = false)
        {
            PutState(id, dead);
            var root = new GameObject("Mob" + id);
            _created.Add(root);
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, scale, 0f);
            body.transform.localScale = Vector3.one * scale;
            root.transform.position = position;
            EntityView view = root.AddComponent<EntityView>();
            view.Setup(null);
            _views[id] = view;
            return view;
        }

        private void PutState(uint id, bool dead)
            => _entities.All[id] = new ClientEntity(id, ClientEntityKind.Mob, 1, Vector3.zero, 0f, 0u, dead ? 0 : 10, 10, dead, 0);

        private void Select(uint id)
        {
            _targets.HostileTargetId = id;
            _ring.Tick();
        }

        private Transform Ring => _ring.Ring.Instance.transform;

        // ---------------------------------------------------------------- AC-1, AC-2, AC-4

        [Test]
        public void test_target_ring_selected_mob_shows_under_it()
        {
            PutMob(MOB_A, POSITION_A);

            Select(MOB_A);

            Assert.IsTrue(_ring.Ring.IsVisible);
            Assert.That(Vector3.Distance(Ring.position, POSITION_A + Vector3.up * HEIGHT), Is.LessThan(TOLERANCE));
        }

        [Test]
        public void test_target_ring_moving_mob_is_followed_in_the_same_tick()
        {
            EntityView view = PutMob(MOB_A, POSITION_A);
            Select(MOB_A);

            view.transform.position = POSITION_B;
            _ring.Tick();

            Assert.That(Vector3.Distance(Ring.position, POSITION_B + Vector3.up * HEIGHT), Is.LessThan(TOLERANCE));
        }

        [Test]
        public void test_target_ring_switching_targets_moves_and_resizes_one_ring()
        {
            const float ELITE_SCALE = 1.4f;
            PutMob(MOB_A, POSITION_A);
            PutMob(MOB_B, POSITION_B, ELITE_SCALE);
            Select(MOB_A);
            GameObject first = _ring.Ring.Instance;
            Assert.AreEqual(CAPSULE_HALF_WIDTH + MARGIN, Ring.localScale.x, TOLERANCE);

            Select(MOB_B);

            Assert.AreSame(first, _ring.Ring.Instance);
            Assert.AreEqual(CAPSULE_HALF_WIDTH * ELITE_SCALE + MARGIN, Ring.localScale.x, TOLERANCE);
            Assert.That(Vector3.Distance(Ring.position, POSITION_B + Vector3.up * HEIGHT), Is.LessThan(TOLERANCE));
        }

        [TestCase(0f)]
        [TestCase(45f)]
        [TestCase(200f)]
        public void test_target_ring_size_does_not_depend_on_facing(float facing)
        {
            EntityView view = PutMob(MOB_A, POSITION_A);
            view.transform.rotation = Quaternion.Euler(0f, facing, 0f);

            Assert.AreEqual(CAPSULE_HALF_WIDTH, TargetRingController.MeasureHalfWidth(view), TOLERANCE);
        }

        // ---------------------------------------------------------------- AC-3

        [Test]
        public void test_target_ring_no_target_is_never_created()
        {
            PutMob(MOB_A, POSITION_A);

            Select(0u);

            Assert.IsFalse(_ring.Ring.IsVisible);
            Assert.IsTrue(_ring.Ring.Instance == null);
        }

        [Test]
        public void test_target_ring_deselect_hides()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);

            Select(0u);

            Assert.IsFalse(_ring.Ring.IsVisible);
        }

        [Test]
        public void test_target_ring_mob_dies_hides()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);

            PutState(MOB_A, dead: true);
            _ring.Tick();

            Assert.IsFalse(_ring.Ring.IsVisible);
        }

        [Test]
        public void test_target_ring_entity_unknown_hides()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);

            _entities.All.Clear();
            _ring.Tick();

            Assert.IsFalse(_ring.Ring.IsVisible);
        }

        [Test]
        public void test_target_ring_view_gone_hides_and_comes_back_with_a_new_view()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);

            _views.Clear();
            _ring.Tick();
            Assert.IsFalse(_ring.Ring.IsVisible);

            PutMob(MOB_A, POSITION_B);
            _ring.Tick();
            Assert.IsTrue(_ring.Ring.IsVisible);
        }

        [Test]
        public void test_target_ring_local_player_dead_hides_until_alive_again()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);

            _death.IsDeadOrRespawning = true;
            _ring.Tick();
            Assert.IsFalse(_ring.Ring.IsVisible);

            _death.IsDeadOrRespawning = false;
            _ring.Tick();
            Assert.IsTrue(_ring.Ring.IsVisible);
        }

        // ---------------------------------------------------------------- AC-5, AC-6

        [Test]
        public void test_target_ring_mesh_faces_up_and_has_the_configured_band()
        {
            Mesh mesh = TargetRingView.BuildMesh(THICKNESS);
            _created.Add(mesh);
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;

            Assert.AreEqual(TargetRingView.SEGMENTS * 6, triangles.Length);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = vertices[triangles[i]];
                Vector3 normal = Vector3.Cross(vertices[triangles[i + 1]] - a, vertices[triangles[i + 2]] - a);
                Assert.Greater(normal.y, 0f, "triangle " + i / 3);
            }

            for (int i = 0; i < vertices.Length; i++)
            {
                Assert.AreEqual(i % 2 == 0 ? 1f - THICKNESS : 1f, vertices[i].magnitude, TOLERANCE);
            }
        }

        [Test]
        public void test_target_ring_uses_the_shared_material_and_no_collider()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);

            Assert.AreSame(_material, _ring.Ring.Instance.GetComponent<MeshRenderer>().sharedMaterial);
            Assert.IsTrue(_ring.Ring.Instance.GetComponent<Collider>() == null);
            Assert.IsNull(Ring.parent);
        }

        [Test]
        public void test_target_ring_steady_tick_allocates_nothing()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);
            _ring.Tick();

            Assert.That(() => _ring.Tick(), Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void test_target_ring_destroyed_by_a_scene_unload_is_created_again()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);

            Object.DestroyImmediate(_ring.Ring.Instance);
            _ring.Tick();

            Assert.IsTrue(_ring.Ring.IsVisible);
        }

        [Test]
        public void test_target_ring_dispose_destroys_the_ring_and_is_idempotent()
        {
            PutMob(MOB_A, POSITION_A);
            Select(MOB_A);
            GameObject go = _ring.Ring.Instance;

            _ring.Dispose();
            _ring.Dispose();
            _ring.Tick();

            Assert.IsTrue(go == null);
            Assert.IsFalse(_ring.Ring.IsVisible);
        }

        // ---------------------------------------------------------------- AC-7

        [Test]
        public void test_target_ring_missing_material_logs_once_and_shows_nothing()
        {
            _ring.Dispose();
            _config.SetTargetRing(null, MARGIN, THICKNESS, HEIGHT);
            LogAssert.Expect(LogType.Error, new Regex("no target ring material"));
            _ring = NewController();
            PutMob(MOB_A, POSITION_A);

            Select(MOB_A);

            Assert.IsNull(_ring.Ring);
        }

        [Test]
        public void test_target_ring_config_values_are_clamped()
        {
            _config.SetTargetRing(_material, -1f, 0f, 9f);
            Assert.AreEqual(0f, _config.ResolveTargetRingMarginM());
            Assert.AreEqual(EntityDisplayConfig.TARGET_RING_THICKNESS_MIN, _config.ResolveTargetRingThickness());
            Assert.AreEqual(EntityDisplayConfig.TARGET_RING_HEIGHT_M_MAX, _config.ResolveTargetRingHeightM());

            _config.SetTargetRing(_material, float.NaN, float.NaN, float.NaN);
            Assert.AreEqual(EntityDisplayConfig.DEFAULT_TARGET_RING_MARGIN_M, _config.ResolveTargetRingMarginM());
            Assert.AreEqual(EntityDisplayConfig.DEFAULT_TARGET_RING_THICKNESS, _config.ResolveTargetRingThickness());
            Assert.AreEqual(EntityDisplayConfig.DEFAULT_TARGET_RING_HEIGHT_M, _config.ResolveTargetRingHeightM());
        }

        [Test]
        public void test_target_ring_project_config_has_an_unlit_blue_material()
        {
            var config = AssetDatabase.LoadAssetAtPath<EntityDisplayConfig>(CONFIG_PATH);

            Assert.IsNotNull(config);
            Assert.IsTrue(config.TargetRingMaterial != null);
            Assert.AreEqual("Universal Render Pipeline/Unlit", config.TargetRingMaterial.shader.name);
            Assert.AreEqual("4A9EE0", ColorUtility.ToHtmlStringRGB(config.TargetRingMaterial.GetColor("_BaseColor")));
        }

        // ---------------------------------------------------------------- fakes

        private sealed class FakeTargets : ILocalTargetView
        {
            public uint HostileTargetId { get; set; }

            public uint FriendlyTargetId => 0u;

            public uint LocalPlayerEntityId => 1u;
        }

        private sealed class FakeDeath : ILocalDeathStateView
        {
            public bool IsDeadOrRespawning { get; set; }

            public event Action DeathStateChanged { add { } remove { } }
        }

        private sealed class FakeEntities : IClientEntityRegistry
        {
            public readonly Dictionary<uint, ClientEntity> All = new Dictionary<uint, ClientEntity>();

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
