#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Text.RegularExpressions;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.InventorySystem;
using IronGrind.LevelingSystem;
using IronGrind.ItemDatabase;
using IronGrind.Networking;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.SkillSystem;
using IronGrind.Tests.EditMode.CharacterPersistence;
using IronGrind.Tests.EditMode.Networking;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace IronGrind.Tests.EditMode.NpcShop
{
    /// <summary>
    /// NPC Shop Story 010 (TR-shop-008, production/epics/npc-shop/story-010-end-to-end-buy-and-sell.md): sell then buy
    /// through the real inbound intake, dispatcher, tick and admission path over the in-memory record store (AC-1 to
    /// AC-4, AC-6, AC-7), and the crash-refund on load followed by a buy (AC-5, AC-7). Decisions D1 to D5 of the story.
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_EndToEnd_Tests
    {
        private const string CATALOG_PATH = "Assets/data/Shop/NpcShopCatalog.asset";
        private const uint CLIENT_A = 21u;
        private const uint CLIENT_B = 22u;
        private const uint CLIENT_D = 23u;
        private const uint CHAR_A = 21u;
        private const uint CHAR_B = 22u;
        private const uint CHAR_D = 23u;
        private const uint ACCOUNT_OFFSET = 1000u;
        private const byte CLASS_WARRIOR = 0;
        private const uint NPC_ID = 4u;
        private const uint START_GOLD = 500u;
        private const int POTION_STACK = 10;
        private const int POTIONS_SOLD = 5;
        private const uint POTION = MvpItemFixture.HP_POTION_SMALL;
        private const uint SCROLL = 35u;
        private const uint SCROLL_PRICE = 90u;
        private const uint SKILL_HIT = 202u;
        private const uint MP_POTION = 32u;
        private const uint FILLER_ITEM = MvpItemFixture.BRONZE_SWORD;
        private const uint STORED_VERSION = 5u;
        private const uint CRASH_REQUEST_ID = 77u;
        private const int PUMP_BUDGET = 200;
        private const int WAIT_STEP_MS = 5; // the write queue and load run on worker threads; completions land on a later tick
        private const int SETTLE_TICKS = 3;
        private const string NAVMESH_ERROR = "NavMesh unavailable";
        private const string RECONCILED_LOG = "PendingPurchaseReconciled";
        private const string GUARD_PREFIX = "[CrossCuttingRpcGuardChain] Evaluate:";

        // EditMode rig noise (D5 amended, user decision 2026-11-25), each matched by source tag and log type and counted:
        // the NavMesh error and the SessionReady stand-in once per rig; per entering player one snapshot skip and one
        // PlayerJoinedZone skip (no NavMesh, so no movement state for an entering player).
        private enum Noise { NavMesh, SessionReadyStub, SnapshotSkipped, JoinedSkipped }

        private static readonly (Noise Kind, LogType Type, Regex Pattern)[] RigNoise =
        {
            (Noise.NavMesh, LogType.Error, new Regex(@"^\[Movement\] NavMesh unavailable")),
            (Noise.SessionReadyStub, LogType.Warning, new Regex("^" + Regex.Escape(LoggingZoneEntryResponder.NOT_IMPLEMENTED_MESSAGE) + "$")),
            (Noise.SnapshotSkipped, LogType.Warning, new Regex(@"^\[ZoneSnapshotBuilder\] SnapshotEntitySkipped: player EntityID\(\d+\) in ZoneID\(\d+\) has no state data")),
            (Noise.JoinedSkipped, LogType.Warning, new Regex(@"^\[ZoneEntryCompletion\] PlayerJoinedZoneSkipped: no state data for EntityID\(\d+\)")),
        };

        // The shop's server-to-client and client-to-server message types (a bystander receives none of them).
        private static readonly ushort[] ShopTypes =
        {
            OpenNPCInteraction.MessageTypeId, CloseNPCInteraction.MessageTypeId, NPCInteractionOpened.MessageTypeId,
            RejectedNotInTownHub.MessageTypeId, BuyRequest.MessageTypeId, BuyResult.MessageTypeId, SellRequest.MessageTypeId,
            SellResult.MessageTypeId, RejectedNoNPCSession.MessageTypeId, RejectedInvalidQuantity.MessageTypeId,
            RejectedItemNotInCatalog.MessageTypeId, RejectedInsufficientFunds.MessageTypeId, RejectedInventoryFull.MessageTypeId,
            RejectedRateLimited.MessageTypeId, RejectedInvalidSlot.MessageTypeId, RejectedItemMismatch.MessageTypeId,
            RejectedSlotLocked.MessageTypeId, RejectedUnsellable.MessageTypeId,
        };

        private readonly List<WiRig> _rigs = new List<WiRig>();
        private readonly Dictionary<uint, uint> _sequence = new Dictionary<uint, uint>();
        private readonly List<Msg> _log = new List<Msg>();
        private readonly List<UnityEngine.Object> _created = new List<UnityEngine.Object>();
        private MvpItemFixture _items;
        private InMemoryCharacterRecordStore _store;
        private NpcShopCatalog _catalogAsset;
        private ValidatedNpcShopCatalog _catalog;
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

        private sealed class AcceptAllValidator : IZoneEntryTokenValidator
        {
            public bool TryValidate(in ZoneEntryRequest request, out AccountID account)
            {
                account = new AccountID(request.Character.RawValue + ACCOUNT_OFFSET);
                return true;
            }
        }

        private sealed class FakeRespawn : ITownRespawnPointProvider
        {
            public Vector3 GetTownRespawnPoint(ZoneID zone) { return Vector3.zero; }
        }

        /// <summary>
        /// Counts Warning / Error / Assert / Exception logs while alive. A line matching one <see cref="RigNoise"/> entry (tag and
        /// type) is counted per kind instead; a guard-chain rejection is counted apart (only the D6 test expects them).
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
            public void AssertQuiet(int entries)
            {
                Assert.AreEqual(0, Count, "no warning, error or exception beyond the expected lines: " + string.Join(" | ", Problems));
                Assert.AreEqual(1, Of(Noise.NavMesh), "one NavMesh error per rig");
                Assert.AreEqual(1, Of(Noise.SessionReadyStub), "one SessionReady stand-in warning per rig");
                Assert.AreEqual(entries, Of(Noise.SnapshotSkipped), "one snapshot skip per entering player");
                Assert.AreEqual(entries, Of(Noise.JoinedSkipped), "one PlayerJoinedZone skip per entering player");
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
            _store = new InMemoryCharacterRecordStore(() => new DateTime(2026, 11, 25, 0, 0, 0, DateTimeKind.Utc));
            _now = 0.0;
            _catalogAsset = AssetDatabase.LoadAssetAtPath<NpcShopCatalog>(CATALOG_PATH);
            Assert.IsNotNull(_catalogAsset, "authored catalog asset at " + CATALOG_PATH);
            NpcShopCatalogValidationResult validated = NpcShopCatalogValidator.Validate(_catalogAsset, _items.Database);
            Assert.IsTrue(validated.IsValid, "authored catalog validates against the MVP items");
            _catalog = validated.Catalog;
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

        // Same approach as PartySystem_EndToEnd_Tests: the full RunTeardown logs a SaveSession error with players admitted.
        private static void DisposeSkillTeardown(WiRig rig)
        {
            FieldInfo field = typeof(ZoneServerComposition).GetField("_disposables", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || !(field.GetValue(rig.Comp) is List<IDisposable> disposables))
            {
                Debug.LogWarning("[NpcShop010] ZoneServerComposition._disposables not found; Skill teardown skipped");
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

        private CharacterRecord MakeRecord(uint character, bool withBag)
        {
            CharacterRecord r = CharacterStubDefaults.CreateRecord(new AccountID(character + ACCOUNT_OFFSET),
                new CharacterID(character), CLASS_WARRIOR);
            r.GoldBalance = START_GOLD;
            r.GoldVersion = STORED_VERSION;
            if (withBag)
            {
                // Slot 0: the potion stack; slots 1..N-2 filler gear; the last slot is the one free slot.
                r.InventorySlots[0] = new ItemID(POTION);
                r.InventoryItemCounts[0] = POTION_STACK;
                for (int i = 1; i < InventoryConstants.INVENTORY_SLOT_COUNT - 1; i++)
                {
                    r.InventorySlots[i] = new ItemID(FILLER_ITEM);
                    r.InventoryItemCounts[i] = 1;
                }
            }

            Assert.IsTrue(_store.InsertAsync(r, default).Result, "seed record inserted");
            return r;
        }

        private WiRig StartZone()
        {
            var definition = ScriptableObject.CreateInstance<ZoneDefinition>();
            definition.SetIsTownHubForTests(true);
            _created.Add(definition);
            var slot = new ZoneDefinitionSlot();
            slot.Set(definition);

            var registry = new ClassRegistry();
            // One skill, so the entry does not log EC-SK-12 ("class has no skills") over the AC-7 window.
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
            var rig = new WiRig();
            _rigs.Add(rig);
            rig.Comp.ClassRegistryOverride = registry;
            rig.Comp.SkillDatabaseOverride = skills;
            rig.Comp.RespawnProviderOverride = new FakeRespawn();
            rig.Comp.RecordStoreOverride = _store;
            rig.Comp.EntryTokenValidatorOverride = new AcceptAllValidator();
            rig.Comp.ItemDatabaseOverride = _items.Database;
            rig.Comp.NpcShopCatalogOverride = _catalog;
            rig.Comp.TownHubQueryOverride = new ZoneDefinitionSlotTownHubQuery(slot);
            rig.Comp.NpcShopClockOverride = () => _now;
            SuRig.Drive(rig.Comp.Start(SuRig.ARGS));
            return rig;
        }

        // The handshake for `character` on connection `client`, then one tick (load drained, admission runs).
        private static EntityID Enter(WiRig rig, uint client, uint character, bool firstEntry)
        {
            Assert.IsTrue(rig.Net.Dispatcher.AddConnection(client));
            rig.Net.ClientListener.AddClient(client);
            ZoneSlotPool pool = rig.Comp.ZoneInstancing.Pool;
            rig.Comp.ZoneInstancing.Admission.BeginEntry(new ZoneEntryRequest(client,
                new CharacterID(character), pool.Zone, new byte[SessionTokenStore.TOKEN_LENGTH_BYTES]));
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

        private void Open(WiRig rig, uint client, EntityID sender)
        {
            var body = new byte[OpenNPCInteraction.BodySize];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(body, NPC_ID);
            Send(rig, client, sender, OpenNPCInteraction.MessageTypeId, body);
        }

        private void Close(WiRig rig, uint client, EntityID sender)
        {
            Send(rig, client, sender, CloseNPCInteraction.MessageTypeId, new byte[CloseNPCInteraction.BodySize]);
        }

        private void Sell(WiRig rig, uint client, EntityID sender, uint requestId, byte slot, uint item, byte quantity)
        {
            var body = new byte[SellRequest.BodySize];
            Assert.IsTrue(new SellRequest(requestId, slot, item, quantity).Write(body));
            Send(rig, client, sender, SellRequest.MessageTypeId, body);
        }

        private void Buy(WiRig rig, uint client, EntityID sender, uint requestId, uint item, byte quantity)
        {
            var body = new byte[BuyRequest.BodySize];
            Assert.IsTrue(new BuyRequest(requestId, item, quantity).Write(body));
            Send(rig, client, sender, BuyRequest.MessageTypeId, body);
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

        private List<GoldSyncEvent> GoldSyncs(uint client)
        {
            var result = new List<GoldSyncEvent>();
            foreach (byte[] body in Bodies(client, GoldSyncEvent.MessageTypeId))
            {
                Assert.IsTrue(BatchSubMessageCodec.TryReadGoldSyncEventBody(body, GoldSyncEvent.MessageTypeId, out GoldSyncEvent gold));
                result.Add(gold);
            }

            return result;
        }

        private bool Has(uint client, ushort type)
        {
            return Bodies(client, type).Count > 0;
        }

        private GoldSyncEvent LastSync(uint client, GoldTransactionReason reason)
        {
            List<GoldSyncEvent> syncs = GoldSyncs(client);
            for (int i = syncs.Count - 1; i >= 0; i--)
            {
                if (syncs[i].Reason == reason)
                {
                    return syncs[i];
                }
            }

            Assert.Fail("no GoldSyncEvent with reason " + reason);
            return default;
        }

        // ---- state readers ----

        private uint Gold(WiRig rig, uint character)
        {
            return rig.Comp.ZoneCurrency.GetBalance(new CharacterID(character));
        }

        private uint StoredGold(uint character)
        {
            return _store.FetchAsync(new CharacterID(character), default).Result.GoldBalance;
        }

        private int Outstanding(uint character)
        {
            return _store.LoadOutstandingAsync(new CharacterID(character), default).Result.Count;
        }

        // ---- scenario steps ----

        private void OpenAndAssert(WiRig rig, EntityID a)
        {
            Open(rig, CLIENT_A, a);
            PumpUntil(rig, () => Has(CLIENT_A, NPCInteractionOpened.MessageTypeId), "NPCInteractionOpened");
            Assert.AreEqual(1, Bodies(CLIENT_A, NPCInteractionOpened.MessageTypeId).Count, "exactly one NPCInteractionOpened");
        }

        private void SellAndAssert(WiRig rig, EntityID a)
        {
            var item = _items.Database.GetItem(new ItemID(POTION));
            uint expectedEarned = (uint)(POTIONS_SOLD * item.SellPriceGold);
            Assert.Greater(expectedEarned, 0u, "the potion sells for gold");
            Sell(rig, CLIENT_A, a, 1u, 0, POTION, POTIONS_SOLD);
            PumpUntil(rig, () => Has(CLIENT_A, SellResult.MessageTypeId) && GoldSyncs(CLIENT_A).Count > 0, "SellResult and GoldSyncEvent");

            Assert.IsTrue(SellResult.TryRead(Bodies(CLIENT_A, SellResult.MessageTypeId)[0], out SellResult result));
            Assert.AreEqual(1u, result.RequestId, "request id echoed");
            Assert.AreEqual(POTION, result.ItemId);
            Assert.AreEqual(POTIONS_SOLD, result.QuantitySold);
            Assert.AreEqual(expectedEarned, result.GoldEarned);
            Assert.AreEqual(START_GOLD + expectedEarned, result.NewGoldBalance);
            GoldSyncEvent sync = LastSync(CLIENT_A, GoldTransactionReason.ItemSell);
            Assert.AreEqual(START_GOLD + expectedEarned, sync.NewBalance);
            Assert.AreEqual(new CharacterID(CHAR_A), sync.CharacterId);
            Assert.AreEqual(POTION_STACK - POTIONS_SOLD, rig.Comp.ZoneInventory.GetSlot(new CharacterID(CHAR_A), 0).Quantity);

            // Client State Mirror Story 003 (TD-118): the owner's slot update is already there at the tick that returned the
            // SellResult (PumpUntil stops at the first tick that shows it; a sell has no store write, so nothing is held).
            List<byte[]> updates = Bodies(CLIENT_A, InventorySlotUpdate.MessageTypeId);
            Assert.AreEqual(1, updates.Count, "exactly one InventorySlotUpdate for the sell");
            Assert.AreEqual(1, SlotUpdateEntries(updates[0]).Length, "the update names one slot");
            InventorySlotEntry entry = SlotUpdateEntries(updates[0])[0];
            Assert.AreEqual(0, entry.SlotIndex);
            Assert.AreEqual(new ItemID(POTION), entry.ItemId);
            Assert.AreEqual(POTION_STACK - POTIONS_SOLD, entry.Quantity, "the update carries the remaining quantity");
        }

        private static InventorySlotEntry[] SlotUpdateEntries(byte[] body)
        {
            var entries = new InventorySlotEntry[InventoryConstants.INVENTORY_SLOT_COUNT];
            Assert.IsTrue(InventorySlotUpdateCodec.TryReadBody(body, entries, out int count));
            var result = new InventorySlotEntry[count];
            Array.Copy(entries, result, count);
            return result;
        }

        private void BuyScrollAndAssert(WiRig rig, EntityID a, uint balanceBefore, uint lastSyncVersion)
        {
            Assert.IsTrue(_catalog.TryGetEntry(new ItemID(SCROLL), out ShopCatalogEntry entry));
            Assert.AreEqual(SCROLL_PRICE, entry.BuyPrice, "the authored scroll price");
            int updatesBefore = Bodies(CLIENT_A, InventorySlotUpdate.MessageTypeId).Count;
            int lastSlot = InventoryConstants.INVENTORY_SLOT_COUNT - 1;
            Buy(rig, CLIENT_A, a, 2u, SCROLL, 1);

            // Client State Mirror Story 003 (TD-118): the units are granted, and the slot update sent, only after the BeginPurchase
            // write completes. Every tick before the BuyResult tick must show no update for the buy and an unchanged free slot.
            int pendingTicks = 0;
            for (int tick = 0; tick < PUMP_BUDGET && !Has(CLIENT_A, BuyResult.MessageTypeId); tick++)
            {
                Assert.AreEqual(updatesBefore, Bodies(CLIENT_A, InventorySlotUpdate.MessageTypeId).Count,
                    "no InventorySlotUpdate while the BeginPurchase write is pending (tick " + tick + ")");
                Assert.AreEqual(ItemID.None, rig.Comp.ZoneInventory.GetSlot(new CharacterID(CHAR_A), lastSlot).ItemId,
                    "the free slot is untouched while the BeginPurchase write is pending (tick " + tick + ")");
                pendingTicks++;
                rig.Net.FireTick();
                Thread.Sleep(WAIT_STEP_MS);
                Collect(rig);
            }

            Assert.IsTrue(Has(CLIENT_A, BuyResult.MessageTypeId), "BuyResult within the pump budget");
            Assert.Greater(pendingTicks, 0, "at least one tick ran with the BeginPurchase write pending");
            Assert.AreEqual(updatesBefore + 1, Bodies(CLIENT_A, InventorySlotUpdate.MessageTypeId).Count,
                "exactly one InventorySlotUpdate once the purchase completed, at the BuyResult tick");
            List<byte[]> allUpdates = Bodies(CLIENT_A, InventorySlotUpdate.MessageTypeId);
            InventorySlotEntry[] granted = SlotUpdateEntries(allUpdates[allUpdates.Count - 1]);
            Assert.AreEqual(1, granted.Length);
            Assert.AreEqual(lastSlot, granted[0].SlotIndex);
            Assert.AreEqual(new ItemID(SCROLL), granted[0].ItemId);
            Assert.AreEqual(1, granted[0].Quantity, "the granted quantity");

            // The reply goes out only after the purchase write completed: at the tick it arrives the store already holds it.
            Assert.AreEqual(0, Outstanding(CHAR_A), "no outstanding purchase record when BuyResult arrives");
            Assert.AreEqual(balanceBefore - SCROLL_PRICE, StoredGold(CHAR_A), "stored balance debited when BuyResult arrives");
            Assert.IsTrue(BuyResult.TryRead(Bodies(CLIENT_A, BuyResult.MessageTypeId)[0], out BuyResult result));
            Assert.AreEqual(2u, result.RequestId, "request id echoed");
            Assert.AreEqual(SCROLL, result.ItemId);
            Assert.AreEqual(1, result.Quantity);
            Assert.AreEqual(balanceBefore - SCROLL_PRICE, result.NewGoldBalance);
            GoldSyncEvent sync = LastSync(CLIENT_A, entry.Reason);
            Assert.AreEqual(balanceBefore - SCROLL_PRICE, sync.NewBalance);
            Assert.Greater(sync.Version, lastSyncVersion, "the buy's sync follows the sell's");
            Assert.AreEqual(new ItemID(SCROLL), rig.Comp.ZoneInventory.GetSlot(new CharacterID(CHAR_A),
                InventoryConstants.INVENTORY_SLOT_COUNT - 1).ItemId, "the scroll is in the free slot");
            Assert.AreEqual(0, Outstanding(CHAR_A), "no outstanding purchase record");
        }

        // The bag is now full and the MP potion is not in it, so it cannot stack: the buy refunds and is rejected.
        private void FullBagRefundAndAssert(WiRig rig, EntityID a)
        {
            Assert.IsTrue(rig.Comp.ZoneInventory.IsFull(new CharacterID(CHAR_A)), "the bag is full");
            uint before = Gold(rig, CHAR_A);
            Buy(rig, CLIENT_A, a, 3u, MP_POTION, 1);
            PumpUntil(rig, () => Has(CLIENT_A, RejectedInventoryFull.MessageTypeId), "RejectedInventoryFull");
            PumpUntil(rig, () => Outstanding(CHAR_A) == 0 && StoredGold(CHAR_A) == before, "the refund write");

            Assert.IsTrue(RejectedInventoryFull.TryRead(Bodies(CLIENT_A, RejectedInventoryFull.MessageTypeId)[0], out RejectedInventoryFull rejected));
            Assert.AreEqual(3u, rejected.RequestId, "request id echoed");
            Assert.AreEqual(before, Gold(rig, CHAR_A), "in-memory balance unchanged");
            Assert.AreEqual(before, StoredGold(CHAR_A), "stored balance refunded");
            Assert.AreEqual(0, Outstanding(CHAR_A), "no outstanding purchase record");
        }

        private void CloseThenBuyAndAssert(WiRig rig, EntityID a)
        {
            uint before = Gold(rig, CHAR_A);
            Close(rig, CLIENT_A, a);
            // The close is handled on the tick thread (no worker write), so a few ticks suffice.
            Settle(rig, SETTLE_TICKS);
            Buy(rig, CLIENT_A, a, 4u, SCROLL, 1);
            PumpUntil(rig, () => Has(CLIENT_A, RejectedNoNPCSession.MessageTypeId), "RejectedNoNPCSession");

            Assert.IsTrue(RejectedNoNPCSession.TryRead(Bodies(CLIENT_A, RejectedNoNPCSession.MessageTypeId)[0], out RejectedNoNPCSession rejected));
            Assert.AreEqual(4u, rejected.RequestId, "request id echoed");
            Assert.AreEqual(before, Gold(rig, CHAR_A), "no gold change");
        }

        private void AssertBystanderQuiet()
        {
            foreach (Msg m in _log)
            {
                if (m.Client != CLIENT_B)
                {
                    continue;
                }

                Assert.IsFalse(Array.IndexOf(ShopTypes, m.Type) >= 0, "bystander B got shop message 0x" + m.Type.ToString("X4"));
            }

            foreach (GoldSyncEvent sync in GoldSyncs(CLIENT_B))
            {
                Assert.AreNotEqual(new CharacterID(CHAR_A), sync.CharacterId, "bystander B got a GoldSyncEvent for A");
            }
        }

        // ---- tests ----

        [Test]
        public void test_shop_end_to_end_sell_then_buy_refund_close_and_bystander_over_the_real_admission_path()
        {
            // Arrange
            using (var problems = new ProblemCounter())
            {
                MakeRecord(CHAR_A, true);
                MakeRecord(CHAR_B, false);
                WiRig rig = StartZone();
                EntityID a = Enter(rig, CLIENT_A, CHAR_A, true);
                EntityID b = Enter(rig, CLIENT_B, CHAR_B, false);
                Assert.AreEqual(START_GOLD, Gold(rig, CHAR_A), "admitted with the stored gold");
                Collect(rig);
                Assert.IsTrue(_log.Exists(m => m.Client == CLIENT_B), "positive control: B's messages are collected");
                _log.Clear();

                // Act + Assert: AC-1, AC-2, AC-3, AC-4
                OpenAndAssert(rig, a);
                SellAndAssert(rig, a);
                uint afterSell = Gold(rig, CHAR_A);
                uint sellVersion = LastSync(CLIENT_A, GoldTransactionReason.ItemSell).Version;
                BuyScrollAndAssert(rig, a, afterSell, sellVersion);
                FullBagRefundAndAssert(rig, a);
                CloseThenBuyAndAssert(rig, a);

                // AC-6, AC-7
                AssertBystanderQuiet();
                // Positive control: B's own shop request is answered to B, so B's channel would have shown a leak.
                Open(rig, CLIENT_B, b);
                PumpUntil(rig, () => Has(CLIENT_B, NPCInteractionOpened.MessageTypeId), "B's NPCInteractionOpened");
                problems.AssertQuiet(2);
                CollectionAssert.IsEmpty(problems.GuardRejections, "no request was dropped by the guard chain");
            }
        }

        [Test]
        public void test_shop_end_to_end_crash_refund_on_load_credits_the_character_and_the_next_buy_builds_on_it()
        {
            // Arrange: D's record holds the debited gold and an outstanding purchase of the scroll.
            using (var problems = new ProblemCounter())
            {
                CharacterRecord seeded = MakeRecord(CHAR_D, false);
                uint debited = START_GOLD - SCROLL_PRICE;
                var crashed = new PendingPurchaseRecord(0L, new CharacterID(CHAR_D), CRASH_REQUEST_ID, SCROLL, 1, SCROLL_PRICE,
                    PendingPurchaseState.GoldDebited);
                Assert.AreNotEqual(0L, _store.BeginPurchaseAsync(crashed, debited, seeded.GoldVersion + 1u, default).Result);
                Assert.AreEqual(1, Outstanding(CHAR_D));
                Assert.AreEqual(debited, StoredGold(CHAR_D));
                WiRig rig = StartZone();

                // Act: D enters; the reconciler refunds before admission.
                LogAssert.Expect(LogType.Log, new Regex(RECONCILED_LOG));
                EntityID d = Enter(rig, CLIENT_D, CHAR_D, true);
                Collect(rig);
                _log.Clear();

                // Assert: AC-5
                Assert.AreEqual(0, Outstanding(CHAR_D), "no outstanding record after entry");
                Assert.AreEqual(debited + SCROLL_PRICE, Gold(rig, CHAR_D), "admitted balance = stored balance + record total cost");
                Assert.AreEqual(debited + SCROLL_PRICE, StoredGold(CHAR_D), "the refund is written to the stored record");
                Open(rig, CLIENT_D, d);
                PumpUntil(rig, () => Has(CLIENT_D, NPCInteractionOpened.MessageTypeId), "NPCInteractionOpened");
                Buy(rig, CLIENT_D, d, 1u, SCROLL, 1);
                PumpUntil(rig, () => Has(CLIENT_D, BuyResult.MessageTypeId), "BuyResult");
                Assert.IsTrue(BuyResult.TryRead(Bodies(CLIENT_D, BuyResult.MessageTypeId)[0], out BuyResult result));
                Assert.AreEqual(1u, result.RequestId);
                Assert.AreEqual(debited + SCROLL_PRICE - SCROLL_PRICE, result.NewGoldBalance, "refunded balance minus the price");

                // AC-7
                problems.AssertQuiet(1);
                CollectionAssert.IsEmpty(problems.GuardRejections, "no request was dropped by the guard chain");
            }
        }

        // D6 through the composed zone: the guard chain drops a request from a client without authority over the
        // named entity, and the real slot release withdraws authority.
        [Test]
        public void test_shop_end_to_end_guard_chain_drops_requests_without_authority_and_after_slot_release()
        {
            // Arrange
            const uint STRANGER = 30u;
            const int QUIET_TICKS = 10;
            using (var problems = new ProblemCounter())
            {
                MakeRecord(CHAR_A, true);
                MakeRecord(CHAR_B, false);
                WiRig rig = StartZone();
                EntityID a = Enter(rig, CLIENT_A, CHAR_A, true);
                EntityID b = Enter(rig, CLIENT_B, CHAR_B, false);
                Assert.IsTrue(rig.Net.Dispatcher.AddConnection(STRANGER), "a connection that was never admitted");
                Collect(rig);
                _log.Clear();

                // Act 1: a never-admitted connection names A's entity; A names B's entity.
                Open(rig, STRANGER, a);
                Open(rig, CLIENT_A, b);
                Settle(rig, QUIET_TICKS);

                // Assert 1
                Assert.IsFalse(_log.Exists(m => m.Client == STRANGER && Array.IndexOf(ShopTypes, m.Type) >= 0), "no shop reply to the stranger");
                Assert.IsFalse(Has(CLIENT_A, NPCInteractionOpened.MessageTypeId), "A cannot act as B");
                Assert.IsFalse(Has(CLIENT_B, NPCInteractionOpened.MessageTypeId), "nothing opened for B either");
                Assert.IsTrue(problems.GuardRejections.Exists(l => l.Contains("clientId=" + CLIENT_A + " references EntityID " + b + " owned by clientId=" + CLIENT_B)),
                    "the guard chain dropped A's request naming B's entity: " + string.Join(" | ", problems.GuardRejections));

                // Act 2: B's own request still works; then A's slot is released through the composed pool.
                Open(rig, CLIENT_B, b);
                PumpUntil(rig, () => Has(CLIENT_B, NPCInteractionOpened.MessageTypeId), "B's NPCInteractionOpened");
                Assert.IsTrue(rig.Comp.GuardChain.IsLiveOwner(CLIENT_A, a), "precondition: A holds authority before release");
                Assert.IsTrue(rig.Comp.ZoneInstancing.Pool.ReleasePlayer(a));
                Open(rig, CLIENT_A, a);
                Settle(rig, QUIET_TICKS);

                // Assert 2
                Assert.IsFalse(rig.Comp.GuardChain.IsLiveOwner(CLIENT_A, a));
                Assert.IsFalse(rig.Comp.GuardChain.IsSessionReady(CLIENT_A));
                Assert.IsFalse(Has(CLIENT_A, NPCInteractionOpened.MessageTypeId), "no reply after the slot release");
                Assert.AreEqual(0, problems.Count, "nothing else logged a problem: " + string.Join(" | ", problems.Problems));
            }
        }
    }
}
#endif
