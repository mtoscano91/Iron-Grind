using System;

namespace IronGrind.SkillSystem
{
    /// <summary>
    /// Read-only view of the authored skill roster for code that cannot reference <c>ServerLogic</c> (ADR-012; Client
    /// State Mirror Story 005). The server's <c>SkillDatabase</c> implements it from its <c>SkillDefinition</c>s, so the
    /// skill data stays in one copy.
    /// </summary>
    public interface ISkillCatalog
    {
        /// <summary>Finds a skill by id; false (and a default entry) for an invalid or unknown id.</summary>
        /// <param name="id">The skill id.</param>
        /// <param name="entry">The client-facing fields of the skill when found.</param>
        /// <returns>True when found.</returns>
        bool TryGetSkill(SkillID id, out SkillCatalogEntry entry);
    }

    /// <summary>
    /// The fields of one skill that the client needs: name, unlock level, cooldown length and target constraint
    /// (combat-ui.md CR-CUI-12 caption, CR-CUI-14 "Unlocks at Level [X]"; Client State Mirror Story 005).
    /// </summary>
    public readonly struct SkillCatalogEntry : IEquatable<SkillCatalogEntry>
    {
        /// <summary>The skill id.</summary>
        public readonly SkillID Id;

        /// <summary>The display name as authored.</summary>
        public readonly string DisplayName;

        /// <summary>The character level at which the skill unlocks.</summary>
        public readonly int UnlockLevel;

        /// <summary>The cooldown length in server ticks; 0 when the skill has no cooldown.</summary>
        public readonly int CooldownTicks;

        /// <summary>Who the skill may target.</summary>
        public readonly TargetConstraint TargetConstraint;

        /// <summary>Initializes a new <see cref="SkillCatalogEntry"/>.</summary>
        /// <param name="id">The skill id.</param>
        /// <param name="displayName">The display name.</param>
        /// <param name="unlockLevel">The unlock level.</param>
        /// <param name="cooldownTicks">The cooldown length in ticks.</param>
        /// <param name="targetConstraint">The target constraint.</param>
        public SkillCatalogEntry(SkillID id, string displayName, int unlockLevel, int cooldownTicks,
            TargetConstraint targetConstraint)
        {
            Id = id;
            DisplayName = displayName;
            UnlockLevel = unlockLevel;
            CooldownTicks = cooldownTicks;
            TargetConstraint = targetConstraint;
        }

        /// <inheritdoc/>
        public bool Equals(SkillCatalogEntry other)
            => Id == other.Id && string.Equals(DisplayName, other.DisplayName, StringComparison.Ordinal)
               && UnlockLevel == other.UnlockLevel && CooldownTicks == other.CooldownTicks
               && TargetConstraint == other.TargetConstraint;

        /// <inheritdoc/>
        public override bool Equals(object obj) => obj is SkillCatalogEntry other && Equals(other);

        /// <inheritdoc/>
        public override int GetHashCode() => (Id.GetHashCode() * 397) ^ UnlockLevel;

        /// <summary>Returns true if both entries have identical field values.</summary>
        public static bool operator ==(SkillCatalogEntry left, SkillCatalogEntry right) => left.Equals(right);

        /// <summary>Returns true if the entries differ in any field.</summary>
        public static bool operator !=(SkillCatalogEntry left, SkillCatalogEntry right) => !left.Equals(right);

        /// <inheritdoc/>
        public override string ToString()
            => $"SkillCatalogEntry({Id}, \"{DisplayName}\", Lv {UnlockLevel}, {CooldownTicks} ticks, {TargetConstraint})";
    }
}
