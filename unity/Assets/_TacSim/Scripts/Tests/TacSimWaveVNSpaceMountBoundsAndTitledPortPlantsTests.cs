using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VN (PR 201): Authored Space Mount &amp; Fit Bounds + Titled Port Plants.
    /// </summary>
    public sealed class TacSimWaveVNSpaceMountBoundsAndTitledPortPlantsTests
    {
        private static TacSimTradeAndShipState BuildWaveVNTradeFixture(string venue = "ceres")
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
        public void AuthoredSpaceMountBoundsAdvisor_ReportsReachSplitFloorsSalvoMagazinesAndFitCaps()
        {
            var mnt = TacSimEconomyParsers.BuildAuthoredSpaceMountBoundsRulesAdvisor(BuildWaveVNTradeFixture());
            Assert.AreEqual("authored_space_mount_bounds_rules_ready", mnt.Status);
            Assert.AreEqual(2000000, mnt.MaxSpaceRangeM);
            Assert.AreEqual(250, mnt.AutoDefenseCycleFloorMs);
            Assert.AreEqual(5000, mnt.OffensiveFireCycleFloorMs);
            Assert.AreEqual(3600000, mnt.MaxSpaceCycleMs);
            Assert.AreEqual(100000, mnt.MaxSpaceDamage);
            Assert.AreEqual(8, mnt.MaxSalvo);
            Assert.AreEqual(60000, mnt.MaxMagazine);
            Assert.AreEqual(1000000, mnt.MaxPdMagazine);
            Assert.AreEqual(16, mnt.MaxFitMounts);
            Assert.AreEqual(64, mnt.MaxDecoys);
            Assert.AreEqual(10000, mnt.MaxRcs);
            Assert.AreEqual(3, mnt.Rules.Count);
            Assert.AreEqual("+ship", mnt.CheckShipCommand);
            Assert.AreEqual("+bay ship", mnt.CheckBayShipCommand);
            Assert.AreEqual("+yard", mnt.CheckYardCommand);
        }

        [Test]
        public void TitledPortPlantsAdvisor_ReportsThreeBlocksRefinerySlotOwnerHeldPreservationAndMonotonicGrowth()
        {
            var pln = TacSimEconomyParsers.BuildTitledPortPlantsRulesAdvisor(BuildWaveVNTradeFixture());
            Assert.AreEqual("titled_port_plants_rules_ready", pln.Status);
            Assert.AreEqual(3, pln.FacilityBlockKindsCount);
            Assert.AreEqual(1, pln.RefinerySlotsCount);
            Assert.IsTrue(pln.RefineryIsOwnerOnlyUnbooked);
            Assert.IsTrue(pln.PreservesOwnerHeldBuyerTermsAcrossLaneUpdates);
            Assert.IsTrue(pln.AllowsMonotonicCapabilityGrowthWithoutDrift);
            Assert.IsTrue(pln.RefusesDroppedCapabilityOrSlotCountDrift);
            Assert.AreEqual(3, pln.Rules.Count);
            Assert.AreEqual("+works", pln.CheckWorksCommand);
            Assert.AreEqual("+yard", pln.CheckYardCommand);
            Assert.AreEqual("+market", pln.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVNButtonsAndResetsState()
        {
            var root = new GameObject("WaveVNRoot");
            try
            {
                var trade = BuildWaveVNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAuthoredSpaceMountBoundsRules);
                Assert.AreEqual("authored_space_mount_bounds_rules_ready", panels.LatestAuthoredSpaceMountBoundsRules.Status);
                Assert.IsNotNull(panels.LatestTitledPortPlantsRules);
                Assert.AreEqual("titled_port_plants_rules_ready", panels.LatestTitledPortPlantsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spc_mnt_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spc_mnt_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("spc_mnt_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_pln_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_pln_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_pln_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+bay ship",
                        "+yard",
                        "+works",
                        "+yard",
                        "+market",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAuthoredSpaceMountBoundsRules);
                Assert.IsNull(panels.LatestTitledPortPlantsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
