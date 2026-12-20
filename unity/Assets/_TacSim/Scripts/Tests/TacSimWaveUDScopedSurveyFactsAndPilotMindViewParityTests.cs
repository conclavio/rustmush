using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UD (PR 165 MILESTONE): Scoped Survey Commission Facts + Pilot/Mind Single-Formatter View Parity.
    /// </summary>
    public sealed class TacSimWaveUDScopedSurveyFactsAndPilotMindViewParityTests
    {
        private static TacSimTradeAndShipState BuildWaveUDTradeFixture(string venue = "ceres")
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
        public void ScopedSurveyFactsAdvisor_ReportsNamespaceTwoFactsExactScopeZeroChartLeakAndIsolatedHandles()
        {
            var fct = TacSimEconomyParsers.BuildScopedSurveyFactsRulesAdvisor(BuildWaveUDTradeFixture());
            Assert.AreEqual("scoped_survey_facts_rules_ready", fct.Status);
            Assert.AreEqual("tacsim.survey", fct.ProviderNamespace);
            Assert.AreEqual(2, fct.FactKindsCount);
            Assert.IsTrue(fct.AlwaysRequiresExactContractScope);
            Assert.IsTrue(fct.ZeroChartDataExposedInFactDescriptor);
            Assert.IsTrue(fct.ProducerAndEconomyReaderHandlesIsolated);
            Assert.AreEqual(3, fct.Rules.Count);
            Assert.AreEqual("+survey", fct.CheckSurveyCommand);
            Assert.AreEqual("+chart/ground", fct.CheckGroundChartCommand);
            Assert.AreEqual("+tv", fct.CheckTvCommand);
        }

        [Test]
        public void PilotMindViewParityAdvisor_ReportsFourGlyphsSingleFormatterSeparateCadenceAndObserverRule()
        {
            var vw = TacSimEconomyParsers.BuildPilotMindViewParityRulesAdvisor(BuildWaveUDTradeFixture());
            Assert.AreEqual("pilot_mind_view_parity_rules_ready", vw.Status);
            Assert.AreEqual(4, vw.ViewGlyphsCount);
            Assert.IsTrue(vw.SingleFormatterSharedByPilotAndMind);
            Assert.IsTrue(vw.SeparateRangeHysteresisCadencesPerReader);
            Assert.IsTrue(vw.HidesTargetObjIdNameAndUnknownTeam);
            Assert.IsTrue(vw.IncludesAspectWordAndDefaultWeaponOdds);
            Assert.AreEqual(3, vw.Rules.Count);
            Assert.AreEqual("+sortie/plans", vw.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", vw.CheckMindsCommand);
            Assert.AreEqual("+tv", vw.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUDButtonsAndResetsState()
        {
            var root = new GameObject("WaveUDRoot");
            try
            {
                var trade = BuildWaveUDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestScopedSurveyFactsRules);
                Assert.AreEqual("scoped_survey_facts_rules_ready", panels.LatestScopedSurveyFactsRules.Status);
                Assert.IsNotNull(panels.LatestPilotMindViewParityRules);
                Assert.AreEqual("pilot_mind_view_parity_rules_ready", panels.LatestPilotMindViewParityRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srv_fct_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srv_fct_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srv_fct_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vw_prt_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vw_prt_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vw_prt_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+survey",
                        "+chart/ground",
                        "+tv",
                        "+sortie/plans",
                        "+minds",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestScopedSurveyFactsRules);
                Assert.IsNull(panels.LatestPilotMindViewParityRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
