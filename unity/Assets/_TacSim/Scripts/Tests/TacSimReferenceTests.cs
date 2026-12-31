using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// The server's figures that the planners compute with (doc 53, CL.6). That the file has the server's own is proved in
    /// Rust (`crates/tacsim/src/client_reference.rs`).
    /// </summary>
    public sealed class TacSimReferenceTests
    {
        [Test]
        public void ANameThatTheFileDoesNotHaveThrowsAndNeverReadsAsZero()
        {
            Assert.Greater(TacSimReference.GoodPrice("metals"), 0L);
            Assert.Throws<KeyNotFoundException>(() => TacSimReference.GoodPrice("metal"));
            Assert.Throws<KeyNotFoundException>(() => TacSimReference.Constant("locker"));
            Assert.Throws<KeyNotFoundException>(() => TacSimReference.RecipeOf("alloys"));
            Assert.Throws<KeyNotFoundException>(() => TacSimReference.Lease("dray"));
        }

        [Test]
        public void EveryPortIsPricedAsPostedUntilABulletinComes()
        {
            TacSimTradeAndShipState WithIce(string bulletins)
            {
                var trade = new TacSimTradeAndShipState();
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"", " + bulletins + @"
                    ""ship"": { ""hull_id"": ""#7"", ""docked"": true, ""stowage"": { ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                        ""items"": [ { ""good"": ""volatiles"", ""label"": ""Water Ice"", ""qty"": 10, ""unit"": ""t"" } ] } } }"));
                return trade;
            }
            long GrossAt(TacSimTradeAndShipState trade, string port) =>
                trade.TryEstimateDestinationCargoPayout(port, out var payout) ? payout.EstimatedGrossMinor : 0L;

            var unread = WithIce(string.Empty);
            foreach (string port in new[] { "stickney", "luna", "deimos" })
                Assert.AreEqual(10L * TacSimReference.PostedBid(port, "volatiles").PriceMinor, GrossAt(unread, port), port);
            Assert.AreEqual(0L, GrossAt(unread, "ceres"), "Nobody at Ceres buys ice that is milled.");

            // A bulletin that has no bid at Luna says that there is none.
            var read = WithIce(@"""market_bulletins"": { ""by_good"": { ""volatiles"": [
                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""best_bid_minor"": 21000, ""best_bid_qty"": 50 } ] } },");
            Assert.AreEqual(210000L, GrossAt(read, "stickney"));
            Assert.AreEqual(0L, GrossAt(read, "luna"));
        }
    }
}
