using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SM (PR 122): Claim Tenure Hand-Evidence & Cooling + Haul-Bound Escort Continuity & Linkdead Cap.
    /// </summary>
    public sealed class TacSimWaveSMClaimTenureAndHaulEscortTests
    {
        private static TacSimTradeAndShipState BuildWaveSMTradeFixture(string venue = "ceres")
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
        public void ClaimTenureEvidenceAdvisor_ReportsTermCoolingFloorAndHandOnlyRule()
        {
            var tenure = TacSimEconomyParsers.BuildClaimTenureEvidenceRulesAdvisor(BuildWaveSMTradeFixture());
            Assert.AreEqual("claim_tenure_rules_ready", tenure.Status);
            Assert.AreEqual(168, tenure.ClaimTermIcDays);
            Assert.AreEqual(168, tenure.CoolingTermIcDays);
            Assert.AreEqual(30, tenure.ContestWindowIcDays);
            Assert.AreEqual(50, tenure.WorkedFloorTonnes);
            Assert.AreEqual(100, tenure.RegistrarPaperSuspendTonnes);
            Assert.AreEqual(2, tenure.MaxLiveClaimsPerAccount);
            Assert.AreEqual(3600, tenure.ClaimFeeWindowRealSecs);
            Assert.AreEqual(512, tenure.MaxHeardScanRows);
            Assert.IsTrue(tenure.AutomatedPlanEvidenceNeverQualifies);
            Assert.AreEqual(3, tenure.Rules.Count);
            Assert.AreEqual("+chart/ground", tenure.CheckGroundChartCommand);
            Assert.AreEqual("+tv", tenure.CheckTvCommand);
            Assert.AreEqual("+survey", tenure.CheckSurveyCommand);
        }

        [Test]
        public void HaulEscortAdvisor_ReportsPresenceGraceLinkdeadCapAndMultiHop()
        {
            var escort = TacSimEconomyParsers.BuildHaulEscortRulesAdvisor(BuildWaveSMTradeFixture());
            Assert.AreEqual("haul_escort_rules_ready", escort.Status);
            Assert.AreEqual(28, escort.AcceptAndTermIcDays);
            Assert.AreEqual(900, escort.NearPresencePermille);
            Assert.AreEqual(3600, escort.DepartTogetherIcSecs);
            Assert.AreEqual(60, escort.LaunchGraceWallSecs);
            Assert.AreEqual(7200, escort.LinkdeadGraceCapIcSecs);
            Assert.AreEqual(16, escort.MaxOpenEscortsPerActor);
            Assert.AreEqual(512, escort.MaxOpenEscortsGlobal);
            Assert.AreEqual(10000, escort.BondThresholdMajorCr);
            Assert.IsTrue(escort.DockedBetweenHopsCountsNeitherTotal);
            Assert.AreEqual(3, escort.Rules.Count);
            Assert.AreEqual("+market", escort.CheckMarketCommand);
            Assert.AreEqual("+ship", escort.CheckShipCommand);
            Assert.AreEqual("+chart", escort.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSMButtonsAndResetsState()
        {
            var root = new GameObject("WaveSMRoot");
            try
            {
                var trade = BuildWaveSMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestClaimTenureEvidenceRules);
                Assert.AreEqual("claim_tenure_rules_ready", panels.LatestClaimTenureEvidenceRules.Status);
                Assert.IsNotNull(panels.LatestHaulEscortRules);
                Assert.AreEqual("haul_escort_rules_ready", panels.LatestHaulEscortRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("claim_tenure_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("claim_tenure_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("claim_tenure_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_escort_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_escort_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_escort_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+tv",
                        "+survey",
                        "+market",
                        "+ship",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestClaimTenureEvidenceRules);
                Assert.IsNull(panels.LatestHaulEscortRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
