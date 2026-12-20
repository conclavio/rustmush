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
    /// Wave PE: Mind License & AI Fleet Operating Economics + Active Contract & Escort Risk Advisor.
    /// </summary>
    public sealed class TacSimWavePEMindLicenseAndContractRiskTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 600000,
                ""balance_text"": ""6,000.00cr"",
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        private static readonly string[] MindRenewalLines =
        {
            "Your mind licenses:",
            "license 77  pilot-alpha  Pilot Alpha  sealed  active",
            "License 77 renews for 4,000.00cr (30+7 IC days); the offer is open 18 more IC hours."
        };

        private static readonly string[] MindEscrowLines =
        {
            "Purchases waiting:",
            "listing ab12cd34 paid into escrow: claim with +minds/buy/complete ab12cd34"
        };

        private static readonly string[] ActiveHaulLines =
        {
            "Your hauls:",
            "#501 20 structural_alloys on hire from Ceres to Stickney: loaded, ready to sail"
        };

        private static readonly string[] CorridorInterdictedLines =
        {
            "Corridor ceres_stickney: interdicted.",
            "leg 1: hazard 4, interdiction 3 — crossing this boundary raises an interception"
        };

        [Test]
        public void BuildMindLicenseEconomicsAdvisor_TracksUrgentRenewalsAndWaitingEscrows()
        {
            var trade = BuildTradeFixture();
            var renewDesk = TacSimEconomyParsers.ParseMindMarketLines(MindRenewalLines);
            var plan = TacSimEconomyParsers.BuildMindLicenseEconomicsAdvisor(renewDesk, trade, null);

            Assert.AreEqual(1, plan.HoldingsCount);
            Assert.AreEqual("renewal_urgent", plan.Status);
            Assert.AreEqual("77", plan.RenewalLicenseId);
            Assert.AreEqual(18, plan.RenewalHoursLeft);
            Assert.AreEqual(400000L, plan.RenewalCostMinor);
            Assert.IsTrue(plan.RenewalAffordable);
            Assert.AreEqual("+minds/renew/pay 77", plan.PriorityActionCommand);
            Assert.IsTrue(plan.PriorityRequiresConfirm);

            var escrowDesk = TacSimEconomyParsers.ParseMindMarketLines(MindEscrowLines);
            var escPlan = TacSimEconomyParsers.BuildMindLicenseEconomicsAdvisor(escrowDesk, trade, null);
            Assert.AreEqual("escrow_waiting", escPlan.Status);
            Assert.AreEqual(1, escPlan.WaitingEscrowCount);
            Assert.AreEqual("+minds/buy/complete ab12cd34", escPlan.PriorityActionCommand);
        }

        [Test]
        public void BuildActiveContractPortfolioAdvisor_FlagsUnescortedHaulsOnInterdictedCorridor()
        {
            var contracts = TacSimEconomyParsers.ParseActiveContractsLines(ActiveHaulLines);
            var corridor = TacSimEconomyParsers.ParseCorridorAtlasAndClockLines(CorridorInterdictedLines);
            var plan = TacSimEconomyParsers.BuildActiveContractPortfolioAdvisor(contracts, corridor);

            Assert.AreEqual(1, plan.TotalActiveCount);
            Assert.AreEqual(1, plan.HaulCount);
            Assert.AreEqual(0, plan.EscortCount);
            Assert.IsTrue(plan.CorridorInterdicted);
            Assert.IsTrue(plan.UnescortedHaulRisk);
            Assert.AreEqual("unescorted_interdicted", plan.Status);
            Assert.AreEqual("+market/jobs escort", plan.FindEscortsCommand);
            Assert.AreEqual("@corridor/rules ceres_stickney", plan.InspectCorridorRulesCommand);
        }

        [Test]
        public void EconomyPanels_WavePEAdvisorEmitsMindRenewalConfirmGuardAndContractRiskActions()
        {
            var root = new GameObject("WavePERoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Jobs, ActiveHaulLines);
                var combinedInd = new List<string>(MindRenewalLines);
                combinedInd.AddRange(CorridorInterdictedLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, combinedInd);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindLicenseEconomics);
                Assert.AreEqual("renewal_urgent", panels.LatestMindLicenseEconomics.Status);
                Assert.IsNotNull(panels.LatestActiveContractPortfolio);
                Assert.IsTrue(panels.LatestActiveContractPortfolio.UnescortedHaulRisk);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_econ_holdings", string.Empty));
                Assert.AreEqual("+minds/holdings", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_econ_browse", string.Empty));
                Assert.AreEqual("+minds", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on paying mind renewal:
                int beforePay = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_econ_priority", string.Empty));
                Assert.AreEqual(beforePay, emitted.Count, "First click on renewal pay must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_econ_priority", string.Empty));
                Assert.AreEqual("+minds/renew/pay 77", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("contract_port_find_escort", string.Empty));
                Assert.AreEqual("+market/jobs escort", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("contract_port_rules", string.Empty));
                Assert.AreEqual("@corridor/rules ceres_stickney", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
