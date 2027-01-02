using TacSim.Core;

namespace TacSim
{
    /// <summary>
    /// How many seconds of the game pass in one real second. The server says it as `ic_rate`, beside the time of the game, and
    /// it is 24 until then. Every real time that the client works out of a time of the game goes by this.
    /// </summary>
    public static class TacSimIcRate
    {
        private const double Usual = 24;

        /// <summary>Never 0: while the clock stands it is the rate at which it ran last.</summary>
        public static double Now { get; private set; } = Usual;

        /// <summary>The server has said that the clock of the game stands. Then no time of the game has a real one.</summary>
        internal static bool IsStopped { get; private set; }

        /// <summary>The rate as a frame says it. One that is not there changes nothing.</summary>
        public static void Read(JsonNode rate)
        {
            if (!rate.IsNumber) return;
            IsStopped = rate.AsDouble() <= 0;
            if (!IsStopped) Now = rate.AsDouble();
        }

        /// <summary>The next session can be with another server.</summary>
        public static void Clear() => (Now, IsStopped) = (Usual, false);
    }
}
