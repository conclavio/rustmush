using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YO (PR 280 + 1,660 Unity Tests Milestone): Market Quote Expiry &amp; Draw Cutoffs + Viewer-Free Public Depth Projection.
    /// </summary>
    public sealed class TacSimWaveYOMarketQuoteDrawCutoffsAndPublicDepthProjectionTests
    {
        private static TacSimTradeAndShipState BuildWaveYOTradeFixture(string venue = "ceres")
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
        public void MarketQuoteDrawCutoffsRulesAdvisor_ExposesLiveRemoteTtlDrawMarginAndWholeLotRule()
        {
            var plan = TacSimEconomyParsers.BuildMarketQuoteDrawCutoffsRulesAdvisor(BuildWaveYOTradeFixture());

            Assert.AreEqual("market_quote_draw_cutoff_rules_ready", plan.Status);
            Assert.AreEqual(3600, plan.QuoteTtlLiveSecs);
            Assert.AreEqual(86400, plan.QuoteTtlRemoteSecs);
            Assert.AreEqual(32, plan.MaxLapsedSweepPerCall);
            Assert.AreEqual(86400, plan.DealWindowSecs);
            Assert.AreEqual(3600, plan.DrawWindowSecs);
            Assert.AreEqual(600, plan.DrawSettleMarginSecs);
            Assert.AreEqual(4, plan.MaxOpenSellsPerVendor);
            Assert.IsTrue(plan.QuotesReserveNothingUntilContractActivation);
            Assert.IsTrue(plan.ExactLotSellsWholeOnlyAndStaleQuoteRefusalByteIdentical);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void MarketPublicDepthProjectionRulesAdvisor_Exposes8BucketsStep10AndViewerFreePrivacy()
        {
            var plan = TacSimEconomyParsers.BuildMarketPublicDepthProjectionRulesAdvisor(BuildWaveYOTradeFixture());

            Assert.AreEqual("market_public_depth_projection_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.DepthBucketsCount);
            Assert.AreEqual(604800, plan.ProjectionWindowSecs);
            Assert.AreEqual(10, plan.DepthQuantityStep);
            Assert.AreEqual(256, plan.ProjectionVisitCap);
            Assert.IsTrue(plan.ViewerArgumentFreeGuaranteesByteIdenticalPublicOutput);
            Assert.IsTrue(plan.OnlyPublicListingsAndVerifiedSettledContractsCount);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", plan.CheckVendorsCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYOButtonsAndResetsState()
        {
            var root = new GameObject("WaveYORoot");
            try
            {
                var trade = BuildWaveYOTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMarketQuoteDrawCutoffsRules);
                Assert.AreEqual("market_quote_draw_cutoff_rules_ready", panels.LatestMarketQuoteDrawCutoffsRules.Status);
                Assert.IsNotNull(panels.LatestMarketPublicDepthProjectionRules);
                Assert.AreEqual("market_public_depth_projection_rules_ready", panels.LatestMarketPublicDepthProjectionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_trd_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_trd_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_trd_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_prj_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_prj_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_prj_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+credit",
                        "+market",
                        "+market/vendors",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMarketQuoteDrawCutoffsRules);
                Assert.IsNull(panels.LatestMarketPublicDepthProjectionRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_trd_market", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_prj_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
