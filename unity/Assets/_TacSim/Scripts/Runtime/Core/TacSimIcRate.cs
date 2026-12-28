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

        public static double Now { get; private set; } = Usual;

        /// <summary>The rate as a frame says it. One that is not there, or that no clock can run at, changes nothing.</summary>
        public static void Read(JsonNode rate)
        {
            if (rate.IsNumber && rate.AsDouble() > 0) Now = rate.AsDouble();
        }

        /// <summary>The next session can be with another server.</summary>
        public static void Clear() => Now = Usual;
    }
}
