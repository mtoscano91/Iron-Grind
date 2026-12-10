using IronGrind.CharacterStats;

namespace IronGrind.ServerLogic.EnemyAI
{
    /// <summary>
    /// Read view of a mob's current facing (Entity Display Story 002: the facing carried by <c>MobEnteredZone</c>).
    /// Implemented by <see cref="MobRuntimeStore"/>. Tick thread only.
    /// </summary>
    public interface IMobFacingSource
    {
        /// <summary>Gets the mob's facing in tenths of a degree, as stored (not range-checked).</summary>
        /// <param name="id">The mob.</param>
        /// <param name="facingAngle">The facing, or 0 when the mob is unknown.</param>
        /// <returns>False when the mob has no runtime entry (unknown, or not seeded).</returns>
        bool TryGetFacing(EntityID id, out short facingAngle);
    }
}
