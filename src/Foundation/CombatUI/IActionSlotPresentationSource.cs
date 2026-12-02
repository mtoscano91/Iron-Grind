using IronGrind.CharacterStats;
using IronGrind.SkillSystem;
using UnityEngine;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Icons, names and the potion tier chip for action bar slots (Combat UI Story 007, action-bar.md Component
    /// Inventory). Item display names come from <c>IItemDatabase</c>.
    /// </summary>
    /// <remarks>
    /// The client has no skill names or icons yet, and item icons are only an Addressables address; real loading is a
    /// later story. The DevHarness supplies placeholder sprites. A null sprite or empty name means "unknown": the
    /// presenter shows its placeholder.
    /// </remarks>
    public interface IActionSlotPresentationSource
    {
        /// <summary>The skill's icon, or null when unknown.</summary>
        Sprite GetSkillIcon(SkillID skillId);

        /// <summary>The skill's display name, or null / empty when unknown.</summary>
        string GetSkillName(SkillID skillId);

        /// <summary>The item's icon, or null when unknown.</summary>
        Sprite GetItemIcon(ItemID itemId);

        /// <summary>The potion tier chip text ("S", "M" or "L"), or null / empty for no chip.</summary>
        string GetPotionTierLabel(ItemID itemId);
    }
}
