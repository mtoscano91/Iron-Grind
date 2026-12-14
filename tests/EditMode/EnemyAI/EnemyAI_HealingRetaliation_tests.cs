using System;
using System.Collections.Generic;
using IronGrind.AutoAttackCombat;
using IronGrind.CharacterPersistence;
using IronGrind.CharacterStats;
using IronGrind.Currency;
using IronGrind.DamageCalculation;
using IronGrind.Events;
using IronGrind.LootTableSystem;
using IronGrind.ServerLogic.EnemyAI;
using IronGrind.ServerLogic.Navigation;
using IronGrind.ServerLogic.ZoneInstancing;
using IronGrind.ServerLogic.ZoneServer;
using IronGrind.Tests.EditMode.CharacterStats;
using IronGrind.Tests.EditMode.Randomness;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;
using ZoneStats = IronGrind.CharacterStats.CharacterStats;

namespace IronGrind.Tests.EditMode.EnemyAI
{
    /// <summary>
    /// Mob healing and retaliation (quick spec <c>mob-healing-and-retaliation-2026-12-14</c>, AC-1 to AC-9), over the real
    /// Character Stats. The mob has 100 MaxHP, aggro range 8 and leash range 20, so a heal is 5 HP, or 10 HP after giving up.
    /// </summary>
    [TestFixture]
    internal sealed class EnemyAI_HealingRetaliation_Tests
    {
        private const uint TYPE_RAW = 1u;
        private const int MAX_HP = 100;
        private const float RETURN_SPEED_CAP = 5f;
        private const float DELTA = 0.05f;
        private const float TOLERANCE = 0.001f;
        private const double NON_ENRAGED_ROLL = 0.5;
        private const uint SECOND = EnemyAISystem.REGEN_INTERVAL_TICKS;

        private static readonly ZoneID Zone = new ZoneID(7u);
        private static readonly EntityID Mob = new EntityID(3001u);
        private static readonly EntityID PlayerA = new EntityID(101u);
        private static readonly EntityID PlayerB = new EntityID(102u);
        private static readonly Vector3 BeyondAggro = new Vector3(15f, 0f, 0f);
        private static readonly Vector3 BeyondLeash = new Vector3(25f, 0f, 0f);

        private ZoneStats _stats;
        private MobEventBus _bus;
        private MobRuntimeStore _store;
        private ScriptedRandomProvider _random;
        private FakeCandidates _players;
        private RecordingLoot _loot;
        private EnemyAISystem _system;
        private uint _tick;

        [SetUp]
        public void SetUp()
        {
            _stats = CharacterStatsFixture.Create();
            _bus = new MobEventBus();
            var registry = new OneMobRegistry();
            _random = new ScriptedRandomProvider();
            _store = new MobRuntimeStore(Zone, _bus, registry, _random, new CharacterStatsMobStatWriter(_stats), 4);
            _players = new FakeCandidates();
            _loot = new RecordingLoot();
            _system = new EnemyAISystem(Zone, _bus, _store, registry, new QuietNavigation(),
                new CharacterStatsZoneEntityStatReader(_stats), new NoAttack(), EnemyAIConfigValues.Defaults, RETURN_SPEED_CAP,
                _players, new NoCombat(), _loot, 4, new CharacterStatsMobHealer(_stats));
            _tick = 0u;
        }

        [TearDown]
        public void TearDown()
        {
            _system.Dispose();
            _store.Dispose();
        }

        private MobController Spawn(float hp)
        {
            _random.EnqueueDouble(NON_ENRAGED_ROLL);
            _bus.RaiseMobSpawned(new MobSpawnedArgs(Zone, Mob, new MobTypeID(TYPE_RAW), Vector3.zero));
            _stats.SetCurrentHP(Mob, hp);
            Assert.IsTrue(_system.TryGetController(Mob, out MobController controller));
            return controller;
        }

        private void AddPlayer(EntityID id, Vector3 position)
        {
            _stats.SetBaseStat(id, StatID.MaxHP, MAX_HP);
            _stats.SetCurrentHP(id, MAX_HP);
            _players.Positions[id] = position;
        }

        private void Run(uint ticks)
        {
            for (uint i = 0u; i < ticks; i++)
            {
                _system.Run(++_tick, DELTA);
            }
        }

        private float Hp => _stats.GetCurrentHP(Mob);

        // ---------------------------------------------------------------- AC-1 to AC-4, AC-9: healing

        [Test]
        public void test_mob_regen_dormant_mob_heals_five_percent_on_tick_twenty_and_not_before()
        {
            Spawn(50f);

            Run(SECOND - 1u);
            Assert.AreEqual(50f, Hp, TOLERANCE);
            Run(1u);

            Assert.AreEqual(55f, Hp, TOLERANCE);
        }

