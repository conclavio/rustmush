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
    /// Wave OT: Bay Refit Parts Sourcing Matrix (Stowed vs Buy Local vs Craft at Works)
    /// & Salvage Strip-vs-Repair Hardware Appraisal Advisor.
    /// </summary>
    public sealed class TacSimWaveOTBayRefitPartsAndStripAdvisorTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""stickney"",
                ""credits_minor"": 5000000,
                ""balance_text"": ""50,000.00cr"",
                ""listings"": [
                    { ""id"": 901, ""side"": ""ask"", ""good"": ""tacsim.part.weapon.cannon_105"", ""good_label"": ""105 mm cannon mount"", ""available_qty"": 2, ""unit_price_minor"": 2800000, ""price_text"": ""28,000.00cr"", ""vendor_name"": ""Stickney Armory"", ""funded"": true },
                    { ""id"": 902, ""side"": ""ask"", ""good"": ""tacsim.part.sensor.thermal_mk1"", ""good_label"": ""thermal sight, mark 1"", ""available_qty"": 1, ""unit_price_minor"": 1800000, ""price_text"": ""18,000.00cr"", ""vendor_name"": ""Stickney Optics"", ""funded"": true },
                    { ""id"": 903, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 50, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""vendor_name"": ""Stickney Exchange"", ""funded"": true },
                    { ""id"": 904, ""side"": ""ask"", ""good"": ""industrial_parts"", ""good_label"": ""Industrial Parts"", ""available_qty"": 50, ""unit_price_minor"": 45000, ""price_text"": ""450.00cr"", ""vendor_name"": ""Stickney Exchange"", ""funded"": true },
                    { ""id"": 905, ""side"": ""ask"", ""good"": ""instrument_boards"", ""good_label"": ""Instrument Boards"", ""available_qty"": 20, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""vendor_name"": ""Stickney Exchange"", ""funded"": true },
                    { ""id"": 906, ""side"": ""ask"", ""good"": ""strategic_ore"", ""good_label"": ""Strategic Ore"", ""available_qty"": 20, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""vendor_name"": ""Stickney Exchange"", ""funded"": true },
                    { ""id"": 910, ""side"": ""bid"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 50, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""vendor_name"": ""Stickney Yard"", ""funded"": true },
                    { ""id"": 911, ""side"": ""bid"", ""good"": ""industrial_parts"", ""good_label"": ""Industrial Parts"", ""available_qty"": 50, ""unit_price_minor"": 45000, ""price_text"": ""450.00cr"", ""vendor_name"": ""Stickney Yard"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#88"",
                    ""hull_name"": ""Vanguard"",
                    ""docked"": true,
                    ""port"": ""stickney"",
                    ""stowage"": {
                        ""cargo_kg"": 5000,
                        ""cargo_limit_kg"": 100000,
                        ""items"": [
                            { ""good"": ""tacsim.part.weapon.laser_mk1"", ""label"": ""Laser mount, mark 1"", ""qty"": 1, ""unit"": ""each"", ""mass_kg"": 1200 }
                        ]
                    }
                }
            }"));
            return trade;
        }

        private static readonly string[] CrippledBayLines =
        {
            "Vanguard (#88) stands in a workshop.",
            "Condition: wreck.",
            "hull  damaged  120/400",
            "      laser  destroyed",
            "      thermal_sensor  intact",
            "      cannon  intact",
            "      ecm_pod  destroyed",
            "rebuild hull  45,000.00cr  18h00",
            "replace thermal_sensor  15,000.00cr  4h00",
            "The workshop has no thermal sight, mark 1 in its stores; +market/list the yard, or bring one in the hold.",
            "all  78,000.00cr  22h00",
            "Her bale after it: 2000 kg of alloys and 1000 kg of fittings left."
        };

        [Test]
        public void Parsers_ComputeRefitHardwareSourcingAndStripVsRepairAppraisal()
        {
            Assert.AreEqual(16, TacSimEconomyParsers.ShippedRefitParts.Length);
            for (int i = 0; i < TacSimEconomyParsers.ShippedRefitParts.Length; i++)
            {
                var p = TacSimEconomyParsers.ShippedRefitParts[i];
                bool found = false;
                for (int w = 0; w < TacSimEconomyParsers.WorksCatalog.Length; w++)
                {
                    if (TacSimEconomyParsers.WorksCatalog[w].Id == p.WorksRecipeId) { found = true; break; }
                }
                Assert.IsTrue(found, $"Part {p.PartId} WorksRecipeId {p.WorksRecipeId} must exist in WorksCatalog");
            }

            var trade = BuildTradeFixture();
            var bay = TacSimEconomyParsers.ParseBayLines(CrippledBayLines);

            var refit = TacSimEconomyParsers.BuildBayRefitPartsPlan(trade, bay, "#88", 16);
            var laser = refit.Find(x => x.PartId == "tacsim.part.weapon.laser_mk1");
            Assert.IsNotNull(laser);
            Assert.IsTrue(laser.NeededByCurrentBay);
            Assert.AreEqual("stowed", laser.Verdict);
            Assert.AreEqual("+bay/fit #88=laser tacsim.part.weapon.laser_mk1", laser.FitCommand);

            var thermal = refit.Find(x => x.PartId == "tacsim.part.sensor.thermal_mk1");
            Assert.IsNotNull(thermal);
            Assert.IsTrue(thermal.NeededByCurrentBay);
            Assert.AreEqual("ask_fee", thermal.Verdict);
            Assert.AreEqual("+market/quote 902=1", thermal.MarketQuoteCommand);
            Assert.AreEqual("+works/quote sight_thermal", thermal.WorksQuoteCommand);

            var strip = TacSimEconomyParsers.BuildBayStripVsRepairPlan(bay, trade, "#88");
            Assert.AreEqual("strip_first", strip.Verdict);
            Assert.AreEqual(2, strip.StrippableCount);
            Assert.AreEqual(7800000L, strip.TotalRepairCostMinor);
            Assert.AreEqual(4600000L, strip.TotalIntactPartsValueMinor);
            Assert.AreEqual(125000L, strip.TotalBaleMetalsValueMinor);
            var cannonStrip = strip.Parts.Find(x => x.ComponentName == "cannon");
            Assert.IsNotNull(cannonStrip);
            Assert.AreEqual("+bay/strip #88=cannon", cannonStrip.StripCommand);
            var ecmStrip = strip.Parts.Find(x => x.ComponentName == "ecm_pod");
            Assert.IsNotNull(ecmStrip);
            Assert.IsFalse(ecmStrip.Strippable);
            Assert.IsEmpty(ecmStrip.StripCommand);

            var lightBay = TacSimEconomyParsers.ParseBayLines(new[]
            {
                "Vanguard (#88) stands in a workshop.",
                "Condition: operational.",
                "hull  damaged  360/400",
                "      cannon  intact",
                "armor hull  500.00cr  1h00",
                "all  500.00cr  1h00"
            });
            var lightStrip = TacSimEconomyParsers.BuildBayStripVsRepairPlan(lightBay, trade, "#88");
            Assert.AreEqual("repair", lightStrip.Verdict);
        }

        [Test]
        public void EconomyPanels_PreservesBayContextAndDispatchesConfirmedStripAndRefitSourcingActions()
        {
            var root = new GameObject("WaveOTRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, CrippledBayLines);
                Assert.IsNotNull(panels.LatestBayStripVsRepairPlan);
                Assert.AreEqual("strip_first", panels.LatestBayStripVsRepairPlan.Verdict);

                int beforeStrip = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_strip_part", "cannon"));
                Assert.AreEqual(beforeStrip, emitted.Count);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_strip_part", "cannon"));
                Assert.AreEqual("+bay/strip #88=cannon", emitted[emitted.Count - 1]);

                panels.SetProfitAdvisorOpen(true);
                Assert.AreEqual(8, panels.LatestBayRefitParts.Count);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("refit_fit", "tacsim.part.weapon.laser_mk1"));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("refit_fit", "tacsim.part.weapon.laser_mk1"));
                Assert.AreEqual("+bay/fit #88=laser tacsim.part.weapon.laser_mk1", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("refit_buy", "tacsim.part.sensor.thermal_mk1"));
                Assert.AreEqual("+market/quote 902=1", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("refit_craft", "tacsim.part.sensor.thermal_mk1"));
                Assert.AreEqual("+works/quote sight_thermal", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
