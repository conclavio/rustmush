using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PA: Multi-Port 3-Leg Triangle Trade Loop Finder & 24-Week Price History Mean-Reversion Signal.
    /// </summary>
    public sealed class TacSimWavePATriangleLoopsAndHistorySignalTests
    {
        // Trade loops ship switched off (53a B-002); these tests keep the finders working for unit CL.7.
        [SetUp]
        public void TurnTradeLoopsOn() => TacSimFeatureSwitches.SetTradeLoopsForTests(true);

        [TearDown]
        public void TurnTradeLoopsOff() => TacSimFeatureSwitches.SetTradeLoopsForTests(false);

        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 5000000,
                ""balance_text"": ""50,000.00cr"",
                ""listings"": [
                    { ""id"": 1601, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 80, ""unit_price_minor"": 15000, ""price_text"": ""150.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1602, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Propellant"", ""available_qty"": 200, ""unit_price_minor"": 4000, ""price_text"": ""40.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1603, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Provisions"", ""available_qty"": 200, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1610, ""side"": ""bid"", ""good"": ""instrument_boards"", ""good_label"": ""Instrument Boards"", ""available_qty"": 50, ""unit_price_minor"": 120000, ""price_text"": ""1,200.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 10000,
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": 25500,
                        ""cargo_limit_l"": 120000,
                        ""items"": [
                            { ""good"": ""instrument_boards"", ""label"": ""Instrument Boards"", ""qty"": 10, ""movable_qty"": 10 }
                        ]
                    }
                },
                ""market_bulletins"": {
                    ""published_ic_day"": 45,
                    ""by_good"": {
                        ""metals"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 26000, ""best_bid_qty"": 80, ""is_current_port"": false }
                        ],
                        ""structural_alloys"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 35000, ""best_ask_qty"": 60, ""is_current_port"": false },
                            { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Luna Aitken"", ""best_bid_minor"": 50000, ""best_bid_qty"": 60, ""is_current_port"": false }
                        ],
                        ""instrument_boards"": [
                            { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Luna Aitken"", ""best_ask_minor"": 80000, ""best_ask_qty"": 40, ""is_current_port"": false }
                        ]
                    }
                }
            }"));
            return trade;
        }

        private static readonly string[] DipHistoryLines =
        {
            "House prices of Metals here, by IC week, newest first (3):",
            "  this IC week: ask 190.00 cr, bid 170.00 cr",
            "  last IC week: ask 200.00 cr, bid 180.00 cr",
            "  2 IC weeks ago: ask 210.00 cr, bid 190.00 cr"
        };

        private static readonly string[] PeakHistoryLines =
        {
            "House prices of Instrument Boards here, by IC week, newest first (3):",
            "  this IC week: ask 1050.00 cr, bid 1000.00 cr",
            "  last IC week: ask 1040.00 cr, bid 990.00 cr",
            "  2 IC weeks ago: ask 1060.00 cr, bid 1010.00 cr"
        };

        [Test]
        public void BuildTriangleTradeLoopPlan_Discovers3LegLoopWithOperatingAndCoopDeductions()
        {
            var trade = BuildTradeFixture();
            var coop = TacSimEconomyParsers.ParseCoopStatementLines(new[]
            {
                "Statement: the Phoenix (CR-77), First Captain program.",
                "Terms: stake 5,000.00cr; 250‰ of trading margin; buyout 50,000.00cr.",
                "Sales: 4; margin 8,000.00cr; Co-op share paid 2,000.00cr.",
                "Cash: 20,000.00cr available; the buyout is 50,000.00cr.",
                "Charter: in force."
            });

            var loops = TacSimEconomyParsers.BuildTriangleTradeLoopPlan(trade, coop, 1, 4);
            Assert.GreaterOrEqual(loops.Count, 1);
            var best = loops[0];
            Assert.AreEqual("stickney", best.PortBId);
            Assert.AreEqual("luna", best.PortCId);
            Assert.AreEqual(3, best.LoadedLegsCount);
            Assert.AreEqual("metals", best.Leg1.GoodId);
            Assert.AreEqual("structural_alloys", best.Leg2.GoodId);
            Assert.AreEqual("instrument_boards", best.Leg3.GoodId);
            Assert.AreEqual(250, best.CoopSharePermille);
            Assert.Greater(best.CoopShareDeductionMinor, 0L);
            Assert.Greater(best.NetTakeHomeMinor, 0L);
            Assert.AreEqual("+market/quote 1601=80", best.Leg1QuoteCommand);
            Assert.AreEqual("+ship/plan stickney", best.Leg1PlotCommand);
            Assert.AreEqual("@corridor/rules ceres_stickney", best.Leg1CorridorRulesCommand);
        }

        [Test]
        public void BuildHistoryPriceSignalAdvisor_FlagsBuyDipAndSellPeakWithActionCommands()
        {
            var trade = BuildTradeFixture();
            var dipParsed = TacSimEconomyPanels.ParseMarketHistoryLines(DipHistoryLines);
            var dipSig = TacSimEconomyParsers.BuildHistoryPriceSignalAdvisor(dipParsed, trade);
            Assert.IsTrue(dipSig.HasHistory);
            Assert.AreEqual("buy_dip", dipSig.Verdict);
            Assert.AreEqual(-25, dipSig.LiveAskVsAvgPct);
            Assert.AreEqual("+market/quote 1601=10", dipSig.BuyDipQuoteCommand);
            Assert.AreEqual("+market/depth tacsim:metals", dipSig.DepthCommand);

            var peakParsed = TacSimEconomyPanels.ParseMarketHistoryLines(PeakHistoryLines);
            var peakSig = TacSimEconomyParsers.BuildHistoryPriceSignalAdvisor(peakParsed, trade);
            Assert.IsTrue(peakSig.HasHistory);
            Assert.AreEqual("sell_peak", peakSig.Verdict);
            Assert.AreEqual(20, peakSig.LiveBidVsAvgPct);
            Assert.AreEqual(10, peakSig.StowedQty);
            Assert.AreEqual("+market/sell 1610=10", peakSig.SellPeakCommand);
        }

        [Test]
        public void EconomyPanels_WavePAAdvisorEmitsTriangleAndMeanReversionActionsWithConfirmGuard()
        {
            var root = new GameObject("WavePARoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.History, PeakHistoryLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.GreaterOrEqual(panels.LatestTriangleTradeLoops.Count, 1);
                string triId = panels.LatestTriangleTradeLoops[0].Id;
                Assert.IsNotNull(panels.LatestHistoryPriceSignal);
                Assert.AreEqual("sell_peak", panels.LatestHistoryPriceSignal.Verdict);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tri_quote", triId));
                Assert.AreEqual("+market/quote 1601=80", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tri_rules", triId));
                Assert.AreEqual("@corridor/rules ceres_stickney", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tri_plot", triId));
                Assert.AreEqual("+ship/plan stickney", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hist_depth", string.Empty));
                Assert.AreEqual("+market/depth tacsim:instrument_boards", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hist_scan", "metals"));
                Assert.AreEqual("+market/history tacsim:metals", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on selling stowed peak stock:
                int beforeSell = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hist_sell_peak", string.Empty));
                Assert.AreEqual(beforeSell, emitted.Count, "First click on SELL PEAK must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hist_sell_peak", string.Empty));
                Assert.AreEqual("+market/sell 1610=10", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
