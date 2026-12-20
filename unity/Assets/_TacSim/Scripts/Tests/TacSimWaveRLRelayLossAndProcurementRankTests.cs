using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RL: Relay Node Destruction Anathema & Concord Mobile Relief + House Mind Procurement Ranking & Fleet Diversity Cap.
    /// </summary>
    public sealed class TacSimWaveRLRelayLossAndProcurementRankTests
    {
        private static TacSimTradeAndShipState BuildWaveRLTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""halcyon"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void RelayLossAndConcordReliefAdvisor_ReportsAnathemaVoidCoverAndEightMilestones()
        {
            var relay = TacSimEconomyParsers.BuildRelayLossAndConcordReliefAdvisor(BuildWaveRLTradeFixture());
            Assert.AreEqual("relay_loss_concord_ready", relay.Status);
            Assert.AreEqual(10000, relay.ConcordMonthlyPaymentCr);
            Assert.AreEqual(30, relay.ConcordMonthIcDays);
            Assert.AreEqual(6, relay.ConcordPaymentCount);
            Assert.AreEqual(60000, relay.ConcordTotalPaymentsCr);
            Assert.AreEqual(8, relay.ConcordLaunchMilestones);
            Assert.AreEqual("halcyon", relay.ConcordHullClass);
            Assert.IsTrue(relay.DestroyingRelayOrphansRemoteHalves);
            Assert.IsTrue(relay.ExchangeDeclaresPermanentAnathema);
            Assert.IsTrue(relay.TychoVoidsInsuranceCover);
            Assert.AreEqual(3, relay.Rules.Count);
            Assert.AreEqual("+relaypair", relay.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", relay.CheckRelayFleetCommand);
            Assert.AreEqual("+relaypair/stock", relay.CheckRelayStockCommand);
        }

        [Test]
        public void MindProcurementRankingAdvisor_ReportsScanBoundExactScoreRankAndDiversityCap()
        {
            var proc = TacSimEconomyParsers.BuildMindProcurementRankingAdvisor(BuildWaveRLTradeFixture());
            Assert.AreEqual("mind_procurement_ready", proc.Status);
            Assert.AreEqual(256, proc.ScoreCacheScanBound);
            Assert.AreEqual(400, proc.ExampleDiversityCapPermille);
            Assert.AreEqual(3, proc.ListingFormCount);
            Assert.IsTrue(proc.RanksByExactScorePerCredit);
            Assert.IsTrue(proc.CountsFundedRowsTowardCap);
            Assert.IsTrue(proc.ClosesMonthWhenLedgerFull);
            Assert.AreEqual(3, proc.Rules.Count);
            Assert.AreEqual("+minds", proc.CheckMindsCommand);
            Assert.AreEqual("+core", proc.CheckCoreCommand);
            Assert.AreEqual("+market", proc.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRLButtonsAndResetsState()
        {
            var root = new GameObject("WaveRLRoot");
            try
            {
                var trade = BuildWaveRLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRelayLossConcord);
                Assert.AreEqual("relay_loss_concord_ready", panels.LatestRelayLossConcord.Status);
                Assert.IsNotNull(panels.LatestMindProcurementRank);
                Assert.AreEqual("mind_procurement_ready", panels.LatestMindProcurementRank.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_loss_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_loss_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_loss_stock", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("procur_rank_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("procur_rank_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("procur_rank_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relaypair",
                        "+relayfleet",
                        "+relaypair/stock",
                        "+minds",
                        "+core",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRelayLossConcord);
                Assert.IsNull(panels.LatestMindProcurementRank);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
