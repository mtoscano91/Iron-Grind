using System;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;

namespace IronGrind.Client.Composition
{
    /// <summary>
    /// <see cref="IClientTickClock"/> over <see cref="ClientZoneSession.LastServerTick"/>, advanced locally at
    /// <see cref="NgoSharedSettings.TICK_RATE"/> between server envelopes (Client State Mirror Story 013).
    /// </summary>
    /// <remarks>
    /// <para>The session's tick moves only when an envelope arrives (the server sends no periodic heartbeat to the
    /// client), and the action bar presenter interpolates across at most one tick (ADR-008 Decision 1), so without
    /// extrapolation an idle zone makes the cooldown arc freeze and jump (AC-CUI-8 "visible stepping"). The value is the
    /// last server tick plus the whole ticks elapsed on the local clock since that tick was first seen, capped at
    /// <see cref="MAX_EXTRAPOLATION_TICKS"/> ahead.</para>
    /// <para>Only while the session is <see cref="ClientZoneSessionState.AwaitingEntry"/> or
    /// <see cref="ClientZoneSessionState.Entered"/>: in any other state (idle, logging in, connecting, reconnecting,
    /// ended) it returns 0 and forgets its anchor, so a stale tick from an earlier entry never shows.</para>
    /// <para>While connected the value never goes backwards: when a server tick lands below a value already returned,
    /// the returned value holds until the server catches up. The cap limits how far ahead the clock runs, so a hold lasts
    /// at most about twice the cap; a server tick more than <see cref="MAX_EXTRAPOLATION_TICKS"/> below the anchor is
    /// taken as a new server timeline (e.g. a restarted zone) and resets the clock instead of holding.</para>
    /// <para>The anchor is taken when a read first sees a new server tick, not when the envelope arrived, so the client
    /// tick lags by up to one read interval (one frame) plus the one-way latency. Main thread only; reads do not
    /// allocate.</para>
    /// </remarks>
    public sealed class SessionTickClock : IClientTickClock
    {
        /// <summary>
        /// The most ticks the clock runs ahead of the last server tick: 600 ticks = 30 s at 20 Hz, Unity Transport's
        /// default disconnect timeout. The server sends nothing to an idle client on a timer, so silence alone does not
        /// mean it stopped ticking; a server silent for longer than this is treated as gone by the transport anyway.
        /// It also bounds how far a tap's predicted cooldown can sit ahead of the server's.
        /// </summary>
        public const uint MAX_EXTRAPOLATION_TICKS = 600u;

        private readonly ClientZoneSession _session;
        private readonly IClientSessionClock _clock;
        private bool _anchored;
        private uint _anchorTick;
        private double _anchorTime;
        private bool _hasReturned;
        private uint _lastReturned;

        /// <summary>Creates the clock over <paramref name="session"/>.</summary>
        /// <param name="session">The zone session.</param>
        /// <param name="clock">Monotonic local clock (seconds).</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public SessionTickClock(ClientZoneSession session, IClientSessionClock clock)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <inheritdoc/>
        public uint CurrentTick
        {
            get
            {
                uint server = _session.LastServerTick;
                if (server == 0u || !IsConnectedState(_session.State))
                {
                    Reset();
                    return 0u;
                }

                // A server tick far below the anchor is a new timeline (restarted zone), not a late envelope.
                if (_anchored && unchecked((int)(server - _anchorTick)) < -(int)MAX_EXTRAPOLATION_TICKS)
                {
                    Reset();
                }

                double now = _clock.Now;
                if (!_anchored || server != _anchorTick)
                {
                    _anchored = true;
                    _anchorTick = server;
                    _anchorTime = now;
                }

                uint value = unchecked(server + Extrapolated(now - _anchorTime));
                // Wrap-safe "value is before the last returned value": hold the returned value.
                if (_hasReturned && unchecked((int)(value - _lastReturned)) < 0)
                {
                    value = _lastReturned;
                }

                _hasReturned = true;
                _lastReturned = value;
                return value;
            }
        }

        private static bool IsConnectedState(ClientZoneSessionState state) =>
            state == ClientZoneSessionState.AwaitingEntry || state == ClientZoneSessionState.Entered;

        private static uint Extrapolated(double elapsedSeconds)
        {
            if (!(elapsedSeconds > 0.0))
            {
                return 0u;
            }

            double ticks = Math.Floor(elapsedSeconds * NgoSharedSettings.TICK_RATE);
            return ticks >= MAX_EXTRAPOLATION_TICKS ? MAX_EXTRAPOLATION_TICKS : (uint)ticks;
        }

        private void Reset()
        {
            _anchored = false;
            _hasReturned = false;
            _lastReturned = 0u;
        }
    }
}
