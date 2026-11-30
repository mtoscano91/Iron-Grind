using System;

namespace IronGrind.Networking
{
    /// <summary>
    /// The saved action bar layout (Combat UI Story 001; quick spec <c>action-bar-layout-save-2026-11-30.md</c>):
    /// eight slots (index 0-3 = S1-S4, 4-7 = S5-S8) plus the bar-expanded flag. Immutable, allocation-free.
    /// The same 41-byte body is used on the wire (<see cref="SetActionBarLayout"/>, <see cref="ActionBarLayoutMessage"/>)
    /// and in the character record column; see <see cref="ActionBarLayoutBodyCodec"/>.
    /// </summary>
    public readonly struct ActionBarLayout : IEquatable<ActionBarLayout>
    {
        /// <summary>Number of slots.</summary>
        public const int SLOT_COUNT = 8;

        /// <summary>Encoded body size: 8 x (1 kind + 4 id) + 1 flag = 41 bytes.</summary>
        public const int BODY_SIZE = SLOT_COUNT * 5 + 1;

        private readonly ActionSlot _s0, _s1, _s2, _s3, _s4, _s5, _s6, _s7;

        /// <summary>True when the second row (S5-S8) is expanded.</summary>
        public readonly bool BarIsExpanded;

        /// <summary>Creates a layout from eight slots.</summary>
        public ActionBarLayout(ActionSlot s0, ActionSlot s1, ActionSlot s2, ActionSlot s3,
            ActionSlot s4, ActionSlot s5, ActionSlot s6, ActionSlot s7, bool barIsExpanded)
        {
            _s0 = s0; _s1 = s1; _s2 = s2; _s3 = s3; _s4 = s4; _s5 = s5; _s6 = s6; _s7 = s7;
            BarIsExpanded = barIsExpanded;
        }

        /// <summary>
        /// Creates a layout from a span of exactly <see cref="SLOT_COUNT"/> slots. <see cref="ActionBarLayoutBodyCodec"/>
        /// always passes exactly 8, so this throw is unreachable from decode (keep it that way: decode never throws).
        /// </summary>
        /// <exception cref="ArgumentException">The span length is not 8.</exception>
        public ActionBarLayout(ReadOnlySpan<ActionSlot> slots, bool barIsExpanded)
        {
            if (slots.Length != SLOT_COUNT)
            {
                throw new ArgumentException("Exactly 8 slots are required.", nameof(slots));
            }

            _s0 = slots[0]; _s1 = slots[1]; _s2 = slots[2]; _s3 = slots[3];
            _s4 = slots[4]; _s5 = slots[5]; _s6 = slots[6]; _s7 = slots[7];
            BarIsExpanded = barIsExpanded;
        }

        /// <summary>All slots Empty, collapsed.</summary>
        public static ActionBarLayout Default => default;

        /// <summary>The slot at <paramref name="index"/> (0-7).</summary>
        /// <exception cref="ArgumentOutOfRangeException">Index outside 0-7.</exception>
        public ActionSlot this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return _s0;
                    case 1: return _s1;
                    case 2: return _s2;
                    case 3: return _s3;
                    case 4: return _s4;
                    case 5: return _s5;
                    case 6: return _s6;
                    case 7: return _s7;
                    default: throw new ArgumentOutOfRangeException(nameof(index));
                }
            }
        }

        /// <inheritdoc />
        public bool Equals(ActionBarLayout other) =>
            BarIsExpanded == other.BarIsExpanded
            && _s0 == other._s0 && _s1 == other._s1 && _s2 == other._s2 && _s3 == other._s3
            && _s4 == other._s4 && _s5 == other._s5 && _s6 == other._s6 && _s7 == other._s7;

        /// <inheritdoc />
        public override bool Equals(object obj) => obj is ActionBarLayout other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            var h = new HashCode();
            for (int i = 0; i < SLOT_COUNT; i++)
            {
                h.Add(this[i]);
            }

            h.Add(BarIsExpanded);
            return h.ToHashCode();
        }

        /// <summary>Equality operator.</summary>
        public static bool operator ==(ActionBarLayout left, ActionBarLayout right) => left.Equals(right);

        /// <summary>Inequality operator.</summary>
        public static bool operator !=(ActionBarLayout left, ActionBarLayout right) => !left.Equals(right);
    }
}
