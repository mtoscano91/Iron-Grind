#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IronGrind.Currency;
using IronGrind.Networking;
using IronGrind.NpcInteraction;
using IronGrind.ServerLogic.NpcShop;
using IronGrind.Tests.EditMode.Integration.EnhancementSystem;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace IronGrind.Tests.EditMode.NpcShop
{
    /// <summary>
    /// NPC Shop Story 004: <see cref="ShopRequestCache"/>, the repeat-request cache and rate limit for Buy/Sell
    /// (ADR-001 Decisions 1 and 5, Amendment A1; TR-shop-005). A counting fake handler drives the cache the way
    /// the Story 005/006 handlers will: run on <c>New</c>, send the cached reply on <c>Hit</c>, nothing on
    /// <c>InFlight</c>, <c>RejectedRateLimited</c> on <c>RateLimited</c>. Also the Story 002 follow-up:
    /// <see cref="NpcInteractionSessionTracker.SessionOpened"/> subscriber re-entrancy.
    /// </summary>
    [TestFixture]
    internal sealed class NpcShop_RequestCache_Tests
    {
        private const ushort BUY = BuyRequest.MessageTypeId;
        private const ushort SELL = SellRequest.MessageTypeId;
        private const double WINDOW = ShopRequestCache.DEDUP_WINDOW_SECONDS;
        private const double START = 1000.0;

        private static readonly CharacterID Player = new CharacterID(1001u);
        private static readonly CharacterID Other = new CharacterID(1002u);
        private static readonly Regex EvictionWarning = new Regex("ShopRequestCacheEvictedLiveEntry");
        private static readonly Regex AllInFlightWarning = new Regex("ShopRequestCacheAllInFlight");

        private ManualClock _clock;
        private ShopRequestCache _cache;
        private int _handlerCalls;
        private List<(ushort Type, byte[] Body)> _replies;

        [SetUp]
        public void SetUp()
        {
            _clock = new ManualClock { Now = START };
            _cache = new ShopRequestCache(() => _clock.Now);
            _handlerCalls = 0;
            _replies = new List<(ushort, byte[])>();
        }

        // Unity does not fail a test on an unexpected warning by itself; every test here must log only what it expects.
        [TearDown]
        public void TearDown()
        {
            LogAssert.NoUnexpectedReceived();
        }

        // ---- helpers ----

        private static byte[] Body(byte fill, int length)
        {
            var body = new byte[length];
            for (int i = 0; i < length; i++) body[i] = (byte)(fill + i);
            return body;
        }

        // The Story 005/006 handler shape: the result is computed only on New.
        private ShopRequestBeginResult Process(CharacterID charId, ushort type, uint requestId, ushort resultType, byte[] resultBody)
        {
            ShopRequestBeginResult result = _cache.TryBegin(charId, type, requestId, out ShopRequestTicket ticket, out ShopCachedReply reply);
            switch (result)
            {
                case ShopRequestBeginResult.New:
                    _handlerCalls++;
                    _cache.Complete(ticket, resultType, resultBody);
                    _replies.Add((resultType, resultBody));
                    break;
                case ShopRequestBeginResult.Hit:
                    _replies.Add((reply.MessageType, reply.Body.ToArray()));
                    break;
                case ShopRequestBeginResult.RateLimited:
                    var rejection = new byte[RejectedRateLimited.BodySize];
                    new RejectedRateLimited(requestId).Write(rejection);
                    _replies.Add((RejectedRateLimited.MessageTypeId, rejection));
                    break;
            }

            return result;
        }

        private ShopRequestBeginResult Begin(CharacterID charId, ushort type, uint requestId, out ShopRequestTicket ticket)
        {
            return _cache.TryBegin(charId, type, requestId, out ticket, out _);
        }

        private ShopRequestBeginResult Begin(CharacterID charId, ushort type, uint requestId)
        {
            return _cache.TryBegin(charId, type, requestId, out _, out _);
        }

        private byte[] HitBody(CharacterID charId, ushort type, uint requestId, out ushort replyType)
        {
            ShopRequestBeginResult result = _cache.TryBegin(charId, type, requestId, out _, out ShopCachedReply reply);
            Assert.That(result, Is.EqualTo(ShopRequestBeginResult.Hit));
            replyType = reply.MessageType;
            return reply.Body.ToArray();
        }

        // Completes one new key; time is set by the caller.
        private void BeginAndComplete(CharacterID charId, ushort type, uint requestId)
        {
            Assert.That(Begin(charId, type, requestId, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New),
                $"key ({type:X4}, {requestId}) should be new");
            _cache.Complete(ticket, BuyResult.MessageTypeId, Body((byte)requestId, 4));
        }

        // Fills the character's 32 slots with completed entries, 0.2 s apart (under the rate limit).
        private void FillCompleted(CharacterID charId, uint firstId)
        {
            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
            {
                _clock.Advance(0.2);
                BeginAndComplete(charId, BUY, firstId + i);
            }
        }

        // ---- constructor ----

        [Test]
        public void test_request_cache_null_clock_throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ShopRequestCache(null));
        }

        // ---- AC-1: hit ----

        [Test]
        public void test_request_cache_repeat_of_completed_request_returns_same_reply_without_rerun()
        {
            byte[] result = Body(0x10, BuyResult.BodySize);

            Assert.That(Process(Player, BUY, 1u, BuyResult.MessageTypeId, result), Is.EqualTo(ShopRequestBeginResult.New));
            _clock.Advance(5.0);
            Assert.That(Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(0x99, 3)), Is.EqualTo(ShopRequestBeginResult.Hit));
            Assert.That(Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(0x99, 3)), Is.EqualTo(ShopRequestBeginResult.Hit));

            Assert.That(_handlerCalls, Is.EqualTo(1));
            Assert.That(_replies.Count, Is.EqualTo(3));
            foreach ((ushort type, byte[] body) in _replies)
            {
                Assert.That(type, Is.EqualTo(BuyResult.MessageTypeId));
                Assert.That(body, Is.EqualTo(result));
            }
        }

        [Test]
        public void test_request_cache_hit_returns_empty_body_when_completed_with_empty_body()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
            _cache.Complete(ticket, BuyResult.MessageTypeId, ReadOnlySpan<byte>.Empty);

            byte[] body = HitBody(Player, BUY, 1u, out ushort type);

            Assert.That(type, Is.EqualTo(BuyResult.MessageTypeId));
            Assert.That(body.Length, Is.EqualTo(0));
        }

        [Test]
        public void test_request_cache_rate_limited_returns_default_ticket_and_reply()
        {
            for (uint i = 0; i < ShopRequestCache.RATE_LIMIT_MAX_REQUESTS; i++)
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));

            Assert.That(_cache.TryBegin(Player, BUY, 100u, out ShopRequestTicket ticket, out ShopCachedReply reply),
                Is.EqualTo(ShopRequestBeginResult.RateLimited));
            Assert.That(ticket.Generation, Is.EqualTo(0u));
            Assert.That(reply.Body.Length, Is.EqualTo(0));
        }

        [Test]
        public void test_request_cache_new_and_in_flight_return_expected_ticket_and_default_reply()
        {
            Assert.That(_cache.TryBegin(Player, BUY, 1u, out ShopRequestTicket ticket, out ShopCachedReply reply),
                Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(ticket.Generation, Is.Not.EqualTo(0u));
            Assert.That(ticket.CharacterId, Is.EqualTo(Player));
            Assert.That(ticket.MessageType, Is.EqualTo(BUY));
            Assert.That(ticket.RequestId, Is.EqualTo(1u));
            Assert.That(reply.Body.Length, Is.EqualTo(0));

            Assert.That(_cache.TryBegin(Player, BUY, 1u, out ShopRequestTicket repeatTicket, out ShopCachedReply repeatReply),
                Is.EqualTo(ShopRequestBeginResult.InFlight));
            Assert.That(repeatTicket.Generation, Is.EqualTo(0u));
            Assert.That(repeatReply.Body.Length, Is.EqualTo(0));
        }

        // ---- AC-2: key parts ----

        [Test]
        public void test_request_cache_buy_and_sell_with_same_request_id_are_distinct()
        {
            Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, BuyResult.BodySize));
            Process(Player, SELL, 1u, SellResult.MessageTypeId, Body(2, SellResult.BodySize));

            Assert.That(_handlerCalls, Is.EqualTo(2));
            Assert.That(HitBody(Player, BUY, 1u, out ushort buyType), Is.EqualTo(Body(1, BuyResult.BodySize)));
            Assert.That(buyType, Is.EqualTo(BuyResult.MessageTypeId));
            Assert.That(HitBody(Player, SELL, 1u, out ushort sellType), Is.EqualTo(Body(2, SellResult.BodySize)));
            Assert.That(sellType, Is.EqualTo(SellResult.MessageTypeId));
        }

        [Test]
        public void test_request_cache_two_characters_with_same_key_are_distinct()
        {
            Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, 4));
            Process(Other, BUY, 1u, BuyResult.MessageTypeId, Body(2, 4));

            Assert.That(_handlerCalls, Is.EqualTo(2));
            Assert.That(HitBody(Player, BUY, 1u, out _), Is.EqualTo(Body(1, 4)));
            Assert.That(HitBody(Other, BUY, 1u, out _), Is.EqualTo(Body(2, 4)));
        }

        [Test]
        public void test_request_cache_different_request_ids_are_distinct()
        {
            Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, 4));
            Process(Player, BUY, 2u, BuyResult.MessageTypeId, Body(2, 4));

            Assert.That(_handlerCalls, Is.EqualTo(2));
        }

        [Test]
        public void test_request_cache_any_message_type_value_is_keyed_as_given()
        {
            // A1: the cache uses the envelope value it is given, with no fixed list of ids.
            const ushort ARBITRARY = 0x1234;
            Process(Player, ARBITRARY, 1u, 0x4321, Body(7, 2));

            Assert.That(Begin(Player, ARBITRARY, 1u), Is.EqualTo(ShopRequestBeginResult.Hit));
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        // ---- AC-3: in flight ----

        [Test]
        public void test_request_cache_repeat_of_in_flight_request_gets_no_reply_until_completion()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
            _handlerCalls++;

            Assert.That(Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(9, 4)), Is.EqualTo(ShopRequestBeginResult.InFlight));
            Assert.That(Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(9, 4)), Is.EqualTo(ShopRequestBeginResult.InFlight));
            Assert.That(_handlerCalls, Is.EqualTo(1));
            Assert.That(_replies, Is.Empty);

            _cache.Complete(ticket, BuyResult.MessageTypeId, Body(3, 4));

            Assert.That(HitBody(Player, BUY, 1u, out _), Is.EqualTo(Body(3, 4)));
            Assert.That(_handlerCalls, Is.EqualTo(1));
        }

        // ---- AC-4: window and reset ----

        [Test]
        public void test_request_cache_entry_hits_just_before_window_and_reruns_at_window()
        {
            Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, 4));

            _clock.Now = START + 299.9;
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.Hit));

            _clock.Now = START + WINDOW;
            Assert.That(Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(2, 4)), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(_handlerCalls, Is.EqualTo(2));
            Assert.That(HitBody(Player, BUY, 1u, out _), Is.EqualTo(Body(2, 4)));
        }

        [Test]
        public void test_request_cache_window_starts_at_first_begin_not_completion()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
            _clock.Advance(100.0);
            _cache.Complete(ticket, BuyResult.MessageTypeId, Body(1, 4));

            _clock.Now = START + WINDOW;

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_in_flight_entry_expires_at_window()
        {
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));

            _clock.Now = START + 299.9;
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.InFlight));
            _clock.Now = START + WINDOW;
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_clear_character_reruns_at_once_and_leaves_other_characters()
        {
            Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, 4));
            Process(Player, SELL, 1u, SellResult.MessageTypeId, Body(2, 4));
            Process(Other, BUY, 1u, BuyResult.MessageTypeId, Body(3, 4));

            _cache.ClearCharacter(Player);

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(Begin(Player, SELL, 1u), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(HitBody(Other, BUY, 1u, out _), Is.EqualTo(Body(3, 4)));
        }

        [Test]
        public void test_request_cache_clear_character_drops_in_flight_entries()
        {
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));

            _cache.ClearCharacter(Player);

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_clear_unknown_character_does_nothing()
        {
            Assert.DoesNotThrow(() => _cache.ClearCharacter(Other));
            Assert.DoesNotThrow(() => _cache.NotifySessionEnded(Other));
        }

        [Test]
        public void test_request_cache_rejection_result_is_cached_like_success()
        {
            var rejection = new byte[RejectedInsufficientFunds.BodySize];
            new RejectedInsufficientFunds(1u).Write(rejection);

            Process(Player, BUY, 1u, RejectedInsufficientFunds.MessageTypeId, rejection);
            Assert.That(Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, 4)), Is.EqualTo(ShopRequestBeginResult.Hit));

            Assert.That(_handlerCalls, Is.EqualTo(1));
            Assert.That(_replies[1].Type, Is.EqualTo(RejectedInsufficientFunds.MessageTypeId));
            Assert.That(_replies[1].Body, Is.EqualTo(rejection));
        }

        [Test]
        public void test_request_cache_session_opened_hook_clears_character_entries()
        {
            var tracker = new NpcInteractionSessionTracker(new StubTownHubQuery(), () => _clock.Now, WINDOW);
            tracker.SessionOpened += _cache.ClearCharacter;
            Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, 4));
            Process(Other, BUY, 1u, BuyResult.MessageTypeId, Body(2, 4));

            tracker.Open(Player, 9u);

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(Begin(Other, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.Hit));
        }

        // ---- AC-5: rate limit ----

        [Test]
        public void test_request_cache_eleventh_new_request_within_one_second_is_rate_limited()
        {
            for (uint i = 0; i < 10; i++)
            {
                _clock.Now = START + i * 0.1;
                Assert.That(Process(Player, BUY, i, BuyResult.MessageTypeId, Body(1, 4)), Is.EqualTo(ShopRequestBeginResult.New));
            }

            _clock.Now = START + 0.95;
            Assert.That(Process(Player, BUY, 10u, BuyResult.MessageTypeId, Body(1, 4)), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            Assert.That(_handlerCalls, Is.EqualTo(10));
            var expected = new byte[RejectedRateLimited.BodySize];
            new RejectedRateLimited(10u).Write(expected);
            Assert.That(_replies[10].Type, Is.EqualTo(RejectedRateLimited.MessageTypeId));
            Assert.That(_replies[10].Body, Is.EqualTo(expected));
        }

        [Test]
        public void test_request_cache_rate_limited_request_is_not_stored_or_counted()
        {
            for (uint i = 0; i < 10; i++)
            {
                _clock.Now = START + i * 0.1;
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            }

            // Rejected at +0.95, twice (not stored as in flight or cached).
            _clock.Now = START + 0.95;
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.RateLimited));
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            // The window holds only the 10 accepted times (0.0 .. 0.9). Had the rejections at 0.95 been recorded,
            // the oldest at +1.15 would be 0.2 (or 0.95), and the second request below would be limited.
            _clock.Now = START + 1.15;
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.New), "oldest 0.0 has left the window");
            Assert.That(Begin(Player, BUY, 11u), Is.EqualTo(ShopRequestBeginResult.New), "oldest 0.1 has left the window");
            Assert.That(Begin(Player, BUY, 12u), Is.EqualTo(ShopRequestBeginResult.RateLimited), "oldest is 0.2");
        }

        [Test]
        public void test_request_cache_abandoned_request_still_counts_toward_rate_limit()
        {
            for (uint i = 0; i < 10; i++)
            {
                Assert.That(Begin(Player, BUY, i, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
                if (i == 0) _cache.Abandon(ticket);
            }

            Assert.That(Begin(Player, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.RateLimited));
        }

        [Test]
        public void test_request_cache_rate_ring_wraps_repeatedly()
        {
            // 30 requests at 0.25 s spacing (exact in binary): the ring head goes round three times, each passes.
            // Entries are cleared every 10 (rate history is kept) so the 32-entry cap is never reached.
            for (uint i = 0; i < 30; i++)
            {
                if (i % 10 == 0) _cache.ClearCharacter(Player);
                _clock.Now = START + i * 0.25;
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New), $"request {i}");
            }

            // At +7.25 the last second holds 6.5, 6.75, 7.0 and 7.25: a burst of 6 more fills it.
            for (uint i = 30; i < 36; i++)
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New), $"burst request {i}");
            Assert.That(Begin(Player, BUY, 36u), Is.EqualTo(ShopRequestBeginResult.RateLimited), "11th in the last second");

            _clock.Now = START + 7.5;
            Assert.That(Begin(Player, BUY, 36u), Is.EqualTo(ShopRequestBeginResult.New), "oldest 6.5 has left the window");
        }

        [Test]
        public void test_request_cache_clock_step_back_does_not_lock_out_rate_limit()
        {
            for (uint i = 0; i < 10; i++) Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            _clock.Now = START - 10.0;

            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.New), "oldest time is in the future");
        }

        [Test]
        public void test_request_cache_clock_step_back_keeps_entries()
        {
            Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, 4));
            Assert.That(Begin(Player, BUY, 2u), Is.EqualTo(ShopRequestBeginResult.New));

            _clock.Now = START - 1000.0;

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.Hit));
            Assert.That(Begin(Player, BUY, 2u), Is.EqualTo(ShopRequestBeginResult.InFlight));
        }

        [Test]
        public void test_request_cache_buy_and_sell_share_one_window()
        {
            for (uint i = 0; i < 5; i++)
            {
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
                Assert.That(Begin(Player, SELL, i), Is.EqualTo(ShopRequestBeginResult.New));
            }

            Assert.That(Begin(Player, SELL, 5u), Is.EqualTo(ShopRequestBeginResult.RateLimited));
            Assert.That(Begin(Player, BUY, 5u), Is.EqualTo(ShopRequestBeginResult.RateLimited));
        }

        [Test]
        public void test_request_cache_repeats_neither_count_nor_get_rate_limited()
        {
            Process(Player, BUY, 0u, BuyResult.MessageTypeId, Body(1, 4));
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
            for (int i = 0; i < 20; i++)
            {
                Assert.That(Begin(Player, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.Hit));
                Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.InFlight));
            }

            for (uint i = 2; i < 10; i++) Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            // At the limit, repeats are still answered.
            Assert.That(Begin(Player, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.Hit));
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.InFlight));
        }

        [Test]
        public void test_request_cache_rate_limit_is_per_character()
        {
            for (uint i = 0; i < 10; i++) Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            for (uint i = 0; i < 10; i++) Assert.That(Begin(Other, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(Begin(Other, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.RateLimited));
        }

        [Test]
        public void test_request_cache_window_slides_per_request()
        {
            for (uint i = 0; i < 10; i++)
            {
                _clock.Now = START + i * 0.1;
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            }

            _clock.Now = START + 0.999;
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.RateLimited));
            _clock.Now = START + 1.0;
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(Begin(Player, BUY, 11u), Is.EqualTo(ShopRequestBeginResult.RateLimited), "second oldest is at +0.1");
            _clock.Now = START + 1.15;
            Assert.That(Begin(Player, BUY, 11u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_clear_character_keeps_rate_history()
        {
            for (uint i = 0; i < 10; i++) Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));

            _cache.ClearCharacter(Player);

            Assert.That(Begin(Player, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.RateLimited));
        }

        // ---- AC-6: tickets and failure ----

        [Test]
        public void test_request_cache_abandon_lets_the_key_run_again()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));

            _cache.Abandon(ticket);

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_old_ticket_after_clear_does_not_complete_new_entry()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket oldTicket), Is.EqualTo(ShopRequestBeginResult.New));
            _cache.ClearCharacter(Player);
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket newTicket), Is.EqualTo(ShopRequestBeginResult.New));

            _cache.Complete(oldTicket, BuyResult.MessageTypeId, Body(0xA0, 4));
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.InFlight));

            _cache.Complete(newTicket, BuyResult.MessageTypeId, Body(0xB0, 4));
            Assert.That(HitBody(Player, BUY, 1u, out _), Is.EqualTo(Body(0xB0, 4)));
        }

        [Test]
        public void test_request_cache_old_ticket_abandon_leaves_new_entry()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket oldTicket), Is.EqualTo(ShopRequestBeginResult.New));
            _cache.ClearCharacter(Player);
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));

            _cache.Abandon(oldTicket);

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.InFlight));
        }

        [Test]
        public void test_request_cache_ticket_after_session_end_is_ignored()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
            _cache.NotifySessionEnded(Player);

            _cache.Complete(ticket, BuyResult.MessageTypeId, Body(1, 4));

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_expired_ticket_is_ignored()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
            _clock.Now = START + WINDOW;

            _cache.Complete(ticket, BuyResult.MessageTypeId, Body(1, 4));

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_completed_ticket_cannot_complete_or_abandon_again()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
            _cache.Complete(ticket, BuyResult.MessageTypeId, Body(1, 4));

            _cache.Complete(ticket, BuyResult.MessageTypeId, Body(2, 4));
            _cache.Abandon(ticket);

            Assert.That(HitBody(Player, BUY, 1u, out _), Is.EqualTo(Body(1, 4)));
        }

        [Test]
        public void test_request_cache_default_ticket_is_ignored()
        {
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));

            _cache.Complete(default, BuyResult.MessageTypeId, Body(1, 4));
            _cache.Abandon(default);

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.InFlight));
        }

        [Test]
        public void test_request_cache_complete_with_body_over_32_bytes_throws()
        {
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));

            Assert.Throws<ArgumentException>(() =>
                _cache.Complete(ticket, BuyResult.MessageTypeId, new byte[ShopRequestCache.MAX_CACHED_BODY_BYTES + 1]));
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.InFlight), "entry unchanged");

            _cache.Complete(ticket, BuyResult.MessageTypeId, Body(1, ShopRequestCache.MAX_CACHED_BODY_BYTES));
            Assert.That(HitBody(Player, BUY, 1u, out _), Is.EqualTo(Body(1, ShopRequestCache.MAX_CACHED_BODY_BYTES)));
        }

        [Test]
        public void test_request_cache_full_slots_each_return_own_32_byte_body()
        {
            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
            {
                _clock.Advance(0.2);
                Assert.That(Begin(Player, BUY, i, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
                _cache.Complete(ticket, BuyResult.MessageTypeId, Body((byte)(i * 7), ShopRequestCache.MAX_CACHED_BODY_BYTES));
            }

            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
                Assert.That(HitBody(Player, BUY, i, out _), Is.EqualTo(Body((byte)(i * 7), ShopRequestCache.MAX_CACHED_BODY_BYTES)), $"slot {i}");
        }

        [Test]
        public void test_request_cache_reused_slot_with_shorter_body_returns_no_stale_bytes()
        {
            // Slot buffers are reused: a shorter body after an eviction or clear must not carry old bytes.
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket first), Is.EqualTo(ShopRequestBeginResult.New));
            _cache.Complete(first, BuyResult.MessageTypeId, Body(0x50, 20));
            _cache.ClearCharacter(Player);
            Assert.That(Begin(Player, BUY, 1u, out ShopRequestTicket second), Is.EqualTo(ShopRequestBeginResult.New));
            _cache.Complete(second, BuyResult.MessageTypeId, Body(0x60, 3));

            Assert.That(HitBody(Player, BUY, 1u, out _), Is.EqualTo(Body(0x60, 3)));
        }

        // ---- AC-7: bound ----

        [Test]
        public void test_request_cache_33rd_entry_evicts_oldest_completed_with_one_warning_only()
        {
            FillCompleted(Player, 0u);
            LogAssert.Expect(LogType.Warning, EvictionWarning);

            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 32u);   // evicts id 0, warns
            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 33u);   // evicts id 1, no second warning (TearDown checks)

            _clock.Advance(0.2);
            Assert.That(Begin(Player, BUY, 2u), Is.EqualTo(ShopRequestBeginResult.Hit));
            Assert.That(Begin(Player, BUY, 31u), Is.EqualTo(ShopRequestBeginResult.Hit));
            Assert.That(Begin(Player, BUY, 32u), Is.EqualTo(ShopRequestBeginResult.Hit));
            Assert.That(Begin(Player, BUY, 33u), Is.EqualTo(ShopRequestBeginResult.Hit));
            Assert.That(Begin(Player, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.New), "id 0 was evicted (evicts id 2, silently)");
        }

        [Test]
        public void test_request_cache_evicted_second_oldest_runs_again()
        {
            FillCompleted(Player, 0u);
            LogAssert.Expect(LogType.Warning, EvictionWarning);
            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 32u);
            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 33u);

            _clock.Advance(0.2);
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_clear_character_rearms_eviction_warning()
        {
            FillCompleted(Player, 0u);
            LogAssert.Expect(LogType.Warning, EvictionWarning);
            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 32u);

            _cache.ClearCharacter(Player);
            FillCompleted(Player, 100u);
            LogAssert.Expect(LogType.Warning, EvictionWarning);
            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 200u);
        }

        [Test]
        public void test_request_cache_eviction_picks_oldest_start_time_not_completion_order()
        {
            // Slots fill in start order; ids 0..4 complete last (in reverse), ids 5..31 first.
            var tickets = new ShopRequestTicket[ShopRequestCache.MAX_ENTRIES_PER_CHARACTER];
            for (uint i = 0; i < tickets.Length; i++)
            {
                _clock.Advance(0.2);
                Assert.That(Begin(Player, BUY, i, out tickets[i]), Is.EqualTo(ShopRequestBeginResult.New));
            }

            for (int i = 5; i < tickets.Length; i++) _cache.Complete(tickets[i], BuyResult.MessageTypeId, Body((byte)i, 4));
            for (int i = 4; i >= 0; i--) _cache.Complete(tickets[i], BuyResult.MessageTypeId, Body((byte)i, 4));

            LogAssert.Expect(LogType.Warning, EvictionWarning);
            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 500u);

            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.Hit), "completed late but started second");
            Assert.That(Begin(Player, BUY, 5u), Is.EqualTo(ShopRequestBeginResult.Hit), "completed first");
            _clock.Advance(0.2);
            Assert.That(Begin(Player, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.New), "oldest start was evicted");
        }

        [Test]
        public void test_request_cache_eviction_skips_older_in_flight_for_newer_completed()
        {
            // Oldest start (id 0) stays in flight; id 1 completes; the rest stay in flight.
            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
            {
                _clock.Advance(0.2);
                Assert.That(Begin(Player, BUY, i, out ShopRequestTicket ticket), Is.EqualTo(ShopRequestBeginResult.New));
                if (i == 1) _cache.Complete(ticket, BuyResult.MessageTypeId, Body(1, 4));
            }

            LogAssert.Expect(LogType.Warning, EvictionWarning);
            _clock.Advance(0.2);
            Assert.That(Begin(Player, BUY, 100u), Is.EqualTo(ShopRequestBeginResult.New));

            Assert.That(Begin(Player, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.InFlight), "older in-flight entry kept");
            for (uint i = 2; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.InFlight));
        }

        [Test]
        public void test_request_cache_expired_entries_are_freed_without_warning()
        {
            FillCompleted(Player, 0u);
            _clock.Advance(WINDOW);

            BeginAndComplete(Player, BUY, 32u);

            Assert.That(Begin(Player, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_expired_in_flight_entries_free_slots_without_warning()
        {
            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
            {
                _clock.Advance(0.2);
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            }

            _clock.Advance(WINDOW);

            Assert.That(Begin(Player, BUY, 100u), Is.EqualTo(ShopRequestBeginResult.New), "no eviction or all-in-flight warning");
        }

        [Test]
        public void test_request_cache_all_in_flight_rejects_new_key_with_warning()
        {
            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
            {
                _clock.Advance(0.2);
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            }

            LogAssert.Expect(LogType.Warning, AllInFlightWarning);
            _clock.Advance(0.2);
            Assert.That(Begin(Player, BUY, 100u), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.InFlight));
        }

        [Test]
        public void test_request_cache_all_in_flight_warning_logs_once_until_clear()
        {
            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
            {
                _clock.Advance(0.2);
                Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            }

            LogAssert.Expect(LogType.Warning, AllInFlightWarning);
            for (uint i = 0; i < 20; i++) Assert.That(Begin(Player, BUY, 100u + i), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            // Clear re-arms it: refill 32 in flight and reject again.
            _cache.ClearCharacter(Player);
            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
            {
                _clock.Advance(0.2);
                Assert.That(Begin(Player, BUY, 200u + i), Is.EqualTo(ShopRequestBeginResult.New));
            }

            LogAssert.Expect(LogType.Warning, AllInFlightWarning);
            Assert.That(Begin(Player, BUY, 300u), Is.EqualTo(ShopRequestBeginResult.RateLimited));
        }

        [Test]
        public void test_request_cache_all_in_flight_rejection_is_not_counted()
        {
            for (uint i = 0; i < ShopRequestCache.MAX_ENTRIES_PER_CHARACTER; i++)
            {
                _clock.Advance(0.2);
                Assert.That(Begin(Player, BUY, i, out _), Is.EqualTo(ShopRequestBeginResult.New));
            }

            // The oldest of the last 10 accepted is 1.8 s old, so 5 more fit; had the 20 all-in-flight
            // rejections been counted, the window would be full.
            LogAssert.Expect(LogType.Warning, AllInFlightWarning);
            for (uint i = 0; i < 20; i++) Assert.That(Begin(Player, BUY, 100u + i), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            _cache.ClearCharacter(Player);
            for (uint i = 0; i < 5; i++) Assert.That(Begin(Player, BUY, 200u + i), Is.EqualTo(ShopRequestBeginResult.New));
        }

        [Test]
        public void test_request_cache_session_end_drops_entries_and_rate_history()
        {
            for (uint i = 0; i < 10; i++) BeginAndComplete(Player, BUY, i);
            BeginAndComplete(Other, BUY, 0u);
            Assert.That(Begin(Player, BUY, 10u), Is.EqualTo(ShopRequestBeginResult.RateLimited));

            _cache.NotifySessionEnded(Player);

            for (uint i = 0; i < 10; i++) Assert.That(Begin(Player, BUY, i), Is.EqualTo(ShopRequestBeginResult.New));
            Assert.That(Begin(Other, BUY, 0u), Is.EqualTo(ShopRequestBeginResult.Hit));
        }

        [Test]
        public void test_request_cache_reused_state_after_session_end_starts_clean()
        {
            FillCompleted(Player, 0u);
            LogAssert.Expect(LogType.Warning, EvictionWarning);
            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 32u);
            _cache.NotifySessionEnded(Player);

            // Another character takes the pooled state: Player's old keys are not there, the rate ring is empty
            // (10 at once pass) and the eviction warning is armed again.
            for (uint i = 1; i <= ShopRequestCache.RATE_LIMIT_MAX_REQUESTS; i++)
                Assert.That(Begin(Other, BUY, 22u + i), Is.EqualTo(ShopRequestBeginResult.New), $"Player's old id {22 + i}");
            _cache.ClearCharacter(Other);
            _clock.Advance(1.0);
            FillCompleted(Other, 0u);
            LogAssert.Expect(LogType.Warning, EvictionWarning);
            _clock.Advance(0.2);
            BeginAndComplete(Other, BUY, 32u);
        }

        [Test]
        public void test_request_cache_eviction_allocates_zero_bytes_after_warning()
        {
            FillCompleted(Player, 0u);
            LogAssert.Expect(LogType.Warning, EvictionWarning);
            _clock.Advance(0.2);
            BeginAndComplete(Player, BUY, 1000u);   // first eviction: the one warning (allocates the log string)
            byte[] body = Body(1, 4);
            _clock.Advance(0.2);
            _cache.TryBegin(Player, BUY, 1001u, out ShopRequestTicket warm, out _);
            _cache.Complete(warm, BuyResult.MessageTypeId, body);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (uint i = 0; i < 5; i++)
            {
                _clock.Advance(0.2);
                _cache.TryBegin(Player, BUY, 2000u + i, out ShopRequestTicket ticket, out _);
                _cache.Complete(ticket, BuyResult.MessageTypeId, body);
            }

            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.AreEqual(0L, after - before);
            Assert.That(Begin(Player, BUY, 2004u), Is.EqualTo(ShopRequestBeginResult.Hit));
        }

        // ---- AC-8: no allocation ----

        [Test]
        public void test_request_cache_calls_allocate_zero_bytes_after_warm_up()
        {
            byte[] body = Body(1, SellResult.BodySize);
            RunAllocationCycle(body, 0u, out _, out _, out _);

            _clock.Advance(5.0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            RunAllocationCycle(body, 1000u, out int hitLength, out ShopRequestBeginResult repeat, out ShopRequestBeginResult limited);
            long after = GC.GetAllocatedBytesForCurrentThread();

            Assert.AreEqual(0L, after - before);
            Assert.That(hitLength, Is.EqualTo(SellResult.BodySize));
            Assert.That(repeat, Is.EqualTo(ShopRequestBeginResult.InFlight));
            Assert.That(limited, Is.EqualTo(ShopRequestBeginResult.RateLimited));
        }

        // New, Complete, Hit, InFlight, Abandon, ClearCharacter and RateLimited, with no log calls and no asserts.
        private void RunAllocationCycle(byte[] body, uint baseId, out int hitLength,
            out ShopRequestBeginResult repeat, out ShopRequestBeginResult limited)
        {
            hitLength = -1;
            _cache.ClearCharacter(Player);
            _cache.TryBegin(Player, BUY, baseId, out ShopRequestTicket done, out _);
            _cache.Complete(done, SellResult.MessageTypeId, body);
            if (_cache.TryBegin(Player, BUY, baseId, out _, out ShopCachedReply reply) == ShopRequestBeginResult.Hit)
                hitLength = reply.Body.Length;
            _cache.TryBegin(Player, SELL, baseId, out ShopRequestTicket abandoned, out _);
            repeat = _cache.TryBegin(Player, SELL, baseId, out _, out _);
            _cache.Abandon(abandoned);
            for (uint i = 1; i < 9; i++) _cache.TryBegin(Player, BUY, baseId + i, out _, out _);
            limited = _cache.TryBegin(Player, BUY, baseId + 100u, out _, out _);
        }

        // ---- Story 002 follow-up: SessionOpened re-entrancy ----

        [Test]
        public void test_request_cache_session_opened_subscriber_reentering_tracker_is_safe()
        {
            var tracker = new NpcInteractionSessionTracker(new StubTownHubQuery(), () => _clock.Now, WINDOW);
            int reentries = 0;
            var raised = new List<CharacterID>();
            tracker.SessionOpened += charId =>
            {
                if (reentries++ > 0) return;
                tracker.Close(charId);
                tracker.Open(charId, 11u);
            };
            tracker.SessionOpened += raised.Add;
            tracker.SessionOpened += _cache.ClearCharacter;
            Process(Player, BUY, 1u, BuyResult.MessageTypeId, Body(1, 4));

            NpcInteractionOpenResult result = tracker.Open(Player, 9u);

            Assert.That(result, Is.EqualTo(NpcInteractionOpenResult.NPCInteractionOpened));
            Assert.That(tracker.IsActive(Player), Is.True);
            Assert.That(tracker.TryGetActiveNpcId(Player, out uint npcId), Is.True);
            Assert.That(npcId, Is.EqualTo(11u), "the inner open's session is the one kept");
            Assert.That(raised, Is.EqualTo(new[] { Player, Player }), "later subscribers run for both opens");
            Assert.That(Begin(Player, BUY, 1u), Is.EqualTo(ShopRequestBeginResult.New), "the cache was cleared");
        }
    }
}
#endif
