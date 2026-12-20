using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RT (PR 103): Automated Surface Fill Plan Bounds & Idle Park + Surface Rig Drive Planner & Home Reserve.
    /// </summary>
    public sealed class TacSimWaveRTSurfaceFillPlanAndDrivePlannerTests
    {
        private static TacSimTradeAndShipState BuildWaveRTTradeFixture(string venue = "ceres")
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
        public void SurfaceFillPlanBoundsAdvisor_ReportsHorizonsStepCapsAndServerTruthIsolation()
        {
            var fp = TacSimEconomyParsers.BuildSurfaceFillPlanBoundsAdvisor(BuildWaveRTTradeFixture());
            Assert.AreEqual("surface_fill_plan_ready", fp.Status);
            Assert.AreEqual(288, fp.PlanBoundIcHours);
            Assert.AreEqual(24, fp.IdleParkIcHours);
            Assert.AreEqual(16, fp.MaxPlanAddresses);
            Assert.AreEqual(64, fp.MaxPlanSteps);
            Assert.AreEqual(8, fp.MaxPlanNotes);
            Assert.AreEqual(300, fp.PlanWaitCacheIcSecs);
            Assert.AreEqual(288, fp.MaxAwaitIcHours);
            Assert.AreEqual(256, fp.MaxBlockPassedPockets);
            Assert.IsTrue(fp.TruthStaysServerSide);
            Assert.AreEqual(3, fp.Rules.Count);
            Assert.AreEqual("+tv", fp.CheckTvCommand);
            Assert.AreEqual("+chart/ground", fp.CheckGroundChartCommand);
            Assert.AreEqual("+survey", fp.CheckSurveyCommand);
        }

        [Test]
        public void SurfaceDrivePlannerRulesAdvisor_ReportsTerrainMultipliersSlopeCapAndHomeReserve()
        {
            var drv = TacSimEconomyParsers.BuildSurfaceDrivePlannerRulesAdvisor(BuildWaveRTTradeFixture());
            Assert.AreEqual("surface_drive_planner_ready", drv.Status);
            Assert.AreEqual(65536, drv.ShippedAStarBudgetCells);
            Assert.AreEqual(3620, drv.MaxBearingMeters256);
            Assert.AreEqual(32, drv.MaxLegWaypoints);
            Assert.AreEqual(150, drv.TrackedRegolithCostPct);
            Assert.AreEqual(200, drv.TrackedIceCostPct);
            Assert.AreEqual(300, drv.TrackedRockCostPct);
            Assert.AreEqual(45, drv.TrackedSlopeLimitPct);
            Assert.AreEqual(2, drv.HomeBoundSafetyFactor);
            Assert.IsTrue(drv.FeaturesDoNotBlockMovement);
            Assert.AreEqual(3, drv.Rules.Count);
            Assert.AreEqual("+tv", drv.CheckTvCommand);
            Assert.AreEqual("+chart/ground", drv.CheckGroundChartCommand);
            Assert.AreEqual("+ship", drv.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRTButtonsAndResetsState()
        {
            var root = new GameObject("WaveRTRoot");
            try
            {
                var trade = BuildWaveRTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceFillPlanBounds);
                Assert.AreEqual("surface_fill_plan_ready", panels.LatestSurfaceFillPlanBounds.Status);
                Assert.IsNotNull(panels.LatestSurfaceDrivePlannerRules);
                Assert.AreEqual("surface_drive_planner_ready", panels.LatestSurfaceDrivePlannerRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fill_plan_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fill_plan_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fill_plan_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_drive_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_drive_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_drive_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+chart/ground",
                        "+survey",
                        "+tv",
                        "+chart/ground",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceFillPlanBounds);
                Assert.IsNull(panels.LatestSurfaceDrivePlannerRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
