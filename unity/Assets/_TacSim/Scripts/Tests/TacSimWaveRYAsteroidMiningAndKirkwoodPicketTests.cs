using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RY (PR 108): Orbital Asteroid Field Mining & Thermal Bloom + Kirkwood Customs Picket Triad Rules.
    /// </summary>
    public sealed class TacSimWaveRYAsteroidMiningAndKirkwoodPicketTests
    {
        private static TacSimTradeAndShipState BuildWaveRYTradeFixture(string venue = "ceres")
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
        public void SpaceAsteroidMiningAdvisor_ReportsMatchGateLaserCycleAndFrontierBloom()
        {
            var mine = TacSimEconomyParsers.BuildSpaceAsteroidMiningRulesAdvisor(BuildWaveRYTradeFixture());
            Assert.AreEqual("space_asteroid_mining_ready", mine.Status);
            Assert.AreEqual(4, mine.ClusterCount);
            Assert.AreEqual(2000, mine.MaxMatchRangeMeters);
            Assert.AreEqual(5000, mine.MaxMatchSpeedMmps);
            Assert.AreEqual(60, mine.LaserCycleIcSecs);
            Assert.AreEqual(4, mine.LaserCycleYieldT);
            Assert.AreEqual(6, mine.LaserBaseHeat);
            Assert.AreEqual(18, mine.FrontierLaserBloomHeat);
            Assert.AreEqual(4, mine.MaxCollectorDronesPerDrayP);
            Assert.AreEqual(86, mine.DrayPHoldCapacityT);
            Assert.AreEqual(3, mine.Rules.Count);
            Assert.AreEqual("+ship", mine.CheckShipCommand);
            Assert.AreEqual("+chart", mine.CheckChartCommand);
            Assert.AreEqual("+market", mine.CheckMarketCommand);
        }

        [Test]
        public void KirkwoodPicketTriadAdvisor_ReportsStandoffsHeaveToGateAndContrabandFine()
        {
            var picket = TacSimEconomyParsers.BuildKirkwoodPicketTriadRulesAdvisor(BuildWaveRYTradeFixture());
            Assert.AreEqual("kirkwood_picket_triad_ready", picket.Status);
            Assert.AreEqual(3, picket.PartyCount);
            Assert.AreEqual(6000, picket.CorvetteStandoffMeters);
            Assert.AreEqual(10000, picket.HeaveToRelVelMmps);
            Assert.AreEqual(35000, picket.PicketRunBoundaryMeters);
            Assert.AreEqual(120000, picket.RaiderAmbushRangeMeters);
            Assert.AreEqual(500, picket.ContrabandFineMajorPerT);
            Assert.AreEqual(1000, picket.ContrabandFineMinMajor);
            Assert.IsTrue(picket.LightLaggedRadioHail);
            Assert.AreEqual(3, picket.Rules.Count);
            Assert.AreEqual("+chart", picket.CheckChartCommand);
            Assert.AreEqual("+ship", picket.CheckShipCommand);
            Assert.AreEqual("+market/depth tacsim:strategic_ore", picket.CheckStrategicOreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRYButtonsAndResetsState()
        {
            var root = new GameObject("WaveRYRoot");
            try
            {
                var trade = BuildWaveRYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceAsteroidMiningRules);
                Assert.AreEqual("space_asteroid_mining_ready", panels.LatestSpaceAsteroidMiningRules.Status);
                Assert.IsNotNull(panels.LatestKirkwoodPicketTriadRules);
                Assert.AreEqual("kirkwood_picket_triad_ready", panels.LatestKirkwoodPicketTriadRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_mine_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_mine_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_mine_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kirkwood_picket_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kirkwood_picket_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kirkwood_picket_ore", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+chart",
                        "+market",
                        "+chart",
                        "+ship",
                        "+market/depth tacsim:strategic_ore"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceAsteroidMiningRules);
                Assert.IsNull(panels.LatestKirkwoodPicketTriadRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
