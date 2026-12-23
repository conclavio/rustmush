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
    /// Wave OY: Optimal Multi-Commodity Dense/Bulky Cargo Mix Solver & Destination Haulage Contract Stacker.
    /// </summary>
    public sealed class TacSimWaveOYCargoMixAndContractStackingTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 10000000,
                ""balance_text"": ""100,000.00cr"",
                ""listings"": [
                    { ""id"": 1401, ""side"": ""ask"", ""good"": ""instrument_boards"", ""good_label"": ""Instrument Boards"", ""available_qty"": 80, ""unit_price_minor"": 85000, ""price_text"": ""850.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1402, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 100, ""unit_price_minor"": 35000, ""price_text"": ""350.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 0,
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": 0,
                        ""cargo_limit_l"": 120000,
                        ""items"": []
                    }
                },
                ""market_bulletins"": {
                    ""published_ic_day"": 40,
                    ""by_good"": {
                        ""instrument_boards"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 110000, ""best_bid_qty"": 80, ""is_current_port"": false }
                        ],
                        ""structural_alloys"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 47000, ""best_bid_qty"": 100, ""is_current_port"": false }
                        ]
                    }
                }
            }"));
            return trade.Charted();
        }

        private static readonly string[] JobBoardEchoLines =
        {
            "Haul: carry 20 structural alloy stock to Stickney Yards. Pays 4,000.00cr, bond 500.00cr.",
            "10 IC days; posted by Ceres Exchange. Take it: +haul/accept #501",
            "Haul: 30 t ice to Luna Aitken. Pays 5,000.00cr, bond 500.00cr.",
            "14 IC days; posted by Ceres Exchange. Take it: +haul/accept #502"
        };

        [Test]
        public void Parsers_SolveOptimalDenseBulkyCargoMixAndStackDestinationJobs()
        {
            var trade = BuildTradeFixture();
            var mix = TacSimEconomyParsers.BuildOptimalCargoMixPlan(trade, "stickney");
            Assert.AreEqual(100, mix.MassUtilizationPct);
            Assert.AreEqual(100, mix.VolumeUtilizationPct);
            Assert.AreEqual(1200000L, mix.SingleGoodBestProfitMinor);
            Assert.AreEqual(1720000L, mix.TotalExpectedProfitMinor);
            Assert.AreEqual(520000L, mix.MixProfitBonusMinor);
            Assert.AreEqual(2, mix.Allocations.Count);

            var boards = mix.Allocations.Find(a => a.GoodId == "instrument_boards");
            var alloys = mix.Allocations.Find(a => a.GoodId == "structural_alloys");
            Assert.IsNotNull(boards);
            Assert.IsNotNull(alloys);
            Assert.AreEqual(40, boards.AllocatedQty);
            Assert.AreEqual("+market/quote 1401=40", boards.MarketQuoteCommand);
            Assert.AreEqual(60, alloys.AllocatedQty);
            Assert.AreEqual("+market/quote 1402=60", alloys.MarketQuoteCommand);

            var jobs = TacSimEconomyParsers.ParseJobBoardLines(JobBoardEchoLines);
            var stacked = TacSimEconomyParsers.BuildJobAndTradeStackPlan(jobs, trade, "stickney");
            Assert.AreEqual(1, stacked.MatchedJobCount);
            Assert.AreEqual(400000L, stacked.GuaranteedJobPayMinor);
            Assert.AreEqual(20000L, stacked.ReservedJobMassKg);
            Assert.Greater(stacked.SpeculativeCargoProfitMinor, 1000000L);
            Assert.AreEqual(stacked.GuaranteedJobPayMinor + stacked.SpeculativeCargoProfitMinor, stacked.CombinedVoyageGrossMinor);
        }

        [Test]
        public void EconomyPanels_DispatchesCargoMixQuotesPlotAndStackedJobActions()
        {
            var root = new GameObject("WaveOYRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Jobs, JobBoardEchoLines);
                panels.SetProfitAdvisorOpen(true);
                panels.SetPreflightTargetForTests("stickney");

                Assert.IsNotNull(panels.LatestOptimalCargoMix);
                Assert.IsNotNull(panels.LatestJobAndTradeStack);
                Assert.AreEqual(520000L, panels.LatestOptimalCargoMix.MixProfitBonusMinor);
                Assert.AreEqual(1, panels.LatestJobAndTradeStack.MatchedJobCount);
                var alloyRow = new List<UnityEngine.UI.Text>(root.GetComponentsInChildren<UnityEngine.UI.Text>(true)).Find(t => t.text.StartsWith("  Load 60t"));
                StringAssert.EndsWith("(18.0 m3)", alloyRow.text, "53a B-269");

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_mix_refresh_jobs", string.Empty));
                Assert.AreEqual("+market/jobs", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_mix_plot", string.Empty));
                Assert.AreEqual("+ship/plan stickney", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_mix_quote", "instrument_boards"));
                Assert.AreEqual("+market/quote 1401=40", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_mix_quote", "structural_alloys"));
                Assert.AreEqual("+market/quote 1402=60", emitted[emitted.Count - 1]);

                string jobKey = panels.LatestJobAndTradeStack.StackedJobs[0].Key;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stacked_job_take", jobKey));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stacked_job_take", jobKey));
                Assert.IsTrue(emitted[emitted.Count - 1].Contains("+haul/accept #501"));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
