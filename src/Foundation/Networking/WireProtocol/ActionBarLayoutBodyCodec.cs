using System;
using System.Buffers.Binary;

namespace IronGrind.Networking
{
    /// <summary>
    /// The single 41-byte <see cref="ActionBarLayout"/> body encoding, shared by both wire messages and the record
    /// column: 8 x { kind byte, id uint32 LE } then one flag byte (0/1). Never throws on decode and never reads past
    /// the buffer.
    /// </summary>
    /// <remarks>
    /// <b>Raw out-of-range values:</b> decode is lenient on content and strict on length. An out-of-range kind byte
    /// is kept in <see cref="ActionSlot.Kind"/> (a byte enum holds any value). A flag byte above 1 is reported via
    /// <see cref="ActionBarStructuralCheck.FlagInvalid"/>; <see cref="ActionBarLayout.BarIsExpanded"/> is true only
    /// for exactly 1. The caller blanks the slots in <see cref="ActionBarStructuralCheck.InvalidSlotMask"/>.
    /// </remarks>
    public static class ActionBarLayoutBodyCodec
    {
        private const int SLOT_STRIDE = 5;
        private const byte MAX_KIND = (byte)ActionSlotKind.Potion;

        /// <summary>Writes the 41-byte body at offset 0; returns 41.</summary>
        /// <exception cref="ArgumentException">The destination is shorter than 41 bytes (nothing is written).</exception>
        public static int Write(Span<byte> destination, in ActionBarLayout layout)
        {
            if (destination.Length < ActionBarLayout.BODY_SIZE)
            {
                throw new ArgumentException("The destination must hold at least 41 bytes.", nameof(destination));
            }

            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                ActionSlot slot = layout[i];
                destination[i * SLOT_STRIDE] = (byte)slot.Kind;
                BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(i * SLOT_STRIDE + 1, 4), slot.Id);
            }

            destination[ActionBarLayout.SLOT_COUNT * SLOT_STRIDE] = layout.BarIsExpanded ? (byte)1 : (byte)0;
            return ActionBarLayout.BODY_SIZE;
        }

        /// <summary>
        /// Decodes a body. Returns false only when the length is not exactly 41. Content is not rejected; use
        /// <paramref name="check"/> (or <see cref="CheckSlots"/>) for the structural verdict.
        /// </summary>
        public static bool TryDecode(ReadOnlySpan<byte> body, out ActionBarLayout layout, out ActionBarStructuralCheck check)
        {
            layout = default;
            check = default;
            if (body.Length != ActionBarLayout.BODY_SIZE)
            {
                return false;
            }

            Span<ActionSlot> slots = stackalloc ActionSlot[ActionBarLayout.SLOT_COUNT];
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                slots[i] = new ActionSlot((ActionSlotKind)body[i * SLOT_STRIDE],
                    BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(i * SLOT_STRIDE + 1, 4)));
            }

            byte flag = body[ActionBarLayout.SLOT_COUNT * SLOT_STRIDE];
            layout = new ActionBarLayout(slots, flag == 1);
            check = new ActionBarStructuralCheck(CheckSlots(in layout), flag > 1);
            return true;
        }

        /// <summary>Decodes a body when the structural verdict is not needed. Same length rule as the other overload.</summary>
        public static bool TryDecode(ReadOnlySpan<byte> body, out ActionBarLayout layout) =>
            TryDecode(body, out layout, out _);

        /// <summary>
        /// Registry-free per-slot structural check: kind above Potion, or Empty with a non-zero id. Returns a bitmask
        /// (bit i = slot i invalid).
        /// </summary>
        public static byte CheckSlots(in ActionBarLayout layout)
        {
            byte mask = 0;
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                ActionSlot slot = layout[i];
                bool bad = (byte)slot.Kind > MAX_KIND || (slot.Kind == ActionSlotKind.Empty && slot.Id != 0);
                if (bad)
                {
                    mask |= (byte)(1 << i);
                }
            }

            return mask;
        }
    }
}
