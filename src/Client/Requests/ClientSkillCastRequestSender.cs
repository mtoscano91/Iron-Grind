using IronGrind.CombatUI;
using IronGrind.Client.Session;
using IronGrind.Networking;
using IronGrind.SkillSystem;

namespace IronGrind.Client.Requests
{
    /// <summary>Client implementation of <see cref="ISkillCastRequestSender"/>: encodes and sends <c>SkillCastRequest</c> (0x0308, U-U). Main thread only.</summary>
    public sealed class ClientSkillCastRequestSender : ISkillCastRequestSender
    {
        private readonly ClientRequestChannel _channel;
        private readonly byte[] _body = new byte[SkillCastRequest.BodySize];

        /// <summary>Creates the sender.</summary>
        /// <param name="session">The zone session that carries the request.</param>
        public ClientSkillCastRequestSender(ClientZoneSession session)
        {
            _channel = new ClientRequestChannel(session, nameof(ClientSkillCastRequestSender));
        }

        /// <summary>
        /// Sends a cast request; caster = the session's local entity id, client tick = the last server tick the session has seen.
        /// Nothing is sent (one warning per entry) while the session is not Entered.
        /// </summary>
        /// <param name="skillId">The skill to cast.</param>
        /// <param name="targetEntityId">The cast target.</param>
        public void SendSkillCastRequest(SkillID skillId, uint targetEntityId)
        {
            ClientZoneSession session = _channel.Session;
            SkillCastRequestCodec.WriteBody(_body, new SkillCastRequest(session.LocalEntityId, skillId.Value, targetEntityId, session.LastServerTick));
            _channel.Send(SkillCastRequest.MessageTypeId, _body);
        }
    }
}
