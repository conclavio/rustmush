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
        public void WaveNW_BayWorkbenchParsesFullQuotesBaleAndSupportsSelectiveOrderBerthStowFitStripScrapReturnAndCoopDrydock()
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

                // 1. Full +bay workshop report with salvor at-risk, itemized jobs, store part price, floor, hold draw, mag split, bale & workshop berth
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "At your risk: the claim on her is open, and a failed claim repays nothing.",
                    "Salt Moth (#99) stands in a workshop.",
                    "Condition: operational.",
                    "  hull           damaged   42/100",
                    "      laser_mount  broken",
                    "      torpedo_bay  nominal   2/6 rounds",
                    "  armor hull                           120.00cr  2h30",
                    "  replace laser_mount                  600.00cr  4h00",
                    "    the part                           320.00cr  from the workshop's stores",
                    "  rearm torpedo_bay (4 rounds, 2 torpedo)  30.00cr  0h30",
                    "  all                                  750.00cr  7h00",
                    "  floor                                210.00cr  the berth's cost, before margin",
                    "  From the carrier's hold, all of it: 1 structural_alloys, 1 industrial_parts.",
                    "  Rounds from her hold: 2 torpedo.",
                    "  Her bale after it: 450 kg of alloys and 600 kg of fittings left.",
                    "  Your right: title (everything).",
                    "  Berthed in this workshop; +bay/stow returns her to her carrier."
                });

                var bay = hud.EconomyPanels.LatestBayReport;
                Assert.IsTrue(bay.HasReport);
                Assert.IsTrue(bay.SalvorAtRisk);
                Assert.IsTrue(bay.InWorkshop);
                Assert.IsTrue(bay.HasTitleRight);
                Assert.AreEqual("workshop", bay.BerthState);
                Assert.AreEqual("210.00cr", bay.FloorCostText);
                Assert.IsTrue(bay.HasBale);
                Assert.AreEqual(450, bay.BaleAlloysKg);
                Assert.AreEqual(600, bay.BaleFittingsKg);
                Assert.AreEqual(3, bay.QuotedJobs.Count);
                Assert.AreEqual("320.00cr", bay.QuotedJobs[1].StorePartCostText);
                Assert.AreEqual(3, hud.EconomyPanels.BayQuotedJobCountSnapshot);
                StringAssert.Contains("[AT RISK]", hud.EconomyPanels.BayWorkbenchSummarySnapshot);
                StringAssert.Contains("450kg alloys / 600kg fittings", hud.EconomyPanels.BayWorkbenchSummarySnapshot);

                // 2. Selective work order toggling jobs 0 & 2 -> +bay/order #99=hull,torpedo_bay
                Assert.IsFalse(hud.EconomyPanels.TriggerBayOrderSelectedForTests(), "Order Selected starts disabled with 0 jobs toggled");
                Assert.IsTrue(hud.EconomyPanels.ToggleBayQuotedJobForTests(0));
                Assert.IsTrue(hud.EconomyPanels.ToggleBayQuotedJobForTests(2));
                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerBayOrderSelectedForTests());
                Assert.IsTrue(hud.EconomyPanels.TriggerBayOrderSelectedForTests());
                Assert.AreEqual("+bay/order #99=hull,torpedo_bay", emitted[emitted.Count - 1]);

                // 3. Drydock lifecycle actions: Stow, Return Bale, Fit Part, 2-click Strip, 2-click Scrap
                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerBayStowForTests());
                Assert.AreEqual("+bay/stow #99", emitted[emitted.Count - 1]);

                Assert.IsTrue(hud.EconomyPanels.TriggerBayReturnBaleForTests());
                Assert.AreEqual("+bay/return #99", emitted[emitted.Count - 1]);

                hud.EconomyPanels.SetBayFitInputsForTests("laser_mount", "tacsim.part.weapon.laser_mk1");
                Assert.IsTrue(hud.EconomyPanels.TriggerBayFitPartForTests());
                Assert.IsTrue(hud.EconomyPanels.TriggerBayFitPartForTests());
                Assert.AreEqual("+bay/fit #99=laser_mount tacsim.part.weapon.laser_mk1", emitted[emitted.Count - 1]);

                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerBayStripComponentForTests(0));
                Assert.AreEqual(0, emitted.Count, "First Strip click arms confirmation");
                Assert.IsTrue(hud.EconomyPanels.TriggerBayStripComponentForTests(0));
                Assert.AreEqual("+bay/strip #99=laser_mount", emitted[emitted.Count - 1]);

                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerBayScrapForTests());
                Assert.AreEqual(0, emitted.Count, "First Scrap click arms confirmation");
                Assert.IsTrue(hud.EconomyPanels.TriggerBayScrapForTests());
                Assert.AreEqual("+bay/scrap #99", emitted[emitted.Count - 1]);

                // 4. Carrier-bay report with workshop-only elsewhere jobs exposes Berth in Workshop (+bay/berth)
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Prospector (#44) stands in a carrier bay (at 2x the workshop's time).",
                    "  rebuild hull                           needs a workshop",
                    "  Your right: title (everything)."
                });
                Assert.IsTrue(hud.EconomyPanels.LatestBayReport.InCarrierBay);
                Assert.AreEqual(1, hud.EconomyPanels.LatestBayReport.ElsewhereNotices.Count);
                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerBayBerthForTests());
                Assert.AreEqual("+bay/berth #44", emitted[emitted.Count - 1]);

                // 5. Permanent Co-op Drydock card: blocked while bay report shows damage, unlocks when clear -> 2-click +coop/refit standard
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.Drydock);
                StringAssert.Contains("Current: Dray-P Prospector", hud.EconomyPanels.CoopDrydockSummarySnapshot);
                // B-033, B-034: the server's report of a sound hull, with stores aboard
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Salt Moth (#10) stands in a workshop.",
                    "  Condition: operational.",
                    "    hull                         intact       100/100",
                    "      drive                      intact",
                    "  Nothing needs doing."
                });
                Assert.IsFalse(hud.EconomyPanels.LatestBayReport.HasDamage);
                foreach (var card in rootGo.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                    if (card.name == "BayComp_0")
                        Assert.Less(card.color.r, card.color.b, "an intact component is not drawn in the amber of damage");
                Assert.IsTrue(rootGo.GetComponentsInChildren<UnityEngine.UI.Image>(true).Any(c => c.name == "BayComp_0"));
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
