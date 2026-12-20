using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PO: Rig Lease vs Shipyard Build Break-Even Advisor & Instant Bid vs Personal Ask Net Proceeds Calculator.
    /// </summary>
    public sealed class TacSimWavePORigLeaseVsBuildAndBidVsAskTests
    {
        private static TacSimTradeAndShipState BuildWavePOTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 700000,
                ""balance_text"": ""7,000.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 20, ""unit_price_minor"": 45000, ""price_text"": ""450.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""industrial_parts"", ""available_qty"": 20, ""unit_price_minor"": 52000, ""price_text"": ""520.00cr"", ""funded"": true },
                    { ""id"": 3, ""side"": ""ask"", ""good"": ""metals"", ""available_qty"": 50, ""unit_price_minor"": 24000, ""price_text"": ""240.00cr"", ""funded"": true },
                    { ""id"": 4, ""side"": ""ask"", ""good"": ""volatiles"", ""available_qty"": 50, ""unit_price_minor"": 10400, ""price_text"": ""104.00cr"", ""funded"": true },
                    { ""id"": 5, ""side"": ""bid"", ""good"": ""metals"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""funded"": true },
                    { ""id"": 6, ""side"": ""bid"", ""good"": ""volatiles"", ""available_qty"": 50, ""unit_price_minor"": 10000, ""price_text"": ""100.00cr"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 20000,
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": 18000,
                        ""cargo_limit_l"": 80000,
                        ""items"": [
                            { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 400 },
                            { ""good"": ""volatiles"", ""label"": ""Volatiles"", ""qty"": 10, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 1400 }
                        ]
                    }
                }
            }"));
            return trade;
        }

        private static readonly string[] CoopInForceLines =
        {
            "The Slack Water (FPC-D-04-01).",
            "Charter: in force.",
            "Terms: stake 25,000.00cr; 250‰ of trading margin; buyout 90,000.00cr."
        };

        [Test]
        public void BuildRigLeaseVsBuildAdvisor_ComparesUpfrontDepositsAgainstBuildBomAndSmelt()
        {
            var trade = BuildWavePOTradeFixture();
            var plan = TacSimEconomyParsers.BuildRigLeaseVsBuildAdvisor(trade);

            Assert.AreEqual(4, plan.Rows.Count);
            Assert.AreEqual("build_beats_lease", plan.Status);
            Assert.IsNotNull(plan.ProspectorRow);
            Assert.AreEqual(640000L, plan.ProspectorRow.LeaseUpfrontCashMinor);
            Assert.AreEqual(329000L, plan.ProspectorRow.BuildFinishedBomMinor);
            Assert.AreEqual(311000L, plan.ProspectorRow.UpfrontCashSavedByBuildingMinor);
            Assert.AreEqual("+tv/lease", plan.ProspectorRow.LeasePreviewCommand);
            Assert.AreEqual("+yard/quote tv_prospector", plan.ProspectorRow.YardQuoteCommand);
            Assert.AreEqual("tv_escort", plan.BestBuildWin.HullId);
            Assert.AreEqual(1, plan.BestBuildWin.BreakEvenTermsFinished);
        }

        [Test]
        public void BuildBidVsAskNetProceedsAdvisor_ModelsExactFivePercentExchangeFeesAndCoopShare()
        {
            var trade = BuildWavePOTradeFixture();
            var coop = TacSimEconomyParsers.ParseCoopStatementLines(CoopInForceLines);
            var bva = TacSimEconomyParsers.BuildBidVsAskNetProceedsAdvisor(trade, coop);

            Assert.AreEqual(250, bva.CoopSharePermille);
            Assert.AreEqual("post_ask_edge", bva.Status);
            Assert.AreEqual(1, bva.PostAskWinsCount);
            Assert.AreEqual(1, bva.HitBidNowCount);
            Assert.IsNotNull(bva.TopPostAskRow);
            Assert.AreEqual("metals", bva.TopPostAskRow.GoodSlug);
            Assert.AreEqual(200000L, bva.TopPostAskRow.NetBidTotalMinor);
            Assert.AreEqual(217300L, bva.TopPostAskRow.NetSuggestedAskTotalMinor);
            Assert.AreEqual(17300L, bva.TopPostAskRow.ExtraNetFromAskMinor);

            BidVsAskNetProceedsRow volRow = null;
            foreach (var r in bva.Rows) if (r.GoodSlug == "volatiles") volRow = r;
            Assert.IsNotNull(volRow);
            Assert.AreEqual("hit_bid_now", volRow.Decision);
            Assert.Greater(volRow.BreakEvenAskUnitMinor, 10400L);
        }

        [Test]
        public void EconomyPanels_WavePOLeaseVsBuildAndBidVsAskButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePORoot");
            try
            {
                var trade = BuildWavePOTradeFixture();
                foreach (var l in CoopInForceLines) trade.CoopStatementLines.Add(l);

                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRigLeaseVsBuild);
                Assert.AreEqual("build_beats_lease", panels.LatestRigLeaseVsBuild.Status);
                Assert.IsNotNull(panels.LatestBidVsAskProceeds);
                Assert.AreEqual("post_ask_edge", panels.LatestBidVsAskProceeds.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_lease_preview", string.Empty));
                Assert.AreEqual("+tv/lease", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_build_quote", string.Empty));
                Assert.AreEqual("+yard/quote tv_prospector", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bid_vs_ask_mine", string.Empty));
                Assert.AreEqual("+market/mine", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bid_vs_ask_depth", string.Empty));
                Assert.AreEqual("+market/depth tacsim:metals", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
