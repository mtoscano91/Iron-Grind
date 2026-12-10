using UnityEngine;

namespace IronGrind.Client.Entities
{
    /// <summary>
    /// Entity Display tuning values (ADR-017; Entity Display Story 006). One asset, assigned at composition (story 009);
    /// read through <see cref="ResolveFacingMinMoveM"/>, which clamps. Story 008 adds the view-pool prewarm counts here.
    /// </summary>
    [CreateAssetMenu(fileName = "EntityDisplayConfig", menuName = "IronGrind/Entity Display Config")]
    public sealed class EntityDisplayConfig : ScriptableObject
    {
        /// <summary>Default <c>FACING_MIN_MOVE_M</c> (ADR-017 Decision 3).</summary>
        public const float DEFAULT_FACING_MIN_MOVE_M = 0.01f;

        /// <summary>Smallest <c>FACING_MIN_MOVE_M</c>: 0 turns a remote entity on any XZ move.</summary>
        public const float FACING_MIN_MOVE_M_MIN = 0f;

        /// <summary>Largest <c>FACING_MIN_MOVE_M</c>.</summary>
        public const float FACING_MIN_MOVE_M_MAX = 1f;

        [Tooltip("A remote entity turns to its move direction only when one position update moves it further than this on XZ, in metres (0-1).")]
        [SerializeField] private float _facingMinMoveM = DEFAULT_FACING_MIN_MOVE_M;

        /// <summary>The configured <c>FACING_MIN_MOVE_M</c>, clamped; the default when the value is not a number.</summary>
        /// <returns>Metres, in [<see cref="FACING_MIN_MOVE_M_MIN"/>, <see cref="FACING_MIN_MOVE_M_MAX"/>].</returns>
        public float ResolveFacingMinMoveM() => ClampFacingMinMoveM(_facingMinMoveM);

        /// <summary>Clamps a <c>FACING_MIN_MOVE_M</c> value; NaN becomes the default.</summary>
        /// <param name="value">Metres.</param>
        /// <returns>The clamped value.</returns>
        public static float ClampFacingMinMoveM(float value)
            => float.IsNaN(value) ? DEFAULT_FACING_MIN_MOVE_M : Mathf.Clamp(value, FACING_MIN_MOVE_M_MIN, FACING_MIN_MOVE_M_MAX);
    }
}
