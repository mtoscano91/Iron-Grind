using System;
using UnityEngine;

namespace IronGrind.Client.Entities
{
    /// <summary>
    /// MVP render-pose source (ADR-017 Decision 4; Entity Display Story 006, TR-ent-007): the registry's last server position
    /// (a snap, no interpolation). Remote players and mobs face the registry's facing; the local player faces
    /// <see cref="ILocalFacingSource.YawDeg"/>, read on each call. Allocates nothing.
    /// </summary>
    /// <example>
    /// <code>
    /// IEntityPositionSource poses = new LastServerPositionSource(registry, localFacing);
    /// if (poses.TryGetRenderPose(id, out Vector3 position, out float facing)) { /* apply to the view */ }
    /// </code>
    /// </example>
    public sealed class LastServerPositionSource : IEntityPositionSource
    {
        private readonly IClientEntityRegistry _registry;
        private readonly ILocalFacingSource _localFacing;

        /// <summary>Creates the source.</summary>
        /// <param name="registry">The entity registry.</param>
        /// <param name="localFacing">The local player's facing.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public LastServerPositionSource(IClientEntityRegistry registry, ILocalFacingSource localFacing)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _localFacing = localFacing ?? throw new ArgumentNullException(nameof(localFacing));
        }

        /// <inheritdoc/>
        public bool TryGetRenderPose(uint entityId, out Vector3 position, out float facingDegrees)
        {
            if (!_registry.TryGet(entityId, out ClientEntity entity))
            {
                position = default;
                facingDegrees = 0f;
                return false;
            }

            position = entity.Position;
            facingDegrees = entity.Kind == ClientEntityKind.LocalPlayer ? _localFacing.YawDeg : entity.FacingDegrees;
            return true;
        }
    }
}
