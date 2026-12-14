using System;

namespace IronGrind.CombatUI
{
    /// <summary>Result of one tap on the auto-attack toggle (Combat UI Story 009).</summary>
    public enum AutoAttackTapOutcome : byte
    {
        /// <summary>The flag went OFF to ON and <c>SetAutoAttack(true)</c> was sent.</summary>
        TurnedOn = 0,

        /// <summary>The flag went ON to OFF and <c>SetAutoAttack(false)</c> was sent.</summary>
        TurnedOff = 1,

        /// <summary>Dead or respawning: nothing sent, flag unchanged (red outline feedback).</summary>
        BlockedDead = 2,
    }

    /// <summary>What the toggle looks like (Combat UI Story 009 AC-2).</summary>
    public enum AutoAttackToggleVisual : byte
    {
        /// <summary>OFF: outline sword on the dark panel.</summary>
        Off = 0,

        /// <summary>ON, idle: filled sword, gold border.</summary>
        OnIdle = 1,

        /// <summary>ON and in combat: as <see cref="OnIdle"/>, pulsing on each beat.</summary>
        OnCombat = 2,

        /// <summary>ON and prohibited: filled sword, Ash border and a diamond mark.</summary>
        OnProhibited = 3,

        /// <summary>ON with no target (user decision 2026-12-14): filled sword, dimmed gold border. The next target is attacked.</summary>
        OnNoTarget = 4,
    }

    /// <summary>
    /// The client-owned auto-attack ON / OFF flag (Combat UI Story 009 AC-7). A tap flips it and sends one
    /// <c>SetAutoAttack(newValue)</c>; the flag starts OFF. Pure logic, no engine types.
    /// </summary>
    public sealed class AutoAttackToggleModel
    {
        private readonly IAutoAttackRequestSender _sender;

        /// <summary>Creates the model.</summary>
        /// <exception cref="ArgumentNullException"><paramref name="sender"/> is null.</exception>
        public AutoAttackToggleModel(IAutoAttackRequestSender sender)
        {
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        }

        /// <summary>The client's own ON / OFF flag.</summary>
        public bool IsOn { get; private set; }

        /// <summary>
        /// Handles one tap. While <paramref name="deadOrRespawning"/> nothing is sent and the flag stays; otherwise the
        /// flag flips and exactly one <c>SetAutoAttack</c> goes out.
        /// </summary>
        public AutoAttackTapOutcome Tap(bool deadOrRespawning)
        {
            if (deadOrRespawning)
            {
                return AutoAttackTapOutcome.BlockedDead;
            }

            IsOn = !IsOn;
            _sender.SendSetAutoAttack(IsOn);
            return IsOn ? AutoAttackTapOutcome.TurnedOn : AutoAttackTapOutcome.TurnedOff;
        }

        /// <summary>
        /// Derives the look. OFF ignores the view; ON + prohibited beats no target, which beats ON + combat (the combat flag
        /// can trail the target's death by one server sample).
        /// </summary>
        /// <param name="isOn">The client's ON / OFF flag.</param>
        /// <param name="inCombat">True in COMBAT_ACTIVE.</param>
        /// <param name="prohibited">True while auto-attack is prohibited.</param>
        /// <param name="hasTarget">True while a hostile target is selected.</param>
        public static AutoAttackToggleVisual Resolve(bool isOn, bool inCombat, bool prohibited, bool hasTarget = true)
        {
            if (!isOn)
            {
                return AutoAttackToggleVisual.Off;
            }

            if (prohibited)
            {
                return AutoAttackToggleVisual.OnProhibited;
            }

            if (!hasTarget)
            {
                return AutoAttackToggleVisual.OnNoTarget;
            }

            return inCombat ? AutoAttackToggleVisual.OnCombat : AutoAttackToggleVisual.OnIdle;
        }
    }
}
