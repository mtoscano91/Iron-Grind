using IronGrind.SkillSystem;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Read-only view of the local player's skill state for the action bar (Combat UI Story 004). The client has no
    /// <c>SkillDefinition</c> (it is server logic), so the cooldown length is part of this view.
    /// </summary>
    public interface ILocalSkillStateView
    {
        /// <summary>True when the local player has unlocked <paramref name="skillId"/>.</summary>
        bool IsUnlocked(SkillID skillId);

        /// <summary>
        /// False until this zone session's <c>SkillCooldownSnapshot</c> arrived, or a <c>SkillCooldownUpdate</c> / optimistic
        /// cooldown for <paramref name="skillId"/> was recorded (CR-CUI-20, EC-CUI-4). While false the slot is Ready.
        /// </summary>
        bool HasCooldownData(SkillID skillId);

        /// <summary>The absolute server tick at which the cooldown of <paramref name="skillId"/> ends (CR-SK-12).</summary>
        uint GetCooldownExpiryTick(SkillID skillId);

        /// <summary>The full cooldown length of <paramref name="skillId"/> in ticks; 0 when it has no cooldown.</summary>
        int GetCooldownTicks(SkillID skillId);

        /// <summary>The character level at which <paramref name="skillId"/> unlocks ("Unlocks at Level {X}", CR-CUI-14; Story 006).</summary>
        int GetUnlockLevel(SkillID skillId);

        /// <summary>Who <paramref name="skillId"/> may target (CR-CUI-16 checks 5–6; Story 006).</summary>
        TargetConstraint GetTargetConstraint(SkillID skillId);
    }
}
