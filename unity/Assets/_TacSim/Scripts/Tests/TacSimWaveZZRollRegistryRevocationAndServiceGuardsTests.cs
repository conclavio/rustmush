using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZZ (PR 317 - Z-Series Finale): Registry License Term Revocation &amp; Active/Grace Fence + Closed Roll Capability Guard Validator.
    /// </summary>
    public sealed class TacSimWaveZZRollRegistryRevocationAndServiceGuardsTests
    {
        private static TacSimTradeAndShipState BuildWaveZZTradeFixture(string venue = "ceres")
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
        public void BuildRollRegistryRevocationFenceRulesAdvisor_ExposesCapabilityPhasesAndImmutableSorties()
        {
            var plan = TacSimEconomyParsers.BuildRollRegistryRevocationFenceRulesAdvisor(null);
            Assert.AreEqual("roll_registry_revocation_fence_rules_ready", plan.Status);
            Assert.AreEqual("roll.registry.revoke", plan.RevocationCapability);
            Assert.AreEqual("RegistryReview", plan.RequiredReason);
            Assert.AreEqual(2, plan.RevocableTermPhasesCount);
            Assert.IsTrue(plan.OldEvidenceAndCapturedSortiesStayImmutable);
            Assert.IsTrue(plan.NewTermRequiresNormalFreshAdmission);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void BuildRollClosedServiceGuardsRulesAdvisor_ExposesFourClosedBranchesAndOpaqueIntents()
        {
            var plan = TacSimEconomyParsers.BuildRollClosedServiceGuardsRulesAdvisor(null);
            Assert.AreEqual("roll_closed_service_guards_rules_ready", plan.Status);
            Assert.AreEqual("Capability", plan.GuardKind);
            Assert.AreEqual(4, plan.ClosedServiceBranchesCount);
            Assert.IsTrue(plan.EachBranchAcceptsOnlyOwnRetainedOpaqueIntent);
            Assert.IsTrue(plan.NoExtensibleValidatorListOrGenericBypass);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WaveZZCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZZPanelsTest");
            try
            {
                var trade = BuildWaveZZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRollRegistryRevocationFenceRules);
                Assert.AreEqual("roll_registry_revocation_fence_rules_ready", panels.LatestRollRegistryRevocationFenceRules.Status);
                Assert.IsNotNull(panels.LatestRollClosedServiceGuardsRules);
                Assert.AreEqual("roll_closed_service_guards_rules_ready", panels.LatestRollClosedServiceGuardsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rev_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rev_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rev_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_svg_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_svg_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_svg_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+coop",
                        "+credit",
                        "+minds",
                        "+market",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRollRegistryRevocationFenceRules);
                Assert.IsNull(panels.LatestRollClosedServiceGuardsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_rev_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_svg_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
