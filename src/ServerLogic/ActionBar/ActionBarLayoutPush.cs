using System;
using IronGrind.Networking;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>Enqueues the <c>ActionBarLayout</c> push (0xE1A1, 41-byte body) for one client (Combat UI Story 003).</summary>
    public static class ActionBarLayoutPush
    {
        /// <summary>Encodes <paramref name="layout"/> and enqueues it for <paramref name="clientId"/> only (not cap-exempt).</summary>
        /// <param name="outbox">The R-OD outbox.</param>
        /// <param name="clientId">The owning client.</param>
        /// <param name="layout">The authoritative layout.</param>
        public static void Send(IClientMessageOutbox outbox, uint clientId, in ActionBarLayout layout)
        {
            Span<byte> body = stackalloc byte[ActionBarLayoutMessage.BodySize];
            ActionBarLayoutBodyCodec.Write(body, in layout);
            outbox.Enqueue(clientId, ActionBarLayoutMessage.MessageTypeId, body, isCapExempt: false);
        }
    }
}
