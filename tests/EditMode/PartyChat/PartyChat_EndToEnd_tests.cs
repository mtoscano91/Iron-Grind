#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency; // CharacterID
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.PartySystem;
using IronGrind.ServerLogic.Gateway;
using IronGrind.ServerLogic.Gateway.Link;
using IronGrind.ServerLogic.PartyChat;
using IronGrind.ServerLogic.PartySystem;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.SkillSystem;
using IronGrind.Tests.EditMode.CharacterPersistence;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.PartyChat
{
    /// <summary>
    /// Party Chat Story 007 (TR-pc-007, production/epics/party-chat/story-007-end-to-end-party-chat.md): party chat through the
    /// real gateway admission, inbound intake, dispatcher and tick of the composed zone server. Parties are formed through the
    /// real invite / accept handlers. AC-1 delivery set (sender echo, party member, bystanders), AC-2 a Dead member still
    /// receives, AC-3 an OutOfZone sender is rejected, AC-4 a ghost period and a token reconnect (no replay, the throttle
    /// survives), AC-5 the measured wire bytes of a full 4-member party at the rate limit, AC-6 no unexpected log entries.
    /// The rig helpers are copied from ConsumableUse_EndToEnd_Tests (no shared extract).
    /// </summary>
    [TestFixture]
    internal sealed class PartyChat_EndToEnd_Tests
    {
        // Client id == character id for every player, so an invite / response names the character by the client id.
        private const uint CHAR_A = 31u;
        private const uint CHAR_B = 32u;
        private const uint CHAR_C = 33u;
        private const uint CHAR_D = 34u;
        private const uint CHAR_E = 35u;
        private const uint CLIENT_A_RECONNECTED = 36u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const byte CLASS_WARRIOR = 0;
        private const uint SKILL_HIT = 202u;
        private const uint REQ_RECONNECT = 90u;
        private const uint GHOST_TICK_JUMP = 1000u;
        private const uint HEARTBEAT_TIMEOUT_TICKS = 10u;
        private const uint CONNECTING_TIMEOUT_TICKS = 100000u;
        private const int PUMP_BUDGET = 200;
        private const int WAIT_STEP_MS = 5; // the load runs on a worker thread; completions land on a later tick
        private const int SETTLE_TICKS = 3;
        private const int FRAME_CAP = 65536;
        private const int DEATH_TICK_BUDGET = 5;
        private const float OVERKILL_DAMAGE = 1000000f; // as DeathAndRespawn_Composition_Tests
        private const int MAX_NAME_BYTES = 24; // EntityState.MaxNameBytes
        private const int MAX_TEXT_CODEPOINTS = 128;
        private const int MAX_TEXT_BYTES = 384;
        private const int RATE_MAX = 5;
        private const int PARTY_SIZE = 4;
        private const int SENDS_PER_MEMBER = 5;
        private const int SEND_BYTES = 426; // 10 envelope + 416 body (F-PC-1 maximum)
        private const int PER_MEMBER_BYTES_BOUND = 8520;
        private const int TOTAL_BYTES_BOUND = 34080;
        private const double SEND_SPACING_SECONDS = 0.5; // all 20 sends land in t .. t + 9.5 s
        private const double MEMBER_SPACING_SECONDS = 2.0; // one member's five sends: t, t+2 .. t+8 (+ its offset)
        private const string NAVMESH_ERROR = "NavMesh unavailable";
        private const string GUARD_PREFIX = "[CrossCuttingRpcGuardChain] Evaluate:";
        private const string LINK_CONFIG = "{\"Host\":\"db.invalid\",\"Port\":5432,\"Database\":\"d\",\"Username\":\"u\","
            + "\"DbWarmupTimeoutMs\":2000,\"NgoShutdownWaitFrames\":2,\"GatewayZoneLinkPort\":6123}";

        // EditMode rig noise (NPC Shop Story 010 D5 list, user decision 2026-11-25), each matched by source tag and log type and
        // counted: the NavMesh error and the SessionReady stand-in once per rig. The snapshot and PlayerJoinedZone skips are
        // still matched but expected 0 here: every character has a name, so each entering player has state data (see
        // AssertQuiet). No Party Chat specific entry has been added.
        private enum Noise { NavMesh, SessionReadyStub, SnapshotSkipped, JoinedSkipped }

        private static readonly (Noise Kind, LogType Type, Regex Pattern)[] RigNoise =
        {
            (Noise.NavMesh, LogType.Error, new Regex(@"^\[Movement\] NavMesh unavailable")),
            (Noise.SessionReadyStub, LogType.Warning, new Regex("^" + Regex.Escape(LoggingZoneEntryResponder.NOT_IMPLEMENTED_MESSAGE) + "$")),
            (Noise.SnapshotSkipped, LogType.Warning, new Regex(@"^\[ZoneSnapshotBuilder\] SnapshotEntitySkipped: player EntityID\(\d+\) in ZoneID\(\d+\) has no state data")),
            (Noise.JoinedSkipped, LogType.Warning, new Regex(@"^\[ZoneEntryCompletion\] PlayerJoinedZoneSkipped: no state data for EntityID\(\d+\)")),
        };

        private readonly List<WiRig> _rigs = new List<WiRig>();
        private readonly Dictionary<uint, uint> _sequence = new Dictionary<uint, uint>();
        private readonly List<Msg> _log = new List<Msg>();
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private MvpItemFixture _items;
        private InMemoryCharacterRecordStore _store;
        private RecordingChannel _channel;
        private double _now;

        private readonly struct Msg
        {
            public readonly uint Client;
            public readonly ushort Type;
            public readonly byte[] Body;
            public readonly int WireLength; // envelope + body for a top-level send; 0 for a batch sub-message

            public Msg(uint client, ushort type, byte[] body, int wireLength)
            {
                Client = client;
                Type = type;
                Body = body;
                WireLength = wireLength;
            }
        }

        private readonly struct ChatLine
        {
            public readonly uint SenderEntity;
            public readonly string Name;
            public readonly string Text;

            public ChatLine(uint senderEntity, string name, string text)
            {
                SenderEntity = senderEntity;
                Name = name;
                Text = text;
            }
        }

        private sealed class FakeRespawn : ITownRespawnPointProvider
        {
            public Vector3 GetTownRespawnPoint(ZoneID zone) { return Vector3.zero; }
        }

        // Stands in for the gateway link socket: records every frame the zone sends (the rotated token is read from it).
        private sealed class RecordingChannel : IGatewayLinkChannel
        {
            public readonly List<byte[]> Frames = new List<byte[]>();

            public int LinkUpCount => 1;

            public bool IsConnected => true;

            public void Start(IPEndPoint endpoint, Func<RegisterZoneMessage> registration) { }

            public void Enqueue(byte[] frame) { Frames.Add(frame); }

            public bool TryDequeue(out GatewayToZoneMessage message)
            {
                message = default;
                return false;
            }

            public void Stop() { }
        }

        /// <summary>
        /// Counts Warning / Error / Assert / Exception logs while alive. A line matching one <see cref="RigNoise"/> entry (tag and
        /// type) is counted per kind instead; a guard-chain rejection is counted apart.
        /// </summary>
        private sealed class ProblemCounter : IDisposable
        {
            public int Count;
            public readonly List<string> Problems = new List<string>();
            public readonly Dictionary<Noise, int> NoiseCounts = new Dictionary<Noise, int>();
            public readonly List<string> GuardRejections = new List<string>();

            public ProblemCounter() { Application.logMessageReceived += OnLog; }

            public void Dispose() { Application.logMessageReceived -= OnLog; }

            /// <summary>
            /// Asserts no problem and exactly the rig noise of one rig. Every character here has a name, so
            /// <c>ZoneEntityStateSource.TryGetPlayerState</c> finds state data and no snapshot / PlayerJoinedZone skip is logged
            /// (the Consumable Use rig loads nameless records and expects one of each per player).
            /// </summary>
            public void AssertQuiet()
            {
                Assert.AreEqual(0, Count, "no warning, error or exception beyond the expected lines: " + string.Join(" | ", Problems));
                Assert.AreEqual(1, Of(Noise.NavMesh), "one NavMesh error per rig");
                Assert.AreEqual(1, Of(Noise.SessionReadyStub), "one SessionReady stand-in warning per rig");
                Assert.AreEqual(0, Of(Noise.SnapshotSkipped), "no snapshot skip: every named player has state data");
                Assert.AreEqual(0, Of(Noise.JoinedSkipped), "no PlayerJoinedZone skip: every named player has state data");
                CollectionAssert.IsEmpty(GuardRejections, "no request was dropped by the guard chain");
            }

            private int Of(Noise kind) => NoiseCounts.TryGetValue(kind, out int n) ? n : 0;

            private void OnLog(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Log)
                {
                    return;
                }

                foreach ((Noise kind, LogType noiseType, Regex pattern) in RigNoise)
                {
                    if (type == noiseType && pattern.IsMatch(condition))
                    {
                        NoiseCounts[kind] = Of(kind) + 1;
                        return;
                    }
                }

                if (type == LogType.Warning && condition.StartsWith(GUARD_PREFIX, StringComparison.Ordinal))
                {
                    GuardRejections.Add(condition);
                    return;
                }

                Count++;
                Problems.Add(type + ": " + condition);
            }
        }

        [SetUp]
        public void SetUp()
        {
            _items = new MvpItemFixture();
            _store = new InMemoryCharacterRecordStore(() => new DateTime(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc));
            _channel = new RecordingChannel();
            _now = 0.0;
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                foreach (WiRig rig in _rigs)
                {
                    DisposeSkillTeardown(rig);
                }
            }
            finally
            {
                _rigs.Clear();
                _sequence.Clear();
                _log.Clear();
                foreach (UnityEngine.Object created in _created)
                {
                    UnityEngine.Object.DestroyImmediate(created);
                }

                _created.Clear();
                _items?.Dispose();
            }
        }

        // Same approach as NpcShop_EndToEnd_Tests: the full RunTeardown logs a SaveSession error with players admitted.
        private static void DisposeSkillTeardown(WiRig rig)
        {
            FieldInfo field = typeof(ZoneServerComposition).GetField("_disposables", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || !(field.GetValue(rig.Comp) is List<IDisposable> disposables))
            {
                Assert.Fail("ZoneServerComposition._disposables not found; Skill teardown cannot run (field renamed?)");
                return;
            }

            for (int i = disposables.Count - 1; i >= 0; i--)
            {
                if (disposables[i] is SkillSystemTeardown teardown)
                {
                    teardown.Dispose();
                }
            }
        }

        // ---- rig ----

        private static AccountID AccountOf(uint character) => new AccountID(character + ACCOUNT_OFFSET);

        private static byte[] Token(byte seed)
        {
            var token = new byte[SessionTokenStore.TOKEN_LENGTH_BYTES];
            for (int i = 0; i < token.Length; i++)
            {
                token[i] = (byte)(seed + i + 1);
            }

            return token;
        }

        // A short ASCII name per character ("Hero31", "Hero32", ...), or a 24-byte one (letter + 23 x) for the wire-size test.
        private static string ShortName(uint character) => "Hero" + character;

        private static string MaxName(uint character) => ((char)('A' + (int)(character - CHAR_A))) + new string('x', MAX_NAME_BYTES - 1);

        private CharacterRecord MakeRecord(uint character, string name)
        {
            CharacterRecord r = CharacterStubDefaults.CreateRecord(AccountOf(character), new CharacterID(character), CLASS_WARRIOR);
            r.CharacterName = name;
            Assert.IsTrue(_store.InsertAsync(r, default).Result, "seed record inserted");
            return r;
        }

        // The production token validator stays in place (no EntryTokenValidatorOverride); the gateway link is a recording fake.
        private WiRig StartZone()
        {
            var definition = ScriptableObject.CreateInstance<ZoneDefinition>();
            definition.SetIsTownHubForTests(true);
            _created.Add(definition);
            var slot = new ZoneDefinitionSlot();
            slot.Set(definition);

            var registry = new ClassRegistry();
            // One skill, so the entry does not log EC-SK-12 ("class has no skills").
            registry.RegisterClass(CLASS_WARRIOR, new ClassDefinition(0, 0, 0, 0, 0, new[] { SKILL_HIT }));
            var skills = ScriptableObject.CreateInstance<SkillDatabase>();
            skills.SetForTesting(new[]
            {
                new SkillDefinition
                {
                    ID = SKILL_HIT,
                    UnlockLevel = 1,
                    CooldownTicks = 5,
                    RangeUnits = 10f,
                    TargetConstraint = TargetConstraint.SingleHostile,
                    SkillEffectType = SkillEffectType.PhysicalDamage,
                    DamageMultiplier = 1f,
                    DamageBaseStat = DamageStat.AttackPower
                }
            });
            _created.Add(skills);
            var rig = new WiRig(LINK_CONFIG);
            _rigs.Add(rig);
            rig.Comp.ClassRegistryOverride = registry;
            rig.Comp.SkillDatabaseOverride = skills;
            rig.Comp.RespawnProviderOverride = new FakeRespawn();
            rig.Comp.RecordStoreOverride = _store;
            rig.Comp.ItemDatabaseOverride = _items.Database;
            rig.Comp.TownHubQueryOverride = new ZoneDefinitionSlotTownHubQuery(slot);
            rig.Comp.NpcShopClockOverride = () => _now; // the Party Chat throttle shares this clock (BuildPartyChat)
            rig.Comp.GatewayLinkChannelFactoryOverride = config => _channel;
            SuRig.Drive(rig.Comp.Start(SuRig.ARGS));
            return rig;
        }

        // Gateway admit with a known token, then the handshake for `character` on connection `client` carrying that token, then
        // ticks until the player is admitted and acknowledges entry.
        private static EntityID Enter(WiRig rig, uint client, uint character, byte[] token, bool firstEntry)
        {
            ZoneInstancingWiring wiring = rig.Comp.ZoneInstancing;
            wiring.GatewayAdmit.Handle(client, AccountOf(character), new CharacterID(character), (byte[])token.Clone(),
                rig.Comp.TickLoop.ServerTickNumber);
            Assert.IsTrue(rig.Net.Dispatcher.AddConnection(client));
            rig.Net.ClientListener.AddClient(client);
            ZoneSlotPool pool = wiring.Pool;
            wiring.Admission.BeginEntry(new ZoneEntryRequest(client, new CharacterID(character), pool.Zone, token));
            if (firstEntry)
            {
                LogAssert.Expect(LogType.Error, new Regex(NAVMESH_ERROR));
            }

            for (int tick = 0; tick < PUMP_BUDGET; tick++)
            {
                rig.Net.FireTick();
                Thread.Sleep(WAIT_STEP_MS);
                foreach (EntityID p in pool.GetPlayerEntityIDsInZone(pool.Zone))
                {
                    if (pool.TryGetPlayer(p, out ZonePlayerSlot s) && s.ClientId == client)
                    {
                        AcknowledgeEntry(rig, client);
                        return p;
                    }
                }
            }

            Assert.Fail("player " + character + " was not admitted");
            return default;
        }

        // The token-path reconnect handshake on a NEW connection: no admit, the rotated token, the ghost's slot is reused.
        private static void EnterReconnect(WiRig rig, uint client, uint character, byte[] rotatedToken, EntityID entity)
        {
            ZoneInstancingWiring wiring = rig.Comp.ZoneInstancing;
            Assert.IsTrue(rig.Net.Dispatcher.AddConnection(client));
            rig.Net.ClientListener.AddClient(client);
            ZoneSlotPool pool = wiring.Pool;
            wiring.Admission.BeginEntry(new ZoneEntryRequest(client, new CharacterID(character), pool.Zone, rotatedToken));
            for (int tick = 0; tick < PUMP_BUDGET; tick++)
            {
                rig.Net.FireTick();
                Thread.Sleep(WAIT_STEP_MS);
                if (pool.TryGetPlayer(entity, out ZonePlayerSlot s) && s.ClientId == client)
                {
                    AcknowledgeEntry(rig, client);
                    return;
                }
            }

            Assert.Fail("reconnect of character " + character + " on client " + client + " did not complete");
        }

        // The client's ZoneEntryAck for this zone: the player is no longer entering.
        private static void AcknowledgeEntry(WiRig rig, uint client)
        {
            var body = new byte[ZoneEntryAck.BodySize];
            ZoneEntryAckCodec.WriteBody(body, new ZoneEntryAck(rig.Comp.ZoneInstancing.Pool.Zone, 0u));
            rig.Comp.ZoneInstancing.Reclamation.OnConnectionMessage(client, ZoneEntryAck.MessageTypeId, default, body);
            rig.Net.FireTick();
        }

        // ---- inbound ----

        private void Send(WiRig rig, uint client, EntityID sender, ushort messageType, byte[] body)
        {
            uint tick = rig.Comp.TickLoop.ServerTickNumber;
            _sequence.TryGetValue(client, out uint last);
            _sequence[client] = last + 1u;
            var message = new byte[ClientEntityMessageEnvelope.WireSize + body.Length];
            var envelope = new ClientEntityMessageEnvelope(messageType, last + 1u, tick, sender.RawValue);
            MessageEnvelopeCodec.Write(message, in envelope);
            body.CopyTo(message, ClientEntityMessageEnvelope.WireSize);
            Assert.IsTrue(rig.Net.Intake.TryAccept(client, message), "request 0x" + messageType.ToString("X4") + " accepted by the intake");
        }

        private void SendChat(WiRig rig, uint client, EntityID sender, string text)
        {
            var buffer = new byte[PartyChatRequest.MaxBodySize];
            Assert.IsTrue(PartyChatRequest.TryWrite(Encoding.UTF8.GetBytes(text), buffer, out int written), "chat text fits a request");
            var body = new byte[written];
            Array.Copy(buffer, body, written);
            Send(rig, client, sender, PartyChatRequest.MessageTypeId, body);
        }

        private void SendInvite(WiRig rig, uint client, EntityID sender, uint targetCharacter)
        {
            var body = new byte[PartyInviteRequest.BodySize];
            Assert.IsTrue(new PartyInviteRequest(targetCharacter).Write(body));
            Send(rig, client, sender, PartyInviteRequest.MessageTypeId, body);
        }

        private void SendAccept(WiRig rig, uint client, EntityID sender, uint inviterCharacter)
        {
            var body = new byte[PartyInviteResponse.BodySize];
            Assert.IsTrue(new PartyInviteResponse(inviterCharacter, true).Write(body));
            Send(rig, client, sender, PartyInviteResponse.MessageTypeId, body);
        }

        // ---- outbound ----

        // Moves everything sent since the last call (top-level bodies and R-U batch sub-messages, in order) into _log.
        private void Collect(WiRig rig)
        {
            foreach ((uint to, byte[] data, NetworkChannel _) in rig.Net.Seam.Sent)
            {
                if (!MessageEnvelopeCodec.TryRead(data, out ServerMessageEnvelope envelope))
                {
                    continue;
                }

                if (envelope.MessageTypeId != RUBatchWriter.TICK_BATCH_RU)
                {
                    _log.Add(new Msg(to, envelope.MessageTypeId, data.AsSpan(ServerMessageEnvelope.WireSize).ToArray(), data.Length));
                    continue;
                }

                Assert.IsTrue(BatchHeaderCodec.TryRead(data, out _, out ushort count));
                int offset = BatchHeaderCodec.HeaderSize;
                for (int i = 0; i < count; i++)
                {
                    Assert.IsTrue(BatchSubMessageFraming.TryReadHeader(new ReadOnlySpan<byte>(data, offset, data.Length - offset),
                        out ushort bodySize, out ushort type));
                    offset += BatchSubMessageFraming.SubMessageHeaderSize;
                    _log.Add(new Msg(to, type, new ReadOnlySpan<byte>(data, offset, bodySize).ToArray(), 0));
                    offset += bodySize;
                }
            }

            rig.Net.Seam.Sent.Clear();
        }

        private void Settle(WiRig rig, int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                rig.Net.FireTick();
                Thread.Sleep(WAIT_STEP_MS);
                Collect(rig);
            }
        }

        private List<byte[]> Bodies(uint client, ushort type)
        {
            var result = new List<byte[]>();
            foreach (Msg m in _log)
            {
                if (m.Client == client && m.Type == type)
                {
                    result.Add(m.Body);
                }
            }

            return result;
        }

        private int CountOf(uint client, ushort type) => Bodies(client, type).Count;

        private static ChatLine Decode(byte[] body)
        {
            Assert.IsTrue(PartyChatMessage.TryRead(body, out uint entity, out string name, out ReadOnlySpan<byte> text),
                "PartyChatMessage decodes");
            return new ChatLine(entity, name, Encoding.UTF8.GetString(text));
        }

        private ChatLine OnlyChat(uint client)
        {
            List<byte[]> bodies = Bodies(client, PartyChatMessage.MessageTypeId);
            Assert.AreEqual(1, bodies.Count, "client " + client + " received exactly one PartyChatMessage");
            return Decode(bodies[0]);
        }

        private int CountAll(ushort type)
        {
            int count = 0;
            foreach (Msg m in _log)
            {
                if (m.Type == type)
                {
                    count++;
                }
            }

            return count;
        }

        // No PartyChatRejected and no PartyChatThrottled reached any of `clients`.
        private void AssertNoRejectOrThrottle(params uint[] clients)
        {
            Assert.IsNotEmpty(clients);
            foreach (uint client in clients)
            {
                Assert.AreEqual(0, CountOf(client, PartyChatRejected.MessageTypeId), "client " + client + " got no PartyChatRejected");
                Assert.AreEqual(0, CountOf(client, PartyChatThrottled.MessageTypeId), "client " + client + " got no PartyChatThrottled");
            }
        }

        // Every character-keyed client in `clients` received nothing of chat (message, rejection or throttle).
        private void AssertNoChatTraffic(params uint[] clients)
        {
            foreach (uint client in clients)
            {
                Assert.AreEqual(0, CountOf(client, PartyChatMessage.MessageTypeId), "client " + client + " got no PartyChatMessage");
                Assert.AreEqual(0, CountOf(client, PartyChatRejected.MessageTypeId), "client " + client + " got no PartyChatRejected");
                Assert.AreEqual(0, CountOf(client, PartyChatThrottled.MessageTypeId), "client " + client + " got no PartyChatThrottled");
            }
        }

        // ---- party formation (real invite / accept handlers) ----

        // `leader` invites `member` and `member` accepts; then the member's last PartyStateUpdate must show a party of `size`.
        private void AddToParty(WiRig rig, uint leader, EntityID leaderEntity, uint member, EntityID memberEntity, int size)
        {
            SendInvite(rig, leader, leaderEntity, member);
            Settle(rig, SETTLE_TICKS);
            Assert.AreEqual(1, CountOf(member, PartyInviteReceived.MessageTypeId), "character " + member + " got the invite from " + leader);
            SendAccept(rig, member, memberEntity, leader);
            Settle(rig, SETTLE_TICKS);

            List<byte[]> states = Bodies(member, PartyStateUpdate.MessageTypeId);
            Assert.IsNotEmpty(states, "the new member got a PartyStateUpdate");
            Assert.IsTrue(PartyStateUpdate.TryRead(states[states.Count - 1], out PartyStateUpdate update, out _));
            Assert.IsFalse(update.IsSoloParty, "character " + member + " is in a real party");
            Assert.AreEqual(size, update.MemberCount, "the party has " + size + " members");
        }

        private void ClearLog(WiRig rig)
        {
            Collect(rig);
            _log.Clear();
        }

        // ---- reconnect support ----

        // The ReconnectResult frame the zone sent to the gateway link for `requestId`.
        private byte[] RotatedTokenFor(uint requestId)
        {
            foreach (byte[] frame in _channel.Frames)
            {
                Assert.AreEqual(GatewayLinkFrameStatus.Frame,
                    GatewayLinkCodec.TryReadFrame(frame, FRAME_CAP, out byte type, out ReadOnlySpan<byte> body, out int consumed));
                Assert.IsTrue(GatewayLinkCodec.TryDecodeZoneToGateway(type, body, out ZoneToGatewayMessage message));
                if (message.Type == GatewayLinkMessageType.ReconnectResult && message.ReconnectResult.RequestId == requestId)
                {
                    Assert.IsTrue(message.ReconnectResult.Accepted, "the gateway reconnect was accepted");
                    return message.ReconnectResult.NewToken;
                }
            }

            Assert.Fail("no ReconnectResult for request " + requestId + " on the gateway link");
            return null;
        }

        // ---- tests ----

        [Test]
        public void test_party_chat_end_to_end_message_reaches_sender_echo_and_party_member_only()
        {
            // Arrange: A + B in one party, C solo, D + E in another party.
            using (var problems = new ProblemCounter())
            {
                foreach (uint c in new[] { CHAR_A, CHAR_B, CHAR_C, CHAR_D, CHAR_E })
                {
                    MakeRecord(c, ShortName(c));
                }

                WiRig rig = StartZone();
                EntityID a = Enter(rig, CHAR_A, CHAR_A, Token(1), true);
                EntityID b = Enter(rig, CHAR_B, CHAR_B, Token(50), false);
                Enter(rig, CHAR_C, CHAR_C, Token(100), false);
                EntityID d = Enter(rig, CHAR_D, CHAR_D, Token(150), false);
                EntityID e = Enter(rig, CHAR_E, CHAR_E, Token(200), false);
                AddToParty(rig, CHAR_A, a, CHAR_B, b, 2);
                AddToParty(rig, CHAR_D, d, CHAR_E, e, 2);
                ClearLog(rig);

                // Act
                SendChat(rig, CHAR_A, a, "hello party");
                Settle(rig, SETTLE_TICKS);

                // Assert: one message each to A (echo) and B, naming A; nothing at all to C, D, E.
                ChatLine toA = OnlyChat(CHAR_A);
                ChatLine toB = OnlyChat(CHAR_B);
                foreach (ChatLine line in new[] { toA, toB })
                {
                    Assert.AreEqual(a.RawValue, line.SenderEntity, "the message names A's entity");
                    Assert.AreEqual(ShortName(CHAR_A), line.Name, "the message carries A's server-side name");
                    Assert.AreEqual("hello party", line.Text);
                }

                AssertNoChatTraffic(CHAR_C, CHAR_D, CHAR_E);
                Assert.AreEqual(2, CountAll(PartyChatMessage.MessageTypeId), "exactly two PartyChatMessage sends in total");
                AssertNoRejectOrThrottle(CHAR_A, CHAR_B);
                problems.AssertQuiet();
            }
        }

        [Test]
        public void test_party_chat_end_to_end_dead_member_still_receives_the_message()
        {
            // Arrange
            using (var problems = new ProblemCounter())
            {
                MakeRecord(CHAR_A, ShortName(CHAR_A));
                MakeRecord(CHAR_B, ShortName(CHAR_B));
                WiRig rig = StartZone();
                EntityID a = Enter(rig, CHAR_A, CHAR_A, Token(1), true);
                EntityID b = Enter(rig, CHAR_B, CHAR_B, Token(50), false);
                AddToParty(rig, CHAR_A, a, CHAR_B, b, 2);

                // Act 1: B dies through the real flow; the party status follows on a tick.
                rig.Comp.ZoneCharacterStats.ApplyDamage(b, OVERKILL_DAMAGE); // the real kill path (SetCurrentHP raises no death)
                for (int i = 0; i < DEATH_TICK_BUDGET && rig.Comp.PartyRegistry.GetMemberStatus(new CharacterID(CHAR_B)) != PartyMemberStatus.Dead; i++)
                {
                    Settle(rig, 1);
                }

                // Assert 1: dead before the send.
                Assert.AreEqual(PartyMemberStatus.Dead, rig.Comp.PartyRegistry.GetMemberStatus(new CharacterID(CHAR_B)),
                    "B's party status is Dead before A sends");
                Assert.IsTrue(rig.Comp.DeathAndRespawn.IsDead(b), "Death and Respawn has B dead");
                ClearLog(rig);

                // Act 2
                SendChat(rig, CHAR_A, a, "are you there");
                Settle(rig, SETTLE_TICKS);

                // Assert 2: Dead is a receiving status.
                Assert.AreEqual("are you there", OnlyChat(CHAR_B).Text, "the dead member still receives");
                Assert.AreEqual(a.RawValue, OnlyChat(CHAR_A).SenderEntity, "the sender's echo arrived too");
                AssertNoRejectOrThrottle(CHAR_A, CHAR_B);
                problems.AssertQuiet();
            }
        }

        [Test]
        public void test_party_chat_end_to_end_out_of_zone_sender_is_rejected_and_the_member_gets_nothing()
        {
            // Arrange
            using (var problems = new ProblemCounter())
            {
                MakeRecord(CHAR_A, ShortName(CHAR_A));
                MakeRecord(CHAR_B, ShortName(CHAR_B));
                WiRig rig = StartZone();
                EntityID a = Enter(rig, CHAR_A, CHAR_A, Token(1), true);
                EntityID b = Enter(rig, CHAR_B, CHAR_B, Token(50), false);
                AddToParty(rig, CHAR_A, a, CHAR_B, b, 2);

                // The internal test hook; PartyPresenceStep never writes OutOfZone, so it survives the ticks.
                Assert.IsTrue(rig.Comp.PartyRegistry.SetMemberStatus(new CharacterID(CHAR_A), PartyMemberStatus.OutOfZone));
                Settle(rig, 1);
                Assert.AreEqual(PartyMemberStatus.OutOfZone, rig.Comp.PartyRegistry.GetMemberStatus(new CharacterID(CHAR_A)));
                ClearLog(rig);

                // Act
                SendChat(rig, CHAR_A, a, "can anyone hear me");
                Settle(rig, SETTLE_TICKS);

                // Assert
                List<byte[]> rejected = Bodies(CHAR_A, PartyChatRejected.MessageTypeId);
                Assert.AreEqual(1, rejected.Count, "A got exactly one PartyChatRejected");
                Assert.IsTrue(PartyChatRejected.TryRead(rejected[0], out PartyChatRejected message));
                Assert.AreEqual(PartyChatRejectedReason.SenderNotEligible, message.Reason);
                Assert.AreEqual(4, (byte)PartyChatRejectedReason.SenderNotEligible, "SenderNotEligible is wire value 4 (AC-PC-13)");
                Assert.AreEqual((byte)PartyChatRejectedReason.SenderNotEligible, rejected[0][0], "the reason byte on the wire");
                Assert.AreEqual(0, CountOf(CHAR_A, PartyChatMessage.MessageTypeId), "no echo to the rejected sender");
                Assert.AreEqual(0, CountOf(CHAR_A, PartyChatThrottled.MessageTypeId), "a rejection is not a throttle");
                AssertNoChatTraffic(CHAR_B);
                problems.AssertQuiet();
            }
        }

        [Test]
        public void test_party_chat_end_to_end_ghost_period_and_token_reconnect_replay_nothing_and_keep_the_throttle()
        {
            // Arrange: A sends 3, all relayed, all at the held clock (_now stays 0, inside one 10 s window).
            using (var problems = new ProblemCounter())
            {
                MakeRecord(CHAR_A, ShortName(CHAR_A));
                MakeRecord(CHAR_B, ShortName(CHAR_B));
                WiRig rig = StartZone();
                ZoneInstancingWiring wiring = rig.Comp.ZoneInstancing;
                byte[] token = Token(1);
                EntityID a = Enter(rig, CHAR_A, CHAR_A, token, true);
                EntityID b = Enter(rig, CHAR_B, CHAR_B, Token(50), false);
                AddToParty(rig, CHAR_A, a, CHAR_B, b, 2);
                ClearLog(rig);
                for (int i = 0; i < 3; i++)
                {
                    SendChat(rig, CHAR_A, a, "before " + i);
                }

                Settle(rig, SETTLE_TICKS);
                Assert.AreEqual(3, CountOf(CHAR_A, PartyChatMessage.MessageTypeId), "A's 3 are relayed (echo)");
                Assert.AreEqual(3, CountOf(CHAR_B, PartyChatMessage.MessageTypeId), "A's 3 reach B");

                // Act 1: the heartbeat sweep turns A into a ghost; B's activity is refreshed so B stays connected.
                uint ghostTick = rig.Comp.TickLoop.ServerTickNumber + GHOST_TICK_JUMP;
                wiring.Sessions.RecordInboundActivity(AccountOf(CHAR_B).RawValue, ghostTick);
                wiring.Sessions.EvaluateTimeouts(ghostTick, HEARTBEAT_TIMEOUT_TICKS, CONNECTING_TIMEOUT_TICKS);
                Assert.IsTrue(wiring.Sessions.TryGetSessionState(AccountOf(CHAR_A).RawValue, out SessionState ghostState));
                Assert.AreEqual(SessionState.Disconnected_SessionActive, ghostState, "A is the ghost");
                Assert.IsTrue(wiring.Sessions.TryGetSessionState(AccountOf(CHAR_B).RawValue, out SessionState bState));
                Assert.AreEqual(SessionState.Connected, bState, "B stays connected");

                // Act 2: while A is disconnected B sends one message; B's own echo proves the send happened.
                int bBefore = CountOf(CHAR_B, PartyChatMessage.MessageTypeId);
                SendChat(rig, CHAR_B, b, "from B while A is away");
                Settle(rig, SETTLE_TICKS);
                Assert.AreEqual(bBefore + 1, CountOf(CHAR_B, PartyChatMessage.MessageTypeId), "B received its own echo");
                // TD-119: A's party status stays Online while disconnected, so B's message is also sent to A's old client id.
                Assert.AreEqual(4, CountOf(CHAR_A, PartyChatMessage.MessageTypeId), "A's old client: A's 3 echoes + B's 1 (TD-119)");

                // Act 3: the gateway rotates the token; A's new connection presents it.
                wiring.GatewayReconnect.Handle(REQ_RECONNECT, AccountOf(CHAR_A), token, rig.Comp.TickLoop.ServerTickNumber);
                byte[] rotated = RotatedTokenFor(REQ_RECONNECT);
                CollectionAssert.AreNotEqual(token, rotated, "the token was rotated");
                EnterReconnect(rig, CLIENT_A_RECONNECTED, CHAR_A, rotated, a);
                Settle(rig, SETTLE_TICKS);

                // Assert 1: no replay of A's 3 or B's 1 on the new client.
                Assert.IsTrue(wiring.Pool.TryGetPlayer(a, out ZonePlayerSlot rebound));
                Assert.AreEqual(CLIENT_A_RECONNECTED, rebound.ClientId, "the slot points at the new connection");
                Assert.AreEqual(0, CountOf(CLIENT_A_RECONNECTED, PartyChatMessage.MessageTypeId), "no chat replay on the new client");
                AssertNoRejectOrThrottle(CLIENT_A_RECONNECTED);

                // Act 4: A sends two more on the new client; both are relayed (4th and 5th overall).
                SendChat(rig, CLIENT_A_RECONNECTED, a, "after 4");
                SendChat(rig, CLIENT_A_RECONNECTED, a, "after 5");
                Settle(rig, SETTLE_TICKS);
                Assert.AreEqual(2, CountOf(CLIENT_A_RECONNECTED, PartyChatMessage.MessageTypeId), "the two new sends echo to the new client");
                List<byte[]> toB = Bodies(CHAR_B, PartyChatMessage.MessageTypeId);
                Assert.AreEqual(bBefore + 1 + 2, toB.Count, "and reach B");
                ChatLine fourth = Decode(toB[toB.Count - 2]);
                ChatLine fifth = Decode(toB[toB.Count - 1]);
                Assert.AreEqual("after 4", fourth.Text);
                Assert.AreEqual("after 5", fifth.Text);
                Assert.AreEqual(a.RawValue, fourth.SenderEntity, "send 4 is A's");
                Assert.AreEqual(a.RawValue, fifth.SenderEntity, "send 5 is A's");
                Assert.AreEqual(0, CountOf(CLIENT_A_RECONNECTED, PartyChatThrottled.MessageTypeId));

                // Act 5 + Assert 2: the 6th overall is throttled; the throttle state survived the reconnect.
                SendChat(rig, CLIENT_A_RECONNECTED, a, "after 6");
                Settle(rig, SETTLE_TICKS);
                Assert.AreEqual(1, CountOf(CLIENT_A_RECONNECTED, PartyChatThrottled.MessageTypeId), "the 6th overall is throttled");
                Assert.AreEqual(2, CountOf(CLIENT_A_RECONNECTED, PartyChatMessage.MessageTypeId), "the throttled send relayed nothing");
                Assert.AreEqual(bBefore + 3, CountOf(CHAR_B, PartyChatMessage.MessageTypeId), "B got nothing from the throttled send");

                // The old client id gets nothing after the reconnect: the slot points at the new connection.
                Assert.AreEqual(4, CountOf(CHAR_A, PartyChatMessage.MessageTypeId), "A's old client count did not grow");
                AssertNoRejectOrThrottle(CHAR_A);

                // AC-6: the reconnect adds no skip either (named character); TD-119 relay to the old client logs nothing.
                problems.AssertQuiet();
            }
        }

        [Test]
        public void test_party_chat_end_to_end_full_party_at_the_rate_limit_stays_within_the_wire_byte_bounds()
        {
            // Arrange: 4 members (A leads), each with a 24-byte name; 128 x U+3042 = 384 UTF-8 bytes, 128 code points.
            using (var problems = new ProblemCounter())
            {
                uint[] members = { CHAR_A, CHAR_B, CHAR_C, CHAR_D };
                Assert.AreEqual(PARTY_SIZE, members.Length);
                foreach (uint c in members)
                {
                    Assert.AreEqual(MAX_NAME_BYTES, Encoding.UTF8.GetByteCount(MaxName(c)), "24-byte name");
                    MakeRecord(c, MaxName(c));
                }

                string text = new string('あ', MAX_TEXT_CODEPOINTS);
                Assert.AreEqual(MAX_TEXT_BYTES, Encoding.UTF8.GetByteCount(text), "384 UTF-8 bytes");
                Assert.AreEqual(SEND_BYTES, ServerMessageEnvelope.WireSize + PartyChatMessage.MaxBodySize, "F-PC-1 maximum send size");

                WiRig rig = StartZone();
                var entities = new EntityID[PARTY_SIZE];
                for (int i = 0; i < PARTY_SIZE; i++)
                {
                    entities[i] = Enter(rig, members[i], members[i], Token((byte)(1 + i * 50)), i == 0);
                }

                for (int i = 1; i < PARTY_SIZE; i++)
                {
                    AddToParty(rig, CHAR_A, entities[0], members[i], entities[i], i + 1);
                }

                ClearLog(rig);

                // Act: 20 sends, member m's k-th at t = m * 0.5 + k * 2 (t .. t + 9.5 s), one request per tick, round-robin.
                double start = _now;
                for (int k = 0; k < SENDS_PER_MEMBER; k++)
                {
                    for (int m = 0; m < PARTY_SIZE; m++)
                    {
                        _now = start + m * SEND_SPACING_SECONDS + k * MEMBER_SPACING_SECONDS;
                        SendChat(rig, members[m], entities[m], text);
                        Settle(rig, 1);
                    }
                }

                Settle(rig, SETTLE_TICKS);
                double span = _now - start;

                // Assert: measured from the wire sends.
                long total = 0;
                var perMember = new Dictionary<uint, long>();
                var perMemberCount = new Dictionary<uint, int>();
                foreach (Msg msg in _log)
                {
                    if (msg.Type != PartyChatMessage.MessageTypeId)
                    {
                        continue;
                    }

                    Assert.AreEqual(SEND_BYTES, msg.WireLength, "every PartyChatMessage send is 426 bytes (client " + msg.Client + ")");
                    perMember.TryGetValue(msg.Client, out long bytes);
                    perMember[msg.Client] = bytes + msg.WireLength;
                    perMemberCount.TryGetValue(msg.Client, out int count);
                    perMemberCount[msg.Client] = count + 1;
                    total += msg.WireLength;
                }

                Assert.AreEqual(9.5, span, "the spacing puts the last send at exactly t + 9.5 s");
                Assert.AreEqual(PARTY_SIZE * PARTY_SIZE * SENDS_PER_MEMBER, CountAll(PartyChatMessage.MessageTypeId), "80 sends in total");
                foreach (uint member in members)
                {
                    Assert.AreEqual(PARTY_SIZE * SENDS_PER_MEMBER, perMemberCount.TryGetValue(member, out int n) ? n : 0,
                        "member " + member + " received exactly 20 messages");
                    long memberBytes = perMember.TryGetValue(member, out long mb) ? mb : 0L;
                    Assert.LessOrEqual(memberBytes, PER_MEMBER_BYTES_BOUND, "member " + member + " bytes within 8,520");
                    Assert.AreEqual(PER_MEMBER_BYTES_BOUND, memberBytes, "member " + member + " meets the bound exactly (20 x 426)");
                    Assert.AreEqual(0, CountOf(member, PartyChatThrottled.MessageTypeId), "nobody was throttled at the limit of " + RATE_MAX);
                    Assert.AreEqual(0, CountOf(member, PartyChatRejected.MessageTypeId));
                }

                Assert.LessOrEqual(total, TOTAL_BYTES_BOUND, "total within 34,080");
                Assert.AreEqual(TOTAL_BYTES_BOUND, total, "the total meets the bound exactly (80 x 426)");
                foreach (Msg msg in _log)
                {
                    if (msg.Type == PartyChatMessage.MessageTypeId)
                    {
                        ChatLine line = Decode(msg.Body);
                        Assert.AreEqual(text, line.Text, "the full 128 code point text is relayed intact");
                        int sender = Array.FindIndex(entities, x => x.RawValue == line.SenderEntity);
                        Assert.GreaterOrEqual(sender, 0, "the sender is a party member");
                        Assert.AreEqual(MaxName(members[sender]), line.Name, "the sender's 24-byte name is relayed intact");
                    }
                }

                string report = "[PartyChat Story 007 AC-5] sends of " + SEND_BYTES + " bytes; per-member bytes: "
                    + string.Join(", ", Array.ConvertAll(members, m => m + "=" + perMember[m]))
                    + "; total=" + total + " (bounds " + PER_MEMBER_BYTES_BOUND + " / " + TOTAL_BYTES_BOUND + "); span=" + span + " s";
                Debug.Log(report);
                TestContext.WriteLine(report);
                problems.AssertQuiet();
            }
        }
    }
}
#endif
