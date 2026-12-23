using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimOuterBodiesTests
    {
        private const string OuterBodiesJson = @"{
          ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" },
          ""entries"": {
            ""ceres_halo"": {
              ""kind"": ""body"",
              ""def"": {
                ""outer_kind"": ""asteroid_cluster"",
                ""orbit_au"": 2.86563,
                ""period_days"": 1681.861,
                ""phase_deg_at_epoch"": 0,
                ""radius_km"": 500,
                ""surface_mg"": 1,
                ""zone"": ""core"",
                ""ore_families"": [""ice_ore"", ""metal_ore""],
                ""elements"": [[73794240000, 2.767, 0.077, 10.53, 75.5, 82.0, 308.5, 0.214]]
              }
            },
            ""europa"": {
              ""kind"": ""body"",
              ""def"": {
                ""outer_kind"": ""moon"",
                ""parent"": ""jupiter"",
                ""orbit_au"": 0.00449,
                ""period_days"": 3.554,
                ""phase_deg_at_epoch"": 104.244,
                ""radius_km"": 1561,
                ""surface_mg"": 131,
                ""elements"": [[73794240000, 0.00448, 0.0096, 2.05, 349.2, 205.3, 43.4, 101.3]]
              }
            },
            ""uranus"": {
              ""kind"": ""body"",
              ""def"": {
                ""outer_kind"": ""planet"",
                ""orbit_au"": 20.025,
                ""period_days"": 30705.9,
                ""phase_deg_at_epoch"": 180,
                ""radius_km"": 25362,
                ""surface_mg"": 887,
                ""elements"": [
                  [73794240000, 20.025, 0.047, 0.77, 74.0, 96.9, 142.2, 0.0117],
                  [73809878400, 20.025, 0.047, 0.77, 74.0, 96.9, 144.3, 0.0117]
                ]
              }
            }
          }
        }";

        [Test]
        public void Analyze_CategorizesBodiesAndComputesBrachistochroneTransit()
        {
            var doc = JsonNode.Parse(OuterBodiesJson);
            var report = TacSimOuterBodiesModel.Analyze(doc);

            Assert.AreEqual(3, report.Bodies.Count);
            Assert.AreEqual(1, report.PlanetCount);
            Assert.AreEqual(1, report.MoonCount);
            Assert.AreEqual(1, report.ClusterCount);
            Assert.AreEqual(0, report.Warnings.Count);

            var ceres = report.Bodies.Find(b => b.Id == "ceres_halo");
            var uranus = report.Bodies.Find(b => b.Id == "uranus");
            var europa = report.Bodies.Find(b => b.Id == "europa");

            Assert.AreEqual(5.2085, europa.HeliocentricAu, 0.001);
            var byId = TacSimOuterBodiesModel.IndexBodiesById(report.Bodies);
            var transit = TacSimOuterBodiesModel.ComputeFlipBurnTransit(ceres, uranus, 0.0, 500.0, byId);
            Assert.AreEqual(22.891, transit.DistanceAu, 0.02);
            Assert.Greater(transit.DurationDays, 15.0);
            Assert.IsTrue(transit.SynodicPeriodDays.HasValue);
            Assert.Greater(transit.SynodicPeriodDays.Value, 1700.0);
            Assert.Greater(transit.PropellantMassFractionPct, 20.0);
            Assert.IsTrue(transit.ExceedsDrayTankage);

            var econBurn = TacSimOuterBodiesModel.ComputeFlipBurnTransit(ceres, uranus, 0.0, 100.0, byId);
            Assert.IsFalse(econBurn.ExceedsDrayTankage);
            Assert.Less(econBurn.DrayPropellantNeedT, 80.0);

            var window = TacSimOuterBodiesModel.FindOptimalTransitWindow(ceres, uranus, 0.0, 0.0, 500.0, byId);
            Assert.Less(window.MinDistanceAu, 18.0);
            Assert.Greater(window.SavingsDays, 1.5);
        }

        [Test]
        public void ParentRelativeMoons_KeepTrueLocalSeparationAndRepairNormalizesBrokenClusters()
        {
            const string moonsAndBrokenJson = @"{
              ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" },
              ""entries"": {
                ""europa"": {
                  ""kind"": ""body"",
                  ""def"": {
                    ""outer_kind"": ""moon"",
                    ""parent"": ""jupiter"",
                    ""orbit_au"": 0.00449,
                    ""period_days"": 3.554,
                    ""phase_deg_at_epoch"": 104.244,
                    ""epoch_ic"": 74152540800,
                    ""radius_km"": 1561,
                    ""surface_mg"": 131,
                    ""elements"": [[73794240000, 0.00448, 0.0096, 2.05, 349.2, 205.3, 43.4, 101.3]]
                  }
                },
                ""ganymede"": {
                  ""kind"": ""body"",
                  ""def"": {
                    ""outer_kind"": ""moon"",
                    ""parent"": ""jupiter"",
                    ""orbit_au"": 0.007153,
                    ""period_days"": 7.155,
                    ""phase_deg_at_epoch"": 234.228,
                    ""epoch_ic"": 74152540800,
                    ""radius_km"": 2631,
                    ""surface_mg"": 143,
                    ""elements"": [[73794240000, 0.00715, 0.0015, 2.0, 335.1, 177.7, 81.2, 50.3]]
                  }
                },
                ""bad_cluster"": {
                  ""kind"": ""body"",
                  ""def"": {
                    ""outer_kind"": ""asteroid_cluster"",
                    ""orbit_au"": 4.0,
                    ""period_days"": 0,
                    ""phase_deg_at_epoch"": 12,
                    ""radius_km"": 0,
                    ""surface_mg"": 0,
                    ""zone"": ""outer_rim"",
                    ""ore_families"": [""unobtainium""],
                    ""spectral_classes"": [""x_type""],
                    ""elements"": [
                      [73809878400, 4.0, 0.05, 5.0, 0, 0, 10, 0.1],
                      [73794240000, 4.0, 0.05, 5.0, 0, 0, 5, 0.1]
                    ]
                  }
                }
              }
            }";

            var doc = JsonNode.Parse(moonsAndBrokenJson);
            var report = TacSimOuterBodiesModel.Analyze(doc);
            var byId = TacSimOuterBodiesModel.IndexBodiesById(report.Bodies);

            var localHop = TacSimOuterBodiesModel.ComputeFlipBurnTransit(byId["europa"], byId["ganymede"], 500.0, 500.0, byId);
            Assert.IsTrue(localHop.SameParentSystem);
            Assert.Less(localHop.DistanceAu, 0.013);
            Assert.IsTrue(localHop.SynodicPeriodDays.HasValue);
            Assert.AreEqual(7.1, localHop.SynodicPeriodDays.Value, 0.2);

            var audit = TacSimOuterBodiesModel.AuditOuterBodies(doc);
            Assert.Greater(audit.ErrorCount, 0);
            Assert.Greater(audit.WarningCount, 0);

            var repaired = TacSimOuterBodiesModel.HealOuterBodiesPack(doc, out _);
            Assert.AreEqual(0, TacSimOuterBodiesModel.AuditOuterBodies(repaired).ErrorCount);
            // The loader takes any zone, ore family or spectral class, so the heal leaves the author's words.
            Assert.AreEqual("outer_rim", repaired["entries"]["bad_cluster"]["def"].Str("zone", ""));
            Assert.AreEqual("unobtainium", repaired["entries"]["bad_cluster"]["def"]["ore_families"][0].AsString(""));

            var patched = TacSimOuterBodiesModel.UpdateOuterBodyMetadata(repaired, "bad_cluster", "core", new[] { "strategic_ore" }, new[] { "m_type" });
            var patchedReport = TacSimOuterBodiesModel.Analyze(patched);
            var patchedCluster = patchedReport.Bodies.Find(b => b.Id == "bad_cluster");
            Assert.AreEqual("core", patchedCluster.Zone);
            Assert.AreEqual(1, patchedCluster.SpectralClasses.Count);
            Assert.AreEqual("m_type", patchedCluster.SpectralClasses[0]);

            // Resolves an in-document custom parent & exposes ParentXAu/ParentYAu
            var customDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""planet_nine"": {
                        ""kind"": ""body"",
                        ""def"": { ""outer_kind"": ""planet"", ""orbit_au"": 6.5, ""period_days"": 6050, ""phase_deg_at_epoch"": 0, ""epoch_ic"": 73794240000, ""radius_km"": 18000, ""surface_mg"": 900, ""elements"": [[73794240000, 6.5, 0.02, 1.0, 0, 0, 0, 0.05]] }
                    },
                    ""nine_ring"": {
                        ""kind"": ""body"",
                        ""def"": { ""outer_kind"": ""asteroid_cluster"", ""parent"": ""planet_nine"", ""orbit_au"": 0.02, ""period_days"": 5.0, ""phase_deg_at_epoch"": 0, ""epoch_ic"": 73794240000, ""radius_km"": 400, ""surface_mg"": 1, ""elements"": [[73794240000, 0.02, 0.01, 0.5, 0, 0, 0, 72.0]] }
                    }
                }
            }");
            var customRepaired = TacSimOuterBodiesModel.HealOuterBodiesPack(customDoc, out _);
            var customReport = TacSimOuterBodiesModel.Analyze(customRepaired);
            var customById = TacSimOuterBodiesModel.IndexBodiesById(customReport.Bodies);
            var ringPos = TacSimOuterBodiesModel.BodyPositionAuAtDay(customById["nine_ring"], 0.0, customById);
            Assert.IsTrue(ringPos.ParentXAu.HasValue && ringPos.ParentYAu.HasValue);
            Assert.AreEqual(6.37, ringPos.ParentXAu.Value, 0.01);

            // Add, duplicate, update orbital parameters, and enforce parent-dependency & minimum-body guards on remove
            var addedDoc = TacSimOuterBodiesModel.AddOuterBody(customRepaired, out string newClusterId, "trojan_l4", "asteroid_cluster", "", 5.2);
            Assert.AreEqual("trojan_l4", newClusterId);
            Assert.AreEqual(0, TacSimOuterBodiesModel.AuditOuterBodies(addedDoc).ErrorCount);

            var dupDoc = TacSimOuterBodiesModel.DuplicateOuterBody(addedDoc, newClusterId, out string dupId);
            Assert.AreEqual("trojan_l4_copy", dupId);
            Assert.AreEqual(60.0, dupDoc["entries"][dupId]["def"].Double("phase_deg_at_epoch", 0.0), 0.01);

            var updatedDoc = TacSimOuterBodiesModel.UpdateOuterBodyMetadata(dupDoc, dupId, orbitAu: 4.0, recalcKeplerPeriod: true, radiusKm: 800, surfaceMg: 5);
            Assert.AreEqual(2922.048, updatedDoc["entries"][dupId]["def"].Double("period_days", 0.0), 0.05);
            Assert.AreEqual(800, updatedDoc["entries"][dupId]["def"].Int("radius_km", 0));

            // Cannot delete planet_nine while nine_ring orbits it
            TacSimOuterBodiesModel.RemoveOuterBody(updatedDoc, "planet_nine", out string parentErr);
            Assert.IsFalse(string.IsNullOrEmpty(parentErr));

            // Can remove duplicate cleanly
            var prunedDoc = TacSimOuterBodiesModel.RemoveOuterBody(updatedDoc, dupId, out string removeErr);
            Assert.IsTrue(string.IsNullOrEmpty(removeErr));
            Assert.IsFalse(prunedDoc["entries"].ContainsKey(dupId));
        }

        private static JsonNode Shipped() =>
            TacSimContentWizardGoldenTests.Read("content", "sky", "outer_bodies.json");

        [Test]
        public void ASummaryIsHeldToItsElementsTableAndTheHealTakesTheTablesNumbers()
        {
            var shipped = Shipped();
            Assert.AreEqual(0, TacSimOuterBodiesModel.AuditOuterBodies(shipped).Findings.Count);
            var same = TacSimOuterBodiesModel.HealOuterBodiesPack(shipped, out var none);
            Assert.AreEqual(0, none.TotalChanges);
            Assert.AreEqual(shipped.ToJson(), same.ToJson());

            foreach (var (field, value) in new[] { ("orbit_au", 2.9), ("phase_deg_at_epoch", 296.377), ("period_days", 1720.0) })
            {
                var doc = Shipped();
                var def = doc["entries"]["ceres_halo"]["def"];
                double before = def.Double(field, 0.0);
                def[field] = JsonNode.FromDouble(value);
                var audit = TacSimOuterBodiesModel.AuditOuterBodies(doc);
                Assert.AreEqual(1, audit.Findings.Count, field);
                Assert.AreEqual("ELEMENTS_DISAGREE", audit.Findings[0].Code);
                var healed = TacSimOuterBodiesModel.HealOuterBodiesPack(doc, out var result);
                Assert.AreEqual(1, result.TotalChanges, field);
                Assert.AreEqual(before, healed["entries"]["ceres_halo"]["def"].Double(field, 0.0), before * 0.005, field);
            }
        }

        [Test]
        public void AddStampDuplicateAndEditKeepTheSummaryAndTheTableInStep()
        {
            var shipped = Shipped();
            foreach (var preset in new[] { "main_belt_metallic", "trojan_ice_cluster", "jovian_ice_moon", "kuiper_dwarf_world" })
            {
                var stamped = TacSimOuterBodiesModel.StampOuterBodyPreset(shipped, preset, out string id);
                Assert.AreEqual(0, TacSimOuterBodiesModel.AuditOuterBodies(stamped).ErrorCount, preset);
                var edited = TacSimOuterBodiesModel.UpdateOuterBodyMetadata(stamped, id, orbitAu: 4.25, periodDays: 3100.0, phaseDegAtEpoch: 200.0);
                Assert.AreEqual(0, TacSimOuterBodiesModel.AuditOuterBodies(edited).ErrorCount, preset);
            }
            foreach (var id in shipped["entries"].AsObject().Keys)
            {
                var copy = TacSimOuterBodiesModel.DuplicateOuterBody(shipped, id, out string copyId);
                Assert.AreEqual(0, TacSimOuterBodiesModel.AuditOuterBodies(copy).ErrorCount, id);
                Assert.AreEqual(1, copy["entries"][copyId]["def"]["elements"].AsArray().Count);
            }
            // A body with many rows is where its table says.
            var same = TacSimOuterBodiesModel.UpdateOuterBodyMetadata(shipped, "ceres_halo", orbitAu: 4.0, periodDays: 10.0, phaseDegAtEpoch: 1.0);
            Assert.AreEqual(shipped.ToJson(), same.ToJson());
        }

        [Test]
        public void TheHealNeverAddsABodyOrAnOreFamily()
        {
            var empty = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"" }, ""entries"": {} }");
            Assert.AreEqual(1, TacSimOuterBodiesModel.AnalyzeOuterBodiesReadiness(empty).TotalErrorCount);
            Assert.AreEqual(empty.ToJson(), TacSimOuterBodiesModel.HealOuterBodiesPack(empty, out _).ToJson());

            var partial = TacSimOuterBodiesModel.HealOuterBodiesPack(JsonNode.Parse(OuterBodiesJson), out var healed);
            Assert.Greater(healed.AfterReadiness.TotalWarningCount, 0);
            Assert.AreEqual(0, healed.AfterReadiness.AutoFixableCount);
            TacSimOuterBodiesModel.HealOuterBodiesPack(partial, out var second);
            Assert.AreEqual(0, second.TotalChanges);
        }

        [Test]
        public void AnalyzeReadiness_FindsTheFaultsOfAnEmptyAndAPartialPack()
        {
            var emptyDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {}
            }");
            var beforeEmpty = TacSimOuterBodiesModel.AnalyzeOuterBodiesReadiness(emptyDoc);
            Assert.AreEqual(1, beforeEmpty.TotalErrorCount);
            Assert.IsFalse(beforeEmpty.ReadyForRelease);

            // This one has no frontier cluster, carbon ore, strategic ore, M type or epoch_ic.
            var partialDoc = JsonNode.Parse(OuterBodiesJson);
            var partialBefore = TacSimOuterBodiesModel.AnalyzeOuterBodiesReadiness(partialDoc);
            Assert.Less(partialBefore.ReadinessScore, 100);
            Assert.Greater(partialBefore.CoverageGapCount, 0);
        }
    }
}
