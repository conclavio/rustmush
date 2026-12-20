using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RV (PR 105): Arena Linkdead Catch-Up Report & Reclaim Baseline + Squad Order Watch Attribution Rules.
    /// </summary>
    public sealed class TacSimWaveRVArenaCatchupAndOrderWatchTests
    {
        private static TacSimTradeAndShipState BuildWaveRVTradeFixture(string venue = "ceres")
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
        public void ArenaCatchupReportAdvisor_ReportsGraceBaselineCapsAndUnhashedView()
        {
            var catchup = TacSimEconomyParsers.BuildArenaCatchupReportRulesAdvisor(BuildWaveRVTradeFixture());
            Assert.AreEqual("arena_catchup_rules_ready", catchup.Status);
            Assert.AreEqual(300, catchup.LinkdeadGraceSecs);
            Assert.AreEqual(12, catchup.MaxCatchupContactsPerList);
            Assert.AreEqual(6, catchup.MaxCatchupSections);
            Assert.AreEqual(6, catchup.MaxCatchupWeapons);
            Assert.IsTrue(catchup.BaselineCapturedOnFirstDrop);
            Assert.IsTrue(catchup.MeasuredBeforeReclaimPulseMotion);
            Assert.IsTrue(catchup.ExcludedFromMatchStateHash);
            Assert.AreEqual(3, catchup.Rules.Count);
            Assert.AreEqual("+sortie/crew", catchup.CheckCrewCommand);
            Assert.AreEqual("+minds", catchup.CheckMindsCommand);
            Assert.AreEqual("+tv", catchup.CheckTvCommand);
        }

        [Test]
        public void OrderWatchAttributionAdvisor_ReportsSixObjectivesTombstonesAndRecordOnlyScope()
        {
            var watch = TacSimEconomyParsers.BuildOrderWatchAttributionRulesAdvisor(BuildWaveRVTradeFixture());
            Assert.AreEqual("order_watch_rules_ready", watch.Status);
            Assert.AreEqual(6, watch.TrackedOrderObjectiveCount);
            Assert.IsTrue(watch.TombstoneBlocksSupersededOrders);
            Assert.IsTrue(watch.Sha256RequestIdentity);
            Assert.IsTrue(watch.RecordOnlyNotCommandAuthority);
            Assert.IsTrue(watch.BoundedPairsRejectOverflow);
            Assert.AreEqual(3, watch.Rules.Count);
            Assert.AreEqual("+sortie/plans", watch.CheckPlansCommand);
            Assert.AreEqual("+minds", watch.CheckMindsCommand);
            Assert.AreEqual("+sortie/crew", watch.CheckCrewCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRVButtonsAndResetsState()
        {
            var root = new GameObject("WaveRVRoot");
            try
            {
                var trade = BuildWaveRVTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestArenaCatchupReportRules);
                Assert.AreEqual("arena_catchup_rules_ready", panels.LatestArenaCatchupReportRules.Status);
                Assert.IsNotNull(panels.LatestOrderWatchAttributionRules);
                Assert.AreEqual("order_watch_rules_ready", panels.LatestOrderWatchAttributionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_catchup_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_catchup_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_catchup_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("order_watch_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("order_watch_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("order_watch_crew", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/crew",
                        "+minds",
                        "+tv",
                        "+sortie/plans",
                        "+minds",
                        "+sortie/crew"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestArenaCatchupReportRules);
                Assert.IsNull(panels.LatestOrderWatchAttributionRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
