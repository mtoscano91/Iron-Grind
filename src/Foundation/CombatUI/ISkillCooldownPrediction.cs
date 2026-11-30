using IronGrind.SkillSystem;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Writes the optimistic skill cooldown (CR-CUI-17) and undoes it on a rejection (CR-CUI-18) — Combat UI Story 006.
    /// Implemented by the Client State Mirror, which feeds <see cref="ILocalSkillStateView"/>.
    /// </summary>
    public interface ISkillCooldownPrediction
    {
        /// <summary>Shows <paramref name="skillId"/> on cooldown until <paramref name="expiryTick"/> (client tick) until the server answers.</summary>
        void Predict(SkillID skillId, uint expiryTick);

        /// <summary>Restores the cooldown state <paramref name="skillId"/> had before its last <see cref="Predict"/>.</summary>
        void Revert(SkillID skillId);
    }
}
