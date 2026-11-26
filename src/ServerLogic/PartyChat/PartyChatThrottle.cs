using System;
using System.Collections.Generic;
using IronGrind.Currency;

namespace IronGrind.ServerLogic.PartyChat
{
    /// <summary>
    /// Per-character true sliding-window party chat throttle (party-chat.md CR-PC-4, EC-PC-5, AC-PC-8, AC-PC-12;
    /// TR-pc-003; Party Chat Story 003).
    /// <para>
    /// A character may relay at most <see cref="RateMax"/> messages in any window of <see cref="WindowSeconds"/>.
    /// Only a relayed message consumes a slot: checking (<see cref="IsThrottled"/>) and recording
    /// (<see cref="RecordRelay"/>) are separate calls, so a rejected or throttled request never counts. Each
    /// character has a ring buffer of up to <see cref="RateMax"/> server timestamps; the oldest slot is the one
    /// that decides, and a timestamp exactly <see cref="WindowSeconds"/> old no longer counts.
    /// </para>
    /// <para>
    /// State is keyed by CharacterID, so it survives Ghost and reconnect, and is ephemeral across a server restart.
    /// <see cref="Release"/> is wired to session end (TTL expiry / logout, not Ghost) by Story 006. Time comes only
    /// from the injected clock, which is assumed non-decreasing. Not thread-safe and needs no locking: ADR-014
    /// processes requests on the server tick one at a time in arrival order. Memory is bounded at
    /// <see cref="RateMax"/> doubles per tracked character; nothing allocates after a character's first record.
    /// </para>
    /// </summary>
    public sealed class PartyChatThrottle : IPartyChatSessionState
    {
        /// <summary>Default PARTY_CHAT_RATE_MAX: relays allowed per window.</summary>
        public const int PARTY_CHAT_RATE_MAX_DEFAULT = 5;

        /// <summary>Lowest accepted RateMax (TK-PC-3).</summary>
        public const int PARTY_CHAT_RATE_MAX_MIN = 2;

        /// <summary>Highest accepted RateMax (TK-PC-3).</summary>
        public const int PARTY_CHAT_RATE_MAX_MAX = 10;

        /// <summary>Default PARTY_CHAT_RATE_WINDOW_SECONDS: window length in seconds.</summary>
        public const double PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT = 10.0;

        /// <summary>Shortest accepted window in seconds (TK-PC-4).</summary>
        public const double PARTY_CHAT_RATE_WINDOW_SECONDS_MIN = 5.0;

        /// <summary>Longest accepted window in seconds (TK-PC-4).</summary>
        public const double PARTY_CHAT_RATE_WINDOW_SECONDS_MAX = 30.0;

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

        /// <summary>Creates the throttle.</summary>
        /// <param name="clockSeconds">Server seconds clock, assumed non-decreasing. Must not be null.</param>
        /// <param name="rateMax">Relays allowed per window, within [2, 10].</param>
        /// <param name="windowSeconds">Window length in seconds, finite and within [5, 30].</param>
        /// <exception cref="ArgumentNullException"><paramref name="clockSeconds"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="rateMax"/> or <paramref name="windowSeconds"/> is outside its safe range, or the window is NaN or infinite.
        /// </exception>
        public PartyChatThrottle(Func<double> clockSeconds, int rateMax, double windowSeconds)
        {
            _clockSeconds = clockSeconds ?? throw new ArgumentNullException(nameof(clockSeconds));
            if (rateMax < PARTY_CHAT_RATE_MAX_MIN || rateMax > PARTY_CHAT_RATE_MAX_MAX)
            {
                throw new ArgumentOutOfRangeException(nameof(rateMax), rateMax,
                    "Rate max must be within [" + PARTY_CHAT_RATE_MAX_MIN + ", " + PARTY_CHAT_RATE_MAX_MAX + "].");
            }

            if (double.IsNaN(windowSeconds) || double.IsInfinity(windowSeconds)
                || windowSeconds < PARTY_CHAT_RATE_WINDOW_SECONDS_MIN
                || windowSeconds > PARTY_CHAT_RATE_WINDOW_SECONDS_MAX)
            {
                throw new ArgumentOutOfRangeException(nameof(windowSeconds), windowSeconds,
                    "Window must be finite and within [" + PARTY_CHAT_RATE_WINDOW_SECONDS_MIN + ", "
                    + PARTY_CHAT_RATE_WINDOW_SECONDS_MAX + "] seconds.");
            }

            RateMax = rateMax;
            WindowSeconds = windowSeconds;
        }

        /// <summary>Relays allowed per window.</summary>
        public int RateMax { get; }

        /// <summary>Window length in seconds.</summary>
        public double WindowSeconds { get; }

        /// <summary>Number of characters that currently hold a buffer.</summary>
        public int TrackedCharacterCount => _byCharacter.Count;

        /// <summary>
        /// True when the character already has <see cref="RateMax"/> relays inside the window ending now. Reads the
        /// clock, never records and never allocates. An unknown character is not throttled.
        /// </summary>
        /// <param name="charId">The sending character.</param>
        public bool IsThrottled(CharacterID charId)
        {
            if (!_byCharacter.TryGetValue(charId, out RingBuffer buffer) || buffer.Count < RateMax)
            {
                return false;
            }

            // The buffer is full, so Stamps[Next] is the oldest relay.
            return _clockSeconds() - buffer.Stamps[buffer.Next] < WindowSeconds;
        }

        /// <summary>
        /// Records one relayed message at the current clock time, evicting the oldest stamp when full. Call only
        /// after a successful relay. Allocates the character's buffer on its first record.
        /// <para>
        /// Does not enforce the limit itself: called while <see cref="IsThrottled"/> is true, it still evicts the
        /// oldest stamp, which ends the throttle early. The relay checks <see cref="IsThrottled"/> first (Story 004).
        /// </para>
        /// </summary>
        /// <param name="charId">The sending character.</param>
        public void RecordRelay(CharacterID charId)
        {
            if (!_byCharacter.TryGetValue(charId, out RingBuffer buffer))
            {
                buffer = new RingBuffer(RateMax);
                _byCharacter.Add(charId, buffer);
            }

            buffer.Stamps[buffer.Next] = _clockSeconds();
            buffer.Next = (buffer.Next + 1) % RateMax;
            if (buffer.Count < RateMax)
            {
                buffer.Count++;
            }
        }

        /// <summary>Drops the character's buffer (session end). An unknown character is a no-op.</summary>
        /// <param name="charId">The character.</param>
        public void Release(CharacterID charId)
        {
            _byCharacter.Remove(charId);
        }
    }
}
