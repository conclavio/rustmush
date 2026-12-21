using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XY (PR 264): Zero-Sum Money Census + Graded 4-Level Economy Escalation Ladder.
    /// </summary>
    public sealed class TacSimWaveXYMoneyCensusAndEscalationLadderTests
    {
        private static TacSimTradeAndShipState BuildWaveXYTradeFixture(string venue = "ceres")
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
        public void EconomyMoneyCensusRulesAdvisor_Exposes168Rows4Currencies5ClassesAndZeroSumIdentity()
        {
            var plan = TacSimEconomyParsers.BuildEconomyMoneyCensusRulesAdvisor(BuildWaveXYTradeFixture());

            Assert.AreEqual("economy_money_census_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.CensusSchemaVersion);
            Assert.AreEqual(86400, plan.IcDaySecs);
            Assert.AreEqual(168, plan.MaxRowsPerInstrument);
            Assert.AreEqual(4, plan.MaxTrackedInstruments);
            Assert.AreEqual(262144, plan.MaxAccountsScannedPerReading);
            Assert.AreEqual(256, plan.MaxSystemAccountsNamed);
            Assert.AreEqual(5, plan.HoldingClassesCount);
            Assert.AreEqual(7, plan.DefaultShownRows);
            Assert.AreEqual(28, plan.MaxShownRows);
            Assert.IsTrue(plan.ZeroSumHoldingsPlusSystemBalancesIdentity);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyEscalationLadderRulesAdvisor_Exposes4Levels9KindsBootCapAnd7DayGc()
        {
            var plan = TacSimEconomyParsers.BuildEconomyEscalationLadderRulesAdvisor(BuildWaveXYTradeFixture());

            Assert.AreEqual("economy_escalation_ladder_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.LadderLevelsCount);
            Assert.AreEqual(9, plan.EscalationKindsCount);
            Assert.AreEqual(1024, plan.MaxEscalationContextBytes);
            Assert.AreEqual(4, plan.MaxRecommendedCommands);
            Assert.AreEqual(604800, plan.EscalationGcAfterRealSecs);
            Assert.AreEqual(16, plan.MaxBootEscalations);
            Assert.IsTrue(plan.Level2SuspendsOnlyAffectedSubjectNeverWholeWorld);
            Assert.IsTrue(plan.UnreadableLeafEscalationSkippedLoudlyAtBoot);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXYButtonsAndResetsState()
        {
            var root = new GameObject("WaveXYRoot");
            try
            {
                var trade = BuildWaveXYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyMoneyCensusRules);
                Assert.AreEqual("economy_money_census_rules_ready", panels.LatestEconomyMoneyCensusRules.Status);
                Assert.IsNotNull(panels.LatestEconomyEscalationLadderRules);
                Assert.AreEqual("economy_escalation_ladder_rules_ready", panels.LatestEconomyEscalationLadderRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_cns_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_cns_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_cns_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_esc_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_esc_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_esc_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+credit",
                        "+coop",
                        "+credit",
                        "+market",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyMoneyCensusRules);
                Assert.IsNull(panels.LatestEconomyEscalationLadderRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_cns_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_esc_credit", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
