using IronGrind.Networking;

namespace IronGrind.Client.Mirrors
{
    /// <summary>Who a <see cref="ChatLine"/> came from (Client State Mirror Story 011).</summary>
    public enum ChatLineKind : byte
    {
        /// <summary>A received <c>PartyChatMessage</c> not matched to one of the player's own lines.</summary>
        Member = 0,

        /// <summary>The player's own line, added by <see cref="ClientChatState.AddOwnLine"/>.</summary>
        Own = 1,

        /// <summary>A client-only line (cooldown, reconnected, party disbanded); never sent.</summary>
        Local = 2
    }

    /// <summary>State of an <see cref="ChatLineKind.Own"/> line (party-chat-panel.md "The player's own line").</summary>
    public enum ChatOwnLineState : byte
    {
        /// <summary>Not an own line.</summary>
        None = 0,

        /// <summary>Waiting for the server's answer.</summary>
        Sending = 1,

        /// <summary>The echo arrived.</summary>
        Sent = 2,

        /// <summary>Rejected, throttled, or no answer in time (see <see cref="ChatFailKind"/>).</summary>
        Failed = 3
    }

    /// <summary>Why an own line failed.</summary>
    public enum ChatFailKind : byte
    {
        /// <summary>Not failed.</summary>
        None = 0,

        /// <summary><c>PartyChatRejected</c>; see <see cref="ChatLine.RejectedReason"/>.</summary>
        Rejected = 1,

        /// <summary><c>PartyChatThrottled</c>.</summary>
        Throttled = 2,

        /// <summary>No echo within <see cref="ClientChatState.OWN_LINE_ECHO_TIMEOUT_SECONDS"/>; a late answer may still land.</summary>
        NoAnswer = 3
    }

    /// <summary>One line of the client chat history (Client State Mirror Story 011). Immutable; the state replaces it on change.</summary>
    public readonly struct ChatLine
    {
        /// <summary>Stable id, increasing from 1 and never reused by the same <see cref="ClientChatState"/>.</summary>
        public readonly uint LineId;

        /// <summary>Who the line came from.</summary>
        public readonly ChatLineKind Kind;

        /// <summary>Sender entity id: set for Member lines and for own lines matched by their echo; otherwise 0.</summary>
        public readonly uint SenderEntityId;

        /// <summary>Server-sourced sender name (same rule as <see cref="SenderEntityId"/>); otherwise empty.</summary>
        public readonly string SenderName;

        /// <summary>The line's text.</summary>
        public readonly string Text;

        /// <summary>Own-line state; <see cref="ChatOwnLineState.None"/> for Member and Local lines.</summary>
        public readonly ChatOwnLineState OwnState;

        /// <summary>Why an own line failed; <see cref="ChatFailKind.None"/> unless <see cref="OwnState"/> is Failed.</summary>
        public readonly ChatFailKind FailKind;

        /// <summary>The rejection reason; meaningful only when <see cref="FailKind"/> is <see cref="ChatFailKind.Rejected"/>.</summary>
        public readonly PartyChatRejectedReason RejectedReason;

        internal ChatLine(uint lineId, ChatLineKind kind, uint senderEntityId, string senderName, string text,
            ChatOwnLineState ownState, ChatFailKind failKind, PartyChatRejectedReason rejectedReason)
        {
            LineId = lineId;
            Kind = kind;
            SenderEntityId = senderEntityId;
            SenderName = senderName ?? string.Empty;
            Text = text ?? string.Empty;
            OwnState = ownState;
            FailKind = failKind;
            RejectedReason = rejectedReason;
        }

        internal ChatLine WithSent(uint senderEntityId, string senderName)
            => new ChatLine(LineId, Kind, senderEntityId, senderName, Text, ChatOwnLineState.Sent, ChatFailKind.None, default);

        internal ChatLine WithFailed(ChatFailKind failKind, PartyChatRejectedReason reason)
            => new ChatLine(LineId, Kind, SenderEntityId, SenderName, Text, ChatOwnLineState.Failed, failKind, reason);
    }
}
