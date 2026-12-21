using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VG (PR 194 — crosses 1,400 Unity CI tests): Port Typed Families + NPC Daily Consumption.
    /// </summary>
    public sealed class TacSimWaveVGPortTypedFamiliesAndNpcConsumptionTests
    {
        private static TacSimTradeAndShipState BuildWaveVGTradeFixture(string venue = "ceres")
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
        public void PortTypedFamiliesAdvisor_ReportsNineFamiliesSixteenGoodsOccupantsAndFailClosedKeyCheck()
        {
            var fam = TacSimEconomyParsers.BuildPortTypedFamiliesRulesAdvisor(BuildWaveVGTradeFixture());
            Assert.AreEqual("port_typed_families_rules_ready", fam.Status);
            Assert.AreEqual(9, fam.ProductionFamiliesCount);
            Assert.AreEqual(16, fam.MaxManifestGoods);
            Assert.AreEqual(16, fam.MaxTicketOccupants);
            Assert.AreEqual(1000, fam.DefaultFullThrottlePermille);
            Assert.AreEqual(1024, fam.StockIssueMaxBytes);
            Assert.IsTrue(fam.KeyDerivedFromValueAndRecheckedFailClosed);
            Assert.AreEqual(3, fam.Rules.Count);
            Assert.AreEqual("+ship", fam.CheckShipCommand);
            Assert.AreEqual("+chart", fam.CheckChartCommand);
            Assert.AreEqual("+market", fam.CheckMarketCommand);
        }

        [Test]
        public void NpcDailyConsumptionAdvisor_ReportsConsumeActionSixteenActsAskShrinkAndExportFaucet()
        {
            var csm = TacSimEconomyParsers.BuildNpcDailyConsumptionRulesAdvisor(BuildWaveVGTradeFixture());
            Assert.AreEqual("npc_daily_consumption_rules_ready", csm.Status);
            Assert.AreEqual("tacsim_port_consume", csm.ConsumeActionId);
            Assert.AreEqual("tacsim.port_consume", csm.ConsumeFamilyId);
            Assert.AreEqual(16, csm.MaxRecentAuditActs);
            Assert.AreEqual("tacsim.export", csm.ExportFaucetAccountId);
            Assert.IsTrue(csm.ShrinksOwnStandingAskBeforeConsume);
            Assert.IsTrue(csm.DurableDayAndOrdinalReplayGuard);
            Assert.AreEqual(3, csm.Rules.Count);
            Assert.AreEqual("+market", csm.CheckMarketCommand);
            Assert.AreEqual("+works", csm.CheckWorksCommand);
            Assert.AreEqual("+coop", csm.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVGButtonsAndResetsState()
        {
            var root = new GameObject("WaveVGRoot");
            try
            {
                var trade = BuildWaveVGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPortTypedFamiliesRules);
                Assert.AreEqual("port_typed_families_rules_ready", panels.LatestPortTypedFamiliesRules.Status);
                Assert.IsNotNull(panels.LatestNpcDailyConsumptionRules);
                Assert.AreEqual("npc_daily_consumption_rules_ready", panels.LatestNpcDailyConsumptionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_fam_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_fam_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_fam_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_csm_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_csm_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_csm_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+chart",
                        "+market",
                        "+market",
                        "+works",
                        "+coop",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPortTypedFamiliesRules);
                Assert.IsNull(panels.LatestNpcDailyConsumptionRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
