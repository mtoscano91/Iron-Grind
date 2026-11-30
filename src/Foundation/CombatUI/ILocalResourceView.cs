namespace IronGrind.CombatUI
{
    /// <summary>
    /// Read-only view of the local player's HP and MP, for the potion "already full" pre-check
    /// (Combat UI Story 006; consumable-use-system.md Rule 3 Step 1(b)).
    /// </summary>
    public interface ILocalResourceView
    {
        /// <summary>Current hit points.</summary>
        int CurrentHP { get; }

        /// <summary>Maximum hit points.</summary>
        int MaxHP { get; }

        /// <summary>Current mana points.</summary>
        int CurrentMP { get; }

        /// <summary>Maximum mana points.</summary>
        int MaxMP { get; }
    }
}
