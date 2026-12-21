using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZW (PR 314): Housing Exact-Mode Lease Mirror &amp; Pending Obligation + Campaign Seat-Audit Attribution &amp; Privacy-Safe Muster.
    /// </summary>
    public sealed class TacSimWaveZWHousingExactLeaseMirrorAndCampaignSeatAuditTests
    {
        private static TacSimTradeAndShipState BuildWaveZWTradeFixture(string venue = "ceres")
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
        public void BuildHousingExactLeaseMirrorRulesAdvisor_ExposesPendingSentinelAndTwoBindEdges()
        {
            var plan = TacSimEconomyParsers.BuildHousingExactLeaseMirrorRulesAdvisor(null);
            Assert.AreEqual("housing_exact_lease_mirror_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.BindEdgeKindsCount);
            Assert.AreEqual(2, plan.ObservedEconomyEventArmsCount);
            Assert.IsTrue(plan.HousingMovesZeroMoneyEconomyOwnsRent);
            Assert.IsTrue(plan.PendingObligationSentinelUsesU64Max);
            Assert.IsTrue(plan.EndingTenancyCancelsLeaseToPreventRentAfterEnd);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BuildCampaignSeatAuditMusterRulesAdvisor_ExposesFailClosedAuditAnd64SlotMuster()
        {
            var plan = TacSimEconomyParsers.BuildCampaignSeatAuditMusterRulesAdvisor(null);
            Assert.AreEqual("campaign_seat_audit_muster_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.MaxMusterSlots);
            Assert.AreEqual(3, plan.AuditVerdictsCount);
            Assert.IsTrue(plan.UnwiredAuditHolderFailsClosed);
            Assert.IsTrue(plan.OpaqueTokensNeverLeakAccountIdsToWorld);
            Assert.IsTrue(plan.MusterReadsNoContactStateOrUnitPositions);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WaveZWCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZWPanelsTest");
            try
            {
                var trade = BuildWaveZWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHousingExactLeaseMirrorRules);
                Assert.AreEqual("housing_exact_lease_mirror_rules_ready", panels.LatestHousingExactLeaseMirrorRules.Status);
                Assert.IsNotNull(panels.LatestCampaignSeatAuditMusterRules);
                Assert.AreEqual("campaign_seat_audit_muster_rules_ready", panels.LatestCampaignSeatAuditMusterRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ecn_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ecn_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_ecn_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_aud_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_aud_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_aud_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+market",
                        "+sortie/crew",
                        "+sortie/plans",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHousingExactLeaseMirrorRules);
                Assert.IsNull(panels.LatestCampaignSeatAuditMusterRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_ecn_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_aud_crew", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
