using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveNYArbitrageAndMultiVenueTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimTradeAndShipState _trade;
        private readonly List<string> _dispatched = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _dispatched.Clear();
            _root = new GameObject("WaveNYTestRoot");
            _trade = new TacSimTradeAndShipState();
            _trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""port_name"": ""Ceres Freeport"",
                ""credits_minor"": 800000,
                ""balance_text"": ""8,000.00cr"",
                ""ship"": {
                    ""hull_id"": ""#42"",
                    ""name"": ""Slack Water"",
                    ""hull_class"": ""Dray"",
                    ""docked"": true,
                    ""stowage"": {
                        ""vault_id"": 101,
                        ""cargo_kg"": 0,
                        ""cargo_max_kg"": 100000,
                        ""cargo_l"": 0,
                        ""cargo_max_l"": 120000,
                        ""propellant_kg"": 60000,
                        ""propellant_max_kg"": 80000,
                        ""provisions_days"": 30,
                        ""provisions_max_days"": 120,
                        ""cargo"": []
                    }
                },
                ""listings"": [],
                ""market_bulletins"": {
                    ""published_ic_day"": 30,
                    ""age_ic_hours"": 1,
                    ""cadence"": ""daily"",
                    ""by_good"": {
                        ""metals"": [
                            { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_qty"": 20, ""is_current_port"": true },
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_qty"": 20 }
                        ],
                        ""structural_alloys"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 52000, ""best_bid_qty"": 50 }
                        ],
                        ""industrial_parts"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 40000, ""best_ask_qty"": 15 },
                            { ""venue"": ""deimos"", ""port_id"": ""deimos"", ""port_name"": ""Voltaire Anchorage"", ""best_bid_minor"": 52000, ""best_bid_qty"": 15 }
                        ]
                    }
                }
            }"));

            _hud = _root.AddComponent<TacSimHudController>();
            _hud.OnCommandSubmitted += cmd => _dispatched.Add(cmd);
            _hud.BuildHud();
            _hud.BindTradeState(_trade);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        [Test]
        public void Formatters_SupportMultiVenueHistoryAndJobs_CrewFilter_AndRemoteQuote()
        {
            Assert.AreEqual("+market/history tacsim:torpedo", TacSimEconomyParsers.FormatMarketHistoryCommand("torpedo"));
            Assert.AreEqual("+market/quote 301=5 remote", TacSimEconomyParsers.FormatMarketQuoteCommand(301UL, 5, remote: true));
            Assert.AreEqual("+market/quote 301 remote", TacSimEconomyParsers.FormatMarketQuoteCommand(301UL, 0, remote: true));
        }

        [Test]
        public void Panels_Expose19GoodsSeries_MultiVenueHistoryJobs_AndRemoteQuoteDispatch()
        {
            var panels = _hud.EconomyPanels;
            Assert.AreEqual(20, panels.HistoryGoodsCountForTests);

            // Raw ore and munitions have a series too, and a good that is chosen asks the feed and not the game.
            _dispatched.Clear();
            panels.SelectHistoryGoodForTests("metal_ore");
            Assert.AreEqual("metal_ore", panels.SelectedHistoryGood);
            panels.SelectHistoryGoodForTests("torpedo");
            Assert.AreEqual("torpedo", panels.SelectedHistoryGood);
            CollectionAssert.IsEmpty(_dispatched);

            // Remote quote dispatch
            _dispatched.Clear();
            Assert.IsTrue(panels.TriggerRemoteQuoteForTests(301UL, 4));
            Assert.AreEqual("+market/quote 301=4 remote", _dispatched[0]);

            // Multi-venue Jobs board + Crew filter
            _dispatched.Clear();
            Assert.IsTrue(panels.SetJobsVenueForTests("luna"));
            Assert.AreEqual(@"{""venue"":""luna""}", panels.BoardAskedForTests);

            _dispatched.Clear();
            Assert.IsTrue(panels.TriggerJobsCrewFilterForTests());
            Assert.AreEqual(@"{""venue"":""luna"",""kind"":""crew""}", panels.BoardAskedForTests);
            CollectionAssert.IsEmpty(_dispatched);
        }

        [Test]
        public void SpreadMatrix_ComputesRouteNetPerDay_RefiningHint_SortOrder_AndArmedLoadPlan()
        {
            // Default spread order puts Metals (2000cr gross) ahead of Industrial Parts (1800cr gross)
            var bySpread = _trade.ComputeBulletinSpreadMatrix(sortByNetPerDay: false);
            Assert.AreEqual(2, bySpread.Count);
            Assert.AreEqual("metals", bySpread[0].GoodSlug);
            // Without a chart of the route the client knows neither its time nor its cost.
            Assert.IsFalse(bySpread[0].RouteDays.HasValue);
            Assert.IsFalse(bySpread[0].EstTripCostMinor.HasValue);
            Assert.IsFalse(bySpread[0].NetProfitPerDayMinor.HasValue);
            Assert.AreEqual("structural_alloys", bySpread[0].RefinedProductSlug);
            Assert.Greater(bySpread[0].RefinedExtraPerInputMinor, 0L);

            // The chart in view says what a run from here takes with a full hold: its time, its fuel, and the stores of one person.
            _trade.ObserveSkyChart(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{ ""chart"": {
                ""vantage"": { ""port"": ""Ceres Freeport"", ""load"": ""aboard"" },
                ""routes"": [{ ""to"": ""Stickney Yards"", ""venue"": ""stickney"",
                    ""loaded"": { ""total_s"": 172800, ""burn_t"": 9, ""crew_days"": 4 }, ""empty"": { ""total_s"": 86400, ""burn_t"": 5, ""crew_days"": 1 },
                    ""full"": { ""total_s"": 345600, ""burn_t"": 18, ""crew_days"": 5, ""cargo_t"": 100 } }] } }")));
            var byNetDay = _trade.ComputeBulletinSpreadMatrix(sortByNetPerDay: true);
            Assert.AreEqual("metals", byNetDay[0].GoodSlug);
            Assert.AreEqual(18L * 4000L + 5L * 1000L, byNetDay[0].EstTripCostMinor);
            Assert.AreEqual((200_000L - 77_000L) / 4, byNetDay[0].NetProfitPerDayMinor, "a day is one of the flight, not of the stores");
            Assert.IsFalse(byNetDay[1].EstTripCostMinor.HasValue, "it starts at another port");

            // HUD Spread tab: the time of the run is there, and Load Plan sends the run of Ceres->Stickney Metals to be checked
            _hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
            _hud.SetExchangeSpreadSortByNetPerDayForTests(false);
            StringAssert.Contains("cr/d", _hud.FirstBulletinSpreadSummarySnapshot);

            TacSimSecondPressTests.ReadEmptyPlan(_hud);
            _dispatched.Clear();
            Assert.IsTrue(_hud.TriggerBulletinSpreadLoadPlanForTests(0));
            Assert.AreEqual("+ship/order buy metals 20 short=hold max=210", PassageFeed.Checked(_dispatched)[0]);
        }

        private static TacSim.Space.TacSimSolarChartFrame ChartOf(params (string Venue, int Days)[] ports) =>
            TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse($@"{{ ""chart"": {{ ""vantage"": {{ ""port"": ""Ceres Freeport"" }}, ""routes"": [{string.Join(",", System.Array.ConvertAll(ports, port =>
                $@"{{ ""to"": ""{port.Venue}"", ""venue"": ""{port.Venue}"", ""full"": {{ ""total_s"": {port.Days * 86_400}, ""burn_t"": 10, ""crew_days"": {port.Days} }} }}"))}] }} }}"));

        /// <summary>Metals sell at three ports, and ice at one, which earns less. The dearest buyer is the farthest.</summary>
        private void ThreeBuyers()
        {
            string Bid(string port, long minor) => $@"{{ ""venue"": ""{port}"", ""port_id"": ""{port}"", ""port_name"": ""{TacSimReference.PortName(port)}"", ""best_bid_minor"": {minor}, ""best_bid_qty"": 20 }}";
            string Ask(long minor) => $@"{{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": {minor}, ""best_ask_qty"": 20, ""is_current_port"": true }}";
            string Shop(int id, string good, long minor) => $@"{{ ""id"": {id}, ""side"": ""ask"", ""good"": ""{good}"", ""good_label"": ""{good}"", ""available_qty"": 20, ""unit_price_minor"": {minor}, ""funded"": true }}";
            _trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{ ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 80000000,
                ""ship"": {{ ""hull_id"": ""#42"", ""docked"": true, ""port"": ""ceres"", ""stowage"": {{ ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000, ""items"": [] }} }},
                ""listings"": [{Shop(1, "metals", 20000)}, {Shop(2, "volatiles", 10000)}],
                ""market_bulletins"": {{ ""by_good"": {{
                    ""volatiles"": [{Ask(10000)}, {Bid("stickney", 11000)}],
                    ""metals"": [{Ask(20000)}, {Bid("titan", 90000)}, {Bid("stickney", 30000)}, {Bid("luna", 25000)}] }} }} }}"));
            _trade.ObserveSkyChart(ChartOf(("stickney", 6), ("luna", 4)));
        }

        [Test]
        public void AListOfGoodsHasEveryBuyer_TheNearestFirst_AndTheUnknownLast()
        {
            ThreeBuyers();
            string[] metals = { "luna", "stickney", "titan" };
            var spreads = _trade.ComputeBulletinSpreadMatrix();
            CollectionAssert.AreEqual(new[] { "metals luna", "metals stickney", "metals titan", "volatiles stickney" }, spreads.ConvertAll(run => $"{run.GoodSlug} {run.SellPortId}"));
            CollectionAssert.AreEqual(metals, _trade.ComputeBulletinSpreadMatrix("metal").ConvertAll(run => run.SellPortId));
            // The limit counts goods and not rows.
            CollectionAssert.AreEqual(metals, _trade.ComputeBulletinArbitrageOpportunities(maxResults: 1).ConvertAll(run => run.DestinationPortId));
            CollectionAssert.AreEqual(metals, TacSimEconomyParsers.RankCorridorTradeOpportunities(_trade, 1).ConvertAll(run => run.DestPortId));
            // What takes one run takes the best, and not the nearest.
            Assert.AreEqual("titan", TacSimTradeAndShipState.BestRun(spreads)?.SellPortId);
            Assert.IsTrue(_trade.TryComputeProfitableCorridorLoad(0, out var load));
            Assert.AreEqual("titan", load.DestinationPortId);
        }

        [Test]
        public void ThePayoutOfACargoIsAListOfPorts_TheNearestFirst()
        {
            ThreeBuyers();
            _trade.ObserveSkyChart(ChartOf(("stickney", 4), ("luna", 6)));
            var lots = new List<HoldCargoLot> { new HoldCargoLot { GoodId = "metals", Label = "Metals", Quantity = 10 } };
            CollectionAssert.AreEqual(new[]
            {
                $"{TacSimReference.PortName("stickney")}: ~3000cr, {TacSimTradeAndShipState.FormatRealTransitDuration(4 * 86_400)}",
                $"{TacSimReference.PortName("luna")}: ~2500cr, {TacSimTradeAndShipState.FormatRealTransitDuration(6 * 86_400)}",
                $"{TacSimReference.PortName("titan")}: ~9000cr, flight time unknown"
            }, _trade.PortPayouts(lots).ConvertAll(port => port.Words));
        }

        [Test]
        public void EveryLegOfALoopIsAListedPassageInItsDirection()
        {
            foreach (var (from, to, listed) in new[] { ("ceres", "stickney", true), ("stickney", "ceres", true), ("ceres", "titan", false), ("luna", "titan", true) })
                Assert.AreEqual(listed, TacSimReference.HasRoute(from, to), $"{from} {to}");
            string Both(string port, long ask, long bid) => $@"{{ ""venue"": ""{port}"", ""port_id"": ""{port}"", ""port_name"": ""{port}"", ""best_ask_minor"": {ask}, ""best_ask_qty"": 20, ""best_bid_minor"": {bid}, ""best_bid_qty"": 20, ""is_current_port"": {(port == "ceres" ? "true" : "false")} }}";
            foreach (var (there, loops) in new[] { ("stickney", 1), ("titan", 0) })
            {
                _trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{ ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 80000000,
                    ""ship"": {{ ""hull_id"": ""#42"", ""docked"": true, ""port"": ""ceres"", ""stowage"": {{ ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000, ""items"": [] }} }},
                    ""listings"": [{{ ""id"": 1, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""metals"", ""available_qty"": 20, ""unit_price_minor"": 20000, ""funded"": true }}],
                    ""market_bulletins"": {{ ""by_good"": {{
                        ""metals"": [{Both("ceres", 20000, 1000)}, {Both(there, 90000, 30000)}],
                        ""volatiles"": [{Both("ceres", 90000, 20000)}, {Both(there, 10000, 1000)}] }} }} }}"));
                Assert.AreEqual(loops, _trade.ComputeBestRoundTripBulletinLoops(true).Count, there);
                Assert.AreEqual(loops, TacSimEconomyParsers.BuildRoundTripCircuitPlan(_trade).Count, there);
                Assert.AreEqual(loops > 0, _trade.TryEvaluateDestinationBackhaulBrief(there, out var brief) && brief.HasBackhaul, there);
            }
        }

        [Test]
        public void EveryLegOfATriangleIsAListedPassageInItsDirection()
        {
            // Each port sells what the next one buys. No ship clears from Luna for Stickney today.
            string Quote(string port, string side, long minor) => $@"{{ ""venue"": ""{port}"", ""port_id"": ""{port}"", ""port_name"": ""{port}"", ""best_{side}_minor"": {minor}, ""best_{side}_qty"": 20, ""is_current_port"": {(port == "ceres" ? "true" : "false")} }}";
            foreach (bool listed in new[] { false, true })
            {
                const string second = "luna", third = "stickney";
                if (listed) PassageFeed.Lists((second, third));

                _trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{ ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 80000000, ""listings"": [],
                    ""market_bulletins"": {{ ""by_good"": {{
                        ""metals"": [{Quote("ceres", "ask", 20000)}, {Quote(second, "bid", 30000)}],
                        ""volatiles"": [{Quote(second, "ask", 10000)}, {Quote(third, "bid", 20000)}],
                        ""carbon_feedstock"": [{Quote(third, "ask", 10000)}, {Quote("ceres", "bid", 20000)}] }} }} }}"));
                Assert.AreEqual(listed ? 1 : 0, TacSimEconomyParsers.BuildTriangleTradeLoopPlan(_trade).Count);
            }
        }
    }
}
