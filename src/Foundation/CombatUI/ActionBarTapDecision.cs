using System;
using IronGrind.CharacterStats;
using IronGrind.SkillSystem;

namespace IronGrind.CombatUI
{
    /// <summary>The kind of outcome of a tap or a server result (Combat UI Story 006).</summary>
    public enum ActionBarTapDecisionKind : byte
    {
        /// <summary>The tap did nothing (S5–S8 while collapsed).</summary>
        Ignored = 0,

        /// <summary>No request was sent; show <see cref="ActionBarTapDecision.Feedback"/>.</summary>
        Feedback = 1,

        /// <summary>A <c>SkillCastRequest</c> was sent.</summary>
        SentSkillCast = 2,

        /// <summary>A <c>UseItemRequest</c> was sent.</summary>
        SentUseItem = 3,
    }

    /// <summary>
    /// The outcome of <see cref="ActionBarTapPipeline"/> for one tap or one server result: what was sent, or which feedback
    /// the presenter renders. Carries no strings; Story 007b localizes from <see cref="Feedback"/> + ids.
    /// </summary>
    public readonly struct ActionBarTapDecision : IEquatable<ActionBarTapDecision>
    {
        /// <summary>What happened.</summary>
        public readonly ActionBarTapDecisionKind Kind;

        /// <summary>The feedback to show; <see cref="ActionBarFeedback.None"/> unless <see cref="Kind"/> is Feedback.</summary>
        public readonly ActionBarFeedback Feedback;

        /// <summary>The skill concerned ("{name}" in the cooldown line), or <see cref="SkillID.Invalid"/>.</summary>
        public readonly SkillID SkillId;

        /// <summary>The potion concerned ("{name}" in the cooldown line), or <see cref="ItemID.None"/>.</summary>
        public readonly ItemID ItemId;

        /// <summary>The unlock level for <see cref="ActionBarFeedback.LockedPulse"/>; 0 otherwise.</summary>
        public readonly int UnlockLevel;

        /// <summary>Creates a decision.</summary>
        public ActionBarTapDecision(ActionBarTapDecisionKind kind, ActionBarFeedback feedback, SkillID skillId,
            ItemID itemId, int unlockLevel)
        {
            Kind = kind;
            Feedback = feedback;
            SkillId = skillId;
            ItemId = itemId;
            UnlockLevel = unlockLevel;
        }

        /// <summary>A tap that did nothing.</summary>
        public static ActionBarTapDecision Ignored =>
            new ActionBarTapDecision(ActionBarTapDecisionKind.Ignored, ActionBarFeedback.None, SkillID.Invalid, ItemID.None, 0);

        /// <inheritdoc/>
        public bool Equals(ActionBarTapDecision other) =>
            Kind == other.Kind && Feedback == other.Feedback && SkillId.Equals(other.SkillId)
            && ItemId.Equals(other.ItemId) && UnlockLevel == other.UnlockLevel;

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is ActionBarTapDecision other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind;
                hash = (hash * 397) ^ (int)Feedback;
                hash = (hash * 397) ^ SkillId.GetHashCode();
                hash = (hash * 397) ^ ItemId.GetHashCode();
                return (hash * 397) ^ UnlockLevel;
            }
        }

        /// <inheritdoc/>
        public override string ToString() =>
            $"{Kind} {Feedback} skill {SkillId.Value} item {ItemId.RawValue} level {UnlockLevel}";
    }
}
