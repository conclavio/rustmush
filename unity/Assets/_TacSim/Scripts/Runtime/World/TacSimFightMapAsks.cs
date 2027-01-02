namespace TacSim.World
{
    /// <summary>When the ground of a fight is asked for: until it is there, and again while a window of a large one comes to its end.</summary>
    internal sealed class TacSimFightMapAsks
    {
        internal const double WaitSeconds = 5.0;

        private long? _match;
        private double? _asked;

        /// <summary>Whether to ask now. A yes counts as asked.</summary>
        /// <param name="cell">Where the machine stands, or null while nobody knows it.</param>
        /// <param name="ground">What is there already, of this match or of another one.</param>
        internal bool IsDue(long match, (int X, int Y)? cell, TacSimFightMapData ground, double now)
        {
            if (_match != match) (_match, _asked) = (match, null);
            double since = _asked is { } at ? now - at : double.MaxValue;
            bool isDue = ground?.Match != match ? since >= WaitSeconds : cell is { } stands && ground.WantsAnother(stands) && since >= TacSimFightMapData.AskAgainSeconds;
            if (isDue) _asked = now;
            return isDue;
        }

        internal void Forget() => (_match, _asked) = (null, null);
    }
}
