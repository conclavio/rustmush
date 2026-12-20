using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QU: Outer Solar System Bodies & Frontier Belt Gravity Atlas + Ground Fleet Mobility & Stowage Matrix.
    /// </summary>
    public sealed class TacSimWaveQUOuterBodiesAndGroundMobilityTests
    {
        private static TacSimTradeAndShipState BuildWaveQUTradeFixture(string hullClass = "dray")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""{hullClass}"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void OuterSystemBodiesAtlas_SeparatesMicroGClustersFromCorvetteOuterMoons()
        {
            var dray = TacSimEconomyParsers.BuildOuterSystemBodiesAtlas(BuildWaveQUTradeFixture("dray"));
            Assert.AreEqual("clusters_only_ceiling", dray.Status);
            Assert.AreEqual(11, dray.TotalBodyCount);
            Assert.AreEqual(11, dray.Bodies.Count);
            Assert.AreEqual(4, dray.ClusterCount);
            Assert.AreEqual(5, dray.OuterMoonCount);
            Assert.AreEqual(2, dray.IceGiantCount);
            Assert.AreEqual(4, dray.DrayLandableCount);
            Assert.AreEqual(9, dray.CorvetteLandableCount);
            Assert.AreEqual(4, dray.CurrentHullLandableCount);
            Assert.AreEqual(180, dray.Bodies.Find(b => b.Id == "io").SurfaceMg);
            Assert.AreEqual(78, dray.Bodies.Find(b => b.Id == "triton").SurfaceMg);
            Assert.AreEqual(1115, dray.Bodies.Find(b => b.Id == "neptune").SurfaceMg);
            Assert.AreEqual("+chart", dray.CheckChartCommand);
            Assert.AreEqual("+ship", dray.CheckShipCommand);
            Assert.AreEqual("+survey", dray.CheckSurveyCommand);

            var corv = TacSimEconomyParsers.BuildOuterSystemBodiesAtlas(BuildWaveQUTradeFixture("corvette"));
            Assert.AreEqual("outer_moons_landable", corv.Status);
            Assert.AreEqual(9, corv.CurrentHullLandableCount);
        }

        [Test]
        public void GroundFleetMobilityMatrix_ComparesAll12GroundChassisSpeedsAndStowage()
        {
            var fleet = TacSimEconomyParsers.BuildGroundFleetMobilityMatrix(BuildWaveQUTradeFixture("dray"));
            Assert.AreEqual("ground_fleet_matrix_ready", fleet.Status);
            Assert.AreEqual(12, fleet.ChassisCount);
            Assert.AreEqual(12, fleet.Chassis.Count);
            Assert.AreEqual("scout_mk1", fleet.FastestUnitId);
            Assert.AreEqual(30.0f, fleet.FastestSpeedMs, 0.01f);
            Assert.AreEqual(2, fleet.WalkerCount);
            Assert.AreEqual(5, fleet.EscortToProspectorSpeedRatio);
            Assert.AreEqual(12000, fleet.ProspectorHopperKg);
            Assert.AreEqual(13200, fleet.ProspectorHopperL);
            Assert.AreEqual(2.0f, fleet.Chassis.Find(c => c.UnitId == "tycho_crawler").MaxSpeedMs, 0.01f);
            Assert.AreEqual("+tv", fleet.CheckTvCommand);
            Assert.AreEqual("+chart/ground", fleet.CheckGroundChartCommand);
            Assert.AreEqual("+bay ship", fleet.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQUButtonsAndResetsState()
        {
            var root = new GameObject("WaveQURoot");
            try
            {
                var trade = BuildWaveQUTradeFixture("corvette");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOuterSystemBodies);
                Assert.AreEqual("outer_moons_landable", panels.LatestOuterSystemBodies.Status);
                Assert.IsNotNull(panels.LatestGroundFleetMobility);
                Assert.AreEqual("ground_fleet_matrix_ready", panels.LatestGroundFleetMobility.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_bodies_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_bodies_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_bodies_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ground_mob_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ground_mob_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ground_mob_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+ship",
                        "+survey",
                        "+tv",
                        "+chart/ground",
                        "+bay ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOuterSystemBodies);
                Assert.IsNull(panels.LatestGroundFleetMobility);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
