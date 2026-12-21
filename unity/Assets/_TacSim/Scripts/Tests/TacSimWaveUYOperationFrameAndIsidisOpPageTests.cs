using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UY (PR 186): Campaign Operation Frame Close-Probes + Isidis Operation Status Page.
    /// </summary>
    public sealed class TacSimWaveUYOperationFrameAndIsidisOpPageTests
    {
        private static TacSimTradeAndShipState BuildWaveUYTradeFixture(string venue = "ceres")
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
        public void OperationFrameCloseProbeAdvisor_ReportsFivePhasesNoticeWindowAndCloseOnlyProbes()
        {
            var frm = TacSimEconomyParsers.BuildOperationFrameCloseProbeRulesAdvisor(BuildWaveUYTradeFixture());
            Assert.AreEqual("operation_frame_close_probe_rules_ready", frm.Status);
            Assert.AreEqual(5, frm.PhasesCount);
            Assert.AreEqual(4, frm.OutcomesCount);
            Assert.AreEqual(2, frm.PolaritiesCount);
            Assert.AreEqual(28, frm.MinNoticeIcDays);
            Assert.AreEqual(84, frm.MaxNoticeIcDays);
            Assert.IsTrue(frm.CloseProbesOnlyNeverCanon);
            Assert.AreEqual(3, frm.Rules.Count);
            Assert.AreEqual("+chart", frm.CheckChartCommand);
            Assert.AreEqual("+coop", frm.CheckCoopCommand);
            Assert.AreEqual("+market", frm.CheckMarketCommand);
        }

        [Test]
        public void IsidisOpPageAdvisor_ReportsSixteenPastOpsAndStickneyFiftySixCreditBidCorridor()
        {
            var pag = TacSimEconomyParsers.BuildIsidisOpPageRulesAdvisor(BuildWaveUYTradeFixture());
            Assert.AreEqual("isidis_op_page_rules_ready", pag.Status);
            Assert.AreEqual(16, pag.MaxPastOperations);
            Assert.AreEqual(200, pag.RepublicBidTonnes);
            Assert.AreEqual(56, pag.RepublicBidPricePerTonneCredits);
            Assert.AreEqual(11200, pag.RepublicBidTotalCredits);
            Assert.AreEqual(50, pag.IsidisFarmPriceCredits);
            Assert.AreEqual(60, pag.KaseiStickneyAskCredits);
            Assert.AreEqual(3, pag.Rules.Count);
            Assert.AreEqual("+chart", pag.CheckChartCommand);
            Assert.AreEqual("+market", pag.CheckMarketCommand);
            Assert.AreEqual("+ship", pag.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUYButtonsAndResetsState()
        {
            var root = new GameObject("WaveUYRoot");
            try
            {
                var trade = BuildWaveUYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOperationFrameCloseProbeRules);
                Assert.AreEqual("operation_frame_close_probe_rules_ready", panels.LatestOperationFrameCloseProbeRules.Status);
                Assert.IsNotNull(panels.LatestIsidisOpPageRules);
                Assert.AreEqual("isidis_op_page_rules_ready", panels.LatestIsidisOpPageRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_frm_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_frm_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_frm_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_pag_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_pag_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_pag_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+coop",
                        "+market",
                        "+chart",
                        "+market",
                        "+ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOperationFrameCloseProbeRules);
                Assert.IsNull(panels.LatestIsidisOpPageRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
