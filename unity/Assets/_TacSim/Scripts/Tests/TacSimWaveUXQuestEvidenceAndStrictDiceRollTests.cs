using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UX (PR 185 MILESTONE): Quest Owner-Receipt Evidence + Strict Generic Dice Roll.
    /// </summary>
    public sealed class TacSimWaveUXQuestEvidenceAndStrictDiceRollTests
    {
        private static TacSimTradeAndShipState BuildWaveUXTradeFixture(string venue = "ceres")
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
        public void QuestOwnerReceiptEvidenceAdvisor_ReportsTradeBookCapsMineCommoditiesAndElevenProofKinds()
        {
            var qst = TacSimEconomyParsers.BuildQuestOwnerReceiptEvidenceRulesAdvisor(BuildWaveUXTradeFixture());
            Assert.AreEqual("quest_owner_receipt_evidence_rules_ready", qst.Status);
            Assert.AreEqual(8192, qst.MaxTradeBooks);
            Assert.AreEqual(128, qst.MaxWatches);
            Assert.AreEqual(8, qst.MaxPurchaseHolds);
            Assert.AreEqual(32, qst.MaxCumulativeReceipts);
            Assert.AreEqual(262144, qst.MaxTradeBytes);
            Assert.AreEqual(16, qst.MaxUniqueMineCommodities);
            Assert.AreEqual(11, qst.ObjectiveProofVariantsCount);
            Assert.AreEqual(3, qst.Rules.Count);
            Assert.AreEqual("+quest", qst.CheckQuestCommand);
            Assert.AreEqual("+market", qst.CheckMarketCommand);
            Assert.AreEqual("+survey", qst.CheckSurveyCommand);
        }

        [Test]
        public void StrictDiceRollAdvisor_ReportsPureExpressionsPreEvalLimitsKeyedHashCombatAndTurnGate()
        {
            var rll = TacSimEconomyParsers.BuildStrictDiceRollRulesAdvisor(BuildWaveUXTradeFixture());
            Assert.AreEqual("strict_dice_roll_rules_ready", rll.Status);
            Assert.IsTrue(rll.UsesPureDiceExpressionsZeroLegacyPools);
            Assert.IsTrue(rll.EnforcesLimitsBeforeEvaluation);
            Assert.IsTrue(rll.CombatUsesKeyedHashNeverDice);
            Assert.IsTrue(rll.SceneClassTurnGatedInTimestop);
            Assert.IsTrue(rll.SharesSeededStreamWithNpcChecks);
            Assert.AreEqual(3, rll.Rules.Count);
            Assert.AreEqual("+sortie/plans", rll.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", rll.CheckSortieCrewCommand);
            Assert.AreEqual("+quest", rll.CheckQuestCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUXButtonsAndResetsState()
        {
            var root = new GameObject("WaveUXRoot");
            try
            {
                var trade = BuildWaveUXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestQuestOwnerReceiptEvidenceRules);
                Assert.AreEqual("quest_owner_receipt_evidence_rules_ready", panels.LatestQuestOwnerReceiptEvidenceRules.Status);
                Assert.IsNotNull(panels.LatestStrictDiceRollRules);
                Assert.AreEqual("strict_dice_roll_rules_ready", panels.LatestStrictDiceRollRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("qst_evd_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("qst_evd_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("qst_evd_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_rll_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_rll_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_rll_quest", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+quest",
                        "+market",
                        "+survey",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+quest",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestQuestOwnerReceiptEvidenceRules);
                Assert.IsNull(panels.LatestStrictDiceRollRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
