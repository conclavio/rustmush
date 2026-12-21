using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YV (PR 287): Tactical Unit Arena Custody &amp; Void Restore + Trusted Sensor-Policy Ingress Rules.
    /// </summary>
    public sealed class TacSimWaveYVTacticsUnitCustodyAndSensorIngressTests
    {
        private static TacSimTradeAndShipState BuildWaveYVTradeFixture(string venue = "ceres")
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
        public void BuildTacticsUnitCustodyRulesAdvisor_ExposesArenaCustodyAndVoidRestoreRules()
        {
            var plan = TacSimEconomyParsers.BuildTacticsUnitCustodyRulesAdvisor(null);
            Assert.AreEqual("tactics_unit_custody_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.CustodyErrorVariantsCount);
            Assert.IsTrue(plan.SingleWriterArenaDuringMatch);
            Assert.IsTrue(plan.WholeUnitSnapshotRestoredOnVoid);
            Assert.IsTrue(plan.PlacementFrozenNotRevokedDuringMatch);
            Assert.IsTrue(plan.MarkersPersistAcrossServerBoot);
            Assert.IsTrue(plan.MatchCheckoutRefusesIcCustodiedHull);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckSortiePlansCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void BuildTacticsSensorPolicyIngressRulesAdvisor_ExposesSixFamiliesAndArmLimits()
        {
            var plan = TacSimEconomyParsers.BuildTacticsSensorPolicyIngressRulesAdvisor(null);
            Assert.AreEqual("tactics_sensor_policy_ingress_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.ObservationKindsCount);
            Assert.AreEqual(256, plan.MaxObservationsPerPass);
            Assert.AreEqual(16, plan.MaxIntentsPerArm);
            Assert.AreEqual(8192, plan.MaxSensorJobBytes);
            Assert.AreEqual(4096, plan.MaxSensorArmBytes);
            Assert.IsTrue(plan.TacticsIsSoleContactStateAuthority);
            Assert.IsTrue(plan.ArmingActionHoldsNoContactStateHandle);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckSortiePlansCommand);
        }

        [Test]
        public void EconomyPanels_WaveYVCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYVPanelsTest");
            try
            {
                var trade = BuildWaveYVTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsUnitCustodyRules);
                Assert.AreEqual("tactics_unit_custody_rules_ready", panels.LatestTacticsUnitCustodyRules.Status);
                Assert.IsNotNull(panels.LatestTacticsSensorPolicyIngressRules);
                Assert.AreEqual("tactics_sensor_policy_ingress_rules_ready", panels.LatestTacticsSensorPolicyIngressRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cst_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cst_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cst_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sen_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sen_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sen_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+sortie/plans",
                        "+ship",
                        "+tv",
                        "+chart",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsUnitCustodyRules);
                Assert.IsNull(panels.LatestTacticsSensorPolicyIngressRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_cst_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_sen_tv", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
