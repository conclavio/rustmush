using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WH (PR 221): Arena Keyed-Hash RNG + Absent-Player Mind Rule &amp; Guard Leash.
    /// </summary>
    public sealed class TacSimWaveWHArenaRngAndAbsentMindTests
    {
        private static TacSimTradeAndShipState BuildWaveWHTradeFixture(string venue = "ceres")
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
        public void ArenaKeyedHashRngRulesAdvisor_ExposesSevenLabelsExactRoundTripAndSha256ContactPrf()
        {
            var plan = TacSimEconomyParsers.BuildArenaKeyedHashRngRulesAdvisor(BuildWaveWHTradeFixture());

            Assert.AreEqual("arena_keyed_hash_rng_rules_ready", plan.Status);
            Assert.AreEqual(7, plan.PinnedLabelKindsCount);
            Assert.IsTrue(plan.StatelessKeyedDrawNeverShiftsNeighbors);
            Assert.IsTrue(plan.CanonicalDecimalRoundTripExact);
            Assert.IsTrue(plan.ContactIdsDomainSeparatedSha256Prf);
            Assert.IsTrue(plan.EpochSaltedReacquisitionIsolation);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void ArenaAbsentPlayerMindRulesAdvisor_ExposesLeashPosturesDenialsAndZeroLeakage()
        {
            var plan = TacSimEconomyParsers.BuildArenaAbsentPlayerMindRulesAdvisor(BuildWaveWHTradeFixture());

            Assert.AreEqual("arena_absent_player_mind_rules_ready", plan.Status);
            Assert.AreEqual(10, plan.GuardLeashCells);
            Assert.AreEqual(3, plan.PosturesCount);
            Assert.AreEqual(4, plan.DeniedReasonsCount);
            Assert.IsTrue(plan.NeverOpensFireFirstMinesOrTrades);
            Assert.IsTrue(plan.GuardDegradesToReturnWhenDefenseless);
            Assert.IsTrue(plan.ZeroPostureOrAbsentLeakToAttackers);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWHButtonsAndResetsState()
        {
            var root = new GameObject("WaveWHRoot");
            try
            {
                var trade = BuildWaveWHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestArenaKeyedHashRngRules);
                Assert.AreEqual("arena_keyed_hash_rng_rules_ready", panels.LatestArenaKeyedHashRngRules.Status);
                Assert.IsNotNull(panels.LatestArenaAbsentPlayerMindRules);
                Assert.AreEqual("arena_absent_player_mind_rules_ready", panels.LatestArenaAbsentPlayerMindRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_rng_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_rng_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_rng_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_abs_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_abs_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_abs_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+minds",
                        "+ship",
                        "+sortie/plans",
                        "+minds",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestArenaKeyedHashRngRules);
                Assert.IsNull(panels.LatestArenaAbsentPlayerMindRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
