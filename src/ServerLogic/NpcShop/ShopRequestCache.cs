using System;
using System.Collections.Generic;
using IronGrind.Currency;
using UnityEngine;

namespace IronGrind.ServerLogic.NpcShop
{
    /// <summary>Outcome of <see cref="ShopRequestCache.TryBegin"/> (NPC Shop Story 004).</summary>
    public enum ShopRequestBeginResult : byte
    {
        /// <summary>No entry for the key: an in-flight entry was created and the ticket is valid; run the handler.</summary>
        New = 0,

        /// <summary>A completed entry: send the cached reply to the owning client; do not run the handler.</summary>
        Hit = 1,

        /// <summary>The key is still being processed: send nothing; the client gets the one result when it completes.</summary>
        InFlight = 2,

        /// <summary>Rate limited: send <c>RejectedRateLimited(requestId)</c>; nothing was stored or counted.</summary>
        RateLimited = 3,
    }

    /// <summary>
    /// Identifies one cache entry created by <see cref="ShopRequestCache.TryBegin"/>. The generation is unique per
    /// entry for the cache's lifetime, so a ticket whose entry was cleared, expired or replaced no longer matches
    /// anything and <see cref="ShopRequestCache.Complete"/> / <see cref="ShopRequestCache.Abandon"/> ignore it.
    /// <c>default</c> is never valid. Only the cache creates tickets.
    /// </summary>
    public readonly struct ShopRequestTicket
    {
        internal ShopRequestTicket(CharacterID characterId, ushort messageType, uint requestId, uint generation)
        {
            CharacterId = characterId;
            MessageType = messageType;
            RequestId = requestId;
            Generation = generation;
        }

        /// <summary>The requesting character.</summary>
        public CharacterID CharacterId { get; }

        /// <summary>The request's envelope message type (ADR-001 A1).</summary>
        public ushort MessageType { get; }

        /// <summary>The client's request id.</summary>
        public uint RequestId { get; }

        /// <summary>The entry's generation; 0 means no entry.</summary>
        public uint Generation { get; }
    }

    /// <summary>
    /// A cached reply returned on <see cref="ShopRequestBeginResult.Hit"/>: the result message type and body bytes.
    /// <see cref="Body"/> points into the cache's slot buffer and is valid only until the next call on the cache.
    /// </summary>
    public readonly ref struct ShopCachedReply
    {
        /// <summary>Creates a reply view.</summary>
        /// <param name="messageType">The cached result's message type.</param>
        /// <param name="body">The cached result's body bytes.</param>
        public ShopCachedReply(ushort messageType, ReadOnlySpan<byte> body)
        {
            MessageType = messageType;
            Body = body;
        }

        /// <summary>The cached result's message type.</summary>
        public ushort MessageType { get; }

        /// <summary>The cached result's body bytes (a view into the cache; copy before the next cache call).</summary>
        public ReadOnlySpan<byte> Body { get; }
    }

