using System;
using IronGrind.Networking;

namespace IronGrind.ServerLogic.ConsumableUse
{
    /// <summary>
    /// The inbound registration of <see cref="UseItemRequest"/> (9 bytes; Consumable Use Story 006, ADR-014 row 9,
    /// ADR-011): an R-OD request held during an irreversible write (it changes the bag), with an unlimited
    /// <see cref="RpcTypeTag"/> (a held type must not be rate-limited by the guard chain; the Consumable Use request
    /// cache limits it instead).
    /// </summary>
    public static class ConsumableUseInboundRegistration
    {
        /// <summary>Registers <see cref="UseItemRequest"/>. Does not call <c>Seal()</c>.</summary>
        /// <param name="dispatcher">The dispatcher to register on.</param>
        /// <param name="service">The use service whose handler receives the request.</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public static void Register(IInboundRequestDispatcher dispatcher, ConsumableUseService service)
        {
            if (dispatcher == null) throw new ArgumentNullException(nameof(dispatcher));
            if (service == null) throw new ArgumentNullException(nameof(service));

            dispatcher.Register(
                new InboundRequestDescriptor(UseItemRequest.MessageTypeId, RpcTypeTag.UseItemRequest,
                    heldDuringIrreversibleWrite: true, maxBodyBytes: (ushort)UseItemRequest.BodySize),
                service.HandleUseItem);
        }
    }
}
