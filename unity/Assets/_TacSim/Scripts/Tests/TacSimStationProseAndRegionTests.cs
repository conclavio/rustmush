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
            // The server's Check only warns of a banned term (`policy.banned_word`).
            Assert.AreEqual(100 - 4 * 6, view.LastProseLintReport.ProseScore);
            Assert.IsFalse(view.LastProseLintReport.Findings.Exists(f => f.IsError));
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
            Assert.IsNotNull(view.LastRegionAtlas);
            Assert.AreEqual(1, view.LastRegionAtlas.TotalPacks);
            Assert.AreEqual(1, view.LastRegionAtlas.DistinctBodies.Count);
            Assert.IsTrue(view.TelemetryText.Contains("Region Atlas advice"));

            Object.DestroyImmediate(host);

            // Canonical TerrainClass surface check: basalt/dust rejected, sand/rock accepted
            var basaltDef = JsonNode.Parse(@"{""name"":""X"",""kind"":""surface"",""body"":""ceres"",""extent"":[[0,0],[400,400]],""ground_resolution_cm"":1000,""background"":{""surface"":""basalt"",""relief_cm"":10,""relief_period_cm"":1000},""theme"":{""banned"":[""you see""],""pov_rules"":""Present tense""}}");
            Assert.IsTrue(TacSimStationProseLinterModel.AuditRegionBiome(basaltDef).Findings.Exists(f => f.Code == "UNKNOWN_SURFACE"));
            var sandDef = JsonNode.Parse(@"{""name"":""X"",""kind"":""surface"",""body"":""mars"",""extent"":[[0,0],[400,400]],""ground_resolution_cm"":1000,""background"":{""surface"":""sand"",""relief_cm"":10,""relief_period_cm"":1000},""theme"":{""banned"":[""you see""],""pov_rules"":""Present tense""}}");
            // B-381: a wall and a door are terrain classes of the atlas too.
            foreach (string surface in new[] { "sand", "wall", "door" })
            {
                sandDef["background"]["surface"] = JsonNode.FromString(surface);
                Assert.IsFalse(TacSimStationProseLinterModel.AuditRegionBiome(sandDef).Findings.Exists(f => f.Code == "UNKNOWN_SURFACE"), surface);
            }
            Assert.AreEqual(18, TacSimStationProseLinterModel.ValidRegionSurfaces.Length);

            // mush-atlas byte limit checks for short_desc (>256B) and desc (>8192B)
            var longDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.cap"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 0, ""name"": ""D0"", ""z_offset_m"": 0 }] } },
                    ""room.long"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Long Room"",
                            ""short_desc"": """ + new string('a', 260) + @""",
                            ""desc"": """ + new string('b', 8200) + @""",
                            ""surface"": { ""floor"": [""structure.hub"", 0] },
                            ""footprint"": { ""rect"": [[0,0],[20,20]] }
                        }
                    }
                }
            }");
            var longLint = TacSimStationProseLinterModel.LintStationProse(TacSimStationLayoutModel.ParseBlueprint(longDoc));
            Assert.IsTrue(longLint.Findings.Exists(f => f.IsError && f.Field == "short_desc"));
            Assert.IsTrue(longLint.Findings.Exists(f => f.IsError && f.Field == "desc"));

            // Non-aligned grid extent is snapped up cleanly to multiples of ground_resolution_cm
            var unaligned = JsonNode.Parse(@"{""name"":""U"",""kind"":""surface"",""body"":""ceres"",""extent"":[[0,0],[123,255]],""ground_resolution_cm"":1000,""background"":{""surface"":""regolith"",""relief_cm"":20,""relief_period_cm"":1000},""theme"":{""name"":""TacSim 2350"",""banned"":[""you see""],""pov_rules"":""Present tense.""}}");
            Assert.IsTrue(TacSimStationProseLinterModel.AuditRegionBiome(unaligned).Findings.Exists(f => f.Code == "NON_ALIGNED_GRID"));
            var normUnaligned = TacSimStationProseLinterModel.NormalizeRegionBiomeBounds(unaligned, out int alignFixes);
            Assert.AreEqual(1, alignFixes);
            Assert.AreEqual(0, TacSimStationProseLinterModel.AuditRegionBiome(normUnaligned).Findings.Count);
        }
    }
}
