using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZU (PR 312): Fail-Closed Tenancy Access &amp; Inspection Footing + Durable Cross-Owner Dispatch Queue &amp; Reconciliation.
    /// </summary>
    public sealed class TacSimWaveZUHousingAccessAndPropagationDispatchTests
    {
        private static TacSimTradeAndShipState BuildWaveZUTradeFixture(string venue = "ceres")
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
        public void BuildHousingAccessPredicateRulesAdvisor_ExposesFailClosedFootingsAndCarryMirror()
        {
            var plan = TacSimEconomyParsers.BuildHousingAccessPredicateRulesAdvisor(null);
            Assert.AreEqual("housing_access_predicate_rules_ready", plan.Status);
            Assert.AreEqual(5, plan.AccessFootingsCount);
            Assert.AreEqual(2, plan.InspectionModesCount);
            Assert.IsTrue(plan.NoImpliedLandlordEntryTitleNeverAdmits);
            Assert.IsTrue(plan.CarryMirrorsEnterIdenticallyByConstruction);
            Assert.IsTrue(plan.StrictestCombinatorAlwaysFavorsRefused);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BuildPropagationDispatchQueueRulesAdvisor_ExposesCapsAndWithdrawalAck()
        {
            var plan = TacSimEconomyParsers.BuildPropagationDispatchQueueRulesAdvisor(null);
            Assert.AreEqual("propagation_dispatch_queue_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.MaxDispatches);
            Assert.AreEqual(16, plan.MaxAcceptPerTick);
            Assert.AreEqual(1024, plan.ShortMessageBytes);
            Assert.AreEqual(66048, plan.MaxContentBytes);
            Assert.AreEqual(96, plan.MaxDispatchKeyBytes);
            Assert.IsTrue(plan.WithdrawalIsSourceDurableAcknowledgment);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WaveZUCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZUPanelsTest");
            try
            {
                var trade = BuildWaveZUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHousingAccessPredicateRules);
                Assert.AreEqual("housing_access_predicate_rules_ready", panels.LatestHousingAccessPredicateRules.Status);
                Assert.IsNotNull(panels.LatestPropagationDispatchQueueRules);
                Assert.AreEqual("propagation_dispatch_queue_rules_ready", panels.LatestPropagationDispatchQueueRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_acc_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_acc_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hsg_acc_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_dsp_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_dsp_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prp_dsp_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+coop",
                        "+credit",
                        "+market",
                        "+relaypair",
                        "+relayfleet",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHousingAccessPredicateRules);
                Assert.IsNull(panels.LatestPropagationDispatchQueueRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hsg_acc_coop", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prp_dsp_pair", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
