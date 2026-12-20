using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RH: Co-op Charter Dormancy Recall & Release Rulebook + Automated Sailing-Plan Orders Queue & Hold Shapes.
    /// </summary>
    public sealed class TacSimWaveRHCoopRecallAndOrdersQueueTests
    {
        private static TacSimTradeAndShipState BuildWaveRHTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void CoopDormancyRecallAdvisor_ReportsDormancyClockFuelForfeitAndRevokeBar()
        {
            var recall = TacSimEconomyParsers.BuildCoopDormancyRecallAdvisor(BuildWaveRHTradeFixture());
            Assert.AreEqual("coop_recall_rules_ready", recall.Status);
            Assert.AreEqual(168, recall.DormancyIcDays);
            Assert.AreEqual(16, recall.DormancyTicketScanDepth);
            Assert.AreEqual(24, recall.RecallRecheckFires);
            Assert.IsTrue(recall.ForfeitsFuelAndStoresOnRecall);
            Assert.IsTrue(recall.PilotKeepsInitialStake);
            Assert.IsFalse(recall.RevokedPilotCanRecharter);
            Assert.IsTrue(recall.DormancyRequiresCeresEmptyHold);
            Assert.AreEqual(4, recall.Rules.Count);
            Assert.AreEqual("+coop", recall.CheckCoopCommand);
            Assert.AreEqual("+ship", recall.CheckShipCommand);
            Assert.AreEqual("+market", recall.CheckMarketCommand);
        }

        [Test]
        public void SailingOrdersQueueRulesAdvisor_ReportsQueueLimitsLogRingAndFourHoldShapes()
        {
            var queue = TacSimEconomyParsers.BuildSailingOrdersQueueRulesAdvisor(BuildWaveRHTradeFixture());
            Assert.AreEqual("orders_queue_rules_ready", queue.Status);
            Assert.AreEqual(16, queue.MaxOrdersPerPlan);
            Assert.AreEqual(32, queue.MaxLogLines);
            Assert.AreEqual(240, queue.MaxLogLineBytes);
            Assert.AreEqual(8, queue.ShownLogLines);
            Assert.AreEqual(15, queue.MaxDepartCrew);
            Assert.AreEqual(1000000, queue.MaxLimitPriceCr);
            Assert.AreEqual(4, queue.HoldShapeCount);
            Assert.AreEqual(4, queue.OrderVerbCount);
            Assert.IsTrue(queue.StoppedHoldRequiresManualResume);
            Assert.IsFalse(queue.EditsWriteLogLines);
            Assert.AreEqual(3, queue.Rules.Count);
            Assert.AreEqual("+ship", queue.CheckShipCommand);
            Assert.AreEqual("+chart", queue.CheckChartCommand);
            Assert.AreEqual("+market", queue.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRHButtonsAndResetsState()
        {
            var root = new GameObject("WaveRHRoot");
            try
            {
                var trade = BuildWaveRHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCoopDormancyRecall);
                Assert.AreEqual("coop_recall_rules_ready", panels.LatestCoopDormancyRecall.Status);
                Assert.IsNotNull(panels.LatestSailingOrdersQueue);
                Assert.AreEqual("orders_queue_rules_ready", panels.LatestSailingOrdersQueue.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_recall_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_recall_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_recall_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("orders_queue_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("orders_queue_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("orders_queue_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+coop",
                        "+ship",
                        "+market",
                        "+ship",
                        "+chart",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCoopDormancyRecall);
                Assert.IsNull(panels.LatestSailingOrdersQueue);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
