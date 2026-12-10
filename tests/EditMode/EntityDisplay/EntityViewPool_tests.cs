using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Client.Entities;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using Object = UnityEngine.Object;

namespace IronGrind.Tests.EditMode.EntityDisplay
{
    /// <summary>
    /// Entity Display Story 008: <see cref="EntityViewPool"/>, <see cref="EntityView"/>, <see cref="EntityVisualCatalog"/>
    /// and the prewarm values of <see cref="EntityDisplayConfig"/>. EditMode: the pool's <c>Update</c> / <c>LateUpdate</c>
    /// do not run, so tests call <c>PrewarmStep()</c> and <c>ApplyPoses()</c> directly.
    /// </summary>
    [TestFixture]
    internal sealed class EntityViewPool_Tests
    {
        private const uint LOCAL = 1u;
        private const uint REMOTE = 2u;
        private const uint MOB_A = 100u;
        private const uint MOB_B = 101u;
        private const ushort TYPE_MOB = 1;
        private const ushort TYPE_MOB_2 = 2;
        private const ushort TYPE_ELITE = 4;
        private const ushort TYPE_UNKNOWN = 77;
        private const int ALLOCATION_VIEWS = 50;
        private const int ALLOCATION_ROUNDS = 100;
        private const float EPSILON = 0.001f;

        private sealed class FakeRegistry : IClientEntityRegistry
        {
            private readonly Dictionary<uint, ClientEntity> _entities = new Dictionary<uint, ClientEntity>();

            public int Count => _entities.Count;
            public event Action<uint> Added;
            public event Action<uint> Removed;
            public event Action<uint> StateChanged;

            public bool TryGet(uint entityId, out ClientEntity entity) => _entities.TryGetValue(entityId, out entity);
            public string GetName(uint entityId) => null;

            public void CopyIds(List<uint> into)
            {
                foreach (uint id in _entities.Keys)
                {
                    into.Add(id);
                }
            }

            /// <summary>Stores without raising (state already present before Initialize).</summary>
            public void Put(ClientEntity entity) => _entities[entity.EntityId] = entity;

            public void Add(ClientEntity entity)
            {
                _entities[entity.EntityId] = entity;
                Added?.Invoke(entity.EntityId);
            }

            public void Change(ClientEntity entity)
            {
                _entities[entity.EntityId] = entity;
                StateChanged?.Invoke(entity.EntityId);
            }

            public void Remove(uint entityId)
            {
                _entities.Remove(entityId);
                Removed?.Invoke(entityId);
            }

            public void RaiseAll(uint entityId)
            {
                Added?.Invoke(entityId);
                StateChanged?.Invoke(entityId);
                Removed?.Invoke(entityId);
            }
        }

        private sealed class FakeSource : IEntityPositionSource
        {
            private readonly Dictionary<uint, (Vector3 Position, float Facing)> _poses = new Dictionary<uint, (Vector3, float)>();

            public void Set(uint entityId, Vector3 position, float facing) => _poses[entityId] = (position, facing);
            public void Clear(uint entityId) => _poses.Remove(entityId);

            public bool TryGetRenderPose(uint entityId, out Vector3 position, out float facingDegrees)
            {
                if (_poses.TryGetValue(entityId, out (Vector3 Position, float Facing) pose))
                {
                    position = pose.Position;
                    facingDegrees = pose.Facing;
                    return true;
                }

                position = default;
                facingDegrees = 0f;
                return false;
            }
        }

        private readonly List<Object> _created = new List<Object>();
        private FakeRegistry _registry;
        private FakeSource _source;
        private EntityVisualCatalog _catalog;
        private EntityDisplayConfig _config;
        private EntityViewPool _pool;
        private GameObject _localPrefab;
        private GameObject _remotePrefab;
        private GameObject _mobPrefab;
        private GameObject _mob2Prefab;
        private GameObject _elitePrefab;
        private GameObject _fallbackPrefab;
        private Material _localMat;
        private Material _remoteMat;
        private Material _mobMat;
        private Material _eliteMat;
        private Material _fallbackMat;
        private Material _deadMat;

