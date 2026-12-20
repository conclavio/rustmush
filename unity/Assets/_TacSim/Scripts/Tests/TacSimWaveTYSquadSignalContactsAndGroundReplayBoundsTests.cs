using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TY (PR 160 MILESTONE): Squad Signal Contacts & Arena-Time Deliberation + Ground Replay Tape Bounds.
    /// </summary>
    public sealed class TacSimWaveTYSquadSignalContactsAndGroundReplayBoundsTests
    {
        private static TacSimTradeAndShipState BuildWaveTYTradeFixture(string venue = "ceres")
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
        public void SquadSignalContactsAdvisor_ReportsTwelveContactsThreeReasonsArenaFloorNonBlockingAndObserverSafe()
        {
            var sig = TacSimEconomyParsers.BuildSquadSignalContactsRulesAdvisor(BuildWaveTYTradeFixture());
            Assert.AreEqual("squad_signal_contacts_rules_ready", sig.Status);
            Assert.AreEqual(12, sig.MaxSignalContacts);
            Assert.AreEqual(3, sig.SignalReasonsCount);
            Assert.IsTrue(sig.DeliberationFloorEnforcedInArenaTime);
            Assert.IsTrue(sig.NeverBlocksPulseOnProviderFailure);
            Assert.IsTrue(sig.MemberOrdinalsHideRawObjectIdsAndObjectiveClock);
            Assert.AreEqual(3, sig.Rules.Count);
            Assert.AreEqual("+sortie/plans", sig.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", sig.CheckSortieCrewCommand);
            Assert.AreEqual("+minds", sig.CheckMindsCommand);
        }

        [Test]
        public void GroundReplayTapeBoundsAdvisor_ReportsOneMillionCellsFourThousandNodesTwentySixHomesAndZeroLiveLookup()
        {
            var rpl = TacSimEconomyParsers.BuildGroundReplayTapeBoundsRulesAdvisor(BuildWaveTYTradeFixture());
            Assert.AreEqual("ground_replay_tape_bounds_rules_ready", rpl.Status);
            Assert.AreEqual(1048576, rpl.MaxCells);
            Assert.AreEqual(4096, rpl.MaxNodes);
            Assert.AreEqual(26, rpl.MaxHomes);
            Assert.AreEqual(128, rpl.MaxWordBytes);
            Assert.IsTrue(rpl.ZeroLiveContentLookupOnReplay);
            Assert.AreEqual(3, rpl.Rules.Count);
            Assert.AreEqual("+sortie/plans", rpl.CheckSortiePlansCommand);
            Assert.AreEqual("+chart/ground", rpl.CheckGroundChartCommand);
            Assert.AreEqual("+tv", rpl.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTYButtonsAndResetsState()
        {
            var root = new GameObject("WaveTYRoot");
            try
            {
                var trade = BuildWaveTYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSquadSignalContactsRules);
                Assert.AreEqual("squad_signal_contacts_rules_ready", panels.LatestSquadSignalContactsRules.Status);
                Assert.IsNotNull(panels.LatestGroundReplayTapeBoundsRules);
                Assert.AreEqual("ground_replay_tape_bounds_rules_ready", panels.LatestGroundReplayTapeBoundsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sig_cmd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sig_cmd_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sig_cmd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rpl_gnd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rpl_gnd_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rpl_gnd_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds",
                        "+sortie/plans",
                        "+chart/ground",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSquadSignalContactsRules);
                Assert.IsNull(panels.LatestGroundReplayTapeBoundsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
