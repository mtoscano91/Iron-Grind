using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>
    /// The server-side, per-character holder of the in-memory action bar layout for the session
    /// (Combat UI Story 002; quick spec action-bar-layout-save-2026-11-30 rules 2-3).
    /// Character Persistence writes it at load step 5b and reads it at every save; Story 003 changes it
    /// when the client sends <c>SetActionBarLayout</c>.
    /// </summary>
    /// <remarks>Tick thread only: implementations take no lock. Saves read it in their synchronous (tick-thread) prefix.</remarks>
    public interface IActionBarLayoutStore
    {
        /// <summary>Finds a character's layout.</summary>
        /// <param name="id">The character.</param>
        /// <param name="layout">The layout when found; default otherwise.</param>
        /// <returns>True when the character has an entry.</returns>
        bool TryGet(CharacterID id, out ActionBarLayout layout);

        /// <summary>Stores or replaces a character's layout.</summary>
        /// <param name="id">The character.</param>
        /// <param name="layout">The layout to hold.</param>
        void Set(CharacterID id, ActionBarLayout layout);

        /// <summary>Removes a character's entry (session release).</summary>
        /// <param name="id">The character.</param>
        /// <returns>True when an entry existed.</returns>
        bool Remove(CharacterID id);
    }
}
