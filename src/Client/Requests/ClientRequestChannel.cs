using System;
using IronGrind.Client.Session;

namespace IronGrind.Client.Requests
{
    /// <summary>
    /// Shared send path of the client request senders: hands a body to <see cref="ClientZoneSession.TrySendRequest"/> and
    /// logs one warning per sender per entry (<see cref="ClientZoneSession.EntryCount"/> re-arms it) when nothing was sent:
    /// one for "not Entered", one for a refusal while Entered (no local entity id, or a body over the session's limit).
    /// </summary>
    internal sealed class ClientRequestChannel
    {
        private readonly ClientZoneSession _session;
        private readonly string _notEnteredWarning;
        private readonly string _refusedWarning;
        private bool _hasWarnedNotEntered;
        private uint _notEnteredWarnedAtEntry;
        private bool _hasWarnedRefused;
        private uint _refusedWarnedAtEntry;

        public ClientRequestChannel(ClientZoneSession session, string senderName)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _notEnteredWarning = "Client request not sent by " + senderName + ": the zone session is not Entered.";
            _refusedWarning = "Client request not sent by " + senderName
                + ": the zone session is Entered but refused it (no local entity id, or body over the size limit).";
        }

        public ClientZoneSession Session => _session;

        public bool Send(ushort messageTypeId, ReadOnlySpan<byte> body)
        {
            if (_session.TrySendRequest(messageTypeId, body))
            {
                return true;
            }

            uint entry = _session.EntryCount;
            if (_session.State != ClientZoneSessionState.Entered)
            {
                if (!_hasWarnedNotEntered || _notEnteredWarnedAtEntry != entry)
                {
                    _hasWarnedNotEntered = true;
                    _notEnteredWarnedAtEntry = entry;
                    UnityEngine.Debug.LogWarning(_notEnteredWarning);
                }
            }
            else if (!_hasWarnedRefused || _refusedWarnedAtEntry != entry)
            {
                _hasWarnedRefused = true;
                _refusedWarnedAtEntry = entry;
                UnityEngine.Debug.LogWarning(_refusedWarning);
            }

            return false;
        }
    }
}
