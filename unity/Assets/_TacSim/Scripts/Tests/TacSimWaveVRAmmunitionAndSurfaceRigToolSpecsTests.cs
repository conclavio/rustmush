using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VR (PR 205 MILESTONE): Ammunition Damage &amp; Load Bounds + Surface Rig Tool Specs.
    /// </summary>
    public sealed class TacSimWaveVRAmmunitionAndSurfaceRigToolSpecsTests
    {
        private static TacSimTradeAndShipState BuildWaveVRTradeFixture(string venue = "ceres")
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
        public void AmmunitionDamageBoundsAdvisor_ReportsFixedDamageLoadSizingAndPenetrationHook()
        {
            var amm = TacSimEconomyParsers.BuildAmmunitionDamageBoundsRulesAdvisor(BuildWaveVRTradeFixture());
            Assert.AreEqual("ammunition_damage_bounds_rules_ready", amm.Status);
            Assert.AreEqual(1, amm.MinDamage);
            Assert.AreEqual(100000, amm.MaxDamage);
            Assert.AreEqual(1, amm.MinCountPerLoad);
            Assert.AreEqual(100000, amm.MaxCountPerLoad);
            Assert.IsTrue(amm.FixedDamageZeroWoundRoll);
            Assert.IsTrue(amm.CheckedStrictlyAtLoadBeforeFirstShot);
            Assert.IsTrue(amm.CarriesPenetrationClassCanonicalId);
            Assert.AreEqual(3, amm.Rules.Count);
            Assert.AreEqual("+works", amm.CheckWorksCommand);
            Assert.AreEqual("+market", amm.CheckMarketCommand);
            Assert.AreEqual("+sortie/plans", amm.CheckSortiePlansCommand);
        }

        [Test]
        public void SurfaceRigToolSpecsAdvisor_ReportsThreeRolesChargeUnitsDrillYieldMastAndBatteryReserve()
        {
            var tol = TacSimEconomyParsers.BuildSurfaceRigToolSpecsRulesAdvisor(BuildWaveVRTradeFixture());
            Assert.AreEqual("surface_rig_tool_specs_rules_ready", tol.Status);
            Assert.AreEqual(3, tol.CompiledToolRolesCount);
            Assert.AreEqual(4, tol.WattHoursPerChargeUnit);
            Assert.AreEqual(1000000, tol.MaxToolCu);
            Assert.AreEqual(86400, tol.MaxToolSeconds);
            Assert.AreEqual(10, tol.MaxRockFactor);
            Assert.AreEqual(24, tol.MaxDrillYieldTonnes);
            Assert.AreEqual(128, tol.MaxRadiusCellsPerAxis);
            Assert.AreEqual(10000, tol.MaxMastHeightCm);
            Assert.AreEqual(999, tol.MaxBatteryReservePermille);
            Assert.AreEqual(3, tol.Rules.Count);
            Assert.AreEqual("+tv", tol.CheckTvCommand);
            Assert.AreEqual("+chart/ground", tol.CheckGroundChartCommand);
            Assert.AreEqual("+survey", tol.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVRButtonsAndResetsState()
        {
            var root = new GameObject("WaveVRRoot");
            try
            {
                var trade = BuildWaveVRTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAmmunitionDamageBoundsRules);
                Assert.AreEqual("ammunition_damage_bounds_rules_ready", panels.LatestAmmunitionDamageBoundsRules.Status);
                Assert.IsNotNull(panels.LatestSurfaceRigToolSpecsRules);
                Assert.AreEqual("surface_rig_tool_specs_rules_ready", panels.LatestSurfaceRigToolSpecsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_amm_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_amm_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_amm_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_tol_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_tol_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_tol_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works",
                        "+market",
                        "+sortie/plans",
                        "+tv",
                        "+chart/ground",
                        "+survey",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAmmunitionDamageBoundsRules);
                Assert.IsNull(panels.LatestSurfaceRigToolSpecsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
