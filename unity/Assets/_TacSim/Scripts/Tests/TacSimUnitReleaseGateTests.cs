using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public class TacSimUnitReleaseGateTests
    {
        private static JsonNode MakeBrokenShipDoc()
        {
            return JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.broken_ship"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.unit.broken_ship"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Broken Freighter"",
                            ""class"": ""hauler"",
                            ""sections"": [{
                                ""id"": ""hull"", ""internals"": 120,
                                ""facets"": [
                                    { ""id"": ""front"", ""armor"": 60 },
                                    { ""id"": ""left"", ""armor"": 50 },
                                    { ""id"": ""right"", ""armor"": 50 },
                                    { ""id"": ""rear"", ""armor"": 40 }
                                ],
                                ""consequences"": [{ ""kind"": ""destroy_unit"" }, { ""kind"": ""remove_weapons"", ""section"": ""ghost"" }]
                            }],
                            ""components"": [
                                { ""id"": ""laser_a"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                { ""id"": ""laser_a"", ""section"": ""ghost_section"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } }
                            ],
                            ""silhouettes"": [
                                { ""band"": ""front"", ""width_cm"": 1200, ""height_cm"": 600, ""weights"": [{ ""section"": ""hull"", ""facet"": ""front"", ""weight"": 50 }] }
                            ],
                            ""logistics"": {
                                ""dry_mass_t"": 0, ""berths"": 4, ""occupant_allowance_kg"": 1500, ""payload_ceiling_kg"": 90000,
                                ""stowage"": {
                                    ""cargo"": { ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 100000, ""si.volume_l"": 120000 } },
                                    ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 5000 } },
                                    ""provisions"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 10, ""si.volume_l"": 25 } }
                                },
                                ""drive"": { ""class"": ""coast_hauler"", ""law"": { ""flip"": { ""accel_mg"": 1000, ""exhaust_kms"": 26833, ""landing_accel_mg"": 20 } } }
                            },
                            ""interior"": {
                                ""airlock"": ""room.airlock"",
                                ""berths_slot"": { ""room"": ""room.airlock"", ""maximum_items"": 1 },
                                ""rooms"": [
                                    { ""id"": ""room.airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"", ""desc"": ""Main ship airlock."" },
                                    { ""id"": ""room.bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"", ""desc"": ""Flight bridge."" },
                                    { ""id"": ""room.isolated"", ""name"": ""Isolated Bay"", ""kind"": ""walkable"", ""desc"": ""Sealed bay."" }
                                ],
                                ""exits"": [{ ""from"": ""room.airlock"", ""to"": ""room.bridge"", ""name"": ""bridge"" }]
                            }
                        }
                    }
                }
            }");
        }

        private static JsonNode MakeBrokenGroundTankDoc()
        {
            return JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.broken_tank"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                ""entries"": {
                    ""tacsim.unit.broken_tank"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Broken Line Tank"",
                            ""class"": ""armour"",
                            ""sections"": [{
                                ""id"": ""hull"", ""internals"": 200,
                                ""facets"": [
                                    { ""id"": ""front"", ""armor"": 400 },
                                    { ""id"": ""left"", ""armor"": 250 },
                                    { ""id"": ""right"", ""armor"": 250 },
                                    { ""id"": ""rear"", ""armor"": 150 },
                                    { ""id"": ""top"", ""armor"": 100 }
                                ],
                                ""consequences"": [{ ""kind"": ""destroy_unit"" }, { ""kind"": ""remove_weapons"", ""section"": ""ghost"" }]
                            }],
                            ""components"": [
                                { ""id"": ""gun"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                { ""id"": ""gun"", ""section"": ""missing_turret"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } }
                            ],
                            ""silhouettes"": [
                                { ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240, ""weights"": [{ ""section"": ""hull"", ""facet"": ""front"", ""weight"": 50 }] }
                            ]
                        }
                    }
                }
            }");
        }

        [Test]
        public void ABrokenShip_KeepsTheGateShut()
        {
            var doc = MakeBrokenShipDoc();
            var before = TacSimUnitReleaseGateModel.AnalyzeReleaseGate(doc, "inner_corridor");
            Assert.IsTrue(before.HasUnit);
            Assert.IsTrue(before.IsShip);
            Assert.IsTrue(before.HasInterior);
            Assert.IsTrue(before.HasLogistics);
            Assert.IsFalse(before.ReadyForRelease);
        }

        [Test]
        public void ABrokenGroundTank_KeepsTheGateShutInTheDesignerView()
        {
            var host = new GameObject("UnitReleaseGateViewTest");
            try
            {
                var view = new TacSimUnitDesignerView(
                    host.transform,
                    null,
                    (_, __) => { });

                view.Refresh(MakeBrokenGroundTankDoc());
                Assert.IsNotNull(view.LastReleaseGateReport);
                Assert.IsFalse(view.LastReleaseGateReport.ReadyForRelease);

                Assert.That(view.TelemetryText, Does.Contain("Unit advice ("));
                Assert.IsNotNull(view.LastCatalogUnitFleetMatrix);
                Assert.AreEqual(1, view.LastCatalogUnitFleetMatrix.TotalPacks);
                Assert.AreEqual(0, view.LastCatalogUnitFleetMatrix.ReadyPackCount);
                Assert.AreEqual(1, view.LastCatalogUnitFleetMatrix.GroundCount);
                Assert.That(view.TelemetryText, Does.Contain("Unit Fleet Matrix: advice score"));

                var emptyFleet = TacSimUnitReleaseGateModel.AuditCatalogUnitFleetMatrix(
                    new System.Collections.Generic.List<TacSimUnitReleaseGateModel.StudioUnitCatalogPackInput>());
                Assert.AreEqual(0, emptyFleet.FleetScore);
                Assert.AreEqual(1, emptyFleet.Findings.Count);
                Assert.AreEqual("EMPTY_UNIT_FLEET", emptyFleet.Findings[0].Code);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
