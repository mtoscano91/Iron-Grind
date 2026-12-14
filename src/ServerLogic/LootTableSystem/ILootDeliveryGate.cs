using IronGrind.Currency;

namespace IronGrind.LootTableSystem
{
    /// <summary>
    /// Tells the loot services whether loot may be delivered to a character now (loot-table-system.md CR-LT-7 save gate,
    /// CR-LT-9; ADR-011: a server-originated bag mutation is not attempted while an irreversible write is in flight).
    /// </summary>
    /// <remarks>
    /// Read while the ground items are enumerated: an implementation must be a plain read, must not throw and must not call
    /// back into the loot services.
    /// </remarks>
    public interface ILootDeliveryGate
    {
        /// <summary>True while nothing may be put in the character's bag or taken from their gold.</summary>
        /// <param name="characterId">The character to check.</param>
        bool IsBlocked(CharacterID characterId);
    }
}
