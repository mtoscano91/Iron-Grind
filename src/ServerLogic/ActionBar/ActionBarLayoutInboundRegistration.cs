using System;
using IronGrind.Networking;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>
    /// The inbound registration of <see cref="SetActionBarLayout"/> (Combat UI Story 003, ADR-014 Decision 1 row
    /// <c>SetActionBarLayout</c>): an R-OD request, not held during an irreversible write (no dedup, no DB write), body
    /// bound 41 bytes, with an unlimited <see cref="RpcTypeTag"/> (the <see cref="ActionBarLayoutRateLimiter"/> owns the
    /// 4/s limit).
    /// </summary>
    public static class ActionBarLayoutInboundRegistration
    {
        /// <summary>Registers <see cref="SetActionBarLayout"/>. Does not call <c>Seal()</c>.</summary>
        /// <param name="dispatcher">The dispatcher to register on.</param>
        /// <param name="handler">The handler that receives the request.</param>
        /// <exception cref="ArgumentNullException">Either argument is null.</exception>
        public static void Register(IInboundRequestDispatcher dispatcher, ActionBarLayoutRequestHandler handler)
        {
            if (dispatcher == null) throw new ArgumentNullException(nameof(dispatcher));
            if (handler == null) throw new ArgumentNullException(nameof(handler));

            dispatcher.Register(
                new InboundRequestDescriptor(SetActionBarLayout.MessageTypeId, RpcTypeTag.SetActionBarLayout,
                    heldDuringIrreversibleWrite: false, maxBodyBytes: (ushort)ActionBarLayout.BODY_SIZE),
                handler.HandleRequest);
        }
    }
}
