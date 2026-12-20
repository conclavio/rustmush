using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PZ: Bulk Cargo Density Cube-Out vs Weigh-Out Optimizer + Heavy Recovery & Salvage Fleet Comparison Advisor.
    /// </summary>
    public sealed class TacSimWavePZCargoDensityAndHeavyRecoveryTests
    {
        private static TacSimTradeAndShipState BuildWavePZTradeFixture(
            long creditsMinor = 6000000L,
            long cargoKg = 0L,
            long cargoL = 0L)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100}.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 500, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""industrial_parts"", ""available_qty"": 200, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {{
                        ""cargo_kg"": {cargoKg},
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": {cargoL},
                        ""cargo_limit_l"": 120000,
                        ""tank_kg"": 40000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 30,
                        ""stores_limit_days"": 120,
                        ""items"": []
                    }}
                }}
            }}"));
            return trade;
        }

        [Test]
        public void CargoDensityCubeOutOptimizer_SolvesExactMassVolumePairingsAndDetectsCubingOut()
        {
            var emptyDray = TacSimEconomyParsers.BuildCargoDensityCubeOutOptimizer(BuildWavePZTradeFixture(6000000L, 0L, 0L));
            Assert.AreEqual(100, emptyDray.HoldCapTonnes);
            Assert.AreEqual(1200, emptyDray.HoldNeutralLPerT);
            Assert.AreEqual("empty_pairing_ready", emptyDray.Status);
            Assert.AreEqual(10, emptyDray.GoodRows.Count);
            Assert.AreEqual(3, emptyDray.PairSplits.Count);

            var outPair = emptyDray.PairSplits.Find(p => p.PairId == "ceres_stickney");
            Assert.AreEqual(20, outPair.DenseTonnes);
            Assert.AreEqual(80, outPair.BulkyTonnes);
            Assert.AreEqual(120000L, outPair.TotalVolumeL);

            var retPair = emptyDray.PairSplits.Find(p => p.PairId == "stickney_ceres");
            Assert.AreEqual(55, retPair.DenseTonnes);
            Assert.AreEqual(45, retPair.BulkyTonnes);
            Assert.AreEqual(52, retPair.SoloBulkyMaxTonnes);
            Assert.AreEqual(48, retPair.ExtraTonnesUtilized);

            var lunaPair = emptyDray.PairSplits.Find(p => p.PairId == "luna_deimos");
            Assert.AreEqual(60, lunaPair.DenseTonnes);
            Assert.AreEqual(40, lunaPair.BulkyTonnes);
            Assert.AreEqual(47, lunaPair.SoloBulkyMaxTonnes);

            var cubing = TacSimEconomyParsers.BuildCargoDensityCubeOutOptimizer(BuildWavePZTradeFixture(6000000L, 50000L, 115000L));
            Assert.AreEqual("hold_cubing_out", cubing.Status);
            Assert.AreEqual(2300, cubing.LiveDensityLPerT);
        }

        [Test]
        public void HeavyRecoveryFleetAdvisor_ComputesWreckerLeaseAndTychoCrawlerLifterBoms()
        {
            var plan = TacSimEconomyParsers.BuildHeavyRecoveryFleetAdvisor(BuildWavePZTradeFixture(6000000L));
            Assert.AreEqual(5, plan.Rows.Count);
            Assert.AreEqual(1120000L, plan.WreckerLeaseMinor);
            Assert.AreEqual(5360000L, plan.TychoCrawlerBomMinor);
            Assert.AreEqual(23520000L, plan.TychoLifterBomMinor);
            Assert.AreEqual(28880000L, plan.FullTychoPairBomMinor);
            Assert.AreEqual("crawler_funded", plan.Status);
            Assert.IsTrue(plan.CashCoversCrawlerBom);
            Assert.IsFalse(plan.CashCoversFullTychoPair);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
            Assert.AreEqual("+yard/quote tycho_crawler", plan.QuoteCrawlerCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWavePZButtonsAndResetsState()
        {
            var root = new GameObject("WavePZRoot");
            try
            {
                var trade = BuildWavePZTradeFixture(6000000L, 50000L, 115000L);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCargoDensityCubeOut);
                Assert.AreEqual("hold_cubing_out", panels.LatestCargoDensityCubeOut.Status);
                Assert.IsNotNull(panels.LatestHeavyRecoveryFleet);
                Assert.AreEqual("crawler_funded", panels.LatestHeavyRecoveryFleet.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_dens_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_dens_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cargo_dens_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("heavy_rec_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("heavy_rec_crawler", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("heavy_rec_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[] { "+ship", "+market", "+chart", "+salvage", "+yard/quote tycho_crawler", "+tv" },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCargoDensityCubeOut);
                Assert.IsNull(panels.LatestHeavyRecoveryFleet);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
