using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStationProseAndRegionTests
    {
        [Test]
        public void StationProseLinterAndLayoutView_DetectBannedThemeTerms()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.test"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""struct.main"": { ""kind"": ""structure"", ""def"": { ""name"": ""Test Freeport"", ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0 }] } },
                    ""room.bad"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Docking Bay"",
                            ""kind"": ""indoor"",
                            ""short_desc"": ""Gravity plating hums."",
                            ""desc"": ""You see an alien freighter arriving from hyperspace."",
                            ""surface"": { ""floor"": [""struct.main"", 0] },
                            ""footprint"": [[0,0],[20,0],[20,15],[0,15]]
                        }
                    }
                }
            }");

            var host = new GameObject("HostProse");
            var view = new TacSimStationLayoutView(host.transform, null, (_, __) => { }, _ => { });
            view.Refresh(doc, ContentStudioCatalog.Empty());

            Assert.IsNotNull(view.LastProseLintReport);
            Assert.AreEqual(1, view.LastProseLintReport.RoomsChecked);
            Assert.Less(view.LastProseLintReport.ProseScore, 70);
            Assert.GreaterOrEqual(view.LastProseLintReport.Findings.Count, 3);
            Assert.AreEqual(0, TacSimStationProseLinterModel.FindBannedTermsInText("Hull beams warped under thrust.").Count);
            Object.DestroyImmediate(host);
        }

        [Test]
        public void RegionBiomeModel_ParsesExtentReliefAndThemeBannedRules()
        {
            var def = JsonNode.Parse(@"{
                ""name"": ""Ceres"",
                ""kind"": ""surface"",
                ""body"": ""ceres"",
                ""extent"": [[0, 0], [400, 400]],
                ""datum_m"": 0,
                ""ground_resolution_cm"": 1000,
                ""background"": { ""surface"": ""regolith"", ""relief_cm"": 25, ""relief_period_cm"": 1000, ""seed"": 2350 },
                ""theme"": { ""name"": ""TacSim 2350"", ""banned"": [""warp"", ""FTL""], ""pov_rules"": ""Present tense"" }
            }");
            var summary = TacSimStationProseLinterModel.AnalyzeRegionBiome(def);
            Assert.AreEqual(400.0, summary.WidthM, 0.01);
            Assert.AreEqual("regolith", summary.Surface);
            Assert.AreEqual(25, summary.ReliefCm);
            Assert.Contains("warp", summary.BannedTerms);
            Assert.Contains("FTL", summary.BannedTerms);
        }

        [Test]
        public void RegionBiomeAuditAndCorridorView_DetectAndNormalizeInvalidBiomeBounds()
        {
            var brokenDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.broken_ridge"", ""kind"": ""region"", ""version"": 1 },
                ""entries"": {
                    ""region.broken_ridge"": {
                        ""kind"": ""region"",
                        ""def"": {
                            ""name"": ""Broken Ridge"",
                            ""kind"": ""surface"",
                            ""body"": ""ceres"",
                            ""extent"": [[400, 400], [0, 0]],
                            ""datum_m"": 0,
                            ""ground_resolution_cm"": 0,
                            ""background"": { ""surface"": ""lava"", ""relief_cm"": 900, ""relief_period_cm"": 50, ""seed"": 7 },
                            ""theme"": { ""name"": """", ""banned"": [""warp""], ""pov_rules"": """" }
                        }
                    }
                }
            }");

            JsonNode committed = null;
            var host = new GameObject("HostRegionBiome");
            var view = new TacSimCorridorView(host.transform, null, (doc, _) => committed = doc, _ => { }, () => { });
            view.Refresh(brokenDoc, string.Empty, ContentStudioCatalog.Empty());

            Assert.IsNotNull(view.LastRegionBiomeAudit);
            Assert.GreaterOrEqual(view.LastRegionBiomeAudit.ErrorCount, 2);
            Assert.Less(view.LastRegionBiomeAudit.BiomeScore, 50);

            int fixedCount = view.TriggerNormalizeRegionBiome();
            Assert.GreaterOrEqual(fixedCount, 6);
            Assert.IsNotNull(committed);

            view.Refresh(committed, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual(0, view.LastRegionBiomeAudit.ErrorCount);
            Assert.AreEqual(0, view.LastRegionBiomeAudit.WarningCount);
            Assert.AreEqual(100, view.LastRegionBiomeAudit.BiomeScore);
            Assert.AreEqual(40, view.LastRegionBiomeAudit.GridCols);
            Assert.AreEqual(40, view.LastRegionBiomeAudit.GridRows);

            Object.DestroyImmediate(host);
        }
    }
}
