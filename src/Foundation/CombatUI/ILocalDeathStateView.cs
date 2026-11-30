using System;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Read-only view of the local player's zone session death state for the action bar (Combat UI Story 004).
    /// </summary>
    public interface ILocalDeathStateView
    {
        /// <summary>True while the zone session state is Dead or Respawning; the whole bar is Disabled.</summary>
        bool IsDeadOrRespawning { get; }

        /// <summary>Raised after <see cref="IsDeadOrRespawning"/> changed.</summary>
        event Action DeathStateChanged;
    }
}
