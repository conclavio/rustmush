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

        // B-398: raises are capital too, and a mill may name a list of further inputs.
        [Test]
        public void AnalyzePort_CountsCapitalRaisesAndEveryMillInput()
        {
            var doc = JsonNode.Parse(@"{""orgs"":[{""id"":""a"",""capital_major"":50000,""raises"":[250000]}],
                ""vendors"":[{""org"":""a"",""mill"":[{""ore"":""metal_ore"",""into"":""metals"",""ratio"":{""ore"":5,""product"":2},""per_ic_day_t"":40,
                ""with"":[{""good"":""carbon_ore"",""per_ratio"":1},{""good"":""volatiles"",""per_ratio"":2}]}]}]}");
            var goods = new[]
            {
                new StudioGoodEntry { Id = "metals", ReferenceMajor = 200 },
                new StudioGoodEntry { Id = "metal_ore", ReferenceMajor = 70 },
                new StudioGoodEntry { Id = "carbon_ore", ReferenceMajor = 10 },
                new StudioGoodEntry { Id = "volatiles", ReferenceMajor = 20 },
            };
            var vendor = TacSimStorefrontEconomicsModel.AnalyzePort(doc, goods).Vendors[0];
            Assert.AreEqual(300000.0, vendor.OrgCapitalCr, 0.01);
            Assert.AreEqual("carbon_ore + volatiles", vendor.Mills[0].WithGood);
            Assert.AreEqual(0.0, vendor.Mills[0].MarginPerOutputCr, 0.01);
        }

        [Test]
        public void AnalyzePort_ComputesMillDailyProfitAndFindsInvertedSpreads()
        {
            var doc = JsonNode.Parse(PortPackJson);
            var rep = TacSimStorefrontEconomicsModel.AnalyzePort(doc["entries"]["ceres_port"]["def"]);

            Assert.AreEqual(1, rep.Vendors.Count);
            Assert.AreEqual(800000.0, rep.TotalStockValuationCr, 0.5);
            Assert.AreEqual(400, rep.TotalDailyMillProfitCr);
            CollectionAssert.AreEqual(new[] { "metals" }, rep.SamePortArbitrageGoods);
        }

        [Test]
        public void AnalyzePort_SupportsProcessMillCoInput()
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
        }

        [Test]
        public void AnalyzePort_FlagsOneCreditLoopsAndInvalidMills()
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
        public void CorridorView_ShowsThePortSolvency()
        {
            var host = new GameObject("PortSolvencyStabilizerHost");
            try
            {
                var view = new TacSimCorridorView(host.transform, null, (_, __) => { }, _ => { }, () => { });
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
                doc = TacSimStorefrontEconomicsModel.StampStorefrontVendorPreset(doc, "thin_hub", "water_chandlery", "", "", out _);

                view.SetSolvencyStressParams(30, 100);
                view.Refresh(doc, "thin_hub", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastSolvencyStress);
                Assert.AreEqual(50, view.LastSolvencyStress.SolvencyHealthScore);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CorridorView_ShowsTheStorefrontAdvice()
        {
            var host = new GameObject("PortEconomyFullHealHost");
            try
            {
                var view = new TacSimCorridorView(host.transform, null, (_, __) => { }, _ => { }, () => { });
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
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        // B-186: the loader refuses a vendor at a mining site, so a site without one lacks nothing.
        [Test]
        public void MiningSites_HaveNoStorefrontFindingAndTakeNoVendor()
        {
            var empty = JsonNode.Parse(@"{ ""venue"": ""New Outpost"", ""orgs"": [], ""vendors"": [] }");
            var found = TacSimStorefrontEconomicsModel.AnalyzePortReadiness(empty, null, 30, 50).Findings;
            Assert.AreEqual(1, found.Count);
            Assert.AreEqual("EMPTY_STOREFRONT_PORT", found[0].Code);

            empty["site"] = JsonNode.NewObject();
            Assert.AreEqual(0, TacSimStorefrontEconomicsModel.AnalyzePortReadiness(empty, null, 30, 50).Findings.Count);
            Assert.AreSame(empty, TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(empty, "water_chandlery", "site", "", "", out string orgId));
            Assert.AreEqual(string.Empty, orgId);
        }

        // B-185: a known mill kind, one clerk, boards that the port has, and objects that the author picked.
        [Test]
        public void StorefrontPresets_AreOnesTheLoaderTakes()
        {
            var port = JsonNode.Parse(@"{
                ""venue"": ""ceres"",
                ""rooms"": { ""exchange"": ""neighborhood.ceres_freeport.room.c07_exchange"" },
                ""orgs"": [{ ""id"": ""occator"", ""name"": ""Occator"", ""capital_major"": 1000 }],
                ""vendors"": [],
                ""refinery"": { ""operator"": ""occator"" }
            }");
            const string counter = "neighborhood.ceres_freeport.item.exchange_manifold";
            const string signer = "neighborhood.ceres_freeport.npc.sondergaard";
            foreach (var preset in TacSimStorefrontEconomicsModel.StorefrontVendorPresets)
            {
                var next = TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(port, preset.Id, "ceres_port", counter, signer, out string orgId);
                var vendor = next["vendors"][0];
                Assert.AreEqual(counter, vendor.Str("storefront"), preset.Id);
                Assert.AreEqual(signer, vendor.Str("signatory"), preset.Id);
                Assert.AreEqual(orgId, vendor.Str("org"), preset.Id);
                Assert.AreEqual(1, next["orgs"].AsArray().FindAll(o => o.Str("id") == orgId).Count, preset.Id);
                foreach (string side in new[] { "asks", "bids" })
                    foreach (var line in vendor[side].AsArray())
                        foreach (var board in line["boards"].AsArray())
                            Assert.AreEqual("exchange", board.AsString(), preset.Id);
                if (!vendor["mill"].IsArray) continue;
                foreach (var mill in vendor["mill"].AsArray())
                {
                    CollectionAssert.Contains(new[] { "mill", "refine", "process" }, mill.Str("kind", "mill"), preset.Id);
                    if (mill.Str("kind", "mill") == "refine") Assert.AreEqual("occator", orgId);
                }
            }

            port["vendors"].Add(JsonNode.Parse(@"{ ""org"": ""occator"", ""agent"": ""ceres_port.clerk"" }"));
            var second = TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(port, "ore_smelter", "other", counter, signer, out _);
            Assert.AreEqual("ceres_port.clerk", second["vendors"][1].Str("agent"));
            StringAssert.Contains("already keep a storefront", TacSimStorefrontEconomicsModel.StorefrontPresetBlocker(port, "alloy_foundry"));
            port.RemoveKey("refinery");
            StringAssert.Contains("has none", TacSimStorefrontEconomicsModel.StorefrontPresetBlocker(port, "alloy_foundry"));
        }
    }
}
