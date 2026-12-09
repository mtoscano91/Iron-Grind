using System;
using IronGrind.CharacterStats;
using IronGrind.DevHarness.ClientBootstrap;
using IronGrind.Networking;
using NUnit.Framework;

namespace IronGrind.Tests.EditMode.ClientStateMirror
{
    /// <summary>Client State Mirror Story 012: the dev bootstrap's nearest-mob pick over a snapshot payload.</summary>
    [TestFixture]
    internal sealed class SnapshotNearestMob_Tests
    {
        private const uint LOCAL_ID = 7u;

        private static EntityState Player(uint id, short x, short y, short z)
        {
            return EntityState.CreatePlayer(new EntityID(id), x, y, z, 0, 0, 0, 0, 100, 100, false, false, 0, 0, "P", 1, 10, 10, 0, false, 0);
        }

        private static EntityState Mob(uint id, short x, short y, short z)
        {
            return EntityState.CreateMob(new EntityID(id), x, y, z, 0, 0, 0, 0, 50, 50, false, 0, 0, 1);
        }

        private static byte[] Build(params EntityState[] states)
        {
            int size = 0;
            for (int i = 0; i < states.Length; i++) size += EntityStateCodec.GetBodySize(states[i]);
            var buffer = new byte[size];
            int offset = 0;
            for (int i = 0; i < states.Length; i++) offset += EntityStateCodec.WriteBody(buffer.AsSpan(offset), states[i]);
            return buffer;
        }

        [Test]
        public void test_nearest_mob_several_mobs_nearest_returned()
        {
            byte[] snapshot = Build(Player(LOCAL_ID, 0, 0, 0), Mob(20u, 500, 0, 0), Mob(21u, 100, 100, 0), Mob(22u, -900, 0, 0));

            bool found = SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id);

            Assert.That(found, Is.True);
            Assert.That(id, Is.EqualTo(21u));
        }

        [Test]
        public void test_nearest_mob_mob_listed_before_local_player_still_found()
        {
            byte[] snapshot = Build(Mob(20u, 10, 0, 0), Player(LOCAL_ID, 0, 0, 0));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.True);
            Assert.That(id, Is.EqualTo(20u));
        }

        [Test]
        public void test_nearest_mob_other_players_ignored_even_when_nearer()
        {
            byte[] snapshot = Build(Player(LOCAL_ID, 0, 0, 0), Player(8u, 1, 0, 0), Mob(30u, 800, 0, 0));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.True);
            Assert.That(id, Is.EqualTo(30u));
        }

        [Test]
        public void test_nearest_mob_local_player_missing_returns_false()
        {
            byte[] snapshot = Build(Player(8u, 0, 0, 0), Mob(30u, 5, 0, 0));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.False);
            Assert.That(id, Is.EqualTo(0u));
        }

        [Test]
        public void test_nearest_mob_no_mobs_returns_false()
        {
            byte[] snapshot = Build(Player(LOCAL_ID, 0, 0, 0), Player(8u, 5, 0, 0));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.False);
            Assert.That(id, Is.EqualTo(0u));
        }

        [Test]
        public void test_nearest_mob_tie_returns_lowest_entity_id()
        {
            byte[] snapshot = Build(Player(LOCAL_ID, 0, 0, 0), Mob(41u, 0, 300, 0), Mob(40u, 300, 0, 0), Mob(42u, 0, 0, -300));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.True);
            Assert.That(id, Is.EqualTo(40u));
        }

        [Test]
        public void test_nearest_mob_empty_snapshot_returns_false()
        {
            Assert.That(SnapshotNearestMob.TryFind(ReadOnlySpan<byte>.Empty, LOCAL_ID, out uint id), Is.False);
            Assert.That(id, Is.EqualTo(0u));
        }

        [Test]
        public void test_nearest_mob_malformed_snapshot_returns_false_without_throwing()
        {
            var garbage = new byte[] { 0xFF, 0x01, 0x02 };

            bool found = false;
            Assert.DoesNotThrow(() => found = SnapshotNearestMob.TryFind(garbage, LOCAL_ID, out _));
            Assert.That(found, Is.False);
        }

        [Test]
        public void test_nearest_mob_truncated_snapshot_returns_false_without_throwing()
        {
            byte[] full = Build(Player(LOCAL_ID, 0, 0, 0), Mob(20u, 5, 0, 0));
            byte[] cut = new byte[EntityStateCodec.GetBodySize(Player(LOCAL_ID, 0, 0, 0)) + 10];
            Array.Copy(full, cut, cut.Length);

            bool found = true;
            Assert.DoesNotThrow(() => found = SnapshotNearestMob.TryFind(cut, LOCAL_ID, out _));
            Assert.That(found, Is.False);
        }

        [Test]
        public void test_nearest_mob_local_id_zero_returns_false()
        {
            byte[] snapshot = Build(Player(LOCAL_ID, 0, 0, 0), Mob(20u, 5, 0, 0));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, 0u, out uint id), Is.False);
            Assert.That(id, Is.EqualTo(0u));
        }

        [Test]
        public void test_nearest_mob_extreme_coordinates_do_not_overflow_and_nearer_mob_wins()
        {
            byte[] snapshot = Build(
                Player(LOCAL_ID, short.MinValue, short.MinValue, short.MinValue),
                Mob(20u, short.MaxValue, short.MaxValue, short.MaxValue),
                Mob(21u, short.MinValue + 1, short.MinValue, short.MinValue));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.True);
            Assert.That(id, Is.EqualTo(21u));
        }

        [Test]
        public void test_nearest_mob_extreme_coordinates_single_mob_is_found()
        {
            byte[] snapshot = Build(
                Player(LOCAL_ID, short.MinValue, short.MinValue, short.MinValue),
                Mob(20u, short.MaxValue, short.MaxValue, short.MaxValue));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.True);
            Assert.That(id, Is.EqualTo(20u));
        }

        [Test]
        public void test_nearest_mob_on_local_position_is_picked()
        {
            byte[] snapshot = Build(Player(LOCAL_ID, 100, 200, 300), Mob(20u, 101, 200, 300), Mob(21u, 100, 200, 300));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.True);
            Assert.That(id, Is.EqualTo(21u));
        }

        // Documents "computed from what was read": the walk stops at the damaged tail but the valid entries still count.
        [Test]
        public void test_nearest_mob_truncated_after_local_and_mob_returns_that_mob()
        {
            byte[] full = Build(Player(LOCAL_ID, 0, 0, 0), Mob(20u, 5, 0, 0), Mob(21u, 1, 0, 0));
            int keep = EntityStateCodec.GetBodySize(Player(LOCAL_ID, 0, 0, 0)) + EntityStateCodec.GetBodySize(Mob(20u, 5, 0, 0)) + 3;
            var cut = new byte[keep];
            Array.Copy(full, cut, keep);

            Assert.That(SnapshotNearestMob.TryFind(cut, LOCAL_ID, out uint id), Is.True);
            Assert.That(id, Is.EqualTo(20u));
        }

        // Documents the rule: with two entries for the local id, the last one read is the reference position.
        [Test]
        public void test_nearest_mob_duplicate_local_entries_last_one_wins()
        {
            byte[] snapshot = Build(Player(LOCAL_ID, 0, 0, 0), Player(LOCAL_ID, 1000, 0, 0), Mob(20u, 0, 0, 0), Mob(21u, 1000, 0, 0));

            Assert.That(SnapshotNearestMob.TryFind(snapshot, LOCAL_ID, out uint id), Is.True);
            Assert.That(id, Is.EqualTo(21u));
        }
    }
}
