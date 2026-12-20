using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimStorefrontEconomicsTests
    {
        private const string PortPackJson = @"{
          ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 1 },
          ""entries"": {
            ""ceres_port"": {
              ""kind"": ""port"",
              ""def"": {
                ""venue"": ""Ceres Freeport"",
                ""orgs"": [{ ""id"": ""freeport_exchange"", ""capital_major"": 250000 }],
                ""vendors"": [{
                  ""org"": ""freeport_exchange"",
                  ""stock"": [{ ""good"": ""metals"", ""qty"": 4000 }],
                  ""asks"": [{ ""good"": ""metals"", ""price_major"": 200 }],
                  ""bids"": [
                    { ""good"": ""metal_ore"", ""price_major"": 70, ""intake"": 240 },
                    { ""good"": ""metals"", ""price_major"": 220, ""intake"": 50 }
                  ],
                  ""mill"": [{
                    ""ore"": ""metal_ore"", ""into"": ""metals"",
                    ""ratio"": { ""ore"": 5, ""product"": 2 },
                    ""batch_t"": 20, ""per_ic_day_t"": 40
                  }]
                }]
              }
            }
          }
        }";

        [Test]
        public void AnalyzePort_ComputesMillDailyProfitAndRepairsInvertedSpreads()
        {
            var doc = JsonNode.Parse(PortPackJson);
            var rep = TacSimStorefrontEconomicsModel.AnalyzePort(doc["entries"]["ceres_port"]["def"]);

            Assert.AreEqual(1, rep.Vendors.Count);
            Assert.AreEqual(800000.0, rep.TotalStockValuationCr, 0.5);
            Assert.AreEqual(400, rep.TotalDailyMillProfitCr);
            CollectionAssert.AreEqual(new[] { "metals" }, rep.SamePortArbitrageGoods);

            var fixedDoc = TacSimStorefrontEconomicsModel.RepairPortInvertedSpreads(doc, "ceres_port", 10.0, out int fixedCount);
            Assert.AreEqual(1, fixedCount);

            var clean = TacSimStorefrontEconomicsModel.AnalyzePort(fixedDoc["entries"]["ceres_port"]["def"]);
            Assert.AreEqual(0, clean.SamePortArbitrageGoods.Count);
            Assert.AreEqual(0, clean.Vendors[0].InvertedSpreadCount);
        }

        [Test]
        public void AnalyzePort_SupportsProcessMillCoInputAndHealsStorefrontIssues()
        {
            const string ProcessPortJson = @"{
              ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 55 },
              ""entries"": {
                ""stickney_port"": {
                  ""kind"": ""port"",
                  ""def"": {
                    ""venue"": ""stickney"",
                    ""orgs"": [{ ""id"": ""stickney_yards"", ""capital_major"": 50000 }],
                    ""vendors"": [{
                      ""org"": ""stickney_yards"",
                      ""stock"": [{ ""good"": ""ammo_ap_30"", ""qty"": 4800 }],
                      ""asks"": [
                        { ""good"": ""ammo_ap_30"", ""price_major"": 12 },
                        { ""good"": ""volatiles"", ""price_major"": 0 }
                      ],
                      ""bids"": [
                        { ""good"": ""structural_alloys"", ""price_major"": 460, ""intake"": 10 },
                        { ""good"": ""carbon_ore"", ""price_major"": 60, ""intake"": 20 },
                        { ""good"": ""ammo_ap_30"", ""price_major"": 15, ""intake"": 100 }
                      ],
                      ""mill"": [{
                        ""kind"": ""process"",
                        ""ore"": ""structural_alloys"",
                        ""into"": ""ammo_ap_30"",
                        ""ratio"": { ""ore"": 1, ""product"": 500 },
                        ""with"": { ""good"": ""carbon_ore"", ""per_ratio"": 1 },
                        ""batch_t"": 1,
                        ""per_ic_day_t"": 1,
                        ""floor_t"": 4800
                      }]
                    }]
                  }
                }
              }
            }";

            var goods = new[] { new StudioGoodEntry { Id = "volatiles", ReferenceMajor = 100 } };
            var doc = JsonNode.Parse(ProcessPortJson);
            var rep = TacSimStorefrontEconomicsModel.AnalyzePort(doc["entries"]["stickney_port"]["def"], goods);

            CollectionAssert.AreEqual(new[] { "ammo_ap_30" }, rep.SamePortArbitrageGoods);
            Assert.AreEqual(1, rep.TotalUnpricedQuotes);
            Assert.AreEqual(1, rep.TotalUnstockedAsks);

            var mill = rep.Vendors[0].Mills[0];
            Assert.AreEqual("process", mill.Kind);
            Assert.AreEqual("carbon_ore", mill.WithGood);
            Assert.AreEqual(60.0, mill.WithUnitCostCr, 0.01);
            Assert.AreEqual(11.0, mill.MarginPerOutputCr, 0.1);
            Assert.AreEqual(5500, mill.DailyProfitCr);

            var healedDoc = TacSimStorefrontEconomicsModel.RepairPortStorefrontIssues(doc, "stickney_port", goods, out var healRep);
            Assert.AreEqual(1, healRep.RepairedPrices);
            Assert.AreEqual(1, healRep.SeededStock);
            Assert.AreEqual(1, healRep.FixedSpreads);
            Assert.AreEqual(3, healRep.TotalFixed);

            var after = TacSimStorefrontEconomicsModel.AnalyzePort(healedDoc["entries"]["stickney_port"]["def"], goods);
            Assert.AreEqual(0, after.SamePortArbitrageGoods.Count);
            Assert.AreEqual(0, after.TotalUnpricedQuotes);
            Assert.AreEqual(0, after.TotalUnstockedAsks);
        }

        [Test]
        public void RepairPortInvertedSpreads_LiftsOneCreditAskFloorAndFlagsInvalidMills()
        {
            var doc = JsonNode.Parse(@"{
              ""manifest"": { ""id"": ""tacsim.lane.edge"", ""version"": 1 },
              ""entries"": {
                ""edge_port"": {
                  ""kind"": ""port"",
                  ""def"": {
                    ""venue"": ""Edge Depot"",
                    ""orgs"": [{ ""id"": ""o"", ""capital_major"": 100000 }],
                    ""vendors"": [{
                      ""org"": ""o"",
                      ""stock"": [{ ""good"": ""cheap_scrap"", ""qty"": 500 }],
                      ""asks"": [{ ""good"": ""cheap_scrap"", ""price_major"": 1 }],
                      ""bids"": [{ ""good"": ""cheap_scrap"", ""price_major"": 1, ""intake"": 100 }],
                      ""mill"": [{ ""kind"": ""smelt"", ""ore"": ""metals"", ""into"": ""metals"", ""ratio"": { ""ore"": 0, ""product"": 1 }, ""per_ic_day_t"": 0 }]
                    }]
                  }
                }
              }
            }");

            var rep = TacSimStorefrontEconomicsModel.AnalyzePort(doc["entries"]["edge_port"]["def"]);
            CollectionAssert.AreEqual(new[] { "cheap_scrap" }, rep.SamePortArbitrageGoods);
            Assert.IsTrue(rep.Vendors[0].Warnings.Exists(w => w.Contains("identical input and output")));
            Assert.IsTrue(rep.Vendors[0].Warnings.Exists(w => w.Contains("positive ratio")));

            var fixedDoc = TacSimStorefrontEconomicsModel.RepairPortInvertedSpreads(doc, "edge_port", 10.0, out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 1);
            var after = TacSimStorefrontEconomicsModel.AnalyzePort(fixedDoc["entries"]["edge_port"]["def"]);
            Assert.AreEqual(0, after.SamePortArbitrageGoods.Count);
            Assert.AreEqual(0, after.Vendors[0].InvertedSpreadCount);

            // Duplicate asks/bids on one vendor keep min positive ask & max positive bid (matching Pass 1)
            var dupDoc = JsonNode.Parse(@"{
                ""venue"": ""Dup Quotes"",
                ""orgs"": [{ ""id"": ""o"", ""capital_major"": 100000 }],
                ""vendors"": [{
                    ""org"": ""o"",
                    ""stock"": [{ ""good"": ""water"", ""qty"": 200 }],
                    ""asks"": [{ ""good"": ""water"", ""price_major"": 40 }, { ""good"": ""water"", ""price_major"": 80 }],
                    ""bids"": [{ ""good"": ""water"", ""price_major"": 50, ""intake"": 20 }, { ""good"": ""water"", ""price_major"": 50, ""intake"": 30 }, { ""good"": ""water"", ""price_major"": 30, ""intake"": 10 }]
                }]
            }");
            var dupRep = TacSimStorefrontEconomicsModel.AnalyzePort(dupDoc);
            CollectionAssert.AreEqual(new[] { "water" }, dupRep.SamePortArbitrageGoods);
            Assert.AreEqual(1, dupRep.Vendors[0].InvertedSpreadCount);
            Assert.AreEqual(40.0, dupRep.Vendors[0].Spreads[0].AskCr.Value, 0.001);
            Assert.AreEqual(50.0, dupRep.Vendors[0].Spreads[0].BidCr.Value, 0.001);
            Assert.AreEqual(50.0, dupRep.Vendors[0].Spreads[0].IntakeQty, 0.001);
        }

        [Test]
        public void CorridorView_StabilizePortSolvency_HealsInsolventAndStockoutTo100()
        {
            var host = new GameObject("PortSolvencyStabilizerHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimCorridorView(host.transform, null, (doc, _) => committed = doc, _ => { }, () => { });
                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.thin_hub"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""thin_hub"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Thin Hub"",
                                ""area"": ""neighborhood.thin_hub"",
                                ""orgs"": [{ ""id"": ""thin_buyer"", ""name"": ""Thin Buyer"", ""capital_major"": 10000, ""faction"": ""freeport"" }],
                                ""vendors"": [{
                                    ""org"": ""thin_buyer"",
                                    ""storefront"": ""neighborhood.thin_hub.item.thin"",
                                    ""stock"": [], ""asks"": [],
                                    ""bids"": [{ ""good"": ""structural_alloys"", ""price_major"": 500, ""intake"": 60, ""boards"": [""exchange""], ""refresh"": { ""per_ic_day"": 10, ""cap"": 60 } }]
                                }]
                            }
                        }
                    }
                }");
                doc = TacSimStorefrontEconomicsModel.StampStorefrontVendorPreset(doc, "thin_hub", "water_chandlery", out _);

                view.SetSolvencyStressParams(30, 100);
                view.Refresh(doc, "thin_hub", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastSolvencyStress);
                Assert.AreEqual(50, view.LastSolvencyStress.SolvencyHealthScore);

                var rep = view.TriggerStabilizePortSolvency(20);
                Assert.AreEqual(2, rep.VendorsStabilized);
                Assert.AreEqual(100, rep.AfterScore);
                Assert.AreEqual(168000L, rep.TotalCapitalInjectedCr);
                Assert.IsNotNull(committed);

                view.Refresh(committed, "thin_hub", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastSolvencyStress.SolvencyHealthScore);
                Assert.AreEqual(0, view.TriggerStabilizePortSolvency(20).VendorsStabilized);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CorridorView_StorefrontReadinessAndFullHealer_RepairsMillsOrgsSpreadsAndSolvencyIdempotently()
        {
            var host = new GameObject("PortEconomyFullHealHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimCorridorView(host.transform, null, (doc, _) => committed = doc, _ => { }, () => { });
                var cat = ContentStudioCatalog.Empty();
                cat.Goods.Add(new StudioGoodEntry { Id = "metal_ore", ReferenceMajor = 70.0 });
                cat.Goods.Add(new StudioGoodEntry { Id = "metals", ReferenceMajor = 200.0 });
                cat.Goods.Add(new StudioGoodEntry { Id = "volatiles", ReferenceMajor = 100.0 });

                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.broken_port"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""broken_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Broken Freeport"",
                                ""area"": ""neighborhood.broken"",
                                ""orgs"": [{ ""id"": ""thin_smelter"", ""name"": ""Thin Smelter"", ""capital_major"": 5000, ""faction"": ""freeport"" }],
                                ""vendors"": [
                                    {
                                        ""org"": ""thin_smelter"",
                                        ""stock"": [{ ""good"": ""metals"", ""qty"": 200 }],
                                        ""asks"": [
                                            { ""good"": ""metals"", ""price_major"": 100 },
                                            { ""good"": ""volatiles"", ""price_major"": 0 }
                                        ],
                                        ""bids"": [
                                            { ""good"": ""metal_ore"", ""price_major"": 70, ""intake"": 1000, ""refresh"": { ""per_ic_day"": 40, ""cap"": 1000 } },
                                            { ""good"": ""metals"", ""price_major"": 220, ""intake"": 50 }
                                        ],
                                        ""mill"": [
                                            { ""kind"": ""smelt"", ""ore"": ""metal_ore"", ""into"": ""metals"", ""ratio"": { ""ore"": 5, ""product"": 2 }, ""per_ic_day_t"": 40 },
                                            { ""kind"": ""smelt"", ""ore"": ""metals"", ""into"": ""metals"", ""ratio"": { ""ore"": 0, ""product"": 1 }, ""per_ic_day_t"": 0 }
                                        ]
                                    },
                                    {
                                        ""org"": ""orphan_chandler"",
                                        ""stock"": [{ ""good"": ""volatiles"", ""qty"": 500 }],
                                        ""asks"": [{ ""good"": ""volatiles"", ""price_major"": 100 }],
                                        ""bids"": []
                                    }
                                ]
                            }
                        }
                    }
                }");

                view.SetSolvencyStressParams(30, 100);
                view.Refresh(doc, "broken_port", cat);
                Assert.IsNotNull(view.LastStorefrontReadiness);
                Assert.AreEqual(6, view.LastStorefrontReadiness.TotalErrors);
                Assert.AreEqual(4, view.LastStorefrontReadiness.TotalWarnings);
                Assert.AreEqual("F", view.LastStorefrontReadiness.Grade);

                var res = view.TriggerHealPortStorefrontFull();
                Assert.IsTrue(res.Changed);
                Assert.AreEqual(1, res.SynthesizedOrgsCount);
                Assert.AreEqual(4, res.RepairedMillsCount);
                Assert.AreEqual(2, res.RepairedQuotesAndStockCount);
                Assert.AreEqual(100, res.AfterScore);
                Assert.AreEqual("A", res.AfterGrade);
                Assert.IsNotNull(committed);

                view.Refresh(committed, "broken_port", cat);
                Assert.IsTrue(view.LastStorefrontReadiness.ReadyForRelease);
                Assert.AreEqual(0, view.LastStorefrontReadiness.AutoFixableCount);
                Assert.IsFalse(TacSimStorefrontEconomicsModel.HealPortStorefrontFull(committed, "broken_port", cat.Goods, 30, 100).Changed);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
