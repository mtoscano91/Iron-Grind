using System;
using IronGrind.Networking;

namespace IronGrind.EnhancementSystem
{
    /// <summary>
    /// The inbound registrations of the three Enhancement Story 010 client-to-server types
    /// (ADR-014 Decision 1 and 3): none is held during an irreversible write, each has its own
    /// <see cref="RpcTypeTag"/> with no rate limit and the body bound of Decision 1.
    /// <c>OpenNPCInteraction</c> and <c>CloseNPCInteraction</c> are registered by
    /// <see cref="IronGrind.NpcInteraction.NpcInteractionInboundRegistration"/> (NPC Shop Story 009 D3):
    /// one NPC session tracker per zone serves both the shop and Enhancement.
    /// </summary>
    /// <example>
    /// <code>
    /// NpcInteractionInboundRegistration.Register(dispatcher, npcHandlers);
    /// EnhancementInboundRegistration.Register(dispatcher, enhancementHandlers);
    /// // ... other systems register ...
    /// dispatcher.Seal();
    /// </code>
    /// </example>
    public static class EnhancementInboundRegistration
    {
        /// <summary>
        /// Registers <see cref="EnhancementAttemptRequest"/> (6), <see cref="EnhancementPreviewRequest"/> (2) and
        /// <see cref="CancelEnhancement"/> (0), all with <c>heldDuringIrreversibleWrite: false</c>.
        /// Does not call <c>Seal()</c>: the composition root seals after every system has registered.
        /// </summary>
        /// <param name="dispatcher">The dispatcher to register on.</param>
        /// <param name="enhancementHandlers">The three Enhancement handlers.</param>
        public static void Register(IInboundRequestDispatcher dispatcher, EnhancementClientRequestHandlers enhancementHandlers)
        {
            if (dispatcher == null) throw new ArgumentNullException(nameof(dispatcher));
            if (enhancementHandlers == null) throw new ArgumentNullException(nameof(enhancementHandlers));

            dispatcher.Register(
                new InboundRequestDescriptor(EnhancementAttemptRequest.MessageTypeId, RpcTypeTag.EnhancementAttemptRequest,
                    heldDuringIrreversibleWrite: false, maxBodyBytes: (ushort)EnhancementAttemptRequest.BodySize),
                enhancementHandlers.HandleAttemptRequest);
            dispatcher.Register(
                new InboundRequestDescriptor(EnhancementPreviewRequest.MessageTypeId, RpcTypeTag.EnhancementPreviewRequest,
                    heldDuringIrreversibleWrite: false, maxBodyBytes: (ushort)EnhancementPreviewRequest.BodySize),
                enhancementHandlers.HandlePreviewRequest);
            dispatcher.Register(
                new InboundRequestDescriptor(CancelEnhancement.MessageTypeId, RpcTypeTag.CancelEnhancement,
                    heldDuringIrreversibleWrite: false, maxBodyBytes: (ushort)CancelEnhancement.BodySize),
                enhancementHandlers.HandleCancel);
        }
    }
}
