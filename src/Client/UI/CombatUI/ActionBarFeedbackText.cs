using IronGrind.CombatUI;
using IronGrind.ItemDatabase;

namespace IronGrind.UI.CombatUI
{
    /// <summary>
    /// Builds the toast / chat-line text of one feedback decision (Combat UI Story 007b AC-3 / AC-4): fixed strings, the
    /// unlock-level template, and "{name} is on cooldown." with the skill name from
    /// <see cref="IActionSlotPresentationSource"/> or the potion name from <see cref="IItemDatabase"/> (fallback strings
    /// when unknown). Allocates (string formatting): call once per decision, never per frame.
    /// </summary>
    public static class ActionBarFeedbackText
    {
        /// <summary>The text for <paramref name="response"/> and <paramref name="decision"/>; empty when there is none.</summary>
        public static string Build(in ActionBarFeedbackResponse response, in ActionBarTapDecision decision,
            IActionSlotPresentationSource presentation, IItemDatabase items)
        {
            switch (response.TextKind)
            {
                case FeedbackTextKind.UnlocksAtLevel:
                    return ActionBarStrings.UnlocksAtLevel(decision.UnlockLevel);
                case FeedbackTextKind.OnCooldown:
                {
                    bool isPotion = !decision.ItemId.Equals(IronGrind.CharacterStats.ItemID.None);
                    return ActionBarStrings.OnCooldown(ResolveName(in decision, isPotion, presentation, items), isPotion);
                }
                case FeedbackTextKind.Fixed:
                    return response.FixedText ?? string.Empty;
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// The display name of the decision's potion (<paramref name="isPotion"/>) or skill; null when unknown (item not in
        /// the database, no skill name).
        /// </summary>
        public static string ResolveName(in ActionBarTapDecision decision, bool isPotion,
            IActionSlotPresentationSource presentation, IItemDatabase items)
        {
            if (!isPotion)
            {
                return presentation.GetSkillName(decision.SkillId);
            }

            return items.TryGetItem(decision.ItemId, out ItemDefinition item) && item != null ? item.DisplayName : null;
        }
    }
}