    /// <summary>
    /// Consumable Use also uses this class, as a separate instance for <c>UseItemRequest</c> (kept under this name by
    /// user decision 2026-11-26; no rename, no fork).
    /// Repeat-request cache and rate limit for <c>BuyRequest</c> / <c>SellRequest</c> (ADR-001 Decisions 1 and 5,
    /// Amendment A1; npc-shop.md CR-SHOP-5; TR-shop-005). Entries are keyed by
    /// <c>(charId, messageType, requestId)</c>, where <c>messageType</c> is the caller-supplied envelope value; the
    /// cache never compares against a fixed message id. An entry lives <see cref="DEDUP_WINDOW_SECONDS"/> from its
    /// first <see cref="TryBegin"/>; a repeat of a completed key returns the cached reply, a repeat of an in-flight
    /// key returns nothing. New keys pass a sliding-window limit of <see cref="RATE_LIMIT_MAX_REQUESTS"/> per
    /// <see cref="RATE_LIMIT_WINDOW_SECONDS"/> per character, shared by every message type; repeats never count.
    /// <para>
    /// Bounded: at most <see cref="MAX_ENTRIES_PER_CHARACTER"/> entries per character, each with a fixed
    /// <see cref="MAX_CACHED_BODY_BYTES"/>-byte buffer. A new key at the cap evicts the oldest completed entry by
    /// start time (expired entries are freed first); in-flight entries are never evicted. After a character's
    /// first entry, no call allocates (log messages aside). Each warning (eviction of a live entry, all entries
    /// in flight) is logged at most once per character until its entries are next cleared (ADR-014 Decision 4a).
    /// </para>
    /// <para>
    /// The window runs from the first <see cref="TryBegin"/>, in flight or not (ADR-001): a request still in flight
    /// after <see cref="DEDUP_WINDOW_SECONDS"/> is forgotten, a repeat then runs again, and the late
    /// <see cref="Complete"/> is ignored. Clock steps backwards: entries are kept (never expired early, so a
    /// purchase is never run twice because of it), and the rate limit lets requests through while the oldest
    /// recorded time is in the future, so a step back cannot lock a character out.
    /// </para>
    /// <para>
    /// Not thread-safe: intended for the single server tick thread. Time comes only from the injected clock.
    /// NPC Shop Story 004; the Buy/Sell handlers (Stories 005, 006) are the callers. Per-character state is
    /// released only by <see cref="NotifySessionEnded"/>, which the composition root must call.
    /// </para>
    /// </summary>
    public sealed class ShopRequestCache
    {
        /// <summary>Dedup window in seconds: <c>SESSION_TTL_SECONDS</c> (ADR-001 Decision 1).</summary>
        public const double DEDUP_WINDOW_SECONDS = 300.0;

        /// <summary>Maximum entries kept per character.</summary>
        public const int MAX_ENTRIES_PER_CHARACTER = 32;

        /// <summary>Maximum cached result body length in bytes (largest shop result is <c>SellResult</c>, 17 bytes).</summary>
        public const int MAX_CACHED_BODY_BYTES = 32;

        /// <summary>Maximum new requests per character per window (ADR-001 Decision 5).</summary>
        public const int RATE_LIMIT_MAX_REQUESTS = 10;

        /// <summary>Rate-limit sliding window in seconds (ADR-001 Decision 5).</summary>
        public const double RATE_LIMIT_WINDOW_SECONDS = 1.0;

        private const string LOG_PREFIX = "[ShopRequestCache]";

        private readonly Func<double> _clockSeconds;
        private readonly Dictionary<CharacterID, CharacterState> _states = new Dictionary<CharacterID, CharacterState>();
        private readonly Stack<CharacterState> _pool = new Stack<CharacterState>();
        private uint _nextGeneration = 1u;

        private enum SlotState : byte
        {
            Empty = 0,
            InFlight = 1,
            Done = 2,
        }

        private struct Slot
        {
            public SlotState State;
            public ushort MessageType;
            public uint RequestId;
            public uint Generation;
            public double BeginTime;
            public ushort ResultType;
            public int ResultLength;
        }

        // One character's entries, body buffers, rate-limit ring and warning flags. Reused through the pool.
        private sealed class CharacterState
        {
            public readonly Slot[] Slots = new Slot[MAX_ENTRIES_PER_CHARACTER];
            public readonly byte[] Bodies = new byte[MAX_ENTRIES_PER_CHARACTER * MAX_CACHED_BODY_BYTES];
            public readonly double[] RateTimes = new double[RATE_LIMIT_MAX_REQUESTS];
            public int RateHead;
            public int RateCount;
            public bool EvictionWarned;
            public bool AllInFlightWarned;

            public void ClearEntries()
            {
                Array.Clear(Slots, 0, Slots.Length);
                EvictionWarned = false;
                AllInFlightWarned = false;
            }

            public void ResetAll()
            {
                ClearEntries();
                RateHead = 0;
                RateCount = 0;
            }

