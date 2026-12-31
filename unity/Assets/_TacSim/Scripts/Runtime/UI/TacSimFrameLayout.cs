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
        /// <summary>From one part of the column to the next, and the parts from the top: the place, then the map, then the open log.</summary>
        public const float ColumnGap = 12f;
        public const float ColumnRight = SideMargin + ColumnWidth;
        public const float MapTop = 99f;
        public const float MapHeight = 230f;
        public const float LogTop = MapTop + MapHeight + ColumnGap;
        /// <summary>The height of the log while it is not open.</summary>
        public const float LogCollapsed = 300f;
        /// <summary>The tracker of the quest, at the right edge.</summary>
        public const float TrackerWidth = 320f;
        /// <summary>A side panel at the right edge, such as a talk or the Journal, and how far down it begins on foot.</summary>
        public const float PanelWidth = 520f, PanelTop = 124f;
        public const float BarHeight = 46f;
        /// <summary>From the left edge of the screen to the right area.</summary>
        public const float RightAreaLeft = SideMargin + ColumnWidth + Gap;
        /// <summary>From the top of the screen to a window, or to the status strip while no window is open.</summary>
        public const float RightAreaTop = TopMargin + BarHeight + 12f;

        /// <summary>
        /// The middle of what stands between the column and the tracker, from the left edge of a screen of this width: for the target,
        /// the prompt and the quick bar.
        /// </summary>
        /// <param name="side">The width of what stands at the right edge: the tracker, or a side panel.</param>
        public static float MiddleOf(float screenWidth, float side = TrackerWidth) => (RightAreaLeft + screenWidth - SideMargin - side - Gap) / 2f;

        /// <summary>The width between the column and what stands at the right edge.</summary>
        public static float RoomBeside(float screenWidth, float side = TrackerWidth) => screenWidth - SideMargin - side - Gap - RightAreaLeft;
    }
}
