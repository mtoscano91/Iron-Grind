using System;
using IronGrind.Networking;

namespace IronGrind.ServerLogic.NpcShop
{
    /// <summary>
    /// The inbound registrations of <see cref="BuyRequest"/> (9 bytes) and <see cref="SellRequest"/> (10 bytes)
    /// (NPC Shop Story 009 D4; ADR-014 Decision 1): both are held during an irreversible write (they change the bag and
    /// gold) and carry an unlimited <see cref="RpcTypeTag"/> (a held type must not be rate-limited by the guard chain,
    /// Decision 3; <see cref="ShopRequestCache"/> limits them instead).
    /// </summary>
    /// <example>
    /// <code>
    /// NpcShopInboundRegistration.Register(dispatcher, shopService);
    /// // ... other systems register ...
    /// dispatcher.Seal();
    /// </code>
    /// </example>
    public static class NpcShopInboundRegistration
    {
        /// <summary>Registers Buy and Sell. Does not call <c>Seal()</c>.</summary>
        /// <param name="dispatcher">The dispatcher to register on.</param>
        /// <param name="service">The shop service whose handlers receive the requests.</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public static void Register(IInboundRequestDispatcher dispatcher, NpcShopService service)
        {
            if (dispatcher == null) throw new ArgumentNullException(nameof(dispatcher));
            if (service == null) throw new ArgumentNullException(nameof(service));

            dispatcher.Register(
                new InboundRequestDescriptor(BuyRequest.MessageTypeId, RpcTypeTag.BuyRequest,
                    heldDuringIrreversibleWrite: true, maxBodyBytes: (ushort)BuyRequest.BodySize),
                service.HandleBuy);
            dispatcher.Register(
                new InboundRequestDescriptor(SellRequest.MessageTypeId, RpcTypeTag.SellRequest,
                    heldDuringIrreversibleWrite: true, maxBodyBytes: (ushort)SellRequest.BodySize),
                service.HandleSell);
        }
    }
}
