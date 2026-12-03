using System.Globalization;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Every player-facing action bar feedback string (Combat UI Story 007b AC-4; action-bar.md States → Blocked taps,
    /// Server rejections, Localization; combat-ui.md CR-CUI-18). English only. No localization system exists yet: this
    /// class is the single place a future string table replaces.
    /// </summary>
    /// <remarks>
    /// Templates use named placeholders (<see cref="PLACEHOLDER_LEVEL"/>, <see cref="PLACEHOLDER_NAME"/>) filled by
    /// <see cref="Format"/>, so a translation can move them anywhere in the sentence. Formatting allocates: call it once per
    /// decision, never per frame.
    /// </remarks>
    public static class ActionBarStrings
    {
        /// <summary>Placeholder for the unlock level in <see cref="UNLOCKS_AT_LEVEL"/>.</summary>
        public const string PLACEHOLDER_LEVEL = "{X}";

        /// <summary>Placeholder for the skill or potion name in <see cref="ON_COOLDOWN"/>.</summary>
        public const string PLACEHOLDER_NAME = "{name}";

        /// <summary>Empty slot tap.</summary>
        public const string EMPTY_SLOT_HINT = "Hold to set this slot.";

        /// <summary>Locked skill tap (template, <see cref="PLACEHOLDER_LEVEL"/>).</summary>
        public const string UNLOCKS_AT_LEVEL = "Unlocks at Level {X}.";

        /// <summary>Cooldown tap: party chat line / solo toast (template, <see cref="PLACEHOLDER_NAME"/>).</summary>
        public const string ON_COOLDOWN = "{name} is on cooldown.";

        /// <summary>Cooldown text when the skill has no known name.</summary>
        public const string SKILL_ON_COOLDOWN_FALLBACK = "That skill is on cooldown.";

        /// <summary>Cooldown text when the potion has no known name or is not in the item database.</summary>
        public const string POTION_ON_COOLDOWN_FALLBACK = "That potion is on cooldown.";

        /// <summary>Skill tap with no valid target.</summary>
        public const string SELECT_TARGET = "Select a target";

        /// <summary>Out-of-stock potion tap / server <c>RejectedNoItem</c>.</summary>
        public const string NO_POTIONS_LEFT = "No potions left.";

        /// <summary>HP potion tap at full HP.</summary>
        public const string FULL_HP = "Already at full HP.";

        /// <summary>MP potion tap at full MP.</summary>
        public const string FULL_MP = "Already at full MP.";

        /// <summary>MP potion with no MP pool (EC-14).</summary>
        public const string NO_MP_TO_RESTORE = "You have no MP to restore.";

        /// <summary>Server <c>RejectedInvalidItem</c> / <c>ServerError</c> for a potion.</summary>
        public const string SOMETHING_WENT_WRONG = "Something went wrong. Try again.";

        /// <summary>Skill <c>InvalidTarget</c> (CR-CUI-18).</summary>
        public const string NO_VALID_TARGET = "No valid target";

        /// <summary>Skill <c>OutOfRange</c> (CR-CUI-18).</summary>
        public const string OUT_OF_RANGE = "Target out of range";

        /// <summary>Skill <c>Silenced</c> (CR-CUI-18).</summary>
        public const string SILENCED = "Cannot cast while silenced";

        /// <summary>Skill <c>ServerError</c> or an unknown code (CR-CUI-18).</summary>
        public const string SERVER_ERROR = "Server error";

        // ---- Binding menu (Story 008; action-bar.md Component Inventory, Localization) ----

        /// <summary>Placeholder for the slot number (1–8, not translated) in <see cref="MENU_TITLE"/> / <see cref="CAPTION_ON_SLOT"/>.</summary>
        public const string PLACEHOLDER_SLOT = "{n}";

        /// <summary>Placeholder for the potion count in <see cref="CAPTION_COUNT"/>.</summary>
        public const string PLACEHOLDER_COUNT = "{count}";

        /// <summary>Menu title (template, <see cref="PLACEHOLDER_SLOT"/>).</summary>
        public const string MENU_TITLE = "Set S{n}";

        /// <summary>Potions section header.</summary>
        public const string MENU_POTIONS_HEADER = "Potions";

        /// <summary>Potions row when the bag holds none.</summary>
        public const string MENU_NO_POTIONS = "No potions in your bag.";

        /// <summary>Bottom-row button: clear the slot.</summary>
        public const string MENU_EMPTY_SLOT = "Empty slot";

        /// <summary>Bottom-row button: open the Inventory.</summary>
        public const string MENU_OPEN_BAG = "Open bag";

        /// <summary>Caption: locked skill's unlock level (template, <see cref="PLACEHOLDER_LEVEL"/>).</summary>
        public const string CAPTION_LEVEL = "Lv {X}";

        /// <summary>Caption: skill already bound on another slot (template, <see cref="PLACEHOLDER_SLOT"/>).</summary>
        public const string CAPTION_ON_SLOT = "On S{n}";

        /// <summary>Caption: potion count (template, <see cref="PLACEHOLDER_COUNT"/>).</summary>
        public const string CAPTION_COUNT = "×{count}";

        /// <summary>Caption: between a skill's name and its facts.</summary>
        public const string CAPTION_SEPARATOR = " · ";

        /// <summary>Caption: a skill with no known name.</summary>
        public const string CAPTION_UNKNOWN_SKILL = "Unknown skill";

        /// <summary>Caption: a potion not in the item database.</summary>
        public const string CAPTION_UNKNOWN_POTION = "Unknown potion";

        /// <summary>"Set S{n}" for slot index <paramref name="slotIndex"/> (0–7 → S1–S8).</summary>
        public static string MenuTitle(int slotIndex) => Format(MENU_TITLE, PLACEHOLDER_SLOT, SlotNumber(slotIndex));

        /// <summary>"Lv {X}" for <paramref name="level"/>.</summary>
        public static string CaptionLevel(int level) =>
            Format(CAPTION_LEVEL, PLACEHOLDER_LEVEL, level.ToString(CultureInfo.InvariantCulture));

        /// <summary>"On S{n}" for slot index <paramref name="slotIndex"/> (0–7 → S1–S8).</summary>
        public static string CaptionOnSlot(int slotIndex) => Format(CAPTION_ON_SLOT, PLACEHOLDER_SLOT, SlotNumber(slotIndex));

        /// <summary>"×{count}" for <paramref name="count"/>.</summary>
        public static string CaptionCount(int count) =>
            Format(CAPTION_COUNT, PLACEHOLDER_COUNT, count.ToString(CultureInfo.InvariantCulture));

        private static string SlotNumber(int slotIndex) => (slotIndex + 1).ToString(CultureInfo.InvariantCulture);

        /// <summary>Replaces every <paramref name="placeholder"/> in <paramref name="template"/> with <paramref name="value"/>.</summary>
        /// <remarks>A null value counts as empty. Allocates.</remarks>
        public static string Format(string template, string placeholder, string value) =>
            template.Replace(placeholder, value ?? string.Empty);

        /// <summary>"Unlocks at Level {X}." for <paramref name="level"/>.</summary>
        public static string UnlocksAtLevel(int level) =>
            Format(UNLOCKS_AT_LEVEL, PLACEHOLDER_LEVEL, level.ToString(CultureInfo.InvariantCulture));

        /// <summary>
        /// "{name} is on cooldown." for <paramref name="name"/>, or the skill / potion fallback when the name is null or
        /// empty.
        /// </summary>
        public static string OnCooldown(string name, bool isPotion)
        {
            if (string.IsNullOrEmpty(name))
            {
                return isPotion ? POTION_ON_COOLDOWN_FALLBACK : SKILL_ON_COOLDOWN_FALLBACK;
            }

            return Format(ON_COOLDOWN, PLACEHOLDER_NAME, name);
        }
    }
}
