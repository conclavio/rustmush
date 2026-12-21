using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XF (PR 245 Milestone): Closed Side Radio Nets + Unified 16-Selector Simulator Lobby Surface.
    /// </summary>
    public sealed class TacSimWaveXFSideNetsAndSimLobbySurfaceTests
    {
        private static TacSimTradeAndShipState BuildWaveXFTradeFixture(string venue = "ceres")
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
        public void MatchSideNetsRulesAdvisor_ExposesTwoClosedNetsCallsignAliasAndCheckoutSweep()
        {
            var plan = TacSimEconomyParsers.BuildMatchSideNetsRulesAdvisor(BuildWaveXFTradeFixture());

            Assert.AreEqual("match_closed_side_radio_nets_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.SideNetsCount);
            Assert.IsTrue(plan.ClosedSeeLockHidesDropoutsFromOpponents);
            Assert.IsTrue(plan.CallsignIsAliasAndTitleWithZeroSystemTraffic);
            Assert.IsTrue(plan.SweptAtCheckoutAndPreservedAcrossLinkDeadDrop);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
        }

        [Test]
        public void SimLobbySurfaceRulesAdvisor_Exposes16Selectors3RoomsAnd1SecondBoardingTick()
        {
            var plan = TacSimEconomyParsers.BuildSimLobbySurfaceRulesAdvisor(BuildWaveXFTradeFixture());

            Assert.AreEqual("match_sim_lobby_surface_rules_ready", plan.Status);
            Assert.AreEqual(16, plan.LobbySelectorsCount);
            Assert.AreEqual(3, plan.ContextualCenterRoomsCount);
            Assert.AreEqual(1, plan.BoardingTickPeriodSeconds);
            Assert.IsTrue(plan.SwitchAndLeadingWordShareOneParserPath);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXFButtonsAndResetsState()
        {
            var root = new GameObject("WaveXFRoot");
            try
            {
                var trade = BuildWaveXFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMatchSideNetsRules);
                Assert.AreEqual("match_closed_side_radio_nets_rules_ready", panels.LatestMatchSideNetsRules.Status);
                Assert.IsNotNull(panels.LatestSimLobbySurfaceRules);
                Assert.AreEqual("match_sim_lobby_surface_rules_ready", panels.LatestSimLobbySurfaceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_net_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_net_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_net_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_sim_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_sim_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_sim_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+sortie/plans",
                        "+minds",
                        "+sortie/plans",
                        "+tv",
                        "+minds"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMatchSideNetsRules);
                Assert.IsNull(panels.LatestSimLobbySurfaceRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mch_net_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mch_sim_plans", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
