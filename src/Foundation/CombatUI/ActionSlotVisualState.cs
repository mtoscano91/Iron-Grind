namespace IronGrind.CombatUI
{
    /// <summary>
    /// The visual / interaction state of one action bar slot (combat-ui.md States and Transitions; Combat UI Story 004).
    /// </summary>
    public enum ActionSlotVisualState : byte
    {
        /// <summary>Nothing bound.</summary>
        Empty = 0,

        /// <summary>Skill bound but not unlocked.</summary>
        Locked = 1,

        /// <summary>Usable: skill off cooldown, or potion in stock with no effect-type timer.</summary>
        Ready = 2,

        /// <summary>Skill cooldown running, or potion in stock with the effect-type timer running.</summary>
        OnCooldown = 3,

        /// <summary>Potion bound, stock 0, timer 0. The binding is kept.</summary>
        OutOfStock = 4,

        /// <summary>Potion bound, stock 0, timer running.</summary>
        OutOfStockOnCooldown = 5,

        /// <summary>Player is dead or respawning: overrides every other state for taps, whole bar.</summary>
        Disabled = 6,
    }
}
