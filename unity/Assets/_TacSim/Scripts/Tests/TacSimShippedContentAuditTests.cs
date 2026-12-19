// T-8: Run every Unity Content Studio auditor and simulator against the REAL shipped
// content packs under `crates/tacsim/content/**` and `crates/mush-pixel/looks/**`.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimShippedContentAuditTests
    {
        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "crates", "tacsim", "content")))
                    return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            Assert.Fail("Could not locate repository root containing crates/tacsim/content.");
            return string.Empty;
        }

        private static JsonNode ReadJson(string path) => JsonNode.Parse(File.ReadAllText(path));

        [Test]
        public void GoodsCatalog_ShippedPackHasZeroErrorsAndNoOpRepair()
        {
            string root = FindRepoRoot();
            var doc = ReadJson(Path.Combine(root, "crates", "tacsim", "content", "market", "goods.json"));
            var rep = TacSimGoodsAuditModel.Audit(doc);
            Assert.Greater(rep.TotalGoods, 20);
            Assert.AreEqual(0, rep.ErrorCount, "Shipped goods.json must produce 0 errors.");
            TacSimGoodsAuditModel.RepairInvalidMeasures(doc, out int fixedCount);
            Assert.AreEqual(0, fixedCount, "RepairInvalidMeasures must be a no-op on shipped goods.json.");
        }

        [Test]
        public void AtlasNeighborhoodsAndRegions_ShippedPacksHaveZeroErrors()
        {
            string atlasDir = Path.Combine(FindRepoRoot(), "crates", "tacsim", "content", "atlas");
            string[] neighborhoods = Directory.GetFiles(atlasDir, "neighborhood.*.json");
            Assert.GreaterOrEqual(neighborhoods.Length, 10);
            for (int i = 0; i < neighborhoods.Length; i++)
            {
                string file = neighborhoods[i];
                var doc = ReadJson(file);
                var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
                Assert.IsNotNull(bp, Path.GetFileName(file));
                var layoutIssues = TacSimStationLayoutModel.Validate(bp);
                Assert.IsFalse(layoutIssues.Exists(x => x.IsError),
                    $"Layout error on {Path.GetFileName(file)}");

                List<string> packBanned = null;
                if (doc["entries"].IsObject)
                {
                    foreach (var kv in doc["entries"].AsObject())
                    {
                        if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "neighborhood" &&
                            kv.Value["def"].IsObject && kv.Value["def"]["theme"].IsObject &&
                            kv.Value["def"]["theme"]["banned"].IsArray)
                        {
                            packBanned = new List<string>();
                            ContentStudioCatalog.ReadStringList(kv.Value["def"]["theme"]["banned"], packBanned);
                            break;
                        }
                    }
                }
                var prose = TacSimStationProseLinterModel.LintStationProse(bp, packBanned);
                Assert.IsFalse(prose.Findings.Exists(f => f.IsError),
                    $"Prose error on {Path.GetFileName(file)}");
            }

            string[] regions = Directory.GetFiles(atlasDir, "region.*.json");
            Assert.GreaterOrEqual(regions.Length, 10);
            for (int i = 0; i < regions.Length; i++)
            {
                string file = regions[i];
                var doc = ReadJson(file);
                JsonNode regDef = null;
                if (doc["entries"].IsObject)
                {
                    foreach (var kv in doc["entries"].AsObject())
                    {
                        if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "region")
                        {
                            regDef = kv.Value["def"];
                            break;
                        }
                    }
                }
                Assert.IsNotNull(regDef, Path.GetFileName(file));
                var rep = TacSimStationProseLinterModel.AuditRegionBiome(regDef);
                Assert.AreEqual(0, rep.ErrorCount, $"Region error on {Path.GetFileName(file)}");
            }
        }

        [Test]
        public void UnitsAndInteriors_AllShippedUnitsHaveZeroErrors()
        {
            string unitsDir = Path.Combine(FindRepoRoot(), "crates", "tacsim", "content", "units");
            string[] unitFiles = Directory.GetFiles(unitsDir, "*.json");
            Assert.GreaterOrEqual(unitFiles.Length, 15);
            for (int i = 0; i < unitFiles.Length; i++)
            {
                string file = unitFiles[i];
                var doc = ReadJson(file);
                var model = TacSimUnitDesignerModel.Parse(doc);
                Assert.IsNotNull(model, Path.GetFileName(file));
                var issues = TacSimUnitDesignerModel.Validate(model);
                Assert.IsFalse(issues.Exists(x => x.IsError),
                    $"Unit validation error on {Path.GetFileName(file)}");

                var vuln = TacSimUnitVulnerabilityModel.Analyze(doc);
                Assert.IsNotNull(vuln, Path.GetFileName(file));
                Assert.IsFalse(vuln.Diagnostics.Exists(d => d.IsError),
                    $"Vulnerability error on {Path.GetFileName(file)}");

                var interior = TacSimShipInteriorAuditModel.Analyze(doc);
                Assert.AreEqual(0, interior.ErrorCount, $"Ship interior error on {Path.GetFileName(file)}");
            }
        }

        [Test]
        public void SpaceMountsSensorsRelayProvingMindsLaneOuterBodiesCastAndLooks_AllClean()
        {
            string root = FindRepoRoot();
            string contentDir = Path.Combine(root, "crates", "tacsim", "content");

            // Space mounts
            var mountsDoc = ReadJson(Path.Combine(contentDir, "space", "mounts.json"));
            foreach (var kv in mountsDoc["entries"].AsObject())
            {
                if (kv.Value.Str("kind", string.Empty) != "space_mount") continue;
                var rep = TacSimSpaceMountBallisticsModel.Analyze(kv.Value["def"]);
                Assert.AreEqual(0, rep.ErrorCount, $"Space mount error on {kv.Key}");
            }

            // Sensors + exact 2-pod pin
            foreach (string file in Directory.GetFiles(Path.Combine(contentDir, "sensors"), "*.json"))
            {
                var doc = ReadJson(file);
                foreach (var kv in doc["entries"].AsObject())
                {
                    if (kv.Value.Str("kind", string.Empty) != "sensor") continue;
                    var rep = TacSimSensorEwMatrixModel.Analyze(kv.Value["def"]);
                    Assert.AreEqual(0, rep.ErrorCount, $"Sensor error on {kv.Key}");
                    if (kv.Key == "tacsim.sensor.ecm_mk1" || kv.Key == "tacsim.sensor.eccm_mk1" || kv.Key == "tacsim.sensor.visual_mk1")
                    {
                        Assert.AreEqual(52, rep.BurnThroughTwoPodsRangeM, kv.Key);
                        var jam2 = rep.Scenarios.Find(s => s.Id == "jam2_filter" || s.Id == "jam2_rec");
                        Assert.IsFalse(jam2.LightWoodsPierced, kv.Key);
                    }
                }
            }

            // Relay service & proving conduct/scenarios & picket cast & arenas
            Assert.AreEqual(0, TacSimRelayConductModel.AuditRelayServiceSla(ReadJson(Path.Combine(contentDir, "relays", "service-v1.json"))).ErrorCount);
            Assert.AreEqual(0, TacSimRelayConductModel.AuditProvingConduct(ReadJson(Path.Combine(contentDir, "proving", "conduct.json"))).ErrorCount);
            Assert.AreEqual(0, TacSimEncounterStudioModel.AuditProvingScenarios(ReadJson(Path.Combine(contentDir, "proving", "scenarios.json"))).ErrorCount);
            Assert.AreEqual(0, TacSimEncounterStudioModel.AuditPicketCast(ReadJson(Path.Combine(contentDir, "space", "picket_cast.json"))).ErrorCount);
            foreach (string file in Directory.GetFiles(Path.Combine(contentDir, "arenas"), "*.json"))
            {
                var rep = TacSimArenaStudioModel.Analyze(ReadJson(file));
                Assert.IsNotNull(rep, Path.GetFileName(file));
                Assert.Greater(rep.Cols, 0, Path.GetFileName(file));
                Assert.Greater(rep.Rows, 0, Path.GetFileName(file));
            }

            // Minds (.rhai + envelopes + doctrine triads)
            foreach (string file in Directory.GetFiles(Path.Combine(contentDir, "minds"), "*.rhai", SearchOption.AllDirectories))
            {
                var res = TacSimMindScriptModel.Analyze(File.ReadAllText(file));
                Assert.IsTrue(res.HasThinkFn, Path.GetFileName(file));
                Assert.AreEqual(0, res.ForbiddenSymbols.Count, Path.GetFileName(file));
                Assert.AreEqual(0, res.UnknownCalls.Count, $"Unknown calls in {Path.GetFileName(file)}: {string.Join(", ", res.UnknownCalls)}");
            }
            foreach (string envFile in Directory.GetFiles(Path.Combine(contentDir, "minds"), "*.envelope.json", SearchOption.AllDirectories))
            {
                string envRaw = File.ReadAllText(envFile);
                var envDoc = JsonNode.Parse(envRaw);
                Assert.AreEqual(0, TacSimMindEnvelopeModel.AnalyzeEnvelope(envDoc).ErrorCount, Path.GetFileName(envFile));
                string basePath = envFile.Substring(0, envFile.Length - ".envelope.json".Length);
                var triad = TacSimMindEnvelopeModel.AuditDoctrineTriad(
                    File.ReadAllText(basePath + ".rhai"),
                    envDoc,
                    ReadJson(basePath + ".manifest.json"),
                    envRaw);
                Assert.AreEqual(0, triad.ErrorCount, $"Triad error on {Path.GetFileName(basePath)}");
            }

            // Lane corridor network + outer bodies
            var laneDoc = ReadJson(Path.Combine(contentDir, "lane", "ceres_phobos.json"));
            var net = TacSimCorridorNetworkAuditModel.Audit(laneDoc);
            Assert.AreEqual(0, net.ErrorCount);
            Assert.AreEqual(0, net.AsymmetricPairs.Count);

            var outerDoc = ReadJson(Path.Combine(contentDir, "sky", "outer_bodies.json"));
            Assert.AreEqual(0, TacSimOuterBodiesModel.AuditOuterBodies(outerDoc).ErrorCount);
            var outerRep = TacSimOuterBodiesModel.Analyze(outerDoc);
            var byId = TacSimOuterBodiesModel.IndexBodiesById(outerRep.Bodies);
            var europa = outerRep.Bodies.Find(b => b.Id == "europa");
            if (europa != null)
            {
                var pos = TacSimOuterBodiesModel.BodyPositionAuAtDay(europa, 0.0, byId);
                Assert.Greater(Math.Sqrt(pos.XAu * pos.XAu + pos.YAu * pos.YAu), 4.0);
            }

            // Cast packs & looks
            foreach (string file in Directory.GetFiles(Path.Combine(contentDir, "cast"), "*.json"))
                Assert.AreEqual(0, TacSimCastPackAuditModel.Audit(ReadJson(file), null).ErrorCount, Path.GetFileName(file));
            foreach (string file in Directory.GetFiles(Path.Combine(root, "crates", "mush-pixel", "looks"), "*.json"))
                Assert.AreEqual(0, TacSimLookSilhouetteAuditModel.Audit(ReadJson(file)).ErrorCount, Path.GetFileName(file));
        }
    }
}
