using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZQ (PR 308): Relay Service Policy Classes, Sanctions &amp; Window Bounds + Detachment Field Transport Handoff &amp; Reply Cap.
    /// </summary>
    public sealed class TacSimWaveZQPropagationServicePolicyAndFieldTransportTests
    {
        private static TacSimTradeAndShipState BuildWaveZQTradeFixture(string venue = "ceres")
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
        public void BuildPropagationServicePolicyRulesAdvisor_ExposesClassesSanctionsAndPinnedUnitBounds()
        {
            var plan = TacSimEconomyParsers.BuildPropagationServicePolicyRulesAdvisor(null);
            Assert.AreEqual("propagation_service_policy_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.ServiceClassesCount);
            Assert.AreEqual(3, plan.ServiceStatesCount);
            Assert.AreEqual(256, plan.MaxRestrictions);
            Assert.AreEqual(256, plan.MaxGrants);
            Assert.AreEqual(512, plan.MaxReceipts);
            Assert.AreEqual(64, plan.MaxEvidence);
            Assert.AreEqual(128, plan.MaxAudit);
            Assert.AreEqual(128, plan.BytesPerUnit);
            Assert.AreEqual(1024, plan.ShortMessageBytes);
            Assert.IsTrue(plan.IndependentSanctionsComposeByGreatestSeverity);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildPropagationFieldTransportRulesAdvisor_ExposesParticipantSendCapAndReplyBudget()
        {
            var plan = TacSimEconomyParsers.BuildPropagationFieldTransportRulesAdvisor(null);
            Assert.AreEqual("propagation_field_transport_rules_ready", plan.Status);
            Assert.AreEqual("detachment_transport", plan.ParticipantId);
            Assert.AreEqual("propagation.delivery", plan.SchedulerId);
            Assert.AreEqual(6, plan.MaxMessagesPerSend);
            Assert.AreEqual(8, plan.MaxActorPendingFieldReplies);
            Assert.AreEqual(2, plan.ReplySuffixVariantsCount);
            Assert.IsTrue(plan.ReplyRequiresArrivedOriginalDeliveredOrAcknowledged);
            Assert.IsTrue(plan.AcquiresNoContactOrUnitControlAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
        }

        [Test]
        public void EconomyPanels_WaveZQCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZQPanelsTest");
            try
            {
                var trade = BuildWaveZQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPropagationServicePolicyRules);
                Assert.AreEqual("propagation_service_policy_rules_ready", panels.LatestPropagationServicePolicyRules.Status);
                Assert.IsNotNull(panels.LatestPropagationFieldTransportRules);
                Assert.AreEqual("propagation_field_transport_rules_ready", panels.LatestPropagationFieldTransportRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_svc_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_svc_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_svc_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_ftr_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_ftr_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_ftr_fleet", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relaypair",
                        "+relayfleet",
                        "+coop",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+relayfleet"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPropagationServicePolicyRules);
                Assert.IsNull(panels.LatestPropagationFieldTransportRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_svc_pair", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_ftr_plans", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
