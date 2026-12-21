using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZB (PR 293): Declared Cadence Clocks &amp; Generation Fencing + Dual-Arm Mind License Holder &amp; Treasury Payer Scope.
    /// </summary>
    public sealed class TacSimWaveZBDeclaredCadenceAndMindHolderTests
    {
        private static TacSimTradeAndShipState BuildWaveZBTradeFixture(string venue = "ceres")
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
        public void BuildEconomyDeclaredCadenceRulesAdvisor_ExposesGenerationFencingAndBootRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyDeclaredCadenceRulesAdvisor(null);
            Assert.AreEqual("economy_declared_cadence_rules_ready", plan.Status);
            Assert.AreEqual("cadence.", plan.ClockIdPrefix);
            Assert.AreEqual(3, plan.ClockFailureModesCount);
            Assert.IsTrue(plan.RuntimeCreatedCadencesStayLegacy);
            Assert.IsTrue(plan.GenerationCheckedNeverRevision);
            Assert.IsTrue(plan.BootAdoptionNeverSilentlyRewritesRunningClock);
            Assert.IsTrue(plan.MissingClockReturnsUnavailableNeverZero);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BuildEconomyMindHolderScopeRulesAdvisor_ExposesDualArmHolderAndTreasuryScopeRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyMindHolderScopeRulesAdvisor(null);
            Assert.AreEqual("economy_mind_holder_scope_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.HolderArmsCount);
            Assert.AreEqual("roll.holder.org", plan.OrgActorCapability);
            Assert.AreEqual(20, plan.KeyPrefixWidthDigits);
            Assert.IsTrue(plan.CharacterSerializesAsBareNumberZeroMigration);
            Assert.IsTrue(plan.OrganizationHolderRequiresNonZeroActingCharacter);
            Assert.IsTrue(plan.PayerScopeMatchesPersonalUnscopedOrOrgActiveTreasury);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveZBCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZBPanelsTest");
            try
            {
                var trade = BuildWaveZBTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyDeclaredCadenceRules);
                Assert.AreEqual("economy_declared_cadence_rules_ready", panels.LatestEconomyDeclaredCadenceRules.Status);
                Assert.IsNotNull(panels.LatestEconomyMindHolderScopeRules);
                Assert.AreEqual("economy_mind_holder_scope_rules_ready", panels.LatestEconomyMindHolderScopeRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_dcl_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_dcl_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_dcl_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_hld_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_hld_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_hld_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+market",
                        "+minds",
                        "+coop",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyDeclaredCadenceRules);
                Assert.IsNull(panels.LatestEconomyMindHolderScopeRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_dcl_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_hld_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
