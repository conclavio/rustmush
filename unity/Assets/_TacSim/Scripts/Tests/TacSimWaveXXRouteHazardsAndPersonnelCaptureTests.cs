using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XX (PR 263): Route Leg Hazards &amp; Zero-Leg Ban + Prepared Personnel Capture Facts.
    /// </summary>
    public sealed class TacSimWaveXXRouteHazardsAndPersonnelCaptureTests
    {
        private static TacSimTradeAndShipState BuildWaveXXTradeFixture(string venue = "ceres")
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
        public void SimRouteLegHazardsRulesAdvisor_Exposes32LegsHazardBandsAndZeroLegBan()
        {
            var plan = TacSimEconomyParsers.BuildSimRouteLegHazardsRulesAdvisor(BuildWaveXXTradeFixture());

            Assert.AreEqual("sim_route_leg_hazards_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxLegsPerRoute);
            Assert.AreEqual(30, plan.DefaultTravelSecsPerLeg);
            Assert.AreEqual(5, plan.MaxHazardBand);
            Assert.AreEqual(1000, plan.NominalThrustPermille);
            Assert.IsTrue(plan.ZeroSecondLegRefusedNoInstantRelocation);
            Assert.IsTrue(plan.OverCapLegsAndHazardBandsRefusedNeverClamped);
            Assert.IsTrue(plan.UnbandedZeroOmitsWireFieldsForRollbackSafety);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+passage", plan.CheckPassageCommand);
        }

        [Test]
        public void SimPersonnelCaptureRulesAdvisor_Exposes256ActorsCrossings512DepsAnd128KiBCap()
        {
            var plan = TacSimEconomyParsers.BuildSimPersonnelCaptureRulesAdvisor(BuildWaveXXTradeFixture());

            Assert.AreEqual("sim_personnel_capture_facts_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.MaxCaptureActors);
            Assert.AreEqual(256, plan.MaxCaptureCrossings);
            Assert.AreEqual(512, plan.MaxReadDependencies);
            Assert.AreEqual(8192, plan.MaxTraversalSteps);
            Assert.AreEqual(131072, plan.MaxCaptureFactBytes);
            Assert.IsTrue(plan.VerifiesLocationAndInverseContentsAgreement);
            Assert.IsTrue(plan.RejectsGoingDependenciesDuplicatePlacementsAndRetire);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+passage", plan.CheckPassageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXXButtonsAndResetsState()
        {
            var root = new GameObject("WaveXXRoot");
            try
            {
                var trade = BuildWaveXXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimRouteLegHazardsRules);
                Assert.AreEqual("sim_route_leg_hazards_rules_ready", panels.LatestSimRouteLegHazardsRules.Status);
                Assert.IsNotNull(panels.LatestSimPersonnelCaptureRules);
                Assert.AreEqual("sim_personnel_capture_facts_rules_ready", panels.LatestSimPersonnelCaptureRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_rte_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_rte_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_rte_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_cap_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_cap_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_cap_passage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+ship",
                        "+passage",
                        "+ship",
                        "+sortie/crew",
                        "+passage"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimRouteLegHazardsRules);
                Assert.IsNull(panels.LatestSimPersonnelCaptureRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_rte_chart", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_cap_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
