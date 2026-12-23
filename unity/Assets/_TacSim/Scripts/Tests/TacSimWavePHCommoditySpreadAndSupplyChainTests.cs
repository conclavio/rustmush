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
    /// Wave PH: System-Wide Commodity Spread Matrix & Industrial Supply-Chain Bottleneck Analyzer.
    /// </summary>
    public sealed class TacSimWavePHCommoditySpreadAndSupplyChainTests
    {
        private static TacSimTradeAndShipState BuildWavePHTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 100000,
                ""balance_text"": ""1,000.00cr"",
                ""listings"": [
                    { ""id"": 11, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 5, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""vendor_name"": ""Ceres House"", ""funded"": true }
                ],
                ""locker"": {
                    ""open"": true,
                    ""venue"": ""ceres"",
                    ""vault_id"": 501,
                    ""mass_kg"": 6000,
                    ""mass_limit_kg"": 20000,
                    ""volume_l"": 8400,
                    ""volume_limit_l"": 40000,
                    ""items"": [
                        { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 6, ""movable_qty"": 6, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 1400 }
                    ]
                },
                ""market_bulletins"": {
                    ""published_ic_day"": 12,
                    ""cadence"": ""daily"",
                    ""by_good"": {
                        ""industrial_parts"": [
                            { ""port_id"": ""ceres"", ""port_name"": ""Ceres"", ""best_ask_minor"": 50000, ""best_ask_qty"": 40, ""best_bid_minor"": 46000, ""best_bid_qty"": 20 },
                            { ""port_id"": ""stickney"", ""port_name"": ""Stickney"", ""best_ask_minor"": 64000, ""best_ask_qty"": 10, ""best_bid_minor"": 60000, ""best_bid_qty"": 20 }
                        ],
                        ""metal_ore"": [
                            { ""port_id"": ""ceres"", ""port_name"": ""Ceres"", ""best_ask_minor"": 3000, ""best_ask_qty"": 100, ""best_bid_minor"": 2800, ""best_bid_qty"": 80 },
                            { ""port_id"": ""luna"", ""port_name"": ""Luna"", ""best_ask_minor"": 4500, ""best_ask_qty"": 50, ""best_bid_minor"": 4200, ""best_bid_qty"": 50 }
                        ],
                        ""carbon_feedstock"": [
                            { ""port_id"": ""deimos"", ""port_name"": ""Deimos"", ""best_ask_minor"": 22000, ""best_ask_qty"": 15, ""best_bid_minor"": 20000, ""best_bid_qty"": 15 }
                        ]
                    }
                },
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""unit_id"": ""tacsim.unit.dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""vault_id"": 201,
                        ""cargo_kg"": 10000,
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": 4000,
                        ""cargo_limit_l"": 80000,
                        ""tank_kg"": 60000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 60,
                        ""stores_limit_days"": 120,
                        ""items"": [
                            { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 400 }
                        ]
                    }
                }
            }"));
            return trade;
        }

        private static readonly string[] BayDamageLines =
        {
            "Phoenix (#77) stands in a workshop.",
            "Condition: operational.",
            "hull  damaged  60/100",
            "Her bale after it: 0 kg of alloys and 500 kg of fittings left."
        };

        [Test]
        public void BuildCommoditySpreadMatrixAdvisor_RanksVolumeCappedSpreadsAndSourcingPorts()
        {
            var trade = BuildWavePHTradeFixture();
            var matrix = TacSimEconomyParsers.BuildCommoditySpreadMatrixAdvisor(trade);

            Assert.AreEqual("arbitrage_ready", matrix.Status);
            Assert.AreEqual(3, matrix.TotalGoodsScanned);
            Assert.AreEqual(2, matrix.ProfitableGoodCount);
            Assert.IsNotNull(matrix.BestOpportunity);
            Assert.AreEqual("industrial_parts", matrix.BestOpportunity.GoodSlug);
            Assert.AreEqual(34, matrix.BestOpportunity.MaxHoldUnits, "80,000 L / 2,300 L/t = 34t volume cap.");
            Assert.AreEqual(20, matrix.BestOpportunity.ExecutableUnits, "Capped by Stickney bid qty 20.");
            Assert.AreEqual(10000L, matrix.BestOpportunity.UnitSpreadMinor);
            Assert.AreEqual(20, matrix.BestOpportunity.SpreadPct);
            Assert.AreEqual(200000L, matrix.BestOpportunity.EstExecutableProfitMinor);
            Assert.AreEqual("+ship/plan ceres", matrix.BestOpportunity.PlotSourceCommand);
            Assert.AreEqual("+ship/plan stickney", matrix.BestOpportunity.PlotSellCommand);
            Assert.AreEqual("+market/depth tacsim:industrial_parts", matrix.BestOpportunity.DepthCommand);
            StringAssert.Contains("metal_ore", matrix.CheapestOreSummary);
            StringAssert.Contains("industrial_parts", matrix.CheapestRefitSummary);
        }

        [Test]
        public void BuildSupplyChainBottleneckAdvisor_FusesHoldLockerExchangeAndBayRepairSpares()
        {
            var trade = BuildWavePHTradeFixture();
            var quote = new TacSimEconomyParsers.ParsedIndustryQuote
            {
                Recipe = "alloy_bundle",
                Quantity = 1,
                IsYard = false,
                BillItems = new List<TacSimEconomyParsers.ParsedIndustryQuoteBillItem>
                {
                    new TacSimEconomyParsers.ParsedIndustryQuoteBillItem { GoodSlug = "metals", RequiredQty = 10 },
                    new TacSimEconomyParsers.ParsedIndustryQuoteBillItem { GoodSlug = "volatiles", RequiredQty = 5 },
                    new TacSimEconomyParsers.ParsedIndustryQuoteBillItem { GoodSlug = "structural_alloys", RequiredQty = 3 },
                    new TacSimEconomyParsers.ParsedIndustryQuoteBillItem { GoodSlug = "carbon_feedstock", RequiredQty = 3 },
                    new TacSimEconomyParsers.ParsedIndustryQuoteBillItem { GoodSlug = "strategic_ore", RequiredQty = 8 }
                }
            };
            var bay = TacSimEconomyParsers.ParseBayLines(BayDamageLines);
            var supply = TacSimEconomyParsers.BuildSupplyChainBottleneckAdvisor(trade, null, quote, bay);

            Assert.AreEqual(5, supply.TotalMaterialsCount);
            Assert.AreEqual(1, supply.CoveredCount);
            Assert.AreEqual(1, supply.NeedsLockerStageCount);
            Assert.AreEqual(3, supply.ShortfallMaterialCount);
            Assert.AreEqual(160000L, supply.TotalLocalProcurementMinor);
            Assert.AreEqual(60000L, supply.CashGapMinor);
            Assert.AreEqual("cash_shortfall", supply.Status);

            var bySlug = new Dictionary<string, SupplyChainMaterialRow>();
            foreach (var m in supply.Materials) bySlug[m.GoodSlug] = m;

            Assert.AreEqual("covered_hold", bySlug["metals"].CoverageStatus);
            Assert.AreEqual("stage_from_locker", bySlug["volatiles"].CoverageStatus);
            Assert.AreEqual("@inv/move 501/volatiles:5=201", bySlug["volatiles"].ActionCommand);
            Assert.AreEqual(4, bySlug["structural_alloys"].RequiredQty);
            Assert.AreEqual("buy_local", bySlug["structural_alloys"].CoverageStatus);
            Assert.AreEqual("+market/buy structural_alloys 4", bySlug["structural_alloys"].ActionCommand);
            Assert.AreEqual("source_remote", bySlug["carbon_feedstock"].CoverageStatus);
            Assert.AreEqual("+ship/plan deimos", bySlug["carbon_feedstock"].ActionCommand);
            Assert.AreEqual("mine_or_craft", bySlug["strategic_ore"].CoverageStatus);
            Assert.AreEqual("@deposit/list", bySlug["strategic_ore"].ActionCommand);
        }

        [Test]
        public void EconomyPanels_WavePHSpreadMatrixAndSupplyChainButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePHRoot");
            try
            {
                var trade = BuildWavePHTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, BayDamageLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCommoditySpreadMatrix);
                Assert.AreEqual("arbitrage_ready", panels.LatestCommoditySpreadMatrix.Status);
                Assert.IsNotNull(panels.LatestSupplyChainBottleneck);
                Assert.AreEqual("procurement_needed", panels.LatestSupplyChainBottleneck.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spread_matrix_refresh", string.Empty));
                Assert.AreEqual("+market/list", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spread_matrix_depth", "industrial_parts"));
                Assert.AreEqual("+market/depth tacsim:industrial_parts", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spread_matrix_source", "industrial_parts"));
                Assert.AreEqual("+ship/plan ceres", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("supply_chain_top", string.Empty));
                Assert.AreEqual("+market/buy structural_alloys 1", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
