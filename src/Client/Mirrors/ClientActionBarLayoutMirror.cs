using System;
using IronGrind.CombatUI;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The server's action bar layout for the local player (Client State Mirror Story 007, TR-cui-010): every
    /// <see cref="ActionBarLayoutMessage"/> replaces <see cref="Layout"/> and raises <see cref="LayoutChanged"/>, also when
    /// the layout is unchanged (<see cref="LocalActionBarLayout"/> relies on it to cancel a pending send, quick spec rule 5).
    /// </summary>
    /// <remarks>
    /// <para>Before the first message <see cref="Layout"/> is <see cref="ActionBarLayout.Default"/> (empty, collapsed).
    /// The layout is kept across zone exit (the server sends one on every entry), so the mirror is not a zone exit
    /// listener. The mirror never changes the layout on its own; local edits go out through the layout sender.</para>
    /// <para>A body that is not 41 bytes is ignored and logged once. Structurally invalid slots
    /// (<see cref="ActionBarStructuralCheck.InvalidSlotMask"/>) are blanked to Empty and logged once. No allocation per
    /// message. Composition (story 012) registers <see cref="OnActionBarLayoutMessage"/> with the dispatcher. Main thread only.</para>
    /// </remarks>
    public sealed class ClientActionBarLayoutMirror : ILocalActionBarView
    {
        private const string LOG_PREFIX = "[ClientActionBarLayoutMirror]";

        private ActionBarLayout _layout = ActionBarLayout.Default;
        private bool _warnedMalformed;
        private bool _warnedInvalidSlots;

        /// <inheritdoc/>
        public ActionBarLayout Layout => _layout;

        /// <inheritdoc/>
        public event Action LayoutChanged;

        /// <summary>Handler for <see cref="ActionBarLayoutMessage.MessageTypeId"/> (41-byte body without the envelope).</summary>
        /// <param name="serverTick">The message's server tick (unused).</param>
        /// <param name="body">The layout body.</param>
        public void OnActionBarLayoutMessage(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!ActionBarLayoutMessageCodec.TryReadBody(body, out ActionBarLayout layout, out ActionBarStructuralCheck check))
            {
                if (!_warnedMalformed)
                {
                    _warnedMalformed = true;
                    Debug.LogWarning($"{LOG_PREFIX} ignoring a malformed ActionBarLayoutMessage body ({body.Length} bytes); logged once");
                }

                return;
            }

            if (check.InvalidSlotMask != 0)
            {
                layout = BlankInvalidSlots(in layout, check.InvalidSlotMask);
                if (!_warnedInvalidSlots)
                {
                    _warnedInvalidSlots = true;
                    Debug.LogWarning($"{LOG_PREFIX} blanked structurally invalid slots (mask {check.InvalidSlotMask}); logged once");
                }
            }

            _layout = layout;
            LayoutChanged?.Invoke();
        }

        private static ActionBarLayout BlankInvalidSlots(in ActionBarLayout layout, byte mask)
        {
            Span<ActionSlot> slots = stackalloc ActionSlot[ActionBarLayout.SLOT_COUNT];
            for (int i = 0; i < ActionBarLayout.SLOT_COUNT; i++)
            {
                slots[i] = (mask & (1 << i)) != 0 ? ActionSlot.Empty : layout[i];
            }

            return new ActionBarLayout(slots, layout.BarIsExpanded);
        }
    }
}
