using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimBallisticsPowerTests
    {
        [Test]
        public void BallisticsPowerModelAndView_AnalyzeResolutionAmmoCoreAndPlant()
        {
            var host = new GameObject("HostBP");
            var view = new TacSimComponentStudioView(host.transform, null, (_, __) => { });

            var resDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.resolution"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.resolution.stock"": {
                        ""kind"": ""resolution"",
                        ""def"": {
                            ""label"": ""Stock direct-fire"",
                            ""hit_curve"": [[0, 0], [500, 150], [1000, 350], [2000, 600], [16000, 980]],
                            ""p_min"": 10,
                            ""p_max"": 950
                        }
                    }
                }
            }");
            view.Refresh(resDoc, "tacsim.resolution.stock", ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastResolutionAnalysis);
            Assert.AreEqual(0, view.LastResolutionAnalysis.Warnings.Count);
            var shot = TacSimBallisticsPowerModel.EvaluateShot(view.LastResolutionAnalysis, 350, 1000, 3.0);
            Assert.Greater(shot.ClampedPermille, 380);
            Assert.Less(shot.ClampedPermille, 410);

            var ammoDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.he_105"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.ammunition.he_105"": {
                        ""kind"": ""ammunition"",
                        ""def"": { ""label"": ""105 mm HE"", ""damage"": 120, ""penetration_class"": ""he"", ""count_per_load"": 24 }
                    }
                }
            }");
            view.Refresh(ammoDoc, "tacsim.ammunition.he_105", ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastAmmunitionAnalysis);
            Assert.AreEqual(2880, view.LastAmmunitionAnalysis.TotalLoadDamage);
            Assert.AreEqual(4, view.LastAmmunitionAnalysis.Benchmarks[3].RoundsToBreach);

            var coreDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.cores"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.core.command"": {
                        ""kind"": ""core"",
                        ""def"": { ""label"": ""command core"", ""class"": ""III"", ""governed"": false }
                    }
                }
            }");
            view.Refresh(coreDoc, "tacsim.core.command", ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastComputeCoreAnalysis);
            Assert.AreEqual(4500, view.LastComputeCoreAnalysis.OpsPerThink);
            Assert.IsFalse(view.LastComputeCoreAnalysis.Governed);

            var plantDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.plants"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.plant.hauler_mk1"": {
                        ""kind"": ""plant"",
                        ""def"": { ""label"": ""hauler power plant"", ""mass_kg"": 30000, ""states"": [""off"", ""starting"", ""online""] }
                    }
                }
            }");
            view.Refresh(plantDoc, "tacsim.plant.hauler_mk1", ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastPowerPlantAnalysis);
            Assert.AreEqual(30.0, view.LastPowerPlantAnalysis.MassTons, 0.01);
            Assert.AreEqual("Orbital Hauler", view.LastPowerPlantAnalysis.SizeTier);

            Object.DestroyImmediate(host);
        }

        [Test]
        public void NormalizeResolutionCurveAndPowerPlant_HealsInvertedBoundsAndLifecycleStates()
        {
            JsonNode committed = null;
            var host = new GameObject("HostBPNormalize");
            var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);

            var brokenRes = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.resolution"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.resolution.stock"": {
                        ""kind"": ""resolution"",
                        ""def"": {
                            ""label"": ""Broken Curve"",
                            ""hit_curve"": [[2000, 700], [500, 400], [500, 100]],
                            ""p_min"": 800,
                            ""p_max"": 200,
                            ""error_terms"": { ""shooter_speed"": -10 }
                        }
                    }
                }
            }");
            view.Refresh(brokenRes, "tacsim.resolution.stock", ContentStudioCatalog.Empty());
            Assert.GreaterOrEqual(view.LastResolutionAnalysis.Warnings.Count, 2);
            int resFixes = view.TriggerNormalizeResolutionCurve();
            Assert.GreaterOrEqual(resFixes, 3);
            view.Refresh(committed, "tacsim.resolution.stock", ContentStudioCatalog.Empty());
            Assert.AreEqual(0, view.LastResolutionAnalysis.Warnings.Count);
            var refs = TacSimBallisticsPowerModel.EvaluateReferenceEngagements(view.LastResolutionAnalysis);
            Assert.AreEqual(6, refs.Count);

            var brokenPlant = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.plants"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.plant.broken"": {
                        ""kind"": ""plant"",
                        ""def"": { ""label"": ""Broken Plant"", ""mass_kg"": 0, ""states"": [""online"", ""online""] }
                    }
                }
            }");
            committed = null;
            view.Refresh(brokenPlant, "tacsim.plant.broken", ContentStudioCatalog.Empty());
            Assert.GreaterOrEqual(view.LastPowerPlantAnalysis.Warnings.Count, 4); // mass_kg, duplicate state, off, starting
            int plantFixes = view.TriggerNormalizePowerPlant();
            Assert.GreaterOrEqual(plantFixes, 3);
            view.Refresh(committed, "tacsim.plant.broken", ContentStudioCatalog.Empty());
            Assert.AreEqual(0, view.LastPowerPlantAnalysis.Warnings.Count);
            Assert.GreaterOrEqual(view.LastPowerPlantAnalysis.MassKg, 50.0);

            // Resolution analyzer parses error_terms and warns on negative error_terms & out-of-bounds p_min/p_max
            var badEt = JsonNode.Parse(@"{ ""label"": ""Bad ET"", ""p_min"": -5, ""p_max"": 1200, ""hit_curve"": [[0, 0], [1000, 500]], ""error_terms"": { ""shooter_speed"": -20 } }");
            var etAnalysis = TacSimBallisticsPowerModel.AnalyzeResolution(badEt);
            Assert.AreEqual(-20, etAnalysis.ErrorShooterSpeed);
            Assert.IsTrue(etAnalysis.Warnings.Exists(w => w.Contains("p_min")));
            Assert.IsTrue(etAnalysis.Warnings.Exists(w => w.Contains("p_max")));
            Assert.IsTrue(etAnalysis.Warnings.Exists(w => w.Contains("shooter_speed")));

            Object.DestroyImmediate(host);
        }

        [Test]
        public void AnalyzePackReadinessAndHealPack_SynthesizesMissingCoreClassesAndPlantTiers()
        {
            JsonNode committed = null;
            var host = new GameObject("HostBPReadiness");
            try
            {
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);
                var partialCores = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.cores"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.core.doctrine"": {
                            ""kind"": ""core"",
                            ""def"": { ""label"": ""doctrine core"", ""class"": ""I"", ""governed"": true }
                        }
                    }
                }");
                view.Refresh(partialCores, "tacsim.core.doctrine", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastBallisticsPowerReadiness);
                Assert.Less(view.LastBallisticsPowerReadiness.ReadinessScore, 100);
                Assert.AreEqual(2, view.LastBallisticsPowerReadiness.MissingCoreClasses.Count);

                var healRes = view.TriggerHealBallisticsPowerPack();
                Assert.IsNotNull(healRes);
                Assert.IsTrue(healRes.Changed);
                Assert.AreEqual(3, healRes.SynthesizedCores);
                Assert.AreEqual(100, healRes.AfterReadiness.ReadinessScore);
                Assert.AreEqual("A", healRes.AfterReadiness.Grade);
                Assert.IsTrue(healRes.AfterReadiness.ReadyForRelease);
                Assert.IsNotNull(committed);

                view.Refresh(committed, "tacsim.core.doctrine", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastBallisticsPowerReadiness.ReadinessScore);
                Assert.IsFalse(TacSimBallisticsPowerModel.HealPack(committed).Changed);
                Assert.IsNotNull(view.LastCatalogBallisticsPowerSuite);
                Assert.AreEqual(1, view.LastCatalogBallisticsPowerSuite.TotalSupportPacks);
                Assert.AreEqual(1, view.LastCatalogBallisticsPowerSuite.ReadyPackCount);
                Assert.AreEqual(4, view.LastCatalogBallisticsPowerSuite.CoreCount);
                Assert.AreEqual(3, view.LastCatalogBallisticsPowerSuite.CoveredCoreClasses.Count);
                Assert.IsTrue(view.LastCatalogBallisticsPowerSuite.HasGovernedCore);
                Assert.IsTrue(view.LastCatalogBallisticsPowerSuite.HasUngovernedCore);
                Assert.AreEqual("A", view.LastCatalogBallisticsPowerSuite.Grade);

                // Empty pack synthesizes stock direct-fire resolution cleanly
                var emptyDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.empty"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {}
                }");
                Assert.IsFalse(TacSimBallisticsPowerModel.IsBallisticsPowerPackDoc(emptyDoc));
                var emptyHeal = TacSimBallisticsPowerModel.HealPack(emptyDoc);
                Assert.IsTrue(emptyHeal.Changed);
                Assert.IsTrue(TacSimBallisticsPowerModel.IsBallisticsPowerPackDoc(emptyHeal.Doc));
                Assert.AreEqual(100, emptyHeal.AfterReadiness.ReadinessScore);
                Assert.IsFalse(TacSimBallisticsPowerModel.HealPack(emptyHeal.Doc).Changed);

                // Empty multi-pack suite guard
                var emptySuite = TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(
                    new System.Collections.Generic.List<TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput>());
                Assert.AreEqual(0, emptySuite.TotalSupportPacks);
                Assert.AreEqual(0, emptySuite.SuiteScore);
                Assert.AreEqual("F", emptySuite.Grade);
                Assert.AreEqual(1, emptySuite.Findings.Count);
                Assert.AreEqual("EMPTY_SUPPORT_SUITE", emptySuite.Findings[0].Code);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
