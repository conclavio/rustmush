using System;

namespace TacSim.World
{
    /// <summary>
    /// Counts on between two frames, in seconds of a clock that only runs forward, and stands while there is no connection. There are two kinds of
    /// figures. Those of the arena (a gun that loads, the age of a reading, the time of a drill) count from the moment when a frame of this match and this moment of the
    /// arena came first: a read order sends the held frame again with its old figures. Those that the server works out anew for each frame (the time
    /// left, the arrival of a ship) count from the newest frame.
    /// </summary>
    internal sealed class TacSimFightClock
    {
        private long? _match, _t;
        private double _born, _came;
        private double? _still;

        /// <summary>A frame came in.</summary>
        internal void Hear(TacSimFightFrame frame, double now)
        {
            if (frame == null) return;
            if (_match != frame.Match || _t != frame.TMs || frame.TMs == null) (_match, _t, _born) = (frame.Match, frame.TMs, now);
            _came = now;
            // It is newer than the moment when the line was lost.
            if (_still != null) _still = now;
        }

        /// <summary>The connection is lost: every figure stands where it is.</summary>
        internal void Stand(double now) => _still ??= now;
        /// <summary>It is back. What ran on meanwhile comes with the next frame.</summary>
        internal void Run() => _still = null;
        internal bool IsStill => _still != null;

        private double At(double now) => _still ?? now;
        /// <summary>Since this state of the arena first came, in milliseconds.</summary>
        private long SinceBorn(double now) => (long)Math.Max(0.0, Math.Round((At(now) - _born) * 1_000.0));
        private long SinceCame(double now) => (long)Math.Max(0.0, Math.Round((At(now) - _came) * 1_000.0));

        /// <summary>What is left of a wait of the arena.</summary>
        internal long Left(long ms, double now) => Math.Max(0L, ms - SinceBorn(now));
        /// <summary>How old a reading is now. The age of a contact is not counted on: each pass of the sensors makes it new without a frame, and the server sends one as soon as it passes a second.</summary>
        internal long Age(long ms, double now) => ms + SinceBorn(now);
        /// <summary>The moment of the arena, or null of a frame without one.</summary>
        internal long? Arena(double now) => _t + SinceBorn(now);
        /// <summary>What is left of a time that the server works out for each frame.</summary>
        internal long LeftSinceFrame(long ms, double now) => Math.Max(0L, ms - SinceCame(now));

        /// <summary>Nobody sits at the controls any more.</summary>
        internal void Forget() => (_match, _t, _born, _came, _still) = (null, null, 0.0, 0.0, null);
    }
}
