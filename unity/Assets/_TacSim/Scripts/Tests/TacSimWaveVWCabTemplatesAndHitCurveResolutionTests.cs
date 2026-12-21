using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VW (PR 210 MILESTONE): Class Cab Templates + Integer Monotone Hit-Curve Resolution Table.
    /// </summary>
    public sealed class TacSimWaveVWCabTemplatesAndHitCurveResolutionTests
    {
        private static TacSimTradeAndShipState BuildWaveVWTradeFixture(string venue = "ceres")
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
        public void ClassCabTemplatesAdvisor_ReportsTwoTemplatesOneBerthPostBindAndClassFence()
        {
            var tpl = TacSimEconomyParsers.BuildClassCabTemplatesRulesAdvisor(BuildWaveVWTradeFixture());
            Assert.AreEqual("class_cab_templates_rules_ready", tpl.Status);
            Assert.AreEqual(1, tpl.CabTemplatesVersion);
            Assert.AreEqual(2, tpl.KnownCabTemplatesCount);
            Assert.AreEqual(1, tpl.CabBerthsCount);
            Assert.IsTrue(tpl.AppliedPostBindingWithoutMovingMassBudget);
            Assert.IsTrue(tpl.RefusesDoubleTemplatedOrSelfAuthoredDesigns);
            Assert.AreEqual(3, tpl.Rules.Count);
            Assert.AreEqual("+yard", tpl.CheckYardCommand);
            Assert.AreEqual("+bay ship", tpl.CheckBayShipCommand);
            Assert.AreEqual("+ship", tpl.CheckShipCommand);
        }

        [Test]
        public void HitCurveResolutionTableAdvisor_ReportsPointsXMaxErrorWeightsBeamDefaultAndMonotonicity()
        {
            var rsl = TacSimEconomyParsers.BuildHitCurveResolutionTableRulesAdvisor(BuildWaveVWTradeFixture());
            Assert.AreEqual("hit_curve_resolution_table_rules_ready", rsl.Status);
            Assert.AreEqual(1000, rsl.ProbabilityPermilleUnit);
            Assert.AreEqual(32, rsl.MaxHitCurvePoints);
            Assert.AreEqual(1000000, rsl.MaxHitCurveX);
            Assert.AreEqual(10000, rsl.MaxErrorWeightPermille);
            Assert.AreEqual(1000, rsl.DefaultBeamAttenuationPermille);
            Assert.AreEqual(5, rsl.ErrorTermWeightsCount);
            Assert.IsTrue(rsl.MonotoneByValidationAndClampedToMinMax);
            Assert.IsTrue(rsl.IntegerArithmeticSharedWithCockpitOdds);
            Assert.AreEqual(3, rsl.Rules.Count);
            Assert.AreEqual("+sortie/plans", rsl.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", rsl.CheckMindsCommand);
            Assert.AreEqual("+works", rsl.CheckWorksCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVWButtonsAndResetsState()
        {
            var root = new GameObject("WaveVWRoot");
            try
            {
                var trade = BuildWaveVWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestClassCabTemplatesRules);
                Assert.AreEqual("class_cab_templates_rules_ready", panels.LatestClassCabTemplatesRules.Status);
                Assert.IsNotNull(panels.LatestHitCurveResolutionTableRules);
                Assert.AreEqual("hit_curve_resolution_table_rules_ready", panels.LatestHitCurveResolutionTableRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_tpl_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_tpl_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_tpl_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_rsl_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_rsl_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_rsl_works", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+yard",
                        "+bay ship",
                        "+ship",
                        "+sortie/plans",
                        "+minds",
                        "+works",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestClassCabTemplatesRules);
                Assert.IsNull(panels.LatestHitCurveResolutionTableRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
