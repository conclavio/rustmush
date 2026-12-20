using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QO: Space Combat Mount & Point-Defense Screen Planner + Rig Battery, Core Drill & Survey Mast Sortie Budget.
    /// </summary>
    public sealed class TacSimWaveQOSpaceScreenAndRigEnergyBudgetTests
    {
        private static TacSimTradeAndShipState BuildWaveQOTradeFixture(string hullClass = "dray")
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
        public void SpaceCombatMountAndScreenPlanner_FlagsHaulerLeakAndWarshipSeal()
        {
            var dray = TacSimEconomyParsers.BuildSpaceCombatMountAndScreenPlanner(BuildWaveQOTradeFixture("dray"));
            Assert.AreEqual("hauler_screen_leaks", dray.Status);
            Assert.AreEqual(6, dray.Fits.Count);
            Assert.AreEqual(2, dray.TorpedoSalvoSize);
            Assert.AreEqual(180, dray.TorpedoWarheadDamage);
            Assert.AreEqual(45, dray.LaserDefenseRangeKm);
            Assert.AreEqual(4000, dray.RotaryEnvelopeMeters);
            Assert.AreEqual(20, dray.SpinalStandardMuzzleKms);
            Assert.AreEqual(12, dray.SpinalRaiderMuzzleKms);

            var drayFit = dray.Fits.Find(f => f.FitId == "dray");
            Assert.IsNotNull(drayFit);
            Assert.IsFalse(drayFit.StopsLoneTorpedoSalvoDefault);

            var halcyonFit = dray.Fits.Find(f => f.FitId == "halcyon");
            Assert.IsNotNull(halcyonFit);
            Assert.AreEqual(4, halcyonFit.RotaryCount);
            Assert.IsTrue(halcyonFit.StopsLoneTorpedoSalvoDefault);

            Assert.AreEqual("+ship", dray.CheckShipCommand);
            Assert.AreEqual("+works/quote pd_box", dray.QuotePdBoxCommand);
            Assert.AreEqual("+works/quote torpedo", dray.QuoteTorpedoCommand);

            var corv = TacSimEconomyParsers.BuildSpaceCombatMountAndScreenPlanner(BuildWaveQOTradeFixture("corvette"));
            Assert.AreEqual("warship_screen_sealed", corv.Status);
        }

        [Test]
        public void RigBatteryAndMastBudgetPlanner_ComputesRichFairLeanSortieRanges()
        {
            var rig = TacSimEconomyParsers.BuildRigBatteryAndMastBudgetPlanner(BuildWaveQOTradeFixture("dray_p"));
            Assert.AreEqual(100000, rig.BatteryCapacityCu);
            Assert.AreEqual(5000, rig.ReserveFloorCu);
            Assert.AreEqual(95000, rig.UsableBudgetCu);
            Assert.AreEqual(2250, rig.RegolithCuPerKm);
            Assert.AreEqual(48, rig.WideScanRadiusCells);
            Assert.AreEqual(16, rig.SoundingRadiusCells);
            Assert.AreEqual(8, rig.QuietSoundingRadiusCells);
            Assert.AreEqual(3, rig.RichnessRows.Count);

            var rich = rig.RichnessRows.Find(r => r.Richness == "rich");
            Assert.IsNotNull(rich);
            Assert.AreEqual(4, rich.CyclesFor12tHopper);
            Assert.AreEqual(20, rich.HoursFor12tHopperTenths);
            Assert.AreEqual(8000, rich.DrillEnergyCu);
            Assert.AreEqual(84000, rich.RemainingDriveCuAfterScanSound);
            Assert.AreEqual(186, rich.MaxOneWayRadiusKmTenths);

            var lean = rig.RichnessRows.Find(r => r.Richness == "lean");
            Assert.IsNotNull(lean);
            Assert.AreEqual(12, lean.CyclesFor12tHopper);
            Assert.AreEqual(24000, lean.DrillEnergyCu);
            Assert.AreEqual(151, lean.MaxOneWayRadiusKmTenths);

            Assert.AreEqual("+tv", rig.CheckTvCommand);
            Assert.AreEqual("+chart/ground", rig.CheckGroundChartCommand);
            Assert.AreEqual("+survey", rig.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQOButtonsAndResetsState()
        {
            var root = new GameObject("WaveQORoot");
            try
            {
                var trade = BuildWaveQOTradeFixture("dray");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceCombatScreen);
                Assert.AreEqual("hauler_screen_leaks", panels.LatestSpaceCombatScreen.Status);
                Assert.IsNotNull(panels.LatestRigBatteryBudget);
                Assert.AreEqual("rig_energy_budget_ready", panels.LatestRigBatteryBudget.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_screen_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_screen_pd", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_screen_torp", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_energy_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_energy_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_energy_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+works/quote pd_box",
                        "+works/quote torpedo",
                        "+tv",
                        "+chart/ground",
                        "+survey"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceCombatScreen);
                Assert.IsNull(panels.LatestRigBatteryBudget);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
