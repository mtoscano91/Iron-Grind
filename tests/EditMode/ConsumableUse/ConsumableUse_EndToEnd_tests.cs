#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.LevelingSystem;
using IronGrind.Networking;
using IronGrind.ServerLogic.Gateway;
using IronGrind.ServerLogic.Gateway.Link;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.SkillSystem;
using IronGrind.Tests.EditMode.CharacterPersistence;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.ConsumableUse
{
    /// <summary>
    /// Consumable Use Story 007 (TR-cus-007, production/epics/consumable-use/story-007-end-to-end-potion-use.md): potion use
    /// through the real inbound intake, dispatcher, tick and admission path of the composed zone server (AC-1 use, AC-2
    /// cooldown, AC-3 duplicate, AC-5 bystander, AC-6 quiet), and a token-path reconnect through the production
    /// <see cref="GatewayZoneEntryTokenValidator"/> that resets the cooldown and the dedup cache (AC-4). Potion records are the
    /// MVP item database's (HP Potion Small and MP Potion Small), not new test records; their values are asserted as
    /// preconditions.
    /// </summary>
    [TestFixture]
    internal sealed class ConsumableUse_EndToEnd_Tests
    {
        private const uint CLIENT_A = 21u;
        private const uint CLIENT_B = 22u;
        private const uint CLIENT_A_RECONNECTED = 24u;
        private const uint CHAR_A = 21u;
        private const uint CHAR_B = 22u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const byte CLASS_WARRIOR = 0;
        private const uint SKILL_HIT = 202u;
        private const uint HP_POTION = MvpItemFixture.HP_POTION_SMALL;
        private const uint MP_POTION = MvpItemFixture.MP_POTION_SMALL;
        private const int POTION_STACK = 3;
        private const int POTIONS_AFTER_ONE_USE = POTION_STACK - 1;
        private const int POTIONS_AFTER_RECONNECT_USE = POTION_STACK - 2;
        private const byte HP_SLOT = 0;
        private const byte MP_SLOT = 1;
        private const float HP_START = 100f;
        private const float HP_MAGNITUDE = 80f;
        private const int HP_AFTER_USE = (int)(HP_START + HP_MAGNITUDE); // 180, within the rig class's MaxHP (asserted)
        private const float MP_START = 10f;
        private const uint REQ_HP_FIRST = 1u;
        private const uint REQ_HP_SECOND = 2u;
        private const uint REQ_MP = 3u;
        private const uint REQ_BYSTANDER = 4u;
        private const uint REQ_HP_AFTER_RECONNECT = 5u;
        private const uint REQ_RECONNECT = 90u;
        private const uint GHOST_TICK_JUMP = 1000u;
        private const uint HEARTBEAT_TIMEOUT_TICKS = 10u;
        private const uint CONNECTING_TIMEOUT_TICKS = 100000u;
        private const int PUMP_BUDGET = 200;
        private const int WAIT_STEP_MS = 5; // the load runs on a worker thread; completions land on a later tick
        private const int SETTLE_TICKS = 3;
        private const int FRAME_CAP = 65536;
        private const string NAVMESH_ERROR = "NavMesh unavailable";
        private const string GUARD_PREFIX = "[CrossCuttingRpcGuardChain] Evaluate:";
        private const string LINK_CONFIG = "{\"Host\":\"db.invalid\",\"Port\":5432,\"Database\":\"d\",\"Username\":\"u\","
            + "\"DbWarmupTimeoutMs\":2000,\"NgoShutdownWaitFrames\":2,\"GatewayZoneLinkPort\":6123}";

        // EditMode rig noise (NPC Shop Story 010 D5 list, user decision 2026-11-25), each matched by source tag and log type and
        // counted: the NavMesh error and the SessionReady stand-in once per rig; per entering player one snapshot skip and one
        // PlayerJoinedZone skip (no NavMesh, so no movement state for an entering player). Reconnect-path additions: see below.
        private enum Noise { NavMesh, SessionReadyStub, SnapshotSkipped, JoinedSkipped }

        private static readonly (Noise Kind, LogType Type, Regex Pattern)[] RigNoise =
        {
            (Noise.NavMesh, LogType.Error, new Regex(@"^\[Movement\] NavMesh unavailable")),
            (Noise.SessionReadyStub, LogType.Warning, new Regex("^" + Regex.Escape(LoggingZoneEntryResponder.NOT_IMPLEMENTED_MESSAGE) + "$")),
            (Noise.SnapshotSkipped, LogType.Warning, new Regex(@"^\[ZoneSnapshotBuilder\] SnapshotEntitySkipped: player EntityID\(\d+\) in ZoneID\(\d+\) has no state data")),
            (Noise.JoinedSkipped, LogType.Warning, new Regex(@"^\[ZoneEntryCompletion\] PlayerJoinedZoneSkipped: no state data for EntityID\(\d+\)")),
        };

        // The consumable use server-to-client types and the bag update; a bystander receives none of them. The owner gets its
        // InventorySlotUpdate (Client State Mirror Story 003 closed TD-118); the list is only used per bystander.
        private static readonly ushort[] UseTypes =
        {
            UseItemResult.MessageTypeId, UseItemRejected.MessageTypeId, InventorySlotUpdate.MessageTypeId,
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

            public Msg(uint client, ushort type, byte[] body)
            {
                Client = client;
                Type = type;
                Body = body;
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

            /// <summary>Asserts no problem and exactly the rig noise of one rig with <paramref name="entries"/> entering players.</summary>
            public void AssertQuiet(int entries, int joinedSkips = -1)
            {
                Assert.AreEqual(0, Count, "no warning, error or exception beyond the expected lines: " + string.Join(" | ", Problems));
                Assert.AreEqual(1, Of(Noise.NavMesh), "one NavMesh error per rig");
                Assert.AreEqual(1, Of(Noise.SessionReadyStub), "one SessionReady stand-in warning per rig");
                Assert.AreEqual(entries, Of(Noise.SnapshotSkipped), "one snapshot skip per entering player");
                Assert.AreEqual(joinedSkips < 0 ? entries : joinedSkips, Of(Noise.JoinedSkipped), "one PlayerJoinedZone skip per admitted player");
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
                _items.Dispose();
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

        private CharacterRecord MakeRecord(uint character, bool withBag)
        {
            CharacterRecord r = CharacterStubDefaults.CreateRecord(AccountOf(character), new CharacterID(character), CLASS_WARRIOR);
            if (withBag)
            {
                r.InventorySlots[HP_SLOT] = new ItemID(HP_POTION);
                r.InventoryItemCounts[HP_SLOT] = POTION_STACK;
                r.InventorySlots[MP_SLOT] = new ItemID(MP_POTION);
                r.InventoryItemCounts[MP_SLOT] = POTION_STACK;
            }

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
            rig.Comp.NpcShopClockOverride = () => _now; // the consumable cooldown shares this clock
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

        private void Use(WiRig rig, uint client, EntityID sender, uint requestId, uint item)
        {
            var body = new byte[UseItemRequest.BodySize];
            Assert.IsTrue(new UseItemRequest(requestId, item, 1).Write(body));
            Send(rig, client, sender, UseItemRequest.MessageTypeId, body);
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
                    _log.Add(new Msg(to, envelope.MessageTypeId, data.AsSpan(ServerMessageEnvelope.WireSize).ToArray()));
                    continue;
                }

                Assert.IsTrue(BatchHeaderCodec.TryRead(data, out _, out ushort count));
                int offset = BatchHeaderCodec.HeaderSize;
                for (int i = 0; i < count; i++)
                {
                    Assert.IsTrue(BatchSubMessageFraming.TryReadHeader(new ReadOnlySpan<byte>(data, offset, data.Length - offset),
                        out ushort bodySize, out ushort type));
                    offset += BatchSubMessageFraming.SubMessageHeaderSize;
                    _log.Add(new Msg(to, type, new ReadOnlySpan<byte>(data, offset, bodySize).ToArray()));
                    offset += bodySize;
                }
            }

            rig.Net.Seam.Sent.Clear();
        }

        // Ticks (collecting each tick) until `done` holds or the fixed budget runs out; fails on timeout.
        private void PumpUntil(WiRig rig, Func<bool> done, string what)
        {
            for (int i = 0; i < PUMP_BUDGET; i++)
            {
                rig.Net.FireTick();
                Thread.Sleep(WAIT_STEP_MS);
                Collect(rig);
                if (done())
                {
                    return;
                }
            }

            Assert.Fail("no " + what + " within " + PUMP_BUDGET + " ticks; received " + string.Join(",", _log.ConvertAll(m => m.Client + ":0x" + m.Type.ToString("X4"))));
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

        private bool Has(uint client, ushort type)
        {
            return Bodies(client, type).Count > 0;
        }

        private bool HasResult(uint client, uint requestId)
        {
            foreach (byte[] body in Bodies(client, UseItemResult.MessageTypeId))
            {
                if (UseItemResult.TryRead(body, out UseItemResult r) && r.RequestId == requestId)
                {
                    return true;
                }
            }

            return false;
        }

        private UseItemResult ResultFor(uint client, uint requestId)
        {
            foreach (byte[] body in Bodies(client, UseItemResult.MessageTypeId))
            {
                if (UseItemResult.TryRead(body, out UseItemResult r) && r.RequestId == requestId)
                {
                    return r;
                }
            }

            Assert.Fail("no UseItemResult for request " + requestId + " to client " + client);
            return default;
        }

        private UseItemRejected RejectedFor(uint client, uint requestId)
        {
            foreach (byte[] body in Bodies(client, UseItemRejected.MessageTypeId))
            {
                if (UseItemRejected.TryRead(body, out UseItemRejected r) && r.RequestId == requestId)
                {
                    return r;
                }
            }

            Assert.Fail("no UseItemRejected for request " + requestId + " to client " + client);
            return default;
        }

        private bool HasRejected(uint client, uint requestId)
        {
            foreach (byte[] body in Bodies(client, UseItemRejected.MessageTypeId))
            {
                if (UseItemRejected.TryRead(body, out UseItemRejected r) && r.RequestId == requestId)
                {
                    return true;
                }
            }

            return false;
        }

        // The last absolute state of `slot` announced to `client` by InventorySlotUpdate messages (Story 007 AC-1 slot-update
        // clause, asserted since Client State Mirror Story 003 composed OwnerInventorySyncSender, TD-118).
        private InventorySlotEntry LastSlotUpdate(uint client, byte slot)
        {
            InventorySlotEntry found = default;
            bool any = false;
            foreach (byte[] body in Bodies(client, InventorySlotUpdate.MessageTypeId))
            {
                var entries = new InventorySlotEntry[InventoryConstants.INVENTORY_SLOT_COUNT];
                Assert.IsTrue(InventorySlotUpdateCodec.TryReadBody(body, entries, out int count));
                for (int i = 0; i < count; i++)
                {
                    if (entries[i].SlotIndex == slot)
                    {
                        found = entries[i];
                        any = true;
                    }
                }
            }

            Assert.IsTrue(any, "an InventorySlotUpdate for slot " + slot + " reached client " + client);
            return found;
        }

        // ---- state readers ----

        private static int BagCount(WiRig rig, uint character, uint item)
        {
            int total = 0;
            for (int i = 0; i < InventoryConstants.INVENTORY_SLOT_COUNT; i++)
            {
                InventorySlot slot = rig.Comp.ZoneInventory.GetSlot(new CharacterID(character), i);
                if (slot.ItemId == new ItemID(item))
                {
                    total += slot.Quantity;
                }
            }

            return total;
        }

        private static bool HpCooldownActive(WiRig rig, uint character)
        {
            return rig.Comp.ConsumableCooldowns.IsActive(new CharacterID(character), EffectType.RestoreHP);
        }

        private static bool IsSessionConnected(WiRig rig, uint character)
        {
            return rig.Comp.ZoneInstancing.Sessions.TryGetSessionState(AccountOf(character).RawValue, out SessionState state)
                && state == SessionState.Connected;
        }

        // The rig class must be able to hold the QA numbers: HP 100 + 80 = 180 needs MaxHP >= 180; the MP use needs MaxMP > 0.
        private void AssertPotionPreconditions(WiRig rig, EntityID a, out int maxMp)
        {
            ConsumableData hp = _items.Database.GetItem(new ItemID(HP_POTION)).ConsumableData;
            ConsumableData mp = _items.Database.GetItem(new ItemID(MP_POTION)).ConsumableData;
            Assert.IsNotNull(hp, "HP Small is a consumable");
            Assert.AreEqual(EffectType.RestoreHP, hp.EffectType);
            Assert.AreEqual(HP_MAGNITUDE, hp.EffectMagnitude, "HP Small restores the QA magnitude");
            Assert.IsNotNull(mp, "item " + MP_POTION + " is a consumable");
            Assert.AreEqual(EffectType.RestoreMP, mp.EffectType, "item " + MP_POTION + " is MP Small");
            Assert.GreaterOrEqual(rig.Comp.ZoneCharacterStats.GetEffectiveStat(a, StatID.MaxHP), HP_AFTER_USE,
                "the rig class has MaxHP for the 100 to 180 restore");
            maxMp = rig.Comp.ZoneCharacterStats.GetEffectiveStat(a, StatID.MaxMP);
            Assert.Greater(maxMp, 0, "the rig class has MaxMP");
            Assert.Greater(maxMp, (int)MP_START, "MP below max after damage");
        }

        private void AssertBystanderQuiet()
        {
            foreach (Msg m in _log)
            {
                if (m.Client != CLIENT_B)
                {
                    continue;
                }

                Assert.IsFalse(Array.IndexOf(UseTypes, m.Type) >= 0, "bystander B got consumable message 0x" + m.Type.ToString("X4"));
            }
        }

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
        public void test_consumable_use_end_to_end_use_cooldown_duplicate_and_bystander_over_the_real_admission_path()
        {
            // Arrange
            using (var problems = new ProblemCounter())
            {
                MakeRecord(CHAR_A, true);
                MakeRecord(CHAR_B, false);
                WiRig rig = StartZone();
                EntityID a = Enter(rig, CLIENT_A, CHAR_A, Token(1), true);
                EntityID b = Enter(rig, CLIENT_B, CHAR_B, Token(50), false);
                AssertPotionPreconditions(rig, a, out int maxMp);
                rig.Comp.ZoneCharacterStats.SetCurrentHP(a, HP_START);
                rig.Comp.ZoneCharacterStats.SetCurrentMP(a, MP_START);
                Assert.AreEqual(POTION_STACK, BagCount(rig, CHAR_A, HP_POTION), "seeded HP potions");
                Collect(rig);
                Assert.IsTrue(_log.Exists(m => m.Client == CLIENT_B), "positive control: B's messages are collected");
                _log.Clear();

                // Act + Assert: AC-1 use, including the owner's InventorySlotUpdate (TD-118 closed by Client State Mirror Story 003).
                Use(rig, CLIENT_A, a, REQ_HP_FIRST, HP_POTION);
                PumpUntil(rig, () => HasResult(CLIENT_A, REQ_HP_FIRST), "UseItemResult");
                UseItemResult first = ResultFor(CLIENT_A, REQ_HP_FIRST);
                Assert.AreEqual(HP_POTION, first.ItemId);
                Assert.AreEqual(HP_AFTER_USE, first.NewResourceValue, "restored HP, within max");
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, first.NewInventoryQuantity, "total quantity after the use");
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, BagCount(rig, CHAR_A, HP_POTION), "server bag matches the result");
                Assert.AreEqual((float)HP_AFTER_USE, rig.Comp.ZoneCharacterStats.GetCurrentHP(a), "server HP matches the result");
                Assert.AreEqual(1, Bodies(CLIENT_A, InventorySlotUpdate.MessageTypeId).Count, "exactly one slot update for the use");
                InventorySlotEntry slotUpdate = LastSlotUpdate(CLIENT_A, HP_SLOT);
                Assert.AreEqual(new ItemID(HP_POTION), slotUpdate.ItemId, "the update names the potion");
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, slotUpdate.Quantity, "the update carries the new quantity");

                // Act + Assert: AC-2 cooldown, then an MP use in the same window
                byte[] firstBody = Bodies(CLIENT_A, UseItemResult.MessageTypeId)[0];
                Use(rig, CLIENT_A, a, REQ_HP_SECOND, HP_POTION);
                PumpUntil(rig, () => HasRejected(CLIENT_A, REQ_HP_SECOND), "UseItemRejected for the second HP request");
                Assert.AreEqual(UseItemRejectedReason.RejectedOnCooldown, RejectedFor(CLIENT_A, REQ_HP_SECOND).Reason);
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, BagCount(rig, CHAR_A, HP_POTION), "nothing consumed on the rejection");
                Assert.AreEqual((float)HP_AFTER_USE, rig.Comp.ZoneCharacterStats.GetCurrentHP(a));
                Use(rig, CLIENT_A, a, REQ_MP, MP_POTION);
                PumpUntil(rig, () => HasResult(CLIENT_A, REQ_MP), "UseItemResult for MP");
                UseItemResult mpResult = ResultFor(CLIENT_A, REQ_MP);
                float mpMagnitude = _items.Database.GetItem(new ItemID(MP_POTION)).ConsumableData.EffectMagnitude;
                Assert.AreEqual((int)Math.Min((float)maxMp, MP_START + mpMagnitude), mpResult.NewResourceValue, "restored MP, clamped to max");
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, mpResult.NewInventoryQuantity);
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, BagCount(rig, CHAR_A, MP_POTION));

                // Act + Assert: AC-3 duplicate of the first request id
                int resultsBefore = Bodies(CLIENT_A, UseItemResult.MessageTypeId).Count;
                int rejectedBefore = Bodies(CLIENT_A, UseItemRejected.MessageTypeId).Count;
                Assert.IsTrue(HpCooldownActive(rig, CHAR_A), "precondition: a re-run would hit the cooldown, so only the cache can answer");
                Use(rig, CLIENT_A, a, REQ_HP_FIRST, HP_POTION);
                PumpUntil(rig, () => Bodies(CLIENT_A, UseItemResult.MessageTypeId).Count > resultsBefore, "the replayed UseItemResult");
                Settle(rig, SETTLE_TICKS);
                List<byte[]> results = Bodies(CLIENT_A, UseItemResult.MessageTypeId);
                CollectionAssert.AreEqual(firstBody, results[results.Count - 1], "the duplicate gets the byte-equal result");
                Assert.AreEqual(resultsBefore + 1, results.Count, "exactly one replayed result");
                Assert.AreEqual(rejectedBefore, Bodies(CLIENT_A, UseItemRejected.MessageTypeId).Count,
                    "the duplicate was answered from the cache, not re-run into a cooldown rejection");
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, BagCount(rig, CHAR_A, HP_POTION), "the duplicate consumed nothing");
                Assert.AreEqual((float)HP_AFTER_USE, rig.Comp.ZoneCharacterStats.GetCurrentHP(a), "the duplicate changed no HP");

                // AC-5 bystander, with a positive control: B's own request is answered to B, so B's channel would have shown a leak.
                Settle(rig, SETTLE_TICKS);
                AssertBystanderQuiet();
                Use(rig, CLIENT_B, b, REQ_BYSTANDER, HP_POTION);
                PumpUntil(rig, () => HasRejected(CLIENT_B, REQ_BYSTANDER), "B's own rejection");
                Assert.AreEqual(UseItemRejectedReason.RejectedNoItem, RejectedFor(CLIENT_B, REQ_BYSTANDER).Reason, "B holds no potion");
                Assert.IsFalse(HasRejected(CLIENT_A, REQ_BYSTANDER), "B's reply did not reach A");

                // AC-6
                problems.AssertQuiet(2);
                CollectionAssert.IsEmpty(problems.GuardRejections, "no request was dropped by the guard chain");
            }
        }

        [Test]
        public void test_consumable_use_end_to_end_token_reconnect_resets_the_cooldown_and_the_dedup_cache()
        {
            // Arrange: A is admitted through the gateway admit with a known token and uses a potion (the HP cooldown starts).
            using (var problems = new ProblemCounter())
            {
                MakeRecord(CHAR_A, true);
                WiRig rig = StartZone();
                ZoneInstancingWiring wiring = rig.Comp.ZoneInstancing;
                byte[] token = Token(1);
                EntityID a = Enter(rig, CLIENT_A, CHAR_A, token, true);
                AssertPotionPreconditions(rig, a, out _);
                rig.Comp.ZoneCharacterStats.SetCurrentHP(a, HP_START);
                Collect(rig);
                _log.Clear();
                Use(rig, CLIENT_A, a, REQ_HP_FIRST, HP_POTION);
                PumpUntil(rig, () => HasResult(CLIENT_A, REQ_HP_FIRST), "the first UseItemResult");
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, ResultFor(CLIENT_A, REQ_HP_FIRST).NewInventoryQuantity);
                Assert.IsTrue(HpCooldownActive(rig, CHAR_A), "precondition: the HP cooldown is active (the clock is held)");
                Assert.IsTrue(IsSessionConnected(rig, CHAR_A));

                // Act 1: the heartbeat sweep (as Authentication SeedGhost) turns A into a ghost.
                uint ghostTick = rig.Comp.TickLoop.ServerTickNumber + GHOST_TICK_JUMP;
                wiring.Sessions.EvaluateTimeouts(ghostTick, HEARTBEAT_TIMEOUT_TICKS, CONNECTING_TIMEOUT_TICKS);

                // Assert 1: the session is the ghost; the zone slot is still A's (the only slot check the reconnect makes: the
                // character's slot with the same account). The pool slot state is not flipped by the sweep, see the report.
                Assert.IsTrue(wiring.Sessions.TryGetSessionState(AccountOf(CHAR_A).RawValue, out SessionState ghostState));
                Assert.AreEqual(SessionState.Disconnected_SessionActive, ghostState);
                Assert.IsTrue(wiring.Pool.TryFindPlayerByCharacter(new CharacterID(CHAR_A), out EntityID ghostEntity));
                Assert.AreEqual(a, ghostEntity, "the ghost's slot is A's");
                Assert.IsTrue(wiring.Pool.TryGetPlayer(a, out ZonePlayerSlot ghostSlot));
                Assert.AreEqual(AccountOf(CHAR_A), ghostSlot.Account);
                Assert.IsTrue(HpCooldownActive(rig, CHAR_A), "the ghost keeps its cooldown until the reconnect");

                // Act 2: the gateway rotates the token; the new connection presents the rotated token.
                wiring.GatewayReconnect.Handle(REQ_RECONNECT, AccountOf(CHAR_A), token, rig.Comp.TickLoop.ServerTickNumber);
                byte[] rotated = RotatedTokenFor(REQ_RECONNECT);
                CollectionAssert.AreNotEqual(token, rotated, "the token was rotated");
                EnterReconnect(rig, CLIENT_A_RECONNECTED, CHAR_A, rotated, a);
                Collect(rig);
                _log.Clear();

                // Assert 2: connected again on the same slot, cooldown reset by the zone entry.
                Assert.IsTrue(IsSessionConnected(rig, CHAR_A), "the session is Connected after the reconnect");
                Assert.IsTrue(wiring.Pool.TryGetPlayer(a, out ZonePlayerSlot rebound));
                Assert.AreEqual(CLIENT_A_RECONNECTED, rebound.ClientId, "the slot points at the new connection");
                Assert.IsFalse(HpCooldownActive(rig, CHAR_A), "the zone entry reset the HP cooldown");
                Assert.AreEqual(POTIONS_AFTER_ONE_USE, BagCount(rig, CHAR_A, HP_POTION), "the bag survived the ghost period");

                // Act 3: the new connection reuses the first request id. The dedup cache is keyed by character, not connection
                // (ConsumableUseService: _cache.TryBegin(context.CharacterId, ...)), so a stale entry would replay the old result.
                rig.Comp.ZoneCharacterStats.SetCurrentHP(a, HP_START);
                Use(rig, CLIENT_A_RECONNECTED, a, REQ_HP_FIRST, HP_POTION);
                PumpUntil(rig, () => HasResult(CLIENT_A_RECONNECTED, REQ_HP_FIRST),
                    "UseItemResult on the new connection");

                // Assert 3: accepted at once, as a new request; client state equals the server state.
                UseItemResult result = ResultFor(CLIENT_A_RECONNECTED, REQ_HP_FIRST);
                Assert.AreEqual(POTIONS_AFTER_RECONNECT_USE, result.NewInventoryQuantity, "a new use, not the cached result");
                Assert.AreEqual(HP_AFTER_USE, result.NewResourceValue);
                Assert.AreEqual(POTIONS_AFTER_RECONNECT_USE, BagCount(rig, CHAR_A, HP_POTION), "server bag matches the result");
                Assert.AreEqual((float)HP_AFTER_USE, rig.Comp.ZoneCharacterStats.GetCurrentHP(a), "server HP matches the result");

                // Act 4 + Assert 4: the use restarted the cooldown, so a new id on the new connection is rejected; the old
                // connection received nothing after the reconnect.
                Use(rig, CLIENT_A_RECONNECTED, a, REQ_HP_AFTER_RECONNECT, HP_POTION);
                PumpUntil(rig, () => HasRejected(CLIENT_A_RECONNECTED, REQ_HP_AFTER_RECONNECT), "the cooldown rejection after the reconnect use");
                Assert.AreEqual(UseItemRejectedReason.RejectedOnCooldown, RejectedFor(CLIENT_A_RECONNECTED, REQ_HP_AFTER_RECONNECT).Reason);
                Assert.AreEqual(POTIONS_AFTER_RECONNECT_USE, BagCount(rig, CHAR_A, HP_POTION), "nothing consumed on the rejection");
                Assert.IsFalse(_log.Exists(m => m.Client == CLIENT_A && Array.IndexOf(UseTypes, m.Type) >= 0),
                    "the old connection got no consumable message after the reconnect");

                // AC-6: the reconnect adds one snapshot skip (a second entry) but no PlayerJoinedZone skip (it is not a new join): measured, same tags and types as the D5 list.
                problems.AssertQuiet(2, 1);
                CollectionAssert.IsEmpty(problems.GuardRejections, "no request was dropped by the guard chain");
            }
        }
    }
}
#endif
