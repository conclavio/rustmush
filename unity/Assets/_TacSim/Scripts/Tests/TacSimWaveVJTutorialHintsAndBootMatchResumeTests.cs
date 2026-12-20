using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VJ (PR 197): First-Time Tutorial Hints + Two-Phase Boot Match Resume.
    /// </summary>
    public sealed class TacSimWaveVJTutorialHintsAndBootMatchResumeTests
    {
        private static TacSimTradeAndShipState BuildWaveVJTradeFixture(string venue = "ceres")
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
        public void FirstTimeTutorialHintsAdvisor_ReportsSevenPointsColumnCapAccountScopeAndOnceMeansOnce()
        {
            var tut = TacSimEconomyParsers.BuildFirstTimeTutorialHintsRulesAdvisor(BuildWaveVJTradeFixture());
            Assert.AreEqual("first_time_tutorial_hints_rules_ready", tut.Status);
            Assert.AreEqual(7, tut.HintPointsCount);
            Assert.AreEqual(120, tut.MaxHintLineColumns);
            Assert.IsTrue(tut.ScopedPerGatewayAccountNeverPerAlt);
            Assert.IsTrue(tut.ZeroInterpolationObserverSafe);
            Assert.IsTrue(tut.OnceMeansOnceToggleNeverRearms);
            Assert.AreEqual(3, tut.Rules.Count);
            Assert.AreEqual("+quest", tut.CheckQuestCommand);
            Assert.AreEqual("+sortie/plans", tut.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", tut.CheckMindsCommand);
        }

        [Test]
        public void BootMatchResumeAdvisor_ReportsTwoPhasesTwentyOneRefusalsResumeOnceAndMindRelease()
        {
            var rsm = TacSimEconomyParsers.BuildBootMatchResumeRulesAdvisor(BuildWaveVJTradeFixture());
            Assert.AreEqual("boot_match_resume_rules_ready", rsm.Status);
            Assert.AreEqual(2, rsm.BootPhasesCount);
            Assert.AreEqual(21, rsm.ClosedResumeRefusalsCount);
            Assert.IsTrue(rsm.ResumesAtMostOncePerSnapshot);
            Assert.IsTrue(rsm.RewindsToLastSnapshotAndTruncatesAbandonedTape);
            Assert.IsTrue(rsm.ReleasesSeatsToSealedMindOnResume);
            Assert.AreEqual(3, rsm.Rules.Count);
            Assert.AreEqual("+sortie/plans", rsm.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", rsm.CheckMindsCommand);
            Assert.AreEqual("+sortie/crew", rsm.CheckSortieCrewCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVJButtonsAndResetsState()
        {
            var root = new GameObject("WaveVJRoot");
            try
            {
                var trade = BuildWaveVJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFirstTimeTutorialHintsRules);
                Assert.AreEqual("first_time_tutorial_hints_rules_ready", panels.LatestFirstTimeTutorialHintsRules.Status);
                Assert.IsNotNull(panels.LatestBootMatchResumeRules);
                Assert.AreEqual("boot_match_resume_rules_ready", panels.LatestBootMatchResumeRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tut_hnt_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tut_hnt_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tut_hnt_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_rsm_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_rsm_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_rsm_crew", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+quest",
                        "+sortie/plans",
                        "+minds",
                        "+sortie/plans",
                        "+minds",
                        "+sortie/crew",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFirstTimeTutorialHintsRules);
                Assert.IsNull(panels.LatestBootMatchResumeRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
