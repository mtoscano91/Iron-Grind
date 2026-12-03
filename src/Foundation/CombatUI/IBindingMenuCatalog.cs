using System.Collections.Generic;
using IronGrind.CharacterStats;
using IronGrind.SkillSystem;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// What the action bar binding menu can offer (Combat UI Story 008; combat-ui.md CR-CUI-12, action-bar.md Component
    /// Inventory): the local player's class skills and every potion item. Stock, lock state and unlock level come from
    /// <see cref="ILocalPotionStateView"/> / <see cref="ILocalSkillStateView"/>.
    /// </summary>
    /// <remarks>
    /// The production implementation (Client State Mirror epic) reads <c>IClassRegistry.GetClassSkills(localClassType)</c>
    /// and the item database; the DevHarness fakes it. Both lists must stay valid while the menu is open; the menu reads
    /// them once per open and on each server layout, never per frame.
    /// </remarks>
    public interface IBindingMenuCatalog
    {
        /// <summary>The local player's class skills (10 per class, CR-CUI-3). The menu sorts them by unlock level.</summary>
        IReadOnlyList<SkillID> ClassSkills { get; }

        /// <summary>
        /// Every potion item, in display order: HP before MP, then Small → Medium → Large within each. The menu keeps this
        /// order and shows the ones in the bag (stock &gt; 0) plus the opened slot's own potion at 0.
        /// </summary>
        IReadOnlyList<ItemID> PotionItems { get; }
    }
}
