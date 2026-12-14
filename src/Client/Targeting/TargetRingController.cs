using System;
using IronGrind.Client.Entities;
using IronGrind.CombatUI;
using UnityEngine;

namespace IronGrind.Client.Targeting
{
    /// <summary>Finds the view that draws an entity (<see cref="EntityViewPool.TryGetView"/>).</summary>
    /// <param name="entityId">The entity.</param>
    /// <param name="view">Its view.</param>
    /// <returns>False when the entity is not drawn.</returns>
    public delegate bool EntityViewLookup(uint entityId, out EntityView view);

    /// <summary>
    /// Keeps a ring on the ground under the selected mob (quick spec <c>selection-ring-2026-12-14</c>). Shown under the same
    /// conditions as the target frame, and only while the mob is drawn. Call <see cref="Tick"/> from <c>LateUpdate</c>, after
    /// <see cref="EntityViewPool"/> (-50) has moved the views, so the ring does not trail the mob by a frame.
    /// </summary>
    /// <example>
    /// <code>
    /// var ring = new TargetRingController(targets, entities, death, pool.TryGetView, config);
    /// ring.Tick();   // once per frame, in LateUpdate
    /// </code>
    /// </example>
    public sealed class TargetRingController : IDisposable
    {
        private readonly ILocalTargetView _targets;
        private readonly IClientEntityRegistry _entities;
        private readonly ILocalDeathStateView _death;
        private readonly EntityViewLookup _views;
        private readonly TargetRingView _ring;
        private readonly float _margin;
        private readonly float _height;
        private EntityView _measuredView;
        private float _radius;

        /// <summary>Creates the controller. Without a ring material it logs an error and never shows a ring.</summary>
        /// <param name="targets">The local player's target.</param>
        /// <param name="entities">The client's entities (alive or dead).</param>
        /// <param name="death">The local death state; the ring is hidden while dead or respawning.</param>
        /// <param name="views">Finds the view of an entity.</param>
        /// <param name="config">The ring's material and sizes.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public TargetRingController(ILocalTargetView targets, IClientEntityRegistry entities, ILocalDeathStateView death,
            EntityViewLookup views, EntityDisplayConfig config)
        {
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _entities = entities ?? throw new ArgumentNullException(nameof(entities));
            _death = death ?? throw new ArgumentNullException(nameof(death));
            _views = views ?? throw new ArgumentNullException(nameof(views));
            if (config == null) throw new ArgumentNullException(nameof(config));

            _margin = config.ResolveTargetRingMarginM();
            _height = config.ResolveTargetRingHeightM();
            if (config.TargetRingMaterial == null)
            {
                Debug.LogError("[TargetRingController] EntityDisplayConfig has no target ring material; the ring is not shown.");
                return;
            }

            _ring = new TargetRingView(config.TargetRingMaterial, config.ResolveTargetRingThickness());
        }

        /// <summary>The ring; null when the config has no material (tests).</summary>
        internal TargetRingView Ring => _ring;

        /// <summary>Shows, moves or hides the ring for the current target. Allocates nothing in steady state.</summary>
        public void Tick()
        {
            if (_ring == null)
            {
                return;
            }

            uint id = _targets.HostileTargetId;
            if (id == 0u || _death.IsDeadOrRespawning || !_entities.TryGet(id, out ClientEntity entity) || entity.IsDead
                || !_views(id, out EntityView view) || view == null)
            {
                _ring.Hide();
                return;
            }

            // A view never changes its prefab, so its width is measured once per switch of view.
            if (!ReferenceEquals(view, _measuredView))
            {
                _measuredView = view;
                _radius = MeasureHalfWidth(view) + _margin;
            }

            _ring.Show(view.CachedTransform.position + Vector3.up * _height, _radius);
        }

        /// <summary>Destroys the ring.</summary>
        public void Dispose()
        {
            _measuredView = null;
            _ring?.Dispose();
        }

        /// <summary>
        /// Largest distance on X or Z from the view's ground point to a side of its renderers' boxes, in metres. Measured in the
        /// view's own directions, so the result does not depend on where the mob faces.
        /// </summary>
        /// <param name="view">The view.</param>
        /// <returns>Metres; 0 when the view draws nothing.</returns>
        internal static float MeasureHalfWidth(EntityView view)
        {
            Vector3 origin = view.CachedTransform.position;
            Quaternion toView = Quaternion.Inverse(view.CachedTransform.rotation);
            Renderer[] renderers = view.Renderers;
            float widest = 0f;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !renderer.enabled)
                {
                    continue;
                }

                Bounds bounds = renderer.localBounds;
                Vector3 extents = bounds.extents;
                Matrix4x4 toWorld = renderer.localToWorldMatrix;
                for (int corner = 0; corner < 8; corner++)
                {
                    var offset = new Vector3(
                        (corner & 1) == 0 ? -extents.x : extents.x,
                        (corner & 2) == 0 ? -extents.y : extents.y,
                        (corner & 4) == 0 ? -extents.z : extents.z);
                    Vector3 point = toView * (toWorld.MultiplyPoint3x4(bounds.center + offset) - origin);
                    widest = Mathf.Max(widest, Mathf.Max(Mathf.Abs(point.x), Mathf.Abs(point.z)));
                }
            }

            return widest;
        }
    }
}