            // Passes while the ring has room, the oldest time is a full window old, or the oldest time is in the
            // future (the clock stepped back: fail open rather than lock the character out).
            public bool RateAllows(double now)
            {
                if (RateCount < RATE_LIMIT_MAX_REQUESTS) return true;
                double oldest = RateTimes[RateHead];
                return now < oldest || now - oldest >= RATE_LIMIT_WINDOW_SECONDS;
            }

            public void RecordRate(double now)
            {
                if (RateCount < RATE_LIMIT_MAX_REQUESTS)
                {
                    RateTimes[(RateHead + RateCount) % RATE_LIMIT_MAX_REQUESTS] = now;
                    RateCount++;
                }
                else
                {
                    RateTimes[RateHead] = now;
                    RateHead = (RateHead + 1) % RATE_LIMIT_MAX_REQUESTS;
                }
            }

            public int Find(ushort messageType, uint requestId)
            {
                for (int i = 0; i < Slots.Length; i++)
                {
                    if (Slots[i].State != SlotState.Empty && Slots[i].MessageType == messageType && Slots[i].RequestId == requestId)
                        return i;
                }

                return -1;
            }

            public int FindInFlight(uint generation)
            {
                for (int i = 0; i < Slots.Length; i++)
                {
                    if (Slots[i].State == SlotState.InFlight && Slots[i].Generation == generation) return i;
                }

                return -1;
            }
        }

        /// <summary>Creates the cache.</summary>
        /// <param name="clockSeconds">Wall-clock seconds source, the same shape as the NPC interaction session tracker's.</param>
        /// <exception cref="ArgumentNullException"><paramref name="clockSeconds"/> is null.</exception>
        public ShopRequestCache(Func<double> clockSeconds)
        {
            _clockSeconds = clockSeconds ?? throw new ArgumentNullException(nameof(clockSeconds));
        }

        /// <summary>
        /// Starts or answers a request. Looks the key up first: a live completed entry returns
        /// <see cref="ShopRequestBeginResult.Hit"/> with <paramref name="reply"/> set; a live in-flight entry returns
        /// <see cref="ShopRequestBeginResult.InFlight"/>; an entry <see cref="DEDUP_WINDOW_SECONDS"/> or more old is
        /// forgotten. Repeats never touch the rate limit. A key with no live entry is rate-checked: over the limit,
        /// or with all <see cref="MAX_ENTRIES_PER_CHARACTER"/> entries in flight, returns
        /// <see cref="ShopRequestBeginResult.RateLimited"/> and stores and counts nothing. Otherwise records an
        /// in-flight entry, counts it, and returns <see cref="ShopRequestBeginResult.New"/> with a valid
        /// <paramref name="ticket"/>.
        /// </summary>
        /// <param name="charId">The requesting character.</param>
        /// <param name="messageType">The request's envelope message type (ADR-001 A1); never a fixed id.</param>
        /// <param name="requestId">The client's request id.</param>
        /// <param name="ticket">The new entry's ticket on <see cref="ShopRequestBeginResult.New"/>; otherwise <c>default</c>.</param>
        /// <param name="reply">The cached reply on <see cref="ShopRequestBeginResult.Hit"/>; otherwise <c>default</c>.</param>
        /// <returns>What the caller must do.</returns>
        public ShopRequestBeginResult TryBegin(CharacterID charId, ushort messageType, uint requestId,
            out ShopRequestTicket ticket, out ShopCachedReply reply)
        {
            ticket = default;
            reply = default;
            double now = _clockSeconds();

            _states.TryGetValue(charId, out CharacterState state);
            if (state != null)
            {
                int index = state.Find(messageType, requestId);
                if (index >= 0 && TryAnswerExisting(state, index, now, out reply, out ShopRequestBeginResult answer))
                    return answer;
                if (!state.RateAllows(now)) return ShopRequestBeginResult.RateLimited;
            }
            else
            {
                state = _pool.Count > 0 ? _pool.Pop() : new CharacterState();
                _states.Add(charId, state);
            }

            int free = AcquireSlot(state, charId, now);
            if (free < 0)
            {
                WarnAllInFlight(state, charId, messageType, requestId);
                return ShopRequestBeginResult.RateLimited;
            }

            ticket = BeginEntry(state, free, charId, messageType, requestId, now);
            return ShopRequestBeginResult.New;
        }

