using UnityEngine;

namespace IronGrind.Client.Entities
{
    /// <summary>
    /// Entity Display tuning values (ADR-017; Entity Display Story 006). One asset, assigned at composition (story 009);
    /// read through <c>Resolve…</c> methods, which clamp: <see cref="ResolveFacingMinMoveM"/> (story 006) and the view-pool
    /// prewarm counts <see cref="ResolvePlayerViewPrewarm"/>, <see cref="ResolveMobViewPrewarm"/>,
    /// <see cref="ResolvePrewarmPerFrame"/> (story 008, <see cref="EntityViewPool"/>), and the target ring under the selected mob
    /// (quick spec <c>selection-ring-2026-12-14</c>).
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

        /// <summary>Default number of player views prewarmed at zone entry (ADR-017 Decision 5).</summary>
        public const int DEFAULT_PLAYER_VIEW_PREWARM = 50;

        /// <summary>Largest player view prewarm.</summary>
        public const int PLAYER_VIEW_PREWARM_MAX = 500;

        /// <summary>Default number of mob views prewarmed at zone entry (ADR-017 Decision 5).</summary>
        public const int DEFAULT_MOB_VIEW_PREWARM = 150;

        /// <summary>Largest mob view prewarm.</summary>
        public const int MOB_VIEW_PREWARM_MAX = 1000;

        /// <summary>Default number of views instantiated per prewarm step (one step per frame): 200 views take 10 frames.</summary>
        public const int DEFAULT_PREWARM_PER_FRAME = 20;

        /// <summary>Smallest prewarm per frame.</summary>
        public const int PREWARM_PER_FRAME_MIN = 1;

        /// <summary>Largest prewarm per frame.</summary>
        public const int PREWARM_PER_FRAME_MAX = 200;

        [Tooltip("Player views (local + remote) instantiated inactive while the zone-entry overlay shows (0-500).")]
        [SerializeField] private int _playerViewPrewarm = DEFAULT_PLAYER_VIEW_PREWARM;

        [Tooltip("Mob views instantiated inactive while the zone-entry overlay shows (0-1000).")]
        [SerializeField] private int _mobViewPrewarm = DEFAULT_MOB_VIEW_PREWARM;

        [Tooltip("Views instantiated per frame during the prewarm (1-200).")]
        [SerializeField] private int _prewarmPerFrame = DEFAULT_PREWARM_PER_FRAME;

        /// <summary>The configured player view prewarm, clamped to [0, <see cref="PLAYER_VIEW_PREWARM_MAX"/>].</summary>
        /// <returns>The number of player views to prewarm.</returns>
        public int ResolvePlayerViewPrewarm() => ClampPlayerViewPrewarm(_playerViewPrewarm);

        /// <summary>The configured mob view prewarm, clamped to [0, <see cref="MOB_VIEW_PREWARM_MAX"/>].</summary>
        /// <returns>The number of mob views to prewarm.</returns>
        public int ResolveMobViewPrewarm() => ClampMobViewPrewarm(_mobViewPrewarm);

        /// <summary>The configured prewarm per frame, clamped to [<see cref="PREWARM_PER_FRAME_MIN"/>, <see cref="PREWARM_PER_FRAME_MAX"/>].</summary>
        /// <returns>The number of views instantiated per prewarm step.</returns>
        public int ResolvePrewarmPerFrame() => ClampPrewarmPerFrame(_prewarmPerFrame);

        /// <summary>Clamps a player view prewarm count.</summary>
        /// <param name="value">The configured count.</param>
        /// <returns>The value in [0, <see cref="PLAYER_VIEW_PREWARM_MAX"/>].</returns>
        public static int ClampPlayerViewPrewarm(int value) => Mathf.Clamp(value, 0, PLAYER_VIEW_PREWARM_MAX);

        /// <summary>Clamps a mob view prewarm count.</summary>
        /// <param name="value">The configured count.</param>
        /// <returns>The value in [0, <see cref="MOB_VIEW_PREWARM_MAX"/>].</returns>
        public static int ClampMobViewPrewarm(int value) => Mathf.Clamp(value, 0, MOB_VIEW_PREWARM_MAX);

        /// <summary>Clamps a prewarm-per-frame count.</summary>
        /// <param name="value">The configured count.</param>
        /// <returns>The value in [<see cref="PREWARM_PER_FRAME_MIN"/>, <see cref="PREWARM_PER_FRAME_MAX"/>].</returns>
        public static int ClampPrewarmPerFrame(int value) => Mathf.Clamp(value, PREWARM_PER_FRAME_MIN, PREWARM_PER_FRAME_MAX);

