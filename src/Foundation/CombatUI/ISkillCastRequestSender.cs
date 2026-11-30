using IronGrind.SkillSystem;

namespace IronGrind.CombatUI
{
    /// <summary>Sends a <c>SkillCastRequest</c> to the server on a skill slot tap (Combat UI Story 004; tap pipeline Story 006).</summary>
    public interface ISkillCastRequestSender
    {
        /// <summary>Sends a cast request for <paramref name="skillId"/> at <paramref name="targetEntityId"/>.</summary>
        void SendSkillCastRequest(SkillID skillId, uint targetEntityId);
    }
}
