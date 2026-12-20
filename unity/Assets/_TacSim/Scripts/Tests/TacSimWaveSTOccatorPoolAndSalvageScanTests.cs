using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ST (PR 129): Occator Rig Pool Shed & Armed Console + Surface Salvage Scan & 32-Slot Custody.
    /// </summary>
    public sealed class TacSimWaveSTOccatorPoolAndSalvageScanTests
    {
        private static TacSimTradeAndShipState BuildWaveSTTradeFixture(string venue = "ceres")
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
        public void OccatorRigPoolAdvisor_ReportsEightRigsSystemHopperAndArmedConsole()
        {
            var pool = TacSimEconomyParsers.BuildOccatorRigPoolRulesAdvisor(BuildWaveSTTradeFixture());
            Assert.AreEqual("occator_pool_rules_ready", pool.Status);
            Assert.AreEqual(8, pool.OccatorPoolRigsCount);
            Assert.AreEqual(2, pool.RigRoomsPerVehicleCount);
            Assert.IsTrue(pool.HopperOwnedBySystemNoPlayerTake);
            Assert.IsTrue(pool.ArmedRigConsoleAddsSensorsAndFire);
            Assert.IsTrue(pool.RigsNeverRetiredByPortUpdate);
            Assert.AreEqual(3, pool.Rules.Count);
            Assert.AreEqual("+tv", pool.CheckTvCommand);
            Assert.AreEqual("+coop", pool.CheckCoopCommand);
            Assert.AreEqual("+chart/ground", pool.CheckGroundChartCommand);
        }

        [Test]
        public void SalvageScanCustodyAdvisor_ReportsCustodyCapFiledProtectionAndSpoilPickup()
        {
            var scan = TacSimEconomyParsers.BuildSalvageScanCustodyRulesAdvisor(BuildWaveSTTradeFixture());
            Assert.AreEqual("salvage_scan_rules_ready", scan.Status);
            Assert.AreEqual(1, scan.PickupReachCells);
            Assert.AreEqual(32, scan.MaxCustodySlotsPerSite);
            Assert.IsTrue(scan.FiledClaimsNeverEvicted);
            Assert.IsTrue(scan.WrittenOffLeaseRigVoidsCustody);
            Assert.IsTrue(scan.CratePickupMovesFromSpoilNotMinted);
            Assert.AreEqual(3, scan.Rules.Count);
            Assert.AreEqual("+salvage", scan.CheckSalvageCommand);
            Assert.AreEqual("+tv", scan.CheckTvCommand);
            Assert.AreEqual("+chart/ground", scan.CheckGroundChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSTButtonsAndResetsState()
        {
            var root = new GameObject("WaveSTRoot");
            try
            {
                var trade = BuildWaveSTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOccatorRigPoolRules);
                Assert.AreEqual("occator_pool_rules_ready", panels.LatestOccatorRigPoolRules.Status);
                Assert.IsNotNull(panels.LatestSalvageScanCustodyRules);
                Assert.AreEqual("salvage_scan_rules_ready", panels.LatestSalvageScanCustodyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("occator_pool_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("occator_pool_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("occator_pool_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_scan_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_scan_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("salvage_scan_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+coop",
                        "+chart/ground",
                        "+salvage",
                        "+tv",
                        "+chart/ground"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOccatorRigPoolRules);
                Assert.IsNull(panels.LatestSalvageScanCustodyRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
