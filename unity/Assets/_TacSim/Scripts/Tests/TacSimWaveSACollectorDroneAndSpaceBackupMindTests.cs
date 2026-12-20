using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SA (PR 110): Autonomous Collector Drone Sortie Bubble & Endurance + Space Linkdead Backup Mind Seat Rules.
    /// </summary>
    public sealed class TacSimWaveSACollectorDroneAndSpaceBackupMindTests
    {
        private static TacSimTradeAndShipState BuildWaveSATradeFixture(string venue = "ceres")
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
        public void CollectorDroneSortieAdvisor_ReportsStandoffEnduranceAndConservedDeposit()
        {
            var drone = TacSimEconomyParsers.BuildCollectorDroneSortieRulesAdvisor(BuildWaveSATradeFixture());
            Assert.AreEqual("collector_sortie_ready", drone.Status);
            Assert.AreEqual(4, drone.DroneHoldTonnes);
            Assert.AreEqual(150, drone.CollectorReachMeters);
            Assert.AreEqual(60, drone.DroneBayRangeMeters);
            Assert.AreEqual(250, drone.DroneLaunchStandoffMeters);
            Assert.AreEqual(1000, drone.DroneStepWallMs);
            Assert.AreEqual(240, drone.DroneEnduranceSteps);
            Assert.IsTrue(drone.UnlandedOreNeverDebitsDeposit);
            Assert.AreEqual(3, drone.Rules.Count);
            Assert.AreEqual("+ship", drone.CheckShipCommand);
            Assert.AreEqual("+chart", drone.CheckChartCommand);
            Assert.AreEqual("+minds", drone.CheckMindsCommand);
        }

        [Test]
        public void SpaceBackupMindSeatAdvisor_ReportsFallbackTiersPosturesAndCustomsCompliance()
        {
            var backup = TacSimEconomyParsers.BuildSpaceBackupMindSeatRulesAdvisor(BuildWaveSATradeFixture());
            Assert.AreEqual("space_backup_mind_ready", backup.Status);
            Assert.AreEqual(3, backup.MindFallbackTiersCount);
            Assert.AreEqual(60, backup.ReturnRetryWallSecs);
            Assert.AreEqual(3, backup.AbsentPostureCount);
            Assert.IsTrue(backup.SealedMindHasNoFireChannel);
            Assert.IsTrue(backup.AlwaysCompliesWithCustomsStops);
            Assert.IsTrue(backup.GuardDowngradesWhenUnarmedOrDisabled);
            Assert.AreEqual(3, backup.Rules.Count);
            Assert.AreEqual("+ship", backup.CheckShipCommand);
            Assert.AreEqual("+minds", backup.CheckMindsCommand);
            Assert.AreEqual("+core", backup.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSAButtonsAndResetsState()
        {
            var root = new GameObject("WaveSARoot");
            try
            {
                var trade = BuildWaveSATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCollectorDroneSortieRules);
                Assert.AreEqual("collector_sortie_ready", panels.LatestCollectorDroneSortieRules.Status);
                Assert.IsNotNull(panels.LatestSpaceBackupMindSeatRules);
                Assert.AreEqual("space_backup_mind_ready", panels.LatestSpaceBackupMindSeatRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("collector_sortie_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("collector_sortie_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("collector_sortie_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_backup_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_backup_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_backup_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+chart",
                        "+minds",
                        "+ship",
                        "+minds",
                        "+core"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCollectorDroneSortieRules);
                Assert.IsNull(panels.LatestSpaceBackupMindSeatRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
