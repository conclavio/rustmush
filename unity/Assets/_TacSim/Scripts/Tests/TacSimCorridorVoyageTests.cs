using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimCorridorVoyageTests
    {
        private const string CorridorJson = @"{
          ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 1 },
          ""entries"": {
            ""ceres_port"": {
              ""kind"": ""port"",
              ""def"": {
                ""venue"": ""Ceres Freeport"",
                ""location"": ""ceres"",
                ""vendors"": [{
                  ""asks"": [
                    { ""good"": ""metals"", ""price_major"": 200 },
                    { ""good"": ""ice_ore"", ""price_major"": 40 },
                    { ""good"": ""strategic_ore"", ""price_major"": 200 }
                  ]
                }]
              }
            },
            ""stickney_port"": {
              ""kind"": ""port"",
              ""def"": {
                ""venue"": ""Stickney Yards"",
                ""location"": ""stickney"",
                ""vendors"": [{
                  ""bids"": [
                    { ""good"": ""metals"", ""price_major"": 260 },
                    { ""good"": ""ice_ore"", ""price_major"": 95 },
                    { ""good"": ""strategic_ore"", ""price_major"": 1500 }
                  ]
                }]
              }
            },
            ""route.ceres_stickney"": {
              ""kind"": ""route"",
              ""def"": { ""from"": ""ceres"", ""to"": ""stickney"", ""duration_days"": 4, ""hazard"": 2 }
            }
          }
        }";

        [Test]
        public void Simulate_ComputesNetVoyageProfitAndFlagsDominantOutlier()
        {
            var doc = JsonNode.Parse(CorridorJson);
            var rep = TacSimCorridorVoyageModel.Simulate(doc, null, "dray");

            Assert.AreEqual(3, rep.Legs.Count);
            Assert.AreEqual("strategic_ore", rep.Legs[0].GoodId);
            Assert.AreEqual(126800, rep.Legs[0].NetProfitCr);
            Assert.AreEqual(1, rep.OutlierCount);

            var fast = TacSimCorridorVoyageModel.Simulate(doc, null, "dray_p");
            Assert.AreEqual(86, fast.Legs[0].UnitsLoaded);
            Assert.Less(fast.Legs[0].EffectiveDays, rep.Legs[0].EffectiveDays);
        }

        [Test]
        public void Simulate_ParsesShippedLegsInterdictionDirectedFallbackAndStowage()
        {
            const string ShippedStyle = @"{
              ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 55 },
              ""entries"": {
                ""ceres_port"": {
                  ""kind"": ""port"",
                  ""def"": {
                    ""venue"": ""ceres"",
                    ""location"": ""ceres_freeport"",
                    ""vendors"": [{
                      ""stock"": [{ ""good"": ""metal_ore"", ""qty"": 500 }],
                      ""asks"": [{ ""good"": ""metal_ore"", ""price_major"": 60 }],
                      ""bids"": [{ ""good"": ""structural_alloys"", ""price_major"": 520, ""intake"": 40 }]
                    }]
                  }
                },
                ""stickney_port"": {
                  ""kind"": ""port"",
                  ""def"": {
                    ""venue"": ""stickney"",
                    ""location"": ""stickney_yards"",
                    ""vendors"": [{
                      ""stock"": [{ ""good"": ""structural_alloys"", ""qty"": 7000 }],
                      ""asks"": [{ ""good"": ""structural_alloys"", ""price_major"": 450 }],
                      ""bids"": [{ ""good"": ""metal_ore"", ""price_major"": 160, ""intake"": 240 }]
                    }]
                  }
                },
                ""ceres_stickney"": {
                  ""kind"": ""route"",
                  ""def"": {
                    ""from"": ""ceres_freeport"",
                    ""to"": ""stickney_yards"",
                    ""legs"": [
                      { ""to"": ""kirkwood_depot"", ""base_s"": 86400, ""hazard"": 4, ""interdiction"": 3 },
                      { ""to"": ""stickney_yards"", ""base_s"": 777600 }
                    ]
                  }
                }
              }
            }";

            var goods = new[]
            {
                new StudioGoodEntry { Id = "metal_ore", Label = "Metal Ore", Stowage = "stow.ore" },
                new StudioGoodEntry { Id = "structural_alloys", Label = "Structural Alloys", Stowage = "stow.bulk" },
            };
            var doc = JsonNode.Parse(ShippedStyle);
            var drayRep = TacSimCorridorVoyageModel.Simulate(doc, goods, "dray");

            var ore = drayRep.Legs.Find(l => l.GoodId == "metal_ore");
            var alloy = drayRep.Legs.Find(l => l.GoodId == "structural_alloys");
            Assert.IsNotNull(ore);
            Assert.IsNotNull(alloy);
            Assert.AreEqual(10.0, ore.EffectiveDays, 0.01);
            Assert.AreEqual(4.0, ore.CumulativeHazard, 0.01);
            Assert.AreEqual(3.0, ore.CumulativeInterdiction, 0.01);
            Assert.IsTrue(ore.StowageIncompatible);
            Assert.IsFalse(ore.UsedReverseFallback);
            Assert.AreEqual(1, drayRep.IncompatibleLegCount);

            Assert.IsTrue(alloy.UsedReverseFallback);
            Assert.IsTrue(alloy.ThinMarket);
            Assert.IsFalse(alloy.StowageIncompatible);

            var drayPRep = TacSimCorridorVoyageModel.Simulate(doc, goods, "dray_p");
            Assert.AreEqual(0, drayPRep.IncompatibleLegCount);
        }

        [Test]
        public void Simulate_FlagsUnreachableRouteWhenNoEdgeConnectsPorts()
        {
            var doc = JsonNode.Parse(@"{
              ""manifest"": { ""id"": ""tacsim.lane.isolated"", ""version"": 1 },
              ""entries"": {
                ""port_a"": { ""kind"": ""port"", ""def"": { ""venue"": ""Alpha"", ""location"": ""loc_a"", ""vendors"": [{ ""asks"": [{ ""good"": ""metals"", ""price_major"": 100 }], ""bids"": [] }] } },
                ""port_b"": { ""kind"": ""port"", ""def"": { ""venue"": ""Beta"", ""location"": ""loc_b"", ""vendors"": [{ ""asks"": [], ""bids"": [{ ""good"": ""metals"", ""price_major"": 300, ""intake"": 200 }] }] } }
              }
            }");

            var rep = TacSimCorridorVoyageModel.Simulate(doc, null, "dray");
            Assert.AreEqual(1, rep.UnreachableLegCount);
            Assert.IsTrue(rep.Legs[0].UnreachableRoute);
            Assert.IsTrue(rep.Warnings.Exists(w => w.Contains("No corridor route connects")));

            // Sums bid intake across tied-price vendors & normalizes unknown hullId to "dray"
            var mbDoc = JsonNode.Parse(@"{
              ""manifest"": { ""id"": ""tacsim.lane.mb"", ""version"": 1 },
              ""entries"": {
                ""port_a"": { ""kind"": ""port"", ""def"": { ""venue"": ""A"", ""location"": ""a"", ""vendors"": [{ ""asks"": [{ ""good"": ""metals"", ""price_major"": 100 }], ""bids"": [] }] } },
                ""port_b"": { ""kind"": ""port"", ""def"": { ""venue"": ""B"", ""location"": ""b"", ""vendors"": [{ ""asks"": [], ""bids"": [{ ""good"": ""metals"", ""price_major"": 250, ""intake"": 60 }] }, { ""asks"": [], ""bids"": [{ ""good"": ""metals"", ""price_major"": 250, ""intake"": 70 }] }] } },
                ""r"": { ""kind"": ""route"", ""def"": { ""from"": ""a"", ""to"": ""b"", ""duration_days"": 2 } }
              }
            }");
            var mbRep = TacSimCorridorVoyageModel.Simulate(mbDoc, null, "unknown_hull");
            Assert.AreEqual("dray", mbRep.HullId);
            Assert.AreEqual(130, mbRep.Legs[0].SellBidIntake);
            Assert.IsFalse(mbRep.Legs[0].ThinMarket);
        }

        [Test]
        public void FleetTradeAssignmentMatrix_AssignsEachHullNicheAndComputesConvoyThroughput()
        {
            var gOre = new StudioGoodEntry { Id = "iron_ore", Label = "Iron Ore", Stowage = "stow.ore" };
            gOre.Measures["si.mass_kg"] = 1000; gOre.Measures["si.volume_l"] = 1000;
            var gLux = new StudioGoodEntry { Id = "luxury_chips", Label = "Luxury Chips", Stowage = "stow.bulk" };
            gLux.Measures["si.mass_kg"] = 1000; gLux.Measures["si.volume_l"] = 1000;
            var gGrn = new StudioGoodEntry { Id = "grain_bulk", Label = "Grain Bulk", Stowage = "stow.bulk" };
            gGrn.Measures["si.mass_kg"] = 1000; gGrn.Measures["si.volume_l"] = 1000;
            var goods = new[] { gOre, gLux, gGrn };

            var doc = JsonNode.Parse(@"{
              ""manifest"": { ""id"": ""tacsim.lane.convoy_test"", ""version"": 1 },
              ""entries"": {
                ""ceres_port"": { ""kind"": ""port"", ""def"": { ""venue"": ""Ceres"", ""location"": ""ceres"", ""vendors"": [{ ""asks"": [{ ""good"": ""iron_ore"", ""price_major"": 100 }, { ""good"": ""luxury_chips"", ""price_major"": 400 }, { ""good"": ""grain_bulk"", ""price_major"": 50 }], ""bids"": [] }] } },
                ""mars_port"": { ""kind"": ""port"", ""def"": { ""venue"": ""Mars"", ""location"": ""mars"", ""vendors"": [{ ""asks"": [], ""bids"": [{ ""good"": ""iron_ore"", ""price_major"": 240, ""intake"": 200 }, { ""good"": ""luxury_chips"", ""price_major"": 720, ""intake"": 200 }, { ""good"": ""grain_bulk"", ""price_major"": 95, ""intake"": 200 }] }] } },
                ""route.cm"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres"", ""to"": ""mars"", ""duration_days"": 4, ""hazard"": 2 } }
              }
            }");

            var mat = TacSimCorridorVoyageModel.BuildFleetTradeAssignmentMatrix(doc, goods);
            Assert.AreEqual(3, mat.ActiveHullCount);
            Assert.AreEqual("A", mat.Grade);
            Assert.AreEqual(100, mat.HullDiversityScore);
            Assert.AreEqual(0, mat.ObsoleteHullIds.Count);
            Assert.AreEqual("corvette", mat.Assignments[0].RecommendedHullId);
            Assert.AreEqual("dray_p", mat.Assignments[1].RecommendedHullId);
            Assert.AreEqual("dray", mat.Assignments[2].RecommendedHullId);
            Assert.That(mat.MarkdownMatrix, Does.Contain("### Multi-Hull Fleet Convoy Profitability Matrix"));
        }
    }
}
