using System;
using IronGrind.Client.Entities;
using UnityEngine;

namespace IronGrind.Client.Targeting
{
    /// <summary>
    /// <see cref="IEntityScreenBounds"/> over the entity views: projects the bounds of a view's renderers with the camera. No
    /// colliders or physics are needed, and the area follows the drawn (interpolated) position. Allocates nothing.
    /// </summary>
    public sealed class EntityViewScreenBounds : IEntityScreenBounds
    {
        private readonly EntityViewPool _views;
        private readonly Camera _camera;

        /// <summary>Creates the adapter.</summary>
        /// <param name="views">The entity views.</param>
        /// <param name="camera">The camera that draws them.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public EntityViewScreenBounds(EntityViewPool views, Camera camera)
        {
            // Unity null checks on purpose: a destroyed object is as unusable as a missing one.
            _views = views != null ? views : throw new ArgumentNullException(nameof(views));
            _camera = camera != null ? camera : throw new ArgumentNullException(nameof(camera));
        }

        /// <inheritdoc/>
        public bool TryGetScreenRect(uint entityId, out Rect rect, out float depth)
        {
            rect = default;
            depth = 0f;
            if (_camera == null || _views == null || !_views.TryGetView(entityId, out EntityView view) || view == null)
            {
                return false;
            }

            Renderer[] renderers = view.Renderers;
            bool any = false;
            Bounds bounds = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null || !renderers[i].enabled)
                {
                    continue;
                }

                if (any)
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
                else
                {
                    bounds = renderers[i].bounds;
                    any = true;
                }
            }

            return any && TryProject(_camera, bounds, out rect, out depth);
        }

        /// <summary>Projects a box to the screen rectangle around its corners.</summary>
        /// <param name="camera">The camera.</param>
        /// <param name="bounds">The box, in world space.</param>
        /// <param name="rect">The rectangle in screen pixels, bottom-left origin.</param>
        /// <param name="depth">Distance of the box's center in front of the camera.</param>
        /// <returns>False when any corner is behind the camera, or the rectangle is entirely off the screen.</returns>
        internal static bool TryProject(Camera camera, Bounds bounds, out Rect rect, out float depth)
        {
            rect = default;
            depth = camera.WorldToScreenPoint(bounds.center).z;
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            Vector3 extents = bounds.extents;
            for (int corner = 0; corner < 8; corner++)
            {
                var offset = new Vector3(
                    (corner & 1) == 0 ? -extents.x : extents.x,
                    (corner & 2) == 0 ? -extents.y : extents.y,
                    (corner & 4) == 0 ? -extents.z : extents.z);
                Vector3 point = camera.WorldToScreenPoint(bounds.center + offset);
                if (point.z <= 0f)
                {
                    return false;
                }

                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return rect.Overlaps(camera.pixelRect);
        }
    }
}
