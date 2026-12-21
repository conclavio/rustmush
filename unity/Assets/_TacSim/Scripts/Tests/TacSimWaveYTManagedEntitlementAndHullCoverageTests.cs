using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YT (PR 285 Milestone): Closed Six-Recipient Entitlement Economics + Native Hull Coverage Owner Rules.
    /// </summary>
    public sealed class TacSimWaveYTManagedEntitlementAndHullCoverageTests
    {
        private static TacSimTradeAndShipState BuildWaveYTTradeFixture(string venue = "ceres")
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
        public void BuildEconomyManagedEntitlementRulesAdvisor_ExposesSixRecipientAndParentPermilleCaps()
        {
            var plan = TacSimEconomyParsers.BuildEconomyManagedEntitlementRulesAdvisor(null);
            Assert.AreEqual("economy_managed_entitlement_rules_ready", plan.Status);
            Assert.AreEqual("market.mind.entitlement.v1", plan.Namespace);
            Assert.AreEqual(6, plan.MaxPayouts);
            Assert.AreEqual(3, plan.MaxParentCuts);
            Assert.AreEqual(300, plan.MaxParentPermille);
            Assert.IsTrue(plan.RequestsCarryFactsNotAuthority);
            Assert.IsTrue(plan.PrivateOutputWrapperPreventsCrossFlowMisuse);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void BuildEconomyManagedCoverageRulesAdvisor_ExposesPinnedActionsAndPayloadCaps()
        {
            var plan = TacSimEconomyParsers.BuildEconomyManagedCoverageRulesAdvisor(null);
            Assert.AreEqual("economy_managed_coverage_rules_ready", plan.Status);
            Assert.AreEqual("tacsim.coverage.v1", plan.Namespace);
            Assert.AreEqual(3, plan.CoverageActionsCount);
            Assert.AreEqual(8192, plan.MaxSubjectBytes);
            Assert.AreEqual(4096, plan.MaxDecisionBytes);
            Assert.AreEqual(16384, plan.MaxContractBytes);
            Assert.AreEqual(8192, plan.MaxTitleBytes);
            Assert.AreEqual(32768, plan.MaxCorrelationBytes);
            Assert.AreEqual(65536, plan.MaxHistoryBytes);
            Assert.IsTrue(plan.ExactTacsimActionVersionPinningRequired);
            Assert.IsTrue(plan.RequestsAndReceiptsSupplyNoStandaloneAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+yard", plan.CheckYardCommand);
        }

        [Test]
        public void EconomyPanels_WaveYTCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYTPanelsTest");
            try
            {
                var trade = BuildWaveYTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyManagedEntitlementRules);
                Assert.AreEqual("economy_managed_entitlement_rules_ready", panels.LatestEconomyManagedEntitlementRules.Status);
                Assert.IsNotNull(panels.LatestEconomyManagedCoverageRules);
                Assert.AreEqual("economy_managed_coverage_rules_ready", panels.LatestEconomyManagedCoverageRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_ent_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_ent_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_ent_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cov_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cov_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cov_yard", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+market",
                        "+credit",
                        "+ship",
                        "+credit",
                        "+yard"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyManagedEntitlementRules);
                Assert.IsNull(panels.LatestEconomyManagedCoverageRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_ent_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_cov_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
