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
    /// Wave PU: System Export Faucet Demand Sinks + Surface Landing TWR & Brachistochrone Throttle Optimizer.
    /// </summary>
    public sealed class TacSimWavePUExportFaucetAndLandingThrottleTests
    {
        private static TacSimTradeAndShipState BuildWavePUTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 600000,
                ""balance_text"": ""6,000.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""instrument_boards"", ""available_qty"": 50, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 50, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 100000,
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": 6000,
                        ""cargo_limit_l"": 120000,
                        ""tank_kg"": 80000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 120,
                        ""stores_limit_days"": 120,
                        ""items"": [
                            { ""good"": ""structural_alloys"", ""label"": ""Alloys"", ""qty"": 20, ""unit"": ""t"" }
                        ]
                    }
                }
            }"));
            return trade.Charted();
        }

        [Test]
        public void BuildExportFaucetDemandSinkAdvisor_TracksEachSinkAndMatchesStowedCargo()
        {
            var trade = BuildWavePUTradeFixture();
            var sinks = TacSimEconomyParsers.BuildExportFaucetDemandSinkAdvisor(trade);

            // Luna's board uses provisions too, but posts no bid for them.
            Assert.IsFalse(sinks.Rows.Exists(row => row.GoodSlug == "provisions"));
            Assert.AreEqual(7297000L, sinks.TotalSystemFaucetMinorPerDay);
            Assert.AreEqual("stowed_sink_match", sinks.Status);
            Assert.IsNotNull(sinks.MatchedStowedSink);
            Assert.AreEqual("titan", sinks.MatchedStowedSink.PortId);
            Assert.AreEqual(1520000L, sinks.MatchedStowedSink.StowedSinkValueMinor);
            Assert.IsEmpty(sinks.TopPlanCommand, "Ceres clears no ship for Titan.");
            Assert.IsNotNull(sinks.TopFaucetSink);
            Assert.AreEqual("deimos", sinks.TopFaucetSink.PortId);
            Assert.AreEqual("instrument_boards", sinks.TopFaucetSink.GoodSlug);
            Assert.AreEqual(520000L, sinks.TopFaucetSink.DailyMarginMinor);
        }

        [Test]
        public void BuildLandingTwrAndThrottleOptimizer_MatchesExactRustLandingFloorAndEcoSavings()
        {
            var laden = TacSimEconomyParsers.BuildLandingTwrAndThrottleOptimizer(BuildWavePUTradeFixture());
            Assert.AreEqual(180580L, laden.PayloadKg);
            Assert.AreEqual(420580L, laden.TotalDepartureMassKg);
            Assert.AreEqual(672, laden.CeresMinThrottlePermille);
            Assert.AreEqual(600, laden.VestaMinThrottlePermille);
            Assert.AreEqual("heavy_throttle_floor", laden.Status);
            Assert.AreEqual("+ship/plan ahuna throttle=672", laden.PlanCeresSafeCommand);
            Assert.AreEqual("+ship/plan stickney throttle=250", laden.PlanEcoOrbitalCommand);

            BodyLandingTwrRow luna = null;
            foreach (var b in laden.BodyRows) if (b.BodyId == "luna") luna = b;
            Assert.IsNotNull(luna);
            Assert.IsFalse(luna.CanLand);
            Assert.IsFalse(luna.MinSafeThrottlePermille.HasValue);

            ThrottleTradeoffTier eco = null;
            foreach (var t in laden.ThrottleTiers) if (t.ThrottlePermille == 250) eco = t;
            Assert.IsNotNull(eco);
            Assert.AreEqual(50, eco.FuelSavedPct);
            Assert.AreEqual(200, eco.TimeMultiplierPct);
            Assert.IsFalse(eco.CeresLandingSafe);

            var light = TacSimEconomyParsers.BuildLandingTwrAndThrottleOptimizer(new TacSimTradeAndShipState());
            Assert.AreEqual(384, light.CeresMinThrottlePermille);
            Assert.AreEqual("light_eco_ready", light.Status);
        }

        [Test]
        public void EconomyPanels_WavePUExportFaucetAndLandingThrottleButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePURoot");
            try
            {
                var trade = BuildWavePUTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.EconomyPanels.OpenedInPlaceOf += emitted.Add;
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestExportFaucetSinks);
                Assert.AreEqual("stowed_sink_match", panels.LatestExportFaucetSinks.Status);
                Assert.IsNotNull(panels.LatestLandingTwrThrottle);
                Assert.AreEqual("heavy_throttle_floor", panels.LatestLandingTwrThrottle.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("faucet_sink_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("faucet_sink_chart", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("faucet_sink_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("landing_twr_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("landing_twr_ceres", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("landing_twr_eco", string.Empty));

                Assert.Contains("+market", emitted);
                Assert.Contains("+chart", emitted);
                Assert.Contains("+ship/plan ahuna throttle=672", emitted);
                Assert.Contains("+ship/plan stickney throttle=250", emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestExportFaucetSinks);
                Assert.IsNull(panels.LatestLandingTwrThrottle);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
