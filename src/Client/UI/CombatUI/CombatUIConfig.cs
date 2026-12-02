using System;
using UnityEngine;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Combat UI tuning values (combat-ui.md Tuning Knobs; quick spec action-bar-layout-save Tuning Knobs). One asset at
    /// <c>Assets/UI/HUD/CombatUI/CombatUIConfig.asset</c>. Read through <see cref="Resolve"/>, which clamps.
    /// </summary>
    [CreateAssetMenu(fileName = "CombatUIConfig", menuName = "IronGrind/Combat UI Config")]
    public sealed class CombatUIConfig : ScriptableObject
    {
        /// <summary>Default <c>LayoutSendDebounceMs</c>.</summary>
        public const int DEFAULT_LAYOUT_SEND_DEBOUNCE_MS = 300;
        /// <summary>Smallest <c>LayoutSendDebounceMs</c> (matches the tap pipeline's range).</summary>
        public const int LAYOUT_SEND_DEBOUNCE_MS_MIN = 100;
        /// <summary>Largest <c>LayoutSendDebounceMs</c>.</summary>
        public const int LAYOUT_SEND_DEBOUNCE_MS_MAX = 1000;

        /// <summary>Default <c>ExpandAnimationDurationMs</c> (CR-CUI-8, amended 2026-11-30).</summary>
        public const int DEFAULT_EXPAND_ANIMATION_DURATION_MS = 160;
        /// <summary>Smallest <c>ExpandAnimationDurationMs</c>.</summary>
        public const int EXPAND_ANIMATION_DURATION_MS_MIN = 100;
        /// <summary>Largest <c>ExpandAnimationDurationMs</c>.</summary>
        public const int EXPAND_ANIMATION_DURATION_MS_MAX = 400;

        /// <summary>Default <c>CollapseAnimationDurationMs</c>.</summary>
        public const int DEFAULT_COLLAPSE_ANIMATION_DURATION_MS = 100;
        /// <summary>Smallest <c>CollapseAnimationDurationMs</c>.</summary>
        public const int COLLAPSE_ANIMATION_DURATION_MS_MIN = 50;
        /// <summary>Largest <c>CollapseAnimationDurationMs</c>.</summary>
        public const int COLLAPSE_ANIMATION_DURATION_MS_MAX = 400;

        /// <summary>Default <c>CooldownOverlayOpacity</c>.</summary>
        public const float DEFAULT_COOLDOWN_OVERLAY_OPACITY = 0.7f;
        /// <summary>Smallest <c>CooldownOverlayOpacity</c>.</summary>
        public const float COOLDOWN_OVERLAY_OPACITY_MIN = 0.4f;
        /// <summary>Largest <c>CooldownOverlayOpacity</c>.</summary>
        public const float COOLDOWN_OVERLAY_OPACITY_MAX = 0.9f;

        /// <summary>Default <c>ToastDurationMs</c> (action-bar.md: 2 s toasts; used by Story 007b).</summary>
        public const int DEFAULT_TOAST_DURATION_MS = 2000;
        /// <summary>Smallest <c>ToastDurationMs</c>.</summary>
        public const int TOAST_DURATION_MS_MIN = 500;
        /// <summary>Largest <c>ToastDurationMs</c>.</summary>
        public const int TOAST_DURATION_MS_MAX = 5000;

        [Tooltip("Wait after the last bar edit before SetActionBarLayout is sent (100-1000).")]
        [SerializeField] private int _layoutSendDebounceMs = DEFAULT_LAYOUT_SEND_DEBOUNCE_MS;

        [Tooltip("Expand slide + fade duration (CR-CUI-8, 100-400).")]
        [SerializeField] private int _expandAnimationDurationMs = DEFAULT_EXPAND_ANIMATION_DURATION_MS;

        [Tooltip("Collapse fade + slide duration (CR-CUI-8, 50-400).")]
        [SerializeField] private int _collapseAnimationDurationMs = DEFAULT_COLLAPSE_ANIMATION_DURATION_MS;

        [Tooltip("Opacity of the white cooldown arc (0.4-0.9).")]
        [SerializeField] private float _cooldownOverlayOpacity = DEFAULT_COOLDOWN_OVERLAY_OPACITY;

        [Tooltip("How long a fail toast stays (500-5000).")]
        [SerializeField] private int _toastDurationMs = DEFAULT_TOAST_DURATION_MS;

        /// <summary>Clamped values with one warning per out-of-range field (see <see cref="CombatUISettings.Clamp"/>).</summary>
        public CombatUISettings Resolve(Action<string> warn = null) =>
            CombatUISettings.Clamp(_layoutSendDebounceMs, _expandAnimationDurationMs, _collapseAnimationDurationMs,
                _cooldownOverlayOpacity, _toastDurationMs, warn ?? Debug.LogWarning);

        /// <summary>Test / tooling setter: writes raw (unclamped) values.</summary>
        public void SetRawValues(int layoutSendDebounceMs, int expandAnimationDurationMs, int collapseAnimationDurationMs,
            float cooldownOverlayOpacity, int toastDurationMs)
        {
            _layoutSendDebounceMs = layoutSendDebounceMs;
            _expandAnimationDurationMs = expandAnimationDurationMs;
            _collapseAnimationDurationMs = collapseAnimationDurationMs;
            _cooldownOverlayOpacity = cooldownOverlayOpacity;
            _toastDurationMs = toastDurationMs;
        }
    }

    /// <summary>The clamped Combat UI tuning values the presenter uses.</summary>
    public readonly struct CombatUISettings
    {
        /// <summary>Debounce passed to <c>ActionBarTapPipeline</c>.</summary>
        public readonly int LayoutSendDebounceMs;
        /// <summary>Expand duration.</summary>
        public readonly int ExpandAnimationDurationMs;
        /// <summary>Collapse duration.</summary>
        public readonly int CollapseAnimationDurationMs;
        /// <summary>Cooldown arc opacity.</summary>
        public readonly float CooldownOverlayOpacity;
        /// <summary>Toast duration (Story 007b).</summary>
        public readonly int ToastDurationMs;

        private CombatUISettings(int debounce, int expand, int collapse, float opacity, int toast)
        {
            LayoutSendDebounceMs = debounce;
            ExpandAnimationDurationMs = expand;
            CollapseAnimationDurationMs = collapse;
            CooldownOverlayOpacity = opacity;
            ToastDurationMs = toast;
        }

        /// <summary>The documented defaults.</summary>
        public static CombatUISettings Defaults => new CombatUISettings(
            CombatUIConfig.DEFAULT_LAYOUT_SEND_DEBOUNCE_MS, CombatUIConfig.DEFAULT_EXPAND_ANIMATION_DURATION_MS,
            CombatUIConfig.DEFAULT_COLLAPSE_ANIMATION_DURATION_MS, CombatUIConfig.DEFAULT_COOLDOWN_OVERLAY_OPACITY,
            CombatUIConfig.DEFAULT_TOAST_DURATION_MS);

        /// <summary>
        /// Clamps each value to its range; calls <paramref name="warn"/> once per value that was outside it. A NaN opacity
        /// becomes the default.
        /// </summary>
        public static CombatUISettings Clamp(int layoutSendDebounceMs, int expandAnimationDurationMs,
            int collapseAnimationDurationMs, float cooldownOverlayOpacity, int toastDurationMs, Action<string> warn)
        {
            int debounce = ClampInt("LayoutSendDebounceMs", layoutSendDebounceMs,
                CombatUIConfig.LAYOUT_SEND_DEBOUNCE_MS_MIN, CombatUIConfig.LAYOUT_SEND_DEBOUNCE_MS_MAX, warn);
            int expand = ClampInt("ExpandAnimationDurationMs", expandAnimationDurationMs,
                CombatUIConfig.EXPAND_ANIMATION_DURATION_MS_MIN, CombatUIConfig.EXPAND_ANIMATION_DURATION_MS_MAX, warn);
            int collapse = ClampInt("CollapseAnimationDurationMs", collapseAnimationDurationMs,
                CombatUIConfig.COLLAPSE_ANIMATION_DURATION_MS_MIN, CombatUIConfig.COLLAPSE_ANIMATION_DURATION_MS_MAX, warn);
            int toast = ClampInt("ToastDurationMs", toastDurationMs,
                CombatUIConfig.TOAST_DURATION_MS_MIN, CombatUIConfig.TOAST_DURATION_MS_MAX, warn);

            float opacity = cooldownOverlayOpacity;
            if (float.IsNaN(opacity))
            {
                warn?.Invoke($"[CombatUIConfig] CooldownOverlayOpacity is NaN; using {CombatUIConfig.DEFAULT_COOLDOWN_OVERLAY_OPACITY}.");
                opacity = CombatUIConfig.DEFAULT_COOLDOWN_OVERLAY_OPACITY;
            }
            else if (opacity < CombatUIConfig.COOLDOWN_OVERLAY_OPACITY_MIN || opacity > CombatUIConfig.COOLDOWN_OVERLAY_OPACITY_MAX)
            {
                float clamped = Math.Min(Math.Max(opacity, CombatUIConfig.COOLDOWN_OVERLAY_OPACITY_MIN),
                    CombatUIConfig.COOLDOWN_OVERLAY_OPACITY_MAX);
                warn?.Invoke($"[CombatUIConfig] CooldownOverlayOpacity {opacity} is outside " +
                             $"{CombatUIConfig.COOLDOWN_OVERLAY_OPACITY_MIN}-{CombatUIConfig.COOLDOWN_OVERLAY_OPACITY_MAX}; using {clamped}.");
                opacity = clamped;
            }

            return new CombatUISettings(debounce, expand, collapse, opacity, toast);
        }

        private static int ClampInt(string name, int value, int min, int max, Action<string> warn)
        {
            if (value >= min && value <= max)
            {
                return value;
            }

            int clamped = value < min ? min : max;
            warn?.Invoke($"[CombatUIConfig] {name} {value} is outside {min}-{max}; using {clamped}.");
            return clamped;
        }
    }
}
