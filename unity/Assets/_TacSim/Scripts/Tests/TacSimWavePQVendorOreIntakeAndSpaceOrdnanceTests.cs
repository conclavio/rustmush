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
    /// Wave PQ: Vendor Mill Ore Intake Saturation Tracker + Space Hull Ordnance & Defensive Screen Readiness Planner.
    /// </summary>
    public sealed class TacSimWavePQVendorOreIntakeAndSpaceOrdnanceTests
    {
        private static TacSimTradeAndShipState BuildWavePQTradeFixture(string unit = "dray_p")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 900000,
                ""balance_text"": ""9,000.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 50, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""carbon_ore"", ""available_qty"": 50, ""unit_price_minor"": 5000, ""price_text"": ""50.00cr"", ""funded"": true },
                    { ""id"": 3, ""side"": ""ask"", ""good"": ""volatiles"", ""available_qty"": 50, ""unit_price_minor"": 10000, ""price_text"": ""100.00cr"", ""funded"": true },
                    { ""id"": 4, ""side"": ""ask"", ""good"": ""pd_box"", ""available_qty"": 50, ""unit_price_minor"": 25000, ""price_text"": ""250.00cr"", ""funded"": true },
                    { ""id"": 10, ""side"": ""bid"", ""good"": ""metal_ore"", ""available_qty"": 20, ""unit_price_minor"": 7000, ""price_text"": ""70.00cr"", ""funded"": true },
                    { ""id"": 11, ""side"": ""bid"", ""good"": ""ice_ore"", ""available_qty"": 200, ""unit_price_minor"": 3500, ""price_text"": ""35.00cr"", ""funded"": true },
                    { ""id"": 12, ""side"": ""bid"", ""good"": ""carbon_ore"", ""available_qty"": 100, ""unit_price_minor"": 5000, ""price_text"": ""50.00cr"", ""funded"": true },
                    { ""id"": 13, ""side"": ""bid"", ""good"": ""strategic_ore"", ""available_qty"": 2, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""funded"": true },
                    { ""id"": 14, ""side"": ""bid"", ""good"": ""metals"", ""available_qty"": 100, ""unit_price_minor"": 22000, ""price_text"": ""220.00cr"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Vanguard"",
                    ""unit"": ""tacsim.unit.UNIT"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 50240,
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": 25360,
                        ""cargo_limit_l"": 80000,
                        ""items"": [
                            { ""good"": ""metal_ore"", ""label"": ""Metal Ore"", ""qty"": 50, ""unit"": ""t"" },
                            { ""good"": ""pd_box"", ""label"": ""PD Rotary Boxes"", ""qty"": 3, ""unit"": ""box"" }
                        ]
                    }
                }
            }".Replace("UNIT", unit)));
            return trade;
        }

        [Test]
        public void BuildVendorOreIntakeSaturationAdvisor_DetectsOverflowTightQuotasAndWorksPremium()
        {
            var trade = BuildWavePQTradeFixture();
            var intake = TacSimEconomyParsers.BuildVendorOreIntakeSaturationAdvisor(trade);

            Assert.AreEqual(4, intake.Rows.Count);
            Assert.AreEqual("overflow_blocked", intake.Status);
            Assert.AreEqual(1, intake.OverflowCount);
            Assert.AreEqual(1, intake.SaturatedCount);
            Assert.AreEqual(30, intake.TotalOverflowTonnes);
            Assert.IsNotNull(intake.TopAttentionRow);
            Assert.AreEqual("metal_ore", intake.TopAttentionRow.OreSlug);
            Assert.AreEqual(20, intake.TopAttentionRow.DumpableNowQty);
            Assert.AreEqual(30, intake.TopAttentionRow.OverflowQty);
            Assert.AreEqual(1, intake.TopAttentionRow.DaysWaitForOverflow);
            Assert.AreEqual(8800L, intake.TopAttentionRow.WorksRefinedValuePerOreMinor);
            Assert.AreEqual(1800L, intake.TopAttentionRow.RefinePremiumPerOreMinor);
            Assert.AreEqual("+works/quote metals", intake.TopAttentionRow.WorksQuoteCommand);
            Assert.AreEqual("+market/vendors", intake.CheckVendorsCommand);
        }

        [Test]
        public void BuildSpaceOrdnanceReadinessAdvisor_ComputesReloadCostWorksSavingsAndScreenPosture()
        {
            var trade = BuildWavePQTradeFixture();
            var dray = TacSimEconomyParsers.BuildSpaceOrdnanceReadinessAdvisor(trade);

            Assert.AreEqual("dray_p", dray.FitId);
            Assert.AreEqual(4000, dray.PdcRoundsCap);
            Assert.IsFalse(dray.ScreenStopsLoneSalvoDefault);
            Assert.AreEqual("restock_needed", dray.Status);
            Assert.AreEqual(1, dray.Lines.Count);
            Assert.AreEqual("pd_box", dray.Lines[0].GoodSlug);
            Assert.AreEqual(5, dray.Lines[0].MissingUnits);
            Assert.AreEqual(125000L, dray.MissingReloadBuyCostMinor);
            Assert.AreEqual(55000L, dray.Lines[0].WorksBatchInputMinor);
            Assert.AreEqual(600000L, dray.Lines[0].WorksBatchMarketValueMinor);
            Assert.AreEqual(545000L, dray.Lines[0].WorksBatchSavingsMinor);
            Assert.AreEqual("+market/buy pd_box 5", dray.TopBuyPreviewCommand);
            Assert.AreEqual("+works/quote pd_box", dray.TopCraftQuoteCommand);

            var corv = TacSimEconomyParsers.BuildSpaceOrdnanceReadinessAdvisor(BuildWavePQTradeFixture("corvette"));
            Assert.AreEqual("corvette", corv.FitId);
            Assert.IsTrue(corv.ScreenStopsLoneSalvoDefault);
            Assert.AreEqual(3, corv.Lines.Count);
            Assert.AreEqual(4940000L, corv.FullReloadBuyCostMinor);
            Assert.AreEqual("+market/buy torpedo 8", corv.TopBuyPreviewCommand);
            Assert.AreEqual("+works/quote torpedo", corv.TopCraftQuoteCommand);
        }

        [Test]
        public void EconomyPanels_WavePQOreIntakeAndSpaceOrdnanceButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePQRoot");
            try
            {
                var trade = BuildWavePQTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestVendorOreIntake);
                Assert.AreEqual("overflow_blocked", panels.LatestVendorOreIntake.Status);
                Assert.IsNotNull(panels.LatestSpaceOrdnanceReadiness);
                Assert.AreEqual("restock_needed", panels.LatestSpaceOrdnanceReadiness.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ore_intake_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ore_intake_depth", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ore_intake_refine", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_ord_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_ord_buy", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_ord_craft", string.Empty));

                Assert.Contains("+market/vendors", emitted);
                Assert.Contains("+market/depth tacsim:metal_ore", emitted);
                Assert.Contains("+works/quote metals", emitted);
                Assert.Contains("+bay ship", emitted);
                Assert.Contains("+market/buy pd_box 5", emitted);
                Assert.Contains("+works/quote pd_box", emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestVendorOreIntake);
                Assert.IsNull(panels.LatestSpaceOrdnanceReadiness);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
