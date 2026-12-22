namespace TacSim.UI
{
    /// <summary>
    /// Client features that are built but must not be reached yet.
    /// </summary>
    public static class TacSimFeatureSwitches
    {
        /// <summary>
        /// The round-trip, triangle and bulletin loop finders, the Loop Autopilot, and every button
        /// that queues a whole buy, depart and sell run. They pair any two ports that have quotes
        /// and never see which departures the lane clears, so a queued run can hold partway with
        /// cargo aboard (53a B-002). Turn it on once the server sends each port's cleared
        /// destinations and passage figures (unit CL.7).
        /// </summary>
        public const bool TradeLoopsAsShipped = false;

        public static bool TradeLoops { get; private set; } = TradeLoopsAsShipped;

        public static void SetTradeLoopsForTests(bool on) => TradeLoops = on;
    }
}
