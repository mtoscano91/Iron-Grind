using System;

namespace IronGrind.DevHarness.ClientBootstrap
{
    /// <summary>
    /// Entity Display Story 010: gives a Multiplayer Play Mode virtual player its own dev account. A virtual player runs
    /// the same scene and config asset as the main Editor, so without this both would log in with the same username.
    /// A virtual player's project lives under <c>Library/VP/&lt;folder&gt;/</c>; when <see cref="UnityEngine.Application.dataPath"/>
    /// is there, the username and character name get the suffix <c>_v</c> + the last two letters or digits of that folder.
    /// The main Editor (any other path) keeps the configured names. The <c>Library/VP</c> layout is Multiplayer Play Mode
    /// 2.x behaviour; the harness logs which case applied at startup, so a layout change shows as two "main editor" lines.
    /// </summary>
    public static class VirtualPlayerNames
    {
        /// <summary>The path segment that marks a Multiplayer Play Mode virtual player's project.</summary>
        public const string VIRTUAL_PLAYER_MARKER = "/Library/VP/";

        /// <summary>The suffix prefix.</summary>
        public const string SUFFIX_PREFIX = "_v";

        /// <summary>Letters or digits taken from the end of the virtual player's folder name.</summary>
        public const int SUFFIX_CHARS = 2;

        /// <summary>The gateway's default <c>CHARACTER_NAME_MAX_LENGTH</c>; the base name is cut so the suffix fits.</summary>
        public const int CHARACTER_NAME_MAX_LENGTH = 16;

        /// <summary>The gateway's default <c>USERNAME_MAX_LENGTH</c>; the base name is cut so the suffix fits.</summary>
        public const int USERNAME_MAX_LENGTH = 24;

        /// <summary>Returns the suffix for a virtual player's data path, or null for the main Editor.</summary>
        /// <param name="dataPath">The <c>Application.dataPath</c> value (either slash direction).</param>
        /// <returns>The suffix (e.g. <c>_v3f</c>), or null when the path is not a virtual player's.</returns>
        public static string GetSuffix(string dataPath)
        {
            if (string.IsNullOrEmpty(dataPath))
            {
                return null;
            }

            string path = dataPath.Replace('\\', '/');
            int marker = path.IndexOf(VIRTUAL_PLAYER_MARKER, StringComparison.OrdinalIgnoreCase);
            if (marker < 0)
            {
                return null;
            }

            int start = marker + VIRTUAL_PLAYER_MARKER.Length;
            int end = path.IndexOf('/', start);
            string folder = end < 0 ? path.Substring(start) : path.Substring(start, end - start);

            var chars = new char[SUFFIX_CHARS];
            int found = 0;
            for (int i = folder.Length - 1; i >= 0 && found < SUFFIX_CHARS; i--)
            {
                char c = char.ToLowerInvariant(folder[i]);
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    chars[SUFFIX_CHARS - 1 - found] = c;
                    found++;
                }
            }

            // A folder with no letter or digit still gets a distinct (fixed) suffix.
            string tail = found == 0 ? "1" : new string(chars, SUFFIX_CHARS - found, found);
            return SUFFIX_PREFIX + tail;
        }

        /// <summary>Appends <paramref name="suffix"/>, cutting <paramref name="name"/> so the result fits <paramref name="maxLength"/>.</summary>
        /// <param name="name">The configured name.</param>
        /// <param name="suffix">The suffix from <see cref="GetSuffix"/>; null or empty returns the name unchanged.</param>
        /// <param name="maxLength">The maximum length of the result.</param>
        /// <returns>The name for the virtual player, never longer than <paramref name="maxLength"/>.</returns>
        public static string Apply(string name, string suffix, int maxLength)
        {
            if (string.IsNullOrEmpty(suffix) || name == null)
            {
                return name;
            }

            int keep = Math.Max(0, Math.Min(name.Length, maxLength - suffix.Length));
            string result = name.Substring(0, keep) + suffix;
            // A suffix longer than the limit is cut too, so the result never exceeds maxLength.
            return maxLength >= 0 && result.Length > maxLength ? result.Substring(0, maxLength) : result;
        }
    }
}
