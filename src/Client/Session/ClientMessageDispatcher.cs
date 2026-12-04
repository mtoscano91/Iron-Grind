using System;
using System.Collections.Generic;
using IronGrind.Networking;
using UnityEngine;

namespace IronGrind.Client.Session
{
    /// <summary>Handles one server message body (the envelope or the 4-byte sub-message framing already removed).</summary>
    /// <param name="serverTick">The envelope's <c>ServerTickNumber</c> (for a batch sub-message, the batch's tick).</param>
    /// <param name="body">The message body; only valid during the call (copy what you need).</param>
    public delegate void ClientMessageHandler(uint serverTick, ReadOnlySpan<byte> body);

    /// <summary>A client state consumer that must forget its zone state when the session leaves <c>Entered</c>.</summary>
    public interface IClientZoneExitListener
    {
        /// <summary>
        /// Called once when the session leaves <see cref="ClientZoneSessionState.Entered"/> (reconnect begins or the
        /// session ends). The next entry's state arrives through <see cref="ClientZoneSession.SnapshotAssembled"/> and
        /// the messages that follow it.
        /// </summary>
        void OnZoneExit();
    }

    /// <summary>
    /// Routes the server messages <see cref="ClientZoneSession"/> does not handle itself to registered client state
    /// consumers (Client State Mirror Story 001). Messages are copied into a queue when they arrive and handled on the
    /// main thread by <see cref="Drain"/> (ADR-008). Every envelope id in the batch range
    /// (<see cref="BatchMessageTypeIds.IsBatch"/>, CR-NET-7.7) is unpacked into its sub-messages, each dispatched as if
    /// it had arrived alone with the batch's tick.
    /// </summary>
    /// <remarks>
    /// <para>The session only forwards messages while <c>Entered</c>; before that it calls
    /// <see cref="RecordDroppedBeforeEntry"/> (the snapshot covers earlier zone traffic; ADR-015 allows drop).</para>
    /// <para>Allocation free in steady state: the queue keeps two reusable byte buffers and entry arrays that only grow
    /// (warm-up), up to <see cref="MAX_QUEUE_BYTES"/> / <see cref="MAX_QUEUE_ENTRIES"/>; past that a message is dropped
    /// and counted (<see cref="QueueOverflowCount"/>), so a stalled <see cref="Drain"/> cannot grow memory without
    /// bound. A message type with no handler is dropped when it arrives, counted, and logged once per type id.</para>
    /// <para>Single-threaded by design: NGO raises its unnamed-message receive callback (in <c>NgoZoneClientTransport</c>)
    /// from its main-thread network update and
    /// <see cref="Drain"/> runs from <c>Update</c>, so the queue only defers handlers out of the network callback
    /// (ADR-008); it does not cross threads and is not thread safe.</para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var dispatcher = new ClientMessageDispatcher();
    /// dispatcher.Register(SkillCooldownUpdate.MessageTypeId, (tick, body) => mirror.OnCooldownUpdate(tick, body));
    /// session.SetMessageDispatcher(dispatcher);
    /// // every frame, before the presenters:
    /// dispatcher.Drain();
    /// </code>
    /// </example>
    public sealed class ClientMessageDispatcher
    {
        /// <summary>Most message body bytes one queue holds between drains; more are dropped and counted.</summary>
        public const int MAX_QUEUE_BYTES = 1024 * 1024;

        /// <summary>Most messages one queue holds between drains; more are dropped and counted.</summary>
        public const int MAX_QUEUE_ENTRIES = 8192;

        private const int DEFAULT_QUEUE_BYTES = 4096;
        private const int DEFAULT_QUEUE_ENTRIES = 64;
        private const int BATCH_COUNT_SIZE = 2;

        private readonly Dictionary<ushort, ClientMessageHandler> _handlers = new Dictionary<ushort, ClientMessageHandler>();
        private readonly HashSet<ushort> _loggedUnhandled = new HashSet<ushort>();
        private readonly List<IClientZoneExitListener> _exitListeners = new List<IClientZoneExitListener>();

        private MessageQueue _incoming;
        private MessageQueue _draining;
        private bool _isDraining;
        private bool _exitDuringDrain;

        /// <summary>Creates a dispatcher with the default initial queue capacity.</summary>
        public ClientMessageDispatcher()
            : this(DEFAULT_QUEUE_BYTES, DEFAULT_QUEUE_ENTRIES)
        {
        }

        /// <summary>Creates a dispatcher with the given initial queue capacity (it grows when needed).</summary>
        /// <param name="initialQueueBytes">Initial byte capacity of each queue buffer; at least 1.</param>
        /// <param name="initialQueueEntries">Initial entry capacity of each queue; at least 1.</param>
        /// <exception cref="ArgumentOutOfRangeException">A capacity is below 1.</exception>
        public ClientMessageDispatcher(int initialQueueBytes, int initialQueueEntries)
        {
            if (initialQueueBytes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(initialQueueBytes));
            }

