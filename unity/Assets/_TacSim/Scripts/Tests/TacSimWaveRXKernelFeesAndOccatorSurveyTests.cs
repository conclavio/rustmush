using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RX (PR 107): Mind Sandbox Kernel Operation Fee Schedule + Occator Finite Survey Commission Board Terms.
    /// </summary>
    public sealed class TacSimWaveRXKernelFeesAndOccatorSurveyTests
    {
        private static TacSimTradeAndShipState BuildWaveRXTradeFixture(string venue = "ceres")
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
        public void MindKernelFeeScheduleAdvisor_ReportsOpFeesAndFreeGetters()
        {
            var fees = TacSimEconomyParsers.BuildMindKernelFeeScheduleAdvisor(BuildWaveRXTradeFixture());
            Assert.AreEqual("mind_kernel_fees_ready", fees.Status);
            Assert.AreEqual(20, fees.FeeThinkSetup);
            Assert.AreEqual(1, fees.FeeReadPlot);
            Assert.AreEqual(2, fees.FeeHealthOrRangesOrRand);
            Assert.AreEqual(4, fees.FeeHostileBase);
            Assert.AreEqual(3, fees.FeeHostilePerRow);
            Assert.AreEqual(4, fees.FeeTerrainOrSpot);
            Assert.AreEqual(20, fees.FeeLineToTrace);
            Assert.AreEqual(30, fees.FeeNavPicker);
            Assert.AreEqual(16, fees.MaxTerrainReadsPerThink);
            Assert.IsTrue(fees.GettersAndStationsFree);
            Assert.AreEqual(3, fees.Rules.Count);
            Assert.AreEqual("+minds", fees.CheckMindsCommand);
            Assert.AreEqual("+core", fees.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", fees.CheckPlansCommand);
        }

        [Test]
        public void OccatorSurveyBoardAdvisor_ReportsFourFiniteOffersAndStandingTerms()
        {
            var surv = TacSimEconomyParsers.BuildOccatorSurveyBoardTermsAdvisor(BuildWaveRXTradeFixture());
            Assert.AreEqual("occator_survey_board_ready", surv.Status);
            Assert.AreEqual(4, surv.ShippedOfferCount);
            Assert.AreEqual(256, surv.PocketsPerCommission);
            Assert.AreEqual(500, surv.RewardMajorCredits);
            Assert.AreEqual(28, surv.TermIcDays);
            Assert.AreEqual(1, surv.SettlementGraceIcDays);
            Assert.AreEqual(10, surv.OccatorStandingGain);
            Assert.AreEqual(1, surv.MaxConcurrentPerAccount);
            Assert.IsTrue(surv.WorkMustStartAfterAcceptance);
            Assert.IsTrue(surv.PaidOfferNeverReopens);
            Assert.AreEqual(3, surv.Rules.Count);
            Assert.AreEqual("+survey", surv.CheckSurveyCommand);
            Assert.AreEqual("+chart/ground", surv.CheckGroundChartCommand);
            Assert.AreEqual("+tv", surv.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRXButtonsAndResetsState()
        {
            var root = new GameObject("WaveRXRoot");
            try
            {
                var trade = BuildWaveRXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindKernelFeeSchedule);
                Assert.AreEqual("mind_kernel_fees_ready", panels.LatestMindKernelFeeSchedule.Status);
                Assert.IsNotNull(panels.LatestOccatorSurveyBoardTerms);
                Assert.AreEqual("occator_survey_board_ready", panels.LatestOccatorSurveyBoardTerms.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kernel_fee_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kernel_fee_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kernel_fee_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("occator_survey_list", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("occator_survey_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("occator_survey_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+survey",
                        "+chart/ground",
                        "+tv"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindKernelFeeSchedule);
                Assert.IsNull(panels.LatestOccatorSurveyBoardTerms);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
