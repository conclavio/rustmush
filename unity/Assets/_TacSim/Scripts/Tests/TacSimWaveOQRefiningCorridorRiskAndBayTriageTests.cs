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
    /// Wave OQ: Live Refining Profit Analyzer ("Smelt vs Sell Raw"),
    /// Corridor Hazard-Adjusted Trade Advisor, & Bay Battle-Damage Triage Presets.
    /// </summary>
    public sealed class TacSimWaveOQRefiningCorridorRiskAndBayTriageTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 250000,
                ""balance_text"": ""2,500.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 30, ""unit_price_minor"": 10000, ""price_text"": ""100.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""carbon_ore"", ""good_label"": ""Carbon Ore"", ""available_qty"": 20, ""unit_price_minor"": 4000, ""price_text"": ""40.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 3, ""side"": ""bid"", ""good"": ""metal_ore"", ""good_label"": ""Metal Ore"", ""available_qty"": 50, ""unit_price_minor"": 3000, ""price_text"": ""30.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Foundry"" },
                    { ""id"": 4, ""side"": ""bid"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 40, ""unit_price_minor"": 11000, ""price_text"": ""110.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Foundry"" },
                    { ""id"": 5, ""side"": ""bid"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 20, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Yard"" }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 20000,
                        ""cargo_limit_kg"": 100000,
                        ""items"": [
                            { ""good"": ""metal_ore"", ""label"": ""Metal Ore"", ""qty"": 25, ""unit"": ""t"", ""mass_kg"": 25000 },
                            { ""good"": ""metals"", ""label"": ""Refined Metals"", ""qty"": 10, ""unit"": ""t"", ""mass_kg"": 10000 }
                        ]
                    }
                },
                ""locker"": {
                    ""open"": true,
                    ""venue"": ""ceres"",
                    ""items"": [
                        { ""good"": ""metal_ore"", ""label"": ""Metal Ore"", ""qty"": 5, ""unit"": ""t"", ""mass_kg"": 5000 }
                    ]
                },
                ""market_bulletins"": {
                    ""published_ic_day"": 40,
                    ""by_good"": {
                        ""metals"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 15000, ""best_bid_qty"": 40, ""is_current_port"": false }
                        ],
                        ""structural_alloys"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 22000, ""best_bid_qty"": 25, ""is_current_port"": false }
                        ]
                    }
                }
            }"));
            return trade.Charted();
        }

        [Test]
        public void Analyzers_ComputeRefiningMarginsCorridorRisksAndBayTriage()
        {
            var trade = BuildTradeFixture();

            var margins = TacSimEconomyParsers.AnalyzeRefiningMargins(trade);
            var metalsRow = margins.Find(r => r.RecipeId == "metals");
            Assert.IsNotNull(metalsRow);
            Assert.AreEqual(3, metalsRow.StowedBatches);
            Assert.AreEqual("ask_fee", metalsRow.Verdict);
            Assert.AreEqual(30000L, metalsRow.SmeltVsRawDeltaMinor);
            Assert.AreEqual("+works/quote metals 3", metalsRow.QuoteCommand);
            Assert.AreEqual("+works/order metals 3", metalsRow.OrderCommand);

            var opps = TacSimEconomyParsers.RankCorridorTradeOpportunities(trade, 6);
            Assert.GreaterOrEqual(opps.Count, 1);
            Assert.AreEqual("metals", opps[0].GoodId);
            Assert.AreEqual("ceres_stickney", opps[0].CorridorId);
            Assert.AreEqual("high", opps[0].RiskTier);
            Assert.AreEqual(25, opps[0].RecommendedQty);
            Assert.AreEqual(125000L, opps[0].TripProfitMinor);
            Assert.AreEqual("@corridor/rules ceres_stickney", opps[0].InspectCorridorCommand);
            Assert.AreEqual("+ship/plan stickney", opps[0].PlotRouteCommand);

            var bayReport = TacSimEconomyParsers.ParseBayLines(new[]
            {
                "Phoenix (#77) stands in a workshop.",
                "Condition: operational.",
                "armor hull  400.00cr  2h00",
                "mend reactor  650.00cr  3h30",
                "unjam autocannon  150.00cr  0h30",
                "rearm pdc  200.00cr  1h00",
                "replace sight  500.00cr  2h00",
                "The workshop has no visual sight, mark 1 in its stores; +market/list the yard, or bring one in the hold.",
                "all  10,900.00cr  9h00"
            });
            var triage = TacSimEconomyParsers.BuildBayTriagePlan(bayReport, 100000L, new[] { "hull", "reactor" });
            Assert.AreEqual(2, triage.Selected.JobCount);
            Assert.AreEqual(105000L, triage.Selected.EstimatedCostMinor);
            Assert.IsFalse(triage.Selected.Affordable);
            Assert.AreEqual(5000L, triage.Selected.ShortfallMinor);
            Assert.AreEqual("5h30", triage.Selected.EstimatedTimeText);
            Assert.AreEqual("1 without a part in the stores", triage.FullOverhaul.LeftOut);
            Assert.AreEqual(1, triage.FullOverhaul.MissingStorePartsCount);
            Assert.AreEqual(4, triage.FullOverhaul.JobCount);
            // The server's own total, with the sight at its list price.
            Assert.AreEqual(1090000L, TacSimEconomyParsers.BuildBayStripVsRepairPlan(bayReport, null).TotalRepairCostMinor);
            Assert.AreEqual("+bay/order #77=hull,reactor", triage.Selected.OrderCommand);
        }

        [Test]
        public void EconomyPanels_PicksAllTheBayJobsAndDispatchesRefiningAndCorridorActions()
        {
            var root = new GameObject("WaveOQRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Phoenix (#77) stands in a workshop.",
                    "Condition: operational.",
                    "armor hull  400.00cr  2h00",
                    "mend reactor  650.00cr  3h30",
                    "unjam autocannon  150.00cr  0h30"
                });

                foreach (var label in root.GetComponentsInChildren<UnityEngine.UI.Text>(true))
                    StringAssert.DoesNotMatch("^(?:FLIGHT|COMBAT) ", label.text, "Q-53-1: the client chooses no repair by the words of its name");
                Assert.IsTrue(panels.TriggerBayTriageForTests("all"));
                Assert.IsTrue(panels.BayTriageBudgetSnapshot.Contains("3 job(s)"));
                Assert.IsTrue(panels.TriggerBayTriageForTests("order_selected"));
                Assert.IsTrue(panels.TriggerBayTriageForTests("order_selected"));
                Assert.AreEqual("+bay/order #77=hull,reactor,autocannon", emitted[emitted.Count - 1]);

                panels.SetProfitAdvisorOpen(true);
                Assert.IsTrue(panels.IsProfitAdvisorOpen);
                Assert.GreaterOrEqual(panels.LatestRefiningMargins.Count, 5);
                Assert.GreaterOrEqual(panels.LatestCorridorTradeOpps.Count, 1);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("refine_quote", "metals"));
                Assert.AreEqual("+works/quote metals 3", emitted[emitted.Count - 1]);

                int beforeOrd = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("refine_order", "metals"));
                Assert.AreEqual(beforeOrd, emitted.Count);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("refine_order", "metals"));
                Assert.AreEqual("+works/order metals 3", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("corridor_rules", "metals:stickney"));
                Assert.AreEqual("@corridor/rules ceres_stickney", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("corridor_plot", "metals:stickney"));
                Assert.AreEqual("+ship/plan stickney", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
