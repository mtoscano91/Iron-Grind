using System;
using IronGrind.CharacterStats;
using IronGrind.CombatUI;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.UI.CombatUI
{
    /// <summary>Slot animations of one feedback (Combat UI Story 007b AC-3).</summary>
    [Flags]
    public enum SlotFeedbackEffects : byte
    {
        /// <summary>No slot animation.</summary>
        None = 0,

        /// <summary>Red outline 200 ms on a blocked tap, for everyone (replaced the shake, user decision 2026-12-02).</summary>
        RedOutline = 1,

        /// <summary>Lock-icon pulse 1.0 → 1.2 → 1.0, 200 ms (Reduce Motion: lock tint flash).</summary>
        LockPulse = 2,

        /// <summary>Slot red flash 300 ms (kept under Reduce Motion).</summary>
        RedFlash = 4,

        /// <summary>Slot purple tint flash 300 ms + X overlay 500 ms (kept under Reduce Motion).</summary>
        SilencedFlash = 8,
    }

    /// <summary>What text a feedback shows.</summary>
    public enum FeedbackTextKind : byte
    {
        /// <summary>No text.</summary>
        None = 0,

        /// <summary><see cref="ActionBarFeedbackResponse.FixedText"/>.</summary>
        Fixed = 1,

        /// <summary>"Unlocks at Level {X}." from the decision's unlock level.</summary>
        UnlocksAtLevel = 2,

        /// <summary>"{name} is on cooldown." from the decision's skill or potion (or the fallback).</summary>
        OnCooldown = 3,
    }

    /// <summary>Where a feedback's text goes.</summary>
    public enum FeedbackTextTarget : byte
    {
        /// <summary>Nowhere (no text).</summary>
        None = 0,

        /// <summary>The single replacing toast over the bar.</summary>
        Toast = 1,

        /// <summary>A local chat line (<see cref="ILocalChatLineSink"/>).</summary>
        ChatLine = 2,
    }

    /// <summary>The complete response to one <see cref="ActionBarFeedback"/> value (Story 007b AC-3 table row).</summary>
    public readonly struct ActionBarFeedbackResponse
    {
        /// <summary>False for a value this table does not know (the presenter shows nothing and warns once).</summary>
        public readonly bool Known;

        /// <summary>Slot animations.</summary>
        public readonly SlotFeedbackEffects Effects;

        /// <summary>Which text.</summary>
        public readonly FeedbackTextKind TextKind;

        /// <summary>Where the text goes.</summary>
        public readonly FeedbackTextTarget TextTarget;

        /// <summary>The string for <see cref="FeedbackTextKind.Fixed"/>; null otherwise.</summary>
        public readonly string FixedText;

        /// <summary>True when the HUD MP bar flashes (<see cref="IMpBarFlashSink"/>).</summary>
        public readonly bool FlashMpBar;

        /// <summary>Creates a response.</summary>
        public ActionBarFeedbackResponse(bool known, SlotFeedbackEffects effects, FeedbackTextKind textKind,
            FeedbackTextTarget textTarget, string fixedText, bool flashMpBar)
        {
            Known = known;
            Effects = effects;
            TextKind = textKind;
            TextTarget = textTarget;
            FixedText = fixedText;
            FlashMpBar = flashMpBar;
        }
    }

    /// <summary>
    /// Maps each <see cref="ActionBarFeedback"/> to its response (Combat UI Story 007b AC-3; action-bar.md States →
    /// Blocked taps, Server rejections; combat-ui.md CR-CUI-16 / 18). Pure and allocation-free.
    /// </summary>
    public static class ActionBarFeedbackRules
    {
        /// <summary>The response for <paramref name="feedback"/>; <c>Known</c> is false for an unknown value.</summary>
        public static ActionBarFeedbackResponse Resolve(ActionBarFeedback feedback)
        {
            switch (feedback)
            {
                case ActionBarFeedback.None:
                case ActionBarFeedback.Silent:
                    return Nothing();
                case ActionBarFeedback.EmptySlotHint:
                    return Toast(SlotFeedbackEffects.None, ActionBarStrings.EMPTY_SLOT_HINT);
                case ActionBarFeedback.LockedPulse:
                    return new ActionBarFeedbackResponse(true, SlotFeedbackEffects.LockPulse, FeedbackTextKind.UnlocksAtLevel,
                        FeedbackTextTarget.Toast, null, false);
                case ActionBarFeedback.Shake:
                    return new ActionBarFeedbackResponse(true, SlotFeedbackEffects.RedOutline, FeedbackTextKind.None,
                        FeedbackTextTarget.None, null, false);
                case ActionBarFeedback.CooldownLine:
                    return new ActionBarFeedbackResponse(true, SlotFeedbackEffects.None, FeedbackTextKind.OnCooldown,
                        FeedbackTextTarget.ChatLine, null, false);
                case ActionBarFeedback.CooldownToast:
                    return new ActionBarFeedbackResponse(true, SlotFeedbackEffects.None, FeedbackTextKind.OnCooldown,
                        FeedbackTextTarget.Toast, null, false);
                case ActionBarFeedback.SelectTarget:
                    return Toast(SlotFeedbackEffects.None, ActionBarStrings.SELECT_TARGET);
                case ActionBarFeedback.NoPotionsLeft:
                    return Toast(SlotFeedbackEffects.RedOutline, ActionBarStrings.NO_POTIONS_LEFT);
                case ActionBarFeedback.NoPotionsLeftToast:
                    return Toast(SlotFeedbackEffects.None, ActionBarStrings.NO_POTIONS_LEFT);
                case ActionBarFeedback.FullHp:
                    return Toast(SlotFeedbackEffects.RedOutline, ActionBarStrings.FULL_HP);
                case ActionBarFeedback.FullMp:
                    return Toast(SlotFeedbackEffects.RedOutline, ActionBarStrings.FULL_MP);
                case ActionBarFeedback.NoMpToRestore:
                    return Toast(SlotFeedbackEffects.None, ActionBarStrings.NO_MP_TO_RESTORE);
                case ActionBarFeedback.SomethingWentWrong:
                    return Toast(SlotFeedbackEffects.None, ActionBarStrings.SOMETHING_WENT_WRONG);
                case ActionBarFeedback.NoValidTarget:
                    return Toast(SlotFeedbackEffects.None, ActionBarStrings.NO_VALID_TARGET);
                case ActionBarFeedback.OutOfRange:
                    return Toast(SlotFeedbackEffects.None, ActionBarStrings.OUT_OF_RANGE);
                case ActionBarFeedback.InsufficientManaFlash:
                    return new ActionBarFeedbackResponse(true, SlotFeedbackEffects.RedFlash, FeedbackTextKind.None,
                        FeedbackTextTarget.None, null, true);
                case ActionBarFeedback.SilencedFlash:
                    return Toast(SlotFeedbackEffects.SilencedFlash, ActionBarStrings.SILENCED);
                case ActionBarFeedback.ServerErrorToast:
                    return Toast(SlotFeedbackEffects.None, ActionBarStrings.SERVER_ERROR);
                default:
                    return default;   // Known = false
            }
        }

        /// <summary>
        /// True when a server-result <paramref name="decision"/> (no slot index) animates <paramref name="slot"/>: a potion
        /// decision (<c>ItemId</c> set) matches every potion slot with that item; otherwise a valid <c>SkillId</c> matches
        /// every skill slot with that skill (Story 007b AC-2). Empty slots and an invalid skill never match.
        /// </summary>
        public static bool IsServerResultTarget(in ActionSlot slot, in ActionBarTapDecision decision)
        {
            if (!decision.ItemId.Equals(ItemID.None))
            {
                return slot.Kind == ActionSlotKind.Potion && slot.Id == decision.ItemId.RawValue;
            }

            return slot.Kind == ActionSlotKind.Skill && !decision.SkillId.Equals(SkillID.Invalid)
                   && slot.Id == decision.SkillId.Value;
        }

        private static ActionBarFeedbackResponse Nothing() =>
            new ActionBarFeedbackResponse(true, SlotFeedbackEffects.None, FeedbackTextKind.None, FeedbackTextTarget.None,
                null, false);

        private static ActionBarFeedbackResponse Toast(SlotFeedbackEffects effects, string text) =>
            new ActionBarFeedbackResponse(true, effects, FeedbackTextKind.Fixed, FeedbackTextTarget.Toast, text, false);
    }
}
