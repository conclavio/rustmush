using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TN (PR 149): Fixed-Point Arena Motion Carry &amp; Traffic Hold + Scheduled Impact Damage &amp; 200‰ Beam Armor.
    /// </summary>
    public sealed class TacSimWaveTNFixedPointMotionCarryAndImpactDamageTests
    {
        private static TacSimTradeAndShipState BuildWaveTNTradeFixture(string venue = "ceres")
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
        public void ArenaMotionCarryAdvisor_ReportsSineTableRemainderCarryTrafficHoldAndSlopeGate()
        {
            var mot = TacSimEconomyParsers.BuildArenaMotionCarryRulesAdvisor(BuildWaveTNTradeFixture());
            Assert.AreEqual("arena_motion_carry_rules_ready", mot.Status);
            Assert.AreEqual(181, mot.SineTableQuadrantSamples);
            Assert.AreEqual(500, mot.SineStepMillidegrees);
            Assert.AreEqual(1000, mot.RateCarryScaleMs);
            Assert.IsTrue(mot.OccupiedCellHoldsSpeedUntilStopTimer);
            Assert.IsTrue(mot.SteepSlopeRefusedBidirectionally);
            Assert.AreEqual(3, mot.Rules.Count);
            Assert.AreEqual("+chart/ground", mot.CheckGroundChartCommand);
            Assert.AreEqual("+tv", mot.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", mot.CheckSortiePlansCommand);
        }

        [Test]
        public void ArenaImpactDamageAdvisor_ReportsSevenMissReasonsBeamArmorAtomicPlanAndWreckOps()
        {
            var dmg = TacSimEconomyParsers.BuildArenaImpactDamageRulesAdvisor(BuildWaveTNTradeFixture());
            Assert.AreEqual("arena_impact_damage_rules_ready", dmg.Status);
            Assert.AreEqual(7, dmg.MissReasonsCount);
            Assert.AreEqual(200, dmg.BeamArmorSpendPermille);
            Assert.IsTrue(dmg.RevalidatesWithinOneCellFromLaunchEye);
            Assert.IsTrue(dmg.SingleAtomicPlanPerImpactNeverHalfApplies);
            Assert.IsTrue(dmg.WreckRevokesPowerMobilityAndWeaponsStaysObstacle);
            Assert.AreEqual(3, dmg.Rules.Count);
            Assert.AreEqual("+sortie/plans", dmg.CheckSortiePlansCommand);
            Assert.AreEqual("+core", dmg.CheckCoreCommand);
            Assert.AreEqual("+bay ship", dmg.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTNButtonsAndResetsState()
        {
            var root = new GameObject("WaveTNRoot");
            try
            {
                var trade = BuildWaveTNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestArenaMotionCarryRules);
                Assert.AreEqual("arena_motion_carry_rules_ready", panels.LatestArenaMotionCarryRules.Status);
                Assert.IsNotNull(panels.LatestArenaImpactDamageRules);
                Assert.AreEqual("arena_impact_damage_rules_ready", panels.LatestArenaImpactDamageRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mot_car_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mot_car_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mot_car_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dmg_imp_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dmg_imp_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dmg_imp_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+tv",
                        "+sortie/plans",
                        "+sortie/plans",
                        "+core",
                        "+bay ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestArenaMotionCarryRules);
                Assert.IsNull(panels.LatestArenaImpactDamageRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
