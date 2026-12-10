using System;
using IronGrind.Client.Movement;
using IronGrind.Client.Session;
using IronGrind.CombatUI;
using IronGrind.Networking;

namespace IronGrind.Client.Requests
{
    /// <summary>
    /// Sends <see cref="MovementIntentMessage"/> (0x0211, U-U, 10-byte body) to the zone server (Entity Display Story 009,
    /// TR-ent-010; ADR-004 / ADR-014): the real <see cref="IMovementIntentSink"/> that replaces
    /// <see cref="LoggingMovementIntentSink"/>.
    /// </summary>
    /// <remarks>
    /// <para>Direction and facing are sent as the producer encoded them. <see cref="MovementIntentMessage.TickNumber"/> is
    /// replaced with <see cref="IClientTickClock.CurrentTick"/>: <c>ClientMovementController</c> stamps its own local counter
    /// (from 1), which the server would drop as stale (<c>MovementIntentBuffer.HandleMovementIntent</c>:
    /// <c>TickNumber &lt; DispatchTick − StaleTickTolerance</c>). Catch-up ticks run in one frame share one clock tick; the
    /// server keeps the latest intent per player (<c>MovementIntentBuffer</c> overwrites the slot), so the last one wins.</para>
    /// <para>The envelope (sequence, last server tick, <c>LocalEntityId</c> as <c>SenderEntityID</c>) is written by
    /// <see cref="ClientZoneSession.TrySendRequest"/>; nothing is sent while the session is not Entered or has no local
    /// entity id (one warning per zone entry, <see cref="ClientRequestChannel"/>). Delivery is Unreliable
    /// (<see cref="ZoneClientDelivery.ForMessageType"/>, from the routing entry).</para>
    /// <para>Main thread only. <see cref="Send"/> allocates nothing (one reused body buffer).</para>
    /// </remarks>
    public sealed class ClientMovementIntentSender : IMovementIntentSink
    {
        private readonly ClientRequestChannel _channel;
        private readonly IClientTickClock _tickClock;
        private readonly byte[] _body = new byte[MovementIntentMessage.BodySize];

        /// <summary>Creates the sender.</summary>
        /// <param name="session">The zone session that sends.</param>
        /// <param name="tickClock">The session tick clock that stamps <see cref="MovementIntentMessage.TickNumber"/>.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ClientMovementIntentSender(ClientZoneSession session, IClientTickClock tickClock)
        {
            _channel = new ClientRequestChannel(session, nameof(ClientMovementIntentSender));
            _tickClock = tickClock ?? throw new ArgumentNullException(nameof(tickClock));
        }

        /// <summary>Restamps the tick and sends the intent; returns quietly when the session refuses it.</summary>
        /// <param name="message">The intent built by <c>MovementIntentProducer</c>.</param>
        public void Send(in MovementIntentMessage message)
        {
            var stamped = new MovementIntentMessage(message.DirX, message.DirZ, message.FacingAngle, _tickClock.CurrentTick);
            MovementIntentMessageCodec.WriteBody(_body, in stamped);
            _channel.Send(MovementIntentMessage.MessageTypeId, _body);
        }
    }
}
