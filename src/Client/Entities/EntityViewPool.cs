using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace IronGrind.Client.Entities
{
    /// <summary>
    /// The entity view layer (ADR-017 Decisions 5, 6, 8; Entity Display Story 008): one pooled GameObject per registry
    /// entity, under one runtime root created here (never in a zone scene). Views are prewarmed inactive over frames
    /// (<see cref="EntityDisplayConfig"/> totals shared between catalog entries by prewarm weight), rented on
    /// <see cref="IClientEntityRegistry.Added"/> and returned on <see cref="IClientEntityRegistry.Removed"/>; the pool
    /// grows when a prefab's pool is empty. Poses come only from <see cref="IEntityPositionSource"/> and are applied in
    /// one <c>LateUpdate</c> pass with <c>Transform.SetPositionAndRotation</c> (facing, clockwise from +Z, is the Y
    /// rotation). Dead / alive swaps <c>Renderer.sharedMaterial</c> only. If a scene unload destroys the root, the pool
    /// rebuilds it from the registry, which outlives it.
    /// </summary>
    /// <remarks>
    /// Free views are pooled per prefab, so mob types that share a prefab share views; a view takes its materials from
    /// the entry it is bound to. Order: after <c>ClientCompositionRoot</c> (-100, drains messages in <c>Update</c>),
    /// before <c>MovementCameraFollow</c> (+50). Dead entities are not tappable as targets (decided at story 008
    /// readiness): that rule belongs to the tap-to-target owner; this pool adds no colliders or tap handling.
    /// </remarks>
    /// <example>
    /// <code>
    /// var pool = new GameObject("EntityViewPool").AddComponent&lt;EntityViewPool&gt;();
    /// pool.Initialize(registry, new LastServerPositionSource(registry, localFacing), catalog, config);
    /// if (pool.TryGetView(localPlayerId, out EntityView view)) { /* camera follows view.transform */ }
    /// </code>
    /// </example>
    [DefaultExecutionOrder(-50)]
    public sealed class EntityViewPool : MonoBehaviour, IDisposable
    {
        private const string LOG_PREFIX = "[EntityViewPool] ";
        private const string ROOT_NAME = "EntityViews";
        private const string HOLDER_NAME = "Instantiating";

        private struct PrewarmTarget
        {
            public GameObject Prefab;
            public int Remaining;
        }

        private readonly Dictionary<uint, EntityView> _active = new Dictionary<uint, EntityView>();
        private readonly Dictionary<GameObject, Stack<EntityView>> _free = new Dictionary<GameObject, Stack<EntityView>>();
        private readonly List<PrewarmTarget> _prewarm = new List<PrewarmTarget>();
        private readonly HashSet<ushort> _warnedMobTypes = new HashSet<ushort>();
        private readonly List<uint> _idScratch = new List<uint>();

        private IClientEntityRegistry _registry;
        private IEntityPositionSource _source;
        private EntityVisualCatalog _catalog;
        private EntityDisplayConfig _config;
        private GameObject _root;
        private Transform _rootTransform;
        private Transform _holder;
        private int _prewarmIndex;
        private bool _warnedNoVisual;
        private bool _initialized;
        private bool _disposed;

        /// <summary>True between <see cref="Initialize"/> and <see cref="Dispose"/>.</summary>
        public bool IsInitialized => _initialized && !_disposed;

        /// <summary>Number of views currently showing an entity.</summary>
        public int ActiveViewCount => _active.Count;

        /// <summary>True while prewarm work remains.</summary>
        internal bool IsPrewarming => _prewarmIndex < _prewarm.Count;

        /// <summary>The runtime root (tests).</summary>
        internal GameObject Root => _root;

        /// <summary>
        /// Wires the pool: creates the runtime root, subscribes to the registry, plans the prewarm and rents a view for every
        /// entity already in the registry. Call once.
        /// </summary>
        /// <param name="registry">The client entity registry.</param>
        /// <param name="source">The render pose source.</param>
        /// <param name="catalog">The visual catalog.</param>
        /// <param name="config">The tuning asset (prewarm counts).</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        /// <exception cref="InvalidOperationException">Already initialized.</exception>
        /// <exception cref="ObjectDisposedException">The pool was disposed.</exception>
        public void Initialize(IClientEntityRegistry registry, IEntityPositionSource source, EntityVisualCatalog catalog,
            EntityDisplayConfig config)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (_disposed) throw new ObjectDisposedException(nameof(EntityViewPool));
            if (_initialized) throw new InvalidOperationException(LOG_PREFIX + "already initialized");

            _registry = registry;
            _source = source;
            _catalog = catalog;
            _config = config;
            _initialized = true;

            CreateRoot();
            _registry.Added += OnAdded;
            _registry.Removed += OnRemoved;
            _registry.StateChanged += OnStateChanged;
            BuildPrewarmPlan();
            RentAllFromRegistry();
        }

        /// <summary>The view showing an entity (the camera follows the local player's, story 009).</summary>
        /// <param name="entityId">The entity id.</param>
        /// <param name="view">The view, when one is active.</param>
        /// <returns>True when the entity has a live view.</returns>
        public bool TryGetView(uint entityId, out EntityView view)
        {
            if (_active.TryGetValue(entityId, out view) && view != null)
            {
                return true;
            }

            view = null;
            return false;
        }

        /// <summary>Unsubscribes from the registry and destroys the root with every view. Idempotent.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_initialized)
            {
                _registry.Added -= OnAdded;
                _registry.Removed -= OnRemoved;
                _registry.StateChanged -= OnStateChanged;
            }

            DestroyObject(_root);
            _root = null;
            _rootTransform = null;
            _holder = null;
            _active.Clear();
            _free.Clear();
            _prewarm.Clear();
            _prewarmIndex = 0;
        }

        /// <summary>
        /// One prewarm step (called from <c>Update</c> while prewarming): instantiates up to
        /// <see cref="EntityDisplayConfig.ResolvePrewarmPerFrame"/> inactive views.
        /// </summary>
        /// <returns>True while prewarm work remains.</returns>
        internal bool PrewarmStep()
        {
            if (!IsInitialized)
            {
                return false;
            }

            EnsureRoot();
            int budget = _config.ResolvePrewarmPerFrame();
            while (budget > 0 && _prewarmIndex < _prewarm.Count)
            {
                PrewarmTarget target = _prewarm[_prewarmIndex];
                if (target.Remaining <= 0)
                {
                    _prewarmIndex++;
                    continue;
                }

                GetFree(target.Prefab).Push(CreateView(target.Prefab));
                target.Remaining--;
                _prewarm[_prewarmIndex] = target;
                budget--;
            }

            while (_prewarmIndex < _prewarm.Count && _prewarm[_prewarmIndex].Remaining <= 0)
            {
                _prewarmIndex++;
            }

            return IsPrewarming;
        }

        /// <summary>
        /// Applies every active view's render pose (called from <c>LateUpdate</c>). A false pose leaves the view in place.
        /// Rebuilds first when the root was destroyed. No allocation in steady state.
        /// </summary>
        internal void ApplyPoses()
        {
            if (!IsInitialized)
            {
                return;
            }

            EnsureRoot();
            foreach (KeyValuePair<uint, EntityView> pair in _active)
            {
                EntityView view = pair.Value;
                if (view != null)
                {
                    ApplyPose(view);
                }
            }
        }

        /// <summary>Number of pooled (free) views of a prefab (tests).</summary>
        /// <param name="prefab">The prefab.</param>
        /// <returns>The free count.</returns>
        internal int FreeCount(GameObject prefab) => prefab != null && _free.TryGetValue(prefab, out Stack<EntityView> stack) ? stack.Count : 0;

        /// <summary>
        /// Shares <paramref name="total"/> between weights: each gets ⌊total × w / Σw⌋, the remainder goes to the highest
        /// weight (the first of equals). Weights that are not finite and positive get 0; all zero → all 0.
        /// </summary>
        /// <param name="total">The total to share (≤ 0 → all 0).</param>
        /// <param name="weights">The weights.</param>
        /// <returns>One count per weight.</returns>
        internal static int[] SplitByWeight(int total, IReadOnlyList<float> weights)
        {
            var result = new int[weights.Count];
            double sum = 0;
            for (int i = 0; i < weights.Count; i++)
            {
                if (IsUsableWeight(weights[i]))
                {
                    sum += weights[i];
                }
            }

            if (total <= 0 || sum <= 0)
            {
                return result;
            }

            int assigned = 0;
            int best = -1;
            float bestWeight = 0f;
            for (int i = 0; i < weights.Count; i++)
            {
                float w = weights[i];
                if (!IsUsableWeight(w))
                {
                    continue;
                }

                result[i] = (int)Math.Floor(total * (double)w / sum);
                assigned += result[i];
                if (w > bestWeight)
                {
                    bestWeight = w;
                    best = i;
                }
            }

            result[best] += total - assigned;
            return result;
        }

        private static bool IsUsableWeight(float w) => w > 0f && !float.IsInfinity(w);

        private void Update()
        {
            if (IsInitialized && IsPrewarming)
            {
                PrewarmStep();
            }
        }

        private void LateUpdate() => ApplyPoses();

        private void OnDestroy() => Dispose();

        private void OnAdded(uint entityId)
        {
            if (!IsInitialized)
            {
                return;
            }

            EnsureRoot();
            Rent(entityId);
        }

        private void OnRemoved(uint entityId)
        {
            if (!IsInitialized)
            {
                return;
            }

            EnsureRoot();
            Return(entityId);
        }

        private void OnStateChanged(uint entityId)
        {
            if (!IsInitialized)
            {
                return;
            }

            EnsureRoot();
            if (!_active.TryGetValue(entityId, out EntityView view) || view == null)
            {
                _active.Remove(entityId);
                Rent(entityId);
                return;
            }

            if (!_registry.TryGet(entityId, out ClientEntity entity))
            {
                return;
            }

            EntityVisualEntry entry = Resolve(in entity);
            if (entry == null || entry.Prefab != view.Prefab)
            {
                Return(entityId);
                Rent(entityId);
                return;
            }

            if (!ReferenceEquals(entry, view.Entry))
            {
                view.Bind(entityId, entry);
            }

            view.ShowDead(entity.IsDead);
        }

        private void Rent(uint entityId)
        {
            if (_active.ContainsKey(entityId) || !_registry.TryGet(entityId, out ClientEntity entity))
            {
                return;
            }

            EntityVisualEntry entry = Resolve(in entity);
            if (entry == null)
            {
                return;
            }

            EntityView view = TakeFree(entry.Prefab);
            if (view == null)
            {
                view = CreateView(entry.Prefab);
            }

            view.Bind(entityId, entry);
            view.ShowDead(entity.IsDead);
            ApplyPose(view);
            view.gameObject.SetActive(true);
            _active.Add(entityId, view);
        }

        private void Return(uint entityId)
        {
            if (!_active.TryGetValue(entityId, out EntityView view))
            {
                return;
            }

            _active.Remove(entityId);
            if (view == null)
            {
                return;
            }

            view.gameObject.SetActive(false);
            view.Unbind();
            // Reset so a reused view never shows the previous entity's pose when the source has none for the new one.
            view.CachedTransform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            GetFree(view.Prefab).Push(view);
        }

        private void ApplyPose(EntityView view)
        {
            if (_source.TryGetRenderPose(view.EntityId, out Vector3 position, out float facingDegrees))
            {
                view.CachedTransform.SetPositionAndRotation(position, Quaternion.Euler(0f, facingDegrees, 0f));
            }
        }

        private EntityVisualEntry Resolve(in ClientEntity entity)
        {
            EntityVisualEntry entry = null;
            switch (entity.Kind)
            {
                case ClientEntityKind.LocalPlayer:
                    entry = _catalog.LocalPlayer;
                    break;
                case ClientEntityKind.RemotePlayer:
                    entry = _catalog.RemotePlayer;
                    break;
                case ClientEntityKind.Mob:
                    if (!_catalog.TryGetMob(entity.MobTypeId, out entry) && _warnedMobTypes.Add(entity.MobTypeId))
                    {
                        Debug.LogWarning(LOG_PREFIX + "no visual for mobTypeId " + entity.MobTypeId
                            + "; using the fallback prefab (logged once per type)");
                    }

                    break;
            }

            if (entry == null || entry.Prefab == null)
            {
                entry = _catalog.Fallback;
            }

            if (entry == null || entry.Prefab == null)
            {
                if (!_warnedNoVisual)
                {
                    _warnedNoVisual = true;
                    Debug.LogError(LOG_PREFIX + "the catalog has no fallback prefab; entities without a visual are not shown (logged once)");
                }

                return null;
            }

            return entry;
        }

        private EntityView TakeFree(GameObject prefab)
        {
            if (!_free.TryGetValue(prefab, out Stack<EntityView> stack))
            {
                return null;
            }

            while (stack.Count > 0)
            {
                EntityView view = stack.Pop();
                if (view != null)
                {
                    return view;
                }
            }

            return null;
        }

        private Stack<EntityView> GetFree(GameObject prefab)
        {
            if (!_free.TryGetValue(prefab, out Stack<EntityView> stack))
            {
                stack = new Stack<EntityView>();
                _free.Add(prefab, stack);
            }

            return stack;
        }

        // Instantiated under an inactive holder so the instance never activates, then moved under the root inactive.
        private EntityView CreateView(GameObject prefab)
        {
            GameObject instance = Instantiate(prefab, _holder, false);
            instance.SetActive(false);
            instance.transform.SetParent(_rootTransform, false);
            EntityView view = instance.GetComponent<EntityView>();
            if (view == null)
            {
                view = instance.AddComponent<EntityView>();
            }

            view.Setup(prefab);
            return view;
        }

        private void CreateRoot()
        {
            _root = new GameObject(ROOT_NAME);
            _rootTransform = _root.transform;
            var holder = new GameObject(HOLDER_NAME);
            holder.SetActive(false);
            _holder = holder.transform;
            _holder.SetParent(_rootTransform, false);
        }

        // A destroyed root (scene unload) took every view with it: drop them, rebuild, re-plan the prewarm, re-rent.
        private void EnsureRoot()
        {
            if (_root != null)
            {
                return;
            }

            _active.Clear();
            _free.Clear();
            CreateRoot();
            BuildPrewarmPlan();
            RentAllFromRegistry();
        }

        private void RentAllFromRegistry()
        {
            _idScratch.Clear();
            _registry.CopyIds(_idScratch);
            for (int i = 0; i < _idScratch.Count; i++)
            {
                Rent(_idScratch[i]);
            }
        }

        private void BuildPrewarmPlan()
        {
            _prewarm.Clear();
            _prewarmIndex = 0;
            var players = new List<EntityVisualEntry> { _catalog.LocalPlayer, _catalog.RemotePlayer };
            AddPrewarmShare(_config.ResolvePlayerViewPrewarm(), players);

            var mobs = new List<EntityVisualEntry>();
            IReadOnlyList<MobVisualEntry> mobEntries = _catalog.Mobs;
            for (int i = 0; i < mobEntries.Count; i++)
            {
                mobs.Add(mobEntries[i]?.Visual);
            }

            AddPrewarmShare(_config.ResolveMobViewPrewarm(), mobs);
        }

        private void AddPrewarmShare(int total, List<EntityVisualEntry> entries)
        {
            var weights = new float[entries.Count];
            for (int i = 0; i < entries.Count; i++)
            {
                EntityVisualEntry entry = entries[i];
                weights[i] = entry != null && entry.Prefab != null ? entry.PrewarmWeight : 0f;
            }

            int[] counts = SplitByWeight(total, weights);
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] > 0)
                {
                    _prewarm.Add(new PrewarmTarget { Prefab = entries[i].Prefab, Remaining = counts[i] });
                }
            }
        }

        private static void DestroyObject(Object target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(target);
            }
            else
            {
                DestroyImmediate(target);
            }
        }
    }
}
