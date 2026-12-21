using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WQ (PR 230): Onboard Engineering Ship Sim Bay + Match Record Lifecycle & Disjoint Persistence.
    /// </summary>
    public sealed class TacSimWaveWQOnboardShipSimAndMatchRecordTests
    {
        private static TacSimTradeAndShipState BuildWaveWQTradeFixture(string venue = "ceres")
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
        public void OnboardShipSimBayRulesAdvisor_ExposesPodsLeaderboardDelayAndVirtualUnits()
        {
            var plan = TacSimEconomyParsers.BuildOnboardShipSimBayRulesAdvisor(BuildWaveWQTradeFixture());

            Assert.AreEqual("onboard_ship_sim_bay_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.CommercialMaxPods);
            Assert.AreEqual(4, plan.NavalMaxPods);
            Assert.AreEqual(20, plan.MaxEntriesPerDrillLeaderboard);
            Assert.AreEqual(10, plan.MaxLocalShipHistoryEntries);
            Assert.AreEqual(222, plan.NominalBeltDelayIcSecs);
            Assert.IsTrue(plan.EphemeralVirtualUnitsNeverRiskIcCustody);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void MatchRecordLifecycleRulesAdvisor_ExposesStatesDocsDisjointKeysAndPrivacy()
        {
            var plan = TacSimEconomyParsers.BuildMatchRecordLifecycleRulesAdvisor(BuildWaveWQTradeFixture());

            Assert.AreEqual("match_record_lifecycle_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.LifecycleStatesCount);
            Assert.AreEqual(3, plan.TerminalStatesCount);
            Assert.AreEqual(2, plan.RunningDocumentsCount);
            Assert.AreEqual(4, plan.DisjointKeyParsersCount);
            Assert.IsTrue(plan.BootOnlyReadableStrictUnknownKeyRefusal);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+quest", plan.CheckQuestCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWQButtonsAndResetsState()
        {
            var root = new GameObject("WaveWQRoot");
            try
            {
                var trade = BuildWaveWQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOnboardShipSimBayRules);
                Assert.AreEqual("onboard_ship_sim_bay_rules_ready", panels.LatestOnboardShipSimBayRules.Status);
                Assert.IsNotNull(panels.LatestMatchRecordLifecycleRules);
                Assert.AreEqual("match_record_lifecycle_rules_ready", panels.LatestMatchRecordLifecycleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_shp_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_shp_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_shp_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_rec_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_rec_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_rec_quest", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+sortie/plans",
                        "+coop",
                        "+sortie/plans",
                        "+ship",
                        "+quest"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOnboardShipSimBayRules);
                Assert.IsNull(panels.LatestMatchRecordLifecycleRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mtc_shp_ship", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mtc_rec_plans", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
