using UnityEngine;

namespace IronGrind.Networking
{
    /// <summary>
    /// Converts a server-side float HP / MP value to the int sent on the wire (CR-NET-7.2: <c>FloorToInt</c>), shared by
    /// <c>PartyHealthStreamStep</c> and <c>SelfResourceStreamStep</c>.
    /// </summary>
    internal static class ResourceWireValue
    {
        /// <summary>
        /// The floored value clamped to <c>0..int.MaxValue</c>: NaN, zero and negatives give 0; +Infinity and values at or above
        /// <c>int.MaxValue</c> give <c>int.MaxValue</c> (<c>Mathf.FloorToInt</c> would overflow to <c>int.MinValue</c>).
        /// </summary>
        /// <param name="value">The server-side value.</param>
        /// <returns>The wire value.</returns>
        public static int ToWire(float value)
        {
            if (float.IsNaN(value) || value <= 0f)
            {
                return 0;
            }

            return value >= int.MaxValue ? int.MaxValue : Mathf.FloorToInt(value);
        }
    }
}
