using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XT (PR 259): Multimodal MobilityProfile + Trusted Sensor-Policy Ingress.
    /// </summary>
    public sealed class TacSimWaveXTMobilityProfileAndSensorIngressTests
    {
        private static TacSimTradeAndShipState BuildWaveXTTradeFixture(string venue = "ceres")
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
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""corvette"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void TacticsMobilityProfileRulesAdvisor_Exposes64BIds4MediaAndClockResolvedSwitching()
        {
            var plan = TacSimEconomyParsers.BuildTacticsMobilityProfileRulesAdvisor(BuildWaveXTTradeFixture());

            Assert.AreEqual("tactics_mobility_profile_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.MobilityIdMaxBytes);
            Assert.AreEqual(4, plan.PhysicalMediaCount);
            Assert.AreEqual(2, plan.ModeStatesCount);
            Assert.IsTrue(plan.NominalSpeedUsesIntegerCmPerSec);
            Assert.IsTrue(plan.EffectiveModeIsNoneMidSwitchUntilReadyAt);
            Assert.IsTrue(plan.WireInputMustAlreadyBeCanonicalAsciiLowercase);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+chart/ground", plan.CheckChartCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void TacticsSensorIngressRulesAdvisor_Exposes16Intents256PassCapAnd6DisjointSources()
        {
            var plan = TacSimEconomyParsers.BuildTacticsSensorIngressRulesAdvisor(BuildWaveXTTradeFixture());

            Assert.AreEqual("tactics_sensor_policy_ingress_rules_ready", plan.Status);
            Assert.AreEqual(16, plan.MaxIntentsPerArm);
            Assert.AreEqual(256, plan.MaxObservationsPerPass);
            Assert.AreEqual(8192, plan.MaxSensorJobBytes);
            Assert.AreEqual(6, plan.DisjointScheduleSourcesCount);
            Assert.IsTrue(plan.ArmActionHoldsNoContactStateHandle);
            Assert.IsTrue(plan.RefusesPastCapNeverSilentlyTruncates);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+chart/ground", plan.CheckChartCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXTButtonsAndResetsState()
        {
            var root = new GameObject("WaveXTRoot");
            try
            {
                var trade = BuildWaveXTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsMobilityProfileRules);
                Assert.AreEqual("tactics_mobility_profile_rules_ready", panels.LatestTacticsMobilityProfileRules.Status);
                Assert.IsNotNull(panels.LatestTacticsSensorIngressRules);
                Assert.AreEqual("tactics_sensor_policy_ingress_rules_ready", panels.LatestTacticsSensorIngressRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_mob_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_mob_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_mob_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sns_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sns_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sns_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+chart/ground",
                        "+sortie/plans",
                        "+chart/ground",
                        "+tv",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsMobilityProfileRules);
                Assert.IsNull(panels.LatestTacticsSensorIngressRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_mob_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_sns_chart", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
