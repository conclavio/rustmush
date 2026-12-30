namespace TacSim.UI
{
    /// <summary>
    /// The frame that every screen shares, in units of the board of 1600 by 900 (`TacSimScreenFit`): a left column with the place, the
    /// map and the log, the panel bar at the top right, and the rest for a window. On a wider screen the right area grows.
    /// </summary>
    public static class TacSimFrameLayout
    {
        public const float SideMargin = 24f;
        public const float TopMargin = 20f;
        public const float BottomMargin = 20f;
        public const float ColumnWidth = 420f;
        public const float Gap = 16f;
        public const float BarHeight = 46f;
        /// <summary>From the left edge of the screen to the right area.</summary>
        public const float RightAreaLeft = SideMargin + ColumnWidth + Gap;
        /// <summary>From the top of the screen to a window, or to the status strip while no window is open.</summary>
        public const float RightAreaTop = TopMargin + BarHeight + 12f;
    }
}
