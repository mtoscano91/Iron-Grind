using IronGrind.Networking;

namespace IronGrind.ServerLogic.ActionBar
{
    /// <summary>The result of <see cref="ActionBarLayoutResolver.Resolve"/> (load step 5b).</summary>
    public readonly struct ActionBarLayoutResolution
    {
        /// <summary>The layout to hold in memory for the session.</summary>
        public readonly ActionBarLayout Layout;

        /// <summary>True when the column was NULL and the layout was built by first-fill.</summary>
        public readonly bool FirstFilled;

        /// <summary>How many slots or flags were corrected during validation (each also logged as a warning); 0 for first-fill.</summary>
        public readonly int CorrectionCount;

        /// <summary>Creates a result.</summary>
        public ActionBarLayoutResolution(ActionBarLayout layout, bool firstFilled, int correctionCount)
        {
            Layout = layout;
            FirstFilled = firstFilled;
            CorrectionCount = correctionCount;
        }
    }
}
