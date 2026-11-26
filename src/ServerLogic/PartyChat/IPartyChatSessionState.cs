using IronGrind.Currency;

namespace IronGrind.ServerLogic.PartyChat
{
    /// <summary>
    /// The per-character Party Chat state that ends with the character's zone session (party-chat.md CR-PC-4; Party
    /// Chat Story 006 AC-3). Implemented by <see cref="PartyChatThrottle"/> and driven by
    /// <see cref="PartyChatSessionListener"/>.
    /// </summary>
    /// <remarks>Main thread only.</remarks>
    public interface IPartyChatSessionState
    {
        /// <summary>Session end (logout, TTL expiry): drops the character's chat state. No effect for an unknown character.</summary>
        /// <param name="charId">The character whose session ended.</param>
        void Release(CharacterID charId);
    }
}
