using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave AAE (PR 322): Propagation Domain Detection &amp; Delivery Pass Bounds + Private Dependent Mind Filing &amp; Saved-Parent Fence.
    /// </summary>
    public sealed class TacSimWaveAAEPropagationDomainPassesAndDependentFilingFenceTests
    {
        private static TacSimTradeAndShipState BuildWaveAAETradeFixture(string venue = "ceres")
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
        public void BuildPropagationDomainPassesRulesAdvisor_ExposesPassBoundsAndArenaExclusion()
        {
            var plan = TacSimEconomyParsers.BuildPropagationDomainPassesRulesAdvisor(null);
            Assert.AreEqual("propagation_domain_passes_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.MaxEnvelopesPerPass);
            Assert.AreEqual(32, plan.MaxObserversPerPass);
            Assert.AreEqual(32, plan.MaxSubjectsPerObserver);
            Assert.AreEqual(1024, plan.MaxDetectionVisits);
            Assert.AreEqual(64, plan.MaxReapPerPass);
            Assert.AreEqual(10, plan.RefreshAfterSecs);
            Assert.AreEqual(12, plan.DefaultSignature);
            Assert.IsTrue(plan.ExcludesArenaCustodyUnitsAndPayloadFromReports);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void BuildRollDependentFilingFenceRulesAdvisor_ExposesActionAndActiveGraceFence()
        {
            var plan = TacSimEconomyParsers.BuildRollDependentFilingFenceRulesAdvisor(null);
            Assert.AreEqual("roll_dependent_filing_fence_rules_ready", plan.Status);
            Assert.AreEqual("dependent_initial_filing", plan.ActionId);
            Assert.AreEqual("dependent_filing_parent", plan.OwnerReadId);
            Assert.AreEqual(2, plan.PermittedFormsCount);
            Assert.IsFalse(plan.SalesEnabledOnPrivateFiling);
            Assert.IsTrue(plan.FenceRequiresActiveOrGraceWindowAndFreshParentGrant);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveAAECards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveAAEPanelsTest");
            try
            {
                var trade = BuildWaveAAETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPropagationDomainPassesRules);
                Assert.AreEqual("propagation_domain_passes_rules_ready", panels.LatestPropagationDomainPassesRules.Status);
                Assert.IsNotNull(panels.LatestRollDependentFilingFenceRules);
                Assert.AreEqual("roll_dependent_filing_fence_rules_ready", panels.LatestRollDependentFilingFenceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_pas_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_pas_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_pas_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_dpf_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_dpf_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_dpf_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relayfleet",
                        "+relaypair",
                        "+chart",
                        "+minds",
                        "+market",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPropagationDomainPassesRules);
                Assert.IsNull(panels.LatestRollDependentFilingFenceRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_pas_fleet", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_dpf_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
