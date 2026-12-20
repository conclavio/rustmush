using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WE (PR 218): Pilot Sheet Schema + Generic Dice-Expression Roll Evaluator.
    /// </summary>
    public sealed class TacSimWaveWEPilotSheetSchemaAndDiceRollTests
    {
        private static TacSimTradeAndShipState BuildWaveWETradeFixture(string venue = "ceres")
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
        public void PilotSheetSchemaRulesAdvisor_ExposesSectionsRatingsBoundsAndZeroVitals()
        {
            var plan = TacSimEconomyParsers.BuildPilotSheetSchemaRulesAdvisor(BuildWaveWETradeFixture());

            Assert.AreEqual("pilot_sheet_schema_rules_ready", plan.Status);
            Assert.AreEqual("tacsim", plan.RulesetId);
            Assert.AreEqual(1, plan.SchemaVersion);
            Assert.AreEqual(3, plan.SectionsCount);
            Assert.AreEqual(8, plan.FieldsCount);
            Assert.AreEqual(3, plan.RatingsCount);
            Assert.AreEqual(1, plan.RatingMin);
            Assert.AreEqual(5, plan.RatingMax);
            Assert.AreEqual(64, plan.NameMaxLen);
            Assert.AreEqual(24, plan.CallsignMaxLen);
            Assert.AreEqual(120, plan.ConceptMaxLen);
            Assert.AreEqual(-5, plan.ReputationMin);
            Assert.AreEqual(5, plan.ReputationMax);
            Assert.IsTrue(plan.StandingFieldsStaffOnly);
            Assert.IsTrue(plan.ZeroVitalsOrHealthTrack);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+quest", plan.CheckQuestCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void DiceExpressionRollRulesAdvisor_ExposesStrictLimitsTurnGatingAndSharedRng()
        {
            var plan = TacSimEconomyParsers.BuildDiceExpressionRollRulesAdvisor(BuildWaveWETradeFixture());

            Assert.AreEqual("dice_expression_roll_rules_ready", plan.Status);
            Assert.IsTrue(plan.TurnGatedInTimestopScenes);
            Assert.IsTrue(plan.RefusesOversizedRatherThanSilentCap);
            Assert.IsTrue(plan.DroppedDiceShownInParentheses);
            Assert.IsTrue(plan.SharesSeededStreamWithNpcChecks);
            Assert.IsTrue(plan.TacticalCombatNeverTouchesDice);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+quest", plan.CheckQuestCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWEButtonsAndResetsState()
        {
            var root = new GameObject("WaveWERoot");
            try
            {
                var trade = BuildWaveWETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPilotSheetSchemaRules);
                Assert.AreEqual("pilot_sheet_schema_rules_ready", panels.LatestPilotSheetSchemaRules.Status);
                Assert.IsNotNull(panels.LatestDiceExpressionRollRules);
                Assert.AreEqual("dice_expression_roll_rules_ready", panels.LatestDiceExpressionRollRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_sch_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_sch_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_sch_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_rol_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_rol_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_rol_crew", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+quest",
                        "+credit",
                        "+quest",
                        "+ship",
                        "+sortie/crew",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPilotSheetSchemaRules);
                Assert.IsNull(panels.LatestDiceExpressionRollRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
