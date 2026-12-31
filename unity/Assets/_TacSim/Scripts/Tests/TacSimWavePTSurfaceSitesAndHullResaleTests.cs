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
    /// Wave PT: Surface Mining Site Directory & Bonded Paper Planner + Hull Resale Admission Checklist.
    /// </summary>
    public sealed class TacSimWavePTSurfaceSitesAndHullResaleTests
    {
        private static TacSimTradeAndShipState BuildWavePTTradeFixture(long creditsMinor = 800000L, bool withCargo = true)
        {
            string itemsJson = withCargo
                ? @"[ { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 5, ""unit"": ""t"" } ]"
                : "[]";
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100}.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""propellant"", ""available_qty"": 100, ""unit_price_minor"": 4000, ""price_text"": ""40.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""provisions"", ""available_qty"": 100, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {{
                        ""cargo_kg"": {(withCargo ? 5000 : 0)},
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": {(withCargo ? 2000 : 0)},
                        ""cargo_limit_l"": 80000,
                        ""tank_kg"": 40000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 50,
                        ""stores_limit_days"": 120,
                        ""items"": {itemsJson}
                    }}
                }}
            }}"));
            return trade.Charted();
        }

        [Test]
        public void BuildSurfaceMiningSiteDirectoryAdvisor_RanksSevenSitesByBankrollAndLicenseTier()
        {
            var rich = TacSimEconomyParsers.BuildSurfaceMiningSiteDirectoryAdvisor(BuildWavePTTradeFixture(800000L), (true, "In force"));
            Assert.AreEqual(7, rich.Rows.Count);
            Assert.AreEqual("bonded_tier_ready", rich.Status);
            Assert.AreEqual(7, rich.AffordableCount);
            Assert.IsNotNull(rich.RecommendedSite);
            Assert.AreEqual("occator", rich.RecommendedSite.PortWord);
            Assert.AreEqual(700000L, rich.RecommendedSite.UpfrontMinor);
            Assert.AreEqual("+ship/plan occator", rich.RecommendedPlanCommand);

            var starter = TacSimEconomyParsers.BuildSurfaceMiningSiteDirectoryAdvisor(BuildWavePTTradeFixture(50000L), (false, "None"));
            Assert.AreEqual("commons_starter", starter.Status);
            Assert.AreEqual(2, starter.AffordableCount);
            Assert.AreEqual("rheasilvia", starter.RecommendedSite.PortWord);
            Assert.AreEqual("+ship/plan rheasilvia", starter.RecommendedPlanCommand);
        }

        [Test]
        public void EconomyPanels_WavePTSurfaceSitesAndHullResaleButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePTRoot");
            try
            {
                var trade = BuildWavePTTradeFixture(950000L, withCargo: true);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.EconomyPanels.OpenedInPlaceOf += emitted.Add;
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceMiningSites);
                Assert.AreEqual("bonded_tier_ready", panels.LatestSurfaceMiningSites.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_sites_claims", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_sites_license", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_sites_plan", string.Empty));

                Assert.Contains("+claim", emitted);
                Assert.Contains("+license", emitted);
                Assert.Contains("+ship/plan occator", emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceMiningSites);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
