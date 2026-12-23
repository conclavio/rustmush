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
        public void ARepairButton_ListsItsChangesFirstAndSaysWhyItHasNone()
        {
            var shipped = TacSimContentWizardGoldenTests.Read("content", "resolution.json");
            const string id = "tacsim.resolution.stock";
            JsonNode committed = null;
            var host = new GameObject("HostRepairStep");
            try
            {
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);
                view.SetVisible(true);
                var high = shipped.Clone();
                high["entries"][id]["def"]["p_max"] = JsonNode.FromLong(1200);
                view.Refresh(high, id, ContentStudioCatalog.Empty());
                view.TriggerAction(1);
                Assert.IsNull(committed);
                Assert.That(TacSimEncounterStudioTests.Shown(host), Does.Contain("p_max").And.Contain("Press again to apply."));
                // A redraw takes the list away, so the next press lists again.
                view.Refresh(high, id, ContentStudioCatalog.Empty());
                view.TriggerAction(1);
                Assert.IsNull(committed);
                view.TriggerAction(1);
                Assert.AreEqual(1000, committed["entries"][id]["def"].Int("p_max", -1));

                // Only the order of the curve is wrong.
                committed = null;
                var odd = shipped.Clone();
                odd["entries"][id]["def"]["hit_curve"] = JsonNode.Parse("[[0,0],[250,500],[500,150],[1000,350]]");
                view.Refresh(odd, id, ContentStudioCatalog.Empty());
                view.TriggerAction(1);
                view.TriggerAction(1);
                Assert.IsNull(committed);
                Assert.That(TacSimEncounterStudioTests.Shown(host),
                    Does.Contain("probability drops at knot #2").And.Contain("Nothing says which point of the curve is wrong")
                        .And.Contain("This repair changes nothing."));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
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
            Assert.AreEqual(5, resFixes); // p_max and the four weights, three of them missing.
            view.Refresh(committed, "tacsim.resolution.stock", ContentStudioCatalog.Empty());
            // The curve is out of order, so that mend is the author's.
            Assert.AreEqual(1, view.LastResolutionAnalysis.Warnings.Count);
            StringAssert.Contains("hit_curve", view.LastResolutionAnalysis.Warnings[0]);
            var refs = TacSimBallisticsPowerModel.EvaluateReferenceEngagements(view.LastResolutionAnalysis);
            Assert.AreEqual(6, refs.Count);

            // B-389: the band's cone and the stock gunnery term of 1 mrad, on the packs' own silhouettes.
            var stock = TacSimBallisticsPowerModel.AnalyzeResolution(
                TacSimStationTestGround.Shipped("resolution.json")["entries"]["tacsim.resolution.stock"]["def"]);
            var stockRefs = TacSimBallisticsPowerModel.EvaluateReferenceEngagements(stock);
            Assert.AreEqual(4.0, stockRefs[1].ErrorConeMrad, 1e-9);
            Assert.AreEqual(30.0, stockRefs[1].HitChancePct, 1e-9);
            Assert.AreEqual(5.0, stockRefs[2].HitChancePct, 1e-9);
            string[] packs = { "line_tank", "line_tank", "line_tank", "scout_mk1", "biped_mk1", "drone_mk1" };
            for (int i = 0; i < packs.Length; i++)
            {
                foreach (var unit in TacSimStationTestGround.Shipped($"units/{packs[i]}.json")["entries"].AsObject().Values)
                {
                    foreach (var s in unit["def"]["silhouettes"].AsArray())
                        if (s.Str("band", "") == "front") Assert.AreEqual(s.Double("width_cm", 0), stockRefs[i].TargetWidthCm, packs[i]);
                }
            }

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
            Assert.AreEqual(2, plantFixes); // The mass and the repeated state.
            view.Refresh(committed, "tacsim.plant.broken", ContentStudioCatalog.Empty());
            // The loader asks for no particular state, so the two missing ones stay advice.
            CollectionAssert.AreEqual(new[] { "online" }, view.LastPowerPlantAnalysis.States);
            Assert.AreEqual(2, view.LastPowerPlantAnalysis.Warnings.Count);
            Assert.GreaterOrEqual(view.LastPowerPlantAnalysis.MassKg, 1.0);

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
        public void AnalyzePackReadinessAndHealPack_AddNoStockEntryToASmallPack()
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
                Assert.AreEqual(100, view.LastBallisticsPowerReadiness.ReadinessScore);
                Assert.IsTrue(view.LastBallisticsPowerReadiness.ReadyForRelease);
                Assert.AreEqual(2, view.LastBallisticsPowerReadiness.MissingCoreClasses.Count);

                Assert.IsFalse(view.TriggerHealBallisticsPowerPack().Changed);
                Assert.IsNull(committed);

                Assert.IsNotNull(view.LastCatalogBallisticsPowerSuite);
                Assert.AreEqual(1, view.LastCatalogBallisticsPowerSuite.TotalSupportPacks);
                Assert.AreEqual(1, view.LastCatalogBallisticsPowerSuite.ReadyPackCount);
                Assert.AreEqual(1, view.LastCatalogBallisticsPowerSuite.CoreCount);
                Assert.AreEqual(1, view.LastCatalogBallisticsPowerSuite.CoveredCoreClasses.Count);
                Assert.IsTrue(view.LastCatalogBallisticsPowerSuite.HasGovernedCore);
                Assert.IsFalse(view.LastCatalogBallisticsPowerSuite.HasUngovernedCore);

                // An empty pack stays empty: the stock resolution belongs to the shipped pack.
                var emptyDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.empty"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {}
                }");
                Assert.IsFalse(TacSimBallisticsPowerModel.IsBallisticsPowerPackDoc(emptyDoc));
                var emptyHeal = TacSimBallisticsPowerModel.HealPack(emptyDoc);
                Assert.IsFalse(emptyHeal.Changed);
                Assert.AreEqual(emptyDoc.ToJson(), emptyHeal.Doc.ToJson());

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
