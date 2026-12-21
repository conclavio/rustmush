using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YB (PR 267): Bounded Offline Economy Notices &amp; Org Standing Re-Check + Sim IC Custody Exclusion &amp; Anchor Union.
    /// </summary>
    public sealed class TacSimWaveYBEconomyOfflineNoticesAndSimIcExclusionTests
    {
        private static TacSimTradeAndShipState BuildWaveYBTradeFixture(string venue = "ceres")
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
        public void EconomyOfflineNoticesRulesAdvisor_Exposes32PendingCap240BytesAndOrgStandingRecheck()
        {
            var plan = TacSimEconomyParsers.BuildEconomyOfflineNoticesRulesAdvisor(BuildWaveYBTradeFixture());

            Assert.AreEqual("economy_offline_notices_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxPendingNotices);
            Assert.AreEqual(240, plan.MaxNoticeBytes);
            Assert.AreEqual(32, plan.MaxNoticeHolders);
            Assert.AreEqual(32, plan.MaxNoticeDeliveriesPerSweep);
            Assert.IsTrue(plan.OfflineRecipientsQueueDurablyWithDedupeAndOldestDrop);
            Assert.IsTrue(plan.AboutPrincipalRechecksOrgStandingAtDelivery);
            Assert.IsTrue(plan.SystemPrincipalsReceiveNoPlayerNotices);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void SimIcExclusionRulesAdvisor_Exposes1024Cap32BasesAndThreeWayAnchorUnion()
        {
            var plan = TacSimEconomyParsers.BuildSimIcExclusionRulesAdvisor(BuildWaveYBTradeFixture());

            Assert.AreEqual("sim_ic_exclusion_anchor_rules_ready", plan.Status);
            Assert.AreEqual(1024, plan.MaxIcExclusions);
            Assert.AreEqual(8192, plan.MaxIcExclusionHistory);
            Assert.AreEqual(8192, plan.MaxIcExclusionBytes);
            Assert.AreEqual(32, plan.MaxIcBases);
            Assert.AreEqual(4096, plan.MaxBaseBytes);
            Assert.AreEqual(3, plan.AdmissionAnchorKindsCount);
            Assert.IsTrue(plan.ExactlyOneAdmissionAnchorPresentOmittingAbsentWireFields);
            Assert.IsTrue(plan.PublicIdentityOrCloseRefNeverGrantsCloseAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYBButtonsAndResetsState()
        {
            var root = new GameObject("WaveYBRoot");
            try
            {
                var trade = BuildWaveYBTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyOfflineNoticesRules);
                Assert.AreEqual("economy_offline_notices_rules_ready", panels.LatestEconomyOfflineNoticesRules.Status);
                Assert.IsNotNull(panels.LatestSimIcExclusionRules);
                Assert.AreEqual("sim_ic_exclusion_anchor_rules_ready", panels.LatestSimIcExclusionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_ntc_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_ntc_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_ntc_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_icx_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_icx_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_icx_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+market",
                        "+tv",
                        "+ship",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyOfflineNoticesRules);
                Assert.IsNull(panels.LatestSimIcExclusionRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_ntc_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_icx_tv", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
