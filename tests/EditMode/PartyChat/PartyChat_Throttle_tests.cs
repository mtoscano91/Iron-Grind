using System;
using IronGrind.Currency;
using IronGrind.ServerLogic.PartyChat;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.PartyChat
{
    /// <summary>
    /// Party Chat Story 003: per-character sliding-window throttle (TR-pc-003; CR-PC-4, EC-PC-5, AC-PC-8, AC-PC-12).
    /// </summary>
    [TestFixture]
    internal sealed class PartyChat_Throttle_Tests
    {
        private static readonly CharacterID CharA = new CharacterID(1u);
        private static readonly CharacterID CharB = new CharacterID(2u);

        private double _now;
        private PartyChatThrottle _throttle;

        [SetUp]
        public void SetUp()
        {
            _now = 0.0;
            _throttle = new PartyChatThrottle(
                () => _now,
                PartyChatThrottle.PARTY_CHAT_RATE_MAX_DEFAULT,
                PartyChatThrottle.PARTY_CHAT_RATE_WINDOW_SECONDS_DEFAULT);
        }

        private void RecordAt(CharacterID id, double t)
        {
            _now = t;
            _throttle.RecordRelay(id);
        }

        private bool ThrottledAt(CharacterID id, double t)
        {
            _now = t;
            return _throttle.IsThrottled(id);
        }

        // ---- AC-1 / AC-3 window boundaries ----

        [Test]
        public void IsThrottled_FiveRecordsInWindow_ThrottledUntilOldestIsExactlyWindowOld()
        {
            for (int i = 0; i < 5; i++)
            {
                RecordAt(CharA, i);
            }

            Assert.IsTrue(ThrottledAt(CharA, 9.999));
            Assert.IsFalse(ThrottledAt(CharA, 10.0));
        }

        [Test]
        public void IsThrottled_RecordAfterWindowSlides_ThrottledUntilNextOldestExpires()
        {
            for (int i = 0; i < 5; i++)
            {
                RecordAt(CharA, i);
            }

            RecordAt(CharA, 10.0);

            Assert.IsTrue(ThrottledAt(CharA, 10.999));
            Assert.IsFalse(ThrottledAt(CharA, 11.0));
        }

        [Test]
        public void IsThrottled_FewerThanRateMaxRecords_NotThrottled()
        {
            for (int i = 0; i < 4; i++)
            {
                RecordAt(CharA, 0.0);
            }

            Assert.IsFalse(ThrottledAt(CharA, 0.0));
            Assert.IsFalse(ThrottledAt(CharA, 5.0));
        }

        [Test]
        public void IsThrottled_SustainedRateOverSeveralWraps_NeverThrottledThenOldestSlotDecides()
        {
            // One relay every 2 s: at most 5 inside any 10 s, so never throttled; 12 records wrap the buffer twice.
            for (int i = 0; i < 12; i++)
            {
                Assert.IsFalse(ThrottledAt(CharA, 2.0 * i), "t = " + (2 * i));
                _throttle.RecordRelay(CharA);
            }

            // Buffer now holds 14, 16, 18, 20, 22; the oldest (14) decides.
            Assert.IsTrue(ThrottledAt(CharA, 23.0));
            Assert.IsFalse(ThrottledAt(CharA, 24.0));
        }

        [Test]
        public void IsThrottled_RateMaxTwoAfterWrap_OldestRemainingDecides()
        {
            var throttle = new PartyChatThrottle(() => _now, 2, 5.0);
            foreach (double t in new[] { 0.0, 1.0, 2.0 })
            {
                _now = t;
                throttle.RecordRelay(CharA);
            }

            // Buffer holds 1, 2.
            _now = 5.9;
            Assert.IsTrue(throttle.IsThrottled(CharA));
            _now = 6.0;
            Assert.IsFalse(throttle.IsThrottled(CharA));
        }

        [Test]
        public void RecordRelay_WhileThrottled_EvictsOldestAndShiftsExpiry()
        {
            // Misuse contract: RecordRelay does not enforce the limit. The relay must check first (Story 004).
            for (int i = 0; i < 5; i++)
            {
                RecordAt(CharA, i);
            }

            Assert.IsTrue(ThrottledAt(CharA, 5.0));
            _throttle.RecordRelay(CharA);

            // Buffer holds 1, 2, 3, 4, 5.
            Assert.IsTrue(ThrottledAt(CharA, 10.0));
            Assert.IsFalse(ThrottledAt(CharA, 11.0));
        }

        // ---- AC-2 only relays consume a slot ----

        [Test]
        public void IsThrottled_ManyChecksWithoutRecord_NeverThrottledAndNothingTracked()
        {
            for (int i = 0; i < 10; i++)
            {
                Assert.IsFalse(_throttle.IsThrottled(CharA));
            }

            Assert.AreEqual(0, _throttle.TrackedCharacterCount);
        }

        [Test]
        public void IsThrottled_FourRecordsThenManyChecks_StillNotThrottled()
        {
            for (int i = 0; i < 4; i++)
            {
                RecordAt(CharA, i);
            }

            for (int i = 0; i < 20; i++)
            {
                Assert.IsFalse(ThrottledAt(CharA, 4.0));
            }
        }

        // ---- AC-4 burst ----

        [Test]
        public void IsThrottled_BurstAtSameTime_ThrottledInsideWindowFreeAfter()
        {
            for (int i = 0; i < 5; i++)
            {
                RecordAt(CharA, 9.9);
            }

            Assert.IsTrue(ThrottledAt(CharA, 10.1));
            Assert.IsFalse(ThrottledAt(CharA, 20.0));
        }

        // ---- AC-5 same-tick arrival order ----

        [Test]
        public void IsThrottled_SameTickFifthAndSixth_FifthAllowedSixthThrottled()
        {
            for (int i = 0; i < 4; i++)
            {
                RecordAt(CharA, 3.0);
            }

            Assert.IsFalse(ThrottledAt(CharA, 3.0));
            _throttle.RecordRelay(CharA);

            Assert.IsTrue(ThrottledAt(CharA, 3.0));
        }

        // ---- AC-6 no reset ----

        [Test]
        public void IsThrottled_ThreeRecordsThenTwoMore_SixthIsThrottled()
        {
            for (int i = 0; i < 3; i++)
            {
                RecordAt(CharA, 1.0);
            }

            for (int i = 0; i < 2; i++)
            {
                Assert.IsFalse(ThrottledAt(CharA, 2.0));
                _throttle.RecordRelay(CharA);
            }

            Assert.IsTrue(ThrottledAt(CharA, 2.0));
        }

        // ---- AC-7 per-character state and release ----

        [Test]
        public void Release_OneCharacter_ClearsOnlyThatCharacter()
        {
            for (int i = 0; i < 5; i++)
            {
                RecordAt(CharA, 0.0);
            }

            RecordAt(CharB, 0.0);
            Assert.AreEqual(2, _throttle.TrackedCharacterCount);
            Assert.IsTrue(ThrottledAt(CharA, 1.0));
            Assert.IsFalse(ThrottledAt(CharB, 1.0));

            _throttle.Release(CharA);

            Assert.IsFalse(ThrottledAt(CharA, 1.0));
            Assert.AreEqual(1, _throttle.TrackedCharacterCount);
            for (int i = 0; i < 4; i++)
            {
                RecordAt(CharB, 1.0);
            }

            Assert.IsTrue(ThrottledAt(CharB, 1.0));

            _throttle.Release(CharB);
            Assert.AreEqual(0, _throttle.TrackedCharacterCount);
        }

        [Test]
        public void Release_UnknownCharacter_IsNoOp()
        {
            RecordAt(CharA, 0.0);

            _throttle.Release(CharB);

            Assert.AreEqual(1, _throttle.TrackedCharacterCount);
        }

        [Test]
        public void RecordRelay_AfterRelease_StartsFreshBuffer()
        {
            for (int i = 0; i < 5; i++)
            {
                RecordAt(CharA, 0.0);
            }

            _throttle.Release(CharA);
            RecordAt(CharA, 1.0);

            Assert.AreEqual(1, _throttle.TrackedCharacterCount);
            Assert.IsFalse(ThrottledAt(CharA, 1.0));
        }

        // ---- Config ----

        [Test]
        public void Constructor_NullClock_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new PartyChatThrottle(null, 5, 10.0));
        }

        [TestCase(1)]
        [TestCase(11)]
        public void Constructor_RateMaxOutOfRange_Throws(int rateMax)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new PartyChatThrottle(() => 0.0, rateMax, 10.0));
        }

        [TestCase(4.9)]
        [TestCase(31.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        [TestCase(double.NegativeInfinity)]
        public void Constructor_WindowOutOfRange_Throws(double window)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new PartyChatThrottle(() => 0.0, 5, window));
        }

        [TestCase(2, 5.0)]
        [TestCase(10, 30.0)]
        public void Constructor_BoundaryValues_Accepted(int rateMax, double window)
        {
            var throttle = new PartyChatThrottle(() => 0.0, rateMax, window);

            Assert.AreEqual(rateMax, throttle.RateMax);
            Assert.AreEqual(window, throttle.WindowSeconds);
        }

        [Test]
        public void IsThrottled_NonDefaultConfig_FollowsFormula()
        {
            var throttle = new PartyChatThrottle(() => _now, 2, 5.0);
            _now = 0.0;
            throttle.RecordRelay(CharA);
            throttle.RecordRelay(CharA);

            _now = 4.9;
            Assert.IsTrue(throttle.IsThrottled(CharA));
            _now = 5.0;
            Assert.IsFalse(throttle.IsThrottled(CharA));
        }
    }
}
