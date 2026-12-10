using IronGrind.CharacterStats;
using IronGrind.CharacterPersistence;

namespace IronGrind.ServerLogic.ZoneInstancing
{
    /// <summary>
    /// Told once per mob that <see cref="AnnouncingZoneMobRoster"/> removed from the roster (Entity Display Story 002,
    /// quick spec mob-lifecycle-messages R3). Not called for an unknown or already removed id, a foreign zone, or a
    /// zone teardown (which never calls <see cref="IZoneMobRoster.RemoveMob"/>). Tick thread only.
    /// </summary>
    public interface IZoneMobRemovalListener
    {
        /// <summary>Called right after the mob left the roster.</summary>
        /// <param name="zone">The zone the mob was removed from.</param>
        /// <param name="id">The removed mob.</param>
        void OnMobRemoved(ZoneID zone, EntityID id);
    }
}
