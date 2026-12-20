using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SB (PR 111): Synodic Reach Demand-Side Bid Premium Formula + Voyage Clearance & Launch Arm Rules.
    /// </summary>
    public sealed class TacSimWaveSBSynodicReachAndVoyageClearanceTests
    {
        private static TacSimTradeAndShipState BuildWaveSBTradeFixture(string venue = "ceres")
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
        public void SynodicReachBidPremiumAdvisor_ReportsFormulaScanWindowAndExpiryCadence()
        {
            var reach = TacSimEconomyParsers.BuildSynodicReachBidPremiumAdvisor(BuildWaveSBTradeFixture());
            Assert.AreEqual("synodic_reach_premium_ready", reach.Status);
            Assert.AreEqual(300, reach.DefaultSlopePermille);
            Assert.AreEqual(500, reach.DefaultCapPermille);
            Assert.AreEqual(2000, reach.MaxScanIcDays);
            Assert.AreEqual(400, reach.MaxScanSamples);
            Assert.IsTrue(reach.FloorRoundedMajorUnits);
            Assert.IsTrue(reach.RepricesOnBidExpiryNotLive);
            Assert.AreEqual(3, reach.Rules.Count);
            Assert.AreEqual("+market", reach.CheckMarketCommand);
            Assert.AreEqual("+chart", reach.CheckChartCommand);
            Assert.AreEqual("+ship/plan ceres", reach.CheckShipPlanCommand);
        }

        [Test]
        public void VoyageClearanceRulesAdvisor_ReportsDryRunPendingGoodsLockAndLaunchGrace()
        {
            var voy = TacSimEconomyParsers.BuildVoyageClearanceAndLaunchRulesAdvisor(BuildWaveSBTradeFixture());
            Assert.AreEqual("voyage_clearance_ready", voy.Status);
            Assert.AreEqual(24, voy.LaunchGraceFires);
            Assert.AreEqual(24, voy.LaunchWatchFires);
            Assert.IsTrue(voy.PlanIsWriteNothingDryRun);
            Assert.IsTrue(voy.UndockChecksAllRefusalsBeforeWrite);
            Assert.IsTrue(voy.PendingOrLeavingGoodsBlockUndock);
            Assert.IsTrue(voy.BurnSequenceNeverReused);
            Assert.AreEqual(3, voy.Rules.Count);
            Assert.AreEqual("+ship", voy.CheckShipCommand);
            Assert.AreEqual("+ship/plan ceres", voy.CheckShipPlanCommand);
            Assert.AreEqual("+chart", voy.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSBButtonsAndResetsState()
        {
            var root = new GameObject("WaveSBRoot");
            try
            {
                var trade = BuildWaveSBTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSynodicReachBidPremium);
                Assert.AreEqual("synodic_reach_premium_ready", panels.LatestSynodicReachBidPremium.Status);
                Assert.IsNotNull(panels.LatestVoyageClearanceAndLaunchRules);
                Assert.AreEqual("voyage_clearance_ready", panels.LatestVoyageClearanceAndLaunchRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("synodic_reach_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("synodic_reach_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("synodic_reach_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("voyage_clearance_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("voyage_clearance_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("voyage_clearance_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+chart",
                        "+ship/plan ceres",
                        "+ship",
                        "+ship/plan ceres",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSynodicReachBidPremium);
                Assert.IsNull(panels.LatestVoyageClearanceAndLaunchRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