        /// <summary>
        /// Stores the result of the ticket's entry, which becomes a completed entry answering later repeats until it
        /// expires. A stale ticket (entry cleared, expired or replaced) is ignored: nothing is cached, and the caller
        /// still sends its original reply. Rejection results are cached the same as successes.
        /// </summary>
        /// <param name="ticket">The ticket from <see cref="TryBegin"/>.</param>
        /// <param name="resultMessageType">The result's message type.</param>
        /// <param name="resultBody">The result's body bytes; copied.</param>
        /// <exception cref="ArgumentException">
        /// <paramref name="resultBody"/> is longer than <see cref="MAX_CACHED_BODY_BYTES"/>; the entry stays in
        /// flight, so the caller must <see cref="Abandon"/> it.
        /// </exception>
        public void Complete(in ShopRequestTicket ticket, ushort resultMessageType, ReadOnlySpan<byte> resultBody)
        {
            if (resultBody.Length > MAX_CACHED_BODY_BYTES)
                throw new ArgumentException("Result body is " + resultBody.Length + " bytes; the maximum is " +
                    MAX_CACHED_BODY_BYTES + ".", nameof(resultBody));

            if (!TryFindLiveInFlight(ticket, out CharacterState state, out int index)) return;
            ref Slot slot = ref state.Slots[index];
            resultBody.CopyTo(new Span<byte>(state.Bodies, index * MAX_CACHED_BODY_BYTES, MAX_CACHED_BODY_BYTES));
            slot.State = SlotState.Done;
            slot.ResultType = resultMessageType;
            slot.ResultLength = resultBody.Length;
        }

        /// <summary>
        /// Removes the ticket's in-flight entry (the handler failed), so the next repeat of the key runs again.
        /// The request still counts toward the rate limit. A stale ticket is ignored.
        /// </summary>
        /// <param name="ticket">The ticket from <see cref="TryBegin"/>.</param>
        public void Abandon(in ShopRequestTicket ticket)
        {
            if (!TryFindLiveInFlight(ticket, out CharacterState state, out int index)) return;
            state.Slots[index] = default;
        }

        /// <summary>
        /// Drops all of the character's entries, in flight and completed, and re-arms its warnings; the rate-limit
        /// history is kept. Called on every successful <c>OpenNPCInteraction</c> (the client's request counter
        /// restarts at 0; epic open item 7). No effect for an unknown character.
        /// </summary>
        /// <param name="charId">The character whose shop session opened.</param>
        public void ClearCharacter(CharacterID charId)
        {
            if (_states.TryGetValue(charId, out CharacterState state)) state.ClearEntries();
        }

        /// <summary>
        /// Drops all of the character's entries and its rate-limit history when the player's session ends (logout,
        /// or the disconnected session's expiry). No effect for an unknown character.
        /// </summary>
        /// <param name="charId">The character whose session ended.</param>
        public void NotifySessionEnded(CharacterID charId)
        {
            if (!_states.TryGetValue(charId, out CharacterState state)) return;
            _states.Remove(charId);
            state.ResetAll();
            _pool.Push(state);
        }

        // An existing entry for the key: true with Hit / InFlight while it is live; an expired one is freed and false
        // is returned so the key is treated as new. A clock step back keeps the entry live.
        private static bool TryAnswerExisting(CharacterState state, int index, double now, out ShopCachedReply reply,
            out ShopRequestBeginResult answer)
        {
            reply = default;
            answer = default;
            ref Slot slot = ref state.Slots[index];
            if (IsExpired(slot.BeginTime, now))
            {
                slot = default;
                return false;
            }

            if (slot.State == SlotState.InFlight)
            {
                answer = ShopRequestBeginResult.InFlight;
                return true;
            }

            reply = new ShopCachedReply(slot.ResultType,
                new ReadOnlySpan<byte>(state.Bodies, index * MAX_CACHED_BODY_BYTES, slot.ResultLength));
            answer = ShopRequestBeginResult.Hit;
            return true;
        }

