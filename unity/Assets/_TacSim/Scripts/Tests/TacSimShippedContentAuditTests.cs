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

        [Test]
        public void IndustryWorkshopCabHardwareAndRelayPacks_AllShippedPacksZeroErrors()
        {
            string root = FindRepoRoot();
            string contentDir = Path.Combine(root, "crates", "tacsim", "content");

            // Load shipped goods catalog
            var goodsDoc = ReadJson(Path.Combine(contentDir, "market", "goods.json"));
            var goods = new List<StudioGoodEntry>();
            var rawGoods = goodsDoc["goods"].AsArray();
            for (int i = 0; i < rawGoods.Count; i++)
            {
                var g = rawGoods[i];
                goods.Add(new StudioGoodEntry
                {
                    Id = g.Str("id", string.Empty),
                    Label = g.Str("label", string.Empty),
                    GoodClass = g.Str("class", string.Empty),
                    Stowage = g.Str("stowage", "stow.bulk"),
                    ReferenceMajor = g.Double("reference_major", 0.0),
                });
            }

            // Industry recipes, hulls, and relay manufacture
            string[] recipePacks =
            {
                Path.Combine(contentDir, "industry", "recipes-v2.json"),
                Path.Combine(contentDir, "industry", "hulls-v2.json"),
                Path.Combine(contentDir, "relays", "manufacture-v1.json"),
            };
            for (int i = 0; i < recipePacks.Length; i++)
            {
                var doc = ReadJson(recipePacks[i]);
                var audit = TacSimIndustryAuditModel.Audit(doc, goods);
                Assert.Greater(audit.RecipeCount, 0, Path.GetFileName(recipePacks[i]));
                Assert.AreEqual(0, audit.ErrorCount, Path.GetFileName(recipePacks[i]));

                var dag = TacSimSupplyChainModel.Build(doc, goods);
                Assert.AreEqual(audit.RecipeCount, dag.Recipes.Count, Path.GetFileName(recipePacks[i]));
                if (recipePacks[i].EndsWith("hulls-v2.json", StringComparison.Ordinal))
                {
                    Assert.AreEqual(0, dag.UnderwaterRecipeIds.Count);
                    Assert.AreEqual(0, audit.UnderwaterCount);
                }
            }

            // Workshop tariff
            var tariffDoc = ReadJson(Path.Combine(contentDir, "market", "workshop_tariff.json"));
            var tariffAudit = TacSimWorkshopCabAuditModel.AuditWorkshopTariff(tariffDoc);
            Assert.AreEqual(0, tariffAudit.ErrorCount);
            Assert.IsFalse(tariffAudit.ExceedsBayCeiling);
            Assert.AreEqual(800.0, tariffAudit.RefitMaxCr, 0.01);
            TacSimWorkshopCabAuditModel.ClampTariffToBayCeiling(tariffDoc, out int tariffFixes);
            Assert.AreEqual(0, tariffFixes);

            // Cab templates against every real shipped unit
            var units = new List<StudioUnitCatalogEntry>();
            foreach (string file in Directory.GetFiles(Path.Combine(contentDir, "units"), "*.json"))
            {
                var doc = ReadJson(file);
                foreach (var kv in doc["entries"].AsObject())
                {
                    var def = kv.Value["def"];
                    bool isShip = def["logistics"].IsObject && def["logistics"]["drive"].IsObject;
                    units.Add(new StudioUnitCatalogEntry { UnitId = kv.Key, IsShip = isShip });
                    break;
                }
            }
            var cabDoc = ReadJson(Path.Combine(contentDir, "industry", "cab_templates.json"));
            var cabAudit = TacSimWorkshopCabAuditModel.AuditCabTemplates(cabDoc, units);
            Assert.AreEqual(2, cabAudit.TemplateCount);
            Assert.AreEqual(9, cabAudit.CoveredUnitCount);
            Assert.AreEqual(0, cabAudit.ErrorCount);
            Assert.AreEqual(0, cabAudit.UncoveredGroundUnits.Count);

            // Governed hardware catalogue + recipes
            var hwDoc = ReadJson(Path.Combine(contentDir, "hardware", "governed_hardware.json"));
            var hwRep = TacSimHardwareRelayModel.AnalyzeGovernedHardware(hwDoc["entries"]["tacsim.hardware.catalogue"]["def"], goods);
            Assert.AreEqual(3, hwRep.Tiers.Count);
            Assert.AreEqual(100000.0, hwRep.TankPriceCr, 0.01);
            Assert.AreEqual(0, hwRep.Warnings.Count);
            foreach (var kv in hwDoc["entries"].AsObject())
            {
                if (kv.Value.Str("kind", string.Empty) != "hardware_recipe") continue;
                var rRep = TacSimHardwareRelayModel.AnalyzeHardwareRecipe(kv.Value["def"]);
                Assert.AreEqual(0, rRep.Warnings.Count, kv.Key);
            }

            // Relay network topology & station room coverage against all shipped neighborhoods
            var relayPack = ReadJson(Path.Combine(contentDir, "relays", "luna_ceres.json"));
            var relayDef = relayPack["entries"]["network"]["def"];
            var netRep = TacSimHardwareRelayModel.AnalyzeRelayNetwork(relayDef);
            Assert.AreEqual(5, netRep.Nodes.Count);
            Assert.AreEqual(4, netRep.Links.Count);
            Assert.AreEqual(32.0, netRep.TotalBandwidth, 0.01);
            Assert.AreEqual("malapert", netRep.SinglePointOfFailureNode);
            Assert.AreEqual(0, netRep.Warnings.FindAll(w => !w.Contains("single point of failure")).Count);

            var stations = new List<StudioStationEntry>();
            foreach (string file in Directory.GetFiles(Path.Combine(contentDir, "atlas"), "neighborhood.*.json"))
            {
                var doc = ReadJson(file);
                var st = new StudioStationEntry
                {
                    PackId = doc["manifest"].Str("id", string.Empty),
                    Version = doc["manifest"].Int("version", 1),
                };
                foreach (var kv in doc["entries"].AsObject())
                {
                    if (kv.Value.Str("kind", string.Empty) == "room")
                        st.Rooms.Add(new StudioRoomEntry { Id = kv.Key, Name = kv.Value["def"].Str("name", kv.Key) });
                }
                stations.Add(st);
            }
            var covRep = TacSimRelayCoverageAuditModel.Audit(relayDef, stations);
            Assert.AreEqual(8, covRep.AuditedStationCount);
            Assert.AreEqual(0, covRep.ErrorCount);
            Assert.AreEqual(0, covRep.WarningCount);
            Assert.AreEqual(100, covRep.CoverageScore);
            TacSimRelayCoverageAuditModel.SyncCoverage(relayPack, stations, out int covFixes);
            Assert.AreEqual(0, covFixes);
        }

        private static List<string> UnitFiles()
        {
            var files = new List<string>(Directory.GetFiles(Path.Combine(FindRepoRoot(), "crates", "tacsim", "content", "units"), "*.json"));
            files.Sort(StringComparer.Ordinal);
            Assert.GreaterOrEqual(files.Count, 24);
            return files;
        }

        private static JsonNode Content(params string[] parts) =>
            ReadJson(Path.Combine(FindRepoRoot(), "crates", "tacsim", "content", Path.Combine(parts)));

        private static List<StudioUnitCatalogEntry> ShippedUnitRows()
        {
            var rows = new List<StudioUnitCatalogEntry>();
            foreach (string file in UnitFiles())
            {
                var doc = ReadJson(file);
                foreach (var kv in doc["entries"].AsObject())
                {
                    if (kv.Value.Str("kind", string.Empty) != "unit") continue;
                    rows.Add(TacSimUnitDesignerModel.UnitCatalogRow(
                        doc["manifest"].Str("id", string.Empty), "units/" + Path.GetFileName(file), kv.Key, kv.Value["def"]));
                }
            }
            return rows;
        }

        [Test]
        public void ShippedUnits_GetNoErrorAndNoChangeFromAnyHeal()
        {
            foreach (string file in UnitFiles())
            {
                string name = Path.GetFileName(file);
                var doc = ReadJson(file);
                Assert.IsFalse(TacSimUnitHardpointAuditModel.AnalyzeLoadoutReadiness(doc).NeedsHealing, name);
                Assert.AreSame(doc, TacSimUnitHardpointAuditModel.HealLoadout(doc, out _), name);
                Assert.AreSame(doc, TacSimUnitHardpointAuditModel.AutoTuneThermalSink(doc, out _, out _), name);
                Assert.IsFalse(TacSimUnitVulnerabilityModel.AnalyzeSurvivabilityProfile(doc).NeedsHealing, name);
                Assert.AreSame(doc, TacSimUnitVulnerabilityModel.HealVulnerabilityIntegrity(doc, out _), name);
                TacSimShipInteriorAuditModel.HealInteriorFull(doc, out var interior);
                Assert.IsFalse(interior.Healed, name);
                Assert.AreSame(doc, TacSimShipLogisticsRailAuditModel.HealFlightLogistics(doc).Doc, name);
                Assert.AreEqual(0, TacSimShipLogisticsRailAuditModel.AnalyzeFlightReadiness(doc).TotalErrors, name);

                var gate = TacSimUnitReleaseGateModel.AnalyzeReleaseGate(doc, "inner_corridor");
                Assert.AreEqual(0, gate.ErrorCount, name);
                Assert.IsTrue(gate.ReadyForRelease, name);
                Assert.AreEqual(0, gate.AutoFixableCount, name);
                var healed = TacSimUnitReleaseGateModel.HealUnitFull(doc, "inner_corridor");
                Assert.IsFalse(healed.Healed, name);
                Assert.AreEqual(doc.ToJson(), healed.Doc.ToJson(), name);
            }
        }

        [Test]
        public void UnitGate_IsNotReadyWhileTheLoaderWouldRefuseAnEmptyFacetOrSection()
        {
            foreach (bool facet in new[] { true, false })
            {
                var doc = Content("units", "line_tank.json");
                JsonNode sections = null;
                foreach (var kv in doc["entries"].AsObject()) sections = kv.Value["def"]["sections"];
                if (facet)
                {
                    int i = 0;
                    while (sections[i]["facets"].Count == 0) i++;
                    sections[i]["facets"][0]["armor"] = JsonNode.FromLong(0);
                }
                else sections[0]["internals"] = JsonNode.FromLong(0);
                var gate = TacSimUnitReleaseGateModel.AnalyzeReleaseGate(doc);
                Assert.IsFalse(gate.ReadyForRelease);
                Assert.AreEqual("SCHEMA_ERROR", gate.Findings[0].Code);
                Assert.IsFalse(TacSimUnitReleaseGateModel.HealUnitFull(doc).Healed);
            }
        }

        [Test]
        public void ShippedDray_CountsProvisionsTheSameWayInBothTabs_AndItsBerthSlotKeepsStep()
        {
            var dray = Content("units", "dray.json");
            Assert.AreEqual(60.0, TacSimShipLogisticsRailAuditModel.Analyze(dray).ProvisionsCrewDays ?? 0.0, 0.01);
            Assert.AreEqual(60.0, TacSimShipInteriorAuditModel.Analyze(dray).CrewEnduranceDays ?? 0.0, 0.01);

            foreach (var (asked, got) in new[] { (4, 4), (0, 1), (40, TacSimUnitDesignerModel.MaxBerths) })
            {
                var doc = Content("units", "dray.json");
                foreach (var kv in doc["entries"].AsObject())
                {
                    TacSimUnitDesignerModel.SetUnitBerths(kv.Value["def"], asked);
                    Assert.AreEqual(got, kv.Value["def"]["logistics"].Int("berths", 0));
                    Assert.AreEqual(got, kv.Value["def"]["interior"]["berths_slot"].Int("maximum_items", 0));
                }
            }
        }

        [Test]
        public void ShippedFleet_HasNoAnomaly_AndItsHullRecipesNeedNoMending()
        {
            var rows = ShippedUnitRows();
            var report = TacSimFleetBalanceModel.BuildReport(rows, null);
            Assert.AreEqual(rows.Count, report.Rows.Count);
            // What is left compares a unit with the median of its class.
            foreach (var r in report.Rows)
                Assert.IsFalse(r.Anomalies.Exists(note => !note.Contains("class median")), r.UnitId + ": " + string.Join("; ", r.Anomalies));
            Assert.AreEqual(0, TacSimFleetBalanceModel.AuditRosterCoverage(report).ErrorCount);
            Assert.AreEqual("tacsim.unit.biped_mk1, tacsim.unit.biped_mk2",
                string.Join(", ", rows.FindAll(r => r.UnitClass == "walker").ConvertAll(r => r.UnitId)));

            var hulls = Content("industry", "hulls-v2.json");
            var ready = TacSimHullLayupAuditModel.AnalyzeReadiness(hulls, rows);
            Assert.AreEqual(0, ready.Audit.Findings.Count);
            Assert.AreEqual(17, ready.Audit.HullCount);
            Assert.AreEqual(11, ready.Audit.HeavyHullCount);
            Assert.AreEqual(0, ready.AutoFixableCount);
            Assert.AreSame(hulls, TacSimHullLayupAuditModel.HealFleetPack(hulls, rows).Doc);
        }

        [Test]
        public void LoadoutPresets_GoOnlyOnShippedUnitsThatTakeGroundGuns_WithOneSight()
        {
            foreach (string file in UnitFiles())
            {
                string name = Path.GetFileName(file);
                var doc = ReadJson(file);
                bool takes = TacSimUnitDesignerModel.TakesGroundLoadout(TacSimUnitDesignerModel.Parse(doc));
                foreach (var preset in TacSimUnitDesignerModel.UnitLoadoutPresets)
                {
                    var next = TacSimUnitDesignerModel.ApplyUnitLoadoutPreset(doc, preset.Id);
                    if (!takes)
                    {
                        Assert.AreSame(doc, next, name);
                        continue;
                    }
                    var model = TacSimUnitDesignerModel.Parse(next);
                    Assert.IsFalse(TacSimUnitDesignerModel.Validate(model).Exists(i => i.IsError), name + " " + preset.Id);
                    Assert.LessOrEqual(model.Components.FindAll(c =>
                        c.RefId == "tacsim.sensor.visual_mk1" || c.RefId == "tacsim.sensor.thermal_mk1").Count, 1, name + " " + preset.Id);
                }
            }
        }

        [Test]
        public void ThermalSight_CarriesTheThermalChannelOfTheShippedUnits()
        {
            JsonNode ThermalOf(JsonNode doc)
            {
                foreach (var kv in doc["entries"].AsObject())
                {
                    var comps = kv.Value["def"]["components"];
                    for (int i = 0; i < comps.Count; i++)
                        if (comps[i]["role"].Str("sensor", string.Empty) == "tacsim.sensor.thermal_mk1") return comps[i]["role"]["thermal"];
                }
                return JsonNode.Null;
            }
            var shipped = ThermalOf(Content("units", "line_tank_thermal.json"));
            Assert.IsTrue(shipped.IsObject);
            var mounted = TacSimUnitDesignerModel.AddComponent(
                Content("units", "line_tank.json"), "ir", "turret", "sensor", "tacsim.sensor.thermal_mk1");
            Assert.AreEqual(shipped.ToJson(), ThermalOf(mounted).ToJson());
        }

        private static GunCatalog ShippedGuns(bool unread)
        {
            var guns = TacSimGunCatalogModel.Lay(new JsonNode[0], TacSimGunCatalogModel.Shipped);
            guns.Unread = unread;
            return guns;
        }

        [Test]
        public void AmmunitionSuite_FindsAStagedGunsAmmunitionInTheShippedPacks()
        {
            TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput Pack(JsonNode doc) =>
                new TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput { PackId = doc["manifest"].Str("id", string.Empty), Doc = doc };
            var report = TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(
                new[] { Pack(Content("ammunition", "he_105.json")), Pack(Content("weapons", "laser_mk1.json")) });
            Assert.AreEqual(0, report.ErrorCount);
            Assert.AreEqual(1, report.LinkedWeaponAmmoCount);
            Assert.AreEqual(0, report.UnusedAmmoIds.Count);

            // With no ammunition pack staged, the gun is still checked.
            var cores = Pack(Content("cores", "cores.json"));
            var gun = Content("weapons", "laser_mk1.json");
            Assert.AreEqual(1, TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(new[] { cores, Pack(gun) }).LinkedWeaponAmmoCount);

            // An unknown name is wrong only when every pack was read.
            foreach (var kv in gun["entries"].AsObject()) kv.Value["def"]["ammunition"] = JsonNode.FromString("tacsim.ammunition.nowhere");
            string Errors(bool unread) => string.Join(",", TacSimBallisticsPowerModel
                .AuditCatalogBallisticsPowerSuite(new[] { cores, Pack(gun) }, ShippedGuns(unread))
                .Findings.FindAll(f => f.Severity == "error").ConvertAll(f => f.Code));
            Assert.AreEqual("UNKNOWN_WEAPON_AMMO_REF", Errors(false));
            Assert.AreEqual(string.Empty, Errors(true));
        }

        [Test]
        public void MountSuite_LinksEverySlotOfTheShippedFits_WhenOnlyTheFitsAreStaged()
        {
            var doc = Content("space", "fits.json");
            TacSimSpaceFitAuditModel.StudioCatalogSpaceOrdnanceSuiteReport Audit(bool unread) =>
                TacSimSpaceFitAuditModel.AuditCatalogSpaceOrdnanceSuite(
                    new[] { new TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput { PackId = "space/fits.json", Doc = doc } },
                    ShippedGuns(unread));
            var report = Audit(false);
            Assert.AreEqual(34, report.TotalSlotCount);
            Assert.AreEqual(34, report.ResolvedSlotCount);
            Assert.AreEqual(0, report.Findings.Count);

            foreach (var kv in doc["entries"].AsObject())
            {
                if (!kv.Value["def"]["mounts"].IsArray || kv.Value["def"]["mounts"].Count == 0) continue;
                kv.Value["def"]["mounts"][0]["mount"] = JsonNode.FromString("tacsim.space_mount.nowhere");
                break;
            }
            Assert.IsTrue(Audit(false).Findings.Exists(f => f.Code == "UNKNOWN_MOUNT_REFERENCE"));
            Assert.IsFalse(Audit(true).Findings.Exists(f => f.Code == "UNKNOWN_MOUNT_REFERENCE"));
        }

        [Test]
        public void NewScout_CarriesTheThermalChannelOfTheShippedThermalTank()
        {
            string Channel(JsonNode doc)
            {
                foreach (var kv in doc["entries"].AsObject())
                    for (int i = 0; i < kv.Value["def"]["components"].Count; i++)
                    {
                        var role = kv.Value["def"]["components"][i]["role"];
                        if (role.Str("sensor", string.Empty) == "tacsim.sensor.thermal_mk1")
                            return role["thermal"].Int("powered_permille", -1) + "/" + role["thermal"].Int("cold_permille", -1);
                    }
                return "no thermal sight";
            }
            string shipped = Channel(Content("units", "line_tank_thermal.json"));
            Assert.AreEqual("650/120", shipped);
            Assert.AreEqual(shipped, Channel(TacSimContentWizardModel.BuildNewUnitDraft("scout", "Scout", "scout_recon").Primary.Doc));
        }

        [Test]
        public void StagedUnit_ReadsInTheCatalogAsTheServerWouldSendIt()
        {
            var staged = new StagedContentFile { Id = "biped", RepoPath = "units/biped_mk1.json", CurrentDoc = Content("units", "biped_mk1.json") };
            var row = TacSimStagedCatalogOverlayModel.BuildEffectiveCatalog(new List<StagedContentFile> { staged }, null)
                .Catalog.Units.Find(u => u.UnitId == "tacsim.unit.biped_mk1");
            Assert.AreEqual("walker", row.UnitClass);
            Assert.IsFalse(row.IsShip);
            Assert.Greater(row.TotalArmor, 0);
            Assert.Greater(row.WeaponCount, 0);
            Assert.AreEqual(row.SectionCount, row.Sections.Count);
        }
    }
}
