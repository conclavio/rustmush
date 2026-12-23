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
    /// Wave OZ: Facility Capacity & Work-Order Margin Router + Salvage Claims & Restored Hull Deal Advisor.
    /// </summary>
    public sealed class TacSimWaveOZFacilityRouterAndSalvageDealTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 6000000,
                ""balance_text"": ""60,000.00cr"",
                ""listings"": [
                    { ""id"": 1501, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 200, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1502, ""side"": ""ask"", ""good"": ""industrial_parts"", ""good_label"": ""Industrial Parts"", ""available_qty"": 100, ""unit_price_minor"": 45000, ""price_text"": ""450.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        private static readonly string[] FacilityEchoLines =
        {
            "Facility #41: 4 slots (0 available)",
            "Facility #41: customers public, margin 20 per mille; policy revision 1.",
            "Facility #42: 6 slots (3 available)",
            "Facility #42: customers public, margin 80 per mille; policy revision 2.",
            "Facility #43: 4 slots (2 available)",
            "Facility #43: customers public, margin 35 per mille; policy revision 1.",
            "wo#1111222233334444: AwaitingDelivery at facility #43, quantity 2.",
            "wo#5555666677778888: Draft at facility #42, quantity 1."
        };

        private static readonly string[] SalvageEchoLines =
        {
            "#901 the Prospector Alpha — recovered at Kerwan, in the Phoenix's bay; unfiled; salvor.",
            "#902 the Line Tank Bravo — recovered at Stickney, in the Phoenix's bay; filed as contract #88, open 12h, 1 contest(s); salvor.",
            "Hulls for sale by the recovery houses:",
            "#950 Dray Freighter, restored by Ceres Recovery at Ceres: 50,000.00cr.",
            "#951 Escort Mk1, restored by Ceres Recovery at Ceres: 2,500.00cr."
        };

        [Test]
        public void BuildFacilityWorkOrderRouter_RanksOpenLowestMarginFacilityAndDeliverPriority()
        {
            var desk = TacSimEconomyParsers.ParseFacilityWorkOrderLines(FacilityEchoLines);
            var plan = TacSimEconomyParsers.BuildFacilityWorkOrderRouter(desk);

            Assert.AreEqual(3, plan.FacilityCount);
            Assert.AreEqual(14, plan.TotalSlots);
            Assert.AreEqual(5, plan.AvailableSlots);
            Assert.AreEqual("43", plan.BestFacilityId);
            Assert.AreEqual(35, plan.BestFacilityMarginPermille);
            Assert.AreEqual(1, plan.ReadyWorkOrderCount);
            Assert.AreEqual(1, plan.DraftWorkOrderCount);
            Assert.AreEqual("@wo/deliver wo#1111222233334444", plan.PriorityActionCommand);
            Assert.IsFalse(plan.PriorityRequiresConfirm);
        }

        [Test]
        public void BuildSalvagePortfolioAdvisor_PrioritizesUnfiledClaimsAndIdentifiesBargainRestoredHulls()
        {
            var salvageDesk = TacSimEconomyParsers.ParseSalvageDeskLines(SalvageEchoLines);
            var trade = BuildTradeFixture();
            var plan = TacSimEconomyParsers.BuildSalvagePortfolioAdvisor(salvageDesk, trade);

            Assert.AreEqual(2, plan.ClaimCount);
            Assert.AreEqual(1, plan.UnfiledClaimCount);
            Assert.AreEqual(1, plan.ContestedClaimCount);
            Assert.AreEqual("#901", plan.Claims[0].HullRef);
            Assert.AreEqual("+salvage/claim #901", plan.Claims[0].ClaimCommand);
            Assert.AreEqual("+hull/box #901", plan.Claims[0].BlackBoxCommand);

            // Dray BOM: 163*400cr + 55*450cr = 89,950cr vs 50,000cr -> bargain (+39,950cr savings)
            Assert.AreEqual(2, plan.ForSaleCount);
            Assert.AreEqual(2, plan.AffordableDealCount);
            var dray = plan.ForSaleDeals.Find(d => d.HullRef == "#950");
            Assert.IsNotNull(dray);
            Assert.AreEqual("dray", dray.MatchedYardRecipeId);
            Assert.AreEqual(8995000L, dray.EstNewBuildMaterialMinor);
            Assert.AreEqual(3995000L, dray.SavingsVsNewBuildMinor);
            Assert.AreEqual("bargain", dray.DealVerdict);
            Assert.IsTrue(dray.AffordableNow);
            Assert.AreEqual("+salvage/buy #950", dray.PreviewCommand);
            Assert.AreEqual("+salvage/buy #950 go", dray.BuyCommand);
        }

        [Test]
        public void EconomyPanels_WaveOZAdvisorEmitsFacilityAndSalvageActionsWithTwoClickBuyGuard()
        {
            var root = new GameObject("WaveOZRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Jobs, SalvageEchoLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, FacilityEchoLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFacilityWorkOrderRouter);
                Assert.AreEqual("43", panels.LatestFacilityWorkOrderRouter.BestFacilityId);
                Assert.IsNotNull(panels.LatestSalvagePortfolioAdvisor);
                Assert.AreEqual(1, panels.LatestSalvagePortfolioAdvisor.UnfiledClaimCount);
                Assert.AreEqual(2, panels.LatestSalvagePortfolioAdvisor.ForSaleCount);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_list", string.Empty));
                Assert.AreEqual("@facility/list", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wo_list", string.Empty));
                Assert.AreEqual("@wo/list", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_priority", string.Empty));
                Assert.AreEqual("@wo/deliver wo#1111222233334444", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_show", "43"));
                Assert.AreEqual("@facility/show 43", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_claim_file", "#901"));
                Assert.AreEqual("+salvage/claim #901", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_claim_box", "#901"));
                Assert.AreEqual("+hull/box #901", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_hull_preview", "#950"));
                Assert.AreEqual("+salvage/buy #950", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on buying a restored hull:
                int countBeforeBuy = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_hull_buy", "#950"));
                Assert.AreEqual(countBeforeBuy, emitted.Count, "First click on BUY HULL must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_hull_buy", "#950"));
                Assert.AreEqual("+salvage/buy #950 go", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
