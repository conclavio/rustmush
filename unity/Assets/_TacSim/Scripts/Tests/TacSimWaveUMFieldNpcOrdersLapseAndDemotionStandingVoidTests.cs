using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UM (PR 174): Field NPC Orders & Lapse + Demotion Standing & Friendly-Fire Void.
    /// </summary>
    public sealed class TacSimWaveUMFieldNpcOrdersLapseAndDemotionStandingVoidTests
    {
        private static TacSimTradeAndShipState BuildWaveUMTradeFixture(string venue = "ceres")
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
        public void FieldNpcOrdersLapseAdvisor_ReportsFireLeaseGateOwnFrameRekeyAndDurableAbsentLeaderLapse()
        {
            var ord = TacSimEconomyParsers.BuildFieldNpcOrdersLapseRulesAdvisor(BuildWaveUMTradeFixture());
            Assert.AreEqual("field_npc_orders_lapse_rules_ready", ord.Status);
            Assert.IsTrue(ord.EnforcesFireChannelLeaseHoldFireGate);
            Assert.IsTrue(ord.RepliesReadRecipientOwnFrameNeverObjectiveTruth);
            Assert.IsTrue(ord.PressingOrdersLapseDurablyWhenLeaderGone);
            Assert.IsTrue(ord.ConcentrateRevertsToPriorOrderOnTargetLoss);
            Assert.IsTrue(ord.LapsedUnitStandsStillAndAnswersOnlyIfHit);
            Assert.AreEqual(3, ord.Rules.Count);
            Assert.AreEqual("+sortie/crew", ord.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", ord.CheckPlansCommand);
            Assert.AreEqual("+tv", ord.CheckTvCommand);
        }

        [Test]
        public void FieldDemotionStandingVoidAdvisor_ReportsMinusOnePerRoundCapTenAndFriendlyFireVoidWindows()
        {
            var std = TacSimEconomyParsers.BuildFieldDemotionStandingVoidRulesAdvisor(BuildWaveUMTradeFixture());
            Assert.AreEqual("field_demotion_standing_void_rules_ready", std.Status);
            Assert.AreEqual(-1, std.StandingPerRoundDelta);
            Assert.AreEqual(-10, std.StandingPerPairFieldCap);
            Assert.AreEqual(600, std.ConnectedVoidWindowIcSeconds);
            Assert.AreEqual(28, std.AbsentLeaderVoidWindowIcDays);
            Assert.IsTrue(std.PrivateMarkAndVoidFieldWriteZeroStanding);
            Assert.AreEqual(3, std.Rules.Count);
            Assert.AreEqual("+coop", std.CheckCoopCommand);
            Assert.AreEqual("+sortie/plans", std.CheckPlansCommand);
            Assert.AreEqual("+ship", std.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUMButtonsAndResetsState()
        {
            var root = new GameObject("WaveUMRoot");
            try
            {
                var trade = BuildWaveUMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFieldNpcOrdersLapseRules);
                Assert.AreEqual("field_npc_orders_lapse_rules_ready", panels.LatestFieldNpcOrdersLapseRules.Status);
                Assert.IsNotNull(panels.LatestFieldDemotionStandingVoidRules);
                Assert.AreEqual("field_demotion_standing_void_rules_ready", panels.LatestFieldDemotionStandingVoidRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ord_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ord_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ord_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_std_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_std_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_std_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/crew",
                        "+sortie/plans",
                        "+tv",
                        "+coop",
                        "+sortie/plans",
                        "+ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFieldNpcOrdersLapseRules);
                Assert.IsNull(panels.LatestFieldDemotionStandingVoidRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