        /// <summary>Sets the prewarm values (tests; assets are edited in the Inspector).</summary>
        /// <param name="playerViewPrewarm">Player views to prewarm.</param>
        /// <param name="mobViewPrewarm">Mob views to prewarm.</param>
        /// <param name="prewarmPerFrame">Views per prewarm step.</param>
        internal void SetPrewarm(int playerViewPrewarm, int mobViewPrewarm, int prewarmPerFrame)
        {
            _playerViewPrewarm = playerViewPrewarm;
            _mobViewPrewarm = mobViewPrewarm;
            _prewarmPerFrame = prewarmPerFrame;
        }

        /// <summary>Default gap between a mob's side and the outer edge of the target ring.</summary>
        public const float DEFAULT_TARGET_RING_MARGIN_M = 0.25f;

        /// <summary>Largest target ring margin.</summary>
        public const float TARGET_RING_MARGIN_M_MAX = 2f;

        /// <summary>Default width of the ring's band, as a fraction of its outer radius.</summary>
        public const float DEFAULT_TARGET_RING_THICKNESS = 0.15f;

        /// <summary>Smallest ring thickness.</summary>
        public const float TARGET_RING_THICKNESS_MIN = 0.02f;

        /// <summary>Largest ring thickness (1 is a full disc).</summary>
        public const float TARGET_RING_THICKNESS_MAX = 1f;

        /// <summary>Default height of the ring above the mob's ground point.</summary>
        public const float DEFAULT_TARGET_RING_HEIGHT_M = 0.03f;

        /// <summary>Largest ring height.</summary>
        public const float TARGET_RING_HEIGHT_M_MAX = 0.5f;

        [Header("Target ring")]
        [Tooltip("Material of the ring under the selected mob; its base color is the ring's color.")]
        [SerializeField] private Material _targetRingMaterial;

        [Tooltip("Gap between the mob's side and the ring's outer edge, in metres (0-2).")]
        [SerializeField] private float _targetRingMarginM = DEFAULT_TARGET_RING_MARGIN_M;

        [Tooltip("Width of the ring's band as a fraction of its radius (0.02-1).")]
        [SerializeField] private float _targetRingThickness = DEFAULT_TARGET_RING_THICKNESS;

        [Tooltip("Height of the ring above the ground, in metres; raise it if the ground flickers through (0-0.5).")]
        [SerializeField] private float _targetRingHeightM = DEFAULT_TARGET_RING_HEIGHT_M;

        /// <summary>The ring's material; null when not assigned.</summary>
        public Material TargetRingMaterial => _targetRingMaterial;

        /// <summary>The configured ring margin, clamped; the default when the value is not a number.</summary>
        /// <returns>Metres, in [0, <see cref="TARGET_RING_MARGIN_M_MAX"/>].</returns>
        public float ResolveTargetRingMarginM()
            => ClampOrDefault(_targetRingMarginM, 0f, TARGET_RING_MARGIN_M_MAX, DEFAULT_TARGET_RING_MARGIN_M);

        /// <summary>The configured ring thickness, clamped; the default when the value is not a number.</summary>
        /// <returns>A fraction, in [<see cref="TARGET_RING_THICKNESS_MIN"/>, <see cref="TARGET_RING_THICKNESS_MAX"/>].</returns>
        public float ResolveTargetRingThickness()
            => ClampOrDefault(_targetRingThickness, TARGET_RING_THICKNESS_MIN, TARGET_RING_THICKNESS_MAX, DEFAULT_TARGET_RING_THICKNESS);

        /// <summary>The configured ring height, clamped; the default when the value is not a number.</summary>
        /// <returns>Metres, in [0, <see cref="TARGET_RING_HEIGHT_M_MAX"/>].</returns>
        public float ResolveTargetRingHeightM()
            => ClampOrDefault(_targetRingHeightM, 0f, TARGET_RING_HEIGHT_M_MAX, DEFAULT_TARGET_RING_HEIGHT_M);

        private static float ClampOrDefault(float value, float min, float max, float fallback)
            => float.IsNaN(value) ? fallback : Mathf.Clamp(value, min, max);

        /// <summary>Sets the ring values (tests; assets are edited in the Inspector).</summary>
        /// <param name="material">The ring material.</param>
        /// <param name="marginM">Margin in metres.</param>
        /// <param name="thickness">Band width as a fraction of the radius.</param>
        /// <param name="heightM">Height in metres.</param>
        internal void SetTargetRing(Material material, float marginM, float thickness, float heightM)
        {
            _targetRingMaterial = material;
            _targetRingMarginM = marginM;
            _targetRingThickness = thickness;
            _targetRingHeightM = heightM;
        }
    }
}
