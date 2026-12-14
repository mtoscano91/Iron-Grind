using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.ServerLogic.ZoneInstancing
{
    /// <summary>
    /// Admission half of player entry (<c>zone-instancing.md</c> CR-ZI-8 steps 3-5, CR-ZI-7, EC-ZI-1, EC-ZI-4,
    /// AC-ZI-4, AC-ZI-27). Zone Instancing Story 009.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="BeginEntry"/> runs on the tick thread with an already-decoded <see cref="ZoneEntryRequest"/>. Order
    /// of checks: (0) a connection the directory already maps is ignored with one warning
    /// (<c>EntryHandshakeAlreadyAdmitted</c>); (1) a load already pending for the connection is ignored with one warning
    /// (<c>EntryHandshakeDuplicate</c>); (2) wrong zone -> <c>ZoneDoesNotExist</c>; (3) token rejected -> the connection is
    /// closed with no message and no state change (CR-ZI-8 step 3, through the <see cref="IInboundTransportDisconnector"/>); the
    /// account comes from <see cref="IZoneEntryTokenValidator.TryValidate"/>, never from the client; (4) pre-check: zone not Active -> <c>ZoneDoesNotExist</c>, at cap -> <c>ZoneFull</c> with
    /// <see cref="ZONE_FULL_RETRY_AFTER_SECONDS"/>; (5) <c>LoadCharacter</c> is started and passed to
    /// <see cref="ITickCompletionQueue.Track{T}"/> in the same statement. A reply in (2)-(4) starts no load. Replies
    /// carry the zone id the client sent.
    /// </para>
    /// <para>
    /// The completion callback (in <c>Drain</c>, tick thread) re-checks state and capacity, allocates the slot,
    /// applies the loaded record in the same callback and hands the player to <see cref="IZoneEntryContinuation"/>.
    /// If <c>ApplyLoadedRecord</c> fails the slot is released and no persistence call follows. A connection removed
    /// while its load is pending is marked dropped: the callback sends nothing and allocates nothing. The service
    /// owns the <see cref="CancellationTokenSource"/> of each load and disposes it in the callback.
    /// </para>
    /// <para>
    /// <b>Duplicate character in flight (TD-078).</b> Pending loads are also keyed by <see cref="CharacterID"/>. A
    /// handshake for a character whose load is still in flight on another connection (neither holds a slot yet, so
    /// the directory cannot see the first) is treated like reclamation case (b): the first pending entry is dropped
    /// and that connection is closed with no message through <see cref="ZoneEntryReclamation.CloseConnection"/>
    /// (the same <see cref="IInboundTransportDisconnector"/> seam; without a reclamation service nothing is closed).
    /// The dropped load's callback finds no pending entry and does nothing (no slot, no save, no reply). The new
    /// handshake proceeds, so a character ends with at most one slot. The check runs after case (b), so a character
    /// that already holds an acked slot still ignores the new handshake and keeps its pending load untouched,
    /// and after the pre-check (4): a handshake the zone rejects (not Active, full) supersedes nothing, so the first
    /// entry stays pending and its connection open. The dropped entry's <see cref="CancellationTokenSource"/> is
    /// cancelled when it is superseded (the callback still disposes it).
    /// </para>
    /// <para>
    /// Source lifetime: disposed in the callback; disposed when <c>LoadCharacter</c> throws synchronously; cancelled
    /// but NOT disposed when <see cref="ITickCompletionQueue.Track{T}"/> throws (the running task holds the token and
    /// is orphaned on purpose, a failing Track is a programming error); NOT disposed for a task still incomplete at
    /// <c>DrainOnShutdown</c> (no callback runs).
    /// </para>
    /// <para>
    /// Failure cleanup: when <c>ApplyLoadedRecord</c> fails or throws, only the pool slot is released. Stat / Leveling
    /// writes already made by <c>ApplyLoadedRecord</c> are not rolled back (see the remarks of
    /// <c>CharacterPersistenceService.ApplyLoadedRecord</c>).
    /// </para>
    /// </remarks>
    public sealed class ZoneEntryAdmission : IClientConnectionListener
    {
        /// <summary>Default retry hint sent with <c>ZoneFull</c>.</summary>
        public const byte ZONE_FULL_RETRY_AFTER_SECONDS = 30;

        /// <summary>Session failure trigger: <c>LoadCharacter</c> or <c>Track</c> threw while starting the load.</summary>
        public const string TRIGGER_LOAD_START_FAILED = "LoadStartFailed";

        /// <summary>Session failure trigger: a later handshake for the same character replaced the in-flight entry.</summary>
        public const string TRIGGER_SUPERSEDED = "Superseded";

        /// <summary>Session failure trigger: the gateway evicted the character while its load was in flight.</summary>
        public const string TRIGGER_EVICTED = "Evicted";

        /// <summary>Session failure trigger: the connection was removed while its load was in flight.</summary>
        public const string TRIGGER_CLIENT_DROPPED = "ClientDropped";

        /// <summary>Session failure trigger: the load failed or returned no record.</summary>
        public const string TRIGGER_LOAD_FAILED = "LoadFailed";

        /// <summary>Session failure trigger: the zone no longer accepted the player when the load completed.</summary>
        public const string TRIGGER_RECHECK_REFUSED = "RecheckRefused";

        /// <summary>Session failure trigger: no slot could be allocated below the cap.</summary>
        public const string TRIGGER_SLOT_ALLOCATION_FAILED = "SlotAllocationFailed";

        /// <summary>Session failure trigger: <c>ApplyLoadedRecord</c> threw.</summary>
        public const string TRIGGER_APPLY_THREW = "ApplyThrew";

        /// <summary>Session failure trigger: <c>ApplyLoadedRecord</c> returned a failure code.</summary>
        public const string TRIGGER_APPLY_FAILED = "ApplyFailed";

        private const string LOG_PREFIX = "[ZoneEntryAdmission]";

        // Upper bound of the removed-connection record; a ghost that never reconnects leaves its id behind, so it is cleared when reached.
        private const int MAX_TRACKED_REMOVED_CLIENTS = 1024;

        private sealed class PendingEntry
        {
            public bool Dropped;
            public uint ClientId;
            public CharacterID Character;
            public CancellationTokenSource Cts;
            public AccountID Account;
            public bool SessionTracked;
            public ZoneID TargetZone;
        }

        // A token-path reconnect waiting for its purchase reconciliation (NPC Shop Story 008 D1); the session is Reconnecting.
        private sealed class PendingReconnect
        {
            public bool Dropped;
            public ZoneEntryRequest Request;
            public AccountID Account;
            public EntityID Entity;
            public byte SlotIndex;
            public uint OldClient;
            public Action EvictAfter; // a gateway Evict that arrived while reconciling (Story 008 review)
        }

        private readonly ZoneID _zone;
        private readonly ZoneSlotPool _pool;
        private readonly ZoneLifecycle _lifecycle;
        private readonly ICharacterPersistence _persistence;
        private readonly ILoadedRecordApplier _applier;
        private readonly ITickCompletionQueue _queue;
        private readonly IZoneEntryTokenValidator _validator;
        private readonly IInboundTransportDisconnector _disconnector;
        private readonly IClientMessageOutbox _outbox;
        private readonly IZoneEntryContinuation _continuation;
        private readonly IConnectionCharacterDirectory _directory;
        private readonly HashSet<uint> _admittedWarned = new HashSet<uint>();
        private readonly byte _retryAfterSeconds;
        private readonly Dictionary<uint, PendingEntry> _pending = new Dictionary<uint, PendingEntry>();
        private readonly HashSet<uint> _duplicateWarned = new HashSet<uint>();
        private readonly byte[] _replyBuffer = new byte[ZoneFullResponse.BodySize];
        private readonly ZoneEntryReclamation _reclamation;
        private readonly IServerTickSource _ticks;
        private IZoneEntryReservationSink _reservationSink;
        private IZoneReconnectSessionSink _reconnectSession;
        private IZoneReconnectContinuation _reconnectContinuation;
        private readonly HashSet<uint> _rejectedWarned = new HashSet<uint>();
        // Connections the transport already removed that held a character (reconnect liveness; see RemoveClient).
        private readonly HashSet<uint> _removedClients = new HashSet<uint>();
        private readonly IZoneEntrySessionSink _sessionSink;
        private readonly HashSet<uint> _inZoneWarned = new HashSet<uint>();
        private readonly Dictionary<CharacterID, PendingEntry> _pendingByCharacter = new Dictionary<CharacterID, PendingEntry>();
        private PendingPurchaseReconciler _reconciler;
        private ICurrencyService _currency;
        private ICurrencyStateRestore _currencyState;
        // Story 008: entries whose load waits for a reconciliation of the same character still running (a superseded or
        // dropped entry's refunds may still commit; a load started before them would read the older gold).
        private readonly Dictionary<CharacterID, PendingEntry> _deferredLoads = new Dictionary<CharacterID, PendingEntry>();
        private readonly Dictionary<uint, PendingReconnect> _pendingReconnects = new Dictionary<uint, PendingReconnect>();

        /// <summary>Creates the service for one zone.</summary>
        /// <param name="zone">The zone this process hosts; not <see cref="ZoneID.Invalid"/>.</param>
        /// <param name="pool">The slot pool.</param>
        /// <param name="lifecycle">Read for <see cref="ZoneLifecycle.AcceptsPlayers"/>.</param>
        /// <param name="persistence">Starts the character load.</param>
        /// <param name="applier">Applies the loaded record.</param>
        /// <param name="queue">Hands the load result back on the tick.</param>
        /// <param name="validator">Checks the session token and resolves the account.</param>
        /// <param name="disconnector">Closes a connection whose token is rejected (silent close, CR-ZI-8 step 3).</param>
        /// <param name="outbox">Receives the <see cref="ZoneFullResponse"/> replies.</param>
        /// <param name="continuation">Receives an admitted player.</param>
        /// <param name="directory">Tells which connections already play a character (Story 010); a handshake from one is ignored.</param>
        /// <param name="retryAfterSeconds">Retry hint of <c>ZoneFull</c>.</param>
        /// <param name="reclamation">Story 011: entering-slot tracking and stale slot reclamation; null disables cases (b) and (c) and the entering registration.</param>
        /// <param name="ticks">Optional tick source; stamps the <see cref="IZoneEntryReservationSink"/> call (0 when null).</param>
        /// <param name="sessionSink">Optional (Gateway Story 012): told when the token validated (Connecting), when the player is admitted (Connected) and when an accepted entry fails; null makes no calls.</param>
        /// <exception cref="ArgumentNullException">A reference argument is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="zone"/> is invalid.</exception>
        public ZoneEntryAdmission(ZoneID zone, ZoneSlotPool pool, ZoneLifecycle lifecycle, ICharacterPersistence persistence,
            ILoadedRecordApplier applier, ITickCompletionQueue queue, IZoneEntryTokenValidator validator,
            IInboundTransportDisconnector disconnector, IClientMessageOutbox outbox, IZoneEntryContinuation continuation, IConnectionCharacterDirectory directory,
            byte retryAfterSeconds = ZONE_FULL_RETRY_AFTER_SECONDS, ZoneEntryReclamation reclamation = null,
            IServerTickSource ticks = null, IZoneEntrySessionSink sessionSink = null)
        {
            _reclamation = reclamation;
            _sessionSink = sessionSink;
            _ticks = ticks;
            if (zone == ZoneID.Invalid)
            {
                throw new ArgumentException($"{LOG_PREFIX} zone must not be ZoneID.Invalid.", nameof(zone));
            }

            _zone = zone;
            _pool = pool ?? throw new ArgumentNullException(nameof(pool));
            _lifecycle = lifecycle ?? throw new ArgumentNullException(nameof(lifecycle));
            _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
            _queue = queue ?? throw new ArgumentNullException(nameof(queue));
            _validator = validator ?? throw new ArgumentNullException(nameof(validator));
            _disconnector = disconnector ?? throw new ArgumentNullException(nameof(disconnector));
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
            _continuation = continuation ?? throw new ArgumentNullException(nameof(continuation));
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            _retryAfterSeconds = retryAfterSeconds;
        }

        /// <summary>
        /// Registers the sink told right after each successful slot allocation (CR-ZI-8 step 4), before the continuation.
        /// Set once at construction time; without one the behavior is unchanged.
        /// </summary>
        /// <param name="sink">The reservation sink.</param>
        /// <exception cref="ArgumentNullException"><paramref name="sink"/> is null.</exception>
        /// <exception cref="InvalidOperationException">A sink is already set.</exception>
        public void SetReservationSink(IZoneEntryReservationSink sink)
        {
            if (sink == null)
                throw new ArgumentNullException(nameof(sink));
            if (_reservationSink != null)
                throw new InvalidOperationException($"{LOG_PREFIX} the reservation sink is already set.");

            _reservationSink = sink;
        }

        /// <summary>
        /// Registers the token-path reconnect seams (CR-TOK-9, CR-ZI-8 token path). Set once at construction time; without them a
        /// reconnect handshake is closed silently like any rejected token.
        /// </summary>
        /// <param name="session">The session transitions (Reconnecting, CR-NET-6.4, Connected).</param>
        /// <param name="continuation">Sends the snapshot and <c>SessionReady</c> to the reconnecting client.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        /// <exception cref="InvalidOperationException">The seams are already set.</exception>
        public void SetReconnectSeams(IZoneReconnectSessionSink session, IZoneReconnectContinuation continuation)
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));
            if (continuation == null)
                throw new ArgumentNullException(nameof(continuation));
            if (_reconnectSession != null)
                throw new InvalidOperationException($"{LOG_PREFIX} the reconnect seams are already set.");

            _reconnectSession = session;
            _reconnectContinuation = continuation;
            _reclamation?.SetReconnectSessionSink(session);
        }

        /// <summary>
        /// Registers the reconnect purchase reconciliation (NPC Shop Story 008, ADR-001 Decision 4). Set once at construction
        /// time; without it no purchase is reconciled on entry (the behaviour before Story 008, kept for rigs whose persistence
        /// has no purchase store).
        /// </summary>
        /// <remarks>
        /// Load path: after a successful <c>LoadCharacter</c> the entry stays pending while
        /// <see cref="PendingPurchaseReconciler.Reconcile"/> refunds into the loaded record (<see cref="LoadedRecordRefundGold"/>);
        /// the slot is allocated and the record applied only when it finished, so no gameplay request reaches the character
        /// before. A new handshake of a character whose reconciliation still runs starts its load only after that run ended.
        /// Re-auth path: after <c>TryBeginReconnect</c> the refunds are credited to the live Currency state
        /// (<see cref="CurrencyRefundGold"/>); the client is rebound and the session completed only when the run finished.
        /// A reconciliation failure never blocks the entry or the reconnect.
        /// </remarks>
        /// <param name="reconciler">The zone's reconciler.</param>
        /// <param name="currency">Credits re-auth refunds.</param>
        /// <param name="currencyState">Reads the re-auth refund base.</param>
        /// <exception cref="ArgumentNullException">An argument is null.</exception>
        /// <exception cref="InvalidOperationException">The reconciliation is already set.</exception>
        public void SetPurchaseReconciliation(PendingPurchaseReconciler reconciler, ICurrencyService currency,
            ICurrencyStateRestore currencyState)
        {
            if (reconciler == null)
                throw new ArgumentNullException(nameof(reconciler));
            if (currency == null)
                throw new ArgumentNullException(nameof(currency));
            if (currencyState == null)
                throw new ArgumentNullException(nameof(currencyState));
            if (_reconciler != null)
                throw new InvalidOperationException($"{LOG_PREFIX} the purchase reconciliation is already set.");

            _reconciler = reconciler;
            _currency = currency;
            _currencyState = currencyState;
        }

        /// <summary>Number of token-path reconnects waiting for their purchase reconciliation (Story 008). Test seam.</summary>
        internal int PendingReconnectCount => _pendingReconnects.Count;

        /// <summary>Number of entries whose load waits for a reconciliation of the same character (Story 008). Test seam.</summary>
        internal int DeferredLoadCount => _deferredLoads.Count;

        /// <summary>The registered reconciler, or null (Story 008). Test seam.</summary>
        internal PendingPurchaseReconciler Reconciler => _reconciler;

        /// <summary>
        /// Gateway <c>Evict</c> of an account whose token-path reconnect waits for its purchase reconciliation (Story 008 review):
        /// the eviction is held until the run ended, so the session-end save carries the credited refunds instead of overwriting
        /// the stored ones. When the run ends the session goes back to the ghost and <paramref name="evict"/> runs.
        /// </summary>
        /// <param name="account">The evicted account.</param>
        /// <param name="evict">Starts the eviction (the caller's usual path); runs once, on the tick.</param>
        /// <returns>True when a reconnect of <paramref name="account"/> was pending and the eviction is now held.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="evict"/> is null.</exception>
        public bool TryDeferEvictionUntilReconciled(AccountID account, Action evict)
        {
            if (evict == null)
                throw new ArgumentNullException(nameof(evict));

            foreach (PendingReconnect pending in _pendingReconnects.Values)
            {
                if (pending.Account == account)
                {
                    pending.EvictAfter += evict; // a second Evict while held also gets its result
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Logs one warning when the zone closes while purchase reconciliations still run (Story 008 review). Their store writes
        /// may still commit (the next load reads them) but no completion will run, so a refund already stored is not credited
        /// in memory and one not yet stored stays outstanding for the next reconnect. No effect without reconciliation.
        /// </summary>
        public void LogAbandonedReconciliations()
        {
            int running = _reconciler?.RunningCount ?? 0;
            if (running > 0)
            {
                Debug.LogWarning($"{LOG_PREFIX} PurchaseReconcileAbandoned: {running} reconciliation(s) still running at zone close " +
                    $"({_pendingReconnects.Count} reconnect(s), {_deferredLoads.Count} deferred load(s)); outstanding records stay for the next reconnect.");
            }
        }

        /// <summary>
        /// True while a <c>LoadCharacter</c> for <paramref name="character"/> is in flight (its handshake was accepted and
        /// the slot is not allocated yet). Authentication Story 013: an admitted entry does not time out while its load runs.
        /// No allocation.
        /// </summary>
        /// <param name="character">The character to check.</param>
        public bool IsLoadPending(CharacterID character) => _pendingByCharacter.ContainsKey(character);

        /// <summary>
        /// Gateway <c>Evict</c> while the character's load is in flight (Authentication Story 014): the pending entry is
        /// marked dropped (so the load's completion allocates no slot), the load is cancelled and the connection closed.
        /// </summary>
        /// <param name="character">The evicted account's character.</param>
        /// <returns>True when a pending load was dropped.</returns>
        public bool DropPendingFor(CharacterID character)
        {
            if (!_pendingByCharacter.TryGetValue(character, out PendingEntry entry))
            {
                return false;
            }

            uint clientId = entry.ClientId;
            DropPending(entry, TRIGGER_EVICTED);
            CancelLoad(entry);
            _reclamation?.CloseConnection(clientId);
            return true;
        }

        /// <summary>Number of connections with a load in flight.</summary>
        public int PendingCount => _pending.Count;

        /// <summary>Number of characters with a load in flight. Test seam for the TD-078 character key; equals <see cref="PendingCount"/> when nothing leaked.</summary>
        internal int PendingCharacterCount => _pendingByCharacter.Count;

        /// <summary>
        /// Starts one entry. Tick thread only. See the class remarks for the order of checks.
        /// </summary>
        /// <remarks>
        /// Admission reports to the optional <see cref="IZoneEntrySessionSink"/>: Connecting before the load starts,
        /// Connected on admission, and a failed entry with a trigger otherwise; the load-start catch paths report
        /// <see cref="TRIGGER_LOAD_START_FAILED"/> before rethrowing.
        /// </remarks>
        /// <param name="request">The decoded handshake.</param>
        /// <exception cref="ArgumentNullException">Thrown by <see cref="ITickCompletionQueue.Track{T}"/> for a null argument; also any exception
        /// <c>LoadCharacter</c> throws synchronously. The pending entry is cleaned up first and the client gets no reply.</exception>
        /// <exception cref="InvalidOperationException">Called off the tick thread (thrown by <see cref="ITickCompletionQueue.Track{T}"/>); the pending entry is cleaned up first.</exception>
        public void BeginEntry(in ZoneEntryRequest request)
        {
            uint clientId = request.ClientId;
            if (_directory.TryGetCharacterId(clientId, out _))
            {
                if (_admittedWarned.Add(clientId))
                {
                    Debug.LogWarning($"{LOG_PREFIX} EntryHandshakeAlreadyAdmitted: client {clientId} already plays a character; handshake ignored.");
                }

                return;
            }

            if (_pending.ContainsKey(clientId) || _pendingReconnects.ContainsKey(clientId))
            {
                if (_duplicateWarned.Add(clientId))
                {
                    Debug.LogWarning($"{LOG_PREFIX} EntryHandshakeDuplicate: client {clientId} sent a handshake while its load is pending; ignored.");
                }

                return;
            }

            if (request.TargetZone != _zone)
            {
                Reply(clientId, request.TargetZone, JoinRejectedReason.ZoneDoesNotExist, 0);
                return;
            }

            if (!_validator.TryValidate(in request, out AccountID account))
            {
                // CR-TOK-9 token path: a ghost session of the character with a matching token reconnects (no load).
                if (_reconnectSession != null && _reconnectContinuation != null
                    && _validator is IZoneReconnectTokenValidator reconnectValidator
                    && reconnectValidator.TryValidateReconnect(in request, out AccountID ghostAccount))
                {
                    BeginReconnect(in request, ghostAccount);
                    return;
                }

                // CR-ZI-8 step 3 / CR-TOK-9: silent close, no reply, no state change, not counted. The warning is dev-only and logged
                // once per connection (the set is bounded by connection removal), so bad handshakes cannot flood the log.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (_rejectedWarned.Add(clientId))
                {
                    Debug.LogWarning($"{LOG_PREFIX} EntryTokenRejected: client {clientId} presented no valid token for {request.Character}; connection closed.");
                }
#endif

                _disconnector.DisconnectClient(clientId);
                return;
            }

            // Story 011 case (b): a stale entering slot of the same character is reclaimed before anything else starts.
            if (_reclamation != null
                && _reclamation.PrepareHandshake(request.Character, clientId) == HandshakeDisposition.CharacterAlreadyInZone)
            {
                if (_inZoneWarned.Add(clientId))
                {
                    Debug.LogWarning($"{LOG_PREFIX} EntryHandshakeCharacterAlreadyInZone: character {request.Character} already holds an acked slot on another connection; handshake from client {clientId} ignored.");
                }

                return;
            }

            // The pre-check runs before anything is superseded: a handshake the zone rejects leaves the first entry untouched.
            if (!TryPreCheck(clientId, request.TargetZone, closeWhenNotActive: true))
            {
                return;
            }

            // TD-078: a load for the same character is in flight on another connection; the new handshake wins.
            if (_pendingByCharacter.TryGetValue(request.Character, out PendingEntry earlier))
            {
                uint earlierClient = earlier.ClientId;
                DropPending(earlier, TRIGGER_SUPERSEDED);
                CancelLoad(earlier);
                Debug.LogWarning($"{LOG_PREFIX} EntryHandshakeSupersededInFlight: character {request.Character} has a load in flight on client {earlierClient}; that entry is dropped and the connection closed in favour of client {clientId}.");
                _reclamation?.CloseConnection(earlierClient);
            }

            var cts = new CancellationTokenSource();
            var entry = new PendingEntry
            {
                ClientId = clientId, Character = request.Character, Cts = cts, Account = account, TargetZone = request.TargetZone
            };
            _pending[clientId] = entry;
            _pendingByCharacter[request.Character] = entry;
            ReportTokenAccepted(entry);

            if (!TryDeferLoad(entry))
            {
                StartLoad(entry);
            }
        }

        // Story 008: a reconciliation of this character still runs (superseded or dropped entry, whose refunds may still
        // commit): the load waits until it ended, so it reads the refunded gold. True when deferred.
        private bool TryDeferLoad(PendingEntry entry)
        {
            if (_reconciler == null || !_reconciler.IsRunning(entry.Character))
            {
                return false;
            }

            if (_deferredLoads.TryGetValue(entry.Character, out PendingEntry replaced))
            {
                replaced.Cts?.Dispose(); // never started; the entry was superseded in BeginEntry
            }

            _deferredLoads[entry.Character] = entry;
            return true;
        }

        // Starts LoadCharacter and tracks it in the same statement. Cleans the entry up and rethrows when either throws.
        private void StartLoad(PendingEntry entry)
        {
            uint clientId = entry.ClientId;
            ZoneID targetZone = entry.TargetZone;
            CharacterID character = entry.Character;
            AccountID account = entry.Account;
            CancellationTokenSource cts = entry.Cts;

            Task<CharacterLoadResult> load;
            // Dev evidence (Authentication Story 017, AC-AUTH-21): one line per LoadCharacter started.
            if (IronGrind.ServerLogic.ZoneServer.DevEvidenceLog.Enabled)
            {
                IronGrind.ServerLogic.ZoneServer.DevEvidenceLog.Write(LOG_PREFIX, $"LoadCharacter start client {clientId} {character}");
            }

            try
            {
                load = _persistence.LoadCharacter(character, account, cts.Token);
            }
            catch (Exception)
            {
                RemovePending(entry);
                ReportFailed(entry, TRIGGER_LOAD_START_FAILED);
                cts.Dispose();
                throw;
            }

            // Nothing may run between LoadCharacter and Track (ADR-011: started and tracked in the same statement).
            try
            {
                _queue.Track(load, cts, result => OnLoadCompleted(clientId, targetZone, character, account, entry, cts, result));
            }
            catch (Exception)
            {
                RemovePending(entry);
                ReportFailed(entry, TRIGGER_LOAD_START_FAILED);
                // Cancelled, not disposed: the running task holds the token. The task is orphaned on purpose; a
                // failing Track is a programming error.
                cts.Cancel();
                throw;
            }
        }

        /// <inheritdoc/>
        public void AddClient(uint clientId)
        {
            _removedClients.Remove(clientId); // a reused connection id is live again
            // Nothing to prepare: a handshake after AddClient is a fresh entry because RemoveClient cleared the table.
        }

        /// <inheritdoc/>
        public void RemoveClient(uint clientId)
        {
            _duplicateWarned.Remove(clientId);
            _admittedWarned.Remove(clientId);
            _inZoneWarned.Remove(clientId);
            _rejectedWarned.Remove(clientId);
            if (_directory.TryGetCharacterId(clientId, out _))
            {
                // A connection that played a character may be a ghost's old connection later: remember that it is gone.
                RememberRemoved(clientId);
            }

            _reclamation?.NoteConnectionRemoved(clientId); // Story 011 case (c): recorded here, reclaimed on the next tick.
            if (_pending.TryGetValue(clientId, out PendingEntry entry))
            {
                DropPending(entry, TRIGGER_CLIENT_DROPPED);
            }

            if (_pendingReconnects.TryGetValue(clientId, out PendingReconnect reconnect))
            {
                reconnect.Dropped = true; // Story 008: reverted to the ghost when its reconciliation ends
            }
        }

        // Records that a connection is gone; false when that was already known.
        private bool RememberRemoved(uint clientId)
        {
            if (_removedClients.Contains(clientId))
            {
                return false;
            }

            if (_removedClients.Count >= MAX_TRACKED_REMOVED_CLIENTS)
            {
                _removedClients.Clear();
            }

            return _removedClients.Add(clientId);
        }

        // Token-path reconnect (CR-TOK-9, CR-ZI-8 token path): no LoadCharacter; the ghost's slot and EntityID are reused.
        private void BeginReconnect(in ZoneEntryRequest request, AccountID account)
        {
            uint clientId = request.ClientId;
            if (!TryLocateGhostSlot(in request, account, out EntityID entity, out byte slotIndex, out uint oldClient))
            {
                return;
            }

            uint tick = _ticks?.ServerTickNumber ?? 0u;
            if (!_reconnectSession.TryBeginReconnect(account, tick))
            {
                CloseClient(clientId); // session end in flight or no longer a ghost: nothing changed
                return;
            }

            // From here the session is Reconnecting, which has no TTL: every failure must put it back to the ghost.
            if (_reconciler == null)
            {
                CompleteReconnect(in request, account, entity, slotIndex, oldClient, tick);
                return;
            }

            StartReconnectReconciliation(new PendingReconnect
            {
                Request = request, Account = account, Entity = entity, SlotIndex = slotIndex, OldClient = oldClient
            });
        }

        // Story 008 D1: refund outstanding purchases into the live gold before the client is bound (it sends nothing the
        // character handles until then). The run may finish synchronously, so the entry is registered first.
        private void StartReconnectReconciliation(PendingReconnect pending)
        {
            CharacterID character = pending.Request.Character;
            uint clientId = pending.Request.ClientId;
            _pendingReconnects[clientId] = pending;
            try
            {
                _reconciler.Reconcile(character, new CurrencyRefundGold(character, _currency, _currencyState),
                    _ => OnReconnectReconciled(pending));
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} ReconnectFailed: purchase reconciliation of {character} on client {clientId} could not start ({ex.GetType().Name}: {ex.Message}); reverting to ghost.");
                RemovePendingReconnect(pending);
                RevertReconnect(pending.Account, pending.Entity, pending.OldClient, clientId);
            }
        }

        // Story 008: the reconnect resumes once its reconciliation ended (refunded or not); a load deferred behind the run
        // starts in any case.
        private void OnReconnectReconciled(PendingReconnect pending)
        {
            RemovePendingReconnect(pending);
            try
            {
                ResumeReconnect(pending);
            }
            finally
            {
                StartDeferredLoad(pending.Request.Character);
            }
        }

        // Order: a deferred gateway Evict (back to the ghost, refunds credited, then the eviction saves it); a client removed
        // meanwhile (back to the ghost); a session no longer Reconnecting (something ended it: close the new client only);
        // a zone no longer accepting players (back to the ghost); otherwise rebind and complete. Credited refunds always stay.
        private void ResumeReconnect(PendingReconnect pending)
        {
            uint clientId = pending.Request.ClientId;
            if (pending.EvictAfter != null)
            {
                RevertReconnect(pending.Account, pending.Entity, pending.OldClient, clientId, closeNewClient: !pending.Dropped);
                RunDeferredEviction(pending);
            }
            else if (pending.Dropped)
            {
                Debug.LogWarning($"{LOG_PREFIX} ReconnectDroppedDuringReconciliation: client {clientId} of {pending.Request.Character} left while its purchases were reconciled; reverting to ghost.");
                RevertReconnect(pending.Account, pending.Entity, pending.OldClient, clientId, closeNewClient: false);
            }
            else if (!_reconnectSession.IsReconnecting(pending.Account))
            {
                Debug.LogWarning($"{LOG_PREFIX} ReconnectEndedDuringReconciliation: the session of {pending.Request.Character} is no longer Reconnecting; client {clientId} closed.");
                CloseClient(clientId);
            }
            else if (!_lifecycle.AcceptsPlayers)
            {
                Reply(clientId, pending.Request.TargetZone, JoinRejectedReason.ZoneDoesNotExist, 0);
                RevertReconnect(pending.Account, pending.Entity, pending.OldClient, clientId);
            }
            else
            {
                CompleteReconnect(in pending.Request, pending.Account, pending.Entity, pending.SlotIndex, pending.OldClient,
                    _ticks?.ServerTickNumber ?? 0u);
            }
        }

        private static void RunDeferredEviction(PendingReconnect pending)
        {
            try
            {
                pending.EvictAfter();
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} deferred eviction of {pending.Request.Character} threw ({ex.GetType().Name}: {ex.Message}).");
            }
        }

        private void RemovePendingReconnect(PendingReconnect pending)
        {
            uint clientId = pending.Request.ClientId;
            if (_pendingReconnects.TryGetValue(clientId, out PendingReconnect current) && ReferenceEquals(current, pending))
            {
                _pendingReconnects.Remove(clientId);
            }
        }

        // Rebinds and completes the session; any failure reverts to the ghost.
        private void CompleteReconnect(in ZoneEntryRequest request, AccountID account, EntityID entity, byte slotIndex, uint oldClient, uint tick)
        {
            uint clientId = request.ClientId;
            bool completed = false;
            try
            {
                completed = RebindAndComplete(in request, account, entity, slotIndex, oldClient, tick);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} ReconnectFailed: reconnect of {request.Character} on client {clientId} threw ({ex.GetType().Name}: {ex.Message}); reverting to ghost.");
            }

            if (!completed)
            {
                RevertReconnect(account, entity, oldClient, clientId);
            }
        }

        // Lifecycle check and slot lookup. Replies and closes the new connection itself when the reconnect cannot start.
        private bool TryLocateGhostSlot(in ZoneEntryRequest request, AccountID account, out EntityID entity, out byte slotIndex, out uint oldClient)
        {
            uint clientId = request.ClientId;
            slotIndex = 0;
            oldClient = 0u;
            if (!_lifecycle.AcceptsPlayers)
            {
                // Step 3: a match while the zone is not Active -> ZoneDoesNotExist, then close.
                Reply(clientId, request.TargetZone, JoinRejectedReason.ZoneDoesNotExist, 0);
                CloseClient(clientId);
                entity = EntityID.Invalid;
                return false;
            }

            if (!_pool.TryFindPlayerByCharacter(request.Character, out entity)
                || !_pool.TryGetPlayer(entity, out ZonePlayerSlot slot) || !(slot.Account == account)
                || !_pool.TryGetPlayerSlot(entity, out slotIndex))
            {
                Debug.LogWarning($"{LOG_PREFIX} ReconnectWithoutSlot: ghost session of {request.Character} holds no matching slot; client {clientId} closed.");
                CloseClient(clientId);
                return false;
            }

            oldClient = slot.ClientId;
            return true;
        }

        // Re-keys everything the old connection owned, completes the session and hands over to the continuation. False = failed.
        // Order: CompleteReconnect (Reconnecting -> Connected) runs BEFORE the continuation so SessionReady never precedes Connected.
        // A continuation failure after Connected is undone by RevertReconnect (the session machine reverts Connected -> ghost too).
        private bool RebindAndComplete(in ZoneEntryRequest request, AccountID account, EntityID entity, byte slotIndex, uint oldClient, uint tick)
        {
            uint clientId = request.ClientId;
            // The old transport connection is closed only while it is still live; one the transport already removed is skipped
            // (DisconnectClient on a gone id logs an error and can leave a pending-disconnect entry). The record is kept: a reconnect
            // that fails later puts the ghost back on the old id, and the next one must not close it again (TD-105).
            if (oldClient != clientId && RememberRemoved(oldClient))
            {
                CloseClient(oldClient);
            }

            _pool.RebindClient(entity, clientId);
            _reclamation?.RebindClient(oldClient, clientId, entity);
            if (IronGrind.ServerLogic.ZoneServer.DevEvidenceLog.Enabled)
            {
                IronGrind.ServerLogic.ZoneServer.DevEvidenceLog.Write(LOG_PREFIX, $"Reconnect client {clientId} {request.Character} -> {entity} (was client {oldClient})");
            }

            _reconnectSession.CompleteReconnect(account, request.Character, entity, tick);
            return _reconnectContinuation.OnPlayerReconnected(clientId, slotIndex, entity);
        }

        // Puts the ghost back as it was (slot, tracking, session with its original expiry) and closes the new connection
        // (unless the transport already removed it).
        private void RevertReconnect(AccountID account, EntityID entity, uint oldClient, uint newClient, bool closeNewClient = true)
        {
            try
            {
                _reclamation?.ForgetEntering(entity);
                _pool.RevertToGhost(entity, oldClient);
                _reconnectSession.RevertToGhost(account);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} reverting the failed reconnect of {entity} to ghost failed ({ex.GetType().Name}: {ex.Message}).");
            }

            if (closeNewClient)
            {
                CloseClient(newClient);
            }
        }

        // Closes a transport connection; a shut-down transport throws and is logged, not rethrown.
        private void CloseClient(uint clientId)
        {
            try
            {
                _disconnector.DisconnectClient(clientId);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} closing client {clientId} failed ({ex.GetType().Name}: {ex.Message}).");
            }
        }

        // Cancels the load of a superseded entry; the callback still disposes the source. A disposed source is ignored.
        private static void CancelLoad(PendingEntry entry)
        {
            try
            {
                entry.Cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        // Marks the entry dropped and removes both of its keys (only if they still point at this entry).
        private void DropPending(PendingEntry entry, string sessionTrigger)
        {
            entry.Dropped = true;
            RemovePending(entry);
            _duplicateWarned.Remove(entry.ClientId);
            ReportFailed(entry, sessionTrigger);
        }

        // Gateway Story 012: the session sink hears about an accepted entry once (Connecting), then once more (Connected or failed).
        private void ReportTokenAccepted(PendingEntry entry)
        {
            if (_sessionSink == null)
            {
                return;
            }

            try
            {
                _sessionSink.OnTokenAccepted(entry.Account, entry.ClientId, _ticks?.ServerTickNumber ?? 0u);
                entry.SessionTracked = true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} session sink OnTokenAccepted threw for client {entry.ClientId}.\n{ex}");
            }
        }

        private void ReportFailed(PendingEntry entry, string trigger)
        {
            if (_sessionSink == null || !entry.SessionTracked)
            {
                return;
            }

            entry.SessionTracked = false;
            try
            {
                _sessionSink.OnEntryFailed(entry.Account, trigger);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} session sink OnEntryFailed threw for client {entry.ClientId}.\n{ex}");
            }
        }

        private void ReportAdmitted(PendingEntry entry, CharacterID character)
        {
            if (_sessionSink == null || !entry.SessionTracked)
            {
                return;
            }

            entry.SessionTracked = false;
            try
            {
                _sessionSink.OnEntryAdmitted(entry.Account, character, _ticks?.ServerTickNumber ?? 0u);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} session sink OnEntryAdmitted threw for client {entry.ClientId}.\n{ex}");
            }
        }

        // Removes the entry from both maps, never an entry that replaced it under the same key.
        private void RemovePending(PendingEntry entry)
        {
            if (_pending.TryGetValue(entry.ClientId, out PendingEntry byClient) && ReferenceEquals(byClient, entry))
            {
                _pending.Remove(entry.ClientId);
            }

            if (_pendingByCharacter.TryGetValue(entry.Character, out PendingEntry byCharacter) && ReferenceEquals(byCharacter, entry))
            {
                _pendingByCharacter.Remove(entry.Character);
            }
        }

        // Zone not Active or at cap -> reply and report false.
        private bool TryPreCheck(uint clientId, ZoneID sentZone, bool closeWhenNotActive = false)
        {
            if (!_lifecycle.AcceptsPlayers)
            {
                Reply(clientId, sentZone, JoinRejectedReason.ZoneDoesNotExist, 0);
                if (closeWhenNotActive)
                {
                    // CR-ZI-8 steps 3/4: send ZoneDoesNotExist, then close.
                    _disconnector.DisconnectClient(clientId);
                }

                return false;
            }

            if (_pool.OccupiedPlayerCount >= _pool.MaxPlayers)
            {
                Reply(clientId, sentZone, JoinRejectedReason.ZoneFull, _retryAfterSeconds);
                return false;
            }

            return true;
        }

        private void OnLoadCompleted(uint clientId, ZoneID targetZone, CharacterID character, AccountID account,
            PendingEntry entry, CancellationTokenSource cts, TickTaskResult<CharacterLoadResult> result)
        {
            cts.Dispose();
            if (entry.Dropped)
            {
                return;
            }

            bool loaded = result.Status == TickTaskStatus.Completed && result.Value.Code == CharacterLoadCode.Success
                && result.Value.Record != null;
            if (loaded && _reconciler != null && TryStartEntryReconciliation(entry, targetZone, result.Value))
            {
                return; // Story 008: the entry stays pending until its purchases are reconciled
            }

            RemovePending(entry);
            _duplicateWarned.Remove(clientId);
            if (!loaded)
            {
                string why = result.Status != TickTaskStatus.Completed
                    ? result.Status.ToString()
                    : result.Value.Code == CharacterLoadCode.Success ? "NullRecord" : result.Value.Code.ToString();
                Debug.LogWarning($"{LOG_PREFIX} LoadCharacter failed for client {clientId} ({why}); entry rejected.");
                ReportFailed(entry, TRIGGER_LOAD_FAILED);
                Reply(clientId, targetZone, JoinRejectedReason.LoadCharacterFailed, 0);
                return;
            }

            AdmitLoaded(entry, targetZone, result.Value.Record);
        }

        // Story 008 D1: refunds outstanding purchases into the loaded record before it is applied. False (logged) when the
        // run could not start; the entry is then admitted without reconciliation. True whenever the callback ran, even if an
        // exception followed, so the entry is never admitted twice.
        private bool TryStartEntryReconciliation(PendingEntry entry, ZoneID targetZone, CharacterLoadResult loaded)
        {
            bool callbackRan = false;
            try
            {
                _reconciler.Reconcile(entry.Character, new LoadedRecordRefundGold(loaded.Record), _ =>
                {
                    callbackRan = true;
                    OnEntryReconciled(entry, targetZone, loaded.Record);
                });
                return true;
            }
            catch (Exception ex) when (callbackRan)
            {
                Debug.LogError($"{LOG_PREFIX} purchase reconciliation of {entry.Character} threw after its completion ({ex.GetType().Name}: {ex.Message}).");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LOG_PREFIX} CRITICAL PurchaseReconcileNotStarted: {entry.Character} on client {entry.ClientId} ({ex.GetType().Name}: {ex.Message}); admitted without reconciliation.");
                return false;
            }
        }

        // Story 008: the reconciliation of a loaded entry ended. A dropped or superseded entry allocates nothing; a load
        // deferred behind this run starts now.
        private void OnEntryReconciled(PendingEntry entry, ZoneID targetZone, CharacterRecord record)
        {
            try
            {
                if (!entry.Dropped)
                {
                    RemovePending(entry);
                    _duplicateWarned.Remove(entry.ClientId);
                    AdmitLoaded(entry, targetZone, record);
                }
            }
            finally
            {
                StartDeferredLoad(entry.Character);
            }
        }

        // Story 008: starts the load of an entry that waited for a reconciliation of the same character.
        private void StartDeferredLoad(CharacterID character)
        {
            if (!_deferredLoads.TryGetValue(character, out PendingEntry deferred))
            {
                return;
            }

            _deferredLoads.Remove(character);
            if (deferred.Dropped)
            {
                deferred.Cts?.Dispose();
                return;
            }

            try
            {
                StartLoad(deferred);
            }
            catch (Exception ex)
            {
                // StartLoad already removed the entry and reported the failure.
                Debug.LogError($"{LOG_PREFIX} deferred LoadCharacter of {character} for client {deferred.ClientId} could not start ({ex.GetType().Name}: {ex.Message}).");
            }
        }

        // Re-check, slot allocation and ApplyLoadedRecord of a loaded (and, with Story 008, reconciled) record.
        private void AdmitLoaded(PendingEntry entry, ZoneID targetZone, CharacterRecord record)
        {
            uint clientId = entry.ClientId;
            CharacterID character = entry.Character;
            AccountID account = entry.Account;

            // Re-check (EC-ZI-1, AC-ZI-27, EC-ZI-4): the loaded record is discarded on any refusal.
            if (!TryPreCheck(clientId, targetZone))
            {
                ReportFailed(entry, TRIGGER_RECHECK_REFUSED);
                return;
            }

            if (!_pool.TryAllocatePlayer(_zone, character, account, clientId, out byte slot, out EntityID entityId))
            {
                Debug.LogError($"{LOG_PREFIX} TryAllocatePlayer failed below the cap for client {clientId} in {_zone} (EntityID counter exhausted?).");
                ReportFailed(entry, TRIGGER_SLOT_ALLOCATION_FAILED);
                Reply(clientId, targetZone, JoinRejectedReason.Other, 0);
                return;
            }

            _reservationSink?.OnSlotAllocated(character, _ticks?.ServerTickNumber ?? 0u);

            CharacterLoadCode applied;
            try
            {
                applied = _applier.ApplyLoadedRecord(entityId, record);
            }
            catch (Exception ex)
            {
                _pool.ReleasePlayer(entityId);
                Debug.LogError($"{LOG_PREFIX} ApplyLoadedRecord threw for client {clientId}; slot released.\n{ex}");
                ReportFailed(entry, TRIGGER_APPLY_THREW);
                Reply(clientId, targetZone, JoinRejectedReason.LoadCharacterFailed, 0);
                return;
            }

            if (applied == CharacterLoadCode.ItemDatabaseMiss)
            {
                // Success with a warning (Character Persistence Story 005): a gear slot was left empty; the player is admitted.
                Debug.LogWarning($"{LOG_PREFIX} ApplyLoadedRecord returned ItemDatabaseMiss for client {clientId}; admitted with an empty gear slot.");
            }
            else if (applied != CharacterLoadCode.Success)
            {
                Debug.LogWarning($"{LOG_PREFIX} ApplyLoadedRecord returned {applied} for client {clientId}; slot released.");
                _pool.ReleasePlayer(entityId);
                ReportFailed(entry, TRIGGER_APPLY_FAILED);
                Reply(clientId, targetZone, JoinRejectedReason.LoadCharacterFailed, 0);
                return;
            }

            _reclamation?.RegisterEntering(clientId, entityId); // Story 011: the slot is entering until its ZoneEntryAck.
            if (IronGrind.ServerLogic.ZoneServer.DevEvidenceLog.Enabled)
            {
                IronGrind.ServerLogic.ZoneServer.DevEvidenceLog.Write(LOG_PREFIX, $"LoadCharacter ok client {clientId} {character} -> {entityId}");
            }

            ReportAdmitted(entry, character); // Gateway Story 012: the session is Connected once the slot exists.
            _continuation.OnPlayerAdmitted(clientId, slot, entityId);
        }

        private void Reply(uint clientId, ZoneID sentZone, JoinRejectedReason reason, byte retryAfterSeconds)
        {
            var reply = new ZoneFullResponse(sentZone, reason, retryAfterSeconds);
            int size = ZoneFullResponseCodec.WriteBody(_replyBuffer, in reply);
            _outbox.Enqueue(clientId, ZoneFullResponse.MessageTypeId, new ReadOnlySpan<byte>(_replyBuffer, 0, size), isCapExempt: false);
        }
    }
}
