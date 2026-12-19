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
    }
}
