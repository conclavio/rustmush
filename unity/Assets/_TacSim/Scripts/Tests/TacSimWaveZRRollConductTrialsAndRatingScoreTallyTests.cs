using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZR (PR 309): Role-Trial Conduct Publication Bounds + Procurement Rating Score &amp; Mergeable Page Tally.
    /// </summary>
    public sealed class TacSimWaveZRRollConductTrialsAndRatingScoreTallyTests
    {
        private static TacSimTradeAndShipState BuildWaveZRTradeFixture(string venue = "ceres")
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
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildRollConductTrialBoundsRulesAdvisor_ExposesProofJoinAndCanonicalLimits()
        {
            var plan = TacSimEconomyParsers.BuildRollConductTrialBoundsRulesAdvisor(null);
            Assert.AreEqual("roll_conduct_trial_bounds_rules_ready", plan.Status);
            Assert.AreEqual(8192, plan.JobBytesLimit);
            Assert.AreEqual(4096, plan.ExecutionBytesLimit);
            Assert.AreEqual(4096, plan.ResultBytesLimit);
            Assert.AreEqual(4096, plan.MaxTrials);
            Assert.AreEqual(262144, plan.MaxResultArtifactBytes);
            Assert.AreEqual(60, plan.Repetitions);
            Assert.AreEqual(120000, plan.MaximumSimulationMs);
            Assert.IsTrue(plan.WireRecordsCannotForgeConductTrialProof);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildRollRatingScoreTallyRulesAdvisor_ExposesLowestPassingClassAndMergeableTally()
        {
            var plan = TacSimEconomyParsers.BuildRollRatingScoreTallyRulesAdvisor(null);
            Assert.AreEqual("roll_rating_score_tally_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.RatingClassesCount);
            Assert.AreEqual(1000, plan.PermilleScale);
            Assert.IsTrue(plan.SelectsLowestPassingClassZeroBudgetExceeded);
            Assert.IsTrue(plan.CountsOnlyTrialCaseWinsComputedAtRankingTime);
            Assert.IsTrue(plan.OrderIndependentMergeableAcrossDisjointOwnerPages);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveZRCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZRPanelsTest");
            try
            {
                var trade = BuildWaveZRTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRollConductTrialBoundsRules);
                Assert.AreEqual("roll_conduct_trial_bounds_rules_ready", panels.LatestRollConductTrialBoundsRules.Status);
                Assert.IsNotNull(panels.LatestRollRatingScoreTallyRules);
                Assert.AreEqual("roll_rating_score_tally_rules_ready", panels.LatestRollRatingScoreTallyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_cnd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_cnd_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_cnd_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rtg_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rtg_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_rtg_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+market",
                        "+coop",
                        "+minds",
                        "+market",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRollConductTrialBoundsRules);
                Assert.IsNull(panels.LatestRollRatingScoreTallyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_cnd_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_rtg_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
