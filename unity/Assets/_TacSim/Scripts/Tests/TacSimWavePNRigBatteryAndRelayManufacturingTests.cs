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
    /// Wave PN: Prospector Battery Endurance & Pocket Richness ROI Planner + Relay Entanglement Manufacturing Advisor.
    /// </summary>
    public sealed class TacSimWavePNRigBatteryAndRelayManufacturingTests
    {
        private static TacSimTradeAndShipState BuildWavePNTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 800000,
                ""balance_text"": ""8,000.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 20, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""instrument_boards"", ""available_qty"": 20, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""funded"": true },
                    { ""id"": 3, ""side"": ""bid"", ""good"": ""strategic_ore"", ""available_qty"": 50, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""funded"": true },
                    { ""id"": 4, ""side"": ""bid"", ""good"": ""relay_blank"", ""available_qty"": 10, ""unit_price_minor"": 220000, ""price_text"": ""2,200.00cr"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 7200,
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": 7800,
                        ""cargo_limit_l"": 80000,
                        ""items"": [
                            { ""good"": ""structural_alloys"", ""label"": ""Alloys"", ""qty"": 4, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 300 },
                            { ""good"": ""instrument_boards"", ""label"": ""Boards"", ""qty"": 2, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 2550 },
                            { ""good"": ""relay_blank"", ""label"": ""Relay Blank"", ""qty"": 1, ""unit"": ""each"", ""unit_mass_kg"": 1200, ""unit_volume_l"": 1500 }
                        ]
                    }
                }
            }"));
            return trade;
        }

        [Test]
        public void BuildRigBatteryEndurancePlanner_ComputesCyclesSafeRadiusAndRichVsLeanSpeedup()
        {
            var trade = BuildWavePNTradeFixture();
            var end = TacSimEconomyParsers.BuildRigBatteryEndurancePlanner(trade, 1);

            Assert.AreEqual(12, end.Rows.Count);
            Assert.IsNotNull(end.BestRichProfile);
            Assert.AreEqual("strategic_ore", end.BestRichProfile.OreSlug);
            Assert.AreEqual(4, end.BestRichProfile.CyclesToFill);
            Assert.AreEqual(8000, end.BestRichProfile.DrillEnergyCu);
            Assert.AreEqual(18, end.BestRichProfile.MaxSafeOneWayKm, "floor((95000 - 8000 - 2000) / 4500) = 18 km.");
            Assert.AreEqual(720000L, end.BestRichProfile.HopperRevenueMinor);
            Assert.AreEqual("+tv/1 sound quiet", end.QuietSoundPreviewCommand);
            Assert.AreEqual("+tv/1 mine strategic 4", end.BestMinePreviewCommand);
            Assert.GreaterOrEqual(end.RichVsLeanSpeedupPct, 280);
        }

        [Test]
        public void BuildRelayManufacturingAdvisor_ComputesBlankAndEntangledPairMarginsFromStowedStock()
        {
            var trade = BuildWavePNTradeFixture();
            var rel = TacSimEconomyParsers.BuildRelayManufacturingAdvisor(trade);

            Assert.AreEqual(170000L, rel.BlankCraftInputMinor);
            Assert.AreEqual(50000L, rel.BlankCraftMarginMinor);
            Assert.AreEqual(350000L, rel.PairTotalChainInputMinor);
            Assert.AreEqual(2, rel.CraftableBlanksNow);
            Assert.AreEqual(1, rel.CraftablePairsNow);
            Assert.AreEqual("ready_to_craft", rel.Status);
            Assert.AreEqual("@facility/list", rel.ListFacilitiesCommand);
            Assert.AreEqual("+market/depth tacsim:relay_blank", rel.RelayBlankDepthCommand);
        }

        [Test]
        public void EconomyPanels_WavePNRigEnduranceAndRelayManufacturingButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePNRoot");
            try
            {
                var trade = BuildWavePNTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRigBatteryEndurance);
                Assert.AreEqual("strategic_ore", panels.LatestRigBatteryEndurance.BestRichProfile.OreSlug);
                Assert.IsNotNull(panels.LatestRelayManufacturing);
                Assert.AreEqual("ready_to_craft", panels.LatestRelayManufacturing.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_endurance_sound", string.Empty));
                Assert.AreEqual("+tv/1 sound quiet", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_endurance_mine", string.Empty));
                Assert.AreEqual("+tv/1 mine strategic 4", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_mfg_facilities", string.Empty));
                Assert.AreEqual("@facility/list", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_mfg_depth", string.Empty));
                Assert.AreEqual("+market/depth tacsim:relay_blank", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
