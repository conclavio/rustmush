using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZK (PR 302): Campaign Terminal Settlement &amp; Canon Fan-Out + Funded Loaner Recovery Pool &amp; Cooldown Caps.
    /// </summary>
    public sealed class TacSimWaveZKCampaignSettlementAndRecoveryPoolTests
    {
        private static TacSimTradeAndShipState BuildWaveZKTradeFixture(string venue = "ceres")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildCampaignTerminalSettlementRulesAdvisor_ExposesFrozenConsumersCanonKindsAndSecretScope()
        {
            var plan = TacSimEconomyParsers.BuildCampaignTerminalSettlementRulesAdvisor(null);
            Assert.AreEqual("campaign_terminal_settlement_rules_ready", plan.Status);
            Assert.AreEqual(5, plan.SettlementConsumersCount);
            Assert.AreEqual(3, plan.CanonResolutionKindsCount);
            Assert.AreEqual(256, plan.MaxSideContractScan);
            Assert.IsTrue(plan.RequiredConsumerSetFrozenOnceAtResolving);
            Assert.IsTrue(plan.AbandonedAndFailedNeverAttestContractsOrFlipFronts);
            Assert.IsTrue(plan.CovertVisibilityMapsToSecretCanonScope);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void BuildCampaignRecoveryPoolRulesAdvisor_ExposesLoanerQueueTtlCooldownAndWreckCaps()
        {
            var plan = TacSimEconomyParsers.BuildCampaignRecoveryPoolRulesAdvisor(null);
            Assert.AreEqual("campaign_recovery_pool_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.MaxRecoveryQueue);
            Assert.AreEqual(1, plan.MaxApplicationsPerPrincipal);
            Assert.AreEqual(64, plan.MaxRecoveryLossVisit);
            Assert.AreEqual(1024, plan.MaxCompensatedWrecks);
            Assert.AreEqual(8, plan.MaxRecoveryPerFire);
            Assert.AreEqual(64, plan.MaxRetainedRecoveryRecords);
            Assert.AreEqual(2419200, plan.RecoveryAcceptTtlSecs);
            Assert.AreEqual(1209600, plan.RecoveryCooldownSecs);
            Assert.IsTrue(plan.FundedNeverMintsQueuesAndPagesOnPoolExhaustion);
            Assert.IsTrue(plan.LowestObjIdOperationalHullDeterministicSelection);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
        }

        [Test]
        public void EconomyPanels_WaveZKCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZKPanelsTest");
            try
            {
                var trade = BuildWaveZKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCampaignTerminalSettlementRules);
                Assert.AreEqual("campaign_terminal_settlement_rules_ready", panels.LatestCampaignTerminalSettlementRules.Status);
                Assert.IsNotNull(panels.LatestCampaignRecoveryPoolRules);
                Assert.AreEqual("campaign_recovery_pool_rules_ready", panels.LatestCampaignRecoveryPoolRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_set_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_set_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_set_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_rec_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_rec_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_rec_salvage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+coop",
                        "+credit",
                        "+sortie/plans",
                        "+ship",
                        "+credit",
                        "+salvage"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCampaignTerminalSettlementRules);
                Assert.IsNull(panels.LatestCampaignRecoveryPoolRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_set_coop", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_rec_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
