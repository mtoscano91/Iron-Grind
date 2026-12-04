using System;

namespace IronGrind.Client.Requests
{
    /// <summary>
    /// The target id the client last asked the server for (Client State Mirror Story 004). Story 006 reads it to decide
    /// the hostile / friendly slot; this class does not classify.
    /// </summary>
    public sealed class ClientTargetSelection
    {
        /// <summary>The id of the last <c>SetTarget</c> that was actually sent (0 = cleared or none yet).</summary>
        public uint LastSentTargetId { get; private set; }

        /// <summary>
        /// Counts the <c>SetTarget</c> messages actually sent (Story 006). It goes up by one on every successful send,
        /// including a send of the same id again; a refused send leaves it unchanged.
        /// </summary>
        public int SelectionSerial { get; private set; }

        /// <summary>
        /// Raised after every successful send is recorded (after <see cref="SelectionSerial"/> goes up), with the sent
        /// target id (0 = clear). The target mirror subscribes so no selection is lost between view reads.
        /// </summary>
        internal event Action<uint> Recorded;

        internal void RecordSent(uint targetEntityId)
        {
            LastSentTargetId = targetEntityId;
            SelectionSerial++;
            Action<uint> handler = Recorded;
            handler?.Invoke(targetEntityId);
        }
    }
}
