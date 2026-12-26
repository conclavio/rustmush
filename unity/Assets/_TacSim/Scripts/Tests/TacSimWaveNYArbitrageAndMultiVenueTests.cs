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

            // The list asks for the passages of the runs from here, and only while it is on the screen.
            PassageFeed.Need("stickney", 18, 12);
            _trade.ReadPassagesOfRuns(onScreen: true);
            var byNetDay = _trade.ComputeBulletinSpreadMatrix(sortByNetPerDay: true);
            Assert.AreEqual("metals", byNetDay[0].GoodSlug);
            Assert.AreEqual(18L * 4000L + 12L * 1000L, byNetDay[0].EstTripCostMinor);
            Assert.IsFalse(byNetDay[1].EstTripCostMinor.HasValue, "it starts at another port");
            // The run that Load Plan files goes at full throttle, whatever is picked on the sailing desk for the same port.
            _trade.SelectedDestinationPort = "stickney";
            _trade.Passages.Throttle = 500;
            Assert.AreEqual(9, _trade.Passages.To("stickney").BurnT);
            Assert.AreEqual(18L * 4000L + 12L * 1000L, _trade.ComputeBulletinSpreadMatrix(sortByNetPerDay: true)[0].EstTripCostMinor);
            _trade.Passages.Throttle = 1000;
            _trade.ReadPassagesOfRuns(onScreen: false);
            Assert.IsFalse(_trade.ComputeBulletinSpreadMatrix(sortByNetPerDay: true)[0].EstTripCostMinor.HasValue);

            // HUD Spread tab: the time of the run is there, and Load Plan sends the run of Ceres->Stickney Metals to be checked
            _hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
            _hud.SetExchangeSpreadSortByNetPerDayForTests(false);
            StringAssert.Contains("cr/d", _hud.FirstBulletinSpreadSummarySnapshot);

            TacSimSecondPressTests.ReadEmptyPlan(_hud);
            _dispatched.Clear();
            Assert.IsTrue(_hud.TriggerBulletinSpreadLoadPlanForTests(0));
            Assert.AreEqual("+ship/order buy metals 20 short=hold max=210", PassageFeed.Checked(_dispatched)[0]);
        }
    }
}
