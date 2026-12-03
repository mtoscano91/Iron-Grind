namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Fixed action bar layout values (ADR-008 Key Interfaces; combat-ui.md CR-CUI-5 / CR-CUI-21; action-bar.md Layout
    /// Zones). Layout geometry, not tuning: tuning values live in <see cref="CombatUIConfig"/>.
    /// </summary>
    public static class SkillBarConstants
    {
        /// <summary>Zone E footprint, read by the HUD for the chat corridor width (CR-CUI-21).</summary>
        public const float ZONE_E_WIDTH_DP = 292f;

        /// <summary>Cooldown arc stroke width (combat-ui.md Visual/Audio).</summary>
        public const float ARC_STROKE_WIDTH = 4f;

        /// <summary>Slot size (52 dp chamfered slot).</summary>
        public const float SLOT_SIZE_DP = 52f;

        /// <summary>Icon size inside a slot.</summary>
        public const float ICON_SIZE_DP = 40f;

        /// <summary>Gap between slots and between the rows.</summary>
        public const float SLOT_GAP_DP = 8f;

        /// <summary>Expand toggle size.</summary>
        public const float TOGGLE_SIZE_DP = 44f;

        /// <summary>Distance the expanded row slides on expand / collapse (CR-CUI-8).</summary>
        public const float EXPAND_SLIDE_DP = 8f;

        /// <summary>Number of slots per row.</summary>
        public const int SLOTS_PER_ROW = 4;

        /// <summary>Reduce Motion fade-in duration (CR-CUI-8: 120 ms in / 100 ms out).</summary>
        public const int REDUCE_MOTION_FADE_IN_MS = 120;

        /// <summary>Cooldown-ended rim flash (action-bar.md Transitions &amp; Animations).</summary>
        public const int READY_FLASH_MS = 120;

        /// <summary>Slot press: scale while held (action-bar.md Transitions &amp; Animations; Story 007b).</summary>
        public const float PRESS_SCALE = 0.95f;

        /// <summary>Slot press: return to scale 1.0 after the release.</summary>
        public const int PRESS_RETURN_MS = 80;

        /// <summary>Blocked tap: red outline duration, for everyone (replaced the slot shake, user decision 2026-12-02).</summary>
        public const int RED_OUTLINE_MS = 200;

        /// <summary>Locked tap: lock-icon pulse peak scale (CR-CUI-16).</summary>
        public const float LOCK_PULSE_PEAK_SCALE = 1.2f;

        /// <summary>Locked tap: lock-icon pulse duration; also the Reduce Motion lock tint flash.</summary>
        public const int LOCK_PULSE_MS = 200;

        /// <summary><c>InsufficientMana</c>: slot red flash (CR-CUI-18).</summary>
        public const int RED_FLASH_MS = 300;

        /// <summary><c>InsufficientMana</c>: HUD MP bar flash (CR-CUI-18).</summary>
        public const int MP_BAR_FLASH_MS = 500;

        /// <summary><c>Silenced</c>: slot purple tint flash (CR-CUI-18).</summary>
        public const int SILENCED_FLASH_MS = 300;

        /// <summary><c>Silenced</c>: X overlay (CR-CUI-18).</summary>
        public const int SILENCED_X_MS = 500;

        /// <summary>Extra wait after a collapse before the collapse-pending guard hides the row itself (EC-CUI-5).</summary>
        public const int COLLAPSE_GUARD_SLACK_MS = 50;

        // ---- Auto-attack toggle (Story 009; action-bar.md Component Inventory, auto-attack-combat.md) ----

        /// <summary>Auto-attack toggle tap: punch duration (action-bar.md Transitions &amp; Animations).</summary>
        public const int TOGGLE_PUNCH_MS = 80;

        /// <summary>Auto-attack toggle tap: punch peak scale (1.0 → 1.15 → 1.0).</summary>
        public const float TOGGLE_PUNCH_PEAK_SCALE = 1.15f;

        /// <summary>Auto-attack toggle beat pulse duration (auto-attack-combat.md: 80 ms at each Beat Event).</summary>
        public const int BEAT_PULSE_MS = 80;

        /// <summary>Auto-attack toggle beat pulse peak scale (1.0 → 1.05 → 1.0).</summary>
        public const float BEAT_PULSE_PEAK_SCALE = 1.05f;

        // ---- Binding menu (Story 008; action-bar.md Component Inventory, Transitions & Animations) ----

        /// <summary>Long-press progress ring stroke (story 008 AC-1).</summary>
        public const float LONG_PRESS_RING_STROKE_DP = 3f;

        /// <summary>Slot bound: pop peak scale (1.0 → 1.1 → 1.0).</summary>
        public const float BIND_POP_PEAK_SCALE = 1.1f;

        /// <summary>Slot bound: pop duration; also the Reduce Motion brightness pulse.</summary>
        public const int BIND_POP_MS = 160;

        /// <summary>Menu open: fade + scale duration (ease-out).</summary>
        public const int MENU_OPEN_MS = 120;

        /// <summary>Menu open: start scale (→ 1.0).</summary>
        public const float MENU_OPEN_START_SCALE = 0.96f;

        /// <summary>Menu open with Reduce Motion: fade only.</summary>
        public const int MENU_OPEN_REDUCE_MOTION_FADE_MS = 100;

        /// <summary>Menu close: fade (same with Reduce Motion; amended 2026-12-02 from 80 ms).</summary>
        public const int MENU_CLOSE_MS = 100;

        /// <summary>Menu distance from the safe area edges (CR-CUI-13: safeArea + 8 dp).</summary>
        public const float MENU_EDGE_MARGIN_DP = 8f;

        /// <summary>Gap between the pressed slot's top and the menu's bottom edge.</summary>
        public const float MENU_SLOT_GAP_DP = 8f;
    }
}
