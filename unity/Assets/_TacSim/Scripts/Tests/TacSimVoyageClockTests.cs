using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>An encounter stops the passage, so the time that is left stands still, for everybody aboard and in every window.</summary>
    [TestFixture]
    internal sealed class TacSimVoyageClockTests
    {
        private static JsonNode UnderWay(long left, int permille) => JsonNode.Parse($@"{{""enabled"":true,""ship"":{{""hull_id"":""#200"",""docked"":false,""berth_state"":""under_way"",
            ""voyage"":{{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1,""eta_real_seconds"":{left},""progress_permille"":{permille}}}}}}}");

        [Test]
        public void ItStandsStill_AndGoesOnFromThere()
        {
            var trade = new TacSimTradeAndShipState();
            long Left() => trade.GetRemainingRealSeconds(Time.unscaledTime);
            trade.ApplyPortTradeFeed(UnderWay(7_200, 500));
            Time.unscaledTime += 100f;
            Assert.AreEqual(7_100L, Left());
            float progress = trade.GetVoyageProgress01();

            trade.HoldVoyageClock(true);
            for (int minute = 1; minute <= 10; minute++)
            {
                Time.unscaledTime += 60f;
                trade.HoldVoyageClock(true);
                Assert.AreEqual((7_100L, (long?)7_100L), (Left(), trade.SecondsUntilArrival(Time.unscaledTime)), $"after {minute} min");
            }
            Assert.AreEqual(progress, trade.GetVoyageProgress01(), 1e-5f);
            Assert.AreEqual(600f, trade.VoyageClockHeldFor(Time.unscaledTime), 0.01f);

            trade.HoldVoyageClock(false);
            Assert.AreEqual(7_100L, Left(), "it does not jump");
            Assert.AreEqual(0f, trade.VoyageClockHeldFor(Time.unscaledTime));
            Time.unscaledTime += 50f;
            Assert.AreEqual(7_050L, Left());
        }

        [Test]
        public void AnAnswerMeanwhile_CountsFromItself()
        {
            var trade = new TacSimTradeAndShipState();
            long Left() => trade.GetRemainingRealSeconds(Time.unscaledTime);
            trade.ApplyPortTradeFeed(UnderWay(7_200, 500));
            trade.HoldVoyageClock(true);
            Time.unscaledTime += 300f;
            trade.ApplyPortTradeFeed(UnderWay(7_400, 490));
            Time.unscaledTime += 200f;
            Assert.AreEqual(7_400L, Left());
            trade.HoldVoyageClock(false);
            Assert.AreEqual(7_400L, Left());
            Time.unscaledTime += 10f;
            Assert.AreEqual(7_390L, Left());
        }

        [Test]
        public void WhenItsTimeHasPassed_ItSaysSinceWhen()
        {
            var trade = new TacSimTradeAndShipState();
            Assert.IsNull(trade.SecondsUntilArrival(Time.unscaledTime));
            trade.ApplyPortTradeFeed(UnderWay(60, 990));
            Time.unscaledTime += 90f;
            Assert.AreEqual((0L, (long?)-30L), (trade.GetRemainingRealSeconds(Time.unscaledTime), trade.SecondsUntilArrival(Time.unscaledTime)));
        }

        /// <summary>The legs have an answer of their own, and their hours move on with the same passage.</summary>
        [Test]
        public void TheLegsStandStill_WithTheWholeWay()
        {
            using var rig = new DepartureRig();
            rig.Hud.ReadHulls(HullsFeed.Sampled("port_fleet_under_way"));
            double Left() => TacSimFlightPage.NowOf(rig.Hud).Legs[0].SecondsLeft.Value;
            double first = Left();
            Time.unscaledTime += 30f;
            Assert.AreEqual(first - 30.0, Left(), 0.01);
            rig.Trade.HoldVoyageClock(true);
            Time.unscaledTime += 600f;
            Assert.AreEqual(first - 30.0, Left(), 0.01);
        }

        /// <summary>It goes by the mode of the cockpit, on foot as in the seat.</summary>
        [TestCase(TacSimActiveStage.ShipHelmSeated)]
        [TestCase(TacSimActiveStage.ShipInteriorWalk)]
        public void TheEncounterStopsIt(TacSimActiveStage stage)
        {
            var root = new GameObject("VoyageClock");
            try
            {
                var game = root.AddComponent<TacSimGameCoordinator>();
                game.EnsureSubsystems();
                long Left() => game.TradeState.GetRemainingRealSeconds(Time.unscaledTime);
                void Frame(string mode)
                {
                    game.SpaceStage.ApplyCockpitFeed(JsonNode.Parse($@"{{""mode"":""{mode}""}}"));
                    game.SyncMmorpgHudFramesForTests(stage);
                }
                game.TradeState.ApplyPortTradeFeed(UnderWay(7_200, 500));
                Frame("passage");
                Time.unscaledTime += 100f;
                Frame("bubble");
                Time.unscaledTime += 600f;
                Frame("bubble");
                Assert.AreEqual(7_100L, Left());
                Frame("passage");
                Time.unscaledTime += 100f;
                Assert.AreEqual(7_000L, Left());
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
