using System;
using System.Collections.Generic;
using IronGrind.Currency;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>
    /// Per-character sliding one-second window for <c>SetActionBarLayout</c> (quick spec action-bar-layout-save-2026-11-30
    /// rule 4; Combat UI Story 003). A character may send at most <see cref="MaxPerWindow"/> messages in any window of
    /// <see cref="WINDOW_SECONDS"/>; extras are dropped silently by the caller. Same ring-buffer shape as the Party Chat
    /// throttle, except that <see cref="TryAcquire"/> checks and records in one call: every received message counts,
    /// including one later found malformed. A stamp exactly one window old no longer counts.
    /// </summary>
    /// <remarks>
    /// Keyed by character, so the window carries across a reconnect; <see cref="Release"/> drops it at session release.
    /// Time comes only from the injected clock, assumed non-decreasing. Tick thread only; not thread-safe. Allocates one
    /// buffer of <see cref="MaxPerWindow"/> doubles on a character's first message, nothing afterwards.
    /// </remarks>
    public sealed class ActionBarLayoutRateLimiter
    {
        /// <summary>Server config: most <c>SetActionBarLayout</c> messages accepted per character per second.</summary>
        public const int LAYOUT_MESSAGES_PER_SECOND_MAX = 4;

        /// <summary>Window length in seconds.</summary>
        public const double WINDOW_SECONDS = 1.0;

        private sealed class RingBuffer
        {
            public readonly double[] Stamps;
            public int Next;
            public int Count;

            public RingBuffer(int capacity)
            {
                Stamps = new double[capacity];
            }
        }

        private readonly Func<double> _clockSeconds;
        private readonly Dictionary<CharacterID, RingBuffer> _byCharacter = new Dictionary<CharacterID, RingBuffer>();

        /// <summary>Creates the limiter.</summary>
        /// <param name="clockSeconds">Server seconds clock, assumed non-decreasing.</param>
        /// <param name="maxPerWindow">Messages allowed per window; at least 1 (default <see cref="LAYOUT_MESSAGES_PER_SECOND_MAX"/>).</param>
        /// <exception cref="ArgumentNullException"><paramref name="clockSeconds"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPerWindow"/> is below 1.</exception>
        public ActionBarLayoutRateLimiter(Func<double> clockSeconds, int maxPerWindow = LAYOUT_MESSAGES_PER_SECOND_MAX)
        {
            _clockSeconds = clockSeconds ?? throw new ArgumentNullException(nameof(clockSeconds));
            if (maxPerWindow < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxPerWindow), maxPerWindow, "Must be at least 1.");
            }

            MaxPerWindow = maxPerWindow;
        }

        /// <summary>Messages allowed per window.</summary>
        public int MaxPerWindow { get; }

        /// <summary>Number of characters that hold a window.</summary>
        public int TrackedCharacterCount => _byCharacter.Count;

        /// <summary>
        /// True and records the message when the character has fewer than <see cref="MaxPerWindow"/> messages in the
        /// window ending now; false (nothing recorded) otherwise.
        /// </summary>
        /// <param name="character">The sending character.</param>
        public bool TryAcquire(CharacterID character)
        {
            double now = _clockSeconds();
            if (!_byCharacter.TryGetValue(character, out RingBuffer buffer))
            {
                buffer = new RingBuffer(MaxPerWindow);
                _byCharacter.Add(character, buffer);
            }
            else if (buffer.Count == MaxPerWindow && now - buffer.Stamps[buffer.Next] < WINDOW_SECONDS)
            {
                // Full, and the oldest stamp (Stamps[Next]) is still inside the window.
                return false;
            }

            buffer.Stamps[buffer.Next] = now;
            buffer.Next = (buffer.Next + 1) % MaxPerWindow;
            if (buffer.Count < MaxPerWindow)
            {
                buffer.Count++;
            }

            return true;
        }

        /// <summary>Drops the character's window (session release). An unknown character is a no-op.</summary>
        /// <param name="character">The character.</param>
        public void Release(CharacterID character)
        {
            _byCharacter.Remove(character);
        }
    }
}
