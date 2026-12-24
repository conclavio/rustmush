using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimWaveNVIndustryTests
    {
        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "crates", "tacsim", "content", "industry", "recipes-v2.json")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            string cwd = Directory.GetCurrentDirectory();
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(cwd); i++)
            {
                if (File.Exists(Path.Combine(cwd, "crates", "tacsim", "content", "industry", "recipes-v2.json")))
                    return cwd;
                cwd = Directory.GetParent(cwd)?.FullName;
            }
            return null;
        }

        [Test]
        public void WaveNV_WorksAndYardCatalogsPinDirectlyToServerIndustryContentJson()
        {
            string root = FindRepoRoot();
            Assert.IsNotNull(root, "Repo root must be discoverable for content pinning");

            var recipesJson = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "crates", "tacsim", "content", "industry", "recipes-v2.json")));
            var recipeEntries = recipesJson["entries"].AsObject();
            Assert.IsNotNull(recipeEntries);

            var expectedWorksIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in recipeEntries)
            {
                if (string.Equals(kv.Value.Str("kind", string.Empty), "recipe", StringComparison.Ordinal))
                    expectedWorksIds.Add(kv.Key);
            }
            Assert.AreEqual(expectedWorksIds.Count, TacSimEconomyParsers.WorksCatalog.Length, "Unity WorksCatalog must match recipes-v2.json count");
            for (int i = 0; i < TacSimEconomyParsers.WorksCatalog.Length; i++)
            {
                var w = TacSimEconomyParsers.WorksCatalog[i];
                Assert.IsTrue(expectedWorksIds.Contains(w.Id), $"Unexpected works recipe {w.Id}");
                var def = recipeEntries[w.Id]["def"];
                Assert.AreEqual(def.Str("label", string.Empty), w.Label, $"Label mismatch on works recipe {w.Id}");
                Assert.AreEqual(def.Int("work_units", -1), w.WorkUnits, $"Work units mismatch on works recipe {w.Id}");
            }

            var hullsJson = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "crates", "tacsim", "content", "industry", "hulls-v2.json")));
            var hullEntries = hullsJson["entries"].AsObject();
            Assert.IsNotNull(hullEntries);

            var expectedHullIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in hullEntries)
            {
                if (string.Equals(kv.Value.Str("kind", string.Empty), "recipe", StringComparison.Ordinal))
                    expectedHullIds.Add(kv.Key);
            }
            Assert.AreEqual(expectedHullIds.Count, TacSimEconomyParsers.YardCatalog.Length, "Unity YardCatalog must match hulls-v2.json count");
            for (int i = 0; i < TacSimEconomyParsers.YardCatalog.Length; i++)
            {
                var h = TacSimEconomyParsers.YardCatalog[i];
                Assert.IsTrue(expectedHullIds.Contains(h.Id), $"Unexpected hull recipe {h.Id}");
                var def = hullEntries[h.Id]["def"];
                Assert.AreEqual(def.Str("label", string.Empty), h.Label, $"Label mismatch on hull recipe {h.Id}");
                Assert.AreEqual(def.Int("work_units", -1), h.WorkUnits, $"Work units mismatch on hull recipe {h.Id}");
                bool serverHeavy = false;
                var reqs = def["requires"].AsArray();
                if (reqs != null)
                {
                    for (int r = 0; r < reqs.Count; r++)
                    {
                        if (string.Equals(reqs[r].AsString(string.Empty), "tacsim.yard.heavy", StringComparison.Ordinal))
                            serverHeavy = true;
                    }
                }
                Assert.AreEqual(serverHeavy, h.HeavyYardOnly, $"HeavyYardOnly mismatch on {h.Id}");
            }
        }

        [Test]
        public void WaveNV_IndustryWorkbenchSupportsCatalogCategoriesChainsQuoteCommissionShortfallBuyAndStickneyFund()
        {
            var rootGo = new GameObject("WaveNV_UnityIndustryTest");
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
                        ""hull_name"": ""Dray"",
                        ""stowage"": {
                            ""cargo_kg"": 35000,
                            ""cargo_limit_kg"": 100000,
                            ""items"": [
                                { ""good"": ""metal_ore"", ""label"": ""Metal Ore"", ""quantity"": 30, ""unit"": ""t"", ""mass_kg"": 30000 },
                                { ""good"": ""structural_alloys"", ""label"": ""Structural Alloys"", ""quantity"": 5, ""unit"": ""t"", ""mass_kg"": 5000 }
                            ]
                        }
                    }
                }"));
                hud.BindTradeState(trade);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);

                // 1. Category counts cover all 29 works + 17 yard hulls + 3 ore chains
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.Refining);
                Assert.AreEqual(5, hud.EconomyPanels.VisibleIndustryCatalogCountSnapshot);
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.Munitions);
                Assert.AreEqual(8, hud.EconomyPanels.VisibleIndustryCatalogCountSnapshot);
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.Parts);
                Assert.AreEqual(13, hud.EconomyPanels.VisibleIndustryCatalogCountSnapshot);
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.Modules);
                Assert.AreEqual(3, hud.EconomyPanels.VisibleIndustryCatalogCountSnapshot);
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.LightYard);
                Assert.AreEqual(6, hud.EconomyPanels.VisibleIndustryCatalogCountSnapshot);
                StringAssert.Contains("Prospector hull", hud.EconomyPanels.IndustryCatalogSummarySnapshot);
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.HeavyYard);
                Assert.AreEqual(11, hud.EconomyPanels.VisibleIndustryCatalogCountSnapshot);
                StringAssert.Contains("Tycho lifter hull", hud.EconomyPanels.IndustryCatalogSummarySnapshot);

                // 2. Refining chains reflect 30t Metal Ore = 3x batch and emit +works/quote metals 3 & +works/order metals 3
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.Chains);
                Assert.AreEqual(3, hud.EconomyPanels.VisibleIndustryCatalogCountSnapshot);
                StringAssert.Contains("Hold 30t (3x)", hud.EconomyPanels.IndustryCatalogSummarySnapshot);
                StringAssert.Contains("Smelted Alloys", hud.EconomyPanels.IndustryCatalogSummarySnapshot);
                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstCatalogQuoteForTests());
                Assert.AreEqual("+works/quote metals 3", emitted[emitted.Count - 1]);
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstCatalogOrderForTests());
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstCatalogOrderForTests());
                Assert.AreEqual("+works/order metals 3", emitted[emitted.Count - 1]);

                // 3. Custom batch qty & org beneficiary on Works
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.Refining);
                hud.EconomyPanels.SetIndustryBatchQtyForTests(4);
                hud.EconomyPanels.SetIndustryOrgForTests("HouseVane");
                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstCatalogQuoteForTests());
                Assert.AreEqual("+works/quote carbon_feedstock 4", emitted[emitted.Count - 1]);
                // 2-click armed confirm for order
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstCatalogOrderForTests());
                Assert.AreEqual(1, emitted.Count);
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstCatalogOrderForTests());
                Assert.AreEqual("+works/order carbon_feedstock 4=HouseVane", emitted[emitted.Count - 1]);

                // 4. Stickney guard on +yard/fund: disabled at Ceres, enabled at Stickney with 2-click confirm
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.LightYard);
                Assert.IsFalse(hud.EconomyPanels.IsFirstCatalogFundOrgInteractable, "Fund Org must be disabled away from Stickney");
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""stickney"", ""credits_minor"": 500000, ""ship"": { ""hull_id"": ""#10"", ""hull_name"": ""Dray"" } }"));
                hud.EconomyPanels.RebuildIndustryCatalogCards(trade);
                Assert.IsTrue(hud.EconomyPanels.IsFirstCatalogFundOrgInteractable, "Fund Org must unlock at Stickney");
                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstCatalogFundOrgForTests());
                Assert.AreEqual(0, emitted.Count, "First Fund Org click arms confirmation");
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstCatalogFundOrgForTests());
                Assert.AreEqual("+yard/fund dray=HouseVane", emitted[emitted.Count - 1]);

                // 5. BoM quote, Commissioned Hull Stow, Private Ask Listed, and Per-Shortfall Buy live buttons
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "The yard here: 3 slots, 2 free.",
                    "Order 14: tv_prospector x1, short 5 structural_alloys, 2 industrial_parts.",
                    "tv_prospector x1: bill 5 structural_alloys, 2 industrial_parts, 1 tacsim.part.plant.light_mk1; 2 IC days (48 work units); fee 480.00cr; booking fee 50.00cr.",
                    "Order 11: the yard commissions her as PROS-09; she is handed over when the work is done.",
                    "Stickney Clerk lists you 2 industrial_parts at 120.00cr each for order 14; buy again to take it."
                });

                Assert.IsNotNull(hud.EconomyPanels.LatestIndustryQuote);
                Assert.AreEqual(3, hud.EconomyPanels.LatestIndustryQuote.BillItems.Count);
                Assert.IsTrue(hud.EconomyPanels.LatestIndustryQuote.BillItems[2].IsPart);
                Assert.IsNotNull(hud.EconomyPanels.LatestCommissionedHull);
                Assert.AreEqual("PROS-09", hud.EconomyPanels.LatestCommissionedHull.Mark);

                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerStowCommissionedHullForTests());
                Assert.AreEqual("+bay/stow PROS-09=#10", emitted[emitted.Count - 1]);

                Assert.IsTrue(hud.EconomyPanels.TriggerBookQuotedForTests());
                Assert.IsTrue(hud.EconomyPanels.TriggerBookQuotedForTests());
                Assert.AreEqual("+yard/order tv_prospector=HouseVane", emitted[emitted.Count - 1]);

                Assert.IsTrue(hud.EconomyPanels.TriggerTakePrivateAskForTests());
                Assert.IsTrue(hud.EconomyPanels.TriggerTakePrivateAskForTests());
                Assert.AreEqual("+yard/buy 14=industrial_parts", emitted[emitted.Count - 1]);

                Assert.IsTrue(hud.EconomyPanels.TriggerFirstOrderShortfallBuyForTests(1));
                Assert.IsTrue(hud.EconomyPanels.TriggerFirstOrderShortfallBuyForTests(1));
                Assert.AreEqual("+yard/buy 14=industrial_parts", emitted[emitted.Count - 1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
