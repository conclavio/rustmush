using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveNWBayWorkbenchTests
    {
        [Test]
        public void WaveNW_CoopDrydock()
        {
            var rootGo = new GameObject("WaveNW_BayWorkbenchTest");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);

                var trade = new TacSimTradeAndShipState();
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""credits_minor"": 500000,
                    ""ship"": {
                        ""hull_id"": ""#10"",
                        ""hull_name"": ""Salt Moth"",
                        ""class"": ""dray_p"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 0,
                            ""cargo_limit_kg"": 86000,
                            ""stores_days"": 30,
                            ""stores_limit_days"": 120
                        }
                    }
                }"));
                hud.BindTradeState(trade);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);

                // The Co-op Drydock card is blocked until the bay calls her sound, and then takes two presses.
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.Drydock);
                StringAssert.Contains("Current: Dray-P Prospector", hud.EconomyPanels.CoopDrydockSummarySnapshot);
                Assert.IsFalse(hud.EconomyPanels.IsCoopDrydockRefitInteractable(toProspector: false), "nobody has said how she is");
                void Bay(string needsRepair)
                {
                    BookFeed.Give(hud.EconomyPanels, TradeTerminalTab.Industry, ("bay", BookFeed.List(TacSimBayRows.Row(@"""hull_id"":""#10"",""needs_repair"":" + needsRepair))));
                    hud.EconomyPanels.SetProfitAdvisorOpen(false);
                }
                Bay("true");
                Assert.IsFalse(hud.EconomyPanels.IsCoopDrydockRefitInteractable(toProspector: false));
                Bay("false");
                Assert.IsFalse(hud.EconomyPanels.IsCoopDrydockRefitInteractable(toProspector: true), "Already Dray-P so Prospector refit disabled");
                Assert.IsTrue(hud.EconomyPanels.IsCoopDrydockRefitInteractable(toProspector: false), "Standard Dray refit unlocked when hold/stores/bay clear");
                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerCoopDrydockRefitForTests(toProspector: false));
                Assert.AreEqual(0, emitted.Count, "First Co-op Drydock refit click arms confirmation");
                Assert.IsTrue(hud.EconomyPanels.TriggerCoopDrydockRefitForTests(toProspector: false));
                Assert.AreEqual("+coop/refit standard", emitted[emitted.Count - 1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
