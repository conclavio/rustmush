using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QB: Surface Raider Threat & Raid Director Advisor + Core Drill Richness & Survey Mast Energy Planner.
    /// </summary>
    public sealed class TacSimWaveQBSurfaceRaiderAndDrillEnergyTests
    {
        private static TacSimTradeAndShipState BuildWaveQBTradeFixture(string venue = "ahuna")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""bid"", ""good"": ""metal_ore"", ""available_qty"": 240, ""unit_price_minor"": 7000, ""price_text"": ""70.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""bid"", ""good"": ""strategic_ore"", ""available_qty"": 12, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray_p"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade.Charted();
        }

        [Test]
        public void SurfaceRaiderThreatAdvisor_FlagsAhunaSkulksAndSafeMiningSites()
        {
            var atAhuna = TacSimEconomyParsers.BuildSurfaceRaiderThreatAdvisor(BuildWaveQBTradeFixture("ahuna"));
            Assert.IsTrue(atAhuna.IsAtRaidedSite);
            Assert.AreEqual("at_raided_site", atAhuna.Status);
            Assert.IsNotNull(atAhuna.ActiveSiteRaider);
            Assert.AreEqual("Skulk Syndicate", atAhuna.ActiveSiteRaider.Organization);
            Assert.AreEqual(400, atAhuna.ActiveSiteRaider.ResolvePermille);
            Assert.AreEqual(3, atAhuna.DirectorFlightsTrigger);
            Assert.AreEqual(1000, atAhuna.DirectorOreTriggerKg);
            Assert.AreEqual(12, atAhuna.DirectorCooldownIcHours);
            Assert.AreEqual("+chart/ground", atAhuna.CheckGroundChartCommand);
            Assert.AreEqual("+tv", atAhuna.CheckTvCommand);
            Assert.IsEmpty(atAhuna.PlanSafeSiteCommand, "A site clears a ship for Ceres only.");

            var atKerwan = TacSimEconomyParsers.BuildSurfaceRaiderThreatAdvisor(BuildWaveQBTradeFixture("kerwan"));
            Assert.IsTrue(atKerwan.IsAtSafeMiningSite);
            Assert.AreEqual("safe_mining_site", atKerwan.Status);
            Assert.IsEmpty(atKerwan.PlanSafeSiteCommand);
            Assert.AreEqual("+ship/plan kerwan", TacSimEconomyParsers.BuildSurfaceRaiderThreatAdvisor(BuildWaveQBTradeFixture("ceres")).PlanSafeSiteCommand);
        }

        [Test]
        public void CoreDrillAndMastEnergyPlanner_ProvesRichPocketSelfSustainingUnloadAndHourlyYield()
        {
            var drill = TacSimEconomyParsers.BuildCoreDrillAndMastEnergyPlanner(BuildWaveQBTradeFixture("ceres"));
            Assert.AreEqual(95000, drill.UsableBatteryCu);
            Assert.AreEqual(8300, drill.UnloadRegainCu);
            Assert.AreEqual(3, drill.RichnessRows.Count);

            var rich = drill.RichnessRows[0];
            Assert.AreEqual(4, rich.CyclesPerFullHopper);
            Assert.AreEqual(8000, rich.CuPerFullHopper);
            Assert.AreEqual(300, rich.NetBatteryDeltaAfterUnloadCu);
            Assert.IsTrue(rich.SelfSustainingOnUnload);
            Assert.AreEqual(42000L, rich.MetalOreHourlyValueMinor);

            var lean = drill.RichnessRows[2];
            Assert.AreEqual(12, lean.CyclesPerFullHopper);
            Assert.IsFalse(lean.SelfSustainingOnUnload);

            Assert.AreEqual("strategic_ore", drill.BestOreSlug);
            Assert.AreEqual(720000L, drill.BestOreRichHopperMinor);
            Assert.AreEqual("+tv", drill.CheckTvCommand);
            Assert.AreEqual("+survey", drill.CheckSurveyCommand);
            Assert.AreEqual("+chart/ground", drill.CheckGroundChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQBButtonsAndResetsState()
        {
            var root = new GameObject("WaveQBRoot");
            try
            {
                var trade = BuildWaveQBTradeFixture("ahuna");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceRaiderThreat);
                Assert.AreEqual("at_raided_site", panels.LatestSurfaceRaiderThreat.Status);
                Assert.IsNotNull(panels.LatestCoreDrillMastEnergy);
                Assert.AreEqual("rich_self_sustaining", panels.LatestCoreDrillMastEnergy.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("raider_threat_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("raider_threat_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("raider_threat_safe", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("drill_energy_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("drill_energy_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("drill_energy_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[] { "+chart/ground", "+tv", "+tv", "+survey", "+chart/ground" },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceRaiderThreat);
                Assert.IsNull(panels.LatestCoreDrillMastEnergy);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
