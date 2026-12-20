using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TJ (PR 145): Tycho Mutual Recovery House Arm + Staff Referee Observer Feed Separation.
    /// </summary>
    public sealed class TacSimWaveTJRecoveryHouseArmAndStaffObserverFeedTests
    {
        private static TacSimTradeAndShipState BuildWaveTJTradeFixture(string venue = "ceres")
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
        public void RecoveryHouseArmAdvisor_ReportsSeventeenActsFloatAndClaimConsent()
        {
            var hse = TacSimEconomyParsers.BuildRecoveryHouseArmRulesAdvisor(BuildWaveTJTradeFixture());
            Assert.AreEqual("recovery_house_arm_rules_ready", hse.Status);
            Assert.AreEqual(17, hse.HouseActStatesCount);
            Assert.AreEqual(20000, hse.DispatcherSailFloatCr);
            Assert.IsTrue(hse.ZeroStoredJobProgressStateless);
            Assert.IsTrue(hse.BuysAtRealPortCountersLikePlayers);
            Assert.IsTrue(hse.AsksClaimHolderConsentBeforeOwnedTow);
            Assert.AreEqual(3, hse.Rules.Count);
            Assert.AreEqual("+salvage", hse.CheckSalvageCommand);
            Assert.AreEqual("+bay ship", hse.CheckBayCommand);
            Assert.AreEqual("+market", hse.CheckMarketCommand);
        }

        [Test]
        public void StaffObserverFeedAdvisor_ReportsWatcherCapOneHzIsolationAndIdenticalHash()
        {
            var obs = TacSimEconomyParsers.BuildStaffObserverFeedRulesAdvisor(BuildWaveTJTradeFixture());
            Assert.AreEqual("staff_observer_feed_rules_ready", obs.Status);
            Assert.AreEqual(8, obs.MaxStaffWatchers);
            Assert.AreEqual(1, obs.MaxPublishRatePerArenaSec);
            Assert.AreEqual(16384, obs.WirePayloadCeilingBytes);
            Assert.IsTrue(obs.ContractBlocksPathIntoPilotFeed);
            Assert.IsTrue(obs.WatchedMatchProducesIdenticalHash);
            Assert.AreEqual(3, obs.Rules.Count);
            Assert.AreEqual("+sortie/plans", obs.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", obs.CheckMindsCommand);
            Assert.AreEqual("+chart/ground", obs.CheckGroundChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTJButtonsAndResetsState()
        {
            var root = new GameObject("WaveTJRoot");
            try
            {
                var trade = BuildWaveTJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRecoveryHouseArmRules);
                Assert.AreEqual("recovery_house_arm_rules_ready", panels.LatestRecoveryHouseArmRules.Status);
                Assert.IsNotNull(panels.LatestStaffObserverFeedRules);
                Assert.AreEqual("staff_observer_feed_rules_ready", panels.LatestStaffObserverFeedRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hse_arm_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hse_arm_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hse_arm_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stf_obs_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stf_obs_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("stf_obs_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+salvage",
                        "+bay ship",
                        "+market",
                        "+sortie/plans",
                        "+minds",
                        "+chart/ground"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRecoveryHouseArmRules);
                Assert.IsNull(panels.LatestStaffObserverFeedRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
