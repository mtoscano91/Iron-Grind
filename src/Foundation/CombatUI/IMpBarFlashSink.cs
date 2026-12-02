namespace IronGrind.CombatUI
{
    /// <summary>
    /// Flashes the HUD MP bar red (Combat UI Story 007b AC-6; combat-ui.md CR-CUI-18 <c>InsufficientMana</c>).
    /// </summary>
    /// <remarks>HUD composition implements it later; the DevHarness logs the call on screen.</remarks>
    public interface IMpBarFlashSink
    {
        /// <summary>Flashes the MP bar for <paramref name="durationMs"/> milliseconds.</summary>
        void FlashMpBar(int durationMs);
    }
}
