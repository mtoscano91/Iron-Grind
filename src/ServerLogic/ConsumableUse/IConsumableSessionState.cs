using IronGrind.Currency;

namespace IronGrind.ServerLogic.ConsumableUse
{
    /// <summary>
    /// The per-character Consumable Use state that follows the zone's player lifecycle (consumable-use-system.md
    /// Rule 5.13, EC-9; epic D3; Consumable Use Story 005). Implemented by <see cref="ConsumableUseService"/> and
    /// driven by <see cref="ConsumableSessionListener"/>.
    /// </summary>
    /// <remarks>Main thread only.</remarks>
    public interface IConsumableSessionState
    {
        /// <summary>
        /// Zone entry, same-zone reconnect or revert to ghost: resets the character's HP and MP cooldowns to 0 and
        /// clears its UseItem dedup entries. No effect for an unknown character.
        /// </summary>
        /// <param name="charId">The character whose session (re)started.</param>
        void NotifySessionStarted(CharacterID charId);

        /// <summary>Session end (logout, TTL expiry): drops all of the character's state. No effect for an unknown character.</summary>
        /// <param name="charId">The character whose session ended.</param>
        void NotifySessionEnded(CharacterID charId);
    }
}
