using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZO (PR 306): Propagation Traffic Admission Pools &amp; Control Reserve + Org Default-Deny Authorization Engine.
    /// </summary>
    public sealed class TacSimWaveZOPropagationAdmissionAndOrgAuthorizationTests
    {
        private static TacSimTradeAndShipState BuildWaveZOTradeFixture(string venue = "ceres")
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
        public void BuildPropagationAdmissionPoolsRulesAdvisor_ExposesPoolIsolationControlReserveAndQuotas()
        {
            var plan = TacSimEconomyParsers.BuildPropagationAdmissionPoolsRulesAdvisor(null);
            Assert.AreEqual("propagation_admission_pools_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.ProducerPoolsCount);
            Assert.AreEqual(32, plan.MaxPrincipalPending);
            Assert.AreEqual(16, plan.MaxPrincipalControlPending);
            Assert.AreEqual(256, plan.MaxPrincipalEnvelopes);
            Assert.AreEqual(512, plan.MaxOrgEnvelopes);
            Assert.AreEqual(48, plan.MaxProducerPending);
            Assert.AreEqual(64, plan.MaxExternalData);
            Assert.AreEqual(16, plan.ControlReserve);
            Assert.IsTrue(plan.ExternalDataCannotConsumeTacticalOrControlReserve);
            Assert.IsTrue(plan.SourceReservationChargedOnceThroughTerminalReceipt);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildOrgAuthorizationEngineRulesAdvisor_ExposesDefaultDenyLiveDelegationsAndExistenceHiding()
        {
            var plan = TacSimEconomyParsers.BuildOrgAuthorizationEngineRulesAdvisor(null);
            Assert.AreEqual("org_authorization_engine_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.DenyReasonsCount);
            Assert.IsTrue(plan.DefaultDenyWithExplicitDenyAlwaysWinning);
            Assert.IsTrue(plan.UnresolvablePredicateSuppressesAllowAndSatisfiesDeny);
            Assert.IsTrue(plan.DelegationFullyReResolvesLiveSourceEveryCall);
            Assert.IsTrue(plan.ExistenceRevealingDenialsCollapsedToNoAuthorityPublicly);
            Assert.IsTrue(plan.InactiveOrgOrRetiredScopeDeniesBeforeGrantsOrPolicies);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
        }

        [Test]
        public void EconomyPanels_WaveZOCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZOPanelsTest");
            try
            {
                var trade = BuildWaveZOTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPropagationAdmissionPoolsRules);
                Assert.AreEqual("propagation_admission_pools_rules_ready", panels.LatestPropagationAdmissionPoolsRules.Status);
                Assert.IsNotNull(panels.LatestOrgAuthorizationEngineRules);
                Assert.AreEqual("org_authorization_engine_rules_ready", panels.LatestOrgAuthorizationEngineRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_adm_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_adm_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_adm_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_aut_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_aut_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_aut_crew", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relaypair",
                        "+relayfleet",
                        "+coop",
                        "+coop",
                        "+credit",
                        "+sortie/crew"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPropagationAdmissionPoolsRules);
                Assert.IsNull(panels.LatestOrgAuthorizationEngineRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_adm_pair", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("org_aut_coop", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
