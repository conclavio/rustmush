using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TP (PR 151): Native Station-Rule Grammar &amp; Compact Floor + Ore Pocket Cursor &amp; Deposit Re-Roll Ledger.
    /// </summary>
    public sealed class TacSimWaveTPStationRuleGrammarAndPocketCursorRerollTests
    {
        private static TacSimTradeAndShipState BuildWaveTPTradeFixture(string venue = "ceres")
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
        public void StationRuleGrammarAdvisor_ReportsFourPredicatesOneKiBTenKmSixSlotsAndCompactFloor()
        {
            var rul = TacSimEconomyParsers.BuildStationRuleGrammarRulesAdvisor(BuildWaveTPTradeFixture());
            Assert.AreEqual("station_rule_grammar_rules_ready", rul.Status);
            Assert.AreEqual(4, rul.MaxRulePredicates);
            Assert.AreEqual(1024, rul.MaxRuleCommandBytes);
            Assert.AreEqual(10000, rul.MaxRuleRangeMeters);
            Assert.AreEqual(6, rul.MaxRuleSlots);
            Assert.IsTrue(rul.CompactFloorRefusedNeverSilentlyClamped);
            Assert.AreEqual(3, rul.Rules.Count);
            Assert.AreEqual("+minds", rul.CheckMindsCommand);
            Assert.AreEqual("+core", rul.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", rul.CheckSortiePlansCommand);
        }

        [Test]
        public void PocketCursorRerollAdvisor_ReportsSixtyFourRowsTwentyFourTonnesAuditAndRerollPreservation()
        {
            var cur = TacSimEconomyParsers.BuildPocketCursorRerollRulesAdvisor(BuildWaveTPTradeFixture());
            Assert.AreEqual("pocket_cursor_reroll_rules_ready", cur.Status);
            Assert.AreEqual(64, cur.MaxCursorRows);
            Assert.AreEqual(24, cur.MaxPocketTonnes);
            Assert.AreEqual(1024, cur.MaxPocketNumberWideSite);
            Assert.AreEqual(60, cur.IndustrySweepAuditSeconds);
            Assert.IsTrue(cur.RerollPreservesWorkedTonnesAndLockedPockets);
            Assert.AreEqual(3, cur.Rules.Count);
            Assert.AreEqual("+chart/ground", cur.CheckGroundChartCommand);
            Assert.AreEqual("+tv", cur.CheckTvCommand);
            Assert.AreEqual("+survey", cur.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTPButtonsAndResetsState()
        {
            var root = new GameObject("WaveTPRoot");
            try
            {
                var trade = BuildWaveTPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestStationRuleGrammarRules);
                Assert.AreEqual("station_rule_grammar_rules_ready", panels.LatestStationRuleGrammarRules.Status);
                Assert.IsNotNull(panels.LatestPocketCursorRerollRules);
                Assert.AreEqual("pocket_cursor_reroll_rules_ready", panels.LatestPocketCursorRerollRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rul_grm_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rul_grm_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rul_grm_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pkt_cur_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pkt_cur_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pkt_cur_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+chart/ground",
                        "+tv",
                        "+survey"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestStationRuleGrammarRules);
                Assert.IsNull(panels.LatestPocketCursorRerollRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
