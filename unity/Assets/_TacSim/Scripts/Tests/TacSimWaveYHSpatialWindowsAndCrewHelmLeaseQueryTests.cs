using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YH (PR 273): Spatial Tactical Windows &amp; Indirect-Fire Arcs + Bounded Field Crew Helm Lease Query.
    /// </summary>
    public sealed class TacSimWaveYHSpatialWindowsAndCrewHelmLeaseQueryTests
    {
        private static TacSimTradeAndShipState BuildWaveYHTradeFixture(string venue = "ceres")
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
        public void SimSpatialWindowArcRulesAdvisor_ExposesMax8Windows3HooksAnd50mArcApex()
        {
            var plan = TacSimEconomyParsers.BuildSimSpatialWindowArcRulesAdvisor(BuildWaveYHTradeFixture());

            Assert.AreEqual("sim_spatial_window_arc_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.MaxOpenWindows);
            Assert.AreEqual(3, plan.CompositionSingletonsCount);
            Assert.AreEqual(5000, plan.DefaultArcApexCm);
            Assert.IsTrue(plan.RequiresLivePresentationRoomAndUniqueDomainHost);
            Assert.IsTrue(plan.AutoAttachesSimDomainWithoutManualAuthoring);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+chart/ground", plan.CheckChartGroundCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void SimCrewHelmLeaseQueryRulesAdvisor_Exposes6UnitLimitTacsimOnlyAndReadOnlyHelmCheck()
        {
            var plan = TacSimEconomyParsers.BuildSimCrewHelmLeaseQueryRulesAdvisor(BuildWaveYHTradeFixture());

            Assert.AreEqual("sim_crew_helm_lease_query_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.MaxUnitsPerQuery);
            Assert.AreEqual(1, plan.DefinitionVersion);
            Assert.IsTrue(plan.RestrictedStrictlyToTacsimRequester);
            Assert.IsTrue(plan.RejectsZeroUnitOrOperatorIds);
            Assert.IsTrue(plan.ReadsLiveHelmLeaseHolderWithoutGrantingControl);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYHButtonsAndResetsState()
        {
            var root = new GameObject("WaveYHRoot");
            try
            {
                var trade = BuildWaveYHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimSpatialWindowArcRules);
                Assert.AreEqual("sim_spatial_window_arc_rules_ready", panels.LatestSimSpatialWindowArcRules.Status);
                Assert.IsNotNull(panels.LatestSimCrewHelmLeaseQueryRules);
                Assert.AreEqual("sim_crew_helm_lease_query_rules_ready", panels.LatestSimCrewHelmLeaseQueryRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_win_ground", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_win_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_win_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_crw_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_crw_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_crw_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+tv",
                        "+ship",
                        "+sortie/crew",
                        "+sortie/plans",
                        "+tv"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimSpatialWindowArcRules);
                Assert.IsNull(panels.LatestSimCrewHelmLeaseQueryRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_win_ground", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_crw_crew", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
