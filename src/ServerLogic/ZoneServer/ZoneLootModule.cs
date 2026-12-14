using System;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.Events;
using IronGrind.InventorySystem;
using IronGrind.ItemDatabase;
using IronGrind.LootTableSystem;
using IronGrind.Networking;
using IronGrind.Randomness;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.PartySystem;
using IronGrind.ServerLogic.ZoneInstancing;
using UnityEngine;
using ZoneStats = IronGrind.CharacterStats.CharacterStats;

namespace IronGrind.ServerLogic.ZoneServer
{
    /// <summary>
    /// The Loot Table System of one zone (TD-107; quick spec <c>loot-zone-wiring-2026-12-14</c>): builds the loot services
    /// over the zone's own systems, ticks them, and flushes them at zone close.
    /// </summary>
    /// <remarks>
    /// As a phase-3 step it runs ground items first, then auctions. A drop resolved by Enemy AI on tick T becomes
    /// collectable on T + 1. Nothing is sent to clients yet except the gold and bag changes of the currency and inventory.
    /// </remarks>
    /// <example>
    /// <code>
    /// var loot = new ZoneLootModule(dependencies);
    /// new EnemyAISystem(..., loot.LootTable, ...);
    /// steps.Add(loot);             // after Combat and Skill
    /// loot.FlushForZoneClose();    // before the zone close steps save the players
    /// </code>
    /// </example>
    public sealed class ZoneLootModule : IZoneSimulationStep, IZoneSlotReleaseListener, IDisposable
    {
        /// <summary>What the module needs from the zone. Every field is required.</summary>
        public sealed class Dependencies
        {
            /// <summary>The validated loot tables.</summary>
            public LootTableRegistry Tables;
            /// <summary>The zone's item database, ready.</summary>
            public IItemDatabase Items;
            /// <summary>The zone's inventory.</summary>
            public IInventoryService Inventory;
            /// <summary>The zone's currency.</summary>
            public ICurrencyService Currency;
            /// <summary>The zone's parties.</summary>
            public PartyRegistry Parties;
            /// <summary>The zone's slots.</summary>
            public ZoneSlotPool Pool;
            /// <summary>The zone's mobs.</summary>
            public MobRuntimeStore Mobs;
            /// <summary>The zone's mob events.</summary>
            public MobEventBus MobEvents;
            /// <summary>The zone's stats (effective mob MaxHP, Enraged included).</summary>
            public ZoneStats Stats;
            /// <summary>Player positions.</summary>
            public IZonePlayerPositionReader Positions;
            /// <summary>Blocks delivery during protected saves.</summary>
            public ILootDeliveryGate Gate;
            /// <summary>The process random provider (ADR-013).</summary>
            public IRandomProvider Random;
            /// <summary>Reads the current server tick.</summary>
            public Func<uint> CurrentTick;
        }

        private readonly PartyRegistry _parties;
        private readonly MobEventBus _mobEvents;
        private readonly Func<uint> _currentTick;
        private readonly LootTeardownCoordinator _teardown;
        private bool _closed;

        /// <summary>Builds the services and subscribes to mob spawns.</summary>
        /// <param name="d">The zone's systems.</param>
        /// <exception cref="ArgumentNullException"><paramref name="d"/> or one of its fields is null.</exception>
        public ZoneLootModule(Dependencies d)
        {
            if (d == null)
            {
                throw new ArgumentNullException(nameof(d));
            }

            _parties = d.Parties ?? throw new ArgumentNullException(nameof(d.Parties));
            _mobEvents = d.MobEvents ?? throw new ArgumentNullException(nameof(d.MobEvents));
            _currentTick = d.CurrentTick ?? throw new ArgumentNullException(nameof(d.CurrentTick));
            ILootDeliveryGate gate = d.Gate ?? throw new ArgumentNullException(nameof(d.Gate));

            var mobInfo = new MobInfoProvider(d.Mobs, d.Stats);
            var cache = new LootEquipmentCache(d.Items);
            GroundItems = new GroundItemService(cache, d.Inventory, new CharacterPositions(d.Parties, d.Positions), d.Items, gate);
            Auctions = new LootAuctionService(GroundItems, d.Parties, cache, d.Currency, d.Inventory, gate);
            var distributor = new LootDropDistributor(d.Parties, cache, GroundItems, _currentTick);
            LootTable = new LootTableService(d.Tables, new PartyTagTracker(d.Parties, mobInfo, _currentTick), d.Parties,
                mobInfo, d.Currency, d.Random, distributor);
            _teardown = new LootTeardownCoordinator(Auctions, GroundItems, LootTable);
            _mobEvents.OnMobSpawned += HandleMobSpawned;
        }

