using UnityEngine;

namespace IronGrind.Client.Entities
{
    /// <summary>
    /// Where entity views read render poses (ADR-017 Decision 4; registry stance <c>entity_render_pose</c>): views never read
    /// registry positions directly. MVP: <see cref="LastServerPositionSource"/>; the Client-Side Prediction epic swaps in an
    /// interpolating / predicting source at composition.
    /// </summary>
    public interface IEntityPositionSource
    {
        /// <summary>Reads an entity's render pose.</summary>
        /// <param name="entityId">The raw entity id.</param>
        /// <param name="position">The position in metres.</param>
        /// <param name="facingDegrees">The yaw in degrees, clockwise from +Z, in [0, 360).</param>
        /// <returns>False for an unknown id.</returns>
        bool TryGetRenderPose(uint entityId, out Vector3 position, out float facingDegrees);
    }

    /// <summary>
    /// The local player's facing from client input (ADR-017 Decision 3). Composition (story 009) implements it over
    /// <c>CharacterFacing</c>; it is read at <see cref="IEntityPositionSource.TryGetRenderPose"/> time, never cached.
    /// </summary>
    public interface ILocalFacingSource
    {
        /// <summary>The yaw in degrees, clockwise from +Z, in [0, 360) (<c>CharacterFacing.YawDeg</c>).</summary>
        float YawDeg { get; }
    }
}
