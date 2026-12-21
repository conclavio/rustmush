using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UU (PR 182): Block-Level Claim Tenure Log + Port Security Proven Offenses & Quarantine.
    /// </summary>
    public sealed class TacSimWaveUUBlockClaimTenureAndPortSecurityOffensesTests
    {
        private static TacSimTradeAndShipState BuildWaveUUTradeFixture(string venue = "ceres")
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
        public void BlockClaimTenureLogAdvisor_ReportsFamilySixteenRowsZeroDepositLeakAndNonBlockingLog()
        {
            var ten = TacSimEconomyParsers.BuildBlockClaimTenureLogRulesAdvisor(BuildWaveUUTradeFixture());
            Assert.AreEqual("block_claim_tenure_log_rules_ready", ten.Status);
            Assert.AreEqual("tacsim.claims", ten.ClaimsFamilyId);
            Assert.AreEqual(16, ten.MaxClaimLogRowsPerSite);
            Assert.AreEqual(2, ten.PaperStatesCount);
            Assert.IsTrue(ten.ZeroDepositCountOrReserveLeakedPublicly);
            Assert.IsTrue(ten.UnreadableClaimLogDropsWithoutBlocking);
            Assert.AreEqual(3, ten.Rules.Count);
            Assert.AreEqual("+chart/ground", ten.CheckGroundChartCommand);
            Assert.AreEqual("+survey", ten.CheckSurveyCommand);
            Assert.AreEqual("+tv", ten.CheckTvCommand);
        }

        [Test]
        public void PortSecurityProvenOffensesAdvisor_ReportsSalvageFinesTwentyPercentRewardAndTwentyEightDayGrace()
        {
            var sec = TacSimEconomyParsers.BuildPortSecurityProvenOffensesRulesAdvisor(BuildWaveUUTradeFixture());
            Assert.AreEqual("port_security_proven_offenses_rules_ready", sec.Status);
            Assert.AreEqual(500, sec.FinePickupMajorCredits);
            Assert.AreEqual(2000, sec.FineScrapMajorCredits);
            Assert.AreEqual(5000, sec.FineRecoveryMajorCredits);
            Assert.AreEqual(86400, sec.WitnessReportSightIcSeconds);
            Assert.AreEqual(200, sec.ReporterRewardPermille);
            Assert.AreEqual(28, sec.UnpaidFineGraceIcDays);
            Assert.AreEqual(3, sec.Rules.Count);
            Assert.AreEqual("+salvage", sec.CheckSalvageCommand);
            Assert.AreEqual("+ship", sec.CheckShipCommand);
            Assert.AreEqual("+credit", sec.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUUButtonsAndResetsState()
        {
            var root = new GameObject("WaveUURoot");
            try
            {
                var trade = BuildWaveUUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestBlockClaimTenureLogRules);
                Assert.AreEqual("block_claim_tenure_log_rules_ready", panels.LatestBlockClaimTenureLogRules.Status);
                Assert.IsNotNull(panels.LatestPortSecurityProvenOffensesRules);
                Assert.AreEqual("port_security_proven_offenses_rules_ready", panels.LatestPortSecurityProvenOffensesRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("blk_ten_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("blk_ten_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("blk_ten_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_sec_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_sec_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_sec_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+survey",
                        "+tv",
                        "+salvage",
                        "+ship",
                        "+credit",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestBlockClaimTenureLogRules);
                Assert.IsNull(panels.LatestPortSecurityProvenOffensesRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
