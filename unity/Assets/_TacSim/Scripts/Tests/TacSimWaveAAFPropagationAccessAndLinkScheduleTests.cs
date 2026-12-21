using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave AAF (PR 323): Private Relay Carriage Grants &amp; Representation Bounds + Audited Relay Link Schedules &amp; CAS Revisions.
    /// </summary>
    public sealed class TacSimWaveAAFPropagationAccessAndLinkScheduleTests
    {
        private static TacSimTradeAndShipState BuildWaveAAFTradeFixture(string venue = "ceres")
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
        public void BuildPropagationPrivateAccessRulesAdvisor_ExposesTableCapsAndSpeakAuthority()
        {
            var plan = TacSimEconomyParsers.BuildPropagationPrivateAccessRulesAdvisor(null);
            Assert.AreEqual("propagation_private_access_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.AccessRightsCount);
            Assert.AreEqual(256, plan.MaxPrivateGrants);
            Assert.AreEqual(64, plan.MaxPublicCarriagePairs);
            Assert.AreEqual(128, plan.MaxRepresentedPrincipals);
            Assert.AreEqual("relay.speak", plan.SpeakCapability);
            Assert.IsTrue(plan.PaymentClassMembershipNeverImplyUseGrant);
            Assert.IsTrue(plan.ChangingRepresentationNeverMutatesAcceptedTraffic);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildPropagationLinkScheduleRulesAdvisor_ExposesDelayWindowAndHardwareCap()
        {
            var plan = TacSimEconomyParsers.BuildPropagationLinkScheduleRulesAdvisor(null);
            Assert.AreEqual("propagation_link_schedule_rules_ready", plan.Status);
            Assert.AreEqual("relay.manage", plan.ManageCapability);
            Assert.AreEqual(86400, plan.MaxStandardDelaySecs);
            Assert.AreEqual(604800, plan.MaxDeferredMinSecs);
            Assert.AreEqual(604800, plan.MaxWindowPeriodSecs);
            Assert.AreEqual(128, plan.MinScheduleBytes);
            Assert.AreEqual(1024, plan.MaxScheduleBytes);
            Assert.AreEqual(120, plan.MaxReasonBytes);
            Assert.IsTrue(plan.ScheduleRateNeverExceedsInstalledHardwareCapacity);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveAAFCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveAAFPanelsTest");
            try
            {
                var trade = BuildWaveAAFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPropagationPrivateAccessRules);
                Assert.AreEqual("propagation_private_access_rules_ready", panels.LatestPropagationPrivateAccessRules.Status);
                Assert.IsNotNull(panels.LatestPropagationLinkScheduleRules);
                Assert.AreEqual("propagation_link_schedule_rules_ready", panels.LatestPropagationLinkScheduleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_acc_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_acc_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_acc_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_sch_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_sch_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_sch_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relaypair",
                        "+relayfleet",
                        "+coop",
                        "+relaypair",
                        "+relayfleet",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPropagationPrivateAccessRules);
                Assert.IsNull(panels.LatestPropagationLinkScheduleRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_acc_pair", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_sch_pair", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
