using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave AAH (PR 325 Milestone): Propagation Sensor Policy Read Seam + Faction Region Control &amp; Contest Writes.
    /// </summary>
    public sealed class TacSimWaveAAHPropagationSensorPolicyAndFactionControlTests
    {
        private static TacSimTradeAndShipState BuildWaveAAHTradeFixture(string venue = "ceres")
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
        public void BuildPropagationSensorPolicyRulesAdvisor_ExposesReadSeamAndKernelIsolation()
        {
            var plan = TacSimEconomyParsers.BuildPropagationSensorPolicyRulesAdvisor(null);
            Assert.AreEqual("propagation_sensor_policy_rules_ready", plan.Status);
            Assert.IsFalse(plan.HoldsContactStateHandle);
            Assert.IsTrue(plan.KernelBlocksCrossOwnerWrites);
            Assert.IsTrue(plan.InjectedWithoutTacticsPropagationEdge);
            Assert.IsTrue(plan.UsesScratchStoreCloneForPureRead);
            Assert.IsTrue(plan.RespectsMaxObservationsPerPassCap);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void BuildFactionControlWriteRulesAdvisor_ExposesExclusiveDeFactoAndContestBounds()
        {
            var plan = TacSimEconomyParsers.BuildFactionControlWriteRulesAdvisor(null);
            Assert.AreEqual("faction_control_write_rules_ready", plan.Status);
            Assert.IsTrue(plan.DeFactoIsExclusivePerRegion);
            Assert.AreEqual(3, plan.PluralHoldKindsCount);
            Assert.AreEqual(4096, plan.MaxFactionsCap);
            Assert.AreEqual(1, plan.DefaultHoldStrength);
            Assert.IsTrue(plan.PreservesSinceIcOnRepeatedHoldWrite);
            Assert.IsTrue(plan.ContestControlNonTogglingAndRefusesSelfContest);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WaveAAHCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveAAHPanelsTest");
            try
            {
                var trade = BuildWaveAAHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPropagationSensorPolicyRules);
                Assert.AreEqual("propagation_sensor_policy_rules_ready", panels.LatestPropagationSensorPolicyRules.Status);
                Assert.IsNotNull(panels.LatestFactionControlWriteRules);
                Assert.AreEqual("faction_control_write_rules_ready", panels.LatestFactionControlWriteRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_pol_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_pol_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_pol_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_ctl_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_ctl_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fac_ctl_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relayfleet",
                        "+relaypair",
                        "+chart",
                        "+chart",
                        "+coop",
                        "+market"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPropagationSensorPolicyRules);
                Assert.IsNull(panels.LatestFactionControlWriteRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_pol_fleet", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("fac_ctl_chart", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