        [SetUp]
        public void SetUp()
        {
            _registry = new FakeRegistry();
            _source = new FakeSource();
            _localMat = NewMaterial("local");
            _remoteMat = NewMaterial("remote");
            _mobMat = NewMaterial("mob");
            _eliteMat = NewMaterial("elite");
            _fallbackMat = NewMaterial("fallback");
            _deadMat = NewMaterial("dead");
            _localPrefab = NewPrefab("LocalPrefab");
            _remotePrefab = NewPrefab("RemotePrefab");
            _mobPrefab = NewPrefab("MobPrefab");
            _mob2Prefab = NewPrefab("Mob2Prefab");
            _elitePrefab = NewPrefab("ElitePrefab");
            _fallbackPrefab = NewPrefab("FallbackPrefab");

            _catalog = ScriptableObject.CreateInstance<EntityVisualCatalog>();
            _created.Add(_catalog);
            ConfigureCatalog(mobWeight: 1f, mob2Weight: 1f);

            _config = ScriptableObject.CreateInstance<EntityDisplayConfig>();
            _created.Add(_config);
            _config.SetPrewarm(0, 0, EntityDisplayConfig.DEFAULT_PREWARM_PER_FRAME);

            var poolObject = new GameObject("EntityViewPoolTest");
            _created.Add(poolObject);
            _pool = poolObject.AddComponent<EntityViewPool>();
        }

        [TearDown]
        public void TearDown()
        {
            _pool.Dispose();
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
        }

        // ---- AC-1 catalog ----

        [Test]
        public void test_catalog_tryGetMob_knownAndUnknownTypes()
        {
            Assert.That(_catalog.TryGetMob(TYPE_MOB, out EntityVisualEntry mob), Is.True);
            Assert.That(mob.Prefab, Is.SameAs(_mobPrefab));
            Assert.That(_catalog.TryGetMob(TYPE_ELITE, out EntityVisualEntry elite), Is.True);
            Assert.That(elite.Prefab, Is.SameAs(_elitePrefab));
            Assert.That(_catalog.TryGetMob(TYPE_UNKNOWN, out _), Is.False);
        }

        [Test]
        public void test_catalogEntry_negativeOrNaNWeight_readsZero()
        {
            Assert.That(new EntityVisualEntry(_mobPrefab, null, null, -2f).PrewarmWeight, Is.EqualTo(0f));
            Assert.That(new EntityVisualEntry(_mobPrefab, null, null, float.NaN).PrewarmWeight, Is.EqualTo(0f));
            Assert.That(new EntityVisualEntry(_mobPrefab, null, null, 2.5f).PrewarmWeight, Is.EqualTo(2.5f));
        }

        // ---- AC-2 rent / return / initialize / prewarm ----

        [Test]
        public void test_rentReturn_threeEntities_rightPrefabsAndReuse()
        {
            Init();
            _registry.Add(Local());
            _registry.Add(Remote());
            _registry.Add(Mob(MOB_A, TYPE_MOB));

            Assert.That(_pool.ActiveViewCount, Is.EqualTo(3));
            Assert.That(ViewOf(LOCAL).Prefab, Is.SameAs(_localPrefab));
            Assert.That(ViewOf(REMOTE).Prefab, Is.SameAs(_remotePrefab));
            EntityView mobView = ViewOf(MOB_A);
            Assert.That(mobView.Prefab, Is.SameAs(_mobPrefab));
            Assert.That(mobView.gameObject.activeInHierarchy, Is.True);
            Assert.That(mobView.transform.parent, Is.SameAs(_pool.Root.transform));

            _registry.Remove(MOB_A);
            Assert.That(mobView.gameObject.activeSelf, Is.False);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(1));
            Assert.That(_pool.TryGetView(MOB_A, out _), Is.False);
            Assert.That(_pool.ActiveViewCount, Is.EqualTo(2));

