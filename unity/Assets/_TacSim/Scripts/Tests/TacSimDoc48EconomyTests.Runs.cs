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
        public void WaveML_LiveBulletinLoopQueuer()
        {
            var rootGo = new GameObject("WaveMLSailingPlanPnlTestRoot");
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
                    ""market_bulletins"": {
                        ""published_ic_day"": 35, ""published_ic_secs"": 3024000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 25, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_text"": ""300.00cr"", ""best_bid_qty"": 25, ""is_current_port"": false }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#995"", ""hull_name"": ""Loop Freighter"", ""docked"": true,
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));

                // 1. A filed plan of 3 steps: buy 20 t here for 4,000cr, sell them at Stickney for 6,000cr
                hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0,
                    HullsFeed.Step(1, "buy metals, 20 t", HullsFeed.Buy("metals", 20), "ceres"),
                    HullsFeed.Step(2, "depart for stickney now", HullsFeed.Depart("stickney"), "ceres"),
                    HullsFeed.Step(3, "sell metals, 20 t", HullsFeed.Sell("metals", "20"), "stickney"))));
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);

                // 2. Queue Top Loop button exposes live 25t Metal Concentrate -> Stickney Yards (+2500cr) and emits 3 legs
                Assert.IsTrue(hud.IsTopBulletinLoopInteractable);
                StringAssert.Contains("Queue Top Loop: 25t Metal Concentrate -> Stickney Yards (+2500cr, before fuel)", hud.TopBulletinLoopLabelSnapshot);
                emitted.Clear();
                Assert.IsTrue(hud.TriggerQueueTopBulletinLoopForTests());
                // B-133: the filed plan ends at Stickney, so the run sails back before it buys here.
                var run = PassageFeed.Added(hud);
                CollectionAssert.IsEmpty(emitted);
                Assert.AreEqual("+ship/order depart ceres", run[0]);
                StringAssert.StartsWith("+ship/order buy metals 25", run[1]);
                Assert.AreEqual("+ship/order depart stickney", run[2]);
                StringAssert.StartsWith("+ship/order sell metals 25 ", run[3]);

                // 3. Wrecked hull disables Queue Top Loop button
                var spaceGo = new GameObject("WaveMLSpaceStage");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing, autoQuery: false);
                Assert.IsFalse(hud.IsTopBulletinLoopInteractable);
                Assert.AreEqual("Hull Wrecked", hud.TopBulletinLoopLabelSnapshot);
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

        [Test]
        public void WaveMV_SailingDestinationMarketBriefAndGuardedBackhaulQueuer()
        {
            var rootGo = new GameObject("WaveMVRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var submitted = new List<string>();
                hud.OnCommandSubmitted += cmd => submitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": 500000, ""credits_text"": ""5000.00cr"",
                    ""market_bulletins"": {
                        ""published_ic_day"": 45, ""published_ic_secs"": 3888000, ""age_ic_hours"": 1, ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 18000, ""best_ask_text"": ""180.00cr"", ""best_ask_qty"": 150, ""is_current_port"": true },
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 29000, ""best_bid_text"": ""290.00cr"", ""best_bid_qty"": 150, ""is_current_port"": false }
                            ],
                            ""strategic_ore"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 82000, ""best_bid_text"": ""820.00cr"", ""best_bid_qty"": 100, ""is_current_port"": false }
                            ],
                            ""industrial_parts"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 120, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 32000, ""best_bid_text"": ""320.00cr"", ""best_bid_qty"": 120, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#992"", ""hull_name"": ""Ceres Hauler"", ""docked"": true,
                        ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 80000, ""tank_limit_kg"": 80000, ""stores_days"": 60, ""stores_limit_days"": 120 }
                    }
                }"));

                trade.SelectedDestinationPort = "stickney";
                TacSimSecondPressTests.ReadEmptyPlan(hud);
                hud.OpenTradeAndSailingModal("Ceres Freeport", openSailingTab: true);

                // 1. Shows Stickney Top Bids + Backhaul to Ceres Freeport (+120cr/t * 100t = +12000cr)
                StringAssert.Contains("TOP BIDS (Stickney Yards):", hud.SailingBackhaulSummarySnapshot);
                StringAssert.Contains("820cr", hud.SailingBackhaulSummarySnapshot);
                StringAssert.Contains("BACKHAUL: Buy Yard Fittings, Crated @ 200cr → Ceres Freeport @ 320cr (+120cr/t · +60% · Est. +12000cr for 100t, before fuel)", hud.SailingBackhaulSummarySnapshot);
                Assert.IsTrue(hud.IsSailingBackhaulButtonVisible);
                Assert.IsTrue(hud.IsSailingBackhaulButtonInteractable);
                Assert.AreEqual("Queue Backhaul (+12000cr, before fuel)", hud.SailingBackhaulButtonLabelSnapshot);

                // 2. Queue Backhaul (Review B-64) puts depart stickney before buy industrial_parts, and sends nothing
                submitted.Clear();
                Assert.IsTrue(hud.TriggerQueueDestinationBackhaulForTests());
                var run = PassageFeed.Added(hud);
                Assert.AreEqual((0, 4), (submitted.Count, run.Count));
                Assert.AreEqual("+ship/order depart stickney", run[0]);
                StringAssert.StartsWith("+ship/order buy industrial_parts 100", run[1]);
                Assert.AreEqual("+ship/order depart ceres", run[2]);
                StringAssert.StartsWith("+ship/order sell industrial_parts 100 ", run[3]);

                // She leaves for it as the desk has it.
                (trade.Passages.Arrive, trade.Passages.Throttle) = ("+8h", 520);
                hud.PlanDraft.Close();
                Assert.IsTrue(hud.TriggerQueueDestinationBackhaulForTests());
                run = PassageFeed.Added(hud);
                Assert.AreEqual(4, run.Count);
                Assert.AreEqual("+ship/order depart stickney throttle=520 arrive=+8h", run[0]);
                Assert.AreEqual("+ship/order depart ceres", run[2]);

                // 3. Hull wrecked disables Queue Backhaul
                var spaceGo = new GameObject("WaveMVSpace");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                hud.BindSpaceStage(space);
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0 }"));
                hud.OpenTradeAndSailingModal("Ceres Freeport", openSailingTab: true);
                Assert.IsFalse(hud.IsSailingBackhaulButtonInteractable);
                Assert.IsFalse(hud.TriggerQueueDestinationBackhaulForTests());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
