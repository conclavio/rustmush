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
    /// Wave OV: Stowed Cargo Portfolio Liquidation & Cross-Port Arbitrage + Port Locker Rent Break-Even Advisor.
    /// </summary>
    public sealed class TacSimWaveOVCargoLiquidationAndLockerAdvisorTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture(long arrearsMinor = 0L)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 100000,
                ""balance_text"": ""1,000.00cr"",
                ""listings"": [
                    {{ ""id"": 1101, ""side"": ""bid"", ""good"": ""metal_ore"", ""good_label"": ""Metal Ore"", ""available_qty"": 40, ""unit_price_minor"": 7000, ""price_text"": ""70.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Foundry"" }},
                    {{ ""id"": 1102, ""side"": ""bid"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 40, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Foundry"" }},
                    {{ ""id"": 1103, ""side"": ""bid"", ""good"": ""volatiles"", ""good_label"": ""Water Ice"", ""available_qty"": 30, ""unit_price_minor"": 11000, ""price_text"": ""110.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Exchange"" }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {{
                        ""cargo_kg"": 30000,
                        ""cargo_limit_kg"": 100000,
                        ""items"": [
                            {{ ""good"": ""metal_ore"", ""label"": ""Metal Ore"", ""qty"": 20, ""movable_qty"": 20, ""unit"": ""t"", ""mass_kg"": 20000 }},
                            {{ ""good"": ""volatiles"", ""label"": ""Water Ice"", ""qty"": 10, ""movable_qty"": 10, ""unit"": ""t"", ""mass_kg"": 10000 }}
                        ]
                    }}
                }},
                ""locker"": {{
                    ""open"": true,
                    ""venue"": ""ceres"",
                    ""mass_kg"": 10000,
                    ""mass_limit_kg"": 20000,
                    ""volume_l"": 14000,
                    ""volume_limit_l"": 40000,
                    ""rate_minor"": 1000,
                    ""rate_text"": ""10.00cr"",
                    ""arrears_minor"": {arrearsMinor},
                    ""arrears_text"": ""{arrearsMinor / 100.0:0.00}cr"",
                    ""items"": [
                        {{ ""good"": ""metals"", ""label"": ""Refined Metals"", ""qty"": 10, ""movable_qty"": 10, ""unit"": ""t"", ""mass_kg"": 10000 }}
                    ]
                }},
                ""market_bulletins"": {{
                    ""published_ic_day"": 40,
                    ""by_good"": {{
                        ""metals"": [
                            {{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 28000, ""best_bid_qty"": 40, ""is_current_port"": false }}
                        ],
                        ""volatiles"": [
                            {{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 9000, ""best_bid_qty"": 40, ""is_current_port"": false }}
                        ]
                    }}
                }}
            }}"));
            return trade.Charted();
        }

        [Test]
        public void Parsers_ComputeCargoLiquidationStrategiesAndLockerRentBreakEven()
        {
            var trade = BuildTradeFixture(0L);
            var liq = TacSimEconomyParsers.BuildCargoLiquidationPlan(trade);
            Assert.AreEqual(3, liq.Rows.Count);

            var oreRow = liq.Rows.Find(r => r.GoodId == "metal_ore");
            Assert.IsNotNull(oreRow);
            Assert.AreEqual("sell_local", oreRow.BestAction);
            Assert.AreEqual(2, oreRow.RefineBatches);
            Assert.AreEqual(224000L, oreRow.RefinedValueMinor);
            Assert.AreEqual("+market/sell 1101=20", oreRow.SellLocalCommand);
            Assert.AreEqual("+works/quote metals 2", oreRow.RefineQuoteCommand);

            var metRow = liq.Rows.Find(r => r.GoodId == "metals");
            Assert.IsNotNull(metRow);
            Assert.AreEqual(10, metRow.LockerQty);
            Assert.AreEqual("haul_remote", metRow.BestAction);
            Assert.AreEqual(80000L, metRow.HaulUpliftMinor);
            Assert.AreEqual("+ship/plan stickney", metRow.PlotHaulCommand);
            Assert.AreEqual(string.Empty, metRow.SellLocalCommand); // a sale takes from the hold, and all 10t are in the locker

            var volRow = liq.Rows.Find(r => r.GoodId == "volatiles");
            Assert.IsNotNull(volRow);
            Assert.AreEqual("sell_local", volRow.BestAction);
            Assert.AreEqual("+market/sell 1103=10", volRow.SellLocalCommand);

            var lk = TacSimEconomyParsers.BuildLockerEconomicsAdvisor(trade, liq);
            Assert.IsTrue(lk.IsOpen);
            Assert.AreEqual("healthy", lk.Status);
            Assert.AreEqual(50, lk.UtilizationPct);
            Assert.AreEqual("Mass", lk.BindingConstraint);
            Assert.AreEqual(1000L, lk.DailyRentMinor);
            Assert.AreEqual(80, lk.BreakEvenHoldDays);
            Assert.AreEqual("+locker", lk.CheckLockerCommand);
            Assert.IsEmpty(lk.OpenLockerCommand);

            var arrearsTrade = BuildTradeFixture(2500L);
            var arrearsLk = TacSimEconomyParsers.BuildLockerEconomicsAdvisor(arrearsTrade, liq);
            Assert.AreEqual("arrears", arrearsLk.Status);
            Assert.AreEqual("+debts", arrearsLk.CheckDebtsCommand);
        }

        [Test]
        public void EconomyPanels_DispatchesConfirmedCargoSellRefinePlotAndLockerActions()
        {
            var root = new GameObject("WaveOVRoot");
            try
            {
                var trade = BuildTradeFixture(2500L);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                Assert.IsNotNull(panels.LatestCargoLiquidation);
                Assert.IsNotNull(panels.LatestLockerEconomics);
                Assert.AreEqual(3, panels.LatestCargoLiquidation.Rows.Count);
                Assert.AreEqual("arrears", panels.LatestLockerEconomics.Status);

                int beforeSell = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_sell_local", "volatiles"));
                Assert.AreEqual(beforeSell, emitted.Count);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_sell_local", "volatiles"));
                Assert.AreEqual("+market/sell 1103=10", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_refine", "metal_ore"));
                Assert.AreEqual("+works/quote metals 2", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_plot_haul", "metals"));
                Assert.AreEqual("+ship/plan stickney", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("locker_check", string.Empty));
                Assert.AreEqual("+locker", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("locker_debts", string.Empty));
                Assert.AreEqual("+debts", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
