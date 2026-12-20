using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TG (PR 142): Criminal Record Standing Penalties &amp; Trade Bars + Adaptive Arena Tempo Clock.
    /// </summary>
    public sealed class TacSimWaveTGRecordStandingPenaltiesAndArenaTempoClockTests
    {
        private static TacSimTradeAndShipState BuildWaveTGTradeFixture(string venue = "ceres")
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
        public void RecordStandingPenaltyAdvisor_ReportsStandingLossesTradeBarsAndWitnessPrivacy()
        {
            var rec = TacSimEconomyParsers.BuildRecordStandingPenaltyRulesAdvisor(BuildWaveTGTradeFixture());
            Assert.AreEqual("record_standing_penalty_rules_ready", rec.Status);
            Assert.AreEqual(-10, rec.RestrictedStandingThreshold);
            Assert.AreEqual(-5, rec.WitnessSaleStandingLoss);
            Assert.AreEqual(-10, rec.PicketRunStandingLoss);
            Assert.AreEqual(-5, rec.UnpaidAuditStandingLoss);
            Assert.IsTrue(rec.PayingFineRestoresZeroStanding);
            Assert.IsTrue(rec.NeverRevealsReporterIdentity);
            Assert.IsTrue(rec.TransitDutyBindsOnlyPastGrace);
            Assert.AreEqual(3, rec.Rules.Count);
            Assert.AreEqual("+market", rec.CheckMarketCommand);
            Assert.AreEqual("+credit", rec.CheckCreditCommand);
            Assert.AreEqual("+ship", rec.CheckShipCommand);
        }

        [Test]
        public void ArenaTempoClockAdvisor_ReportsThreeTemposSubstepFloorAndLagClamp()
        {
            var clk = TacSimEconomyParsers.BuildArenaTempoClockRulesAdvisor(BuildWaveTGTradeFixture());
            Assert.AreEqual("arena_tempo_clock_rules_ready", clk.Status);
            Assert.AreEqual(3, clk.TempoLevelsCount);
            Assert.AreEqual(50, clk.MinSubstepMs);
            Assert.AreEqual(10000, clk.MaxTempoFloorMs);
            Assert.IsTrue(clk.TempoNeverAltersCombatOutcomes);
            Assert.IsTrue(clk.LagClampedAndSkippedNeverStretched);
            Assert.AreEqual(3, clk.Rules.Count);
            Assert.AreEqual("+sortie/plans", clk.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", clk.CheckMindsCommand);
            Assert.AreEqual("+core", clk.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTGButtonsAndResetsState()
        {
            var root = new GameObject("WaveTGRoot");
            try
            {
                var trade = BuildWaveTGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRecordStandingPenaltyRules);
                Assert.AreEqual("record_standing_penalty_rules_ready", panels.LatestRecordStandingPenaltyRules.Status);
                Assert.IsNotNull(panels.LatestArenaTempoClockRules);
                Assert.AreEqual("arena_tempo_clock_rules_ready", panels.LatestArenaTempoClockRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rec_pen_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rec_pen_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rec_pen_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ar_clk_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ar_clk_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ar_clk_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+credit",
                        "+ship",
                        "+sortie/plans",
                        "+minds",
                        "+core"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRecordStandingPenaltyRules);
                Assert.IsNull(panels.LatestArenaTempoClockRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
