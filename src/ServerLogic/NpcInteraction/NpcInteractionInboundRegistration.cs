using System;
using IronGrind.Networking;

namespace IronGrind.NpcInteraction
{
    /// <summary>
    /// The inbound registrations of <see cref="OpenNPCInteraction"/> (4 bytes) and <see cref="CloseNPCInteraction"/>
    /// (0 bytes) (NPC Shop Story 009 D3; ADR-014 Decision 1): neither is held during an irreversible write, each has its
    /// own <see cref="RpcTypeTag"/> with no rate limit. Registered once per zone; the shop and Enhancement share the
    /// one <see cref="NpcInteractionSessionTracker"/> behind the handlers.
    /// </summary>
    /// <example>
    /// <code>
    /// NpcInteractionInboundRegistration.Register(dispatcher, new NpcInteractionRequestHandlers(tracker, outbox));
    /// // ... other systems register ...
    /// dispatcher.Seal();
    /// </code>
    /// </example>
    public static class NpcInteractionInboundRegistration
    {
        /// <summary>Registers Open and Close. Does not call <c>Seal()</c>.</summary>
        /// <param name="dispatcher">The dispatcher to register on.</param>
        /// <param name="handlers">The two NPC interaction handlers.</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public static void Register(IInboundRequestDispatcher dispatcher, NpcInteractionRequestHandlers handlers)
        {
            if (dispatcher == null) throw new ArgumentNullException(nameof(dispatcher));
            if (handlers == null) throw new ArgumentNullException(nameof(handlers));

            dispatcher.Register(
                new InboundRequestDescriptor(OpenNPCInteraction.MessageTypeId, RpcTypeTag.OpenNPCInteraction,
                    heldDuringIrreversibleWrite: false, maxBodyBytes: (ushort)OpenNPCInteraction.BodySize),
                handlers.HandleOpen);
            dispatcher.Register(
                new InboundRequestDescriptor(CloseNPCInteraction.MessageTypeId, RpcTypeTag.CloseNPCInteraction,
                    heldDuringIrreversibleWrite: false, maxBodyBytes: (ushort)CloseNPCInteraction.BodySize),
                handlers.HandleClose);
        }
    }
}
