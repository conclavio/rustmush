using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QU: Outer Solar System Bodies & Frontier Belt Gravity Atlas.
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

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_bodies_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_bodies_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_bodies_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+ship",
                        "+survey"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOuterSystemBodies);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
