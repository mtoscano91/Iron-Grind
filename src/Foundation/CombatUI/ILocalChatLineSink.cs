namespace IronGrind.CombatUI
{
    /// <summary>
    /// Writes a local-only line into the chat history (Combat UI Story 007b AC-6; action-bar.md States → Blocked taps:
    /// "{name} is on cooldown." once per cooldown in a party). Nothing is sent to the server.
    /// </summary>
    /// <remarks>The chat panel implements it later (OQ-PCP-1); the DevHarness logs the line on screen.</remarks>
    public interface ILocalChatLineSink
    {
        /// <summary>Adds <paramref name="text"/> as a local line.</summary>
        void AddLocalLine(string text);
    }
}
