using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RN: Shipyard Hull Commission Pipeline & First-Load Magazine Rule + Interplanetary Passage Planner Physics & Throttle Floors.
    /// </summary>
    public sealed class TacSimWaveRNYardCommissionAndPassagePhysicsTests
    {
        private static TacSimTradeAndShipState BuildWaveRNTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void YardCommissionPipelineAdvisor_ReportsNineStepsEmptyMagsAndFullBeam()
        {
            var comm = TacSimEconomyParsers.BuildYardCommissionPipelineAdvisor(BuildWaveRNTradeFixture());
            Assert.AreEqual("yard_commission_ready", comm.Status);
            Assert.AreEqual(9, comm.CommissionStepCount);
            Assert.AreEqual("SYB-", comm.BuiltMarkPrefix);
            Assert.AreEqual(16, comm.BuiltShipDomainRowStart);
            Assert.IsTrue(comm.FreshMagazinesStartEmpty);
            Assert.IsTrue(comm.BeamChargeStartsFull);
            Assert.IsTrue(comm.StepsIdempotentOnRestart);
            Assert.IsTrue(comm.RigsStartWorkshopBerthed);
            Assert.AreEqual(3, comm.Rules.Count);
            Assert.AreEqual("+yard/quote dray", comm.CheckYardQuoteCommand);
            Assert.AreEqual("+bay ship", comm.CheckBayCommand);
            Assert.AreEqual("+market", comm.CheckMarketCommand);
        }

        [Test]
        public void PassagePlannerPhysicsAdvisor_ReportsFivePassInterceptSolarKeepOutAndThrottleFloors()
        {
            var pass = TacSimEconomyParsers.BuildPassagePlannerPhysicsAdvisor(BuildWaveRNTradeFixture());
            Assert.AreEqual("passage_physics_ready", pass.Status);
            Assert.AreEqual(5, pass.InterceptPasses);
            Assert.AreEqual(0.3f, pass.SolarKeepOutAu, 0.001f);
            Assert.AreEqual(250, pass.MinRouteThrottlePermille);
            Assert.AreEqual(180, pass.MinExpeditionThrottlePermille);
            Assert.AreEqual(1000, pass.DefaultThrottlePermille);
            Assert.AreEqual(2, pass.DriveLawCount);
            Assert.IsTrue(pass.PlanFrozenAtBurn);
            Assert.IsFalse(pass.SolarKeepOutClosesCorridor);
            Assert.IsTrue(pass.LighterHullFliesFasterOnFlip);
            Assert.AreEqual(3, pass.Rules.Count);
            Assert.AreEqual("+ship", pass.CheckShipCommand);
            Assert.AreEqual("+chart", pass.CheckChartCommand);
            Assert.AreEqual("+ship/plan ceres", pass.CheckShipPlanCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRNButtonsAndResetsState()
        {
            var root = new GameObject("WaveRNRoot");
            try
            {
                var trade = BuildWaveRNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestYardCommissionPipeline);
                Assert.AreEqual("yard_commission_ready", panels.LatestYardCommissionPipeline.Status);
                Assert.IsNotNull(panels.LatestPassagePlannerPhysics);
                Assert.AreEqual("passage_physics_ready", panels.LatestPassagePlannerPhysics.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_comm_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_comm_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_comm_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("passage_plan_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("passage_plan_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("passage_plan_ceres", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+yard/quote dray",
                        "+bay ship",
                        "+market",
                        "+ship",
                        "+chart",
                        "+ship/plan ceres"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestYardCommissionPipeline);
                Assert.IsNull(panels.LatestPassagePlannerPhysics);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
