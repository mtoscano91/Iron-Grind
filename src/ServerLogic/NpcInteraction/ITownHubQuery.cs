using IronGrind.Currency;

namespace IronGrind.NpcInteraction
{
    /// <summary>
    /// Consumer-side query for "is this character in the town hub" (enhancement-system.md CR-ENH-16;
    /// npc-shop.md CR-SHOP-3 step 2). This module declares the query it needs; the production
    /// implementation is <c>IronGrind.ServerLogic.ZoneInstancing.ZoneDefinitionSlotTownHubQuery</c>
    /// (the loaded zone's <c>IsTownHub</c> flag, NPC Shop Story 002) and tests stub it.
    /// Enhancement Story 006.
    /// </summary>
    public interface ITownHubQuery
    {
        /// <summary>True iff <paramref name="charId"/> is currently in the town hub zone (CR-ENH-16).</summary>
        /// <param name="charId">The character to query.</param>
        bool IsInTownHub(CharacterID charId);
    }
}
