using System;
using System.Collections.Generic;
using IronGrind.Client.Entities;
using IronGrind.CombatUI;
using UnityEngine;

namespace IronGrind.Client.Targeting
{
    /// <summary>Where an entity is drawn on the screen.</summary>
    public interface IEntityScreenBounds
    {
        /// <summary>Reads an entity's rectangle on the screen.</summary>
        /// <param name="entityId">The entity.</param>
        /// <param name="rect">Its rectangle in screen pixels, bottom-left origin.</param>
        /// <param name="depth">Its distance in front of the camera.</param>
        /// <returns>False when it is not drawn or not in front of the camera.</returns>
        bool TryGetScreenRect(uint entityId, out Rect rect, out float depth);
    }

    /// <summary>
    /// Selects the living mob under a touch (quick spec <c>tap-to-target-2026-12-14</c>). The touch router asks it for every new
    /// touch that is not on the HUD; a touch that hits a mob starts neither the joystick nor the camera drag.
    /// </summary>
    /// <example>
    /// <code>
    /// var selector = new MobTapSelector(entities, screenBounds, targets, death, () => pixelsPerDp, sender.SendSetTarget);
    /// movement.SetWorldTap(selector.TryTap);
    /// </code>
    /// </example>
    public sealed class MobTapSelector
    {
        /// <summary>Smallest touch area of a mob, in dp on each side.</summary>
        public const float MIN_TOUCH_SIZE_DP = 44f;

        private readonly IClientEntityRegistry _entities;
        private readonly IEntityScreenBounds _bounds;
        private readonly ILocalTargetView _targets;
        private readonly ILocalDeathStateView _death;
        private readonly Func<float> _pixelsPerDp;
        private readonly Action<uint> _select;
        private readonly List<uint> _ids = new List<uint>();

        /// <summary>Creates the selector.</summary>
        /// <param name="entities">The client's entities.</param>
        /// <param name="bounds">Where they are on the screen.</param>
        /// <param name="targets">The current target; touching it again sends nothing.</param>
        /// <param name="death">The local death state; nothing is selected while dead or respawning.</param>
        /// <param name="pixelsPerDp">Screen pixels per dp.</param>
        /// <param name="select">Selects a mob.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public MobTapSelector(IClientEntityRegistry entities, IEntityScreenBounds bounds, ILocalTargetView targets,
            ILocalDeathStateView death, Func<float> pixelsPerDp, Action<uint> select)
        {
            _entities = entities ?? throw new ArgumentNullException(nameof(entities));
            _bounds = bounds ?? throw new ArgumentNullException(nameof(bounds));
            _targets = targets ?? throw new ArgumentNullException(nameof(targets));
            _death = death ?? throw new ArgumentNullException(nameof(death));
            _pixelsPerDp = pixelsPerDp ?? throw new ArgumentNullException(nameof(pixelsPerDp));
            _select = select ?? throw new ArgumentNullException(nameof(select));
        }

        /// <summary>Selects the mob under the touch, if any.</summary>
        /// <param name="screenPosition">Where the touch began, in screen pixels, bottom-left origin.</param>
        /// <returns>True when the touch hit a living mob, also when it is already the target; the touch is then used up.</returns>
        public bool TryTap(Vector2 screenPosition)
        {
            if (_death.IsDeadOrRespawning || !TryFind(screenPosition, out uint mob))
            {
                return false;
            }

            if (mob != _targets.HostileTargetId)
            {
                _select(mob);
            }

            return true;
        }

        private bool TryFind(Vector2 position, out uint mob)
        {
            float minSize = MIN_TOUCH_SIZE_DP * _pixelsPerDp();
            mob = 0u;
            float bestDistance = float.MaxValue;
            float bestDepth = float.MaxValue;
            _ids.Clear();
            _entities.CopyIds(_ids);
            for (int i = 0; i < _ids.Count; i++)
            {
                if (!_entities.TryGet(_ids[i], out ClientEntity entity) || entity.Kind != ClientEntityKind.Mob || entity.IsDead
                    || !_bounds.TryGetScreenRect(_ids[i], out Rect rect, out float depth)
                    || !IsInTouchArea(position, rect, minSize))
                {
                    continue;
                }

                float distance = (position - rect.center).sqrMagnitude;
                if (distance < bestDistance || (distance == bestDistance && depth < bestDepth))
                {
                    mob = _ids[i];
                    bestDistance = distance;
                    bestDepth = depth;
                }
            }

            return mob != 0u;
        }

        private static bool IsInTouchArea(Vector2 position, Rect rect, float minSize)
        {
            Vector2 offset = position - rect.center;
            return Mathf.Abs(offset.x) <= Mathf.Max(rect.width, minSize) * 0.5f
                && Mathf.Abs(offset.y) <= Mathf.Max(rect.height, minSize) * 0.5f;
        }
    }
}
