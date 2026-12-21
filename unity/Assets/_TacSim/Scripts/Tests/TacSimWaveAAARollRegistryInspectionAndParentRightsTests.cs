using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave AAA (PR 318 - AAA-Series Launch): Registry Hull Inspection &amp; Five Disjoint Capabilities + Dependent Parent Rights &amp; Bounded Child Windows.
    /// </summary>
    public sealed class TacSimWaveAAARollRegistryInspectionAndParentRightsTests
    {
        private static TacSimTradeAndShipState BuildWaveAAATradeFixture(string venue = "ceres")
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
        public void BuildRollRegistryInspectionCapabilitiesRulesAdvisor_ExposesFiveDisjointCapsAndReadOnlyWrite()
        {
            var plan = TacSimEconomyParsers.BuildRollRegistryInspectionCapabilitiesRulesAdvisor(null);
            Assert.AreEqual("roll_registry_inspection_capabilities_rules_ready", plan.Status);
            Assert.AreEqual(5, plan.DistinctCapabilitiesCount);
            Assert.AreEqual("tacsim", plan.ActionOwner);
            Assert.AreEqual("roll_registry_inspections", plan.InspectionFamily);
            Assert.AreEqual("roll_mind_claims", plan.ClaimFamily);
            Assert.IsTrue(plan.InspectionIsReadOnlyOneWriteNeverSeizesOrRevokes);
            Assert.IsTrue(plan.NoRegistryCapabilityImpliesAnyOther);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildRollDependentParentRightsRulesAdvisor_ExposesPaidSafetyAndBoundedChildWindows()
        {
            var plan = TacSimEconomyParsers.BuildRollDependentParentRightsRulesAdvisor(null);
            Assert.AreEqual("roll_dependent_parent_rights_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.ParentOperationsCount);
            Assert.AreEqual(3, plan.ParentRightsArmsCount);
            Assert.IsTrue(plan.ExistingPaidCustomerAccessSurvivesIssuerParentLoss);
            Assert.IsTrue(plan.ChildWindowBoundedByParentTermAndGraceEnds);
            Assert.IsTrue(plan.IssuingDuringParentGraceNeverFabricatesActiveTerm);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveAAACards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveAAAPanelsTest");
            try
            {
                var trade = BuildWaveAAATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRollRegistryInspectionCapabilitiesRules);
                Assert.AreEqual("roll_registry_inspection_capabilities_rules_ready", panels.LatestRollRegistryInspectionCapabilitiesRules.Status);
                Assert.IsNotNull(panels.LatestRollDependentParentRightsRules);
                Assert.AreEqual("roll_dependent_parent_rights_rules_ready", panels.LatestRollDependentParentRightsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_ins_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_ins_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_ins_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rgt_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rgt_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rgt_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+minds",
                        "+coop",
                        "+minds",
                        "+market",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRollRegistryInspectionCapabilitiesRules);
                Assert.IsNull(panels.LatestRollDependentParentRightsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_ins_ship", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_rgt_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
