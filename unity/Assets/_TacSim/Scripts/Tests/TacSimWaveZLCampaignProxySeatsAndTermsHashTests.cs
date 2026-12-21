using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZL (PR 303): Proxy Seat Consent Grants, Crew &amp; Muster Ring + Domain-Separated Operation Terms Consent Hash.
    /// </summary>
    public sealed class TacSimWaveZLCampaignProxySeatsAndTermsHashTests
    {
        private static TacSimTradeAndShipState BuildWaveZLTradeFixture(string venue = "ceres")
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
        public void BuildCampaignProxySeatMusterRulesAdvisor_ExposesConsentGrantCapsMusterRingAndDriverToken()
        {
            var plan = TacSimEconomyParsers.BuildCampaignProxySeatMusterRulesAdvisor(null);
            Assert.AreEqual("campaign_proxy_seat_muster_rules_ready", plan.Status);
            Assert.AreEqual("campaign.seat.v1", plan.ConsentDomain);
            Assert.AreEqual(32, plan.MaxSeatOffersPerOperation);
            Assert.AreEqual(604800, plan.SeatOfferTtlSecs);
            Assert.AreEqual(16, plan.MaxCrewNamed);
            Assert.AreEqual(32, plan.MaxSeatChannels);
            Assert.AreEqual(64, plan.MaxMusterSlots);
            Assert.AreEqual(240, plan.MaxSeatLabelBytes);
            Assert.AreEqual(8, plan.MaxRetainedMusters);
            Assert.IsTrue(plan.ProxySeatIsConsentGrantNeverEconomyContract);
            Assert.IsTrue(plan.DriverTokenDerivedFromSeatCoordsNeverAccount);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildCampaignOperationTermsHashRulesAdvisor_ExposesDomainSeparationAndRosterInvariance()
        {
            var plan = TacSimEconomyParsers.BuildCampaignOperationTermsHashRulesAdvisor(null);
            Assert.AreEqual("campaign_operation_terms_hash_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.ConsentDigestBytes);
            Assert.AreEqual(3, plan.DomainSeparatedSpacesCount);
            Assert.IsTrue(plan.BondHoldIdExcludedSoActivationFreezesHashCleanly);
            Assert.IsTrue(plan.DefendersSortedDedupedByPrincipalKeySidesStayOrdered);
            Assert.IsTrue(plan.RosterEditsNeverMutateFrozenTermsHash);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveZLCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZLPanelsTest");
            try
            {
                var trade = BuildWaveZLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCampaignProxySeatMusterRules);
                Assert.AreEqual("campaign_proxy_seat_muster_rules_ready", panels.LatestCampaignProxySeatMusterRules.Status);
                Assert.IsNotNull(panels.LatestCampaignOperationTermsHashRules);
                Assert.AreEqual("campaign_operation_terms_hash_rules_ready", panels.LatestCampaignOperationTermsHashRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_sea_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_sea_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_sea_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_trm_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_trm_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cmp_trm_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/crew",
                        "+sortie/plans",
                        "+coop",
                        "+sortie/plans",
                        "+coop",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCampaignProxySeatMusterRules);
                Assert.IsNull(panels.LatestCampaignOperationTermsHashRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_sea_crew", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("cmp_trm_plans", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
