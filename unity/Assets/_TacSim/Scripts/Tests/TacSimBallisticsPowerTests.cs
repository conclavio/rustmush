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
    }
}
