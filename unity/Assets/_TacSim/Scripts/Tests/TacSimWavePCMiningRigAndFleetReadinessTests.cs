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
    /// Wave PC: Ground Mining Prospector Hopper Cycle Planner.
    /// </summary>
    public sealed class TacSimWavePCMiningRigAndFleetReadinessTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 1000000,
                ""balance_text"": ""10,000.00cr"",
                ""listings"": [
                    { ""id"": 1801, ""side"": ""bid"", ""good"": ""metal_ore"", ""good_label"": ""Metal Ore"", ""available_qty"": 200, ""unit_price_minor"": 6000, ""price_text"": ""60.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1802, ""side"": ""bid"", ""good"": ""carbon_ore"", ""good_label"": ""Carbon Ore"", ""available_qty"": 200, ""unit_price_minor"": 5000, ""price_text"": ""50.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1803, ""side"": ""bid"", ""good"": ""strategic_ore"", ""good_label"": ""Strategic Ore"", ""available_qty"": 100, ""unit_price_minor"": 25000, ""price_text"": ""250.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 0,
                        ""cargo_limit_kg"": 120000,
                        ""cargo_l"": 0,
                        ""cargo_limit_l"": 120000,
                        ""items"": []
                    }
                }
            }"));
            return trade;
        }

        private static readonly string[] IndustryEchoLines =
        {
            "deposit#0123456789abcdef - strategic_ore at #55",
            "deposit#0123456789abcdef: grade band Rich | reserve band Large",
            "Rig 1 now holds GUARD.",
            "Your order does not reach Rig 2: the relay to it is jammed. It still holds RETURN.",
            "Occator offers rig 1 operational loans under the recorded agreement. Confirm with +tv/1/permissions go",
        };

        [Test]
        public void BuildMiningRigCyclePlanner_ModelsProspectorHopperMassAndVolumeConstraints()
        {
            var trade = BuildTradeFixture();
            var autoDesk = TacSimEconomyParsers.ParseAutonomyAndCaptivesLines(IndustryEchoLines);

            var plan = TacSimEconomyParsers.BuildMiningRigCyclePlanner(trade, autoDesk);

            Assert.AreEqual(2, plan.TrackedRigCount);
            Assert.AreEqual(1, plan.JammedRigCount);
            Assert.AreEqual("+tv/1/permissions go", plan.PendingLoanOfferCommand);
            Assert.AreEqual("strategic_ore", plan.BestOreGood);
            Assert.AreEqual(300000L, plan.BestRigTripRevenueMinor);

            var carbon = plan.Ores.Find(o => o.OreGood == "carbon_ore");
            Assert.IsNotNull(carbon);
            Assert.AreEqual(11, carbon.RigHopperTonnes);
            Assert.AreEqual("volume", carbon.HopperConstraint);
            Assert.AreEqual(10, carbon.TripsToFillCarrier);

            var strat = plan.Ores.Find(o => o.OreGood == "strategic_ore");
            Assert.IsNotNull(strat);
            Assert.AreEqual(12, strat.RigHopperTonnes);
            Assert.AreEqual("mass", strat.HopperConstraint);
            Assert.AreEqual(10, strat.TripsToFillCarrier);
        }

        [Test]
        public void EconomyPanels_WavePCAdvisorEmitsRigCycleActions()
        {
            var root = new GameObject("WavePCRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, IndustryEchoLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMiningRigCyclePlanner);
                Assert.AreEqual("strategic_ore", panels.LatestMiningRigCyclePlanner.BestOreGood);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_cycle_bay_out", string.Empty));
                Assert.AreEqual("+tv/bay out", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