        [Test]
        public void test_mob_regen_stops_exactly_at_max_hp()
        {
            Spawn(97f);

            Run(SECOND * 3u);

            Assert.AreEqual((float)MAX_HP, Hp, TOLERANCE);
        }

        [Test]
        public void test_mob_regen_given_up_mob_heals_double_also_after_it_is_home_until_full()
        {
            MobController controller = Spawn(70f);
            controller.ForceStateForTest(MobState.Returning);   // already at its spawn point: Dormant on the next tick

            Run(SECOND);
            Assert.AreEqual(MobState.Dormant, controller.State);
            Assert.AreEqual(80f, Hp, TOLERANCE);
            Run(SECOND * 2u);
            Assert.AreEqual((float)MAX_HP, Hp, TOLERANCE);

            // Full: the faster rate is over.
            Run(1u);
            _stats.SetCurrentHP(Mob, 50f);
            Run(SECOND);
            Assert.AreEqual(55f, Hp, TOLERANCE);
        }

        [TestCase(MobState.Pursuing)]
        [TestCase(MobState.WindingUp)]
        [TestCase(MobState.AttackExecution)]
        [TestCase(MobState.Recovering)]
        [TestCase(MobState.Dead)]
        public void test_mob_regen_gives_nothing_outside_dormant_and_returning(MobState state)
        {
            MobController controller = Spawn(50f);
            controller.ForceStateForTest(state);

            for (uint i = 0u; i < SECOND * 2u; i++)
            {
                Assert.AreEqual(0f, controller.TakeHealDue((int)SECOND));
            }
        }

        [Test]
        public void test_mob_regen_enraged_mob_heals_from_its_effective_max_hp()
        {
            Spawn(50f);
            _stats.SetBaseStat(Mob, StatID.MaxHP, 200);

            Run(SECOND);

            Assert.AreEqual(60f, Hp, TOLERANCE);
        }

        [Test]
        public void test_mob_regen_full_hp_mob_costs_no_allocation()
        {
            MobController controller = Spawn(MAX_HP);
            controller.TakeHealDue((int)SECOND);

            Assert.That(() => { controller.TakeHealDue((int)SECOND); }, Is.Not.AllocatingGCMemory());
        }

        // ---------------------------------------------------------------- AC-8: loot credit

        [Test]
        public void test_mob_regen_drops_the_loot_record_only_when_the_mob_is_full()
        {
            Spawn(90f);

            Run(SECOND);
            Assert.AreEqual(0, _loot.Cleared.Count, "healed to 95");
            Run(SECOND);

            CollectionAssert.AreEqual(new[] { Mob }, _loot.Cleared);
            Run(SECOND * 2u);
            Assert.AreEqual(1, _loot.Cleared.Count, "a full mob is not cleared again");
        }

        // ---------------------------------------------------------------- AC-5 to AC-7: retaliation

        [Test]
        public void test_mob_retaliation_hit_from_outside_aggro_range_is_answered_on_the_next_tick()
        {
            MobController controller = Spawn(50f);
            AddPlayer(PlayerA, BeyondAggro);
            Run(1u);
            Assert.AreEqual(MobState.Dormant, controller.State);

            _system.NotifyMobHit(Mob, PlayerA);
            Run(1u);

            Assert.AreEqual(MobState.Pursuing, controller.State);
            Assert.AreEqual(PlayerA, controller.TargetEntityID);
        }

        [Test]
        public void test_mob_retaliation_first_hit_wins_and_a_second_attacker_does_not_take_over()
        {
            MobController controller = Spawn(50f);
            AddPlayer(PlayerA, BeyondAggro);
            AddPlayer(PlayerB, -BeyondAggro);
            _system.NotifyMobHit(Mob, PlayerA);
            _system.NotifyMobHit(Mob, PlayerB);
            Run(1u);

            _system.NotifyMobHit(Mob, PlayerB);
            Run(1u);

            Assert.AreEqual(PlayerA, controller.TargetEntityID);
        }

        [Test]
        public void test_mob_retaliation_returning_mob_ignores_the_hit_also_once_it_is_home()
        {
            MobController controller = Spawn(50f);
            AddPlayer(PlayerA, BeyondAggro);
            controller.ForceStateForTest(MobState.Returning);

            _system.NotifyMobHit(Mob, PlayerA);
            Run(3u);

            Assert.AreEqual(MobState.Dormant, controller.State);
            Assert.IsNull(controller.TargetEntityID);
        }

