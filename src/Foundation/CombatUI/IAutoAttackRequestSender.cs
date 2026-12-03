namespace IronGrind.CombatUI
{
    /// <summary>Sends a <c>SetAutoAttack</c> request (existing message 0xE050, R-OD reliable) on a toggle tap (Combat UI Story 009).</summary>
    public interface IAutoAttackRequestSender
    {
        /// <summary>Sends <c>SetAutoAttack</c> with the toggle's new value.</summary>
        void SendSetAutoAttack(bool enabled);
    }
}
