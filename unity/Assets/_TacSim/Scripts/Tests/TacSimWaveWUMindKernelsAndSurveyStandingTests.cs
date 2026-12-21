using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WU (PR 234): Thin Native Mind Kernel Wrappers + Paid Survey Standing Receipts.
    /// </summary>
    public sealed class TacSimWaveWUMindKernelsAndSurveyStandingTests
    {
        private static TacSimTradeAndShipState BuildWaveWUTradeFixture(string venue = "ceres")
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
        public void MindNativeKernelWrappersRulesAdvisor_ExposesTurnModuloHelpersAndZeroCaptureLeak()
        {
            var plan = TacSimEconomyParsers.BuildMindNativeKernelWrappersRulesAdvisor(BuildWaveWUTradeFixture());

            Assert.AreEqual("mind_native_kernel_wrappers_rules_ready", plan.Status);
            Assert.AreEqual(360000, plan.FullTurnMillidegrees);
            Assert.AreEqual(6, plan.FreeIntegerHelpersCount);
            Assert.IsTrue(plan.SingleNativeFunctionNoSecondBody);
            Assert.IsTrue(plan.FlatCostContactLookupAndTrackedPickers);
            Assert.IsTrue(plan.HoldHelpersExposeZeroCaptureState);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void SurveyStandingReceiptsRulesAdvisor_ExposesDigestBonusesAndReceiptGate()
        {
            var plan = TacSimEconomyParsers.BuildSurveyStandingReceiptsRulesAdvisor(BuildWaveWUTradeFixture());

            Assert.AreEqual("survey_standing_receipts_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.TermsDigestHexLength);
            Assert.AreEqual(10, plan.RepresentativeTrustBonus);
            Assert.AreEqual(5, plan.RepresentativeDispositionBonus);
            Assert.IsTrue(plan.DurableReceiptsRequiredExcludesCancellations);
            Assert.IsTrue(plan.RequiresActivePublicOrganizationAndSingleFaction);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+survey", plan.CheckSurveyCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWUButtonsAndResetsState()
        {
            var root = new GameObject("WaveWURoot");
            try
            {
                var trade = BuildWaveWUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindNativeKernelWrappersRules);
                Assert.AreEqual("mind_native_kernel_wrappers_rules_ready", panels.LatestMindNativeKernelWrappersRules.Status);
                Assert.IsNotNull(panels.LatestSurveyStandingReceiptsRules);
                Assert.AreEqual("survey_standing_receipts_rules_ready", panels.LatestSurveyStandingReceiptsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_krn_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_krn_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_krn_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_srv_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_srv_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_srv_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+tv",
                        "+survey",
                        "+coop",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindNativeKernelWrappersRules);
                Assert.IsNull(panels.LatestSurveyStandingReceiptsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_krn_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prt_srv_survey", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
