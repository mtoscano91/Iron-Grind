using System;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>
    /// Applies <c>SetActionBarLayout</c> (0xE1A0) on the tick (quick spec action-bar-layout-save-2026-11-30 rule 4; Combat UI
    /// Story 003; ADR-014 row: R-OD request, no dedup). Steps: per-character rate limit (extras dropped silently), strict
    /// 41-byte decode (otherwise one malformed log, layout unchanged), validation with the load rules against the current
    /// class, replace of the in-memory layout, and — only when a slot or the flag was corrected — one log line with the
    /// correction count and one <c>ActionBarLayout</c> push with the corrected layout to the sender's client. A sender
    /// with no registered class (not expected for an admitted player) gets the held layout pushed back, logged once.
    /// </summary>
    /// <remarks>
    /// No life, combat or town state is consulted: the layout is accepted while Alive, Dead, Respawning, in town and in
    /// combat. Nothing is written to the database here; the layout rides the normal record saves. Tick thread only;
    /// never throws (a fault is logged once).
    /// </remarks>
    public sealed class ActionBarLayoutRequestHandler
    {
        private const string LOG_PREFIX = "[ActionBar]";

        private readonly IActionBarLayoutStore _store;
        private readonly ActionBarLayoutResolver _resolver;
        private readonly IActionBarClassSource _classes;
        private readonly IClientMessageOutbox _outbox;
        private readonly ActionBarLayoutRateLimiter _limiter;
        private bool _loggedFault;
        private bool _loggedNoClass;

        /// <summary>Creates the handler.</summary>
        /// <param name="store">The in-memory layouts (Story 002).</param>
        /// <param name="resolver">The validation rules (Story 002).</param>
        /// <param name="classes">The character's current class.</param>
        /// <param name="outbox">The R-OD outbox for the correction push.</param>
        /// <param name="limiter">The per-character rate limit.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        public ActionBarLayoutRequestHandler(IActionBarLayoutStore store, ActionBarLayoutResolver resolver,
            IActionBarClassSource classes, IClientMessageOutbox outbox, ActionBarLayoutRateLimiter limiter)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
            _classes = classes ?? throw new ArgumentNullException(nameof(classes));
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
            _limiter = limiter ?? throw new ArgumentNullException(nameof(limiter));
        }

        /// <summary>The <see cref="InboundRequestHandler"/> registered for <c>SetActionBarLayout</c>.</summary>
        /// <param name="context">The dispatcher context (client, entity, character).</param>
        /// <param name="body">The message body (the dispatcher already dropped bodies over 41 bytes).</param>
        public void HandleRequest(in InboundRequestContext context, ReadOnlySpan<byte> body)
        {
            try
            {
                if (!_limiter.TryAcquire(context.CharacterId))
                {
                    return;
                }

                if (!SetActionBarLayoutCodec.TryReadBody(body, out ActionBarLayout decoded, out ActionBarStructuralCheck check))
                {
                    Debug.LogWarning($"{LOG_PREFIX} SetActionBarLayoutMalformed: clientId={context.ClientId} " +
                        $"charId={context.CharacterId} messageType=0x{SetActionBarLayout.MessageTypeId:X4} - body length " +
                        $"{body.Length}, expected {ActionBarLayout.BODY_SIZE}; layout unchanged.");
                    return;
                }

                if (!_classes.TryGetClassType(context.SenderEntityId, out byte classType))
                {
                    RejectWithoutClass(in context);
                    return;
                }

                ActionBarLayoutResolution result = _resolver.ValidateClientLayout(classType, in decoded, check);
                _store.Set(context.CharacterId, result.Layout);
                if (result.CorrectionCount > 0)
                {
                    Debug.LogWarning($"{LOG_PREFIX} SetActionBarLayoutCorrected: clientId={context.ClientId} " +
                        $"charId={context.CharacterId} corrections={result.CorrectionCount}; corrected layout sent back.");
                    ActionBarLayoutPush.Send(_outbox, context.ClientId, result.Layout);
                }
            }
            catch (Exception ex)
            {
                if (!_loggedFault)
                {
                    _loggedFault = true;
                    Debug.LogError($"{LOG_PREFIX} SetActionBarLayoutThrew: {ex.GetType().Name}: {ex.Message} (logged once).");
                }
            }
        }

        // Unreachable for an admitted player (the class is registered at load). The layout is not applied; the held one
        // (or the all-Empty default) is pushed back so the client does not keep showing a layout the server never stored.
        private void RejectWithoutClass(in InboundRequestContext context)
        {
            if (!_loggedNoClass)
            {
                _loggedNoClass = true;
                Debug.LogWarning($"{LOG_PREFIX} SetActionBarLayoutNoClass: clientId={context.ClientId} " +
                    $"charId={context.CharacterId} entity={context.SenderEntityId} has no class type; layout unchanged, held " +
                    "layout sent back (logged once).");
            }

            if (!_store.TryGet(context.CharacterId, out ActionBarLayout held))
            {
                held = ActionBarLayout.Default;
            }

            ActionBarLayoutPush.Send(_outbox, context.ClientId, in held);
        }
    }
}
