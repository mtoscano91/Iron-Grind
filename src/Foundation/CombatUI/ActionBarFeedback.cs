namespace IronGrind.CombatUI
{
    /// <summary>
    /// What the action bar presenter shows for a tap or a server result (Combat UI Story 006; combat-ui.md CR-CUI-16 / 18,
    /// action-bar.md States). The presenter (Story 007b) maps each value to its animation and localized text.
    /// </summary>
    public enum ActionBarFeedback : byte
    {
        /// <summary>Nothing (the decision sent a request or was ignored).</summary>
        None = 0,

        /// <summary>Toast "Hold to set this slot." (empty slot).</summary>
        EmptySlotHint = 1,

        /// <summary>Lock-icon pulse + toast "Unlocks at Level {X}." (uses <see cref="ActionBarTapDecision.UnlockLevel"/>).</summary>
        LockedPulse = 2,

        /// <summary>
        /// Blocked-tap mark on the slot (dead, <c>CasterNotAlive</c>, <c>CharacterDead</c>): a 200 ms red outline. The name is
        /// historical: the slot shake was replaced by the outline (user decision 2026-12-02, action-bar.md).
        /// </summary>
        Shake = 3,

        /// <summary>Local chat line "{name} is on cooldown." (in a party; once per cooldown).</summary>
        CooldownLine = 4,

        /// <summary>2 s toast "{name} is on cooldown." (solo; once per cooldown).</summary>
        CooldownToast = 5,

        /// <summary>Toast "Select a target".</summary>
        SelectTarget = 6,

        /// <summary>Red outline + toast "No potions left." (out-of-stock tap).</summary>
        NoPotionsLeft = 7,

        /// <summary>Red outline + toast "Already at full HP.".</summary>
        FullHp = 8,

        /// <summary>Red outline + toast "Already at full MP.".</summary>
        FullMp = 9,

        /// <summary>Toast "You have no MP to restore." (<c>RejectedInvalidTarget</c>).</summary>
        NoMpToRestore = 10,

        /// <summary>Toast "Something went wrong. Try again." (<c>RejectedInvalidItem</c>, <c>ServerError</c>, bad potion data).</summary>
        SomethingWentWrong = 11,

        /// <summary>Toast "No valid target" (<c>InvalidTarget</c>).</summary>
        NoValidTarget = 12,

        /// <summary>Toast "Target out of range" (<c>OutOfRange</c>).</summary>
        OutOfRange = 13,

        /// <summary>MP bar red flash 500 ms + slot red flash 300 ms (<c>InsufficientMana</c>).</summary>
        InsufficientManaFlash = 14,

        /// <summary>Toast "Server error" (skill <c>ServerError</c> or an unknown code).</summary>
        ServerErrorToast = 15,

        /// <summary>Purple flash 300 ms + X overlay 500 ms + toast "Cannot cast while silenced" (<c>Silenced</c>).</summary>
        SilencedFlash = 16,

        /// <summary>No visible feedback (accepted result, cooldown line already written, rate limited, unknown id).</summary>
        Silent = 17,

        /// <summary>Toast "No potions left." without the red outline (server <c>RejectedNoItem</c>, action-bar.md Server rejections).</summary>
        NoPotionsLeftToast = 18,
    }
}