            if (initialQueueEntries < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(initialQueueEntries));
            }

            _incoming = new MessageQueue(initialQueueBytes, initialQueueEntries);
            _draining = new MessageQueue(initialQueueBytes, initialQueueEntries);
        }

        /// <summary>Messages dropped because they arrived while the session was not <c>Entered</c>.</summary>
        public int DroppedBeforeEntryCount { get; private set; }

        /// <summary>Single messages (not batch sub-messages) dropped because no handler is registered for their type.</summary>
        public int UnhandledCount { get; private set; }

        /// <summary>Batch sub-messages skipped by their length prefix because no handler is registered for their type.</summary>
        public int SkippedSubMessageCount { get; private set; }

        /// <summary>Batches whose header or framing was malformed (the sub-messages before the fault are still dispatched).</summary>
        public int MalformedBatchCount { get; private set; }

        /// <summary>Handler and exit-listener calls that threw (logged; the drain continues).</summary>
        public int HandlerErrorCount { get; private set; }

        /// <summary>Messages dropped because the queue was at <see cref="MAX_QUEUE_BYTES"/> or <see cref="MAX_QUEUE_ENTRIES"/>.</summary>
        public int QueueOverflowCount { get; private set; }

        /// <summary>Messages waiting for the next <see cref="Drain"/>.</summary>
        public int QueuedCount => _incoming.Count;

        /// <summary>Registers the handler for one message type id.</summary>
        /// <param name="messageTypeId">The message type id (not a batch-range id).</param>
        /// <param name="handler">The handler.</param>
        /// <exception cref="ArgumentNullException"><paramref name="handler"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="messageTypeId"/> is a batch-range id.</exception>
        /// <exception cref="InvalidOperationException">A handler is already registered for <paramref name="messageTypeId"/>.</exception>
        public void Register(ushort messageTypeId, ClientMessageHandler handler)
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            if (BatchMessageTypeIds.IsBatch(messageTypeId))
            {
                throw new ArgumentException("Batch-range ids are unpacked by the dispatcher; register the sub-message type instead.", nameof(messageTypeId));
            }

            if (_handlers.ContainsKey(messageTypeId))
            {
                throw new InvalidOperationException("A handler is already registered for message type 0x" + messageTypeId.ToString("X4") + ".");
            }

            _handlers.Add(messageTypeId, handler);
        }

        /// <summary>Adds a consumer to call when the session leaves <c>Entered</c>.</summary>
        /// <param name="listener">The listener.</param>
        /// <exception cref="ArgumentNullException"><paramref name="listener"/> is null.</exception>
        public void AddZoneExitListener(IClientZoneExitListener listener)
        {
            if (listener == null)
            {
                throw new ArgumentNullException(nameof(listener));
            }

            _exitListeners.Add(listener);
        }

        /// <summary>
        /// Accepts one message received while the session is <c>Entered</c>: a batch is unpacked, a message with a
        /// handler is copied into the queue, anything else is dropped and counted. Called by <see cref="ClientZoneSession"/>.
        /// </summary>
        /// <param name="messageTypeId">The envelope's message type id.</param>
        /// <param name="serverTick">The envelope's server tick.</param>
        /// <param name="body">The bytes after the 10-byte envelope.</param>
        public void Accept(ushort messageTypeId, uint serverTick, ReadOnlySpan<byte> body)
        {
            if (BatchMessageTypeIds.IsBatch(messageTypeId))
            {
                AcceptBatch(serverTick, body);
                return;
            }

            if (!_handlers.ContainsKey(messageTypeId))
            {
                UnhandledCount++;
                LogUnhandledOnce(messageTypeId);
                return;
            }

            Enqueue(messageTypeId, serverTick, body);
        }

        /// <summary>Counts one message dropped because the session was not <c>Entered</c>. Called by <see cref="ClientZoneSession"/>.</summary>
        public void RecordDroppedBeforeEntry()
        {
            DroppedBeforeEntryCount++;
        }

        /// <summary>
        /// The session left <c>Entered</c>: clears the queue (including the rest of a drain in progress) and calls
        /// every exit listener once. Called by <see cref="ClientZoneSession"/>.
        /// </summary>
        public void OnZoneExit()
        {
            _incoming.Clear();
            if (_isDraining)
            {
                _exitDuringDrain = true;
            }

            for (int i = 0; i < _exitListeners.Count; i++)
            {
                try
                {
                    _exitListeners[i].OnZoneExit();
                }
                catch (Exception ex)
                {
                    HandlerErrorCount++;
                    Debug.LogError("[ClientMessageDispatcher] zone exit listener threw " + ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        /// <summary>
        /// Runs the queued messages' handlers in arrival order. Call once per frame on the main thread, before the
        /// presenters read the views. A handler that throws is logged and the drain continues. Messages accepted while
        /// draining wait for the next drain; a nested call does nothing.
        /// </summary>
        public void Drain()
        {
            if (_isDraining || _incoming.Count == 0)
            {
                return;
            }

            MessageQueue batch = _incoming;
            _incoming = _draining;
            _draining = batch;
            _isDraining = true;
            _exitDuringDrain = false;
            try
            {
                for (int i = 0; i < batch.Count && !_exitDuringDrain; i++)
                {
                    QueuedMessage message = batch.Entries[i];
                    if (!_handlers.TryGetValue(message.TypeId, out ClientMessageHandler handler))
                    {
                        continue;
                    }

                    try
                    {
                        handler(message.Tick, new ReadOnlySpan<byte>(batch.Data, message.Offset, message.Length));
                    }
                    catch (Exception ex)
                    {
                        HandlerErrorCount++;
                        Debug.LogError("[ClientMessageDispatcher] handler for 0x" + message.TypeId.ToString("X4") + " threw "
                            + ex.GetType().Name + ": " + ex.Message);
                    }
                }
            }
            finally
            {
                batch.Clear();
                _isDraining = false;
                _exitDuringDrain = false;
            }
        }

        private void AcceptBatch(uint serverTick, ReadOnlySpan<byte> body)
        {
            if (body.Length < BATCH_COUNT_SIZE)
            {
                MalformedBatchCount++;
                return;
            }

            int count = body[0] | (body[1] << 8);
            int offset = BATCH_COUNT_SIZE;
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> rest = body.Slice(offset);
                if (!BatchSubMessageFraming.TryReadHeader(rest, out ushort bodySize, out ushort subTypeId)
                    || bodySize > rest.Length - BatchSubMessageFraming.SubMessageHeaderSize)
                {
                    MalformedBatchCount++;
                    return;
                }

                if (_handlers.ContainsKey(subTypeId))
                {
                    Enqueue(subTypeId, serverTick, rest.Slice(BatchSubMessageFraming.SubMessageHeaderSize, bodySize));
                }
                else
                {
                    SkippedSubMessageCount++;
                    LogUnhandledOnce(subTypeId);
                }

                offset += BatchSubMessageFraming.SubMessageHeaderSize + bodySize;
            }

            if (offset != body.Length)
            {
                // More bytes than the declared count covers: the count does not match (CR-NET-7.7).
                MalformedBatchCount++;
            }
        }

        private void Enqueue(ushort messageTypeId, uint serverTick, ReadOnlySpan<byte> body)
        {
            if (!_incoming.TryAdd(messageTypeId, serverTick, body))
            {
                QueueOverflowCount++;
            }
        }

        private void LogUnhandledOnce(ushort messageTypeId)
        {
            if (_loggedUnhandled.Add(messageTypeId))
            {
                Debug.Log("[ClientMessageDispatcher] no handler for message type 0x" + messageTypeId.ToString("X4") + "; dropping (logged once)");
            }
        }

        private struct QueuedMessage
        {
            public ushort TypeId;
            public uint Tick;
            public int Offset;
            public int Length;
        }

        /// <summary>Reusable byte buffer + entry array; grows by doubling up to the caps, never shrinks.</summary>
        private sealed class MessageQueue
        {
            public byte[] Data;
            public QueuedMessage[] Entries;
            public int Count;
            private int _used;

            public MessageQueue(int bytes, int entries)
            {
                Data = new byte[Math.Min(bytes, MAX_QUEUE_BYTES)];
                Entries = new QueuedMessage[Math.Min(entries, MAX_QUEUE_ENTRIES)];
            }

            public bool TryAdd(ushort typeId, uint tick, ReadOnlySpan<byte> body)
            {
                int needed = _used + body.Length;
                if (Count >= MAX_QUEUE_ENTRIES || needed > MAX_QUEUE_BYTES)
                {
                    return false;
                }

                if (Count == Entries.Length)
                {
                    Array.Resize(ref Entries, Math.Min(Entries.Length * 2, MAX_QUEUE_ENTRIES));
                }

                if (needed > Data.Length)
                {
                    int size = Data.Length;
                    while (size < needed)
                    {
                        size *= 2;
                    }

                    Array.Resize(ref Data, Math.Min(size, MAX_QUEUE_BYTES));
                }

                body.CopyTo(new Span<byte>(Data, _used, body.Length));
                Entries[Count] = new QueuedMessage { TypeId = typeId, Tick = tick, Offset = _used, Length = body.Length };
                Count++;
                _used = needed;
                return true;
            }

            public void Clear()
            {
                Count = 0;
                _used = 0;
            }
        }
    }
}