            _registry.Add(Mob(MOB_A, TYPE_MOB));
            Assert.That(ViewOf(MOB_A), Is.SameAs(mobView));
            Assert.That(mobView.gameObject.activeSelf, Is.True);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(0));
        }

        [Test]
        public void test_initialize_registryAlreadyHoldsTwo_twoActiveViews()
        {
            _registry.Put(Remote());
            _registry.Put(Mob(MOB_A, TYPE_MOB));

            Init();

            Assert.That(_pool.ActiveViewCount, Is.EqualTo(2));
            Assert.That(_pool.TryGetView(REMOTE, out _), Is.True);
            Assert.That(_pool.TryGetView(MOB_A, out _), Is.True);
        }

        [Test]
        public void test_initialize_twice_throws()
        {
            Init();
            Assert.Throws<InvalidOperationException>(Init);
        }

        [Test]
        public void test_initialize_nullArgument_throws()
        {
            Assert.Throws<ArgumentNullException>(() => _pool.Initialize(null, _source, _catalog, _config));
            Assert.Throws<ArgumentNullException>(() => _pool.Initialize(_registry, null, _catalog, _config));
            Assert.Throws<ArgumentNullException>(() => _pool.Initialize(_registry, _source, null, _config));
            Assert.Throws<ArgumentNullException>(() => _pool.Initialize(_registry, _source, _catalog, null));
        }

        [Test]
        public void test_prewarm_tenAtFourPerStep_threeStepsAllInactive()
        {
            ConfigureCatalog(mobWeight: 1f, mob2Weight: 0f);
            _config.SetPrewarm(0, 10, 4);
            Init();

            Assert.That(_pool.IsPrewarming, Is.True);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(0));
            Assert.That(_pool.PrewarmStep(), Is.True);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(4));
            Assert.That(_pool.PrewarmStep(), Is.True);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(8));
            Assert.That(_pool.PrewarmStep(), Is.False);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(10));
            Assert.That(_pool.IsPrewarming, Is.False);

            int activeChildren = 0;
            foreach (EntityView view in _pool.Root.GetComponentsInChildren<EntityView>(true))
            {
                if (view.gameObject.activeSelf)
                {
                    activeChildren++;
                }
            }

            Assert.That(activeChildren, Is.EqualTo(0));
        }

        [Test]
        public void test_prewarm_poolEmpty_addedGrowsByOne()
        {
            Init();
            Assert.That(_pool.IsPrewarming, Is.False);

            _registry.Add(Mob(MOB_A, TYPE_MOB));

            Assert.That(_pool.ActiveViewCount, Is.EqualTo(1));
            Assert.That(_pool.Root.GetComponentsInChildren<EntityView>(true).Length, Is.EqualTo(1));
        }

        [Test]
        public void test_prewarm_rentTakesPrewarmedView_noNewInstance()
        {
            ConfigureCatalog(mobWeight: 1f, mob2Weight: 0f);
            _config.SetPrewarm(0, 3, 10);
            Init();
            _pool.PrewarmStep();

            _registry.Add(Mob(MOB_A, TYPE_MOB));

            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(2));
            Assert.That(_pool.Root.GetComponentsInChildren<EntityView>(true).Length, Is.EqualTo(3));
        }

        [Test]
        public void test_prewarm_weightsTwoAndOne_sharesWithRemainderToHighest()
        {
            ConfigureCatalog(mobWeight: 2f, mob2Weight: 1f);
            _config.SetPrewarm(5, 10, EntityDisplayConfig.PREWARM_PER_FRAME_MAX);
            Init();

            while (_pool.PrewarmStep())
            {
            }

            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(7));
            Assert.That(_pool.FreeCount(_mob2Prefab), Is.EqualTo(3));
            Assert.That(_pool.FreeCount(_elitePrefab), Is.EqualTo(0));
            Assert.That(_pool.FreeCount(_remotePrefab), Is.EqualTo(5));
            Assert.That(_pool.FreeCount(_localPrefab), Is.EqualTo(0));
        }

        [Test]
        public void test_splitByWeight_equalWeights_evenSplit()
        {
            Assert.That(EntityViewPool.SplitByWeight(10, new[] { 1f, 1f, 0f }), Is.EqualTo(new[] { 5, 5, 0 }));
        }

        [Test]
        public void test_splitByWeight_twoAndOne_remainderToHighest()
        {
            Assert.That(EntityViewPool.SplitByWeight(10, new[] { 2f, 1f, 0f }), Is.EqualTo(new[] { 7, 3, 0 }));
            Assert.That(EntityViewPool.SplitByWeight(10, new[] { 1f, 2f }), Is.EqualTo(new[] { 3, 7 }));
        }

        [Test]
        public void test_splitByWeight_zeroTotalOrNoUsableWeight_allZero()
        {
            Assert.That(EntityViewPool.SplitByWeight(0, new[] { 1f, 1f }), Is.EqualTo(new[] { 0, 0 }));
            Assert.That(EntityViewPool.SplitByWeight(10, new[] { 0f, -1f, float.NaN, float.PositiveInfinity }),
                Is.EqualTo(new[] { 0, 0, 0, 0 }));
            Assert.That(EntityViewPool.SplitByWeight(10, Array.Empty<float>()), Is.Empty);
        }

        // ---- AC-2b config ----

        [Test]
        public void test_config_defaults_fiftyHundredFiftyTwenty()
        {
            EntityDisplayConfig fresh = ScriptableObject.CreateInstance<EntityDisplayConfig>();
            _created.Add(fresh);

            Assert.That(fresh.ResolvePlayerViewPrewarm(), Is.EqualTo(50));
            Assert.That(fresh.ResolveMobViewPrewarm(), Is.EqualTo(150));
            Assert.That(fresh.ResolvePrewarmPerFrame(), Is.EqualTo(20));
        }

        [Test]
        public void test_config_clamps_outOfRangeValues()
        {
            Assert.That(EntityDisplayConfig.ClampPlayerViewPrewarm(-1), Is.EqualTo(0));
            Assert.That(EntityDisplayConfig.ClampPlayerViewPrewarm(5000), Is.EqualTo(500));
            Assert.That(EntityDisplayConfig.ClampMobViewPrewarm(-1), Is.EqualTo(0));
            Assert.That(EntityDisplayConfig.ClampMobViewPrewarm(5000), Is.EqualTo(1000));
            Assert.That(EntityDisplayConfig.ClampPrewarmPerFrame(0), Is.EqualTo(1));
            Assert.That(EntityDisplayConfig.ClampPrewarmPerFrame(5000), Is.EqualTo(200));

            _config.SetPrewarm(-1, 5000, 0);
            Assert.That(_config.ResolvePlayerViewPrewarm(), Is.EqualTo(0));
            Assert.That(_config.ResolveMobViewPrewarm(), Is.EqualTo(1000));
            Assert.That(_config.ResolvePrewarmPerFrame(), Is.EqualTo(1));
        }

        // ---- AC-3 poses ----

        [Test]
        public void test_applyPoses_sourcePose_positionAndYRotation()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            _source.Set(MOB_A, new Vector3(1f, 0f, 2f), 90f);

            _pool.ApplyPoses();

            Transform t = ViewOf(MOB_A).transform;
            Assert.That(Vector3.Distance(t.position, new Vector3(1f, 0f, 2f)), Is.LessThan(EPSILON));
            Assert.That(t.eulerAngles.y, Is.EqualTo(90f).Within(EPSILON));
            Assert.That(Vector3.Distance(t.forward, Vector3.right), Is.LessThan(EPSILON),
                "facing 90 (clockwise from +Z) faces +X");
        }

        [Test]
        public void test_applyPoses_sourceFalse_viewUnchanged()
        {
            Init();
            _source.Set(MOB_A, new Vector3(3f, 0f, 4f), 180f);
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            _source.Clear(MOB_A);

            _pool.ApplyPoses();

            Transform t = ViewOf(MOB_A).transform;
            Assert.That(Vector3.Distance(t.position, new Vector3(3f, 0f, 4f)), Is.LessThan(EPSILON));
            Assert.That(t.eulerAngles.y, Is.EqualTo(180f).Within(EPSILON));
        }

        // ---- AC-3b state on rent ----

        [Test]
        public void test_rent_snapshotDeadMob_deadMaterialAtRent()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB, dead: true));

            AssertMaterial(ViewOf(MOB_A), _deadMat);
        }

        [Test]
        public void test_rent_reusedDeadView_aliveMaterialForLiveEntity()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            _registry.Change(Mob(MOB_A, TYPE_MOB, dead: true));
            EntityView view = ViewOf(MOB_A);
            AssertMaterial(view, _deadMat);
            _registry.Remove(MOB_A);

            _registry.Add(Mob(MOB_B, TYPE_MOB));

            Assert.That(ViewOf(MOB_B), Is.SameAs(view));
            AssertMaterial(view, _mobMat);
        }

        [Test]
        public void test_rent_poseAppliedBeforeAnyApplyPoses()
        {
            Init();
            _source.Set(MOB_A, new Vector3(5f, 1f, -2f), 45f);

            _registry.Add(Mob(MOB_A, TYPE_MOB));

            Transform t = ViewOf(MOB_A).transform;
            Assert.That(Vector3.Distance(t.position, new Vector3(5f, 1f, -2f)), Is.LessThan(EPSILON));
            Assert.That(t.eulerAngles.y, Is.EqualTo(45f).Within(EPSILON));
        }

        // ---- AC-4 dead / alive ----

        [Test]
        public void test_stateChanged_deadThenRespawn_swapsSharedMaterial()
        {
            Init();
            _registry.Add(Remote());
            EntityView view = ViewOf(REMOTE);
            AssertMaterial(view, _remoteMat);

            _registry.Change(Remote(dead: true));
            AssertMaterial(view, _deadMat);

            _registry.Change(Remote());
            AssertMaterial(view, _remoteMat);
        }

        [Test]
        public void test_stateChanged_hpOnly_keepsViewAndMaterial()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            EntityView view = ViewOf(MOB_A);

            _registry.Change(Mob(MOB_A, TYPE_MOB, hp: 1));

            Assert.That(ViewOf(MOB_A), Is.SameAs(view));
            AssertMaterial(view, _mobMat);
        }

        [Test]
        public void test_material_noEntryMaterials_prefabOwnMaterial()
        {
            Material own = NewMaterial("own");
            GameObject prefab = NewPrefab("OwnPrefab", own);
            _catalog.Configure(new EntityVisualEntry(_localPrefab, _localMat, _deadMat, 0f),
                new EntityVisualEntry(prefab, null, null, 1f), new EntityVisualEntry(_fallbackPrefab, _fallbackMat, _deadMat, 0f),
                null);
            Init();

            _registry.Add(Remote(dead: true));
            AssertMaterial(ViewOf(REMOTE), own);
        }

        // ---- AC-4b key change ----

        [Test]
        public void test_stateChanged_mobTypeOneToElite_reRentsElitePrefab()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            EntityView oldView = ViewOf(MOB_A);

            _registry.Change(Mob(MOB_A, TYPE_ELITE));

            EntityView newView = ViewOf(MOB_A);
            Assert.That(newView.Prefab, Is.SameAs(_elitePrefab));
            Assert.That(newView, Is.Not.SameAs(oldView));
            AssertMaterial(newView, _eliteMat);
            Assert.That(oldView.gameObject.activeSelf, Is.False);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(1));
        }

        [Test]
        public void test_stateChanged_remoteToLocalKind_reRentsLocalPrefab()
        {
            Init();
            _registry.Add(Remote());

            _registry.Change(new ClientEntity(REMOTE, ClientEntityKind.LocalPlayer, 0, Vector3.zero, 0f, 1, 10, 10, false, 1));

            Assert.That(ViewOf(REMOTE).Prefab, Is.SameAs(_localPrefab));
            Assert.That(_pool.FreeCount(_remotePrefab), Is.EqualTo(1));
        }

        // ---- AC-5 fallback ----

        [Test]
        public void test_unknownMobType_threeEntities_fallbackPrefabOneWarning()
        {
            Init();
            LogAssert.Expect(LogType.Warning, new Regex("no visual for mobTypeId " + TYPE_UNKNOWN));

            _registry.Add(Mob(MOB_A, TYPE_UNKNOWN));
            _registry.Add(Mob(MOB_B, TYPE_UNKNOWN));
            _registry.Add(Mob(102u, TYPE_UNKNOWN));

            LogAssert.NoUnexpectedReceived();
            Assert.That(ViewOf(MOB_A).Prefab, Is.SameAs(_fallbackPrefab));
            Assert.That(ViewOf(MOB_B).Prefab, Is.SameAs(_fallbackPrefab));
            Assert.That(ViewOf(102u).Prefab, Is.SameAs(_fallbackPrefab));
            AssertMaterial(ViewOf(MOB_A), _fallbackMat);
        }

        [Test]
        public void test_noFallbackPrefab_entityNotShown_oneError()
        {
            _catalog.Configure(null, null, null, null);
            Init();
            LogAssert.Expect(LogType.Warning, new Regex("no visual for mobTypeId " + TYPE_MOB));
            LogAssert.Expect(LogType.Error, new Regex("no fallback prefab"));

            _registry.Add(Mob(MOB_A, TYPE_MOB));
            _registry.Add(Remote());

            LogAssert.NoUnexpectedReceived();
            Assert.That(_pool.ActiveViewCount, Is.EqualTo(0));
        }

        // ---- AC-6 root destroyed ----

        [Test]
        public void test_rootDestroyed_nextApply_rebuildsRootAndViews()
        {
            Init();
            _registry.Add(Local());
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            _registry.Add(Mob(MOB_B, TYPE_MOB));
            _registry.Remove(MOB_B);
            GameObject oldRoot = _pool.Root;

            Object.DestroyImmediate(oldRoot);
            _pool.ApplyPoses();

            Assert.That(_pool.Root != null, Is.True);
            Assert.That(_pool.ActiveViewCount, Is.EqualTo(2));
            Assert.That(ViewOf(LOCAL) != null, Is.True);
            Assert.That(ViewOf(MOB_A).transform.parent, Is.SameAs(_pool.Root.transform));
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(0), "destroyed pooled views are dropped");
        }

        [Test]
        public void test_rootDestroyed_nextAdded_rebuildsBeforeRenting()
        {
            Init();
            _registry.Add(Local());
            Object.DestroyImmediate(_pool.Root);

            _registry.Add(Mob(MOB_A, TYPE_MOB));

            Assert.That(_pool.ActiveViewCount, Is.EqualTo(2));
            Assert.That(ViewOf(MOB_A) != null, Is.True);
        }

        // ---- AC-7 dispose ----

        [Test]
        public void test_dispose_destroysRootAndIgnoresLaterEvents()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            GameObject root = _pool.Root;

            _pool.Dispose();

            Assert.That(root == null, Is.True, "root destroyed");
            Assert.That(_pool.IsInitialized, Is.False);
            Assert.DoesNotThrow(() =>
            {
                _registry.Add(Mob(MOB_B, TYPE_MOB));
                _registry.RaiseAll(MOB_A);
                _pool.ApplyPoses();
                _pool.PrewarmStep();
            });
            Assert.That(_pool.ActiveViewCount, Is.EqualTo(0));
            Assert.That(_pool.Root == null, Is.True);
            Assert.Throws<ObjectDisposedException>(Init);
            Assert.DoesNotThrow(() => _pool.Dispose());
        }

        // ---- AC-8 allocation ----

        [Test]
        public void test_applyPoses_fiftyViewsHundredPasses_noAllocation()
        {
            Init();
            for (uint i = 0; i < ALLOCATION_VIEWS; i++)
            {
                uint id = 1000u + i;
                _registry.Add(Mob(id, TYPE_MOB));
                _source.Set(id, new Vector3(i, 0f, i), i);
            }

            _pool.ApplyPoses();

            Assert.That(() =>
            {
                for (int i = 0; i < ALLOCATION_ROUNDS; i++)
                {
                    _pool.ApplyPoses();
                }
            }, Is.Not.AllocatingGCMemory());
        }

        // ---- code-review additions ----

        [Test]
        public void test_sharedPrefab_returnThenOtherType_sameViewOtherMaterial()
        {
            Material mob2Mat = ConfigureSharedPrefabCatalog();
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            EntityView view = ViewOf(MOB_A);
            _registry.Remove(MOB_A);

            _registry.Add(Mob(MOB_B, TYPE_MOB_2));

            Assert.That(ViewOf(MOB_B), Is.SameAs(view));
            AssertMaterial(view, mob2Mat);
        }

        [Test]
        public void test_sharedPrefab_typeChangeWhileActive_reboundInPlace()
        {
            Material mob2Mat = ConfigureSharedPrefabCatalog();
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            EntityView view = ViewOf(MOB_A);

            _registry.Change(Mob(MOB_A, TYPE_MOB_2));

            Assert.That(ViewOf(MOB_A), Is.SameAs(view));
            AssertMaterial(view, mob2Mat);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(0), "not returned and re-rented");
        }

        [Test]
        public void test_return_resetsPose_reusedViewWithoutSourcePoseAtOrigin()
        {
            Init();
            _source.Set(MOB_A, new Vector3(9f, 0f, 9f), 135f);
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            EntityView view = ViewOf(MOB_A);
            _registry.Remove(MOB_A);

            _registry.Add(Mob(MOB_B, TYPE_MOB));

            Assert.That(ViewOf(MOB_B), Is.SameAs(view));
            Assert.That(view.transform.position, Is.EqualTo(Vector3.zero));
            Assert.That(view.transform.rotation, Is.EqualTo(Quaternion.identity));
        }

        [Test]
        public void test_rent_pooledViewDestroyed_skippedAndNewInstance()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            EntityView pooled = ViewOf(MOB_A);
            _registry.Remove(MOB_A);
            Object.DestroyImmediate(pooled.gameObject);

            _registry.Add(Mob(MOB_B, TYPE_MOB));

            EntityView view = ViewOf(MOB_B);
            Assert.That(view != null, Is.True);
            Assert.That(view.gameObject.activeSelf, Is.True);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(0));
        }

        [Test]
        public void test_activeViewDestroyed_applyRemoveTryGet_noThrow()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            Object.DestroyImmediate(ViewOf(MOB_A).gameObject);

            Assert.DoesNotThrow(() => _pool.ApplyPoses());
            Assert.That(_pool.TryGetView(MOB_A, out _), Is.False);
            Assert.DoesNotThrow(() => _registry.Remove(MOB_A));
            Assert.That(_pool.ActiveViewCount, Is.EqualTo(0));
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(0));
        }

        [Test]
        public void test_activeViewDestroyed_stateChanged_rentsNewView()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            Object.DestroyImmediate(ViewOf(MOB_A).gameObject);

            _registry.Change(Mob(MOB_A, TYPE_MOB, dead: true));

            EntityView view = ViewOf(MOB_A);
            Assert.That(view != null, Is.True);
            AssertMaterial(view, _deadMat);
        }

        [Test]
        public void test_rootDestroyed_prewarmReplanned()
        {
            ConfigureCatalog(mobWeight: 1f, mob2Weight: 0f);
            _config.SetPrewarm(0, 3, 10);
            Init();
            _pool.PrewarmStep();
            Assert.That(_pool.IsPrewarming, Is.False);

            Object.DestroyImmediate(_pool.Root);
            _pool.ApplyPoses();

            Assert.That(_pool.IsPrewarming, Is.True);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(0));
            _pool.PrewarmStep();
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(3));
        }

        [Test]
        public void test_rootDestroyed_prewarmStep_rebuildsRoot()
        {
            ConfigureCatalog(mobWeight: 1f, mob2Weight: 0f);
            _config.SetPrewarm(0, 4, 2);
            Init();
            _pool.PrewarmStep();

            Object.DestroyImmediate(_pool.Root);
            _pool.PrewarmStep();

            Assert.That(_pool.Root != null, Is.True);
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(2), "fresh plan, first step");
        }

        [Test]
        public void test_added_duplicateId_keepsSingleView()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));
            EntityView view = ViewOf(MOB_A);

            _registry.Add(Mob(MOB_A, TYPE_MOB));

            Assert.That(_pool.ActiveViewCount, Is.EqualTo(1));
            Assert.That(ViewOf(MOB_A), Is.SameAs(view));
        }

        [Test]
        public void test_stateChanged_entityWithoutView_rents()
        {
            Init();
            _registry.Put(Mob(MOB_A, TYPE_MOB));

            _registry.Change(Mob(MOB_A, TYPE_MOB));

            Assert.That(_pool.TryGetView(MOB_A, out _), Is.True);
        }

        [Test]
        public void test_removed_unknownId_noChange()
        {
            Init();
            _registry.Add(Mob(MOB_A, TYPE_MOB));

            Assert.DoesNotThrow(() => _registry.Remove(999u));

            Assert.That(_pool.ActiveViewCount, Is.EqualTo(1));
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(0));
        }

        [Test]
        public void test_prewarm_nullEntries_noThrow()
        {
            _catalog.Configure(null, new EntityVisualEntry(_remotePrefab, _remoteMat, _deadMat, 1f),
                new EntityVisualEntry(_fallbackPrefab, _fallbackMat, _deadMat, 0f),
                new[]
                {
                    null,
                    new MobVisualEntry(TYPE_MOB_2, null),
                    new MobVisualEntry(TYPE_MOB, new EntityVisualEntry(_mobPrefab, _mobMat, _deadMat, 1f)),
                });
            _config.SetPrewarm(2, 3, EntityDisplayConfig.PREWARM_PER_FRAME_MAX);

            Assert.DoesNotThrow(() =>
            {
                Init();
                _pool.PrewarmStep();
            });
            Assert.That(_pool.FreeCount(_remotePrefab), Is.EqualTo(2));
            Assert.That(_pool.FreeCount(_mobPrefab), Is.EqualTo(3));
        }

        [Test]
        public void test_splitByWeight_totalBelowCount_remainderToFirstOfEquals()
        {
            Assert.That(EntityViewPool.SplitByWeight(1, new[] { 1f, 1f }), Is.EqualTo(new[] { 1, 0 }));
        }

        // ---- helpers ----

        // Mob types 1 and 2 share _mobPrefab with different alive materials; returns type 2's material.
        private Material ConfigureSharedPrefabCatalog()
        {
            Material mob2Mat = NewMaterial("mob2");
            _catalog.Configure(
                new EntityVisualEntry(_localPrefab, _localMat, _deadMat, 0f),
                new EntityVisualEntry(_remotePrefab, _remoteMat, _deadMat, 1f),
                new EntityVisualEntry(_fallbackPrefab, _fallbackMat, _deadMat, 0f),
                new[]
                {
                    new MobVisualEntry(TYPE_MOB, new EntityVisualEntry(_mobPrefab, _mobMat, _deadMat, 1f)),
                    new MobVisualEntry(TYPE_MOB_2, new EntityVisualEntry(_mobPrefab, mob2Mat, _deadMat, 1f)),
                });
            return mob2Mat;
        }

        private void Init() => _pool.Initialize(_registry, _source, _catalog, _config);

        private void ConfigureCatalog(float mobWeight, float mob2Weight)
        {
            _catalog.Configure(
                new EntityVisualEntry(_localPrefab, _localMat, _deadMat, 0f),
                new EntityVisualEntry(_remotePrefab, _remoteMat, _deadMat, 1f),
                new EntityVisualEntry(_fallbackPrefab, _fallbackMat, _deadMat, 0f),
                new[]
                {
                    new MobVisualEntry(TYPE_MOB, new EntityVisualEntry(_mobPrefab, _mobMat, _deadMat, mobWeight)),
                    new MobVisualEntry(TYPE_MOB_2, new EntityVisualEntry(_mob2Prefab, _mobMat, _deadMat, mob2Weight)),
                    new MobVisualEntry(TYPE_ELITE, new EntityVisualEntry(_elitePrefab, _eliteMat, _deadMat, 0f)),
                });
        }

        private EntityView ViewOf(uint entityId)
        {
            Assert.That(_pool.TryGetView(entityId, out EntityView view), Is.True, "view for " + entityId);
            return view;
        }

        private static void AssertMaterial(EntityView view, Material expected)
        {
            Assert.That(view.Renderers.Length, Is.GreaterThan(0));
            foreach (Renderer renderer in view.Renderers)
            {
                Assert.That(renderer.sharedMaterial, Is.SameAs(expected));
            }
        }

        private Material NewMaterial(string name)
        {
            var material = new Material(Shader.Find("Hidden/InternalErrorShader")) { name = name };
            _created.Add(material);
            return material;
        }

        // Two renderers (root body + child) so "every renderer" is checked.
        private GameObject NewPrefab(string name, Material material = null)
        {
            var prefab = new GameObject(name);
            prefab.AddComponent<MeshFilter>();
            prefab.AddComponent<MeshRenderer>().sharedMaterial = material;
            var child = new GameObject("Child");
            child.transform.SetParent(prefab.transform, false);
            child.AddComponent<MeshFilter>();
            child.AddComponent<MeshRenderer>().sharedMaterial = material;
            _created.Add(prefab);
            return prefab;
        }

        private static ClientEntity Local()
            => new ClientEntity(LOCAL, ClientEntityKind.LocalPlayer, 0, Vector3.zero, 0f, 1, 100, 100, false, 1);

        private static ClientEntity Remote(bool dead = false)
            => new ClientEntity(REMOTE, ClientEntityKind.RemotePlayer, 0, Vector3.zero, 0f, 1, dead ? 0 : 100, 100, dead, 1);

        private static ClientEntity Mob(uint id, ushort type, bool dead = false, int hp = 50)
            => new ClientEntity(id, ClientEntityKind.Mob, type, Vector3.zero, 0f, 1, dead ? 0 : hp, 50, dead, 1);
    }
}
