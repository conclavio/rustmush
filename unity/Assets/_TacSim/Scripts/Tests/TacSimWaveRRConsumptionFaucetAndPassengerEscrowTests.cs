using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RR (PR 101): House Storefront Consumption & Export Faucet Inflow + Passenger Purse Funding & Bilateral Escrow.
    /// </summary>
    public sealed class TacSimWaveRRConsumptionFaucetAndPassengerEscrowTests
    {
        private static TacSimTradeAndShipState BuildWaveRRTradeFixture(string venue = "ceres")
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
        public void NpcConsumptionFaucetAdvisor_ReportsDailyBurnAuditTailAndExportReimbursement()
        {
            var consume = TacSimEconomyParsers.BuildNpcConsumptionAndExportFaucetAdvisor(BuildWaveRRTradeFixture());
            Assert.AreEqual("npc_consumption_faucet_ready", consume.Status);
            Assert.AreEqual(16, consume.MaxRecentActsRetained);
            Assert.AreEqual(1, consume.MaxActsPerRowPerIcDay);
            Assert.AreEqual(1024, consume.ConsumeIdMaxBytes);
            Assert.IsTrue(consume.ShrinksStandingAskFirstForAskBackedGoods);
            Assert.IsTrue(consume.ExportFaucetPaysOnlyAsGoodsConsumed);
            Assert.IsTrue(consume.AuditTalliedInMatterCensus);
            Assert.AreEqual(3, consume.Rules.Count);
            Assert.AreEqual("+market", consume.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", consume.CheckVendorsCommand);
            Assert.AreEqual("+market/depth tacsim:provisions", consume.CheckProvisionsDepthCommand);
        }

        [Test]
        public void PassengerPurseEscrowAdvisor_ReportsLifetimeSeedNoOverdraftAndArrivalEscrow()
        {
            var purse = TacSimEconomyParsers.BuildPassengerPurseAndEscrowAdvisor(BuildWaveRRTradeFixture());
            Assert.AreEqual("passenger_escrow_rules_ready", purse.Status);
            Assert.AreEqual(1, purse.LifetimeFundingObligationsPerKey);
            Assert.AreEqual(1, purse.MaxFundingCatchUpPeriods);
            Assert.IsTrue(purse.CreditOverdraftForbidden);
            Assert.IsTrue(purse.ExactBilateralEscrowOnArrival);
            Assert.IsTrue(purse.NoModelActionMovesCreditsDirectly);
            Assert.AreEqual(3, purse.Rules.Count);
            Assert.AreEqual("+passage", purse.CheckPassageCommand);
            Assert.AreEqual("+ship", purse.CheckShipCommand);
            Assert.AreEqual("+chart", purse.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRRButtonsAndResetsState()
        {
            var root = new GameObject("WaveRRRoot");
            try
            {
                var trade = BuildWaveRRTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestNpcConsumptionAndExportFaucet);
                Assert.AreEqual("npc_consumption_faucet_ready", panels.LatestNpcConsumptionAndExportFaucet.Status);
                Assert.IsNotNull(panels.LatestPassengerPurseAndEscrow);
                Assert.AreEqual("passenger_escrow_rules_ready", panels.LatestPassengerPurseAndEscrow.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("npc_consume_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("npc_consume_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("npc_consume_prov", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pass_escrow_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pass_escrow_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pass_escrow_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+market/depth tacsim:provisions",
                        "+passage",
                        "+ship",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestNpcConsumptionAndExportFaucet);
                Assert.IsNull(panels.LatestPassengerPurseAndEscrow);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
