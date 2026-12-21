using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave AAD (PR 321): Campaign Defender Notice Push &amp; Rate-Limit Seam + Housing Offline Private Notice Queue &amp; Reconnect Drain.
    /// </summary>
    public sealed class TacSimWaveAADCampaignDefenderNoticeAndHousingOfflineNoticesTests
    {
        private static TacSimTradeAndShipState BuildWaveAADTradeFixture(string venue = "ceres")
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
        public void BuildCampaignDefenderNoticeRulesAdvisor_ExposesCapsLensOnlyAndOnceBatch()
        {
            var plan = TacSimEconomyParsers.BuildCampaignDefenderNoticeRulesAdvisor(null);
            Assert.AreEqual("campaign_defender_notice_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.MaxNoticeRecipients);
            Assert.AreEqual(32, plan.MaxNoticesPerIssuerWindow);
            Assert.AreEqual(3600, plan.NoticeWindowSecs);
            Assert.IsTrue(plan.PushesOnceAndMarksNoticedInSameBatch);
            Assert.IsTrue(plan.CovertOperationsPushNothingMatchingLens);
            Assert.IsTrue(plan.NeverRevealsObjectiveStakesRosterOrBond);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
        }

        [Test]
        public void BuildHousingOfflineNoticeQueueRulesAdvisor_ExposesFifoBoundsDedupAndDeleteOnDrain()
        {
            var plan = TacSimEconomyParsers.BuildHousingOfflineNoticeQueueRulesAdvisor(null);
            Assert.AreEqual("housing_offline_notice_queue_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxPendingNoticesPerObject);
            Assert.AreEqual(240, plan.MaxNoticeBytes);
            Assert.IsTrue(plan.DeduplicatesIdenticalQueuedLines);
            Assert.IsTrue(plan.Utf8CharBoundaryClamping);
            Assert.IsTrue(plan.DeletesDocumentOnConnectedDeliveryLeavingZeroHusks);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WaveAADCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveAADPanelsTest");
            try
            {
                var trade = BuildWaveAADTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCampaignDefenderNoticeRules);
                Assert.AreEqual("campaign_defender_notice_rules_ready", panels.LatestCampaignDefenderNoticeRules.Status);
                Assert.IsNotNull(panels.LatestHousingOfflineNoticeQueueRules);
                Assert.AreEqual("housing_offline_notice_queue_rules_ready", panels.LatestHousingOfflineNoticeQueueRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_ntc_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_ntc_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_ntc_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ntc_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ntc_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ntc_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+coop",
                        "+sortie/crew",
                        "+credit",
                        "+coop",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCampaignDefenderNoticeRules);
                Assert.IsNull(panels.LatestHousingOfflineNoticeQueueRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_ntc_plans", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_ntc_credit", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
