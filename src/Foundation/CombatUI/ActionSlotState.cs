using System;
using System.Globalization;
using IronGrind.Networking;

namespace IronGrind.CombatUI
{
    /// <summary>
    /// Derived state of one action bar slot for one frame (Combat UI Story 004). Immutable, allocation-free.
    /// Produced by <see cref="ActionSlotStateModel"/>.
    /// </summary>
    public readonly struct ActionSlotState : IEquatable<ActionSlotState>
    {
        /// <summary>The layout slot this state describes.</summary>
        public readonly ActionSlot Slot;

        /// <summary>The state to draw and to gate taps with. <see cref="ActionSlotVisualState.Disabled"/> while dead.</summary>
        public readonly ActionSlotVisualState State;

        /// <summary>The state ignoring death, so the bar returns to it when the player is Alive again.</summary>
        public readonly ActionSlotVisualState BaseState;

        /// <summary>Cooldown overlay fraction in [0, 1]; 0 means no overlay.</summary>
        public readonly float Fraction;

        /// <summary>Whole seconds left for the countdown label; 0 means hidden. Always 0 when <see cref="Fraction"/> is 0.</summary>
        public readonly int CountdownSeconds;

        /// <summary>True when the F-CUI-1 wrap guard tripped (EC-CUI-8). The model is pure; the caller logs.</summary>
        public readonly bool WrapWarning;

        /// <summary>Creates a slot state.</summary>
        public ActionSlotState(ActionSlot slot, ActionSlotVisualState state, ActionSlotVisualState baseState,
            float fraction, int countdownSeconds, bool wrapWarning)
        {
            Slot = slot;
            State = state;
            BaseState = baseState;
            Fraction = fraction;
            CountdownSeconds = countdownSeconds;
            WrapWarning = wrapWarning;
        }

        /// <inheritdoc />
        public bool Equals(ActionSlotState other) =>
            Slot == other.Slot && State == other.State && BaseState == other.BaseState
            && Fraction.Equals(other.Fraction) && CountdownSeconds == other.CountdownSeconds
            && WrapWarning == other.WrapWarning;

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is ActionSlotState other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() =>
            HashCode.Combine(Slot, State, BaseState, Fraction == 0f ? 0f : Fraction, CountdownSeconds, WrapWarning);

        /// <summary>Equality operator.</summary>
        public static bool operator ==(ActionSlotState left, ActionSlotState right) => left.Equals(right);

        /// <summary>Inequality operator.</summary>
        public static bool operator !=(ActionSlotState left, ActionSlotState right) => !left.Equals(right);

        /// <inheritdoc />
        public override string ToString() =>
            $"ActionSlotState({Slot}, {State}, base {BaseState}, fraction {Fraction.ToString(CultureInfo.InvariantCulture)}, {CountdownSeconds}s, wrap {WrapWarning})";
    }
}
