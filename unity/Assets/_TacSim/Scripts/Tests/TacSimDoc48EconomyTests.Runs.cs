using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The runs of the bulletin, and the way back.</summary>
    public sealed partial class TacSimDoc48EconomyTests
    {
        [Test]
        public void WaveMA_MultiPortBulletinSpreadMatrixFilterAndPlotGuards()
        {
            var rootGo = new GameObject("WaveMASpreadMatrixTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                // Seed multi-port daily bulletins: Metals (Ceres 200 -> Stickney 300, +100cr/t, buy here) and Industrial Parts (Stickney 400 -> Ceres 620, +220cr/t, remote corridor)
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""balance_text"": ""5000.00cr"",
                    ""listings"": [
                        { ""id"": 801, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Occator Foundry"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 27, ""published_ic_secs"": 2332800, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 80, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 60, ""is_current_port"": false }
                            ],
                            ""industrial_parts"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 40000, ""best_ask_text"": ""400.00cr"", ""best_ask_qty"": 25, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 62000, ""best_bid_text"": ""620.00cr"", ""best_bid_qty"": 40, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#810"", ""hull_name"": ""Spread Runner"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 20000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: false);
                hud.Exchange.Pick(TacSimTradeView.Spreads);

                // 1. Both runs are there, the one that starts here first. The buyer takes 60 t, the hold has room for 80 t, and 5,000 cr buy 25 t.
                Assert.AreEqual(2, hud.VisibleBulletinSpreadCardCount);
                StringAssert.StartsWith("metal concentrate | Ceres → Stickney | 200 | 300 | +100 · 50% | 60 t | 25 t · cash | ", hud.FirstBulletinSpreadSummarySnapshot);

                // 2. The search finds a port and a good.
                hud.SetExchangeSearchQuery("stickney");
                Assert.AreEqual(2, hud.VisibleBulletinSpreadCardCount);
                hud.SetExchangeSearchQuery("industrial");
                Assert.AreEqual(1, hud.VisibleBulletinSpreadCardCount);
                StringAssert.StartsWith("yard fittings, crated | Stickney → Ceres | 400 | 620 | +220 · 55% | 40 t | ", hud.FirstBulletinSpreadSummarySnapshot);

                // 3. Its port is a link to the sailing desk. The port where she lies is none: the desk would open on another one.
                Assert.IsFalse(hud.TriggerBulletinSpreadActionForTests(0, sellPort: true));
                trade.SelectedDestinationPort = "luna";
                Assert.IsTrue(hud.TriggerBulletinSpreadActionForTests(0, sellPort: false));
                Assert.AreEqual((TradeTerminalTab.Sailing, "stickney"), (hud.ActiveTradeTab, trade.SelectedDestinationPort));

                // 4. From here only the metals stay, and their name leads to their offers.
                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: false);
                hud.SetExchangeSearchQuery(string.Empty);
                hud.Exchange.Pick(TacSimTradeView.Spreads);
                hud.SetExchangeSpreadsFromHereOnly(true);
                Assert.AreEqual(1, hud.VisibleBulletinSpreadCardCount);
                Assert.IsTrue(hud.TriggerBulletinSpreadActionForTests(0, sellPort: false));
                Assert.AreEqual(TacSimTradeView.ForSale, hud.Exchange.View);
                Assert.AreEqual("metal concentrate", hud.ActiveExchangeSearchQuery);
                Assert.AreEqual(1, hud.VisibleExchangeListingCardCount);

                // 5. No port of a wreck is a link.
                var spaceGo = new GameObject("WaveMASpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.BindSpaceStage(space);
                hud.SetExchangeSearchQuery(string.Empty);
                hud.SetExchangeSpreadsFromHereOnly(false);
                hud.Exchange.Pick(TacSimTradeView.Spreads);
                Assert.IsFalse(hud.TriggerBulletinSpreadActionForTests(0, sellPort: true));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveMP_MultiPortBulletinTwoLegRoundTripTradeLoopFinderAndQueuer()
        {
            var rootGo = new GameObject("WaveMPRoundTripLoopTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""credits_minor"": 500000,
                    ""market_bulletins"": {
                        ""published_ic_day"": 39, ""published_ic_secs"": 3369600, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 25, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 25, ""is_current_port"": false }
                            ],
                            ""industrial_parts"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 40000, ""best_ask_text"": ""400.00cr"", ""best_ask_qty"": 20, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 55000, ""best_bid_text"": ""550.00cr"", ""best_bid_qty"": 20, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#980"", ""hull_name"": ""Round-Trip Dray"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 40, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                TacSimSecondPressTests.ReadEmptyPlan(hud);
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.Exchange.Pick(TacSimTradeView.Spreads);

                // 1. 25 t of metals go out, and with what they bring 18 t of fittings come home: 7,500 cr buy no more of them.
                Assert.AreEqual("Out with 25 t of metal concentrate, back with 18 t of yard fittings, crated: +2,500 and +2,700, 5,200 cr before fuel. The way back has no flight time yet.",
                    TacSimSpreads.TripWords(hud.Spreads.Trips.Single()));

                // 2. The whole round trip goes to the sailing desk, and nothing is sent
                Assert.IsTrue(hud.TriggerQueueBulletinRoundTripForTests());
                var run = PassageFeed.Added(hud);
                Assert.AreEqual((0, 6), (emitted.Count, run.Count));
                StringAssert.StartsWith("+ship/order buy metals 25", run[0]);
                Assert.AreEqual("+ship/order depart stickney", run[1]);
                StringAssert.StartsWith("+ship/order sell metals 25 ", run[2]);
                StringAssert.StartsWith("+ship/order buy industrial_parts 18", run[3]);
                Assert.AreEqual("+ship/order depart ceres", run[4]);
                StringAssert.StartsWith("+ship/order sell industrial_parts 18 ", run[5]);

                // 3. A wreck files nothing, and its button says why.
                var spaceGo = new GameObject("WaveMPSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.Exchange.Pick(TacSimTradeView.Spreads);
                Assert.IsFalse(hud.TriggerQueueBulletinRoundTripForTests());
                Assert.AreEqual("Hull wrecked", hud.Spreads.List.Table.ButtonOf(hud.Spreads.Trips.Single().Key).Says);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
