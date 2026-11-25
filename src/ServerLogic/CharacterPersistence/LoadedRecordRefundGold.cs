using System;

namespace IronGrind.CharacterPersistence
{
    /// <summary>
    /// Refund gold of the load path (NPC Shop Story 008 D1): the base is the loaded <see cref="CharacterRecord"/>, and
    /// the credit writes the stored balance and version back into it, before <c>ApplyLoadedRecord</c> registers the
    /// character's Currency state. The applied record is the memory credit; no <c>AddGold</c> runs.
    /// </summary>
    public sealed class LoadedRecordRefundGold : IPurchaseRefundGold
    {
        private readonly CharacterRecord _record;

        /// <summary>Wraps the record a load returned.</summary>
        /// <param name="record">The loaded record; updated in place by <see cref="Credit"/>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="record"/> is null.</exception>
        public LoadedRecordRefundGold(CharacterRecord record)
        {
            _record = record ?? throw new ArgumentNullException(nameof(record));
        }

        /// <inheritdoc/>
        public bool TryGetGold(out uint balance, out uint version)
        {
            balance = _record.GoldBalance;
            version = _record.GoldVersion;
            return true;
        }

        /// <inheritdoc/>
        public void Credit(uint totalCost, uint storedBalance, uint storedVersion, uint requestId)
        {
            _record.GoldBalance = storedBalance;
            _record.GoldVersion = storedVersion;
        }
    }
}
