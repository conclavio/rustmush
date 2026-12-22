using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimSupplyChainAndStorefrontTests
    {
        [Test]
        public void SupplyChainModel_ClassifiesTiersAndDetectsUnderwaterRecipes()
        {
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon ore", ReferenceMajor = 50.0 },
                new StudioGoodEntry { Id = "structural_alloys", Label = "Structural alloys", ReferenceMajor = 700.0 },
                new StudioGoodEntry { Id = "industrial_parts", Label = "Industrial parts", ReferenceMajor = 950.0 },
            };
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.recipes"", ""version"": 2, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""fittings"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Fittings batch"",
                            ""work_units"": 6,
                            ""inputs"": [
                                { ""commodity"": ""structural_alloys"", ""units"": 5 },
                                { ""commodity"": ""carbon_ore"", ""units"": 1 }
                            ],
                            ""outputs"": [
                                { ""commodity"": ""industrial_parts"", ""units"": 5 }
                            ]
                        }
                    },
                    ""bad_loss"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Lossy scrap melt"",
                            ""work_units"": 4,
                            ""inputs"": [{ ""commodity"": ""industrial_parts"", ""units"": 2 }],
                            ""outputs"": [{ ""commodity"": ""carbon_ore"", ""units"": 1 }]
                        }
                    }
                }
            }");

            var graph = TacSimSupplyChainModel.Build(doc, goods);
            Assert.AreEqual(2, graph.Recipes.Count);
            Assert.AreEqual(3, graph.Commodities.Count);
            Assert.AreEqual(5, graph.EdgeCount);
            Assert.Contains("bad_loss", graph.UnderwaterRecipeIds);
            Assert.AreEqual("fittings", graph.BestMarginRecipeId);
            Assert.AreEqual(0, graph.UnpricedCommodities.Count);
            Assert.AreEqual("bad_loss", graph.Recipes[0].Id);
            Assert.AreEqual("fittings", graph.Recipes[1].Id);
            Assert.AreEqual(2, graph.Recipes[1].Inputs.Count);
            Assert.AreEqual(1, graph.Recipes[1].Outputs.Count);
        }

        [Test]
        public void StorefrontBundle_ValidatesBuildsAndStagesThreeLinkedFiles()
        {
            var goods = new List<StorefrontGoodSpec>
            {
                new StorefrontGoodSpec { Good = "structural_alloys", AskPriceMajor = 720, StockQty = 240 },
                new StorefrontGoodSpec { Good = "carbon_ore", AskPriceMajor = 0, StockQty = 0, BidPriceMajor = 50, IntakeQty = 120 }
            };
            var val = TacSimStorefrontBundleModel.Validate(
                "ceres_freeport", "room.c10_slack_line", "belt_alloys", "Belt Alloys Factor", "Tamsin Sato", 75000, goods);
            Assert.IsTrue(val.Ok);
            Assert.AreEqual("neighborhood.ceres_freeport.item.belt_alloys_manifold", val.StorefrontItemRef);
            Assert.AreEqual("neighborhood.ceres_freeport.npc.belt_alloys_clerk", val.SignatoryNpcRef);

            // B-018: refuses a good that the vendor would both sell and buy
            var bothGoods = new List<StorefrontGoodSpec>
            {
                new StorefrontGoodSpec { Good = "water", AskPriceMajor = 100, StockQty = 50, BidPriceMajor = 60 }
            };
            var badVal = TacSimStorefrontBundleModel.Validate(
                "ceres_freeport", "room.c10_slack_line", "bad_factor", "Bad Factor", "Clerk", 50000, bothGoods);
            Assert.IsFalse(badVal.Ok);
            Assert.IsTrue(badVal.Errors.Exists(e => e.Contains("cannot both sell and buy water")));

            // BuildBundle populates complete clerk profile + bid boards/refresh + registration snippets and deduplicates existing orgs
            var bundle1 = TacSimStorefrontBundleModel.BuildBundle(
                "ceres_freeport", "ceres_port", "room.c10_slack_line", "belt_alloys", "Belt Alloys Factor", "Tamsin Sato", 75000, "company", goods);
            Assert.IsFalse(string.IsNullOrEmpty(bundle1.Primary.RegistrationSnippet));
            Assert.IsFalse(string.IsNullOrEmpty(bundle1.Companions[0].RegistrationSnippet));
            Assert.IsFalse(string.IsNullOrEmpty(bundle1.Companions[1].RegistrationSnippet));
            var clerkProf = bundle1.Companions[0].Doc["entries"]["npc.belt_alloys_clerk"]["def"]["profile"];
            Assert.IsTrue(clerkProf["goals"].IsArray && clerkProf["goals"].AsArray().Count >= 1);
            Assert.IsTrue(clerkProf["fallback"].IsArray && clerkProf["fallback"].AsArray().Count >= 1);
            var firstBid = bundle1.Companions[1].Doc["entries"]["ceres_port"]["def"]["vendors"][0]["bids"][0];
            Assert.IsTrue(firstBid["boards"].IsArray);
            Assert.IsTrue(firstBid["refresh"].IsObject);
            var bundle2 = TacSimStorefrontBundleModel.BuildBundle(
                "ceres_freeport", "ceres_port", "room.c10_slack_line", "belt_alloys", "Belt Alloys Factor", "Tamsin Sato", 75000, "company", goods,
                existingLaneDoc: bundle1.Companions[1].Doc);
            Assert.AreEqual(1, bundle2.Companions[1].Doc["entries"]["ceres_port"]["def"]["orgs"].AsArray().Count);

            // The wizard run twice over its own packs edits its vendor and adds no second one.
            Assert.AreEqual(bundle1.Companions[1].Doc.ToJson(), bundle2.Companions[1].Doc.ToJson());
            WizardResult Over(WizardResult last, string vendor, int ask, params StorefrontGoodSpec[] more)
            {
                var rows = new List<StorefrontGoodSpec> { new StorefrontGoodSpec { Good = "structural_alloys", AskPriceMajor = ask, StockQty = 240 } };
                rows.AddRange(more);
                return TacSimStorefrontBundleModel.BuildBundle(
                    "ceres_freeport", "ceres_port", "room.c10_slack_line", vendor, "Belt Alloys Factor", "Tamsin Sato", 75000, "company",
                    rows, last.Primary.Doc, last.Companions[0].Doc, last.Companions[1].Doc);
            }
            // What the author added to the vendor by hand, and the form cannot set, stays.
            var second = Over(bundle1, "other", 300);
            var stored = second.Companions[1].Doc["entries"]["ceres_port"]["def"]["vendors"][0];
            stored["mill"] = JsonNode.Parse(@"{""later"":1}");
            var twice = Over(second, "belt_alloys", 800).Companions[1].Doc["entries"]["ceres_port"]["def"]["vendors"];
            Assert.AreEqual(@"{""later"":1}", twice[0]["mill"].ToJson());
            Assert.AreEqual(2, twice.Count);
            Assert.AreEqual("belt_alloys", twice[0].Str("org"));
            Assert.AreEqual(800, twice[0]["asks"][0].Int("price_major"));
            Assert.AreEqual("other", twice[1].Str("org"));

            // Run again without the bid, it leaves no old one: the row taken off, or the good now for sale,
            // which the server refuses when it is also bid.
            Assert.AreEqual(1, bundle1.Companions[1].Doc["entries"]["ceres_port"]["def"]["vendors"][0]["bids"].Count);
            var off = Over(bundle1, "belt_alloys", 720).Companions[1].Doc["entries"]["ceres_port"]["def"]["vendors"][0];
            Assert.IsFalse(off.AsObject().ContainsKey("bids"));
            var sells = Over(bundle1, "belt_alloys", 720, new StorefrontGoodSpec { Good = "carbon_ore", AskPriceMajor = 90, StockQty = 40 })
                .Companions[1].Doc["entries"]["ceres_port"]["def"]["vendors"][0];
            Assert.AreEqual(2, sells["asks"].Count);
            Assert.IsFalse(sells.AsObject().ContainsKey("bids"));

            // Rejects duplicate commodity IDs and non-positive bid intake
            var dupGoods = new List<StorefrontGoodSpec>
            {
                new StorefrontGoodSpec { Good = "water", AskPriceMajor = 0, StockQty = 0, BidPriceMajor = 60, IntakeQty = 0 },
                new StorefrontGoodSpec { Good = "WATER", AskPriceMajor = 120, StockQty = 20 },
            };
            var dupVal = TacSimStorefrontBundleModel.Validate(
                "ceres_freeport", "room.c10_slack_line", "dup_factor", "Dup Factor", "Clerk", 50000, dupGoods);
            Assert.IsFalse(dupVal.Ok);
            Assert.IsTrue(dupVal.Errors.Exists(e => e.Contains("Duplicate commodity id")));
            Assert.IsTrue(dupVal.Errors.Exists(e => e.Contains("Intake quantity")));

            var modalGo = new GameObject("TestModalStorefront");
            try
            {
                var modal = modalGo.AddComponent<TacSimContentStudioModal>();
                // Pre-stage an existing station pack with a room + baseline to verify non-destructive patching
                var existingStation = JsonNode.Parse(@"{""manifest"":{""id"":""neighborhood.ceres_freeport"",""version"":1,""kind"":""neighborhood""},""entries"":{""room.c10_slack_line"":{""kind"":""room"",""def"":{""name"":""Slack Line""}}}}");
                modal.Workspace.StageEdit("neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json", existingStation, existingStation);

                // Invalid multi-good bundle returns false without staging broken JSON
                bool invalidOk = modal.CreateStorefrontBundleFromWizard(
                    "ceres_freeport", "ceres_port", "room.c10_slack_line", "dup_factor", "Dup Factor", "Clerk", 50000, "syndicate", dupGoods);
                Assert.IsFalse(invalidOk);
                Assert.IsTrue(modal.ErrorMessage.Contains("Duplicate commodity id"));

                // Valid multi-good bundle patches existing station while preserving pre-existing room & baseline
                var multiGoods = new List<StorefrontGoodSpec>
                {
                    new StorefrontGoodSpec { Good = "structural_alloys", AskPriceMajor = 720, StockQty = 240 },
                    new StorefrontGoodSpec { Good = "water", AskPriceMajor = 140, StockQty = 300 },
                };
                bool addStorefront() => modal.CreateStorefrontBundleFromWizard(
                    "ceres_freeport", "ceres_port", "room.c10_slack_line", "belt_alloys", "Belt Alloys Factor", "Tamsin Sato", 75000, "syndicate", multiGoods);
                // Without a server nobody can say that there is no cast or lane pack yet.
                Assert.IsFalse(addStorefront());
                Assert.That(modal.ErrorMessage, Does.Contain("not connected"));
                Assert.AreEqual(1, modal.Workspace.Count);
                modal.Workspace.StageEdit("tacsim.cast.ceres_freeport", "cast/ceres_freeport.json", null, JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.cast.ceres_freeport"",""version"":1},""entries"":{}}"));
                modal.Workspace.StageEdit("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", null, JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.lane.ceres_phobos"",""version"":1},""entries"":{}}"));
                Assert.IsTrue(addStorefront());
                Assert.AreEqual(3, modal.Workspace.Count);
                var stagedStation = modal.Workspace.Get("neighborhood.ceres_freeport");
                Assert.IsNotNull(stagedStation);
                Assert.IsFalse(string.IsNullOrEmpty(stagedStation.BaselinePrettyJson));
                Assert.IsTrue(stagedStation.CurrentDoc["entries"]["room.c10_slack_line"].IsObject);
                Assert.IsTrue(stagedStation.CurrentDoc["entries"]["item.belt_alloys_manifold"].IsObject);
                var stagedLane = modal.Workspace.Get("tacsim.lane.ceres_phobos");
                Assert.IsNotNull(stagedLane);
                Assert.AreEqual(2, stagedLane.CurrentDoc["entries"]["ceres_port"]["def"]["vendors"][0]["asks"].AsArray().Count);
                Assert.AreEqual("syndicate", stagedLane.CurrentDoc["entries"]["ceres_port"]["def"]["orgs"][0].Str("faction", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(modalGo);
            }
        }

        [Test]
        public void SupplyChainResilienceAuditor_DetectsCyclesChokepointsAndFormatsLfMarkdown()
        {
            var goods = new System.Collections.Generic.List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "iron_ore", Label = "Iron Ore", ReferenceMajor = 100 },
                new StudioGoodEntry { Id = "refined_alloy", Label = "Refined Alloy", ReferenceMajor = 250 },
                new StudioGoodEntry { Id = "parts_a", Label = "Parts A", ReferenceMajor = 650 },
                new StudioGoodEntry { Id = "parts_b", Label = "Parts B", ReferenceMajor = 700 },
            };
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.industry.test"", ""version"": 1 },
                ""entries"": {
                    ""smelt"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Smelt"", ""work_units"": 4, ""inputs"": [{ ""commodity"": ""iron_ore"", ""units"": 2 }], ""outputs"": [{ ""commodity"": ""refined_alloy"", ""units"": 1 }] } },
                    ""fab_a"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Fab A"", ""work_units"": 5, ""inputs"": [{ ""commodity"": ""refined_alloy"", ""units"": 2 }], ""outputs"": [{ ""commodity"": ""parts_a"", ""units"": 1 }] } },
                    ""fab_b"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Fab B"", ""work_units"": 5, ""inputs"": [{ ""commodity"": ""refined_alloy"", ""units"": 2 }], ""outputs"": [{ ""commodity"": ""parts_b"", ""units"": 1 }] } }
                }
            }");

            var graph = TacSimSupplyChainModel.Build(doc, goods);
            var rep = TacSimSupplyChainModel.AuditResilience(graph);
            Assert.IsTrue(rep.Resilient);
            Assert.AreEqual(2, rep.MaxChainDepth);
            Assert.AreEqual(1, rep.ChokepointCommodityIds.Count);
            Assert.AreEqual("refined_alloy", rep.ChokepointCommodityIds[0]);
            Assert.AreEqual("A", rep.Grade);
            Assert.AreEqual(93, rep.ResilienceScore);

            string md = TacSimSupplyChainModel.FormatResilienceMarkdown(rep);
            Assert.IsTrue(md.Contains("SINGLE_SOURCE_CHOKEPOINT"));
            Assert.IsFalse(md.Contains("\r\n"));

            var emptyNet = TacSimSupplyChainModel.AuditCatalogEconomyNetwork(
                new System.Collections.Generic.List<TacSimSupplyChainModel.StudioEconomyNetworkPackInput>());
            Assert.AreEqual(0, emptyNet.NetworkScore);
            Assert.AreEqual("F", emptyNet.Grade);
            Assert.AreEqual(1, emptyNet.Findings.Count);
            Assert.AreEqual("EMPTY_ECONOMY_NETWORK", emptyNet.Findings[0].Code);

            var host = new UnityEngine.GameObject("EconomyNetViewTest");
            try
            {
                var cat = new ContentStudioCatalog();
                cat.Goods.AddRange(goods);
                var view = new TacSimComponentStudioView(host.transform, null, (_, __) => { });
                view.Refresh(doc, "smelt", cat);
                Assert.IsNotNull(view.LastCatalogEconomyNetwork);
                Assert.AreEqual(3, view.LastCatalogEconomyNetwork.TotalRecipes);
                Assert.AreEqual(4, view.LastCatalogEconomyNetwork.TotalGoods);

                var goodsDoc = JsonNode.Parse(@"{
                    ""measures"": [],
                    ""goods"": [
                        { ""id"": ""raw_ore"", ""label"": ""Raw Ore"", ""class"": ""raw"", ""stowage"": ""stow.bulk"", ""reference_major"": 50, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 500 } }
                    ]
                }");
                view.Refresh(goodsDoc, "raw_ore", cat);
                Assert.IsNotNull(view.LastCatalogEconomyNetwork);
                Assert.AreEqual(1, view.LastCatalogEconomyNetwork.TotalGoods);
                Assert.AreEqual(1, view.LastCatalogEconomyNetwork.GoodsPackCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
