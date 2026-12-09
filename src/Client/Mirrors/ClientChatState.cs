using System;
using System.Collections.Generic;
using System.Text;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Mirrors
{
    /// <summary>
    /// The one client chat state (Client State Mirror Story 011, TR-cui-010; party-chat-panel.md Gap A / OQ-PCP-1). The
    /// chat panel reads the lines; the action bar writes its "{name} is on cooldown." line through
    /// <see cref="ILocalChatLineSink"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Buffer.</b> The newest <see cref="CHAT_HISTORY_DISPLAY_COUNT"/> lines of every kind; the next line drops the
    /// oldest. <see cref="ChatLine.LineId"/> increases from 1 and is never reused.</para>
    /// <para><b>Own lines</b> (party-chat.md CR-PC-1; party-chat-panel.md "Matching queue"). <see cref="AddOwnLine"/> adds a
    /// Sending line and puts it at the back of a first-in, first-out waiting queue. A <c>PartyChatMessage</c> from
    /// <see cref="ClientZoneSession.LocalEntityId"/> (non-zero) marks the oldest waiting entry with the same text (ordinal)
    /// Sent; <c>PartyChatRejected</c> / <c>PartyChatThrottled</c> fail the oldest waiting entry. Both remove the entry.
    /// <see cref="Tick"/> fails a Sending line with <see cref="ChatFailKind.NoAnswer"/> once it is
    /// <see cref="OWN_LINE_ECHO_TIMEOUT_SECONDS"/> old; it stays waiting, so a late answer still lands on it and never on
    /// the next line. An own echo with no waiting match, or any echo while the local id is 0, is added as a Member line;
    /// an answer with an empty queue is ignored. A waiting line dropped from the buffer keeps its queue entry (with its
    /// text), so the answer meant for it is used up on it.</para>
    /// <para><b>Party end</b> (from <see cref="ClientPartyStateMirror"/>): <c>Disbanded</c>, an applied update with
    /// <see cref="ClientPartyStateMirror.IsInParty"/> false, or a different <c>PartyId</c> than the last party seen clears
    /// lines and queue. <c>PartyChanged</c> with <c>HasParty</c> false (a zone exit) changes nothing: lines are kept across
    /// a zone change. The state clears inside the party mirror's <c>Disbanded</c> event, so the panel must write its
    /// "Party has disbanded." line from its own <c>Disbanded</c> handler subscribed after this state is created (handlers
    /// run in subscription order); a line added by an earlier handler would be cleared. <b>Zone exit</b> keeps the lines, fails every Sending line with NoAnswer and empties the queue
    /// (answers from the old connection cannot arrive). <see cref="Clear"/> is for reconnect after Ghost and logout
    /// (CR-PC-5).</para>
    /// <para><see cref="Changed"/> is raised once after each call that changed the visible lines (an answer used up on a
    /// dropped line's entry raises nothing). A malformed body is dropped with one warning per message type. The state does
    /// not register itself: composition (story 012) wires the three handlers and the exit listener and calls
    /// <see cref="Tick"/> each <c>Update</c> after the drain. Single-threaded. Received lines allocate their name and text;
    /// <see cref="Tick"/> and the rejection and throttle handlers allocate nothing after the first warnings.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var chat = new ClientChatState(session, clock, party);
    /// dispatcher.Register(PartyChatMessage.MessageTypeId, chat.OnPartyChatMessage);
    /// dispatcher.Register(PartyChatRejected.MessageTypeId, chat.OnPartyChatRejected);
    /// dispatcher.Register(PartyChatThrottled.MessageTypeId, chat.OnPartyChatThrottled);
    /// dispatcher.AddZoneExitListener(chat);
    /// // each Update: dispatcher.Drain(); chat.Tick();
    /// </code>
    /// </example>
    public sealed class ClientChatState : ILocalChatLineSink, IClientZoneExitListener
    {
        /// <summary>Lines kept (party-chat-panel.md "Full history"; party-chat.md OQ-PC-4 closed 2026-11-27).</summary>
        public const int CHAT_HISTORY_DISPLAY_COUNT = 50;

        /// <summary>Seconds without an answer before an own line fails with "no answer" (party-chat-panel.md, user decision 2026-11-27).</summary>
        public const double OWN_LINE_ECHO_TIMEOUT_SECONDS = 10.0;

        private const int INITIAL_QUEUE_CAPACITY = 16;

        private struct WaitEntry
        {
            public uint LineId;
            public string Text;
            public double SentAt;
            public bool TimedOut; // set once Tick has handled it, so it is not rescanned every frame
        }

        private readonly ClientZoneSession _session;
        private readonly IClientSessionClock _clock;
        private readonly ClientPartyStateMirror _party;

        private readonly ChatLine[] _lines = new ChatLine[CHAT_HISTORY_DISPLAY_COUNT];
        private int _start;
        private int _count;
        private uint _nextLineId = 1u;
        private readonly List<WaitEntry> _waiting = new List<WaitEntry>(INITIAL_QUEUE_CAPACITY);
        private uint _lastPartyId;

        private bool _warnedMessageMalformed;
        private bool _warnedRejectedMalformed;
        private bool _warnedThrottledMalformed;

        /// <summary>Creates an empty chat state and subscribes to the party mirror's events.</summary>
        /// <param name="session">The session whose <see cref="ClientZoneSession.LocalEntityId"/> identifies own echoes.</param>
        /// <param name="clock">Monotonic clock for the no-answer timeout.</param>
        /// <param name="party">The client party state; its end clears the chat. The state subscribes for its lifetime and
        /// never unsubscribes: create one per party mirror (both live for the client session).</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ClientChatState(ClientZoneSession session, IClientSessionClock clock, ClientPartyStateMirror party)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _party = party ?? throw new ArgumentNullException(nameof(party));
            _party.PartyChanged += OnPartyChanged;
            _party.Disbanded += OnPartyDisbanded;
        }

        /// <summary>Raised once after a call changed the visible lines.</summary>
        public event Action Changed;

        /// <summary>Number of lines, 0 to <see cref="CHAT_HISTORY_DISPLAY_COUNT"/>.</summary>
        public int Count => _count;

        /// <summary>A line of the history.</summary>
        /// <param name="index">0 (oldest) to <see cref="Count"/> − 1 (newest).</param>
        /// <returns>The line.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is out of range.</exception>
        public ChatLine GetLine(int index)
        {
            if (index < 0 || index >= _count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _lines[(_start + index) % CHAT_HISTORY_DISPLAY_COUNT];
        }

        /// <summary>
        /// Adds the player's own line as Sending and queues it for its answer. Called by the chat panel's send path with
        /// the trimmed text it sends; this class sends nothing.
        /// </summary>
        /// <param name="text">The text as sent.</param>
        /// <returns>The new line's <see cref="ChatLine.LineId"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
        public uint AddOwnLine(string text)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            uint id = Append(ChatLineKind.Own, 0u, string.Empty, text, ChatOwnLineState.Sending);
            _waiting.Add(new WaitEntry { LineId = id, Text = text, SentAt = _clock.Now });
            Changed?.Invoke();
            return id;
        }

        /// <inheritdoc/>
        /// <remarks>Appends a <see cref="ChatLineKind.Local"/> line; nothing is sent.</remarks>
        /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
        public void AddLocalLine(string text)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            Append(ChatLineKind.Local, 0u, string.Empty, text, ChatOwnLineState.None);
            Changed?.Invoke();
        }

        /// <summary>
        /// Removes every line, empties the waiting queue and forgets the last party seen (reconnect after Ghost, logout;
        /// CR-PC-5), so the next session's first party keeps a "Reconnected to party chat." line added before it.
        /// </summary>
        public void Clear()
        {
            _lastPartyId = 0u;
            ClearAndNotify();
        }

        /// <summary>Fails with <see cref="ChatFailKind.NoAnswer"/> every Sending line at least <see cref="OWN_LINE_ECHO_TIMEOUT_SECONDS"/> old.</summary>
        public void Tick()
        {
            double now = _clock.Now;
            bool changed = false;
            for (int i = 0; i < _waiting.Count; i++)
            {
                WaitEntry entry = _waiting[i];
                if (entry.TimedOut || now - entry.SentAt < OWN_LINE_ECHO_TIMEOUT_SECONDS)
                {
                    continue;
                }

                entry.TimedOut = true;
                _waiting[i] = entry;
                int slot = FindSlot(entry.LineId);
                if (slot >= 0 && _lines[slot].OwnState == ChatOwnLineState.Sending)
                {
                    _lines[slot] = _lines[slot].WithFailed(ChatFailKind.NoAnswer, default);
                    changed = true;
                }
            }

            if (changed)
            {
                Changed?.Invoke();
            }
        }

        /// <summary>Handler for <see cref="PartyChatMessage.MessageTypeId"/>: an own echo or another member's line.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnPartyChatMessage(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PartyChatMessage.TryRead(body, out uint senderId, out string senderName, out ReadOnlySpan<byte> textBytes))
            {
                if (!_warnedMessageMalformed)
                {
                    _warnedMessageMalformed = true;
                    Warn("a malformed PartyChatMessage body (" + body.Length + " bytes)");
                }

                return;
            }

            string text = Encoding.UTF8.GetString(textBytes);
            uint local = _session.LocalEntityId;
            if (local != 0u && senderId == local)
            {
                for (int i = 0; i < _waiting.Count; i++)
                {
                    if (!string.Equals(_waiting[i].Text, text, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int slot = FindSlot(_waiting[i].LineId);
                    _waiting.RemoveAt(i);
                    if (slot >= 0)
                    {
                        _lines[slot] = _lines[slot].WithSent(senderId, senderName);
                        Changed?.Invoke();
                    }

                    return;
                }
            }

            Append(ChatLineKind.Member, senderId, senderName, text, ChatOwnLineState.None);
            Changed?.Invoke();
        }

        /// <summary>Handler for <see cref="PartyChatRejected.MessageTypeId"/>: fails the oldest waiting line with the reason.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnPartyChatRejected(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PartyChatRejected.TryRead(body, out PartyChatRejected message))
            {
                if (!_warnedRejectedMalformed)
                {
                    _warnedRejectedMalformed = true;
                    Warn("a malformed PartyChatRejected body (" + body.Length + " bytes)");
                }

                return;
            }

            FailOldest(ChatFailKind.Rejected, message.Reason);
        }

        /// <summary>Handler for <see cref="PartyChatThrottled.MessageTypeId"/>: fails the oldest waiting line as throttled.</summary>
        /// <param name="serverTick">The server tick (unused).</param>
        /// <param name="body">The message body.</param>
        public void OnPartyChatThrottled(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!PartyChatThrottled.TryRead(body, out _))
            {
                if (!_warnedThrottledMalformed)
                {
                    _warnedThrottledMalformed = true;
                    Warn("a malformed PartyChatThrottled body (" + body.Length + " bytes)");
                }

                return;
            }

            FailOldest(ChatFailKind.Throttled, default);
        }

        /// <inheritdoc/>
        /// <remarks>Lines are kept; Sending lines fail with NoAnswer; the waiting queue is emptied.</remarks>
        public void OnZoneExit()
        {
            bool changed = false;
            for (int i = 0; i < _waiting.Count; i++)
            {
                int slot = FindSlot(_waiting[i].LineId);
                if (slot >= 0 && _lines[slot].OwnState == ChatOwnLineState.Sending)
                {
                    _lines[slot] = _lines[slot].WithFailed(ChatFailKind.NoAnswer, default);
                    changed = true;
                }
            }

            _waiting.Clear();
            if (changed)
            {
                Changed?.Invoke();
            }
        }

        private void OnPartyDisbanded(uint partyId)
        {
            ClearAndNotify(); // keeps _lastPartyId: a new party after the disband clears "Party has disbanded."
        }

        private void ClearAndNotify()
        {
            if (ClearAll())
            {
                Changed?.Invoke();
            }
        }

        private void OnPartyChanged()
        {
            if (!_party.HasParty)
            {
                return; // zone exit or after a disband (already handled): lines are kept across a zone change
            }

            uint partyId = _party.Party.PartyId;
            bool newParty = _lastPartyId != 0u && partyId != _lastPartyId;
            _lastPartyId = partyId;
            if (newParty || !_party.IsInParty)
            {
                ClearAndNotify();
            }
        }

        private void FailOldest(ChatFailKind kind, PartyChatRejectedReason reason)
        {
            if (_waiting.Count == 0)
            {
                return;
            }

            int slot = FindSlot(_waiting[0].LineId);
            _waiting.RemoveAt(0);
            if (slot >= 0)
            {
                _lines[slot] = _lines[slot].WithFailed(kind, reason);
                Changed?.Invoke();
            }
        }

        private uint Append(ChatLineKind kind, uint senderId, string senderName, string text, ChatOwnLineState ownState)
        {
            uint id = _nextLineId++;
            var line = new ChatLine(id, kind, senderId, senderName, text, ownState, ChatFailKind.None, default);
            if (_count < CHAT_HISTORY_DISPLAY_COUNT)
            {
                _lines[(_start + _count) % CHAT_HISTORY_DISPLAY_COUNT] = line;
                _count++;
            }
            else
            {
                _lines[_start] = line; // the oldest is dropped; a waiting entry for it stays as a placeholder
                _start = (_start + 1) % CHAT_HISTORY_DISPLAY_COUNT;
            }

            return id;
        }

        private int FindSlot(uint lineId)
        {
            for (int i = 0; i < _count; i++)
            {
                int slot = (_start + i) % CHAT_HISTORY_DISPLAY_COUNT;
                if (_lines[slot].LineId == lineId)
                {
                    return slot;
                }
            }

            return -1;
        }

        private bool ClearAll()
        {
            bool had = _count > 0;
            Array.Clear(_lines, 0, _lines.Length);
            _start = 0;
            _count = 0;
            _waiting.Clear();
            return had;
        }

        private static void Warn(string what)
        {
            Debug.LogWarning("[ClientChatState] ignoring " + what + "; logged once");
        }
    }
}
