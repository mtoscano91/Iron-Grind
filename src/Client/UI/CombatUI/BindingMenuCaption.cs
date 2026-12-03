using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// The binding menu caption line for the selected icon (Combat UI Story 008 AC-3; action-bar.md Component Inventory):
    /// a skill shows its name, "Lv {X}" when locked and "On S{m}" when bound on another slot ("Whirlwind · Lv 12 · On S5");
    /// a potion shows its name and count ("HP Potion (Small) ×12"). Allocates: call once per selection, never per frame.
    /// </summary>
    public static class BindingMenuCaption
    {
        /// <summary>The caption for <paramref name="selected"/> in the menu of slot <paramref name="slotIndex"/>; empty for an empty binding.</summary>
        public static string Build(ActionSlot selected, int slotIndex, in ActionBarLayout layout, ILocalSkillStateView skills,
            ILocalPotionStateView potions, IActionSlotPresentationSource presentation, IItemDatabase items)
        {
            switch (selected.Kind)
            {
                case ActionSlotKind.Skill:
                {
                    var id = new SkillID(selected.Id);
                    string name = presentation.GetSkillName(id);
                    string text = string.IsNullOrEmpty(name) ? ActionBarStrings.CAPTION_UNKNOWN_SKILL : name;
                    if (!skills.IsUnlocked(id))
                    {
                        text += ActionBarStrings.CAPTION_SEPARATOR + ActionBarStrings.CaptionLevel(skills.GetUnlockLevel(id));
                    }

                    int other = FindOtherSlot(selected, slotIndex, in layout);
                    if (other >= 0)
                    {
                        text += ActionBarStrings.CAPTION_SEPARATOR + ActionBarStrings.CaptionOnSlot(other);
                    }

                    return text;
                }
                case ActionSlotKind.Potion:
                {
                    var id = new ItemID(selected.Id);
                    string name = items.TryGetItem(id, out ItemDefinition item) && item != null ? item.DisplayName : null;
                    string text = string.IsNullOrEmpty(name) ? ActionBarStrings.CAPTION_UNKNOWN_POTION : name;
                    return text + " " + ActionBarStrings.CaptionCount(potions.GetStock(id));
                }
                default:
                    return string.Empty;
            }
        }

        /// <summary>The lowest slot index other than <paramref name="slotIndex"/> holding <paramref name="binding"/>, or −1.</summary>
        public static int FindOtherSlot(ActionSlot binding, int slotIndex, in ActionBarLayout layout)
        {
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                if (i != slotIndex && layout[i].Equals(binding))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