        [Test]
        public void test_mob_retaliation_attacker_beyond_the_leash_is_not_chased_and_the_mob_heals_double()
        {
            MobController controller = Spawn(50f);
            AddPlayer(PlayerA, BeyondLeash);

            _system.NotifyMobHit(Mob, PlayerA);
            Run(SECOND);

            Assert.AreEqual(MobState.Dormant, controller.State);
            Assert.IsNull(controller.TargetEntityID);
            Assert.AreEqual(60f, Hp, TOLERANCE);
        }

        [Test]
        public void test_mob_retaliation_new_target_ends_the_faster_healing()
        {
            MobController controller = Spawn(50f);
            AddPlayer(PlayerA, BeyondLeash);
            _system.NotifyMobHit(Mob, PlayerA);
            Run(1u);
            Assert.IsTrue(controller.GaveUp);

            _players.Positions[PlayerA] = BeyondAggro;
            _system.NotifyMobHit(Mob, PlayerA);
            Run(1u);

            Assert.AreEqual(MobState.Pursuing, controller.State);
            Assert.IsFalse(controller.GaveUp);
        }

        [Test]
        public void test_mob_retaliation_applier_applies_the_damage_and_reports_only_real_hits()
        {
            MobController controller = Spawn(MAX_HP);
            AddPlayer(PlayerA, BeyondAggro);
            var applier = new MobRetaliationApplier(new CharacterStatsAutoAttackDamageApplier(_stats));
            applier.Apply(PlayerA, Mob, Hit(1));   // no system yet: damage only
            applier.EnemyAI = _system;

            applier.Apply(PlayerA, Mob, Hit(0));
            Run(1u);
            Assert.AreEqual(MobState.Dormant, controller.State);
            applier.Apply(PlayerA, Mob, Hit(9));
            Run(1u);

            Assert.AreEqual(90f, Hp, TOLERANCE);
            Assert.AreEqual(MobState.Pursuing, controller.State);
        }

        private static DamageResult Hit(int damage) => new DamageResult(damage, 0, damage, false, false, default, false);

        // ---------------------------------------------------------------- fakes

        private sealed class OneMobRegistry : IMobDefinitionRegistry
        {
            private readonly MobDefinition _definition = new MobDefinition(
                mobTypeID: new MobTypeID(TYPE_RAW), displayName: "Test Mob", baseMaxHP: MAX_HP, baseAttackPower: 10,
                baseDefense: 5, attackRange: 2f, moveSpeed: 3.5f, aggroRange: 8f, leashRange: 20f, attackWindUpTicks: 12,
                attackRecoveryTicks: 6, attackCooldownTicks: 10, killXP: 10, mobTier: MobTier.Common, enragedChance: 0f,
                enragedMaxHPMultiplier: 1.5f, enragedAttackPowerMultiplier: 1.3f, enragedXPMultiplier: 1.5f,
                enragedLootQualityBonusTier: 1);

            public MobDefinition GetDefinition(MobTypeID id) => _definition;
        }

        private sealed class QuietNavigation : INavigationProvider
        {
            public void SetDestination(EntityID agent, Vector3 target) { }

            public void SetSpeed(EntityID agent, float speed) { }

            public void Stop(EntityID agent) { }

            public void Resume(EntityID agent) { }

            public bool IsPathStale(EntityID agent) => false;

            public Vector3 GetCurrentVelocity(EntityID agent) => Vector3.zero;
        }

        private sealed class NoAttack : IMobAttackResolver
        {
            public void ResolveAttack(EntityID mob, EntityID target, Vector3 mobPos, Vector3 targetPos, float attackRange,
                Vector3 capturedForward)
            {
            }
        }

        private sealed class NoCombat : ICombatService
        {
            public event Action<MobDeathContext> OnMobDied
            {
                add { }
                remove { }
            }
        }

        private sealed class FakeCandidates : IAggroCandidateSource
        {
            public readonly Dictionary<EntityID, Vector3> Positions = new Dictionary<EntityID, Vector3>();

            public void CopyPlayers(List<(EntityID Id, Vector3 Position)> into)
            {
                foreach (KeyValuePair<EntityID, Vector3> pair in Positions)
                {
                    into.Add((pair.Key, pair.Value));
                }
            }

            public bool TryGetPlayerPosition(EntityID id, out Vector3 position) => Positions.TryGetValue(id, out position);
        }

        private sealed class RecordingLoot : ILootTableService
        {
            public readonly List<EntityID> Cleared = new List<EntityID>();

            public void RecordDamage(EntityID mobEntityId, CharacterID attacker, uint finalDamage) { }

            public void ClearMob(EntityID mobEntityId) => Cleared.Add(mobEntityId);

            public void ResolveMobDrop(EntityID mobEntityID, int tierShift) { }

            public void Clear() { }
        }
    }
}
