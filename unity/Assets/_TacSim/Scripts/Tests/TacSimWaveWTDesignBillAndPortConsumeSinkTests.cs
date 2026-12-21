using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WT (PR 233): Shipyard Hull Design Bill of Materials + Port House Consumption Sink &amp; Export Faucet.
    /// </summary>
    public sealed class TacSimWaveWTDesignBillAndPortConsumeSinkTests
    {
        private static TacSimTradeAndShipState BuildWaveWTTradeFixture(string venue = "ceres")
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
        public void PortDesignBillRulesAdvisor_ExposesLossBuildDaysWorkUnitsAndCoreModule()
        {
            var plan = TacSimEconomyParsers.BuildPortDesignBillRulesAdvisor(BuildWaveWTTradeFixture());

            Assert.AreEqual("port_design_bill_rules_ready", plan.Status);
            Assert.AreEqual(30, plan.FabricationLossPermille);
            Assert.AreEqual(20, plan.TonnesPerBuildDay);
            Assert.AreEqual(2, plan.MinBuildDays);
            Assert.AreEqual(24, plan.WorkUnitsPerDay);
            Assert.IsTrue(plan.StockCoreBilledAsModuleLotOutsideDieQuota);
            Assert.IsTrue(plan.DerivedFromMassBudgetNeverDriftsFromPack);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+yard", plan.CheckYardCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void PortHouseConsumeSinkRulesAdvisor_ExposesAuditTailAskShrinkFaucetAndReplayGuard()
        {
            var plan = TacSimEconomyParsers.BuildPortHouseConsumeSinkRulesAdvisor(BuildWaveWTTradeFixture());

            Assert.AreEqual("port_house_consume_sink_rules_ready", plan.Status);
            Assert.AreEqual(16, plan.MaxRecentActsAuditTail);
            Assert.AreEqual(1024, plan.ConsumeIdMaxBytes);
            Assert.IsTrue(plan.ShrinksStandingAskBeforeConsuming);
            Assert.IsTrue(plan.ExportFaucetPaysOnlyUnitsConsumed);
            Assert.IsTrue(plan.DurableDayAndOrdinalGuardRestartReplay);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWTButtonsAndResetsState()
        {
            var root = new GameObject("WaveWTRoot");
            try
            {
                var trade = BuildWaveWTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPortDesignBillRules);
                Assert.AreEqual("port_design_bill_rules_ready", panels.LatestPortDesignBillRules.Status);
                Assert.IsNotNull(panels.LatestPortHouseConsumeSinkRules);
                Assert.AreEqual("port_house_consume_sink_rules_ready", panels.LatestPortHouseConsumeSinkRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_bll_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_bll_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_bll_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_cns_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_cns_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_cns_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+yard",
                        "+works",
                        "+market",
                        "+market",
                        "+market/vendors",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPortDesignBillRules);
                Assert.IsNull(panels.LatestPortHouseConsumeSinkRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prt_bll_yard", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prt_cns_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
