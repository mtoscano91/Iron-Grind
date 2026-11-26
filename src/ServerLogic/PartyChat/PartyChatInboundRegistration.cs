using System;
using IronGrind.Networking;

namespace IronGrind.ServerLogic.PartyChat
{
    /// <summary>
    /// The inbound registration of <see cref="PartyChatRequest"/> (Party Chat Story 006, ADR-014 Decision 1): an R-OD
    /// request, not held during an irreversible write (chat changes no persistent state), body up to
    /// <see cref="PartyChatRequest.MaxBodySize"/> bytes (2-byte length prefix plus 384 text bytes), with an unlimited
    /// <see cref="RpcTypeTag"/> (the guard chain applies session-ready and ownership only; the
    /// <see cref="PartyChatThrottle"/> owns the chat rate limit).
    /// </summary>
    public static class PartyChatInboundRegistration
    {
        /// <summary>Registers <see cref="PartyChatRequest"/>. Does not call <c>Seal()</c>.</summary>
        /// <param name="dispatcher">The dispatcher to register on.</param>
        /// <param name="service">The chat service whose handler receives the request.</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public static void Register(IInboundRequestDispatcher dispatcher, PartyChatService service)
        {
            if (dispatcher == null) throw new ArgumentNullException(nameof(dispatcher));
            if (service == null) throw new ArgumentNullException(nameof(service));

            dispatcher.Register(
                new InboundRequestDescriptor(PartyChatRequest.MessageTypeId, RpcTypeTag.PartyChatRequest,
                    heldDuringIrreversibleWrite: false, maxBodyBytes: (ushort)PartyChatRequest.MaxBodySize),
                service.HandleRequest);
        }
    }
}
