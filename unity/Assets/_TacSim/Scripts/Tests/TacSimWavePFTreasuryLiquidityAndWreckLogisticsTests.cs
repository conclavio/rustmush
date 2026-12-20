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
    /// Wave PF: Treasury Liquidity & Governance Action Advisor + Wreck Salvage Recovery Logistics Planner.
    /// </summary>
    public sealed class TacSimWavePFTreasuryLiquidityAndWreckLogisticsTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 1000000,
                ""balance_text"": ""10,000.00cr"",
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        private static readonly string[] TreasuryAndCustodyLines =
        {
            "#101 Operating Account cr = 25,000.00cr [Active] (approval rule)",
            "#102 Reserve Vault cr = 15,000.00cr [Active]",
            "#201 #101 10,000.00cr [held]",
            "#301 — requested by Maren, 1 approval(s) so far, account(s) #101",
            "#401 #101 -> #999 5,000.00cr [delinquent]",
            "#501 Ceres Vault — owner player [Active]"
        };

        private static readonly string[] WreckLines =
        {
            "Wreck #701 (in #55): endpoint 810 — @salvage/recover 701/810/<lot>=<endpoint>",
            "metals — 2 held reservation(s)"
        };

        [Test]
        public void BuildTreasuryLiquidityAdvisor_ComputesFreeCapitalAndPrioritizesDelinquentObligations()
        {
            var desk = TacSimEconomyParsers.ParseTreasuryGovernanceLines(TreasuryAndCustodyLines);
            var plan = TacSimEconomyParsers.BuildTreasuryLiquidityAdvisor(desk);

            Assert.AreEqual(2, plan.AccountCount);
            Assert.AreEqual(4000000L, plan.TotalTreasuryBalanceMinor);
            Assert.AreEqual(1, plan.ActiveHoldCount);
            Assert.AreEqual(1000000L, plan.TotalHeldCapitalMinor);
            Assert.AreEqual(3000000L, plan.FreeLiquidCapitalMinor);
            Assert.AreEqual(1, plan.ActionableApprovalCount);
            Assert.AreEqual(1, plan.DelinquentObligationCount);
            Assert.AreEqual("delinquent_obligation", plan.Status);
            Assert.AreEqual("@obligation/reinstate #401", plan.PriorityActionCommand);
            Assert.IsTrue(plan.PriorityRequiresConfirm);

            var approvalOnly = TacSimEconomyParsers.ParseTreasuryGovernanceLines(new[]
            {
                "#101 Operating Account cr = 25,000.00cr [Active] (approval rule)",
                "#301 — requested by Maren, 1 approval(s) so far, account(s) #101"
            });
            var apPlan = TacSimEconomyParsers.BuildTreasuryLiquidityAdvisor(approvalOnly);
            Assert.AreEqual("approval_waiting", apPlan.Status);
            Assert.AreEqual("@econ/approve #301", apPlan.PriorityActionCommand);
        }

        [Test]
        public void BuildWreckRecoveryLogisticsAdvisor_ResolvesDestinationVaultAndWreckLotCommands()
        {
            var wrkDesk = TacSimEconomyParsers.ParseWreckAndLedgerLines(WreckLines);
            var custodyDesk = TacSimEconomyParsers.ParseFleetCustodyLines(TreasuryAndCustodyLines);
            var plan = TacSimEconomyParsers.BuildWreckRecoveryLogisticsAdvisor(wrkDesk, custodyDesk, null);

            Assert.AreEqual(1, plan.WreckSiteCount);
            Assert.AreEqual(1, plan.ActivePoolCount);
            Assert.AreEqual("501", plan.RecommendedDestEndpointId);
            Assert.AreEqual("wrecks_available", plan.Status);
            Assert.AreEqual("@inv/show 501", plan.InspectDestPoolCommand);
            Assert.AreEqual("@inv/lots 810", plan.TopWreckListLotsCommand);
            Assert.AreEqual("@salvage/status", plan.RefreshWrecksCommand);
        }

        [Test]
        public void EconomyPanels_WavePFAdvisorEmitsTreasuryConfirmGuardAndWreckLogisticsActions()
        {
            var root = new GameObject("WavePFRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.History, TreasuryAndCustodyLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, WreckLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTreasuryLiquidity);
                Assert.AreEqual("delinquent_obligation", panels.LatestTreasuryLiquidity.Status);
                Assert.IsNotNull(panels.LatestWreckRecoveryLogistics);
                Assert.AreEqual("501", panels.LatestWreckRecoveryLogistics.RecommendedDestEndpointId);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("treasury_liq_accounts", string.Empty));
                Assert.AreEqual("@account/list", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("treasury_liq_approvals", string.Empty));
                Assert.AreEqual("@econ/approvals", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on reinstating delinquent obligation:
                int beforeReinstate = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("treasury_liq_priority", string.Empty));
                Assert.AreEqual(beforeReinstate, emitted.Count, "First click on priority reinstate must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("treasury_liq_priority", string.Empty));
                Assert.AreEqual("@obligation/reinstate #401", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_log_scan", string.Empty));
                Assert.AreEqual("@salvage/status", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_log_dest", string.Empty));
                Assert.AreEqual("@inv/show 501", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_log_lots", "701"));
                Assert.AreEqual("@inv/lots 810", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