        /// <summary>Damage records and kill resolution; Enemy AI calls it when a mob dies.</summary>
        public ILootTableService LootTable { get; }

        /// <summary>The items on the ground.</summary>
        public IGroundItemService GroundItems { get; }

        /// <summary>The rare-drop auctions.</summary>
        public ILootAuctionService Auctions { get; }

        /// <summary>Ticks the ground items, then the auctions. Does nothing after the zone close flush.</summary>
        /// <param name="currentTick">The server tick.</param>
        /// <param name="deltaTime">Unused.</param>
        public void Run(uint currentTick, float deltaTime)
        {
            if (_closed)
            {
                return;
            }

            GroundItems.Tick(currentTick);
            Auctions.Tick(currentTick);
        }

        /// <summary>
        /// Settles every auction, removes every ground item and drops the damage records. Call it before the closing saves, so
        /// what it delivers is saved. Runs once.
        /// </summary>
        public void FlushForZoneClose()
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _teardown.FlushForZoneTeardown(_currentTick());
        }

        /// <summary>Ends a leaving player's background period, so their items stop being held for it.</summary>
        /// <param name="id">The entity whose slot is about to be released; mobs and unknown ids are ignored.</param>
        public void BeforeRelease(EntityID id)
        {
            if (_parties.TryGetCharacter(id, out CharacterID character))
            {
                GroundItems.NotifyClientDisconnected(character, _currentTick());
            }
        }

        /// <summary>Unsubscribes and disposes the services. Does not flush.</summary>
        public void Dispose()
        {
            _closed = true;
            _mobEvents.OnMobSpawned -= HandleMobSpawned;
            _teardown.Dispose();
        }

        // A reused EntityID must not inherit the damage record of the mob that had it before.
        private void HandleMobSpawned(MobSpawnedArgs args)
        {
            LootTable.ClearMob(args.Entity);
        }

        private sealed class MobInfoProvider : IMobInfoProvider
        {
            private readonly MobRuntimeStore _mobs;
            private readonly ZoneStats _stats;

            public MobInfoProvider(MobRuntimeStore mobs, ZoneStats stats)
            {
                _mobs = mobs ?? throw new ArgumentNullException(nameof(mobs));
                _stats = stats ?? throw new ArgumentNullException(nameof(stats));
            }

            public bool TryGetMob(EntityID mobEntityId, out MobInfo info)
            {
                if (!_mobs.TryGet(mobEntityId, out MobRuntimeEntry entry))
                {
                    info = default;
                    return false;
                }

                info = new MobInfo(entry.MobType, (int)_stats.GetEffectiveStat(mobEntityId, StatID.MaxHP), entry.CommittedPosition);
                return true;
            }
        }

        private sealed class CharacterPositions : ICharacterPositionProvider
        {
            private readonly PartyRegistry _parties;
            private readonly IZonePlayerPositionReader _positions;

            public CharacterPositions(PartyRegistry parties, IZonePlayerPositionReader positions)
            {
                _parties = parties;
                _positions = positions ?? throw new ArgumentNullException(nameof(positions));
            }

            public bool TryGetPosition(CharacterID characterId, out Vector3 position)
            {
                position = default;
                return _parties.TryGetEntity(characterId, out EntityID entity) && _positions.TryGetPosition(entity, out position);
            }
        }
    }
}
