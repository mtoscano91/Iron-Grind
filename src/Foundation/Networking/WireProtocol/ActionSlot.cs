using System;

namespace IronGrind.Networking
{
    /// <summary>One action bar slot: a <see cref="ActionSlotKind"/> and an id (skill id or item id; 0 when Empty).</summary>
    public readonly struct ActionSlot : IEquatable<ActionSlot>
    {
        /// <summary>What the slot holds. May hold a raw out-of-range byte after decoding untrusted input.</summary>
        public readonly ActionSlotKind Kind;

        /// <summary>The skill id or item id; 0 for an Empty slot.</summary>
        public readonly uint Id;

        /// <summary>Creates a slot.</summary>
        public ActionSlot(ActionSlotKind kind, uint id)
        {
            Kind = kind;
            Id = id;
        }

        /// <summary>An empty slot (<see cref="ActionSlotKind.Empty"/>, id 0).</summary>
        public static ActionSlot Empty => default;

        /// <inheritdoc />
        public bool Equals(ActionSlot other) => Kind == other.Kind && Id == other.Id;

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is ActionSlot other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => ((int)Kind * 397) ^ (int)Id;

        /// <summary>Equality operator.</summary>
        public static bool operator ==(ActionSlot left, ActionSlot right) => left.Equals(right);

        /// <summary>Inequality operator.</summary>
        public static bool operator !=(ActionSlot left, ActionSlot right) => !left.Equals(right);

        /// <inheritdoc />
        public override string ToString() => $"ActionSlot({(byte)Kind}, {Id})";
    }
}
