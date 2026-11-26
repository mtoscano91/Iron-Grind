using System;
using System.Collections.Generic;
using System.Reflection;
using IronGrind.Currency;
using IronGrind.ItemDatabase;
using IronGrind.ServerLogic.ConsumableUse;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.ConsumableUse
{
    /// <summary>
    /// Consumable Use Story 002: per-type HP / MP cooldown state (TR-cus-003; Rule 5.11-13, EC-7, EC-9).
    /// </summary>
    [TestFixture]
    internal sealed class ConsumableUse_Cooldowns_Tests
    {
        private sealed class FakeClock
        {
            public double Now = 1000.0;
        }

        private static readonly CharacterID CharA = new CharacterID(1u);
        private static readonly CharacterID CharB = new CharacterID(2u);

        private FakeClock _clock;
        private ConsumableCooldowns _cooldowns;

        [SetUp]
        public void SetUp()
        {
            _clock = new FakeClock();
            _cooldowns = new ConsumableCooldowns(() => _clock.Now);
        }

        // ---- AC-1 independence ----

        [Test]
        public void test_cooldowns_hp_start_leaves_mp_inactive_then_expires_independently()
        {
            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreMP));

            _cooldowns.Start(CharA, EffectType.RestoreMP, 45f);
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreMP));

            _clock.Now += 20.0;
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
        }

        [Test]
        public void test_cooldowns_mp_start_first_leaves_hp_inactive_then_expires_independently()
        {
            _cooldowns.Start(CharA, EffectType.RestoreMP, 20f);
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));

            _cooldowns.Start(CharA, EffectType.RestoreHP, 45f);
            _clock.Now += 20.0;

            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
        }

        // ---- AC-2 durations come from the item records ----

        [Test]
        public void test_cooldowns_item_record_durations_are_applied_for_every_potion()
        {
            var seen = new List<float>();
            foreach (ItemDefinition item in MvpItemRecordData.BuildAll())
            {
                ConsumableData data = item.ConsumableData;
                if (data == null) continue;

                var fresh = new ConsumableCooldowns(() => _clock.Now);
                fresh.Start(CharA, data.EffectType, data.CooldownSeconds);

                Assert.AreEqual((double)data.CooldownSeconds, fresh.Remaining(CharA, data.EffectType), 1e-9,
                    item.DisplayName);
                seen.Add(data.CooldownSeconds);
            }

            // 3 HP + 3 MP potions, each size carrying 20 / 30 / 45.
            CollectionAssert.AreEquivalent(new[] { 20f, 30f, 45f, 20f, 30f, 45f }, seen);
        }

        // ---- AC-3 expiry boundary ----

        [Test]
        public void test_cooldowns_expiry_boundary_is_exclusive_and_remaining_never_negative()
        {
            const float duration = 30f;
            double start = _clock.Now;
            _cooldowns.Start(CharA, EffectType.RestoreHP, duration);

            _clock.Now = start + duration - 0.001;
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreHP));

            _clock.Now = start + duration;
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP));

            _clock.Now = start + duration + 5.0;
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP));
        }

        [Test]
        public void test_cooldowns_zero_duration_is_immediately_inactive()
        {
            _cooldowns.Start(CharA, EffectType.RestoreMP, 0f);

            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreMP));
        }

        [Test]
        public void test_cooldowns_restart_overwrites_expiry()
        {
            _cooldowns.Start(CharA, EffectType.RestoreHP, 45f);
            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);

            Assert.AreEqual(20.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP), 1e-9);
        }

        // ---- AC-4 reset and session end ----

        [Test]
        public void test_cooldowns_reset_character_clears_both_and_leaves_others()
        {
            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);
            _cooldowns.Start(CharA, EffectType.RestoreMP, 30f);
            _cooldowns.Start(CharB, EffectType.RestoreHP, 20f);
            _cooldowns.Start(CharB, EffectType.RestoreMP, 30f);

            _cooldowns.ResetCharacter(CharA);

            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreMP));
            Assert.AreEqual(20.0, _cooldowns.Remaining(CharB, EffectType.RestoreHP), 1e-9);
            Assert.AreEqual(30.0, _cooldowns.Remaining(CharB, EffectType.RestoreMP), 1e-9);
        }

        [Test]
        public void test_cooldowns_reset_with_one_type_started_clears_both_and_restart_is_per_type()
        {
            _cooldowns.Start(CharA, EffectType.RestoreMP, 30f);

            _cooldowns.ResetCharacter(CharA);

            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreMP));

            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);

            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.AreEqual(20.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP), 1e-9);
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
        }

        [TestCase(0.0)]
        [TestCase(-10.0)]
        public void test_cooldowns_clock_at_or_below_zero_reset_and_unstarted_types_stay_inactive(double now)
        {
            _clock.Now = now;
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));

            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreMP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreMP));
            Assert.AreEqual(20.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP), 1e-9);

            _cooldowns.ResetCharacter(CharA);
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP));
        }

        [Test]
        public void test_cooldowns_reset_unknown_character_is_a_no_op()
        {
            Assert.DoesNotThrow(() => _cooldowns.ResetCharacter(CharA));
            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
        }

        [Test]
        public void test_cooldowns_session_end_drops_state_and_restart_works()
        {
            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);

            _cooldowns.NotifySessionEnded(CharA);

            Assert.IsFalse(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
            Assert.AreEqual(0.0, _cooldowns.Remaining(CharA, EffectType.RestoreMP));

            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
        }

        [Test]
        public void test_cooldowns_session_end_unknown_character_is_a_no_op()
        {
            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);

            Assert.DoesNotThrow(() => _cooldowns.NotifySessionEnded(CharB));
            Assert.IsTrue(_cooldowns.IsActive(CharA, EffectType.RestoreHP));
        }

        // ---- AC-5 shared paths (EC-7) ----

        // Smoke check only: the store takes no hotbar / bag parameter, so both paths necessarily share one state.
        // The behavioural evidence for AC-CUS-12 (a bag use rejected while the hotbar cooldown runs) is in the
        // Story 003 / 004 handler tests.
        [Test]
        public void test_cooldowns_smoke_one_store_serves_bag_and_hotbar_paths()
        {
            ConsumableCooldowns bagPath = _cooldowns;
            ConsumableCooldowns hotbarPath = _cooldowns;

            bagPath.Start(CharA, EffectType.RestoreHP, 20f);

            Assert.IsTrue(hotbarPath.IsActive(CharA, EffectType.RestoreHP));
        }

        // ---- AC-6 structural: no persistence dependency ----

        [Test]
        public void test_cooldowns_takes_only_a_clock_and_references_no_persistence_types()
        {
            ConstructorInfo[] ctors = typeof(ConsumableCooldowns).GetConstructors(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.AreEqual(1, ctors.Length);
            ParameterInfo[] parameters = ctors[0].GetParameters();
            Assert.AreEqual(1, parameters.Length);
            Assert.AreEqual(typeof(Func<double>), parameters[0].ParameterType);

            // Allow-list: the clock and the in-memory map are the only state. Any new field (a save gateway, a
            // repository) fails here and must be justified against Rule 5.13.
            FieldInfo[] fields = typeof(ConsumableCooldowns).GetFields(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            var fieldTypes = new List<Type>();
            foreach (FieldInfo field in fields)
            {
                fieldTypes.Add(field.FieldType.IsGenericType ? field.FieldType.GetGenericTypeDefinition() : field.FieldType);
            }

            CollectionAssert.AreEquivalent(new[] { typeof(Func<>), typeof(Dictionary<,>) }, fieldTypes);
        }

        // ---- Argument guards ----

        [Test]
        public void test_cooldowns_null_clock_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ConsumableCooldowns(null));
        }

        [Test]
        public void test_cooldowns_invalid_effect_type_throws_on_every_entry_point()
        {
            var bad = (EffectType)7;

            Assert.Throws<ArgumentOutOfRangeException>(() => _cooldowns.Start(CharA, bad, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => _cooldowns.IsActive(CharA, bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => _cooldowns.Remaining(CharA, bad));
        }

        [TestCase(float.NaN)]
        [TestCase(-1f)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void test_cooldowns_invalid_duration_throws_and_changes_nothing(float duration)
        {
            _cooldowns.Start(CharA, EffectType.RestoreHP, 30f);
            _clock.Now += 10.0;

            Assert.Throws<ArgumentOutOfRangeException>(() => _cooldowns.Start(CharA, EffectType.RestoreHP, duration));
            Assert.Throws<ArgumentOutOfRangeException>(() => _cooldowns.Start(CharB, EffectType.RestoreHP, duration));

            Assert.AreEqual(20.0, _cooldowns.Remaining(CharA, EffectType.RestoreHP), 1e-9);
            Assert.IsFalse(_cooldowns.IsActive(CharB, EffectType.RestoreHP));
        }

        // ---- Zero allocation ----

        [Test]
        public void test_cooldowns_calls_allocate_zero_bytes_after_warm_up()
        {
            // Warm up every path (both types, reset, session end) for both characters before measuring.
            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);
            _cooldowns.Start(CharA, EffectType.RestoreMP, 30f);
            _cooldowns.IsActive(CharA, EffectType.RestoreHP);
            _cooldowns.IsActive(CharA, EffectType.RestoreMP);
            _cooldowns.Remaining(CharA, EffectType.RestoreHP);
            _cooldowns.Remaining(CharA, EffectType.RestoreMP);
            _cooldowns.ResetCharacter(CharA);
            _cooldowns.Start(CharB, EffectType.RestoreHP, 20f);
            _cooldowns.NotifySessionEnded(CharB);
            _cooldowns.Start(CharB, EffectType.RestoreHP, 20f);

            bool active = false;
            double remaining = 0.0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            _cooldowns.Start(CharA, EffectType.RestoreHP, 20f);
            _cooldowns.Start(CharA, EffectType.RestoreMP, 30f);
            active = _cooldowns.IsActive(CharA, EffectType.RestoreHP);
            remaining = _cooldowns.Remaining(CharA, EffectType.RestoreMP);
            _cooldowns.ResetCharacter(CharA);
            _cooldowns.NotifySessionEnded(CharB);
            long after = GC.GetAllocatedBytesForCurrentThread();

            // By design, a Start after NotifySessionEnded allocates one new state object for that character;
            // it is outside the measured window.
            Assert.AreEqual(0L, after - before);
            Assert.IsTrue(active);
            Assert.AreEqual(30.0, remaining, 1e-9);
        }
    }
}