        // Writes a new in-flight entry with a fresh generation (never 0) and counts it toward the rate limit.
        private ShopRequestTicket BeginEntry(CharacterState state, int index, CharacterID charId, ushort messageType,
            uint requestId, double now)
        {
            uint generation = _nextGeneration;
            _nextGeneration = _nextGeneration == uint.MaxValue ? 1u : _nextGeneration + 1u;
            state.Slots[index] = new Slot
            {
                State = SlotState.InFlight,
                MessageType = messageType,
                RequestId = requestId,
                Generation = generation,
                BeginTime = now,
            };
            state.RecordRate(now);
            return new ShopRequestTicket(charId, messageType, requestId, generation);
        }

        // Finds a free slot for a new key: the first empty slot after freeing expired ones (no warning); otherwise
        // the oldest completed entry by start time, which is evicted; -1 if every entry is in flight.
        private static int AcquireSlot(CharacterState state, CharacterID charId, double now)
        {
            Slot[] slots = state.Slots;
            int empty = -1;
            int oldestDone = -1;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].State != SlotState.Empty && IsExpired(slots[i].BeginTime, now)) slots[i] = default;

                if (slots[i].State == SlotState.Empty)
                {
                    if (empty < 0) empty = i;
                }
                else if (slots[i].State == SlotState.Done &&
                         (oldestDone < 0 || slots[i].BeginTime < slots[oldestDone].BeginTime))
                {
                    oldestDone = i;
                }
            }

            if (empty >= 0) return empty;
            if (oldestDone < 0) return -1;

            WarnEviction(state, charId, slots[oldestDone], now);
            slots[oldestDone] = default;
            return oldestDone;
        }

        // Expired once a full window has passed since the start; never when the clock is behind the start time.
        private static bool IsExpired(double beginTime, double now)
        {
            return now - beginTime >= DEDUP_WINDOW_SECONDS;
        }

        // Once per character until its entries are next cleared: every non-expired entry is inside the window.
        private static void WarnEviction(CharacterState state, CharacterID charId, in Slot evicted, double now)
        {
            if (state.EvictionWarned) return;
            state.EvictionWarned = true;
            Debug.LogWarning(LOG_PREFIX + " ShopRequestCacheEvictedLiveEntry: charId=" + charId +
                " evicted messageType=" + evicted.MessageType + " requestId=" + evicted.RequestId +
                " age=" + (now - evicted.BeginTime) + "s; cap " + MAX_ENTRIES_PER_CHARACTER +
                " reached. Further evictions for this character are not logged until its entries are cleared.");
        }

        // Once per character until its entries are next cleared: these rejections are not counted toward the rate
        // limit, so an unthrottled log would let a client flood it (ADR-014 Decision 4a).
        private static void WarnAllInFlight(CharacterState state, CharacterID charId, ushort messageType, uint requestId)
        {
            if (state.AllInFlightWarned) return;
            state.AllInFlightWarned = true;
            Debug.LogWarning(LOG_PREFIX + " ShopRequestCacheAllInFlight: charId=" + charId + " entries=" +
                MAX_ENTRIES_PER_CHARACTER + " messageType=" + messageType + " requestId=" + requestId +
                "; rejected as rate limited. Further rejections for this character are not logged until its entries are cleared.");
        }

        // A ticket is live while its entry is still in flight and inside the window; an expired one is freed here.
        private bool TryFindLiveInFlight(in ShopRequestTicket ticket, out CharacterState state, out int index)
        {
            index = -1;
            if (ticket.Generation == 0u || !_states.TryGetValue(ticket.CharacterId, out state))
            {
                state = null;
                return false;
            }

            index = state.FindInFlight(ticket.Generation);
            if (index < 0) return false;
            if (IsExpired(state.Slots[index].BeginTime, _clockSeconds()))
            {
                state.Slots[index] = default;
                index = -1;
                return false;
            }

            return true;
        }
    }
}
