// The Unity half of the studio's twin tests. `crates/tacsim/tests/support/studio_twin_parity.json` holds
// what follows from the server's rules, and a Rust test reads it too.
// `web/src/lib/fixtures/studio_advice_parity.json` holds what only the studio works out. The web's
// `twin-parity-golden.test.ts` reads both files.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimTwinParityGoldenTests
    {
        private static JsonNode LoadFixture()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "crates", "tacsim", "tests", "support", "studio_twin_parity.json");
                if (File.Exists(candidate))
                {
                    var fixture = JsonNode.Parse(File.ReadAllText(candidate));
                    var advice = JsonNode.Parse(File.ReadAllText(
                        Path.Combine(dir, "web", "src", "lib", "fixtures", "studio_advice_parity.json")));
                    foreach (var section in advice.AsObject()) fixture[section.Key] = section.Value;
                    return fixture;
                }
                dir = Directory.GetParent(dir)?.FullName;
            }
            Assert.Fail("Could not locate crates/tacsim/tests/support/studio_twin_parity.json.");
            return JsonNode.Null;
        }

        private static List<StudioGoodEntry> ParseGoods(JsonNode arrNode)
        {
            var list = new List<StudioGoodEntry>();
            var arr = arrNode.AsArray();
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++)
            {
                var g = arr[i];
                var entry = new StudioGoodEntry
                {
                    Id = g.Str("id", string.Empty),
                    Label = g.Str("label", string.Empty),
                    GoodClass = g.Str("class", "trade"),
                    Stowage = g.Str("stowage", "stow.bulk"),
                    ReferenceMajor = g.Double("reference_major", 0.0),
                };
                if (g["measures"].IsObject)
                {
                    foreach (var kv in g["measures"].AsObject())
                        entry.Measures[kv.Key] = kv.Value.AsDouble(0.0);
                }
                list.Add(entry);
            }
            return list;
        }

        [Test]
        public void HitCurve_MatchesTheSharedGoldenFixture()
        {
            var fx = LoadFixture();
            var permCases = fx["hitCurve"]["permilleCases"].AsArray();
            for (int i = 0; i < permCases.Count; i++)
            {
                long x = permCases[i].Long("xPermille", 0L);
                int expected = permCases[i].Int("expected", 0);
                Assert.AreEqual(expected, TacSimComponentStudioModel.EvaluateEngineHitPermille(x), $"x={x}");
            }

            var probCases = fx["hitCurve"]["probCases"].AsArray();
            for (int i = 0; i < probCases.Count; i++)
            {
                var c = probCases[i];
                int actual = TacSimComponentStudioModel.ComputeEngineHitProbPct(
                    c.Double("rangeM", 0.0),
                    c.Double("dispersionMrad", 0.0),
                    c.Double("targetWidthM", 3.5));
                Assert.AreEqual(c.Int("expectedPct", 0), actual);
            }
        }

        [Test]
        public void SensorAndLaser_FollowTheServersRules()
        {
            var fx = LoadFixture();

            // Sensor EW
            var ewExp = fx["sensorEw"]["expected"];
            var ewRep = TacSimSensorEwMatrixModel.Analyze(fx["sensorEw"]["jammerDef"]);
            Assert.AreEqual(ewExp.Int("burnThroughSinglePodRangeM", 0), ewRep.BurnThroughOnePodRangeM);
            Assert.AreEqual(ewExp.Int("burnThroughTwoPodsRangeM", 0), ewRep.BurnThroughTwoPodsRangeM);
            Assert.AreEqual(ewExp.Bool("jam2LightWoodsPierced", true), ewRep.Scenarios.Find(s => s.Id == "jam2_filter").LightWoodsPierced);
            Assert.AreEqual(ewExp.Int("errorCount", 0), ewRep.ErrorCount);

            // Laser ballistics
            var laserRep = TacSimSpaceMountBallisticsModel.Analyze(fx["laserBallistics"]["mountDef"]);
            var expPts = fx["laserBallistics"]["expectedPoints"].AsArray();
            for (int i = 0; i < expPts.Count; i++)
            {
                int km = expPts[i].Int("rangeKm", 0);
                double dmg = expPts[i].Double("damage", 0.0);
                var pt = laserRep.Envelope.Find(e => e.RangeKm == km);
                Assert.IsNotNull(pt, $"Missing rangeKm={km}");
                Assert.AreEqual(dmg, pt.NumericValue, 0.001, $"rangeKm={km}");
            }
        }

        [Test]
        public void RelayWorkshopAndHardware_FollowTheServersRules()
        {
            var fx = LoadFixture();

            // Relay service SLA
            var relayRep = TacSimRelayConductModel.AuditRelayServiceSla(fx["relayServiceSla"]["doc"]);
            Assert.AreEqual(fx["relayServiceSla"]["expected"].Int("errorCount", 0), relayRep.ErrorCount);

            // Workshop tariff div_ceil
            var tarCfg = fx["workshopTariff"];
            var tarRep = TacSimWorkshopCabAuditModel.AuditWorkshopTariff(tarCfg["doc"]);
            var tarExp = tarCfg["expected"];
            Assert.AreEqual(tarExp.Bool("exceedsBayCeiling", false), tarRep.ExceedsBayCeiling);
            Assert.AreEqual(tarExp.Double("refitMaxCr", 0.0), tarRep.RefitMaxCr, 0.001);

            // Governed hardware
            var hwCfg = fx["governedHardware"];
            var hwGoods = ParseGoods(hwCfg["goods"]);
            var hwRep = TacSimHardwareRelayModel.AnalyzeGovernedHardware(hwCfg["catalogueDef"], hwGoods);
            var hwExp = hwCfg["expected"];
            Assert.AreEqual(0, hwRep.Warnings.Count);
            Assert.AreEqual(hwExp.Double("tier0IntegrationFeeCr", 0.0), hwRep.Tiers[0].IntegrationFeeCr, 0.001);
            Assert.AreEqual(hwExp.Double("tier0MaterialCostCr", 0.0), hwRep.Tiers[0].MaterialCostCr, 0.001);
            Assert.AreEqual(hwExp.Double("tier0GrossMarginCr", 0.0), hwRep.Tiers[0].GrossMarginCr, 0.001);
            Assert.AreEqual(hwExp.Double("tier2MonthlyCapValueCr", 0.0), hwRep.Tiers[2].MonthlyCapValueCr, 0.001);
        }

        [Test]
        public void TheStudiosAdvice_IsTheSameOnBothClients()
        {
            var fx = LoadFixture();

            // Station walk route distance & time + multi-deck stack
            var sw = fx["stationWalkRoute"];
            var swExp = sw["expected"];
            var bp = TacSimStationLayoutModel.ParseBlueprint(sw["doc"]);
            var route = TacSimStationWalkabilityModel.FindShortestPath(bp, sw.Str("fromRoomId", ""), sw.Str("toRoomId", ""));
            Assert.IsTrue(route.Found);
            Assert.AreEqual(swExp.Int("steps", 0), route.Steps.Count);
            Assert.AreEqual(swExp.Int("deckTransitions", 0), route.DeckTransitions);
            Assert.AreEqual(swExp.Double("totalDistanceM", 0.0), route.TotalDistanceM, 0.01);
            Assert.AreEqual(swExp.Double("estimatedWalkSeconds", 0.0), route.EstimatedWalkSeconds, 0.01);
            var stack = TacSimStationWalkabilityModel.ExtractMultiDeckStack(bp);
            Assert.AreEqual(swExp.Int("layerCount", 0), stack.Layers.Count);
            Assert.AreEqual(swExp.Int("shaftCount", 0), stack.Shafts.Count);

            // Workspace unified diff filter
            var df = fx["workspaceDiffFilter"];
            string filtered = TacSimContentPrCoordinator.FilterUnifiedDiffText(
                df.Str("unifiedText", ""),
                df.Bool("changesOnly", true),
                df.Str("searchQuery", ""));
            string[] lines = filtered.Split('\n');
            Assert.AreEqual(df.Int("expectedLineCount", 0), lines.Length);

            // NPC dialogue QA battery & all 5 canonical role presets
            var nb = fx["npcDialogueBattery"];
            var g = nb["groundedNpc"];
            var gNpc = new StudioNpcModel
            {
                Slug = "battery_twin",
                EntryId = g.Str("entryId", ""),
                Name = g.Str("name", ""),
                Tier = g.Str("tier", "minor"),
                Role = g.Str("role", "station"),
                RoomPack = g.Str("roomPack", ""),
                Room = g.Str("room", ""),
            };
            ContentStudioCatalog.ReadStringList(g["knows"], gNpc.Knows);
            ContentStudioCatalog.ReadStringList(g["doesNotKnow"], gNpc.DoesNotKnow);
            ContentStudioCatalog.ReadStringList(g["fallback"], gNpc.Fallback);
            ContentStudioCatalog.ReadStringList(g["tags"], gNpc.Tags);
            var gPools = new List<StudioLorePoolModel>();
            var rawGPools = g["pools"].AsArray();
            for (int i = 0; i < rawGPools.Count; i++)
            {
                var pool = new StudioLorePoolModel { EntryId = $"pool_{i}", Tag = rawGPools[i].Str("tag", "") };
                var ents = rawGPools[i]["entries"].AsArray();
                for (int e = 0; e < ents.Count; e++)
                {
                    pool.Entries.Add(new StudioLoreFact
                    {
                        Tier = ents[e].Str("tier", "public"),
                        Subject = ents[e].Str("subject", ""),
                        Fact = ents[e].Str("fact", ""),
                    });
                }
                gPools.Add(pool);
            }
            var bat = TacSimNpcDialogueSimModel.RunNpcDialogueBattery(gNpc, gPools);
            var gExp = g["expected"];
            Assert.AreEqual(gExp.Int("totalCount", 0), bat.TotalCount);
            Assert.AreEqual(gExp.Int("passedCount", 0), bat.PassedCount);
            Assert.AreEqual(gExp.Int("groundingScorePct", 0), bat.GroundingScorePct);
            var expVerdicts = new List<string>();
            ContentStudioCatalog.ReadStringList(gExp["verdicts"], expVerdicts);
            var actVerdicts = new List<string>();
            for (int i = 0; i < bat.Cases.Count; i++) actVerdicts.Add(bat.Cases[i].ActualVerdict);
            CollectionAssert.AreEqual(expVerdicts, actVerdicts);

            var basePack = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.cast.ceres_freeport"",""version"":1,""requires"":[]},""entries"":{}}");
            var presetArr = nb["presetIds"].AsArray();
            for (int i = 0; i < presetArr.Count; i++)
            {
                string pid = presetArr[i].AsString("");
                TacSimNpcDialogueSimModel.CreateNpcFromRolePreset(basePack, pid, out StudioNpcModel created);
                var pBat = TacSimNpcDialogueSimModel.RunNpcDialogueBattery(created, null);
                Assert.AreEqual(100, pBat.GroundingScorePct, $"Preset {pid} must score 100%");
                Assert.AreEqual(0, TacSimNpcDialogueSimModel.AssemblePromptPreview(created, null).MissingCommands.Count, $"Preset {pid} must have zero missing commands");
            }

            // Look studio archetype stamps, semantic symmetry, and mirror L->R repair parity
            var stampsArr = fx["lookDollStampsAndSymmetry"]["stamps"].AsArray();
            for (int i = 0; i < stampsArr.Count; i++)
            {
                var stamp = stampsArr[i];
                string sid = stamp.Str("id", "");
                var doll = TacSimLookStudioModel.BuildArchetypeDoll(sid);
                var cov = TacSimLookStudioModel.AnalyzeDollCoverage(doll);
                Assert.AreEqual(stamp.Int("filledCells", 0), cov.TotalFilledCells, $"stamp={sid}");
                Assert.AreEqual(stamp.Int("semanticSymmetryPct", 0), cov.SemanticSymmetryPct, $"stamp={sid}");
            }
            var brokenTank = TacSimLookStudioModel.BuildArchetypeDoll("line_tank");
            TacSimLookStudioModel.PaintCell(brokenTank, 13, 0, '.', false);
            Assert.Less(TacSimLookStudioModel.AnalyzeDollCoverage(brokenTank).SemanticSymmetryPct, 100);
            Assert.IsTrue(TacSimLookStudioModel.MirrorLeftToRight(brokenTank));
            Assert.AreEqual(100, TacSimLookStudioModel.AnalyzeDollCoverage(brokenTank).SemanticSymmetryPct);
            Assert.AreEqual('r', brokenTank.Rows[0][13]);

            // Arena symmetric scenario presets (0 diagnostics, 100% route health, 0m arrival delta)
            var baseArena = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.arena.twin"", ""kind"": ""rules"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""tacsim.arena.twin"": {
                        ""kind"": ""arena"",
                        ""def"": { ""label"": ""Twin Arena"", ""cols"": 256, ""rows"": 256, ""cell_cm"": 1000, ""entry_zones"": [], ""key_spots"": [], ""waypoints"": { ""nodes"": [], ""edges"": [] }, ""modes"": [], ""tanks"": [] }
                    }
                }
            }");
            var presetsArr = fx["arenaScenarioPresets"]["presets"].AsArray();
            for (int i = 0; i < presetsArr.Count; i++)
            {
                var p = presetsArr[i];
                string pid = p.Str("id", "");
                var nextArena = TacSimArenaStudioModel.ApplyScenarioPreset(baseArena, pid);
                var aRep = TacSimArenaStudioModel.Analyze(nextArena);
                var rRep = TacSimArenaRouteAuditModel.Analyze(nextArena);
                Assert.IsNotNull(aRep);
                Assert.AreEqual(0, aRep.Diagnostics.Count, $"arena={pid} diags");
                Assert.AreEqual(p.Int("nodes", 0), aRep.WaypointNodeCount, $"arena={pid} nodes");
                Assert.AreEqual(p.Int("edges", 0), aRep.WaypointEdgeCount, $"arena={pid} edges");
                Assert.AreEqual(p.Int("redCount", 0), aRep.RedCount, $"arena={pid} red");
                Assert.AreEqual(p.Int("blueCount", 0), aRep.BlueCount, $"arena={pid} blue");
                Assert.AreEqual(p.Int("modes", 0), aRep.Objectives.Count, $"arena={pid} modes");
                Assert.AreEqual(100, rRep.RouteHealthScore, $"arena={pid} health");
                for (int o = 0; o < rRep.Objectives.Count; o++)
                    Assert.AreEqual(0, rRep.Objectives[o].RoadDeltaM, $"arena={pid} spot={rRep.Objectives[o].SpotName}");
            }

            // Encounter Raider Wave Presets, & Threat Budget (engine #27)
            var encSec = fx["encounterPresetsAndBudget"];
            var raiderDoc = JsonNode.Parse(@"{ ""schema"": 5, ""raiders"": [] }");
            var wavesArr = encSec["raiderWaves"].AsArray();
            for (int i = 0; i < wavesArr.Count; i++)
            {
                var w = wavesArr[i];
                string wid = w.Str("id", "");
                raiderDoc = TacSimEncounterStudioModel.AddRaiderWaveFromPreset(raiderDoc, wid, null, out int pIdx, out _);
                var rRep = TacSimEncounterStudioModel.AnalyzeRaiders(raiderDoc);
                var budget = TacSimEncounterStudioModel.EvaluateRaiderPartyBudget(rRep.Parties[pIdx], null);
                var audit = TacSimEncounterStudioModel.AuditRaiders(raiderDoc, null);
                Assert.AreEqual(w.Int("hulls", -1), budget.HullCount, $"wave={wid} hulls");
                Assert.AreEqual(w.Int("heavy", -1), budget.HeavyHullCount, $"wave={wid} heavy");
                Assert.AreEqual(w.Int("armor", -1), budget.EstimatedTotalArmor, $"wave={wid} armor");
                Assert.AreEqual(w.Int("internals", -1), budget.EstimatedTotalInternals, $"wave={wid} internals");
                Assert.AreEqual(w.Int("moralePct", -1), budget.MoraleFactorPct, $"wave={wid} morale");
                Assert.AreEqual(w.Int("budget", -1), budget.ThreatBudgetScore, $"wave={wid} budget");
                Assert.AreEqual(w.Str("tier", ""), budget.DifficultyTier, $"wave={wid} tier");
                Assert.AreEqual(100, audit.EncounterScore, $"wave={wid} audit");
            }

            // Outer Bodies Archetype Presets & Transfer Reachability Matrix (engine #28)
            var outSec = fx["outerBodiesPresetsAndMatrix"];
            var outerDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": {} }");
            var outPresets = outSec["presets"].AsArray();
            for (int i = 0; i < outPresets.Count; i++)
                outerDoc = TacSimOuterBodiesModel.StampOuterBodyPreset(outerDoc, outPresets[i].AsString(""), out _);

            var outAudit = TacSimOuterBodiesModel.AuditOuterBodies(outerDoc);
            var expOut = outSec["expected"];
            Assert.AreEqual(4, outAudit.BodyCount);
            Assert.AreEqual(0, outAudit.ErrorCount);
            Assert.AreEqual(0, outAudit.WarningCount);
            Assert.AreEqual(100, outAudit.HealthScore);

            var matrix = TacSimOuterBodiesModel.ComputeOuterTransferMatrix(
                outerDoc,
                outSec.Str("originId", ""),
                outSec.Double("dayOffset", 0.0),
                outSec.Double("accelMg", 500.0));
            Assert.AreEqual(expOut.Int("totalDestinations", -1), matrix.TotalDestinations);
            Assert.AreEqual(expOut.Int("withinDrayTankCount", -1), matrix.WithinDrayTankCount);
            Assert.AreEqual(expOut.Int("exceedsDrayTankCount", -1), matrix.ExceedsDrayTankCount);
            Assert.AreEqual(expOut.Str("nearestBodyId", ""), matrix.NearestBodyId);
            Assert.AreEqual(expOut.Double("nearestDurationDays", -1), matrix.NearestDurationDays, 0.01);
            Assert.AreEqual(expOut.Str("farthestBodyId", ""), matrix.FarthestBodyId);
            Assert.AreEqual(expOut.Double("farthestDurationDays", -1), matrix.FarthestDurationDays, 0.01);
            var expRows = expOut["rows"].AsArray();
            Assert.AreEqual(expRows.Count, matrix.Rows.Count);
            for (int i = 0; i < expRows.Count; i++)
            {
                var er = expRows[i];
                var gr = matrix.Rows[i];
                Assert.AreEqual(er.Str("toId", ""), gr.ToId);
                Assert.AreEqual(er.Double("distanceAu", -1), gr.DistanceAu, 0.001);
                Assert.AreEqual(er.Double("durationDays", -1), gr.DurationDays, 0.01);
                Assert.AreEqual(er.Double("totalDeltaVKms", -1), gr.TotalDeltaVKms, 0.1);
                Assert.AreEqual(er.Double("drayPropellantNeedT", -1), gr.DrayPropellantNeedT, 0.1);
                Assert.AreEqual(er.Bool("exceedsDrayTankage", false), gr.ExceedsDrayTankage);
            }

            // Sprite Sheet Archetype Stamps & Palette Contrast Auto-Fixer (engine #29)
            var spSec = fx["spriteSheetArchetypesAndContrast"];
            var spStarters = spSec["starters"].AsArray();
            for (int i = 0; i < spStarters.Count; i++)
            {
                var spItem = spStarters[i];
                string kind = spItem.Str("kind", "");
                var sheet = TacSimSpriteSheetModel.BuildStarterSheet(kind, "cannon");
                Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(sheet).Count, $"starter={kind} valid");
                var contrast = TacSimSpriteSheetModel.AnalyzeContrast(sheet);
                Assert.AreEqual(spItem.Int("filledPixels", -1), contrast.FilledPixels, $"starter={kind} pixels");
                Assert.AreEqual(spItem.Int("luminanceSpan", -1), contrast.LuminanceSpan, $"starter={kind} span");
                Assert.AreEqual(spItem.Int("teamPixelPct", -1), contrast.TeamPixelPct, $"starter={kind} team");
                Assert.AreEqual(spItem.Int("contrastScore", -1), contrast.ContrastScore, $"starter={kind} score");
            }

            var flatRows = new[]
            {
                "........", ".mmmmmm.", ".mmmmmm.", ".mmmmmm.",
                ".mmmmmm.", ".mmmmmm.", ".mmmmmm.", "........",
            };
            var flatSheet = new StudioSpriteSheetModel
            {
                Width = 8,
                Height = 8,
                Anchor = new StudioPixelCoord(4, 7),
            };
            flatSheet.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'm', Material = "steel" });
            string[] fNames = { "front", "rear", "right" };
            for (int i = 0; i < fNames.Length; i++)
            {
                var fm = new StudioSpriteFacingModel();
                fm.Still.AddRange(flatRows);
                fm.Moving.Add(new List<string>(flatRows));
                fm.Moving.Add(new List<string>(flatRows));
                flatSheet.Facings[fNames[i]] = fm;
            }
            flatSheet.Wreck.Add(new List<string>(flatRows));

            var expFlat = spSec["flatBoost"];
            var flatBefore = TacSimSpriteSheetModel.AnalyzeContrast(flatSheet);
            Assert.AreEqual(expFlat.Int("beforeScore", -1), flatBefore.ContrastScore);
            Assert.AreEqual(expFlat.Int("beforeSpan", -1), flatBefore.LuminanceSpan);
            int modPx = TacSimSpriteSheetModel.EnhanceContrast(flatSheet);
            Assert.AreEqual(expFlat.Int("modifiedPixels", -1), modPx);
            Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(flatSheet).Count);
            var flatAfter = TacSimSpriteSheetModel.AnalyzeContrast(flatSheet);
            Assert.AreEqual(expFlat.Int("afterScore", -1), flatAfter.ContrastScore);
            Assert.AreEqual(expFlat.Int("afterSpan", -1), flatAfter.LuminanceSpan);
            Assert.AreEqual(expFlat.Int("afterTeamPct", -1), flatAfter.TeamPixelPct);

            // Storefront Vendor Archetype Presets & 30-Day Solvency Stress-Test (engine #31)
            var sfSec = fx["storefrontPresetsAndSolvency"];
            var sfPort = JsonNode.Parse(@"{
                ""venue"": ""Pallas Outpost"",
                ""area"": ""neighborhood.pallas_outpost"",
                ""refinery"": { ""operator"": ""alloy_foundry"" },
                ""orgs"": [{ ""id"": ""alloy_foundry"", ""name"": ""Alloy Foundry"", ""capital_major"": 600000, ""faction"": ""freeport"" }],
                ""vendors"": []
            }");
            var sfPresetsArr = sfSec["presets"].AsArray();
            for (int i = 0; i < sfPresetsArr.Count; i++)
                sfPort = TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(sfPort, sfPresetsArr[i].AsString(""), "pallas_port", "", "", out _);

            var expSfAll = sfSec["expectedAllFour"];
            var sfEcon = TacSimStorefrontEconomicsModel.AnalyzePort(sfPort, null);
            Assert.AreEqual(expSfAll.Int("vendorCount", -1), sfEcon.Vendors.Count);
            Assert.AreEqual(expSfAll.Int("totalWarnings", -1), sfEcon.TotalWarnings);
            Assert.AreEqual(0, sfEcon.SamePortArbitrageGoods.Count);
            Assert.AreEqual(expSfAll.Double("totalStockValuationCr", -1), sfEcon.TotalStockValuationCr, 0.01);
            Assert.AreEqual(expSfAll.Double("totalBidLiabilityCr", -1), sfEcon.TotalBidLiabilityCr, 0.01);
            Assert.AreEqual(expSfAll.Int("totalDailyMillProfitCr", -1), sfEcon.TotalDailyMillProfitCr);

            var expSolv50 = expSfAll["solvency50"];
            var sfSolv50 = TacSimStorefrontEconomicsModel.SimulatePortSolvencyStress(sfPort, null, 30, 50);
            Assert.AreEqual(expSolv50.Int("solvencyHealthScore", -1), sfSolv50.SolvencyHealthScore);
            Assert.AreEqual(expSolv50.Int("healthyVendorCount", -1), sfSolv50.HealthyVendorCount);
            Assert.AreEqual(expSolv50.Int("stockoutVendorCount", -1), sfSolv50.StockoutVendorCount);
            Assert.AreEqual(expSolv50.Int("insolventVendorCount", -1), sfSolv50.InsolventVendorCount);
            Assert.AreEqual(expSolv50.Long("totalNetDailyCashflowCr", -1), sfSolv50.TotalNetDailyCashflowCr);
            Assert.AreEqual(expSolv50.Long("totalProjectedEndingCapitalCr", -1), sfSolv50.TotalProjectedEndingCapitalCr);

            TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(sfPort, "water_chandlery", "pallas_port", "", "", out string dupOrgId);
            Assert.AreEqual(expSfAll.Str("duplicateOrgId", ""), dupOrgId);

            var distressedPort = JsonNode.Parse(@"{
                ""venue"": ""Thin Hub"",
                ""area"": ""neighborhood.thin_hub"",
                ""orgs"": [{ ""id"": ""thin_buyer"", ""name"": ""Thin Buyer"", ""capital_major"": 10000, ""faction"": ""freeport"" }],
                ""vendors"": [{
                    ""org"": ""thin_buyer"",
                    ""storefront"": ""neighborhood.thin_hub.item.thin"",
                    ""stock"": [],
                    ""asks"": [],
                    ""bids"": [{
                        ""good"": ""structural_alloys"",
                        ""price_major"": 500,
                        ""intake"": 60,
                        ""boards"": [""exchange""],
                        ""refresh"": { ""per_ic_day"": 10, ""cap"": 60 }
                    }]
                }]
            }");
            var expDist = sfSec["expectedDistressed"];
            var dist50 = TacSimStorefrontEconomicsModel.SimulatePortSolvencyStress(distressedPort, null, 30, 50);
            Assert.AreEqual(expDist.Int("at50InsolvencyDay", -1), dist50.Vendors[0].DaysToInsolvency ?? -1);
            Assert.AreEqual(expDist.Long("at50EndingCapitalCr", 0), dist50.Vendors[0].ProjectedEndingCapitalCr);

            distressedPort = TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(distressedPort, "water_chandlery", "thin_hub", "", "", out _);
            var dist100 = TacSimStorefrontEconomicsModel.SimulatePortSolvencyStress(distressedPort, null, 30, 100);
            Assert.AreEqual(expDist.Int("at100Score", -1), dist100.SolvencyHealthScore);
            Assert.AreEqual(expDist.Int("at100InsolventCount", -1), dist100.InsolventVendorCount);
            Assert.AreEqual(expDist.Int("at100StockoutCount", -1), dist100.StockoutVendorCount);
            Assert.AreEqual(expDist.Int("at100ThinInsolvencyDay", -1), dist100.Vendors[0].DaysToInsolvency ?? -1);
            Assert.AreEqual(expDist.Long("at100ThinEndingCapitalCr", 0), dist100.Vendors[0].ProjectedEndingCapitalCr);
            Assert.AreEqual(expDist.Long("at100ChandleryEndingCapitalCr", 0), dist100.Vendors[1].ProjectedEndingCapitalCr);
            Assert.AreEqual(expDist.Long("at100ChandleryNetDailyCr", 0), dist100.Vendors[1].NetDailyCashflowCr);
            var expStockouts = expDist["at100ChandleryStockouts"].AsArray();
            Assert.AreEqual(expStockouts.Count, dist100.Vendors[1].StockoutGoods.Count);
            for (int i = 0; i < expStockouts.Count; i++)
            {
                Assert.AreEqual(expStockouts[i].Str("good", ""), dist100.Vendors[1].StockoutGoods[i].Good);
                Assert.AreEqual(expStockouts[i].Int("stockoutDay", -1), dist100.Vendors[1].StockoutGoods[i].StockoutDay);
            }
            Assert.AreEqual(expDist.Long("at100TotalNetDailyCashflowCr", 0), dist100.TotalNetDailyCashflowCr);
            Assert.AreEqual(expDist.Long("at100TotalProjectedEndingCapitalCr", 0), dist100.TotalProjectedEndingCapitalCr);

            // Ammunition, Core & Power Plant Presets + Kernel Kill-Shot Matrix (engine #32)
            var bpSec = fx["ammoPowerPlantPresetsAndKillMatrix"];
            var ammoSeed = JsonNode.Parse(@"{ ""entries"": { ""a"": { ""kind"": ""ammunition"", ""def"": {} } } }");
            var ammoPresetsArr = bpSec["ammoPresets"].AsArray();
            for (int i = 0; i < ammoPresetsArr.Count; i++)
            {
                var ap = ammoPresetsArr[i];
                string aid = ap.Str("id", "");
                var nextA = TacSimBallisticsPowerModel.ApplyAmmunitionPreset(ammoSeed, "a", aid);
                var am = TacSimBallisticsPowerModel.AnalyzeAmmunition(nextA["entries"]["a"]["def"]);
                Assert.AreEqual(0, am.Warnings.Count, $"ammo={aid} warnings");
                Assert.AreEqual(ap.Bool("isBeam", false), am.IsBeam, $"ammo={aid} beam");
                Assert.AreEqual(ap.Int("effectiveArmorDamage", -1), am.EffectiveArmorDamage, $"ammo={aid} effDmg");
                Assert.AreEqual(ap.Int("totalLoadDamage", -1), am.TotalLoadDamage, $"ammo={aid} totalLoad");
                var drone = am.KillMatrix.Find(r => r.TargetLabel == "Drone Front");
                var tank = am.KillMatrix.Find(r => r.TargetLabel == "Tank Front");
                var heavy = am.KillMatrix.Find(r => r.TargetLabel == "Heavy Front");
                Assert.AreEqual(ap["drone"].Int("breach", -1), drone.RoundsToBreach, $"ammo={aid} drone br");
                Assert.AreEqual(ap["drone"].Int("kill", -1), drone.RoundsToKill, $"ammo={aid} drone kill");
                Assert.AreEqual(ap["drone"].Int("killsPerLoad", -1), drone.KillsPerLoad, $"ammo={aid} drone kpl");
                Assert.AreEqual(ap["drone"].Int("killLoadPct", -1), drone.KillLoadPct, $"ammo={aid} drone pct");
                Assert.AreEqual(ap["tankFront"].Int("breach", -1), tank.RoundsToBreach, $"ammo={aid} tank br");
                Assert.AreEqual(ap["tankFront"].Int("kill", -1), tank.RoundsToKill, $"ammo={aid} tank kill");
                Assert.AreEqual(ap["tankFront"].Int("killsPerLoad", -1), tank.KillsPerLoad, $"ammo={aid} tank kpl");
                Assert.AreEqual(ap["tankFront"].Int("killLoadPct", -1), tank.KillLoadPct, $"ammo={aid} tank pct");
                Assert.AreEqual(ap["heavyFront"].Int("breach", -1), heavy.RoundsToBreach, $"ammo={aid} heavy br");
                Assert.AreEqual(ap["heavyFront"].Int("kill", -1), heavy.RoundsToKill, $"ammo={aid} heavy kill");
                Assert.AreEqual(ap["heavyFront"].Int("killsPerLoad", -1), heavy.KillsPerLoad, $"ammo={aid} heavy kpl");
                Assert.AreEqual(ap["heavyFront"].Int("killLoadPct", -1), heavy.KillLoadPct, $"ammo={aid} heavy pct");
            }

            var wbSec = bpSec["weakBeam"];
            var wbDef = JsonNode.Parse(@"{ ""label"": ""weak beam"", ""damage"": 4, ""penetration_class"": ""beam"", ""count_per_load"": 100 }");
            var wbRes = TacSimBallisticsPowerModel.AnalyzeAmmunition(wbDef);
            Assert.AreEqual(wbSec.Int("effectiveArmorDamage", -1), wbRes.EffectiveArmorDamage);
            Assert.AreEqual(wbSec.Int("warningCount", -1), wbRes.Warnings.Count);
            Assert.AreEqual(wbSec.Bool("cannotBreach", false), wbRes.KillMatrix[0].CannotBreach);

            var plantSeed = JsonNode.Parse(@"{ ""entries"": { ""p"": { ""kind"": ""plant"", ""def"": {} } } }");
            var plantPresetsArr = bpSec["plantPresets"].AsArray();
            for (int i = 0; i < plantPresetsArr.Count; i++)
            {
                var pp = plantPresetsArr[i];
                string pid = pp.Str("id", "");
                var nextP = TacSimBallisticsPowerModel.ApplyPowerPlantPreset(plantSeed, "p", pid);
                var pl = TacSimBallisticsPowerModel.AnalyzePowerPlant(nextP["entries"]["p"]["def"]);
                Assert.AreEqual(0, pl.Warnings.Count, $"plant={pid} warnings");
                Assert.AreEqual(pp.Double("massKg", -1), pl.MassKg, 0.01);
                Assert.AreEqual(pp.Str("sizeTier", ""), pl.SizeTier);
                Assert.AreEqual(pp.Int("fittingHullCount", -1), pl.FittingHullCount);
                Assert.AreEqual(pp.Double("dronePct", -1), pl.HullFits.Find(h => h.HullLabel == "Recon Drone").MassPct, 0.01);
                Assert.AreEqual(pp.Double("tankPct", -1), pl.HullFits.Find(h => h.HullLabel == "Line Tank").MassPct, 0.01);
            }

            var coreSeed = JsonNode.Parse(@"{ ""entries"": { ""c"": { ""kind"": ""core"", ""def"": {} } } }");
            var corePresetsArr = bpSec["corePresets"].AsArray();
            for (int i = 0; i < corePresetsArr.Count; i++)
            {
                var cp = corePresetsArr[i];
                string cid = cp.Str("id", "");
                var nextC = TacSimBallisticsPowerModel.ApplyComputeCorePreset(coreSeed, "c", cid);
                var cr = TacSimBallisticsPowerModel.AnalyzeComputeCore(nextC["entries"]["c"]["def"]);
                Assert.AreEqual(cp.Str("coreClass", ""), cr.CoreClass);
                Assert.AreEqual(cp.Bool("governed", true), cr.Governed);
                Assert.AreEqual(cp.Int("opsPerThink", -1), cr.OpsPerThink);
            }

            // Industry Recipe Archetype Presets & Supply-Chain Bottleneck Balancer (engine #33)
            var indSec = fx["industryPresetsAndSupplyBalancer"];
            var indGoods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "metal_ore", Label = "Metal ore", ReferenceMajor = 70.0 },
                new StudioGoodEntry { Id = "metals", Label = "Metals", ReferenceMajor = 200.0 },
                new StudioGoodEntry { Id = "structural_alloys", Label = "Structural alloys", ReferenceMajor = 400.0 },
                new StudioGoodEntry { Id = "industrial_parts", Label = "Industrial parts", ReferenceMajor = 400.0 },
                new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon ore", ReferenceMajor = 50.0 },
                new StudioGoodEntry { Id = "volatiles", Label = "Volatiles", ReferenceMajor = 100.0 },
                new StudioGoodEntry { Id = "ammo_he_105", Label = "105mm HE", ReferenceMajor = 150.0 },
                new StudioGoodEntry { Id = "tacsim.part.weapon.cannon_105", Label = "105mm Cannon", GoodClass = "part", ReferenceMajor = 28000.0 },
            };
            var indPack = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.recipes"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": {} }");
            var indPresetsArr = indSec["presets"].AsArray();
            for (int i = 0; i < indPresetsArr.Count; i++)
                indPack = TacSimIndustryAuditModel.StampIndustryRecipePreset(indPack, indPresetsArr[i].AsString(""), out _);

            var expIndAll = indSec["expectedAllFour"];
            var indAud = TacSimIndustryAuditModel.Audit(indPack, indGoods);
            Assert.AreEqual(expIndAll.Int("recipeCount", -1), indAud.RecipeCount);
            Assert.AreEqual(0, indAud.ErrorCount);
            Assert.AreEqual(0, indAud.WarningCount);
            Assert.AreEqual(expIndAll.Int("balanceScore", -1), indAud.BalanceScore);
            Assert.AreEqual(expIndAll.Double("medianCrPerHour", -1), indAud.MedianCrPerHour, 0.1);
            TacSimIndustryAuditModel.StampIndustryRecipePreset(indPack, "ore_milling", out string dupRecId);
            Assert.AreEqual(expIndAll.Str("duplicateRecipeId", ""), dupRecId);

            var indFlow = TacSimIndustryAuditModel.AnalyzeSupplyChainBottlenecks(indPack);
            Assert.AreEqual(expIndAll.Int("bottleneckCount", -1), indFlow.BottleneckCount);
            Assert.AreEqual(expIndAll.Int("balancedChainScore", -1), indFlow.BalancedChainScore);
            Assert.AreEqual(expIndAll.Int("metalsCoveragePct", -1), indFlow.Intermediates.Find(r => r.Commodity == "metals").CoveragePct);
            Assert.AreEqual(expIndAll.Int("alloysCoveragePct", -1), indFlow.Intermediates.Find(r => r.Commodity == "structural_alloys").CoveragePct);

            var bnPack = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.bn"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""ore_milling"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Slow Milling"", ""requires"": [""tacsim.works""], ""work_units"": 10, ""output_lots"": ""pooled"",
                            ""inputs"": [{ ""commodity"": ""metal_ore"", ""units"": 10 }],
                            ""outputs"": [{ ""commodity"": ""metals"", ""units"": 4 }]
                        }
                    },
                    ""alloy_smelting"": {
                        ""kind"": ""recipe"",
                        ""def"": {
                            ""label"": ""Fast Smelting"", ""requires"": [""tacsim.works""], ""work_units"": 1, ""output_lots"": ""pooled"",
                            ""inputs"": [{ ""commodity"": ""metals"", ""units"": 5 }, { ""commodity"": ""carbon_ore"", ""units"": 2 }],
                            ""outputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 4 }]
                        }
                    }
                }
            }");
            var expBn = indSec["expectedBottleneckHeal"];
            var bnBefore = TacSimIndustryAuditModel.AnalyzeSupplyChainBottlenecks(bnPack);
            Assert.AreEqual(expBn.Int("beforeBottleneckCount", -1), bnBefore.BottleneckCount);
            Assert.AreEqual(expBn.Str("beforeWorstCommodity", ""), bnBefore.WorstBottleneckCommodity);
            Assert.AreEqual(expBn.Int("beforeChainScore", -1), bnBefore.BalancedChainScore);
            Assert.AreEqual(expBn.Int("beforeMetalsCoveragePct", -1), bnBefore.Intermediates[0].CoveragePct);

            // Workshop Tariff Presets, Fleet Refit Estimator & Cab Auto-Assign (engine #34)
            var wkSec = fx["workshopTariffPresetsAndRefitEstimator"];
            var baseTariff = JsonNode.Parse(@"{ ""version"": 1, ""tariff"": {} }");
            var tpArr = wkSec["tariffPresets"].AsArray();
            for (int i = 0; i < tpArr.Count; i++)
            {
                var tp = tpArr[i];
                string tid = tp.Str("id", "");
                var nextT = TacSimWorkshopCabAuditModel.ApplyWorkshopTariffPreset(baseTariff, tid);
                var audT = TacSimWorkshopCabAuditModel.AuditWorkshopTariff(nextT);
                Assert.AreEqual(0, audT.ErrorCount, $"tariff={tid} errs");
                Assert.IsFalse(audT.ExceedsBayCeiling, $"tariff={tid} ceil");
                Assert.AreEqual(tp.Double("refitMaxCr", -1), audT.RefitMaxCr, 0.01, $"tariff={tid} refitMax");
                Assert.AreEqual(tp.Long("tankBaseBillCr", -1), audT.Estimates[0].BaseBillCr, $"tariff={tid} tankBill");
                Assert.AreEqual(tp.Double("tankDurationHours", -1), audT.Estimates[0].BaseDurationHours, 0.01, $"tariff={tid} tankDur");
            }

            var freeportT = TacSimWorkshopCabAuditModel.ApplyWorkshopTariffPreset(baseTariff, "freeport_standard");
            var expLance = wkSec["lanceEstimate"];
            var lanceBill = TacSimWorkshopCabAuditModel.EstimateFleetRefitBill(freeportT, new TacSimWorkshopCabAuditModel.StudioFleetRefitRequest
            {
                StructuralPoints = 150,
                RebuiltSections = 1,
                RepairedComponents = 1,
                ReplacedComponents = 1,
                AmmoRounds = 40,
                RearmOps = 1,
                OperatorMultiplierPermille = 1200,
                FleetSize = 4,
                BerthCount = 2,
            });
            Assert.AreEqual(expLance.Long("baseUnitBillCr", -1), lanceBill.BaseUnitBillCr);
            Assert.AreEqual(expLance.Long("scaledUnitBillCr", -1), lanceBill.ScaledUnitBillCr);
            Assert.AreEqual(expLance.Int("clampedMultiplierPermille", -1), lanceBill.ClampedMultiplierPermille);
            Assert.AreEqual(expLance.Bool("wasClamped", true), lanceBill.WasClamped);
            Assert.AreEqual(expLance.Double("unitDurationHours", -1), lanceBill.UnitDurationHours, 0.01);
            Assert.AreEqual(expLance.Long("fleetTotalBillCr", -1), lanceBill.FleetTotalBillCr);
            Assert.AreEqual(expLance.Double("fleetWallHours", -1), lanceBill.FleetWallHours, 0.01);
            Assert.IsTrue(lanceBill.WithinBayCeiling);

            var overMultBill = TacSimWorkshopCabAuditModel.EstimateFleetRefitBill(freeportT, new TacSimWorkshopCabAuditModel.StudioFleetRefitRequest
            {
                StructuralPoints = 150,
                RebuiltSections = 1,
                RepairedComponents = 1,
                ReplacedComponents = 1,
                AmmoRounds = 40,
                RearmOps = 1,
                OperatorMultiplierPermille = 3000,
                FleetSize = 4,
                BerthCount = 2,
            });
            Assert.IsTrue(overMultBill.WasClamped);
            Assert.AreEqual(2000, overMultBill.ClampedMultiplierPermille);
            Assert.AreEqual(expLance.Long("clampedOverMaxUnitBillCr", -1), overMultBill.ScaledUnitBillCr);
            Assert.AreEqual(expLance.Long("clampedOverMaxFleetBillCr", -1), overMultBill.FleetTotalBillCr);

            var cabSeed = JsonNode.Parse(@"{
                ""version"": 1,
                ""templates"": {
                    ""armour_cab"": { ""applies"": [""tacsim.unit.line_tank""], ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 } },
                    ""walker_cab"": { ""applies"": [""tacsim.unit.biped_mk1""], ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 } }
                }
            }");
            var cabUnits = new List<StudioUnitCatalogEntry>
            {
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", IsShip = false },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk1", IsShip = false },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", IsShip = false },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk2", IsShip = false },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.drone_mk1", IsShip = false },
            };
            var expCab = wkSec["cabAutoAssign"];
            Assert.AreEqual(expCab.Int("beforeUncovered", -1), TacSimWorkshopCabAuditModel.AuditCabTemplates(cabSeed, cabUnits).UncoveredGroundUnits.Count);
            var cabAssigned = TacSimWorkshopCabAuditModel.AutoAssignUncoveredCabUnits(cabSeed, cabUnits, out int cabAssignedCount);
            Assert.AreEqual(expCab.Int("assignedCount", -1), cabAssignedCount);
            var cabAfter = TacSimWorkshopCabAuditModel.AuditCabTemplates(cabAssigned, cabUnits);
            Assert.AreEqual(expCab.Int("afterUncovered", -1), cabAfter.UncoveredGroundUnits.Count);
            Assert.AreEqual(0, cabAfter.ErrorCount);
            Assert.AreEqual(0, cabAfter.WarningCount);
            Assert.AreEqual(expCab.Int("armourUnitCount", -1), cabAfter.Rows.Find(r => r.TemplateKey == "armour_cab").UnitCount);
            Assert.AreEqual(expCab.Int("walkerUnitCount", -1), cabAfter.Rows.Find(r => r.TemplateKey == "walker_cab").UnitCount);

            // Sensor / EW Archetype Presets & Terrain Jamming Envelope Simulator (engine #35)
            var ewSec = fx["sensorEwPresetsAndEnvelope"];
            var sensorSeed = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.sensor"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": { ""s"": { ""kind"": ""sensor"", ""def"": {} } } }");
            var presetDefs = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            foreach (string pid in new[] { "visual_mk1", "thermal_mk1", "ecm_mk1", "eccm_mk1" })
            {
                var applied = TacSimSensorEwMatrixModel.ApplySensorEwPreset(sensorSeed, "s", pid);
                var defNode = applied["entries"]["s"]["def"];
                presetDefs[pid] = defNode;
                var ewAud = TacSimSensorEwMatrixModel.Analyze(defNode);
                Assert.AreEqual(0, ewAud.ErrorCount, $"sensor={pid} errs");
                Assert.AreEqual(0, ewAud.WarningCount, $"sensor={pid} warns");
            }

            var vClear = TacSimSensorEwMatrixModel.SimulateDetectionEnvelope(presetDefs["visual_mk1"], 0, false);
            var expVC = ewSec["visualClear"];
            Assert.AreEqual(expVC.Int("effectiveSigPermille", -1), vClear.EffectiveSigPermille);
            Assert.AreEqual(expVC.Int("attenuationBudget", -1), vClear.AttenuationBudget);
            Assert.AreEqual(expVC.Int("piercedCoverCount", -1), vClear.PiercedCoverCount);
            Assert.AreEqual(expVC.Int("groundStoppedM", -1), vClear.Rows.Find(r => r.Terrain == "ground").StoppedRangeM);
            Assert.AreEqual(expVC.Int("heavyWoodsStoppedM", -1), vClear.Rows.Find(r => r.Terrain == "woods_heavy").StoppedRangeM);

            var vJam1 = TacSimSensorEwMatrixModel.SimulateDetectionEnvelope(presetDefs["visual_mk1"], 1, false);
            var expVJ1 = ewSec["visualJam1"];
            Assert.AreEqual(expVJ1.Int("effectiveSigPermille", -1), vJam1.EffectiveSigPermille);
            Assert.AreEqual(expVJ1.Int("attenuationBudget", -1), vJam1.AttenuationBudget);
            Assert.AreEqual(expVJ1.Int("piercedCoverCount", -1), vJam1.PiercedCoverCount);
            Assert.AreEqual(expVJ1.Int("groundStoppedM", -1), vJam1.Rows.Find(r => r.Terrain == "ground").StoppedRangeM);
            Assert.AreEqual(expVJ1.Bool("lightWoodsPierced", true), vJam1.Rows.Find(r => r.Terrain == "woods_light").PiercesCover);

            var vJam1F = TacSimSensorEwMatrixModel.SimulateDetectionEnvelope(presetDefs["visual_mk1"], 1, true);
            var expVJ1F = ewSec["visualJam1Filter"];
            Assert.AreEqual(expVJ1F.Int("effectiveSigPermille", -1), vJam1F.EffectiveSigPermille);
            Assert.AreEqual(expVJ1F.Int("attenuationBudget", -1), vJam1F.AttenuationBudget);
            Assert.AreEqual(expVJ1F.Int("piercedCoverCount", -1), vJam1F.PiercedCoverCount);
            Assert.AreEqual(expVJ1F.Int("groundStoppedM", -1), vJam1F.Rows.Find(r => r.Terrain == "ground").StoppedRangeM);
            Assert.AreEqual(expVJ1F.Bool("lightWoodsPierced", false), vJam1F.Rows.Find(r => r.Terrain == "woods_light").PiercesCover);

            var tClear = TacSimSensorEwMatrixModel.SimulateDetectionEnvelope(presetDefs["thermal_mk1"], 0, false);
            var expTC = ewSec["thermalClear"];
            Assert.AreEqual(expTC.Int("attenuationBudget", -1), tClear.AttenuationBudget);
            Assert.AreEqual(expTC.Int("piercedCoverCount", -1), tClear.PiercedCoverCount);
            Assert.AreEqual(expTC.Int("groundStoppedM", -1), tClear.Rows.Find(r => r.Terrain == "ground").StoppedRangeM);
            Assert.AreEqual(expTC.Int("heavyWoodsStoppedM", -1), tClear.Rows.Find(r => r.Terrain == "woods_heavy").StoppedRangeM);

            var tJam1 = TacSimSensorEwMatrixModel.SimulateDetectionEnvelope(presetDefs["thermal_mk1"], 1, false);
            var expTJ1 = ewSec["thermalJam1"];
            Assert.AreEqual(expTJ1.Int("attenuationBudget", -1), tJam1.AttenuationBudget);
            Assert.AreEqual(expTJ1.Int("piercedCoverCount", -1), tJam1.PiercedCoverCount);
            Assert.AreEqual(expTJ1.Int("groundStoppedM", -1), tJam1.Rows.Find(r => r.Terrain == "ground").StoppedRangeM);
            Assert.AreEqual(expTJ1.Bool("rubblePierced", true), tJam1.Rows.Find(r => r.Terrain == "rubble").PiercesCover);

            var ecm2F = TacSimSensorEwMatrixModel.SimulateDetectionEnvelope(presetDefs["ecm_mk1"], 2, true);
            var expEcm = ewSec["ecmJam2Filter"];
            Assert.AreEqual(expEcm.Int("effectiveSigPermille", -1), ecm2F.EffectiveSigPermille);
            Assert.AreEqual(expEcm.Int("attenuationBudget", -1), ecm2F.AttenuationBudget);
            Assert.AreEqual(expEcm.Int("piercedCoverCount", -1), ecm2F.PiercedCoverCount);
            Assert.AreEqual(expEcm.Int("groundStoppedM", -1), ecm2F.Rows.Find(r => r.Terrain == "ground").StoppedRangeM);

            var eccm1F = TacSimSensorEwMatrixModel.SimulateDetectionEnvelope(presetDefs["eccm_mk1"], 1, true);
            var expEccm = ewSec["eccmJam1Filter"];
            Assert.AreEqual(expEccm.Int("effectiveSigPermille", -1), eccm1F.EffectiveSigPermille);
            Assert.AreEqual(expEccm.Int("attenuationBudget", -1), eccm1F.AttenuationBudget);
            Assert.AreEqual(expEccm.Int("piercedCoverCount", -1), eccm1F.PiercedCoverCount);
            Assert.AreEqual(expEccm.Int("groundStoppedM", -1), eccm1F.Rows.Find(r => r.Terrain == "ground").StoppedRangeM);

            // Space Mount & Space Fit Presets + Salvo Interception Simulator (engine #36)
            var spmSec = fx["spaceMountFitPresetsAndSalvoSim"];
            var mountSeed = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": { ""m"": { ""kind"": ""space_mount"", ""def"": {} } } }");
            var mpArr = spmSec["mountPresets"].AsArray();
            for (int i = 0; i < mpArr.Count; i++)
            {
                var mp = mpArr[i];
                string mpid = mp.Str("id", "");
                var applied = TacSimSpaceMountBallisticsModel.ApplySpaceMountPreset(mountSeed, "m", mpid);
                var rep = TacSimSpaceMountBallisticsModel.Analyze(applied["entries"]["m"]["def"]);
                Assert.AreEqual(0, rep.ErrorCount, $"mount={mpid} errs");
                Assert.AreEqual(0, rep.WarningCount, $"mount={mpid} warns");
                Assert.AreEqual(mp.Str("familyKind", ""), rep.FamilyKind);
                Assert.AreEqual(mp.Int("sustainedDpm", -1), rep.SustainedDpm);
                Assert.AreEqual(mp.Double("maxRangeKm", -1), rep.MaxRangeKm, 0.01);
            }

            var fitSeed = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": { ""f"": { ""kind"": ""space_fit"", ""def"": {} } } }");
            var fitDefs = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            var fpArr = spmSec["fitPresets"].AsArray();
            for (int i = 0; i < fpArr.Count; i++)
            {
                var fp = fpArr[i];
                string fpid = fp.Str("id", "");
                var applied = TacSimSpaceFitAuditModel.ApplySpaceFitPreset(fitSeed, "f", fpid);
                var defNode = applied["entries"]["f"]["def"];
                fitDefs[fpid] = defNode;
                var aud = TacSimSpaceFitAuditModel.Analyze(defNode);
                Assert.AreEqual(0, aud.Findings.Count, $"fit={fpid} findings");
                Assert.AreEqual(fp.Int("mountCount", -1), aud.MountCount);
                Assert.AreEqual(fp.Str("screenRating", ""), aud.ScreenRating);
                Assert.AreEqual(fp.Double("screenCapacity", -1), aud.ScreenCapacity, 0.01);
                Assert.AreEqual(fp.Int("readinessScore", -1), aud.ReadinessScore);
            }

            var scArr = spmSec["salvoChecks"].AsArray();
            for (int i = 0; i < scArr.Count; i++)
            {
                var sc = scArr[i];
                var sim = TacSimSpaceFitAuditModel.SimulateSalvoInterception(
                    fitDefs[sc.Str("fitId", "")],
                    sc.Int("incoming", 2),
                    sc.Bool("useDecoy", false));
                Assert.AreEqual(sc.Int("leakers", -1), sim.Leakers);
                Assert.AreEqual(sc.Int("leakerDamage", -1), sim.LeakerDamage);
                Assert.AreEqual(sc.Int("interceptPct", -1), sim.InterceptPct);
                Assert.AreEqual(sc.Str("verdict", ""), sim.Verdict);
            }

            // Relay Failover Resilience Simulator, Redundancy Ring Hardener & Service SLA Presets (engine #37)
            var relSec = fx["relayFailoverAndServicePresets"];
            var starDef = JsonNode.Parse(@"{
                ""operator_name"": ""Malapert Exchange"",
                ""nodes"": {
                    ""ceres"": { ""label"": ""Ceres"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] },
                    ""kirkwood"": { ""label"": ""Kirkwood"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] },
                    ""malapert"": { ""label"": ""Malapert"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] },
                    ""mercury"": { ""label"": ""Mercury"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] },
                    ""phobos"": { ""label"": ""Phobos"", ""place"": { ""pack"": ""p"", ""entry"": ""r"" }, ""coverage"": [{ ""pack"": ""p"", ""entry"": ""r"" }] }
                },
                ""pairs"": {
                    ""luna_ceres"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""lc.a"", ""node"": ""malapert"" }, { ""id"": ""lc.b"", ""node"": ""ceres"" }] },
                    ""luna_kirkwood"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""lk.a"", ""node"": ""malapert"" }, { ""id"": ""lk.b"", ""node"": ""kirkwood"" }] },
                    ""luna_mercury"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""lm.a"", ""node"": ""malapert"" }, { ""id"": ""lm.b"", ""node"": ""mercury"" }] },
                    ""luna_phobos"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""lp.a"", ""node"": ""malapert"" }, { ""id"": ""lp.b"", ""node"": ""phobos"" }] }
                }
            }");
            var expBefore = relSec["starBefore"];
            var beforeFail = TacSimHardwareRelayModel.SimulateRelayFailover(starDef, "ceres");
            Assert.AreEqual(expBefore.Str("worstCaseNodeId", ""), beforeFail.WorstCaseNodeId);
            Assert.AreEqual(expBefore.Double("worstPairRetentionPct", -1), beforeFail.WorstPairRetentionPct, 0.01);
            Assert.AreEqual(expBefore.Double("worstBandwidthRetentionPct", -1), beforeFail.WorstBandwidthRetentionPct, 0.01);
            Assert.AreEqual(expBefore.Int("resilienceScore", -1), beforeFail.ResilienceScore);
            Assert.AreEqual(expBefore.Int("malapertIsolatedSurvivors", -1), beforeFail.Scenarios.Find(s => s.FailedNodeId == "malapert").IsolatedSurvivors);
            Assert.AreEqual(expBefore.Double("ceresPairRetentionPct", -1), beforeFail.SelectedScenario.PairRetentionPct, 0.01);
            Assert.AreEqual(expBefore.Double("ceresBandwidthRetentionPct", -1), beforeFail.SelectedScenario.BandwidthRetentionPct, 0.01);

            var expAfter = relSec["starHardened"];
            var hardenedDef = TacSimHardwareRelayModel.HardenRelayRedundancy(starDef, out int addedPairs, out _);
            Assert.AreEqual(expAfter.Int("addedPairs", -1), addedPairs);
            var hardenedNet = TacSimHardwareRelayModel.AnalyzeRelayNetwork(hardenedDef);
            Assert.AreEqual(0, hardenedNet.Warnings.Count);
            Assert.AreEqual(expAfter.Double("totalBandwidth", -1), hardenedNet.TotalBandwidth, 0.01);
            var afterFail = TacSimHardwareRelayModel.SimulateRelayFailover(hardenedDef, "ceres");
            Assert.AreEqual(expAfter.Str("worstCaseNodeId", ""), afterFail.WorstCaseNodeId);
            Assert.AreEqual(expAfter.Double("worstPairRetentionPct", -1), afterFail.WorstPairRetentionPct, 0.01);
            Assert.AreEqual(expAfter.Double("worstBandwidthRetentionPct", -1), afterFail.WorstBandwidthRetentionPct, 0.01);
            Assert.AreEqual(expAfter.Int("resilienceScore", -1), afterFail.ResilienceScore);
            Assert.AreEqual(expAfter.Double("ceresBandwidthRetentionPct", -1), afterFail.SelectedScenario.BandwidthRetentionPct, 0.01);
            TacSimHardwareRelayModel.HardenRelayRedundancy(hardenedDef, out int secondAdded, out _);
            Assert.AreEqual(0, secondAdded);

            var svcSeed = JsonNode.Parse(@"{ ""policy"": {}, ""retail"": {}, ""billing"": { ""tariff"": {}, ""governments"": [] } }");
            var spArr = relSec["servicePresets"].AsArray();
            for (int i = 0; i < spArr.Count; i++)
            {
                var sp = spArr[i];
                string spid = sp.Str("id", "");
                var applied = TacSimRelayConductModel.ApplyRelayServicePreset(svcSeed, spid);
                var sla = TacSimRelayConductModel.AuditRelayServiceSla(applied);
                Assert.AreEqual(0, sla.Findings.Count, $"svc={spid} findings");
                Assert.AreEqual(100, sla.SlaScore);
                Assert.AreEqual(sp.Int("burstBytesCap", -1), sla.BurstBytesCap);
                var thr = TacSimRelayConductModel.EstimateRelayDailyThroughput(applied, 100, 1024, 25);
                Assert.AreEqual(sp.Double("dailyRetailRevenueCr", -1), thr.DailyRetailRevenueCr, 0.01);
            }

            // Mining Tool Role Presets, Doc 20 Full-Shift Sortie Optimizer & Resource Table Presets (engine #38)
            var minSec = fx["miningToolPresetsAndShiftYield"];
            var toolSeed = JsonNode.Parse(@"{ ""version"": 1, ""id"": ""tacsim.tool.custom"", ""label"": ""Custom tool"", ""role"": {} }");
            var toolDocs = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            var pidArr = minSec["allPresetIds"].AsArray();
            for (int i = 0; i < pidArr.Count; i++)
            {
                string pid = pidArr[i].AsString("");
                var applied = TacSimResourceToolAuditModel.ApplyMiningToolPreset(toolSeed, pid);
                toolDocs[pid] = applied;
                var aud = TacSimResourceToolAuditModel.AnalyzeToolSortie(applied);
                Assert.AreEqual(0, aud.Findings.Count, $"tool={pid} findings");
            }
            var mscArr = minSec["shiftChecks"].AsArray();
            for (int i = 0; i < mscArr.Count; i++)
            {
                var sc = mscArr[i];
                string pid = sc.Str("presetId", "");
                var sim = TacSimResourceToolAuditModel.SimulateMiningShift(
                    toolDocs[pid],
                    sc.Int("shiftHours", 8),
                    sc.Double("siteDistanceKm", 2.0),
                    sc.Str("richness", "fair"));
                Assert.AreEqual(sc.Bool("reachable", false), sim.Reachable, $"shift={pid} reachable");
                Assert.AreEqual(sc.Int("cyclesPerSortie", -1), sim.CyclesPerSortie);
                Assert.AreEqual(sc.Double("bayTurnaroundMin", -1), sim.BayTurnaroundMin, 0.01);
                Assert.AreEqual(sc.Double("sortieCycleMin", -1), sim.SortieCycleMin, 0.01);
                Assert.AreEqual(sc.Int("sortiesPerShift", -1), sim.SortiesPerShift);
                Assert.AreEqual(sc.Int("totalTonnes", -1), sim.TotalTonnes);
                Assert.AreEqual(sc.Double("tonnesPerHour", -1), sim.TonnesPerHour, 0.01);
                Assert.AreEqual(sc.Int("grossRevenueCr", -1), sim.GrossRevenueCr);
                Assert.AreEqual(sc.Str("limitingFactor", ""), sim.LimitingFactor);
            }
            var resDoc = JsonNode.Parse(@"{ ""version"": 1, ""resources"": [] }");
            var rssArr = minSec["resourceStampSequence"].AsArray();
            for (int i = 0; i < rssArr.Count; i++)
            {
                var rs = rssArr[i];
                resDoc = TacSimResourceToolAuditModel.StampResourcePreset(resDoc, rs.Str("presetId", ""), out string cid, out string ccode);
                Assert.AreEqual(rs.Str("expectedId", ""), cid);
                Assert.AreEqual(rs.Str("expectedCode", ""), ccode);
            }
            var resGoods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "metals", Family = "metals", ReferenceMajor = 200 },
                new StudioGoodEntry { Id = "structural_alloys", Family = "structural_alloys", ReferenceMajor = 400 },
                new StudioGoodEntry { Id = "industrial_parts", Family = "industrial_parts", ReferenceMajor = 400 },
            };
            var resAud = TacSimResourceToolAuditModel.AuditResourceTable(resDoc, resGoods);
            Assert.AreEqual(0, resAud.Findings.Count);
            Assert.AreEqual(4, resAud.CoveredFamilyCount);

            // Goods Catalog Archetype Presets & Mixed-Hold Cube-Out vs Weigh-Out Cargo Planner (engine #39)
            var gSec = fx["goodsPresetsAndHoldPlanner"];
            var gDoc = JsonNode.Parse(@"{ ""version"": 10, ""goods"": [] }");
            var gsArr = gSec["stampSequence"].AsArray();
            for (int i = 0; i < gsArr.Count; i++)
            {
                var gs = gsArr[i];
                gDoc = TacSimGoodsAuditModel.StampGoodPreset(gDoc, gs.Str("presetId", ""), out string cid);
                Assert.AreEqual(gs.Str("expectedId", ""), cid);
            }
            var gAud = TacSimGoodsAuditModel.Audit(gDoc);
            Assert.AreEqual(0, gAud.Findings.Count);
            Assert.AreEqual(100, gAud.EconomyScore);

            var mixDoc = JsonNode.Parse(@"{
                ""version"": 10,
                ""goods"": [
                    { ""id"": ""metals"", ""label"": ""Metals"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 200 },
                    { ""id"": ""volatiles"", ""label"": ""Water ice"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 1400 }, ""reference_major"": 100 },
                    { ""id"": ""structural_alloys"", ""label"": ""Structural alloys"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 300 }, ""reference_major"": 400 },
                    { ""id"": ""instrument_boards"", ""label"": ""Instrument boards"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 2550 }, ""reference_major"": 900 },
                    { ""id"": ""cobalt_ore"", ""label"": ""Cobalt ore"", ""class"": ""trade"", ""stowage"": ""stow.ore"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 600 }, ""reference_major"": 80 }
                ]
            }");
            void AssertHoldPlan(string hullId, JsonNode exp)
            {
                var plan = TacSimGoodsAuditModel.PlanMixedHoldCargo(mixDoc, hullId);
                Assert.AreEqual(exp.Int("eligibleCount", -1), plan.EligibleCount, $"{hullId} eligible");
                Assert.AreEqual(exp.Int("weighOutCount", -1), plan.WeighOutCount);
                Assert.AreEqual(exp.Int("cubeOutCount", -1), plan.CubeOutCount);
                Assert.AreEqual(exp.Str("bestSingleGoodId", ""), plan.BestSingle.GoodId);
                Assert.AreEqual(exp.Int("bestSingleUnits", -1), plan.BestSingle.Units);
                Assert.AreEqual(exp.Long("bestSingleHoldValueCr", -1), plan.BestSingle.HoldValueCr);
                Assert.AreEqual(exp.Double("bestSingleMassFillPct", -1), plan.BestSingle.MassFillPct, 0.01);
                Assert.AreEqual(exp.Double("bestSingleVolumeFillPct", -1), plan.BestSingle.VolumeFillPct, 0.01);
                Assert.AreEqual(exp.Str("coDenseGoodId", ""), plan.BestCoLoad.DenseGoodId);
                Assert.AreEqual(exp.Int("coDenseUnits", -1), plan.BestCoLoad.DenseUnits);
                Assert.AreEqual(exp.Str("coBulkyGoodId", ""), plan.BestCoLoad.BulkyGoodId);
                Assert.AreEqual(exp.Int("coBulkyUnits", -1), plan.BestCoLoad.BulkyUnits);
                Assert.AreEqual(exp.Long("coTotalValueCr", -1), plan.BestCoLoad.TotalValueCr);
                Assert.AreEqual(exp.Double("coMassFillPct", -1), plan.BestCoLoad.MassFillPct, 0.01);
                Assert.AreEqual(exp.Double("coVolumeFillPct", -1), plan.BestCoLoad.VolumeFillPct, 0.01);
                Assert.AreEqual(exp.Long("coValueLiftCr", -1), plan.BestCoLoad.ValueLiftCr);
                Assert.AreEqual(exp.Double("coValueLiftPct", -1), plan.BestCoLoad.ValueLiftPct, 0.01);
            }
            AssertHoldPlan("dray", gSec["drayPlan"]);
            AssertHoldPlan("dray_p", gSec["drayPPlan"]);

            // Shipyard Hull Layup Stamps, Multi-Slipway Queue Scheduler & Resolution Curve Presets (engine #40)
            var hrSec = fx["hullLayupQueueAndResolutionPresets"];
            var hullDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3, ""kind"": ""rules_definition"" }, ""entries"": {} }");
            var hsArr = hrSec["hullStampSequence"].AsArray();
            for (int i = 0; i < hsArr.Count; i++)
            {
                var hs = hsArr[i];
                hullDoc = TacSimHullLayupAuditModel.StampHullLayupPreset(hullDoc, hs.Str("presetId", ""), out string cid);
                Assert.AreEqual(hs.Str("expectedId", ""), cid);
            }
            var hullAud = TacSimHullLayupAuditModel.Audit(hullDoc);
            Assert.AreEqual(0, hullAud.Findings.Count);
            Assert.AreEqual(100, hullAud.HealthScore);

            var expQA = hrSec["queue2Std1Hvy"];
            var qA = TacSimHullLayupAuditModel.ScheduleShipyardQueue(hullDoc, 2, 1);
            Assert.AreEqual(expQA.Int("totalHulls", -1), qA.TotalHulls);
            Assert.AreEqual(expQA.Int("standardHulls", -1), qA.StandardHulls);
            Assert.AreEqual(expQA.Int("heavyHulls", -1), qA.HeavyHulls);
            Assert.AreEqual(expQA.Int("standardMakespanHours", -1), qA.StandardMakespanHours);
            Assert.AreEqual(expQA.Double("standardMakespanDays", -1), qA.StandardMakespanDays, 0.01);
            Assert.AreEqual(expQA.Int("heavyMakespanHours", -1), qA.HeavyMakespanHours);
            Assert.AreEqual(expQA.Double("heavyMakespanDays", -1), qA.HeavyMakespanDays, 0.01);
            Assert.AreEqual(expQA.Int("fleetMakespanHours", -1), qA.FleetMakespanHours);
            Assert.AreEqual(expQA.Double("fleetMakespanDays", -1), qA.FleetMakespanDays, 0.01);
            Assert.AreEqual(expQA.Str("bottleneckTier", ""), qA.BottleneckTier);
            Assert.AreEqual(expQA.Int("totalAlloysT", -1), qA.TotalAlloysT);
            Assert.AreEqual(expQA.Int("totalFittingsT", -1), qA.TotalFittingsT);

            var expQB = hrSec["queue1Std2Hvy"];
            var qB = TacSimHullLayupAuditModel.ScheduleShipyardQueue(hullDoc, 1, 2);
            Assert.AreEqual(expQB.Int("standardMakespanHours", -1), qB.StandardMakespanHours);
            Assert.AreEqual(expQB.Double("standardMakespanDays", -1), qB.StandardMakespanDays, 0.01);
            Assert.AreEqual(expQB.Int("heavyMakespanHours", -1), qB.HeavyMakespanHours);
            Assert.AreEqual(expQB.Double("heavyMakespanDays", -1), qB.HeavyMakespanDays, 0.01);
            Assert.AreEqual(expQB.Int("fleetMakespanHours", -1), qB.FleetMakespanHours);
            Assert.AreEqual(expQB.Double("fleetMakespanDays", -1), qB.FleetMakespanDays, 0.01);
            Assert.AreEqual(expQB.Str("bottleneckTier", ""), qB.BottleneckTier);

            var resSeed = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.resolution"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": { ""r"": { ""kind"": ""resolution"", ""def"": {} } } }");
            var rpArr = hrSec["resolutionPresets"].AsArray();
            for (int i = 0; i < rpArr.Count; i++)
            {
                var rp = rpArr[i];
                string rpid = rp.Str("id", "");
                var applied = TacSimBallisticsPowerModel.ApplyResolutionCurvePreset(resSeed, "r", rpid);
                var res = TacSimBallisticsPowerModel.AnalyzeResolution(applied["entries"]["r"]["def"]);
                Assert.AreEqual(0, res.Warnings.Count, $"res={rpid} warnings");
                Assert.AreEqual(rp.Int("pMin", -1), res.PMin);
                Assert.AreEqual(rp.Int("pMax", -1), res.PMax);
                var refs = TacSimBallisticsPowerModel.EvaluateReferenceEngagements(res);
                Assert.AreEqual(rp.Double("tank1KmHitPct", -1), refs[1].HitChancePct, 0.01);
                Assert.AreEqual(rp.Double("tank2KmHitPct", -1), refs[2].HitChancePct, 0.01);
            }

            // Governed Hardware Presets, Monthly Fab Simulator, Recipe & Conduct Presets (engine #41)
            var ghSec = fx["governedHardwareAndConductPresets"];
            var hwGoods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "instrument_boards", Family = "electronics", Stowage = "stow.bulk", ReferenceMajor = 900 },
                new StudioGoodEntry { Id = "strategic_ore", Family = "strategic_elements", Stowage = "stow.ore", ReferenceMajor = 600 },
            };
            var hwSeed = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.hardware"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": { ""tacsim.hardware.catalogue"": { ""kind"": ""hardware_catalogue"", ""def"": {} }, ""tacsim.hardware.recipe"": { ""kind"": ""hardware_recipe"", ""def"": {} } } }");
            var hpArr = ghSec["hardwarePresets"].AsArray();
            for (int i = 0; i < hpArr.Count; i++)
            {
                var hp = hpArr[i];
                string hpid = hp.Str("id", "");
                int utilPct = hp.Int("utilPct", 100);
                var applied = TacSimHardwareRelayModel.ApplyGovernedHardwarePreset(hwSeed, "tacsim.hardware.catalogue", hpid);
                var def = applied["entries"]["tacsim.hardware.catalogue"]["def"];
                var hw = TacSimHardwareRelayModel.AnalyzeGovernedHardware(def, hwGoods);
                Assert.AreEqual(0, hw.Warnings.Count, $"hw={hpid} warnings");
                var fab = TacSimHardwareRelayModel.SimulateGovernedFabMonth(def, hwGoods, utilPct);
                Assert.AreEqual(hp.Int("totalDiesProduced", -1), fab.TotalDiesProduced);
                Assert.AreEqual(hp.Int("fullLancesOutfitted", -1), fab.FullLancesOutfitted);
                Assert.AreEqual(hp.Double("grossRevenueCr", -1), fab.GrossRevenueCr, 0.01);
                Assert.AreEqual(hp.Double("materialSpendCr", -1), fab.MaterialSpendCr, 0.01);
                Assert.AreEqual(hp.Double("integrationFeesCr", -1), fab.IntegrationFeesCr, 0.01);
                Assert.AreEqual(hp.Double("netFabProfitCr", -1), fab.NetFabProfitCr, 0.01);
                Assert.AreEqual(hp.Double("blendedMarginPct", -1), fab.BlendedMarginPct, 0.01);
                int boardsU = 0, oreU = 0;
                for (int f = 0; f < fab.Feedstock.Count; f++)
                {
                    if (fab.Feedstock[f].Good == "instrument_boards") boardsU = fab.Feedstock[f].TotalUnits;
                    if (fab.Feedstock[f].Good == "strategic_ore") oreU = fab.Feedstock[f].TotalUnits;
                }
                Assert.AreEqual(hp.Int("boardsUnits", -1), boardsU);
                Assert.AreEqual(hp.Int("oreUnits", -1), oreU);
            }

            var hrpArr = ghSec["recipePresets"].AsArray();
            for (int i = 0; i < hrpArr.Count; i++)
            {
                var hrp = hrpArr[i];
                string hrpid = hrp.Str("id", "");
                var applied = TacSimHardwareRelayModel.ApplyHardwareRecipePreset(hwSeed, "tacsim.hardware.recipe", hrpid);
                var hr = TacSimHardwareRelayModel.AnalyzeHardwareRecipe(applied["entries"]["tacsim.hardware.recipe"]["def"]);
                Assert.AreEqual(0, hr.Warnings.Count, $"hr={hrpid} warnings");
                Assert.AreEqual(hrp.Str("process", ""), hr.Process);
                var expWu = hrp["workUnits"].AsArray();
                Assert.AreEqual(expWu[0].AsLong(), hr.WorkUnits[0]);
                Assert.AreEqual(expWu[1].AsLong(), hr.WorkUnits[1]);
                Assert.AreEqual(expWu[2].AsLong(), hr.WorkUnits[2]);
                Assert.AreEqual(hrp.Double("scaleClass2", -1), hr.ScaleClass2, 0.01);
                Assert.AreEqual(hrp.Double("scaleClass3", -1), hr.ScaleClass3, 0.01);
            }

            var conductCatalog = ContentStudioCatalog.Empty();
            conductCatalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", Label = "Line tank" });
            conductCatalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk1", Label = "Heavy tank" });
            conductCatalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.conduct_carrier", Label = "Conduct carrier" });
            var gMetals = new StudioGoodEntry { Id = "metals", Stowage = "stow.bulk", ReferenceMajor = 200 };
            gMetals.Measures["si.mass_kg"] = 1000; gMetals.Measures["si.volume_l"] = 400;
            var gAlloys = new StudioGoodEntry { Id = "structural_alloys", Stowage = "stow.bulk", ReferenceMajor = 400 };
            gAlloys.Measures["si.mass_kg"] = 1000; gAlloys.Measures["si.volume_l"] = 300;
            var gParts = new StudioGoodEntry { Id = "industrial_parts", Stowage = "stow.bulk", ReferenceMajor = 400 };
            gParts.Measures["si.mass_kg"] = 1000; gParts.Measures["si.volume_l"] = 2300;
            conductCatalog.Goods.Add(gMetals);
            conductCatalog.Goods.Add(gAlloys);
            conductCatalog.Goods.Add(gParts);
            var conductSeed = JsonNode.Parse(@"{ ""format"": 1, ""name"": ""safe_conduct.ground.v1"", ""ground"": ""tacsim.arena.proving_ground"" }");
            {
                var cp = ghSec["standardConvoy"];
                var applied = TacSimRelayConductModel.ApplyStandardConvoy(conductSeed);
                var rep = TacSimRelayConductModel.AnalyzeProvingConduct(applied);
                var aud = TacSimRelayConductModel.AuditProvingConduct(applied, conductCatalog);
                Assert.AreEqual(0, rep.Warnings.Count);
                Assert.AreEqual(0, aud.Findings.Count);
                Assert.AreEqual(cp.Int("conductScore", -1), aud.ConductScore);
                Assert.AreEqual(cp.Int("escortCount", -1), rep.EscortCount);
                Assert.AreEqual(cp.Int("transitCount", -1), rep.TransitCount);
                Assert.AreEqual(cp.Int("seedCount", -1), rep.SeedCount);
                Assert.AreEqual(cp.Int("maximumS", -1), rep.MaximumS);
            }

            // Space Picket Engagement Presets, Weapon-Range Intercept Simulator & Doctrine Manifest Class Presets (engine #42)
            var pmSec = fx["picketEngagementAndManifestClassPresets"];
            string hex64 = new string('a', 64);
            var picketSeed = JsonNode.Parse($@"{{
                ""corvette"": {{ ""commander"": ""Picket"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""p"", ""doctrine_sha256"": ""{hex64}"", ""pos_m"": [0,0,0], ""vel_mmps"": [0,0,0] }},
                ""raider"": {{ ""commander"": ""Raider"", ""unit"": ""tacsim.unit.raider_heavy"", ""doctrine"": ""r"", ""doctrine_sha256"": ""{hex64}"", ""pos_m"": [100000,0,0], ""vel_mmps"": [0,0,0] }},
                ""interdictor"": {{ ""commander"": ""Interdictor"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""i"", ""doctrine_sha256"": ""{hex64}"", ""pos_m"": [50000,0,0], ""vel_mmps"": [0,0,0] }},
                ""drone"": {{ ""doctrine"": ""d"", ""doctrine_sha256"": ""{hex64}"" }}
            }}");
            var ppArr = pmSec["picketPresets"].AsArray();
            for (int i = 0; i < ppArr.Count; i++)
            {
                var pp = ppArr[i];
                string ppid = pp.Str("id", "");
                var applied = TacSimEncounterStudioModel.ApplyPicketEngagementPreset(picketSeed, ppid);
                var aud = TacSimEncounterStudioModel.AuditPicketCast(applied);
                Assert.AreEqual(0, aud.Findings.Count, $"picket={ppid} findings");
                var sim = TacSimEncounterStudioModel.SimulatePicketEngagement(applied, "raider");
                Assert.AreEqual(pp.Double("initialRangeKm", -1), sim.InitialRangeKm, 0.01);
                Assert.AreEqual(pp.Double("closingSpeedMs", -1), sim.ClosingSpeedMs, 0.01);
                Assert.AreEqual(pp.Double("closestApproachKm", -1), sim.ClosestApproachKm, 0.01);
                Assert.AreEqual(pp.Int("timeToClosestApproachS", -1), sim.TimeToClosestApproachS);
                Assert.AreEqual(pp.Double("timeToTorpedoS", -99), sim.TimeToTorpedoS, 0.01);
                Assert.AreEqual(pp.Double("timeToLaserS", -99), sim.TimeToLaserS, 0.01);
                Assert.AreEqual(pp.Double("timeToPdS", -99), sim.TimeToPdS, 0.01);
                Assert.AreEqual(pp.Str("verdict", ""), sim.Verdict);
            }

            var torpDoc = JsonNode.Parse(@"{ ""corvette"": { ""pos_m"": [0,0,0], ""vel_mmps"": [0,0,0] }, ""raider"": { ""pos_m"": [300000,200000,0], ""vel_mmps"": [-50000,0,0] } }");
            var torpSim = TacSimEncounterStudioModel.SimulatePicketEngagement(torpDoc, "raider");
            var expTorp = pmSec["torpedoDuelCheck"];
            Assert.AreEqual(expTorp.Double("initialRangeKm", -1), torpSim.InitialRangeKm, 0.01);
            Assert.AreEqual(expTorp.Double("closingSpeedMs", -1), torpSim.ClosingSpeedMs, 0.01);
            Assert.AreEqual(expTorp.Double("closestApproachKm", -1), torpSim.ClosestApproachKm, 0.01);
            Assert.AreEqual(expTorp.Int("timeToClosestApproachS", -1), torpSim.TimeToClosestApproachS);
            Assert.AreEqual(expTorp.Double("timeToTorpedoS", -99), torpSim.TimeToTorpedoS, 0.01);
            Assert.AreEqual(expTorp.Double("timeToLaserS", -99), torpSim.TimeToLaserS, 0.01);
            Assert.AreEqual(expTorp.Double("timeToPdS", -99), torpSim.TimeToPdS, 0.01);
            Assert.AreEqual(expTorp.Str("verdict", ""), torpSim.Verdict);

            var noIntDoc = JsonNode.Parse(@"{ ""corvette"": { ""pos_m"": [0,0,0], ""vel_mmps"": [0,0,0] }, ""raider"": { ""pos_m"": [300000,0,0], ""vel_mmps"": [20000,0,0] } }");
            var noIntSim = TacSimEncounterStudioModel.SimulatePicketEngagement(noIntDoc, "raider");
            var expNoInt = pmSec["noInterceptCheck"];
            Assert.AreEqual(expNoInt.Double("initialRangeKm", -1), noIntSim.InitialRangeKm, 0.01);
            Assert.AreEqual(expNoInt.Double("closingSpeedMs", -1), noIntSim.ClosingSpeedMs, 0.01);
            Assert.AreEqual(expNoInt.Double("closestApproachKm", -1), noIntSim.ClosestApproachKm, 0.01);
            Assert.AreEqual(expNoInt.Int("timeToClosestApproachS", -1), noIntSim.TimeToClosestApproachS);
            Assert.AreEqual(expNoInt.Str("verdict", ""), noIntSim.Verdict);

            // Unit Multi-Range Duel Sweep & Budget-Conserving Armor Allocation Profiles (engine #43)
            var urSec = fx["unitRangeSweepAndArmorProfiles"];
            var tankSeed = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 4, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.unit.line_tank"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Line Tank"", ""class"": ""armour"",
                            ""sections"": [{
                                ""id"": ""hull"",
                                ""facets"": [
                                    { ""id"": ""front"", ""armor"": 400 },
                                    { ""id"": ""left"", ""armor"": 250 },
                                    { ""id"": ""right"", ""armor"": 250 },
                                    { ""id"": ""rear"", ""armor"": 150 },
                                    { ""id"": ""top"", ""armor"": 100 }
                                ],
                                ""internals"": 200
                            }],
                            ""components"": [
                                { ""id"": ""cannon"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.cannon_105"" } },
                                { ""id"": ""coax"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.mg_coax"" } }
                            ],
                            ""silhouettes"": [
                                { ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240 },
                                { ""band"": ""left"", ""width_cm"": 700, ""height_cm"": 240 }
                            ]
                        }
                    }
                }
            }");

            JsonNode frontalDoc = tankSeed;
            var apArr = urSec["armorProfiles"].AsArray();
            for (int i = 0; i < apArr.Count; i++)
            {
                var ap = apArr[i];
                string apid = ap.Str("id", "");
                var red = TacSimUnitDesignerModel.ApplyArmorDistributionProfile(tankSeed, apid);
                if (apid == "frontal_assault") frontalDoc = red;
                var model = TacSimUnitDesignerModel.Parse(red);
                var hull = model.Sections[0];
                Assert.AreEqual(ap.Int("total", -1), hull.TotalArmor, $"profile={apid} total");
                int fArm = 0, lArm = 0, rArm = 0, bArm = 0, tArm = 0;
                for (int j = 0; j < hull.Facets.Count; j++)
                {
                    if (hull.Facets[j].Id == "front") fArm = hull.Facets[j].Armor;
                    if (hull.Facets[j].Id == "left") lArm = hull.Facets[j].Armor;
                    if (hull.Facets[j].Id == "right") rArm = hull.Facets[j].Armor;
                    if (hull.Facets[j].Id == "rear") bArm = hull.Facets[j].Armor;
                    if (hull.Facets[j].Id == "top") tArm = hull.Facets[j].Armor;
                }
                Assert.AreEqual(ap.Int("front", -1), fArm);
                Assert.AreEqual(ap.Int("left", -1), lArm);
                Assert.AreEqual(ap.Int("right", -1), rArm);
                Assert.AreEqual(ap.Int("rear", -1), bArm);
                Assert.AreEqual(ap.Int("top", -1), tArm);
            }

            var swBefore = TacSimCombatDuelModel.SweepDuelAcrossRanges(TacSimUnitDesignerModel.Parse(tankSeed), "line_tank", "front");
            var expSwBefore = urSec["sweepBeforeFrontal"];
            Assert.AreEqual(expSwBefore.Int("engagedRangeCount", -1), swBefore.EngagedRangeCount);
            Assert.AreEqual(expSwBefore.Int("favorableRangeCount", -1), swBefore.FavorableRangeCount);
            Assert.AreEqual(expSwBefore.Double("bestTtkRangeM", -1), swBefore.BestTtkRangeM, 0.01);
            Assert.AreEqual(expSwBefore.Double("bestTtkS", -1), swBefore.BestTtkS.Value, 0.01);
            Assert.AreEqual(expSwBefore.Double("optimalStandOffRangeM", -1), swBefore.OptimalStandOffRangeM, 0.01);
            Assert.AreEqual(expSwBefore.Double("maxEffectiveRangeM", -1), swBefore.MaxEffectiveRangeM, 0.01);
            Assert.AreEqual(expSwBefore.Str("envelopeVerdict", ""), swBefore.EnvelopeVerdict);
            Assert.AreEqual(expSwBefore.Double("row250MarginS", -999), swBefore.Rows[0].SurvivabilityMarginS.Value, 0.01);
            Assert.AreEqual(expSwBefore.Double("row1000TtkS", -999), swBefore.Rows[2].TimeToKillS.Value, 0.01);

            var swAfter = TacSimCombatDuelModel.SweepDuelAcrossRanges(TacSimUnitDesignerModel.Parse(frontalDoc), "line_tank", "front");
            var expSwAfter = urSec["sweepAfterFrontal"];
            Assert.AreEqual(expSwAfter.Int("engagedRangeCount", -1), swAfter.EngagedRangeCount);
            Assert.AreEqual(expSwAfter.Int("favorableRangeCount", -1), swAfter.FavorableRangeCount);
            Assert.AreEqual(expSwAfter.Double("bestTtkRangeM", -1), swAfter.BestTtkRangeM, 0.01);
            Assert.AreEqual(expSwAfter.Double("bestTtkS", -1), swAfter.BestTtkS.Value, 0.01);
            Assert.AreEqual(expSwAfter.Double("optimalStandOffRangeM", -1), swAfter.OptimalStandOffRangeM, 0.01);
            Assert.AreEqual(expSwAfter.Double("maxEffectiveRangeM", -1), swAfter.MaxEffectiveRangeM, 0.01);
            Assert.AreEqual(expSwAfter.Str("envelopeVerdict", ""), swAfter.EnvelopeVerdict);
            Assert.AreEqual(expSwAfter.Double("row250MarginS", -999), swAfter.Rows[0].SurvivabilityMarginS.Value, 0.01);
            Assert.AreEqual(expSwAfter.Double("row500MarginS", -999), swAfter.Rows[1].SurvivabilityMarginS.Value, 0.01);

            var heavyAcDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.heavy_ac"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.unit.heavy_ac"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Heavy AC"", ""class"": ""armour"",
                            ""sections"": [{ ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 700 }, { ""id"": ""left"", ""armor"": 400 }, { ""id"": ""right"", ""armor"": 400 }], ""internals"": 320 }],
                            ""components"": [
                                { ""id"": ""ac_l"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.autocannon_30"" } },
                                { ""id"": ""ac_r"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.autocannon_30"" } }
                            ],
                            ""silhouettes"": [{ ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240 }]
                        }
                    }
                }
            }");
            var swHeavy = TacSimCombatDuelModel.SweepDuelAcrossRanges(TacSimUnitDesignerModel.Parse(heavyAcDoc), "line_tank", "front");
            var expHeavy = urSec["sweepHeavyTwinAc"];
            Assert.AreEqual(expHeavy.Int("engagedRangeCount", -1), swHeavy.EngagedRangeCount);
            Assert.AreEqual(expHeavy.Int("favorableRangeCount", -1), swHeavy.FavorableRangeCount);
            Assert.AreEqual(expHeavy.Double("bestTtkRangeM", -1), swHeavy.BestTtkRangeM, 0.01);
            Assert.AreEqual(expHeavy.Double("bestTtkS", -1), swHeavy.BestTtkS.Value, 0.01);
            Assert.AreEqual(expHeavy.Double("optimalStandOffRangeM", -1), swHeavy.OptimalStandOffRangeM, 0.01);
            Assert.AreEqual(expHeavy.Double("maxEffectiveRangeM", -1), swHeavy.MaxEffectiveRangeM, 0.01);
            Assert.AreEqual(expHeavy.Str("envelopeVerdict", ""), swHeavy.EnvelopeVerdict);
            Assert.AreEqual(expHeavy.Double("row1000MarginS", -999), swHeavy.Rows[2].SurvivabilityMarginS.Value, 0.01);
            Assert.AreEqual(expHeavy.Double("row1500MarginS", -999), swHeavy.Rows[3].SurvivabilityMarginS ?? -999, 0.01);

            // Station Emergency Evacuation & Airlock Bottleneck Simulator (engine #44)
            {
                var evSec = fx["stationEvacuationAndBottlenecks"];
                var evacStationDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.evac_test"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""structure.hub"": {
                            ""kind"": ""structure"",
                            ""def"": {
                                ""name"": ""Evac Hub"",
                                ""floors"": [
                                    { ""index"": 0, ""name"": ""Dock Deck"", ""z_offset_m"": 0, ""height_m"": 4.5 },
                                    { ""index"": 1, ""name"": ""Ops Deck"", ""z_offset_m"": 4.5, ""height_m"": 4.5 }
                                ]
                            }
                        },
                        ""room.airlock"": { ""kind"": ""room"", ""def"": { ""name"": ""Docking Airlock"", ""kind"": ""indoor"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0,0],[10,10]] } } },
                        ""room.concourse"": { ""kind"": ""room"", ""def"": { ""name"": ""Central Concourse"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[20,0],[30,10]] } } },
                        ""room.market"": { ""kind"": ""room"", ""def"": { ""name"": ""Market Hall"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[40,0],[50,10]] } } },
                        ""room.clinic"": { ""kind"": ""room"", ""def"": { ""name"": ""Med Bay"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[20,20],[30,30]] } } },
                        ""room.vault"": { ""kind"": ""room"", ""def"": { ""name"": ""Isolated Vault"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[60,0],[70,10]] } } },
                        ""room.ops"": { ""kind"": ""room"", ""def"": { ""name"": ""Operations Deck"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[20,0],[30,10]] } } },
                        ""exit.e1"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.airlock"", ""to"": ""room.concourse"", ""names"": [""east"",""west""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.e2"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.concourse"", ""to"": ""room.market"", ""names"": [""east"",""west""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.e3"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.concourse"", ""to"": ""room.clinic"", ""names"": [""north"",""south""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.e4"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.concourse"", ""to"": ""room.ops"", ""names"": [""up"",""down""], ""portal"": { ""mode"": ""stair"" } } }
                    }
                }");
                var evBefore = TacSimStationWalkabilityModel.AnalyzeEvacuation(TacSimStationLayoutModel.ParseBlueprint(evacStationDoc));
                var expB = evSec["beforeEscape"];
                Assert.AreEqual(expB.Int("publicRoomCount", -1), evBefore.PublicRoomCount);
                Assert.AreEqual(expB.Int("evacuableCount", -1), evBefore.EvacuableCount);
                Assert.AreEqual(expB.Int("trappedCount", -1), evBefore.TrappedRoomIds.Count);
                Assert.AreEqual(expB.Str("priorityFixRoomId", ""), evBefore.PriorityFixRoomId);
                Assert.AreEqual(expB.Str("worstEvacuableRoomId", ""), evBefore.WorstEvacuableRoomId);
                Assert.AreEqual(expB.Double("maxEvacuationS", -1), evBefore.MaxEvacuationS, 0.01);
                Assert.AreEqual(expB.Double("averageEvacuationS", -1), evBefore.AverageEvacuationS, 0.01);
                Assert.AreEqual(expB.Str("bottleneckRoomId", ""), evBefore.BottleneckRoomId);
                Assert.AreEqual(expB.Int("bottleneckTrafficCount", -1), evBefore.BottleneckTrafficCount);
                Assert.AreEqual(expB.Double("bottleneckSharePct", -1), evBefore.BottleneckSharePct, 0.01);
                Assert.AreEqual(expB.Int("safetyScore", -1), evBefore.SafetyScore);

                var escapedDoc = TacSimStationWalkabilityModel.AddEmergencyBulkheadEscape(
                    evacStationDoc, out string exitId, out string srcId, out string dstId);
                Assert.IsFalse(string.IsNullOrEmpty(exitId));
                Assert.AreEqual("room.vault", srcId);
                Assert.AreEqual("room.airlock", dstId);

                var evAfter = TacSimStationWalkabilityModel.AnalyzeEvacuation(TacSimStationLayoutModel.ParseBlueprint(escapedDoc));
                var expA = evSec["afterEscape"];
                Assert.AreEqual(expA.Int("publicRoomCount", -1), evAfter.PublicRoomCount);
                Assert.AreEqual(expA.Int("evacuableCount", -1), evAfter.EvacuableCount);
                Assert.AreEqual(expA.Int("trappedCount", -1), evAfter.TrappedRoomIds.Count);
                Assert.AreEqual(expA.Str("worstEvacuableRoomId", ""), evAfter.WorstEvacuableRoomId);
                Assert.AreEqual(expA.Double("maxEvacuationS", -1), evAfter.MaxEvacuationS, 0.01);
                Assert.AreEqual(expA.Double("averageEvacuationS", -1), evAfter.AverageEvacuationS, 0.01);
                Assert.AreEqual(expA.Str("bottleneckRoomId", ""), evAfter.BottleneckRoomId);
                Assert.AreEqual(expA.Int("bottleneckTrafficCount", -1), evAfter.BottleneckTrafficCount);
                Assert.AreEqual(expA.Double("bottleneckSharePct", -1), evAfter.BottleneckSharePct, 0.01);
                Assert.AreEqual(expA.Int("safetyScore", -1), evAfter.SafetyScore);
            }

            // Sprite Material Livery Presets & 8-Facing Consistency Auditor + Auto-Animator (engine #45)
            {
                var slSec = fx["spriteLiveryAndFacingConsistency"];
                var liveryArr = slSec["liverySchemes"].AsArray();
                for (int i = 0; i < liveryArr.Count; i++)
                {
                    var ls = liveryArr[i];
                    var s = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon_105");
                    int changed = TacSimSpriteSheetModel.ApplyMaterialLivery(s, ls.Str("id", ""));
                    Assert.AreEqual(ls.Int("changedEntries", -1), changed, $"livery={ls.Str("id", "")} changed");
                    var cr = TacSimSpriteSheetModel.AnalyzeContrast(s);
                    Assert.AreEqual(ls.Int("teamPixelPct", -1), cr.TeamPixelPct, $"livery={ls.Str("id", "")} teamPct");
                    Assert.AreEqual(ls.Int("contrastScore", -1), cr.ContrastScore, $"livery={ls.Str("id", "")} contrast");
                }
                var parade = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon_105");
                TacSimSpriteSheetModel.ApplyMaterialLivery(parade, "faction_parade");
                int restoredChanged = TacSimSpriteSheetModel.ApplyMaterialLivery(parade, "standard_hull");
                Assert.AreEqual(slSec.Int("restoreStandardChangedEntries", -1), restoredChanged);
                Assert.AreEqual(slSec.Int("restoreStandardTeamPixelPct", -1), TacSimSpriteSheetModel.AnalyzeContrast(parade).TeamPixelPct);

                var veh = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon_105");
                var aud3 = TacSimSpriteSheetModel.AuditFacingConsistency(veh);
                var exp3 = slSec["starterThreeFacing"];
                Assert.AreEqual(exp3.Int("authoredFacingCount", -1), aud3.AuthoredFacingCount);
                Assert.AreEqual(exp3.Bool("hasAllEightFacings", true), aud3.HasAllEightFacings);
                Assert.AreEqual(exp3.Bool("hasWreckFrames", false), aud3.HasWreckFrames);
                Assert.AreEqual(exp3.Int("frontFilledPixels", -1), aud3.FrontFilledPixels);
                Assert.AreEqual(exp3.Int("minFacingPixels", -1), aud3.MinFacingPixels);
                Assert.AreEqual(exp3.Int("maxFacingPixels", -1), aud3.MaxFacingPixels);
                Assert.AreEqual(exp3.Int("scaleDriftPct", -1), aud3.ScaleDriftPct);
                Assert.AreEqual(exp3.Int("totalMuzzleCount", -1), aud3.TotalMuzzleCount);
                Assert.AreEqual(exp3.Int("staticCount", -1), aud3.StaticAnimationFacings.Count);
                Assert.AreEqual(exp3.Int("consistencyScore", -1), aud3.ConsistencyScore);
                Assert.AreEqual(exp3["findingCodes"].AsArray().Count, aud3.Findings.Count);
                Assert.AreEqual(exp3["findingCodes"].AsArray()[0].AsString(""), aud3.Findings[0].Code);

                TacSimSpriteSheetModel.UpgradeToEightFacings(veh);
                var aud8 = TacSimSpriteSheetModel.AuditFacingConsistency(veh);
                var exp8 = slSec["upgradedEightFacing"];
                Assert.AreEqual(exp8.Int("authoredFacingCount", -1), aud8.AuthoredFacingCount);
                Assert.AreEqual(exp8.Bool("hasAllEightFacings", false), aud8.HasAllEightFacings);
                Assert.AreEqual(exp8.Int("scaleDriftPct", -1), aud8.ScaleDriftPct);
                Assert.AreEqual(exp8.Int("totalMuzzleCount", -1), aud8.TotalMuzzleCount);
                Assert.AreEqual(exp8.Int("staticCount", -1), aud8.StaticAnimationFacings.Count);
                Assert.AreEqual(exp8.Int("consistencyScore", -1), aud8.ConsistencyScore);

                var frontFacing = veh.Facings["front"];
                frontFacing.Moving.Clear();
                frontFacing.Moving.Add(new List<string>(frontFacing.Still));
                frontFacing.Moving.Add(new List<string>(frontFacing.Still));

                var audStatic = TacSimSpriteSheetModel.AuditFacingConsistency(veh);
                var expSt = slSec["withStaticFront"];
                Assert.AreEqual(expSt.Int("staticCount", -1), audStatic.StaticAnimationFacings.Count);
                Assert.AreEqual(expSt.Int("consistencyScore", -1), audStatic.ConsistencyScore);
                Assert.AreEqual(expSt["findingCodes"].AsArray()[0].AsString(""), audStatic.Findings[0].Code);

                int animPx = TacSimSpriteSheetModel.AutoAnimateStaticFacings(veh, out int animFacings);
                var expFx = slSec["afterAutoAnimate"];
                Assert.AreEqual(expFx.Int("animatedFacingsCount", -1), animFacings);
                Assert.AreEqual(expFx.Int("modifiedPixels", -1), animPx);
                var audFixed = TacSimSpriteSheetModel.AuditFacingConsistency(veh);
                Assert.AreEqual(expFx.Int("staticCount", -1), audFixed.StaticAnimationFacings.Count);
                Assert.AreEqual(expFx.Int("consistencyScore", -1), audFixed.ConsistencyScore);
                Assert.AreEqual(expFx.Int("frontAnimatedPixelDelta", -1), audFixed.Facings[0].AnimatedPixelDelta);
            }

            // Workspace PR Domain Impact Matrix, Cross-Pack Companion Checks & Auto-Remediation Plan (engine #46)
            {
                var prImpSec = fx["prReleaseImpactAndRemediation"];
                var stFile = new StagedContentFile
                {
                    Id = "neighborhood.ceres_freeport",
                    RepoPath = "atlas/neighborhood.ceres_freeport.json",
                    BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""requires"": [] }, ""entries"": { ""room.a"": { ""def"": { ""name"": ""Old"" } } } }",
                    CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 5, ""requires"": [] }, ""entries"": { ""room.a"": { ""def"": { ""name"": ""New"" } } } }"),
                    IsChecked = true,
                    Digest = "aaa111",
                    LatchedVersion = 4,
                    PreserveHistorical = false,
                };
                var unitFile = new StagedContentFile
                {
                    Id = "tacsim.pack.scout_new",
                    RepoPath = "units/scout_new.json",
                    CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.scout_new"", ""version"": 1, ""requires"": [{ ""id"": ""neighborhood.ceres_freeport"", ""version"": 4 }] }, ""entries"": { ""tacsim.unit.scout_new"": { ""def"": { ""label"": ""Scout"" } } } }"),
                    IsChecked = false,
                };
                var noopFile = new StagedContentFile
                {
                    Id = "tacsim.quest.noop",
                    RepoPath = "quests/noop.json",
                    BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.quest.noop"", ""version"": 1 }, ""entries"": {} }",
                    CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.quest.noop"", ""version"": 1 }, ""entries"": {} }"),
                    IsChecked = true,
                    Digest = "bbb222",
                };
                var mindFile = new StagedContentFile
                {
                    Id = "minds/patrol.rhai",
                    RepoPath = "minds/patrol.rhai",
                    CurrentDoc = JsonNode.Parse(@"{ ""kind"": ""mind_script"", ""source"": ""fn think() { }\n"" }"),
                    IsChecked = true,
                    Digest = "ccc333",
                };

                var impBefore = TacSimPrReadinessModel.AnalyzeReleaseImpact(
                    new List<StagedContentFile> { stFile, unitFile, noopFile, mindFile });
                var expBef = prImpSec["beforeAutoFix"];
                var expDoms = expBef["domains"].AsArray();
                Assert.AreEqual(expDoms.Count, impBefore.Domains.Count);
                for (int i = 0; i < expDoms.Count; i++)
                {
                    Assert.AreEqual(expDoms[i].Str("domain", ""), impBefore.Domains[i].Domain);
                    Assert.AreEqual(expDoms[i].Int("fileCount", -1), impBefore.Domains[i].FileCount);
                    Assert.AreEqual(expDoms[i].Int("newFileCount", -1), impBefore.Domains[i].NewFileCount);
                    Assert.AreEqual(expDoms[i].Int("highRiskCount", -1), impBefore.Domains[i].HighRiskCount);
                }
                var expComp = expBef["companionWarningCodes"].AsArray();
                Assert.AreEqual(expComp.Count, impBefore.CompanionWarnings.Count);
                for (int i = 0; i < expComp.Count; i++)
                    Assert.AreEqual(expComp[i].AsString(""), impBefore.CompanionWarnings[i].Code);

                var expCmds = expBef["recommendedCommands"].AsArray();
                Assert.AreEqual(expCmds.Count, impBefore.RecommendedCommands.Count);
                for (int i = 0; i < expCmds.Count; i++)
                    Assert.AreEqual(expCmds[i].AsString(""), impBefore.RecommendedCommands[i]);

                var expSteps = expBef["remediationActionIds"].AsArray();
                Assert.AreEqual(expSteps.Count, impBefore.RemediationSteps.Count);
                for (int i = 0; i < expSteps.Count; i++)
                    Assert.AreEqual(expSteps[i].AsString(""), impBefore.RemediationSteps[i].ActionId);

                Assert.AreEqual(expBef.Int("blockerStepCount", -1), impBefore.BlockerStepCount);
                Assert.AreEqual(expBef.Int("autoFixableStepCount", -1), impBefore.AutoFixableStepCount);
                Assert.AreEqual(expBef["latchedMissingSnapshotIds"].AsArray()[0].AsString(""), impBefore.LatchedMissingSnapshotIds[0]);
                Assert.IsTrue(TacSimPrReadinessModel.ComposeVerificationMarkdown(impBefore).Contains("cargo test -p tacsim --test domain_arena definitions"));

                stFile.PreserveHistorical = true;
                unitFile.CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.scout_new"", ""version"": 1, ""requires"": [{ ""id"": ""neighborhood.ceres_freeport"", ""version"": 5 }] }, ""entries"": { ""tacsim.unit.scout_new"": { ""def"": { ""label"": ""Scout"" } } } }");
                unitFile.IsChecked = true;
                unitFile.Digest = "ddd444";
                var cleanImpPf = new ContentPrPreflightResponse
                {
                    Ok = true,
                    BaseBranch = "main",
                    BaseSha = "abc1234",
                    HasConflicts = false,
                    HasErrors = false,
                };
                var impAfter = TacSimPrReadinessModel.AnalyzeReleaseImpact(
                    new List<StagedContentFile> { stFile, unitFile, mindFile }, null, null, cleanImpPf);
                var expAft = prImpSec["afterRemediation"];
                var expDomNames = expAft["domainNames"].AsArray();
                Assert.AreEqual(expDomNames.Count, impAfter.Domains.Count);
                for (int i = 0; i < expDomNames.Count; i++)
                    Assert.AreEqual(expDomNames[i].AsString(""), impAfter.Domains[i].Domain);
                var expAftComp = expAft["companionWarningCodes"].AsArray();
                Assert.AreEqual(expAftComp.Count, impAfter.CompanionWarnings.Count);
                for (int i = 0; i < expAftComp.Count; i++)
                    Assert.AreEqual(expAftComp[i].AsString(""), impAfter.CompanionWarnings[i].Code);
                var expAftSteps = expAft["remediationActionIds"].AsArray();
                Assert.AreEqual(expAftSteps.Count, impAfter.RemediationSteps.Count);
                for (int i = 0; i < expAftSteps.Count; i++)
                    Assert.AreEqual(expAftSteps[i].AsString(""), impAfter.RemediationSteps[i].ActionId);
                Assert.AreEqual(expAft.Int("blockerStepCount", -1), impAfter.BlockerStepCount);
                Assert.AreEqual(expAft.Int("autoFixableStepCount", -1), impAfter.AutoFixableStepCount);
                Assert.AreEqual(expAft.Str("readinessVerdict", ""), impAfter.Readiness.Verdict);
                Assert.AreEqual(expAft.Int("readinessScore", -1), impAfter.Readiness.Score);
                Assert.AreEqual(expAft.Int("historicalSnapshotCount", -1), impAfter.Readiness.HistoricalSnapshotCount);
            }

            // Quest Pack Campaign Progression & Playtime Simulator + Bare Prereq Qualifier (engine #47)
            {
                var qcSec = fx["questCampaignProgressionSim"];
                var campDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.quests.ceres_arc"", ""version"": 1, ""kind"": ""quests"" },
                    ""entries"": {
                        ""quest.intro"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""title"": ""Freeport Orientation"", ""destination"": ""ceres"",
                                ""introduction"": ""Walk the concourse and inspect the registry board."",
                                ""completion"": ""Well done."",
                                ""checkpoints"": [
                                    { ""id"": ""s1"", ""title"": ""Registry"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"", ""detail"": ""board"", ""instructions"": ""Inspect the board."" },
                                    { ""id"": ""s2"", ""title"": ""Harbor Master"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c04_concourse"", ""instructions"": ""Meet the harbor master."", ""objective"": { ""kind"": ""contact"", ""npc_pack"": ""neighborhood.ceres_freeport"", ""npc"": ""npc.oduya"" } }
                                ]
                            }
                        },
                        ""quest.trade_branch"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.akintola"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""prerequisite"": { ""completed"": { ""quest"": ""quest.intro"" } },
                                ""choice"": { ""group"": ""career"", ""path"": ""hauler"" },
                                ""title"": ""Stickney Cargo Run"", ""destination"": ""stickney"",
                                ""introduction"": ""Haul parts to Stickney."", ""completion"": ""Ledger cleared."",
                                ""checkpoints"": [
                                    { ""id"": ""t1"", ""title"": ""Load Parts"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c06_exchange"", ""instructions"": ""Buy parts."", ""objective"": { ""kind"": ""trade"", ""origin"": ""ceres"", ""destination"": ""stickney"", ""commodity"": ""industrial_parts"", ""quantity"": 2 } },
                                    { ""id"": ""t2"", ""title"": ""Sell Parts"", ""room_pack"": ""neighborhood.stickney_yards"", ""room_entry"": ""room.s02_market"", ""instructions"": ""Sell at Stickney."", ""objective"": { ""kind"": ""market_sale"", ""market"": ""stickney"", ""commodity"": ""industrial_parts"", ""quantity"": 2 } }
                                ]
                            }
                        },
                        ""quest.survey_branch"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""prerequisite"": { ""completed"": { ""quest"": ""tacsim.quests.ceres_arc/quest.intro"" } },
                                ""choice"": { ""group"": ""career"", ""path"": ""prospector"" },
                                ""title"": ""Belt Ore Survey"", ""destination"": ""ceres"",
                                ""introduction"": ""Survey and extract belt ore."", ""completion"": ""Core samples logged."",
                                ""checkpoints"": [
                                    { ""id"": ""e1"", ""title"": ""Scan"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"", ""instructions"": ""Scan asteroid."", ""objective"": { ""kind"": ""survey"", ""mode"": ""scan"" } },
                                    { ""id"": ""e2"", ""title"": ""Mine"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"", ""instructions"": ""Mine ore."", ""objective"": { ""kind"": ""surface_mine"", ""commodity"": ""ore"", ""quantity"": 2 } }
                                ]
                            }
                        },
                        ""quest.finale"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""prerequisite"": { ""completed"": { ""quest"": ""quest.survey_branch"" } },
                                ""title"": ""Refit For Escort"", ""destination"": ""ceres"",
                                ""introduction"": ""Refit your hull for escort duty."", ""completion"": ""Ready for launch."",
                                ""checkpoints"": [
                                    { ""id"": ""f1"", ""title"": ""Refit"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c01_berth"", ""instructions"": ""Refit ship."", ""objective"": { ""kind"": ""ship_refit"", ""unit"": ""tacsim.unit.corvette"" } }
                                ]
                            }
                        }
                    }
                }");
                var campBefore = TacSimNpcDialogueSimModel.SimulateQuestCampaign(
                    "tacsim.quests.ceres_arc",
                    TacSimContentStudioModel.ExtractQuestModels(campDoc));
                var expB = qcSec["beforeQualify"];
                Assert.AreEqual(expB.Int("totalQuests", -1), campBefore.TotalQuests);
                Assert.AreEqual(expB.Int("rootQuestCount", -1), campBefore.RootQuestCount);
                Assert.AreEqual(expB.Int("maxChainDepth", -1), campBefore.MaxChainDepth);
                var expCrit = expB["criticalPathQuestIds"].AsArray();
                Assert.AreEqual(expCrit.Count, campBefore.CriticalPathQuestIds.Count);
                for (int i = 0; i < expCrit.Count; i++)
                    Assert.AreEqual(expCrit[i].AsString(""), campBefore.CriticalPathQuestIds[i]);
                Assert.AreEqual(expB.Double("criticalPathMinutes", -1), campBefore.CriticalPathMinutes, 0.01);
                Assert.AreEqual(expB.Double("totalPackMinutes", -1), campBefore.TotalPackMinutes, 0.01);
                Assert.AreEqual(expB.Double("effectiveCampaignMinutes", -1), campBefore.EffectiveCampaignMinutes, 0.01);
                Assert.AreEqual(expB.Int("choiceGroupCount", -1), campBefore.ChoiceGroupCount);
                Assert.AreEqual(expB.Int("maxQuestsPerGiver", -1), campBefore.MaxQuestsPerGiver);
                Assert.AreEqual(expB.Str("busiestGiverNpc", ""), campBefore.BusiestGiverNpc);
                Assert.AreEqual(expB.Int("averagePacingScore", -1), campBefore.AveragePacingScore);
                Assert.AreEqual(expB.Bool("hasCycle", true), campBefore.HasCycle);
                Assert.AreEqual(expB.Int("unqualifiedCount", -1), campBefore.UnqualifiedPrereqIds.Count);
                Assert.AreEqual(expB.Int("tradeCheckpoints", -1), campBefore.TradeCheckpoints);
                Assert.AreEqual(expB.Int("explorationCheckpoints", -1), campBefore.ExplorationCheckpoints);
                Assert.AreEqual(expB.Int("combatOpsCheckpoints", -1), campBefore.CombatOpsCheckpoints);
                Assert.AreEqual(expB.Int("socialCheckpoints", -1), campBefore.SocialCheckpoints);
                Assert.AreEqual(expB.Int("campaignHealthScore", -1), campBefore.CampaignHealthScore);

                var qualDoc = TacSimNpcDialogueSimModel.QualifyBareQuestPrerequisites(
                    campDoc, "tacsim.quests.ceres_arc", out int qualCount);
                var expA = qcSec["afterQualify"];
                Assert.AreEqual(expA.Int("qualifiedCount", -1), qualCount);
                var campAfter = TacSimNpcDialogueSimModel.SimulateQuestCampaign(
                    "tacsim.quests.ceres_arc",
                    TacSimContentStudioModel.ExtractQuestModels(qualDoc));
                Assert.AreEqual(expA.Int("unqualifiedCount", -1), campAfter.UnqualifiedPrereqIds.Count);
                Assert.AreEqual(expA.Int("campaignHealthScore", -1), campAfter.CampaignHealthScore);
                Assert.AreEqual(expA.Double("criticalPathMinutes", -1), campAfter.CriticalPathMinutes, 0.01);
                Assert.AreEqual(expA.Double("effectiveCampaignMinutes", -1), campAfter.EffectiveCampaignMinutes, 0.01);
            }

            // Arena Match Fairness & Hold-Mode Contestation Window Simulator + Auto-Balancer (engine #49)
            {
                var afSec = fx["arenaMatchFairnessAndContestation"];
                var skewedDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.skewed_arena"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""tacsim.arena.skewed"": {
                            ""kind"": ""arena"",
                            ""def"": {
                                ""label"": ""Skewed Basin"", ""cols"": 256, ""rows"": 256, ""cell_cm"": 1000,
                                ""entry_zones"": [
                                    { ""team"": ""red"", ""x0"": 0, ""y0"": 0, ""x1"": 15, ""y1"": 255 },
                                    { ""team"": ""blue"", ""x0"": 248, ""y0"": 0, ""x1"": 255, ""y1"": 255 }
                                ],
                                ""key_spots"": [
                                    { ""name"": ""Forward Outpost"", ""x"": 70, ""y"": 128 },
                                    { ""name"": ""Close Knoll"", ""x"": 85, ""y"": 128 }
                                ],
                                ""waypoints"": {
                                    ""nodes"": [
                                        { ""id"": ""muster_red"", ""x"": 10, ""y"": 128 },
                                        { ""id"": ""forward_red"", ""x"": 70, ""y"": 128 },
                                        { ""id"": ""muster_blue"", ""x"": 250, ""y"": 128 }
                                    ],
                                    ""edges"": [[""muster_red"", ""forward_red""], [""forward_red"", ""muster_blue""]]
                                },
                                ""modes"": [{ ""mode"": ""hold"", ""spot"": ""Forward Outpost"", ""radius_cells"": 6, ""hold_ms"": 45000 }],
                                ""tanks"": [
                                    { ""id"": ""red_1"", ""name"": ""Red 1"", ""team"": ""red"", ""x"": 6, ""y"": 128, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                    { ""id"": ""red_2"", ""name"": ""Red 2"", ""team"": ""red"", ""x"": 6, ""y"": 124, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                    { ""id"": ""red_3"", ""name"": ""Red 3"", ""team"": ""red"", ""x"": 6, ""y"": 120, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                    { ""id"": ""blue_1"", ""name"": ""Blue 1"", ""team"": ""blue"", ""x"": 250, ""y"": 128, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                                ]
                            }
                        }
                    }
                }");
                var afBefore = TacSimArenaRouteAuditModel.AnalyzeMatchFairness(skewedDoc);
                Assert.IsNotNull(afBefore);
                var expB = afSec["beforeBalance"];
                Assert.AreEqual(expB.Int("redSpawnCount", -1), afBefore.RedSpawnCount);
                Assert.AreEqual(expB.Int("blueSpawnCount", -1), afBefore.BlueSpawnCount);
                Assert.AreEqual(expB.Int("spawnDelta", -1), afBefore.SpawnDelta);
                Assert.AreEqual(expB.Int("redEntryAreaCells", -1), afBefore.RedEntryAreaCells);
                Assert.AreEqual(expB.Int("blueEntryAreaCells", -1), afBefore.BlueEntryAreaCells);
                Assert.AreEqual(expB.Int("entryAreaDeltaPct", -1), afBefore.EntryAreaDeltaPct);
                Assert.AreEqual(expB.Int("minSpotSeparationM", -1), afBefore.MinSpotSeparationM);
                Assert.AreEqual(expB.Int("maxArrivalAdvantageS", -1), afBefore.MaxArrivalAdvantageS);
                Assert.AreEqual(expB.Int("uncontestableModeCount", -1), afBefore.UncontestableModeCount);
                Assert.AreEqual(expB.Int("holdSeconds", -1), afBefore.HoldWindows[0].HoldSeconds);
                Assert.AreEqual(expB.Int("redTankS", -1), afBefore.HoldWindows[0].RedTankS);
                Assert.AreEqual(expB.Int("blueTankS", -1), afBefore.HoldWindows[0].BlueTankS);
                Assert.AreEqual(expB.Str("firstArrivalTeam", ""), afBefore.HoldWindows[0].FirstArrivalTeam);
                Assert.AreEqual(expB.Int("earliestCaptureWindowS", -1), afBefore.HoldWindows[0].EarliestCaptureWindowS);
                Assert.AreEqual(expB.Int("contestMarginS", -999), afBefore.HoldWindows[0].ContestMarginS);
                Assert.AreEqual(expB.Bool("contestedBeforeCapture", true), afBefore.HoldWindows[0].ContestedBeforeCapture);
                Assert.AreEqual(expB.Int("matchFairnessScore", -1), afBefore.MatchFairnessScore);

                var balancedArenaDoc = TacSimArenaRouteAuditModel.AutoBalanceFairness(skewedDoc, out int balFixes);
                var expA = afSec["afterBalance"];
                Assert.AreEqual(expA.Int("fixesCount", -1), balFixes);
                var afAfter = TacSimArenaRouteAuditModel.AnalyzeMatchFairness(balancedArenaDoc);
                Assert.AreEqual(expA.Int("spawnDelta", -1), afAfter.SpawnDelta);
                Assert.AreEqual(expA.Int("entryAreaDeltaPct", -1), afAfter.EntryAreaDeltaPct);
                Assert.AreEqual(expA.Int("uncontestableModeCount", -1), afAfter.UncontestableModeCount);
                Assert.AreEqual(expA.Int("holdSeconds", -1), afAfter.HoldWindows[0].HoldSeconds);
                Assert.AreEqual(expA.Int("contestMarginS", -999), afAfter.HoldWindows[0].ContestMarginS);
                Assert.AreEqual(expA.Bool("contestedBeforeCapture", false), afAfter.HoldWindows[0].ContestedBeforeCapture);
                Assert.AreEqual(expA.Int("matchFairnessScore", -1), afAfter.MatchFairnessScore);
            }

            // Studio Health Triage Queue & Release Gate Scorecard (engine #50)
            {
                var shSec = fx["studioHealthTriageScorecard"];
                var shCat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                    ""stations"": [{
                        ""pack_id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""latched_version"": 4,
                        ""rooms"": [{ ""id"": ""c01"", ""name"": ""Dock"", ""zone"": ""dock"", ""tags"": [], ""details"": [] }]
                    }],
                    ""units"": [{
                        ""pack_id"": ""tacsim.pack.scout_orphan"", ""repo_path"": ""units/scout_orphan.json"",
                        ""unit_id"": ""tacsim.unit.scout_orphan"", ""label"": ""Scout Orphan"", ""class"": ""armour"",
                        ""is_ship"": false, ""total_armor"": 100, ""total_internals"": 100, ""section_count"": 1,
                        ""weapon_count"": 1, ""interior_room_count"": 0, ""dry_mass_t"": 12
                    }],
                    ""looks"": [{
                        ""id"": ""look.line_tank"", ""repo_path"": ""looks/line_tank.json"", ""label"": ""Line Tank"",
                        ""short"": ""LT"", ""has_doll"": true, ""doll_view"": ""top"", ""has_sprites"": false,
                        ""size_cm"": [350, 240], ""doll_size"": [8, 8], ""units"": [""tacsim.unit.line_tank""]
                    }],
                    ""goods"": [{
                        ""id"": ""zero_alloy"", ""label"": ""Zero Alloy"", ""family"": ""metals"", ""class"": ""trade"",
                        ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.bulk"",
                        ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 0
                    }],
                    ""audit"": {
                        ""checked_packs"": 8, ""error_count"": 1, ""warning_count"": 1, ""drift_count"": 1,
                        ""findings"": [
                            { ""severity"": ""error"", ""category"": ""station"", ""pack_id"": ""neighborhood.ceres_freeport"", ""entry_id"": ""room.missing"", ""message"": ""Dock points to missing room."", ""suggestion"": ""Add room.missing."" },
                            { ""severity"": ""warning"", ""category"": ""industry"", ""pack_id"": ""tacsim.industry.recipes"", ""entry_id"": ""fittings"", ""message"": ""Negative alloy margin."", ""suggestion"": ""Adjust recipe outputs."" }
                        ],
                        ""drift"": [
                            { ""pack_id"": ""tacsim.lane.ceres_phobos"", ""repo_path"": ""lane/ceres_phobos.json"", ""status"": ""version_drift"", ""shipped_version"": 4, ""live_version"": 3, ""detail"": ""Live v3 differs from shipped v4."" }
                        ]
                    }
                }"));
                var shCard = TacSimStudioHealthDashboardModel.BuildTriageQueue(shCat, new ContentWorkspaceChangeSet());
                var expBlk = shSec["blockedScenario"];
                Assert.AreEqual(expBlk.Int("blockerPackCount", -1), shCard.BlockerPackCount);
                Assert.AreEqual(expBlk.Int("totalTrackedIssues", -1), shCard.TotalTrackedIssues);
                Assert.AreEqual(expBlk.Str("releaseGateStatus", ""), shCard.ReleaseGateStatus);
                Assert.AreEqual(expBlk.Int("estimatedTriageMinutes", -1), shCard.EstimatedTriageMinutes);
                var expHot = expBlk["hotspots"].AsArray();
                Assert.AreEqual(expHot.Count, shCard.Hotspots.Count);
                for (int hi = 0; hi < expHot.Count; hi++)
                {
                    var eh = expHot[hi];
                    var ah = shCard.Hotspots[hi];
                    Assert.AreEqual(eh.Str("packId", ""), ah.PackId);
                    Assert.AreEqual(eh.Str("pillarId", ""), ah.PillarId);
                    Assert.AreEqual(eh.Int("errorCount", -1), ah.ErrorCount);
                    Assert.AreEqual(eh.Int("warningCount", -1), ah.WarningCount);
                    Assert.AreEqual(eh.Int("driftCount", -1), ah.DriftCount);
                    Assert.AreEqual(eh.Int("urgencyScore", -1), ah.UrgencyScore);
                    Assert.AreEqual(eh.Str("severityTier", ""), ah.SeverityTier);
                }
                Assert.That(shCard.MarkdownSummary, Does.Contain("## Content Studio Release Triage Scorecard"));

                var triageCat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                    ""audit"": {
                        ""checked_packs"": 4, ""error_count"": 0, ""warning_count"": 1, ""drift_count"": 1,
                        ""findings"": [
                            { ""severity"": ""warning"", ""category"": ""industry"", ""pack_id"": ""tacsim.industry.recipes"", ""entry_id"": ""fittings"", ""message"": ""Margin warning."", ""suggestion"": ""Tune recipe."" }
                        ],
                        ""drift"": [
                            { ""pack_id"": ""tacsim.lane.ceres_phobos"", ""repo_path"": ""lane/ceres_phobos.json"", ""status"": ""version_drift"", ""shipped_version"": 4, ""live_version"": 3, ""detail"": ""Live v3 differs from shipped v4."" }
                        ]
                    }
                }"));
                var triageCard = TacSimStudioHealthDashboardModel.BuildTriageQueue(triageCat, new ContentWorkspaceChangeSet());
                var expNeeds = shSec["needsTriageScenario"];
                Assert.AreEqual(expNeeds.Int("blockerPackCount", -1), triageCard.BlockerPackCount);
                Assert.AreEqual(expNeeds.Int("totalTrackedIssues", -1), triageCard.TotalTrackedIssues);
                Assert.AreEqual(expNeeds.Str("releaseGateStatus", ""), triageCard.ReleaseGateStatus);
                Assert.AreEqual(expNeeds.Int("estimatedTriageMinutes", -1), triageCard.EstimatedTriageMinutes);
                Assert.AreEqual(expNeeds.Str("topPackId", ""), triageCard.Hotspots[0].PackId);
                Assert.AreEqual(expNeeds.Str("topTier", ""), triageCard.Hotspots[0].SeverityTier);

                var cleanShCard = TacSimStudioHealthDashboardModel.BuildTriageQueue(ContentStudioCatalog.Empty(), new ContentWorkspaceChangeSet());
                var expCln = shSec["cleanScenario"];
                Assert.AreEqual(expCln.Int("hotspotCount", -1), cleanShCard.Hotspots.Count);
                Assert.AreEqual(expCln.Int("blockerPackCount", -1), cleanShCard.BlockerPackCount);
                Assert.AreEqual(expCln.Int("totalTrackedIssues", -1), cleanShCard.TotalTrackedIssues);
                Assert.AreEqual(expCln.Str("releaseGateStatus", ""), cleanShCard.ReleaseGateStatus);
                Assert.AreEqual(expCln.Int("estimatedTriageMinutes", -1), cleanShCard.EstimatedTriageMinutes);
            }

            // Cross-Catalog Orphan & Unused Asset Auditor (engine #51)
            {
                var oaSec = fx["catalogOrphanAssetAudit"];
                var dirtyOaCat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                    ""stations"": [{
                        ""pack_id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""latched_version"": 4,
                        ""rooms"": [
                            { ""id"": ""room.c01_berth"", ""name"": ""Berth"", ""details"": [""airlock""] },
                            { ""id"": ""room.c09_empty_bay"", ""name"": ""Empty Bay"", ""details"": [] }
                        ]
                    }],
                    ""units"": [{ ""pack_id"": ""tacsim.pack.line_tank"", ""unit_id"": ""tacsim.unit.line_tank"", ""label"": ""Line Tank"" }],
                    ""looks"": [
                        { ""id"": ""look.line_tank"", ""label"": ""Line Tank"", ""model"": ""model.tank_v1"", ""units"": [""tacsim.unit.line_tank""] },
                        { ""id"": ""look.orphan_empty"", ""label"": ""Orphan Look"", ""model"": """", ""units"": [] },
                        { ""id"": ""look.broken_ref"", ""label"": ""Broken Ref"", ""model"": """", ""units"": [""tacsim.unit.deleted_mech""] }
                    ],
                    ""models"": [
                        { ""id"": ""model.tank_v1"", ""asset_pack"": ""vehicles"", ""bytes"": 512000 },
                        { ""id"": ""model.unused_hull"", ""asset_pack"": ""ships"", ""bytes"": 1200000 }
                    ],
                    ""npcs"": [
                        { ""pack_id"": ""tacsim.cast.ceres"", ""entry_id"": ""npc.oduya"", ""name"": ""Oduya"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c01_berth"" },
                        { ""pack_id"": ""tacsim.cast.ceres"", ""entry_id"": ""npc.ghost"", ""name"": ""Ghost"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.deleted_hall"" }
                    ],
                    ""ports"": [
                        { ""id"": ""ceres_port"", ""venue"": ""Ceres Freeport"", ""area"": ""neighborhood.ceres_freeport"", ""rooms"": { ""dock"": ""room.c01_berth"" } },
                        { ""id"": ""ghost_port"", ""venue"": ""Ghost Port"", ""area"": ""neighborhood.missing_outpost"", ""rooms"": {} }
                    ]
                }"));
                var oaDirty = TacSimGlobalSearchModel.AuditCatalogOrphans(dirtyOaCat);
                var expDirty = oaSec["dirtyScenario"];
                Assert.AreEqual(expDirty.Int("unusedModelCount", -1), oaDirty.UnusedModelCount);
                Assert.AreEqual(expDirty.Int("unassignedLookCount", -1), oaDirty.UnassignedLookCount);
                Assert.AreEqual(expDirty.Int("emptyRoomCount", -1), oaDirty.EmptyRoomCount);
                Assert.AreEqual(expDirty.Int("orphanNpcCount", -1), oaDirty.OrphanNpcCount);
                Assert.AreEqual(expDirty.Int("unlinkedPortCount", -1), oaDirty.UnlinkedPortCount);
                Assert.AreEqual(expDirty.Int("totalOrphans", -1), oaDirty.TotalOrphans);
                Assert.AreEqual(expDirty.Int("errorCount", -1), oaDirty.ErrorCount);
                Assert.AreEqual(expDirty.Int("warningCount", -1), oaDirty.WarningCount);
                Assert.AreEqual(expDirty.Long("totalModelBytesWasted", -1), oaDirty.TotalModelBytesWasted);
                Assert.AreEqual(expDirty.Int("cleanlinessScore", -1), oaDirty.CleanlinessScore);
                var expItems = expDirty["items"].AsArray();
                Assert.AreEqual(expItems.Count, oaDirty.Items.Count);
                for (int oi = 0; oi < expItems.Count; oi++)
                {
                    Assert.AreEqual(expItems[oi].Str("category", ""), oaDirty.Items[oi].Category);
                    Assert.AreEqual(expItems[oi].Str("severity", ""), oaDirty.Items[oi].Severity);
                    Assert.AreEqual(expItems[oi].Str("entityId", ""), oaDirty.Items[oi].EntityId);
                }

                var cleanOaCat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                    ""stations"": [{ ""pack_id"": ""neighborhood.ceres_freeport"", ""rooms"": [{ ""id"": ""room.c01_berth"", ""name"": ""Berth"", ""details"": [""airlock""] }] }],
                    ""units"": [{ ""pack_id"": ""tacsim.pack.line_tank"", ""unit_id"": ""tacsim.unit.line_tank"" }],
                    ""looks"": [{ ""id"": ""look.line_tank"", ""model"": ""model.tank_v1"", ""units"": [""tacsim.unit.line_tank""] }],
                    ""models"": [{ ""id"": ""model.tank_v1"", ""bytes"": 512000 }],
                    ""npcs"": [{ ""pack_id"": ""tacsim.cast.ceres"", ""entry_id"": ""npc.oduya"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c01_berth"" }],
                    ""ports"": [{ ""id"": ""ceres_port"", ""area"": ""neighborhood.ceres_freeport"", ""rooms"": { ""dock"": ""room.c01_berth"" } }]
                }"));
                var oaClean = TacSimGlobalSearchModel.AuditCatalogOrphans(cleanOaCat);
                var expOaCln = oaSec["cleanScenario"];
                Assert.AreEqual(expOaCln.Int("totalOrphans", -1), oaClean.TotalOrphans);
                Assert.AreEqual(expOaCln.Int("errorCount", -1), oaClean.ErrorCount);
                Assert.AreEqual(expOaCln.Int("warningCount", -1), oaClean.WarningCount);
                Assert.AreEqual(expOaCln.Long("totalModelBytesWasted", -1), oaClean.TotalModelBytesWasted);
                Assert.AreEqual(expOaCln.Int("cleanlinessScore", -1), oaClean.CleanlinessScore);
            }

            // Multi-Macro Rebalance Bundle Presets & Guardrail Validator (engine #52)
            {
                var bbSec = fx["batchRebalanceBundlePresets"];
                var bbWs = new ContentWorkspaceChangeSet();
                bbWs.StageEdit("market.goods", "market/goods.json", null, JsonNode.Parse(@"{
                    ""goods"": [
                        { ""id"": ""iron_ore"", ""label"": ""Iron Ore"", ""class"": ""raw"", ""stowage"": ""stow.bulk"", ""reference_major"": 100 },
                        { ""id"": ""alloys"", ""label"": ""Alloys"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""reference_major"": 400 }
                    ]
                }"));
                bbWs.StageEdit("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", null, JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 1 },
                    ""entries"": {
                        ""ceres_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Ceres Freeport"",
                                ""orgs"": [{ ""id"": ""org.ceres"", ""name"": ""Ceres Port"", ""faction"": ""ceres"", ""capital_major"": 50000 }],
                                ""vendors"": [{
                                    ""org"": ""org.ceres"",
                                    ""asks"": [{ ""good"": ""iron_ore"", ""price_major"": 100 }],
                                    ""bids"": [{ ""good"": ""alloys"", ""price_major"": 360 }],
                                    ""mill"": [{ ""ore"": ""iron_ore"", ""into"": ""alloys"", ""per_ic_day_t"": 100, ""batch_t"": 20 }]
                                }]
                            }
                        }
                    }
                }"));
                bbWs.StageEdit("tacsim.crew.passengers", "crew/passengers.json", null, JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.crew.passengers"", ""version"": 1 },
                    ""entries"": {
                        ""p1"": {
                            ""kind"": ""passenger"",
                            ""def"": { ""npc"": ""npc.a"", ""origin"": ""ceres"", ""destination"": ""mars"", ""opening_fare_minor"": 1000, ""max_fare_minor"": 2000, ""funding_minor"": 3000 }
                        }
                    }
                }"));

                var bbEconFull = TacSimBatchRebalanceModel.PreviewBatchBundle(bbWs.GetAllFiles(), "economic_boom_pass");
                var expEF = bbSec["economicBoomFull"];
                Assert.AreEqual(expEF.Int("affectedFileCount", -1), bbEconFull.AffectedFiles.Count);
                Assert.AreEqual(expEF.Int("totalFieldsChanged", -1), bbEconFull.TotalFieldsChanged);
                Assert.AreEqual(expEF.Int("activeStepCount", -1), bbEconFull.ActiveStepCount);
                Assert.AreEqual(expEF.Int("maxFileChanges", -1), bbEconFull.MaxFileChanges);
                Assert.AreEqual(expEF["guardrailCodes"].AsArray().Count, bbEconFull.Guardrails.Count);
                Assert.AreEqual(expEF.Str("safetyGrade", ""), bbEconFull.SafetyGrade);
                var afGoods = bbEconFull.AffectedFiles.Find(a => a.Id == "market.goods");
                var afLane = bbEconFull.AffectedFiles.Find(a => a.Id == "tacsim.lane.ceres_phobos");
                var afPass = bbEconFull.AffectedFiles.Find(a => a.Id == "tacsim.crew.passengers");
                Assert.IsNotNull(afGoods);
                Assert.IsNotNull(afLane);
                Assert.IsNotNull(afPass);
                Assert.AreEqual(expEF.Long("ironOreAfter", -1), afGoods.NextDoc["goods"].AsArray()[0].Long("reference_major", -1));
                Assert.AreEqual(expEF.Long("alloysAfter", -1), afGoods.NextDoc["goods"].AsArray()[1].Long("reference_major", -1));
                Assert.AreEqual(expEF.Long("orgCapitalAfter", -1), afLane.NextDoc["entries"]["ceres_port"]["def"]["orgs"].AsArray()[0].Long("capital_major", -1));
                Assert.AreEqual(expEF.Long("openingFareAfter", -1), afPass.NextDoc["entries"]["p1"]["def"].Long("opening_fare_minor", -1));

                var bbPartialWs = new ContentWorkspaceChangeSet();
                bbPartialWs.StageEdit("market.goods", "market/goods.json", null, JsonNode.Parse(@"{
                    ""goods"": [
                        { ""id"": ""iron_ore"", ""label"": ""Iron Ore"", ""class"": ""raw"", ""stowage"": ""stow.bulk"", ""reference_major"": 100 },
                        { ""id"": ""alloys"", ""label"": ""Alloys"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""reference_major"": 400 }
                    ]
                }"));
                var bbEconPart = TacSimBatchRebalanceModel.PreviewBatchBundle(bbPartialWs.GetAllFiles(), "economic_boom_pass");
                var expEP = bbSec["economicBoomGoodsOnly"];
                Assert.AreEqual(expEP.Int("affectedFileCount", -1), bbEconPart.AffectedFiles.Count);
                Assert.AreEqual(expEP.Int("totalFieldsChanged", -1), bbEconPart.TotalFieldsChanged);
                Assert.AreEqual(expEP.Int("activeStepCount", -1), bbEconPart.ActiveStepCount);
                Assert.AreEqual(expEP.Int("maxFileChanges", -1), bbEconPart.MaxFileChanges);
                var expEpCodes = expEP["guardrailCodes"].AsArray();
                Assert.AreEqual(expEpCodes.Count, bbEconPart.Guardrails.Count);
                for (int gi = 0; gi < expEpCodes.Count; gi++)
                    Assert.AreEqual(expEpCodes[gi].AsString(""), bbEconPart.Guardrails[gi].Code);
                Assert.AreEqual(expEP.Str("safetyGrade", ""), bbEconPart.SafetyGrade);

                var bbCombatWs = new ContentWorkspaceChangeSet();
                bbCombatWs.StageEdit("tacsim.unit.line_tank", "units/line_tank.json", null, JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.unit.line_tank"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.unit.line_tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Line Tank"", ""class"": ""armour"",
                                ""sections"": [{ ""id"": ""hull"", ""internals"": 200, ""facets"": [{ ""id"": ""front"", ""armor"": 400 }, { ""id"": ""left"", ""armor"": 200 }] }]
                            }
                        }
                    }
                }"));
                bbCombatWs.StageEdit("tacsim.weapon.cannon_105", "weapons/cannon_105.json", null, JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.weapon.cannon_105"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.weapon.cannon_105"": {
                            ""kind"": ""weapon"",
                            ""def"": { ""label"": ""105mm Cannon"", ""cycle_ms"": 15000, ""heat_per_shot"": 20 }
                        }
                    }
                }"));
                var bbBrawler = TacSimBatchRebalanceModel.PreviewBatchBundle(bbCombatWs.GetAllFiles(), "durable_brawler_pass");
                var expDB = bbSec["durableBrawlerFull"];
                Assert.AreEqual(expDB.Int("affectedFileCount", -1), bbBrawler.AffectedFiles.Count);
                Assert.AreEqual(expDB.Int("totalFieldsChanged", -1), bbBrawler.TotalFieldsChanged);
                Assert.AreEqual(expDB.Int("activeStepCount", -1), bbBrawler.ActiveStepCount);
                Assert.AreEqual(expDB.Int("maxFileChanges", -1), bbBrawler.MaxFileChanges);
                Assert.AreEqual(expDB["guardrailCodes"].AsArray().Count, bbBrawler.Guardrails.Count);
                Assert.AreEqual(expDB.Str("safetyGrade", ""), bbBrawler.SafetyGrade);
                var afUnit = bbBrawler.AffectedFiles.Find(a => a.Id == "tacsim.unit.line_tank");
                var afWeap = bbBrawler.AffectedFiles.Find(a => a.Id == "tacsim.weapon.cannon_105");
                Assert.IsNotNull(afUnit);
                Assert.IsNotNull(afWeap);
                Assert.AreEqual(expDB.Long("frontArmorAfter", -1), afUnit.NextDoc["entries"]["tacsim.unit.line_tank"]["def"]["sections"].AsArray()[0]["facets"].AsArray()[0].Long("armor", -1));
                Assert.AreEqual(expDB.Long("cycleMsAfter", -1), afWeap.NextDoc["entries"]["tacsim.weapon.cannon_105"]["def"].Long("cycle_ms", -1));
                Assert.AreEqual(expDB.Long("heatAfter", -1), afWeap.NextDoc["entries"]["tacsim.weapon.cannon_105"]["def"].Long("heat_per_shot", -1));

                var bbEmpty = TacSimBatchRebalanceModel.PreviewBatchBundle(new List<StagedContentFile>(), "high_lethality_pass");
                var expEmp = bbSec["emptyWorkspace"];
                Assert.AreEqual(expEmp.Int("affectedFileCount", -1), bbEmpty.AffectedFiles.Count);
                Assert.AreEqual(expEmp.Int("totalFieldsChanged", -1), bbEmpty.TotalFieldsChanged);
                Assert.AreEqual(expEmp.Int("activeStepCount", -1), bbEmpty.ActiveStepCount);
                Assert.AreEqual(expEmp["guardrailCodes"].AsArray()[0].AsString(""), bbEmpty.Guardrails[0].Code);
                Assert.AreEqual(expEmp.Str("safetyGrade", ""), bbEmpty.SafetyGrade);
            }

            // Station Occupancy Auto-Rebalancer & Storefront Staffing Planner (engine #53)
            {
                var occSec = fx["stationOccupancyAutoRebalance"];
                var occStDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.rebalance_hub"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""structure.hub"": {
                            ""kind"": ""structure"",
                            ""def"": {
                                ""name"": ""Rebalance Hub"",
                                ""floors"": [
                                    { ""index"": 0, ""name"": ""Dock Deck"", ""z_offset_m"": 0, ""height_m"": 4.5 },
                                    { ""index"": 1, ""name"": ""Ops Deck"", ""z_offset_m"": 4.5, ""height_m"": 4.5 }
                                ]
                            }
                        },
                        ""room.concourse"": { ""kind"": ""room"", ""def"": { ""name"": ""Concourse"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                        ""room.market"": { ""kind"": ""room"", ""def"": { ""name"": ""Market"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[20, 0], [30, 10]] } } },
                        ""room.lounge"": { ""kind"": ""room"", ""def"": { ""name"": ""Lounge"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[40, 0], [50, 10]] } } },
                        ""room.ops_hall"": { ""kind"": ""room"", ""def"": { ""name"": ""Ops Hall"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                        ""room.med_bay"": { ""kind"": ""room"", ""def"": { ""name"": ""Med Bay"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[20, 0], [30, 10]] } } },
                        ""item.kiosk"": { ""kind"": ""item"", ""def"": { ""name"": ""Exchange Kiosk"", ""room"": ""room.market"" } }
                    }
                }");
                var occBp = TacSimStationLayoutModel.ParseBlueprint(occStDoc);
                var occCat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                    ""npcs"": [
                        { ""pack_id"": ""tacsim.cast.rebalance_hub"", ""entry_id"": ""npc.boss"", ""name"": ""Harbor Boss"", ""room_pack"": ""neighborhood.rebalance_hub"", ""room"": ""room.concourse"", ""code_bound"": true },
                        { ""pack_id"": ""tacsim.cast.rebalance_hub"", ""entry_id"": ""npc.c1"", ""name"": ""Clerk One"", ""room_pack"": ""neighborhood.rebalance_hub"", ""room"": ""room.concourse"", ""code_bound"": false },
                        { ""pack_id"": ""tacsim.cast.rebalance_hub"", ""entry_id"": ""npc.c2"", ""name"": ""Clerk Two"", ""room_pack"": ""neighborhood.rebalance_hub"", ""room"": ""room.concourse"", ""code_bound"": false },
                        { ""pack_id"": ""tacsim.cast.rebalance_hub"", ""entry_id"": ""npc.c3"", ""name"": ""Clerk Three"", ""room_pack"": ""neighborhood.rebalance_hub"", ""room"": ""room.concourse"", ""code_bound"": false },
                        { ""pack_id"": ""tacsim.cast.rebalance_hub"", ""entry_id"": ""npc.c4"", ""name"": ""Clerk Four"", ""room_pack"": ""neighborhood.rebalance_hub"", ""room"": ""room.concourse"", ""code_bound"": false },
                        { ""pack_id"": ""tacsim.cast.rebalance_hub"", ""entry_id"": ""npc.lost"", ""name"": ""Lost Broker"", ""room_pack"": ""neighborhood.rebalance_hub"", ""room"": ""room.deleted_wing"", ""code_bound"": false }
                    ]
                }"));
                var occPlan = TacSimStationOccupancyModel.PlanOccupancyRebalance(occBp, occCat);
                Assert.AreEqual(occSec.Int("beforeLivelinessScore", -1), occPlan.BeforeLivelinessScore);
                Assert.AreEqual(occSec.Int("afterLivelinessScore", -1), occPlan.AfterLivelinessScore);
                Assert.AreEqual(occSec.Int("livelinessGain", -1), occPlan.LivelinessGain);
                Assert.AreEqual(occSec.Int("beforeCrowdedCount", -1), occPlan.BeforeCrowdedCount);
                Assert.AreEqual(occSec.Int("afterCrowdedCount", -1), occPlan.AfterCrowdedCount);
                Assert.AreEqual(occSec.Int("beforeUnstaffedCount", -1), occPlan.BeforeUnstaffedCount);
                Assert.AreEqual(occSec.Int("afterUnstaffedCount", -1), occPlan.AfterUnstaffedCount);
                Assert.AreEqual(occSec.Int("beforeOrphanCount", -1), occPlan.BeforeOrphanCount);
                Assert.AreEqual(occSec.Int("afterOrphanCount", -1), occPlan.AfterOrphanCount);
                Assert.AreEqual(occSec.Int("pinnedCodeBoundCount", -1), occPlan.PinnedCodeBoundCount);
                Assert.AreEqual(occSec.Int("unresolvedCrowdedRooms", -1), occPlan.UnresolvedCrowdedRooms);
                var expMvs = occSec["moves"].AsArray();
                Assert.AreEqual(expMvs.Count, occPlan.Moves.Count);
                for (int mi = 0; mi < expMvs.Count; mi++)
                {
                    Assert.AreEqual(expMvs[mi].Str("npcEntryId", ""), occPlan.Moves[mi].NpcEntryId);
                    Assert.AreEqual(expMvs[mi].Str("fromRoomId", ""), occPlan.Moves[mi].FromRoomId);
                    Assert.AreEqual(expMvs[mi].Str("toRoomId", ""), occPlan.Moves[mi].ToRoomId);
                    Assert.AreEqual(expMvs[mi].Str("reason", ""), occPlan.Moves[mi].Reason);
                }

                var occCastDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.cast.rebalance_hub"", ""version"": 1 },
                    ""entries"": {
                        ""npc.boss"": { ""kind"": ""npc"", ""def"": { ""name"": ""Harbor Boss"", ""room"": ""room.concourse"" } },
                        ""npc.c1"": { ""kind"": ""npc"", ""def"": { ""name"": ""Clerk One"", ""room"": ""room.concourse"" } },
                        ""npc.lost"": { ""kind"": ""npc"", ""def"": { ""name"": ""Lost Broker"", ""room"": ""room.deleted_wing"" } }
                    }
                }");
                var occAppliedDoc = TacSimStationOccupancyModel.ApplyRebalanceToCastDoc(occCastDoc, occPlan, out int occAppliedCnt);
                Assert.AreEqual(occSec.Int("appliedCastMoves", -1), occAppliedCnt);
                Assert.AreEqual("room.concourse", occAppliedDoc["entries"]["npc.boss"]["def"].Str("room", ""));
                Assert.AreEqual("room.market", occAppliedDoc["entries"]["npc.lost"]["def"].Str("room", ""));
                Assert.AreEqual("room.med_bay", occAppliedDoc["entries"]["npc.c1"]["def"].Str("room", ""));
            }

            // Fleet Class Tier Budget Auditor & Power-Creep Auto-Normalizer (engine #54)
            {
                var ftSec = fx["fleetClassTierBudgetAndNormalizer"];
                var ftPeers = new List<StudioUnitCatalogEntry>
                {
                    new StudioUnitCatalogEntry { PackId = "p1", UnitId = "tacsim.unit.scout_tank", Label = "Scout Tank", UnitClass = "armour", IsShip = false, TotalArmor = 600, TotalInternals = 150, SectionCount = 1, WeaponCount = 1, DryMassT = 25 },
                    new StudioUnitCatalogEntry { PackId = "p2", UnitId = "tacsim.unit.line_tank", Label = "Line Tank", UnitClass = "armour", IsShip = false, TotalArmor = 1000, TotalInternals = 200, SectionCount = 1, WeaponCount = 2, DryMassT = 45 },
                    new StudioUnitCatalogEntry { PackId = "p3", UnitId = "tacsim.unit.heavy_mk1", Label = "Heavy Tank", UnitClass = "armour", IsShip = false, TotalArmor = 1400, TotalInternals = 300, SectionCount = 1, WeaponCount = 2, DryMassT = 65 },
                    new StudioUnitCatalogEntry { PackId = "p4", UnitId = "tacsim.unit.dray", Label = "Dray Hauler", UnitClass = "hauler", IsShip = true, TotalArmor = 200, TotalInternals = 200, SectionCount = 1, WeaponCount = 0, InteriorRoomCount = 3, DryMassT = 250 },
                };
                var ftDraftDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.super_tank"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.unit.super_tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Super Tank"", ""class"": ""armour"",
                                ""sections"": [{
                                    ""id"": ""hull"", ""internals"": 400,
                                    ""facets"": [
                                        { ""id"": ""front"", ""armor"": 1200 },
                                        { ""id"": ""left"", ""armor"": 600 },
                                        { ""id"": ""right"", ""armor"": 600 },
                                        { ""id"": ""rear"", ""armor"": 400 }
                                    ]
                                }],
                                ""components"": [
                                    { ""id"": ""main_gun"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.cannon_105"" } },
                                    { ""id"": ""coax"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.mg_coax"" } }
                                ]
                            }
                        }
                    }
                }");
                var ftRepBefore = TacSimFleetBalanceModel.BuildReport(ftPeers, TacSimUnitDesignerModel.Parse(ftDraftDoc));
                var ftAudBefore = TacSimFleetBalanceModel.AuditClassTiers(ftRepBefore);
                var expFB = ftSec["beforeNormalize"];
                var armB = ftAudBefore.Classes.Find(c => c.UnitClass == "armour");
                var haulB = ftAudBefore.Classes.Find(c => c.UnitClass == "hauler");
                Assert.AreEqual(expFB.Int("armourMedianArmor", -1), armB.MedianArmor);
                Assert.AreEqual(expFB.Int("armourMedianInternals", -1), armB.MedianInternals);
                Assert.AreEqual(expFB.Int("armourMedianEhp", -1), armB.MedianEhp);
                Assert.AreEqual(expFB.Double("armourSpreadRatio", -1), armB.SpreadRatio, 1e-6);
                Assert.AreEqual(expFB["armourOvertunedIds"].AsArray()[0].AsString(""), armB.OvertunedIds[0]);
                Assert.AreEqual(expFB["armourUndertunedIds"].AsArray()[0].AsString(""), armB.UndertunedIds[0]);
                Assert.AreEqual(expFB.Int("peerMedianArmor", -1), ftAudBefore.PeerMedianArmor);
                Assert.AreEqual(expFB.Int("peerMedianInternals", -1), ftAudBefore.PeerMedianInternals);
                Assert.AreEqual(expFB.Int("peerMedianEhp", -1), ftAudBefore.PeerMedianEhp);
                Assert.AreEqual(expFB.Int("activeEhpDeltaPct", -999), ftAudBefore.ActiveEhpDeltaPct);
                Assert.AreEqual(expFB.Str("activeVerdict", ""), ftAudBefore.ActiveVerdict);
                Assert.AreEqual(expFB.Int("recommendedArmorScalePct", -999), ftAudBefore.RecommendedArmorScalePct);
                Assert.AreEqual(expFB.Int("recommendedInternalsScalePct", -999), ftAudBefore.RecommendedInternalsScalePct);
                Assert.AreEqual(expFB.Int("fleetBalanceScore", -1), ftAudBefore.FleetBalanceScore);

                var ftNormDoc = TacSimFleetBalanceModel.NormalizeUnitToClassBudget(
                    ftDraftDoc,
                    ftAudBefore.PeerMedianArmor,
                    ftAudBefore.PeerMedianInternals,
                    out int ftChanged,
                    out int ftNewArm,
                    out int ftNewInt);
                var expFA = ftSec["afterNormalize"];
                Assert.AreEqual(expFA.Int("changedFields", -1), ftChanged);
                Assert.AreEqual(expFA.Int("newTotalArmor", -1), ftNewArm);
                Assert.AreEqual(expFA.Int("newTotalInternals", -1), ftNewInt);
                var nfArr = ftNormDoc["entries"]["tacsim.unit.super_tank"]["def"]["sections"].AsArray()[0]["facets"].AsArray();
                Assert.AreEqual(expFA.Int("frontAfter", -1), nfArr[0].Int("armor", -1));
                Assert.AreEqual(expFA.Int("leftAfter", -1), nfArr[1].Int("armor", -1));
                Assert.AreEqual(expFA.Int("rightAfter", -1), nfArr[2].Int("armor", -1));
                Assert.AreEqual(expFA.Int("rearAfter", -1), nfArr[3].Int("armor", -1));

                var ftRepAfter = TacSimFleetBalanceModel.BuildReport(ftPeers, TacSimUnitDesignerModel.Parse(ftNormDoc));
                var ftAudAfter = TacSimFleetBalanceModel.AuditClassTiers(ftRepAfter);
                var armA = ftAudAfter.Classes.Find(c => c.UnitClass == "armour");
                Assert.AreEqual(expFA.Int("activeEhp", -1), ftAudAfter.ActiveEhp);
                Assert.AreEqual(expFA.Int("activeEhpDeltaPct", -999), ftAudAfter.ActiveEhpDeltaPct);
                Assert.AreEqual(expFA.Str("activeVerdict", ""), ftAudAfter.ActiveVerdict);
                Assert.AreEqual(expFA.Double("armourSpreadRatio", -1), armA.SpreadRatio, 1e-6);
                Assert.AreEqual(expFA.Int("fleetBalanceScore", -1), ftAudAfter.FleetBalanceScore);
            }

            // The cut of overlong station prose. A banned term and an empty text are the author's (B-055)
            {
                var psSec = fx["stationProseAutoSanitizer"];
                string longShort = new string('A', 270);
                var dirtyPsDoc = JsonNode.Parse($@"{{
                    ""manifest"": {{ ""id"": ""neighborhood.prose_test"", ""version"": 1, ""kind"": ""neighborhood"" }},
                    ""entries"": {{
                        ""structure.hub"": {{ ""kind"": ""structure"", ""def"": {{ ""name"": ""Prose Hub"", ""floors"": [{{ ""index"": 0, ""name"": ""Dock"", ""z_offset_m"": 0, ""height_m"": 4.5 }}] }} }},
                        ""room.r1"": {{
                            ""kind"": ""room"",
                            ""def"": {{
                                ""name"": ""Dock Gallery"", ""kind"": ""indoor"",
                                ""short_desc"": ""You see warp ships on gravity plating."",
                                ""desc"": ""You see a warp drive beside an android near alien cargo and FTL relays."",
                                ""surface"": {{ ""floor"": [""structure.hub"", 0] }},
                                ""footprint"": {{ ""rect"": [[0, 0], [10, 10]] }},
                                ""details"": {{ ""console"": ""The teleport pad opens hyperspace lanes."" }}
                            }}
                        }},
                        ""room.r2"": {{
                            ""kind"": ""room"",
                            ""def"": {{
                                ""name"": ""Empty Hold"", ""kind"": ""indoor"",
                                ""short_desc"": ""Empty hold."", ""desc"": """",
                                ""surface"": {{ ""floor"": [""structure.hub"", 0] }},
                                ""footprint"": {{ ""rect"": [[20, 0], [30, 10]] }},
                                ""details"": {{}}
                            }}
                        }},
                        ""room.r3"": {{
                            ""kind"": ""room"",
                            ""def"": {{
                                ""name"": ""Short Airlock"", ""kind"": ""indoor"",
                                ""short_desc"": ""{longShort}"", ""desc"": ""Tiny airlock."",
                                ""surface"": {{ ""floor"": [""structure.hub"", 0] }},
                                ""footprint"": {{ ""rect"": [[40, 0], [50, 10]] }},
                                ""details"": {{}}
                            }}
                        }}
                    }}
                }}");
                var psBefore = TacSimStationProseLinterModel.LintStationProse(TacSimStationLayoutModel.ParseBlueprint(dirtyPsDoc));
                Assert.AreEqual(psSec.Int("beforeProseScore", -1), psBefore.ProseScore);
                Assert.AreEqual(psSec.Int("beforeFindingCount", -1), psBefore.Findings.Count);

                var psSanDoc = TacSimStationProseLinterModel.CutLongStationProse(dirtyPsDoc, out var psRes);
                Assert.AreEqual(psSec.Int("roomsTouched", -1), psRes.RoomsTouched);
                Assert.AreEqual(psSec.Int("totalFixes", -1), psRes.TotalFixes);

                var psAfter = TacSimStationProseLinterModel.LintStationProse(TacSimStationLayoutModel.ParseBlueprint(psSanDoc));
                Assert.AreEqual(psSec.Int("afterProseScore", -1), psAfter.ProseScore);
                Assert.AreEqual(psSec.Int("afterFindingCount", -1), psAfter.Findings.Count);
                Assert.AreEqual(psSec.Str("r1ShortDescAfter", ""), psSanDoc["entries"]["room.r1"]["def"].Str("short_desc", ""));
                Assert.AreEqual(psSec.Str("r1DescAfter", ""), psSanDoc["entries"]["room.r1"]["def"].Str("desc", ""));
                Assert.AreEqual(psSec.Str("r1ConsoleAfter", ""), psSanDoc["entries"]["room.r1"]["def"]["details"].Str("console", ""));
                Assert.AreEqual(psSec.Str("r2DescAfter", ""), psSanDoc["entries"]["room.r2"]["def"].Str("desc", ""));
                Assert.AreEqual(psSec.Int("r3ShortDescLengthAfter", -1), psSanDoc["entries"]["room.r3"]["def"].Str("short_desc", "").Length);
            }

            // Multi-Stop Outer-System Expedition & Frontier Mining Circuit Planner (engine #56)
            {
                var oxSec = fx["outerExpeditionAndMiningCircuit"];
                var oxDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {}
                }");
                foreach (var pid in new[] { "main_belt_metallic", "trojan_ice_cluster", "jovian_ice_moon", "kuiper_dwarf_world" })
                    oxDoc = TacSimOuterBodiesModel.StampOuterBodyPreset(oxDoc, pid, out _);

                var oxCircuit = TacSimOuterBodiesModel.PlanFrontierMiningCircuit(oxDoc, "main_belt_metallic", 0.0, 500.0, 3, 1.0, 80.0);
                var expC = oxSec["circuit500Mg"];
                var expWp = expC["waypoints"].AsArray();
                Assert.AreEqual(expWp.Count, oxCircuit.Waypoints.Count);
                for (int wi = 0; wi < expWp.Count; wi++)
                    Assert.AreEqual(expWp[wi].AsString(""), oxCircuit.Waypoints[wi]);
                Assert.AreEqual(expC.Int("legCount", -1), oxCircuit.Legs.Count);
                Assert.AreEqual(expC.Double("totalDistanceAu", -1), oxCircuit.TotalDistanceAu, 1e-6);
                Assert.AreEqual(expC.Double("totalFlightDays", -1), oxCircuit.TotalFlightDays, 1e-6);
                Assert.AreEqual(expC.Double("totalDwellDays", -1), oxCircuit.TotalDwellDays, 1e-6);
                Assert.AreEqual(expC.Double("totalMissionDays", -1), oxCircuit.TotalMissionDays, 1e-6);
                Assert.AreEqual(expC.Double("totalDeltaVKms", -1), oxCircuit.TotalDeltaVKms, 1e-6);
                Assert.AreEqual(expC.Double("totalPropellantT", -1), oxCircuit.TotalPropellantT, 1e-6);
                Assert.AreEqual(expC.Int("refuelStopCount", -1), oxCircuit.RefuelStopCount);
                Assert.AreEqual(expC["refuelStopIds"].AsArray()[0].AsString(""), oxCircuit.RefuelStopIds[0]);
                Assert.AreEqual(expC.Int("strandedLegCount", -1), oxCircuit.StrandedLegCount);
                Assert.AreEqual(expC.Int("exceedsTankLegCount", -1), oxCircuit.ExceedsTankLegCount);
                var expOres = expC["oresSampled"].AsArray();
                Assert.AreEqual(expOres.Count, oxCircuit.OresSampled.Count);
                for (int oi = 0; oi < expOres.Count; oi++)
                    Assert.AreEqual(expOres[oi].AsString(""), oxCircuit.OresSampled[oi]);
                Assert.AreEqual(expC.Str("feasibilityVerdict", ""), oxCircuit.FeasibilityVerdict);
                Assert.AreEqual(expC.Int("expeditionScore", -1), oxCircuit.ExpeditionScore);

                var oxEco = TacSimOuterBodiesModel.PlanFrontierMiningCircuit(oxDoc, "main_belt_metallic", 0.0, 100.0, 3, 1.0, 80.0);
                var expE = oxSec["circuit100MgEconomy"];
                Assert.AreEqual(expE.Double("totalDistanceAu", -1), oxEco.TotalDistanceAu, 1e-6);
                Assert.AreEqual(expE.Double("totalFlightDays", -1), oxEco.TotalFlightDays, 1e-6);
                Assert.AreEqual(expE.Double("totalMissionDays", -1), oxEco.TotalMissionDays, 1e-6);
                Assert.AreEqual(expE.Double("totalPropellantT", -1), oxEco.TotalPropellantT, 1e-6);
                Assert.AreEqual(expE.Int("refuelStopCount", -1), oxEco.RefuelStopCount);
                Assert.AreEqual(expE.Str("feasibilityVerdict", ""), oxEco.FeasibilityVerdict);
                Assert.AreEqual(expE.Int("expeditionScore", -1), oxEco.ExpeditionScore);

                var oxDeep = TacSimOuterBodiesModel.PlanOuterExpedition(
                    oxDoc,
                    new[] { "main_belt_metallic", "trojan_ice_cluster", "jovian_ice_moon", "trojan_ice_cluster", "main_belt_metallic" },
                    0.0, 500.0, 1.0, 80.0);
                var expD = oxSec["deepStrandedRoute"];
                Assert.AreEqual(expD.Int("legCount", -1), oxDeep.Legs.Count);
                Assert.AreEqual(expD.Double("totalDistanceAu", -1), oxDeep.TotalDistanceAu, 1e-6);
                Assert.AreEqual(expD.Double("totalMissionDays", -1), oxDeep.TotalMissionDays, 1e-6);
                Assert.AreEqual(expD.Double("totalPropellantT", -1), oxDeep.TotalPropellantT, 1e-6);
                Assert.AreEqual(expD.Int("refuelStopCount", -1), oxDeep.RefuelStopCount);
                Assert.AreEqual(expD.Int("strandedLegCount", -1), oxDeep.StrandedLegCount);
                Assert.AreEqual(expD.Int("exceedsTankLegCount", -1), oxDeep.ExceedsTankLegCount);
                Assert.AreEqual(expD.Str("feasibilityVerdict", ""), oxDeep.FeasibilityVerdict);
                Assert.AreEqual(expD.Int("expeditionScore", -1), oxDeep.ExpeditionScore);

                var oxKuiper = TacSimOuterBodiesModel.PlanOuterExpedition(
                    oxDoc,
                    new[] { "main_belt_metallic", "kuiper_dwarf_world" },
                    0.0, 1000.0, 1.0, 80.0);
                var expK = oxSec["kuiperExceedsTank"];
                Assert.AreEqual(expK.Int("legCount", -1), oxKuiper.Legs.Count);
                Assert.AreEqual(expK.Double("totalDistanceAu", -1), oxKuiper.TotalDistanceAu, 1e-6);
                Assert.AreEqual(expK.Double("totalMissionDays", -1), oxKuiper.TotalMissionDays, 1e-6);
                Assert.AreEqual(expK.Double("totalPropellantT", -1), oxKuiper.TotalPropellantT, 1e-6);
                Assert.AreEqual(expK.Int("refuelStopCount", -1), oxKuiper.RefuelStopCount);
                Assert.AreEqual(expK.Int("strandedLegCount", -1), oxKuiper.StrandedLegCount);
                Assert.AreEqual(expK.Int("exceedsTankLegCount", -1), oxKuiper.ExceedsTankLegCount);
                Assert.AreEqual(expK.Str("feasibilityVerdict", ""), oxKuiper.FeasibilityVerdict);
                Assert.AreEqual(expK.Int("expeditionScore", -1), oxKuiper.ExpeditionScore);
            }

            // Multi-Stage Supply-Chain BOM Rollup & Underwater Recipe Rebalancer (engine #57)
            {
                var sbSec = fx["supplyChainBomAndUnderwaterRebalancer"];
                var sbGoods = new List<StudioGoodEntry>
                {
                    new StudioGoodEntry { Id = "metal_ore", Label = "Metal Ore", GoodClass = "raw", ReferenceMajor = 100.0 },
                    new StudioGoodEntry { Id = "metals", Label = "Metals", GoodClass = "trade", ReferenceMajor = 250.0 },
                    new StudioGoodEntry { Id = "alloys", Label = "Alloys", GoodClass = "trade", ReferenceMajor = 450.0 },
                    new StudioGoodEntry { Id = "fittings", Label = "Fittings", GoodClass = "finished", ReferenceMajor = 800.0 },
                };
                var sbDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.bom_test"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""rec.smelt"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Smelt Metals"", ""requires"": [""tacsim.smelter""], ""work_units"": 2, ""inputs"": [{ ""commodity"": ""metal_ore"", ""units"": 2 }], ""outputs"": [{ ""commodity"": ""metals"", ""units"": 1 }] } },
                        ""rec.alloy"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Forge Alloys"", ""requires"": [""tacsim.foundry""], ""work_units"": 3, ""inputs"": [{ ""commodity"": ""metals"", ""units"": 2 }], ""outputs"": [{ ""commodity"": ""alloys"", ""units"": 1 }] } },
                        ""rec.fittings"": { ""kind"": ""recipe"", ""def"": { ""label"": ""Machine Fittings"", ""requires"": [""tacsim.works""], ""work_units"": 4, ""inputs"": [{ ""commodity"": ""alloys"", ""units"": 1 }, { ""commodity"": ""metal_ore"", ""units"": 1 }], ""outputs"": [{ ""commodity"": ""fittings"", ""units"": 1 }] } }
                    }
                }");
                var sbBefore = TacSimSupplyChainModel.Build(sbDoc, sbGoods);
                var expSB = sbSec["beforeFix"];
                Assert.AreEqual(1, sbBefore.UnderwaterRecipeIds.Count);
                Assert.AreEqual(expSB["underwaterIds"].AsArray()[0].AsString(""), sbBefore.UnderwaterRecipeIds[0]);
                var bomB = TacSimSupplyChainModel.ExpandBom(sbBefore, "fittings", 1.0);
                Assert.AreEqual(expSB.Int("chainDepth", -1), bomB.ChainDepth);
                Assert.AreEqual(expSB.Bool("hasCycle", true), bomB.HasCycle);
                Assert.AreEqual(expSB.Double("rawOreUnits", -1), bomB.RawFeedstock[0].Units, 1e-6);
                Assert.AreEqual(expSB.Double("totalRawCostCr", -1), bomB.TotalRawCostCr, 1e-6);
                Assert.AreEqual(expSB.Double("targetValueCr", -1), bomB.TargetValueCr, 1e-6);
                Assert.AreEqual(expSB.Double("endToEndMarginCr", -1), bomB.EndToEndMarginCr, 1e-6);
                Assert.AreEqual(expSB.Double("endToEndMarginPct", -1), bomB.EndToEndMarginPct, 1e-6);
                Assert.AreEqual(expSB.Double("totalChainWorkUnits", -1), bomB.TotalChainWorkUnits, 1e-6);
                Assert.AreEqual(expSB.Double("endToEndCrPerHour", -1), bomB.EndToEndCrPerHour, 1e-6);
            }

            // Passenger Charter Route Yield, Corridor Symmetry & Crew Duty Coverage Matrix (engine #59)
            {
                var ccSec = fx["charterCoverageAndYield"];
                var ccDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.charters.ceres_mix"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""npc.ilya"": { ""kind"": ""npc"", ""def"": { ""name"": ""Ilya Mendes"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c10_slack_line"", ""tier"": ""minor"", ""profile"": { ""command_refs"": [""+sortie""] } } },
                        ""crew.ilya"": { ""kind"": ""crew_offer"", ""def"": { ""npc"": ""npc.ilya"", ""terms"": { ""schema"": 1, ""port"": ""ceres"", ""mission_scope"": ""subordinate_operator"", ""duties"": [""mining"", ""recovery""] } } },
                        ""npc.nadia"": { ""kind"": ""npc"", ""def"": { ""name"": ""Nadia Okafor"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c10_slack_line"", ""tier"": ""minor"", ""profile"": { ""command_refs"": [""+passage""] } } },
                        ""passenger.nadia"": { ""kind"": ""passenger"", ""def"": { ""npc"": ""npc.nadia"", ""origin"": ""ceres"", ""destination"": ""stickney"", ""opening_fare_minor"": 30000, ""max_fare_minor"": 50000, ""funding_minor"": 55000 } },
                        ""npc.tomas"": { ""kind"": ""npc"", ""def"": { ""name"": ""Tomas Lind"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c10_slack_line"", ""tier"": ""minor"", ""profile"": { ""command_refs"": [""+passage""] } } },
                        ""passenger.tomas"": { ""kind"": ""passenger"", ""def"": { ""npc"": ""npc.tomas"", ""origin"": ""ceres"", ""destination"": ""vesta"", ""opening_fare_minor"": 40000, ""max_fare_minor"": 55000, ""funding_minor"": 60000 } }
                    }
                }");
                var expB = ccSec["beforeSeed"];
                var ccBefore = TacSimCharterContractAuditModel.AnalyzeCoverageAndYield(ccDoc);
                Assert.AreEqual(expB.Int("crewCount", -1), ccBefore.CrewCount);
                Assert.AreEqual(expB.Int("passengerCount", -1), ccBefore.PassengerCount);
                Assert.AreEqual(expB.Int("coveredDutyCount", -1), ccBefore.CoveredDutyCount);
                Assert.AreEqual(expB.Int("dutyCoveragePct", -1), ccBefore.DutyCoveragePct);
                var expMiss = expB["missingDuties"].AsArray();
                Assert.AreEqual(expMiss.Count, ccBefore.MissingDuties.Count);
                for (int i = 0; i < expMiss.Count; i++)
                    Assert.AreEqual(expMiss[i].AsString(""), ccBefore.MissingDuties[i]);
                Assert.AreEqual(expB.Int("distinctDirectedRouteCount", -1), ccBefore.DistinctDirectedRouteCount);
                var expOutbound = expB["outboundOnlyRoutes"].AsArray();
                Assert.AreEqual(expOutbound.Count, ccBefore.OutboundOnlyRoutes.Count);
                for (int i = 0; i < expOutbound.Count; i++)
                    Assert.AreEqual(expOutbound[i].AsString(""), ccBefore.OutboundOnlyRoutes[i]);
                Assert.AreEqual(expB.Int("returnCoveragePct", -1), ccBefore.ReturnCoveragePct);
                Assert.AreEqual(expB.Long("totalOpeningFarePoolCr", -1), ccBefore.TotalOpeningFarePoolCr);
                Assert.AreEqual(expB.Long("totalMaxFarePoolCr", -1), ccBefore.TotalMaxFarePoolCr);
                Assert.AreEqual(expB.Long("totalFundingPoolCr", -1), ccBefore.TotalFundingPoolCr);
                Assert.AreEqual(expB.Long("avgOpeningFareCr", -1), ccBefore.AvgOpeningFareCr);
                Assert.AreEqual(expB.Long("avgMaxFareCr", -1), ccBefore.AvgMaxFareCr);
                Assert.AreEqual(expB.Double("avgHeadroomPct", -1), ccBefore.AvgHeadroomPct, 1e-6);
                var nadia = ccBefore.Routes.Find(r => r.EntryId == "passenger.nadia");
                Assert.AreEqual(expB.Long("nadiaHeadroomCr", -1), nadia.NegotiationHeadroomCr);
                Assert.AreEqual(expB.Double("nadiaHeadroomPct", -1), nadia.HeadroomPct, 1e-6);
                Assert.AreEqual(expB.Long("nadiaBufferCr", -1), nadia.BankrollBufferCr);
                var tomas = ccBefore.Routes.Find(r => r.EntryId == "passenger.tomas");
                Assert.AreEqual(expB.Long("tomasHeadroomCr", -1), tomas.NegotiationHeadroomCr);
                Assert.AreEqual(expB.Double("tomasHeadroomPct", -1), tomas.HeadroomPct, 1e-6);
                Assert.AreEqual(expB.Int("charterReadinessScore", -1), ccBefore.CharterReadinessScore);

                var expA = ccSec["afterSeed"];
            }

            // Mining Tool 9-Cell Field Envelope Benchmark & Same-Role Preset Ranker (engine #61)
            {
                var mbSec = fx["miningToolBenchmarkAndPresetRanker"];
                var mbDrillDoc = JsonNode.Parse(@"{ ""version"": 1, ""id"": ""tacsim.tool.slow_drill"", ""label"": ""Worn Drill"", ""role"": { ""drill"": { ""cycle_s"": 3600, ""rock_factor"": 2, ""energy_cu"": 4000, ""yield_t"": { ""lean"": 1, ""fair"": 1, ""rich"": 2 } } } }");
                var mbBatDoc = JsonNode.Parse(@"{ ""version"": 1, ""id"": ""tacsim.tool.short_battery"", ""label"": ""Short Cell"", ""role"": { ""battery"": { ""capacity_cu"": 16000, ""bay_recharge_cu_per_ic_hour"": 25000, ""drive_cu_per_nominal_cell"": 20, ""reserve_permille"": 100 } } }");

                var expDB = mbSec["drillBefore"];
                var mbDrillB = TacSimResourceToolAuditModel.BenchmarkMiningToolMatrix(mbDrillDoc, 8);
                Assert.AreEqual(expDB.Int("reachableCellCount", -1), mbDrillB.ReachableCellCount);
                Assert.AreEqual(expDB.Double("avgTonnesPerHour", -1), mbDrillB.AvgTonnesPerHour, 1e-6);
                Assert.AreEqual(expDB.Int("avgShiftRevenueCr", -1), mbDrillB.AvgShiftRevenueCr);
                Assert.AreEqual(expDB.Int("peakShiftRevenueCr", -1), mbDrillB.PeakShiftRevenueCr);
                Assert.AreEqual(expDB.Str("bestCellLabel", ""), mbDrillB.BestCellLabel);
                Assert.AreEqual(expDB.Str("dominantBottleneck", ""), mbDrillB.DominantBottleneck);
                var expDP = expDB["presetOrder"].AsArray();
                var expDR = expDB["presetAvgRevenues"].AsArray();
                for (int i = 0; i < expDP.Count; i++)
                {
                    Assert.AreEqual(expDP[i].AsString(""), mbDrillB.PresetBenchmarks[i].PresetId);
                    Assert.AreEqual(expDR[i].AsInt(), mbDrillB.PresetBenchmarks[i].AvgShiftRevenueCr);
                }
                Assert.AreEqual(expDB.Str("bestPresetId", ""), mbDrillB.BestPresetId);
                Assert.AreEqual(expDB.Int("revenueDeltaVsBestPresetCr", 0), mbDrillB.RevenueDeltaVsBestPresetCr);
                Assert.AreEqual(expDB.Int("currentRank", -1), mbDrillB.CurrentRank);
                Assert.AreEqual(expDB.Int("benchmarkScore", -1), mbDrillB.BenchmarkScore);

                var expDA = mbSec["drillAfter"];
                var mbDrillOptDoc = TacSimResourceToolAuditModel.ApplyOptimalMiningPreset(mbDrillDoc, out string dPid, out int dGain, 8);
                Assert.AreEqual(expDA.Str("appliedPresetId", ""), dPid);
                Assert.AreEqual(expDA.Int("expectedGainCr", -1), dGain);
                TacSimResourceToolAuditModel.ApplyOptimalMiningPreset(mbDrillOptDoc, out string dPid2, out _, 8);
                Assert.AreEqual(string.Empty, dPid2);
                var mbDrillA = TacSimResourceToolAuditModel.BenchmarkMiningToolMatrix(mbDrillOptDoc, 8);
                Assert.AreEqual(expDA.Double("avgTonnesPerHour", -1), mbDrillA.AvgTonnesPerHour, 1e-6);
                Assert.AreEqual(expDA.Int("avgShiftRevenueCr", -1), mbDrillA.AvgShiftRevenueCr);
                Assert.AreEqual(expDA.Int("peakShiftRevenueCr", -1), mbDrillA.PeakShiftRevenueCr);
                Assert.AreEqual(expDA.Int("currentRank", -1), mbDrillA.CurrentRank);
                Assert.AreEqual(expDA.Int("benchmarkScore", -1), mbDrillA.BenchmarkScore);

                var expBB = mbSec["batteryBefore"];
                var mbBatB = TacSimResourceToolAuditModel.BenchmarkMiningToolMatrix(mbBatDoc, 8);
                Assert.AreEqual(expBB.Int("reachableCellCount", -1), mbBatB.ReachableCellCount);
                Assert.AreEqual(expBB.Double("avgTonnesPerHour", -1), mbBatB.AvgTonnesPerHour, 1e-6);
                Assert.AreEqual(expBB.Int("avgShiftRevenueCr", -1), mbBatB.AvgShiftRevenueCr);
                Assert.AreEqual(expBB.Int("peakShiftRevenueCr", -1), mbBatB.PeakShiftRevenueCr);
                Assert.AreEqual(expBB.Int("rangeLimitedCount", -1), mbBatB.RangeLimitedCount);
                Assert.AreEqual(expBB.Int("batteryLimitedCount", -1), mbBatB.BatteryLimitedCount);
                Assert.AreEqual(expBB.Str("dominantBottleneck", ""), mbBatB.DominantBottleneck);
                var expBP = expBB["presetOrder"].AsArray();
                var expBR = expBB["presetAvgRevenues"].AsArray();
                for (int i = 0; i < expBP.Count; i++)
                {
                    Assert.AreEqual(expBP[i].AsString(""), mbBatB.PresetBenchmarks[i].PresetId);
                    Assert.AreEqual(expBR[i].AsInt(), mbBatB.PresetBenchmarks[i].AvgShiftRevenueCr);
                }
                Assert.AreEqual(expBB.Str("bestPresetId", ""), mbBatB.BestPresetId);
                Assert.AreEqual(expBB.Int("revenueDeltaVsBestPresetCr", 0), mbBatB.RevenueDeltaVsBestPresetCr);
                Assert.AreEqual(expBB.Int("currentRank", -1), mbBatB.CurrentRank);
                Assert.AreEqual(expBB.Int("benchmarkScore", -1), mbBatB.BenchmarkScore);

                var expBA = mbSec["batteryAfter"];
                var mbBatOptDoc = TacSimResourceToolAuditModel.ApplyOptimalMiningPreset(mbBatDoc, out string bPid, out int bGain, 8);
                Assert.AreEqual(expBA.Str("appliedPresetId", ""), bPid);
                Assert.AreEqual(expBA.Int("expectedGainCr", -1), bGain);
                var mbBatA = TacSimResourceToolAuditModel.BenchmarkMiningToolMatrix(mbBatOptDoc, 8);
                Assert.AreEqual(expBA.Int("reachableCellCount", -1), mbBatA.ReachableCellCount);
                Assert.AreEqual(expBA.Double("avgTonnesPerHour", -1), mbBatA.AvgTonnesPerHour, 1e-6);
                Assert.AreEqual(expBA.Int("avgShiftRevenueCr", -1), mbBatA.AvgShiftRevenueCr);
                Assert.AreEqual(expBA.Int("peakShiftRevenueCr", -1), mbBatA.PeakShiftRevenueCr);
                Assert.AreEqual(expBA.Str("bestCellLabel", ""), mbBatA.BestCellLabel);
                Assert.AreEqual(expBA.Str("dominantBottleneck", ""), mbBatA.DominantBottleneck);
                Assert.AreEqual(expBA.Int("currentRank", -1), mbBatA.CurrentRank);
                Assert.AreEqual(expBA.Int("benchmarkScore", -1), mbBatA.BenchmarkScore);
            }

            // Rhai Mind Script Call-Graph Reachability, Memory Hygiene & Dead-Function Pruner (engine #63)
            {
                var cgSec = fx["mindScriptCallGraphAndPruner"];
                string cgDirty = string.Join("\n", new[]
                {
                    "fn helper_live(v) {",
                    "    return contact(v, 1);",
                    "}",
                    "",
                    "fn dead_legacy_scan(v) {",
                    "    let x = range_to(v, 0);",
                    "    return x;",
                    "}",
                    "",
                    "fn dead_helper_chain(v) {",
                    "    return dead_legacy_scan(v);",
                    "}",
                    "",
                    "fn think(v, c) {",
                    "    this.last_target = 1;",
                    "    let prev = this.last_target;",
                    "    this.unused_debug = 42;",
                    "    let ghost = this.never_set;",
                    "    let foe = this.helper_live(v);",
                    "    if foe != () && prev > 0 && ghost == () {",
                    "        lock(foe.id);",
                    "        fire(0, 1);",
                    "    }",
                    "    trace(\"ok\");",
                    "}",
                });
                void AssertStrList(JsonNode expArrNode, List<string> actual)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var expB = cgSec["beforePrune"];
                var cgBefore = TacSimMindScriptModel.AuditCallGraph(cgDirty);
                AssertStrList(expB["definedFunctions"], cgBefore.DefinedFunctions);
                AssertStrList(expB["reachableFunctions"], cgBefore.ReachableFunctions);
                AssertStrList(expB["deadFunctions"], cgBefore.DeadFunctions);
                Assert.AreEqual(expB.Int("callEdgeCount", -1), cgBefore.CallEdgeCount);
                Assert.AreEqual(expB.Int("maxCallDepth", -1), cgBefore.MaxCallDepth);
                Assert.AreEqual(expB.Bool("hasRecursion", true), cgBefore.HasRecursion);
                AssertStrList(expB["writtenMemoryKeys"], cgBefore.WrittenMemoryKeys);
                AssertStrList(expB["readMemoryKeys"], cgBefore.ReadMemoryKeys);
                AssertStrList(expB["writeOnlyMemoryKeys"], cgBefore.WriteOnlyMemoryKeys);
                AssertStrList(expB["uninitializedMemoryReads"], cgBefore.UninitializedMemoryReads);
                Assert.AreEqual(expB.Int("cyclomaticComplexity", -1), cgBefore.CyclomaticComplexity);
                Assert.AreEqual(expB.Int("qualityScore", -1), cgBefore.QualityScore);

                var expA = cgSec["afterPrune"];
                string cgPrunedSrc = TacSimMindScriptModel.PruneDeadFunctions(cgDirty, out var prunedFns, out int bytesSaved);
                AssertStrList(expA["prunedFunctions"], prunedFns);
                Assert.AreEqual(expA.Int("bytesSaved", -1), bytesSaved);
                TacSimMindScriptModel.PruneDeadFunctions(cgPrunedSrc, out var prunedFns2, out _);
                Assert.AreEqual(expA.Int("secondPruneCount", -1), prunedFns2.Count);
                var cgAfter = TacSimMindScriptModel.AuditCallGraph(cgPrunedSrc);
                Assert.AreEqual(0, cgAfter.DeadFunctions.Count);
                Assert.AreEqual(expA.Int("qualityScore", -1), cgAfter.QualityScore);

                var expR = cgSec["recursionCase"];
                var cgRec = TacSimMindScriptModel.AuditCallGraph(
                    "fn ping(n) { return pong(n); }\nfn pong(n) { return ping(n); }\nfn think(v, c) { ping(1); hold(); }");
                Assert.AreEqual(expR.Bool("hasRecursion", false), cgRec.HasRecursion);
                Assert.AreEqual(expR.Int("maxCallDepth", -1), cgRec.MaxCallDepth);
                Assert.AreEqual(expR.Int("qualityScore", -1), cgRec.QualityScore);
            }

            // Station Structural Resilience (Articulation Chokes, Bridge Corridors & 1-Click Bypass Linker, engine #64)
            {
                var srSec = fx["stationStructuralResilienceAndBypass"];
                var spineDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.resilience_test"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""structure.hub"": {
                            ""kind"": ""structure"",
                            ""def"": {
                                ""name"": ""Spine Hub"",
                                ""floors"": [
                                    { ""index"": 0, ""name"": ""Dock Deck"", ""z_offset_m"": 0, ""height_m"": 4.5 },
                                    { ""index"": 1, ""name"": ""Ops Deck"", ""z_offset_m"": 4.5, ""height_m"": 4.5 }
                                ]
                            }
                        },
                        ""room.airlock"": { ""kind"": ""room"", ""def"": { ""name"": ""Docking Airlock"", ""kind"": ""indoor"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                        ""room.concourse"": { ""kind"": ""room"", ""def"": { ""name"": ""Central Concourse"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[20, 0], [30, 10]] } } },
                        ""room.market"": { ""kind"": ""room"", ""def"": { ""name"": ""Market Hall"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[40, 0], [50, 10]] } } },
                        ""room.clinic"": { ""kind"": ""room"", ""def"": { ""name"": ""Med Bay"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[40, 20], [50, 30]] } } },
                        ""room.reactor"": { ""kind"": ""room"", ""def"": { ""name"": ""Reactor Bay"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[60, 0], [70, 10]] } } },
                        ""room.ops"": { ""kind"": ""room"", ""def"": { ""name"": ""Operations Deck"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[20, 0], [30, 10]] } } },
                        ""exit.e1"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.airlock"", ""to"": ""room.concourse"", ""names"": [""east"", ""west""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.e2"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.concourse"", ""to"": ""room.market"", ""names"": [""east"", ""west""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.e3"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.market"", ""to"": ""room.clinic"", ""names"": [""north"", ""south""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.e4"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.market"", ""to"": ""room.reactor"", ""names"": [""east"", ""west""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.e5"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.concourse"", ""to"": ""room.ops"", ""names"": [""up"", ""down""], ""portal"": { ""mode"": ""stair"" } } }
                    }
                }");

                var srBefore = TacSimStationWalkabilityModel.AnalyzeStructuralResilience(TacSimStationLayoutModel.ParseBlueprint(spineDoc));
                var expB = srSec["beforeBypass"];
                Assert.AreEqual(expB.Int("publicRoomCount", -1), srBefore.PublicRoomCount);
                Assert.AreEqual(expB.Int("reachablePublicCount", -1), srBefore.ReachablePublicCount);
                Assert.AreEqual(expB.Bool("singleEgressRisk", false), srBefore.SingleEgressRisk);
                var expApIds = expB["articulationRoomIds"].AsArray();
                Assert.AreEqual(expApIds.Count, srBefore.ArticulationPoints.Count);
                for (int i = 0; i < expApIds.Count; i++)
                {
                    Assert.AreEqual(expApIds[i].AsString(""), srBefore.ArticulationPoints[i].RoomId);
                    Assert.AreEqual(expB["articulationIsolatedCounts"].AsArray()[i].AsInt(-1), srBefore.ArticulationPoints[i].IsolatedCount);
                }
                var expBrIds = expB["bridgeExitIds"].AsArray();
                Assert.AreEqual(expBrIds.Count, srBefore.BridgeCorridors.Count);
                for (int i = 0; i < expBrIds.Count; i++)
                    Assert.AreEqual(expBrIds[i].AsString(""), srBefore.BridgeCorridors[i].ExitId);
                Assert.AreEqual(expB.Int("vulnerableRoomCount", -1), srBefore.VulnerableRoomIds.Count);
                Assert.AreEqual(expB.Int("redundantRoomCount", -1), srBefore.RedundantRoomCount);
                Assert.AreEqual(expB.Double("redundancyPct", -1), srBefore.RedundancyPct, 0.01);
                Assert.AreEqual(expB.Int("resilienceScore", -1), srBefore.ResilienceScore);
                Assert.IsNotNull(srBefore.RecommendedBypass);
                Assert.AreEqual(expB.Str("recFromRoomId", ""), srBefore.RecommendedBypass.FromRoomId);
                Assert.AreEqual(expB.Str("recToRoomId", ""), srBefore.RecommendedBypass.ToRoomId);
                Assert.AreEqual(expB.Str("recTargetChokeId", ""), srBefore.RecommendedBypass.TargetChokeId);
                Assert.AreEqual(expB.Bool("recSameDeck", false), srBefore.RecommendedBypass.SameDeck);
                Assert.AreEqual(expB.Double("recDistanceM", -1), srBefore.RecommendedBypass.DistanceM, 0.01);

                var bp1Doc = TacSimStationWalkabilityModel.LinkRedundantBypassCorridor(
                    spineDoc, out string bp1Exit, out string bp1From, out string bp1To, out string bp1Choke);
                Assert.IsFalse(string.IsNullOrEmpty(bp1Exit));
                Assert.AreEqual(expB.Str("recFromRoomId", ""), bp1From);
                Assert.AreEqual(expB.Str("recToRoomId", ""), bp1To);
                Assert.AreEqual(expB.Str("recTargetChokeId", ""), bp1Choke);

                var srAfter1 = TacSimStationWalkabilityModel.AnalyzeStructuralResilience(TacSimStationLayoutModel.ParseBlueprint(bp1Doc));
                var expA1 = srSec["afterFirstBypass"];
                var expAp1 = expA1["articulationRoomIds"].AsArray();
                Assert.AreEqual(expAp1.Count, srAfter1.ArticulationPoints.Count);
                for (int i = 0; i < expAp1.Count; i++)
                {
                    Assert.AreEqual(expAp1[i].AsString(""), srAfter1.ArticulationPoints[i].RoomId);
                    Assert.AreEqual(expA1["articulationIsolatedCounts"].AsArray()[i].AsInt(-1), srAfter1.ArticulationPoints[i].IsolatedCount);
                }
                var expBr1 = expA1["bridgeExitIds"].AsArray();
                Assert.AreEqual(expBr1.Count, srAfter1.BridgeCorridors.Count);
                for (int i = 0; i < expBr1.Count; i++)
                    Assert.AreEqual(expBr1[i].AsString(""), srAfter1.BridgeCorridors[i].ExitId);
                Assert.AreEqual(expA1.Int("redundantRoomCount", -1), srAfter1.RedundantRoomCount);
                Assert.AreEqual(expA1.Double("redundancyPct", -1), srAfter1.RedundancyPct, 0.01);
                Assert.AreEqual(expA1.Int("resilienceScore", -1), srAfter1.ResilienceScore);
                Assert.IsNotNull(srAfter1.RecommendedBypass);
                Assert.AreEqual(expA1.Str("nextRecFromRoomId", ""), srAfter1.RecommendedBypass.FromRoomId);
                Assert.AreEqual(expA1.Str("nextRecToRoomId", ""), srAfter1.RecommendedBypass.ToRoomId);
                Assert.AreEqual(expA1.Str("nextRecTargetChokeId", ""), srAfter1.RecommendedBypass.TargetChokeId);
                Assert.AreEqual(expA1.Double("nextRecDistanceM", -1), srAfter1.RecommendedBypass.DistanceM, 0.01);

                var bp2Doc = TacSimStationWalkabilityModel.LinkRedundantBypassCorridor(
                    bp1Doc, out string bp2Exit, out _, out _, out _);
                Assert.IsFalse(string.IsNullOrEmpty(bp2Exit));
                var srAfter2 = TacSimStationWalkabilityModel.AnalyzeStructuralResilience(TacSimStationLayoutModel.ParseBlueprint(bp2Doc));
                var expA2 = srSec["afterSecondBypass"];
                Assert.AreEqual(expA2.Int("articulationCount", -1), srAfter2.ArticulationPoints.Count);
                Assert.AreEqual(expA2.Int("bridgeCount", -1), srAfter2.BridgeCorridors.Count);
                Assert.AreEqual(expA2.Int("redundantRoomCount", -1), srAfter2.RedundantRoomCount);
                Assert.AreEqual(expA2.Double("redundancyPct", -1), srAfter2.RedundancyPct, 0.01);
                Assert.AreEqual(expA2.Int("resilienceScore", -1), srAfter2.ResilienceScore);

                var ringDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.ring_hub"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""structure.ring"": { ""kind"": ""structure"", ""def"": { ""name"": ""Ring"", ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                        ""room.airlock_a"": { ""kind"": ""room"", ""def"": { ""name"": ""Airlock A"", ""kind"": ""indoor"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.ring"", 0] }, ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                        ""room.airlock_b"": { ""kind"": ""room"", ""def"": { ""name"": ""Airlock B"", ""kind"": ""indoor"", ""markers"": [""airlock""], ""surface"": { ""floor"": [""structure.ring"", 0] }, ""footprint"": { ""rect"": [[20, 20], [30, 30]] } } },
                        ""room.hall_n"": { ""kind"": ""room"", ""def"": { ""name"": ""North Hall"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.ring"", 0] }, ""footprint"": { ""rect"": [[20, 0], [30, 10]] } } },
                        ""room.hall_s"": { ""kind"": ""room"", ""def"": { ""name"": ""South Hall"", ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.ring"", 0] }, ""footprint"": { ""rect"": [[0, 20], [10, 30]] } } },
                        ""exit.r1"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.airlock_a"", ""to"": ""room.hall_n"", ""names"": [""e"", ""w""] } },
                        ""exit.r2"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.hall_n"", ""to"": ""room.airlock_b"", ""names"": [""s"", ""n""] } },
                        ""exit.r3"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.airlock_b"", ""to"": ""room.hall_s"", ""names"": [""w"", ""e""] } },
                        ""exit.r4"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.hall_s"", ""to"": ""room.airlock_a"", ""names"": [""n"", ""s""] } }
                    }
                }");
                var srRing = TacSimStationWalkabilityModel.AnalyzeStructuralResilience(TacSimStationLayoutModel.ParseBlueprint(ringDoc));
                var expRing = srSec["dualEgressRing"];
                Assert.AreEqual(expRing.Bool("singleEgressRisk", true), srRing.SingleEgressRisk);
                Assert.AreEqual(expRing.Int("articulationCount", -1), srRing.ArticulationPoints.Count);
                Assert.AreEqual(expRing.Int("bridgeCount", -1), srRing.BridgeCorridors.Count);
                Assert.AreEqual(expRing.Int("redundantRoomCount", -1), srRing.RedundantRoomCount);
                Assert.AreEqual(expRing.Double("redundancyPct", -1), srRing.RedundancyPct, 0.01);
                Assert.AreEqual(expRing.Int("resilienceScore", -1), srRing.ResilienceScore);
                Assert.IsNull(srRing.RecommendedBypass);
            }

            // Ship Mission Endurance Delta-V Envelope & 1-Click Tank/Provisions Auto-Sizer (engine #66)
            {
                var smSec = fx["shipMissionEnvelopeAndTankSizer"];
                var courierDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.belt_courier"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.unit.belt_courier"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Belt Courier"",
                                ""class"": ""hauler"",
                                ""logistics"": {
                                    ""dry_mass_t"": 240,
                                    ""stowage"": {
                                        ""cargo"": { ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 100000, ""si.volume_l"": 100000 } },
                                        ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 30000, ""si.volume_l"": 30000 } },
                                        ""provisions"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 60, ""si.volume_l"": 150 } }
                                    },
                                    ""berths"": 4,
                                    ""occupant_allowance_kg"": 100,
                                    ""payload_ceiling_kg"": 132000,
                                    ""drive"": {
                                        ""class"": ""coast_hauler"",
                                        ""law"": { ""flip"": { ""accel_mg"": 500, ""exhaust_kms"": 15000, ""landing_accel_mg"": 50 } }
                                    }
                                }
                            }
                        }
                    }
                }");

                var smInB = TacSimShipLogisticsRailAuditModel.AnalyzeMissionEnvelope(courierDoc, "inner_corridor");
                var expIB = smSec["innerBefore"];
                Assert.IsTrue(smInB.HasMissionProfile);
                Assert.AreEqual(5, smInB.LoadCurve.Count);
                Assert.AreEqual(expIB.Double("wetToDryMassRatio", -1), smInB.WetToDryMassRatio, 0.01);
                Assert.AreEqual(expIB.Double("propellantMassFractionPct", -1), smInB.PropellantMassFractionPct, 0.01);
                Assert.AreEqual(expIB.Double("unladenDeltaVKms", -1), smInB.UnladenDeltaVKms, 0.01);
                Assert.AreEqual(expIB.Double("fullLoadDeltaVKms", -1), smInB.FullLoadDeltaVKms, 0.01);
                Assert.AreEqual(expIB.Double("unladenMaxRangeAu", -1), smInB.UnladenMaxRangeAu, 0.01);
                Assert.AreEqual(expIB.Double("fullLoadMaxRangeAu", -1), smInB.FullLoadMaxRangeAu, 0.01);
                Assert.AreEqual(expIB.Double("fullLoadRoundTripAu", -1), smInB.FullLoadRoundTripAu, 0.01);
                Assert.AreEqual(expIB.Int("oneWayClearedCount", -1), smInB.OneWayClearedCount);
                Assert.AreEqual(expIB.Int("roundTripClearedCount", -1), smInB.RoundTripClearedCount);
                Assert.AreEqual(expIB.Int("requiredPropellantT", -1), smInB.RequiredPropellantT);
                Assert.AreEqual(expIB.Double("propellantDeficitT", -1), smInB.PropellantDeficitT, 0.01);
                Assert.AreEqual(expIB.Int("requiredProvisionsKg", -1), smInB.RequiredProvisionsKg);
                Assert.AreEqual(expIB.Int("provisionsDeficitKg", -1), smInB.ProvisionsDeficitKg);
                Assert.AreEqual(expIB.Int("enduranceScore", -1), smInB.EnduranceScore);

                var inSizedDoc = TacSimShipLogisticsRailAuditModel.AutoSizeForMission(courierDoc, out var inRes, "inner_corridor");
                var expIA = smSec["innerAfter"];
                Assert.IsTrue(inRes.Resized);
                Assert.AreEqual(expIA.Double("nextPropellantT", -1), inRes.NextPropellantT, 0.01);
                Assert.AreEqual(expIA.Int("nextProvisionsKg", -1), inRes.NextProvisionsKg);
                Assert.AreEqual(expIA.Long("nextPayloadCeilingKg", -1), inRes.NextPayloadCeilingKg);
                Assert.AreEqual(0, TacSimShipLogisticsRailAuditModel.Analyze(inSizedDoc).ErrorCount);
                TacSimShipLogisticsRailAuditModel.AutoSizeForMission(inSizedDoc, out var inRes2, "inner_corridor");
                Assert.IsFalse(inRes2.Resized);

                var smInA = TacSimShipLogisticsRailAuditModel.AnalyzeMissionEnvelope(inSizedDoc, "inner_corridor");
                Assert.AreEqual(expIA.Double("wetToDryMassRatio", -1), smInA.WetToDryMassRatio, 0.01);
                Assert.AreEqual(expIA.Double("propellantMassFractionPct", -1), smInA.PropellantMassFractionPct, 0.01);
                Assert.AreEqual(expIA.Double("fullLoadDeltaVKms", -1), smInA.FullLoadDeltaVKms, 0.01);
                Assert.AreEqual(expIA.Double("fullLoadMaxRangeAu", -1), smInA.FullLoadMaxRangeAu, 0.01);
                Assert.AreEqual(expIA.Double("fullLoadRoundTripAu", -1), smInA.FullLoadRoundTripAu, 0.01);
                Assert.AreEqual(expIA.Int("oneWayClearedCount", -1), smInA.OneWayClearedCount);
                Assert.AreEqual(expIA.Int("roundTripClearedCount", -1), smInA.RoundTripClearedCount);
                Assert.AreEqual(expIA.Int("enduranceScore", -1), smInA.EnduranceScore);

                var smDeepB = TacSimShipLogisticsRailAuditModel.AnalyzeMissionEnvelope(inSizedDoc, "deep_roundtrip");
                var expDB = smSec["deepBefore"];
                Assert.AreEqual(expDB.Int("requiredPropellantT", -1), smDeepB.RequiredPropellantT);
                Assert.AreEqual(expDB.Double("propellantDeficitT", -1), smDeepB.PropellantDeficitT, 0.01);
                Assert.AreEqual(expDB.Int("enduranceScore", -1), smDeepB.EnduranceScore);

                var deepSizedDoc = TacSimShipLogisticsRailAuditModel.AutoSizeForMission(inSizedDoc, out var deepRes, "deep_roundtrip");
                var expDA = smSec["deepAfter"];
                Assert.IsTrue(deepRes.Resized);
                Assert.AreEqual(expDA.Double("nextPropellantT", -1), deepRes.NextPropellantT, 0.01);
                Assert.AreEqual(expDA.Long("nextPayloadCeilingKg", -1), deepRes.NextPayloadCeilingKg);
                Assert.AreEqual(0, TacSimShipLogisticsRailAuditModel.Analyze(deepSizedDoc).ErrorCount);

                var smDeepA = TacSimShipLogisticsRailAuditModel.AnalyzeMissionEnvelope(deepSizedDoc, "deep_roundtrip");
                Assert.AreEqual(expDA.Double("wetToDryMassRatio", -1), smDeepA.WetToDryMassRatio, 0.01);
                Assert.AreEqual(expDA.Double("propellantMassFractionPct", -1), smDeepA.PropellantMassFractionPct, 0.01);
                Assert.AreEqual(expDA.Double("unladenDeltaVKms", -1), smDeepA.UnladenDeltaVKms, 0.01);
                Assert.AreEqual(expDA.Double("fullLoadDeltaVKms", -1), smDeepA.FullLoadDeltaVKms, 0.01);
                Assert.AreEqual(expDA.Double("unladenMaxRangeAu", -1), smDeepA.UnladenMaxRangeAu, 0.01);
                Assert.AreEqual(expDA.Double("fullLoadMaxRangeAu", -1), smDeepA.FullLoadMaxRangeAu, 0.01);
                Assert.AreEqual(expDA.Double("fullLoadRoundTripAu", -1), smDeepA.FullLoadRoundTripAu, 0.01);
                Assert.AreEqual(expDA.Int("oneWayClearedCount", -1), smDeepA.OneWayClearedCount);
                Assert.AreEqual(expDA.Int("roundTripClearedCount", -1), smDeepA.RoundTripClearedCount);
                Assert.AreEqual(expDA.Int("enduranceScore", -1), smDeepA.EnduranceScore);
            }

            // Goods Catalog Value-Chain Price-Tier Inversion Auditor & 1-Click Normalizer (engine #67)
            {
                var gvSec = fx["goodsValueChainAndPriceNormalizer"];
                var dirtyGoodsDoc = JsonNode.Parse(@"{
                    ""version"": 10,
                    ""goods"": [
                        { ""id"": ""metal_ore"", ""label"": ""Metal Ore"", ""family"": ""metals"", ""class"": ""trade"", ""stowage"": ""stow.ore"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 500 }, ""reference_major"": 70 },
                        { ""id"": ""metals"", ""label"": ""Metal Concentrate"", ""family"": ""metals"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 140 },
                        { ""id"": ""ice_ore"", ""label"": ""Ice Ore"", ""family"": ""volatiles"", ""class"": ""trade"", ""stowage"": ""stow.ore"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 1000 }, ""reference_major"": 50 },
                        { ""id"": ""volatiles"", ""label"": ""Water Ice"", ""family"": ""volatiles"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 1400 }, ""reference_major"": 40 },
                        { ""id"": ""rare_ingot"", ""label"": ""Rare Ingot"", ""family"": ""exotics"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 300 }, ""reference_major"": 4000 }
                    ]
                }");
                var gvBefore = TacSimGoodsAuditModel.AnalyzeValueChain(dirtyGoodsDoc);
                var expB = gvSec["beforeNormalize"];
                Assert.AreEqual(expB.Int("totalAnalyzedGoods", -1), gvBefore.TotalAnalyzedGoods);
                Assert.AreEqual(expB.Int("oreCount", -1), gvBefore.OreCount);
                Assert.AreEqual(expB.Int("refinedCount", -1), gvBefore.RefinedCount);
                Assert.AreEqual(expB.Int("oreAvgCrPerTonne", -1), gvBefore.OreAvgCrPerTonne);
                Assert.AreEqual(expB.Int("refinedAvgCrPerTonne", -1), gvBefore.RefinedAvgCrPerTonne);
                Assert.AreEqual(expB.Double("overallRefinedToOreRatio", -1), gvBefore.OverallRefinedToOreRatio, 0.01);
                Assert.AreEqual(expB.Int("healthyLinkCount", -1), gvBefore.HealthyLinkCount);
                Assert.AreEqual(expB.Int("underBreakEvenCount", -1), gvBefore.UnderBreakEvenCount);
                Assert.AreEqual(expB.Int("invertedLinkCount", -1), gvBefore.InvertedLinkCount);
                Assert.AreEqual(expB.Int("holdOutlierCount", -1), gvBefore.HoldOutlierCount);
                Assert.AreEqual(expB.Double("metalsLinkRatio", -1), gvBefore.Links[0].MillRatio, 0.01);
                Assert.AreEqual(expB.Str("metalsLinkStatus", ""), gvBefore.Links[0].Status);
                Assert.AreEqual(expB.Int("metalsRecommendedMajor", -1), gvBefore.Links[0].RecommendedRefMajor);
                Assert.AreEqual(expB.Double("volatilesLinkRatio", -1), gvBefore.Links[1].MillRatio, 0.01);
                Assert.AreEqual(expB.Str("volatilesLinkStatus", ""), gvBefore.Links[1].Status);
                Assert.AreEqual(expB.Int("volatilesRecommendedMajor", -1), gvBefore.Links[1].RecommendedRefMajor);
                Assert.AreEqual(expB.Str("outlierGoodId", ""), gvBefore.HoldOutliers[0].GoodId);
                Assert.AreEqual(expB.Int("outlierMaxSafeMajor", -1), gvBefore.HoldOutliers[0].MaxSafeRefMajor);
                Assert.AreEqual(expB.Int("valueChainScore", -1), gvBefore.ValueChainScore);

            }

            // Corridor Network Service Readiness Auditor & 1-Click Return/Services Healer (engine #68)
            {
                var csSec = fx["corridorEssentialServicesAndReturnHealer"];
                var dirtyLaneDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.service_heal_golden"", ""version"": 1 },
                    ""entries"": {
                        ""ceres_freeport"": { ""kind"": ""location"", ""def"": { ""label"": ""Ceres Freeport"", ""body"": ""ceres"" } },
                        ""phobos_depot"": { ""kind"": ""location"", ""def"": { ""label"": ""Phobos Depot"", ""body"": ""ceres"" } },
                        ""vesta_station"": { ""kind"": ""location"", ""def"": { ""label"": ""Vesta Station"", ""body"": ""vesta"" } },
                        ""occator_rim"": { ""kind"": ""location"", ""def"": { ""label"": ""Occator Rim"", ""body"": ""ceres"" } },
                        ""ceres_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""location"": ""ceres_freeport"", ""venue"": ""Ceres Freeport"",
                                ""orgs"": [{ ""id"": ""org.ceres"", ""name"": ""Ceres Exchange"", ""capital_major"": 200000 }],
                                ""vendors"": [{ ""org"": ""org.ceres"", ""asks"": [{ ""good"": ""propellant"", ""price_major"": 45 }, { ""good"": ""provisions"", ""price_major"": 12 }], ""bids"": [], ""stock"": [] }]
                            }
                        },
                        ""phobos_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""location"": ""phobos_depot"", ""venue"": ""Phobos Depot"",
                                ""orgs"": [{ ""id"": ""org.phobos"", ""name"": ""Phobos Syndicate"", ""capital_major"": 40000 }],
                                ""vendors"": [{ ""org"": ""org.phobos"", ""asks"": [{ ""good"": ""metals"", ""price_major"": 200 }], ""bids"": [], ""stock"": [] }]
                            }
                        },
                        ""vesta_port"": {
                            ""kind"": ""port"",
                            ""def"": { ""location"": ""vesta_station"", ""venue"": ""Vesta Station"", ""orgs"": [], ""vendors"": [] }
                        },
                        ""occator_port"": {
                            ""kind"": ""port"",
                            ""def"": { ""location"": ""occator_rim"", ""venue"": ""Occator Site"", ""site"": true, ""orgs"": [], ""vendors"": [] }
                        },
                        ""r.ceres_phobos"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres_freeport"", ""to"": ""phobos_depot"", ""legs"": [{ ""to"": ""phobos_depot"", ""base_s"": 36000 }], ""propellant"": 40 } },
                        ""r.phobos_ceres"": { ""kind"": ""route"", ""def"": { ""from"": ""phobos_depot"", ""to"": ""ceres_freeport"", ""legs"": [{ ""to"": ""ceres_freeport"", ""base_s"": 72000 }], ""propellant"": 60 } },
                        ""r.ceres_vesta"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres_freeport"", ""to"": ""vesta_station"", ""legs"": [{ ""to"": ""vesta_station"", ""base_s"": 50000 }], ""propellant"": 30 } },
                        ""r.ceres_occator"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres_freeport"", ""to"": ""occator_rim"", ""legs"": [{ ""to"": ""occator_rim"", ""base_s"": 7200 }], ""propellant"": 5 } },
                        ""r.occator_ceres"": { ""kind"": ""route"", ""def"": { ""from"": ""occator_rim"", ""to"": ""ceres_freeport"", ""legs"": [{ ""to"": ""ceres_freeport"", ""base_s"": 7200 }], ""propellant"": 5 } }
                    }
                }");

                var csBefore = TacSimCorridorNetworkAuditModel.AnalyzeServiceReadiness(dirtyLaneDoc);
                var expB = csSec["beforeHeal"];
                Assert.AreEqual(expB.Int("hubCount", -1), csBefore.HubCount);
                Assert.AreEqual(expB.Int("siteCount", -1), csBefore.SiteCount);
                Assert.AreEqual(expB.Int("routeCount", -1), csBefore.RouteCount);
                Assert.AreEqual(expB.Int("uniqueUndirectedPairs", -1), csBefore.UniqueUndirectedPairs);
                Assert.AreEqual(expB.Int("bidirectionalPairs", -1), csBefore.BidirectionalPairs);
                Assert.AreEqual(expB.Int("oneWayCount", -1), csBefore.OneWayLegs.Count);
                void AssertIdArr(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }
                AssertIdArr(expB["hubsMissingPropellant"], csBefore.HubsMissingPropellant);
                AssertIdArr(expB["hubsMissingProvisions"], csBefore.HubsMissingProvisions);
                AssertIdArr(expB["thinCapitalHubs"], csBefore.ThinCapitalHubs);
                Assert.AreEqual(expB.Int("asymmetricPairCount", -1), csBefore.AsymmetricPairCount);
                Assert.AreEqual(expB.Int("networkErrorCount", -1), csBefore.NetworkErrorCount);
                Assert.AreEqual(expB.Double("fuelCoveragePct", -1), csBefore.FuelCoveragePct, 0.01);
                Assert.AreEqual(expB.Double("provisionsCoveragePct", -1), csBefore.ProvisionsCoveragePct, 0.01);
                Assert.AreEqual(expB.Double("routeSymmetryPct", -1), csBefore.RouteSymmetryPct, 0.01);
                Assert.AreEqual(expB.Int("readinessScore", -1), csBefore.ReadinessScore);

                var expA = csSec["afterHeal"];
            }

            // Pack Release-Wave Planner, Diamond Conflict & Multi-Pack Cycle-Breaker (engine #70)
            {
                var prwSec = fx["packReleaseWavePlannerAndCycleBreaker"];
                var ws = new ContentWorkspaceChangeSet();
                var dAlpha = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.alpha"",""version"":2,""kind"":""rules_definition"",""requires"":[{""id"":""tacsim.pack.ext_core"",""version"":1}]},""entries"":{}}");
                var dBeta = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.beta"",""version"":2,""kind"":""rules_definition"",""requires"":[{""id"":""tacsim.pack.ext_core"",""version"":2},{""id"":""tacsim.pack.alpha"",""version"":1}]},""entries"":{}}");
                var dGamma = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.gamma"",""version"":1,""kind"":""rules_definition"",""requires"":[{""id"":""tacsim.pack.alpha"",""version"":2},{""id"":""tacsim.pack.delta"",""version"":1}]},""entries"":{}}");
                var dDelta = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.delta"",""version"":1,""kind"":""rules_definition"",""requires"":[{""id"":""tacsim.pack.gamma"",""version"":1},{""id"":""tacsim.pack.delta"",""version"":1},{""id"":""tacsim.pack.ghost"",""version"":1}]},""entries"":{}}");
                var dOmega = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.pack.omega"",""version"":1,""kind"":""rules_definition"",""requires"":[{""id"":""tacsim.pack.beta"",""version"":2},{""id"":""tacsim.pack.beta"",""version"":2}]},""entries"":{}}");
                ws.StageEdit("tacsim.pack.alpha", "packs/alpha.json", dAlpha, dAlpha);
                ws.StageEdit("tacsim.pack.beta", "packs/beta.json", dBeta, dBeta);
                ws.StageEdit("tacsim.pack.gamma", "packs/gamma.json", dGamma, dGamma);
                ws.StageEdit("tacsim.pack.delta", "packs/delta.json", dDelta, dDelta);
                ws.StageEdit("tacsim.pack.omega", "packs/omega.json", dOmega, dOmega);
                var catPacks = new List<StudioPackSummary>
                {
                    new StudioPackSummary { Id = "tacsim.pack.ext_core", RepoPath = "packs/ext_core.json", Version = 3 },
                };

                void AssertStrList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var beforePlan = TacSimPackDependencyDagModel.PlanReleaseWaves(ws.GetAllFiles(), catPacks);
                var expB = prwSec["beforeHeal"];
                Assert.AreEqual(expB.Int("waveCount", -1), beforePlan.WaveCount);
                Assert.AreEqual(expB.Int("maxParallelism", -1), beforePlan.MaxParallelism);
                AssertStrList(expB["wave0"], beforePlan.Waves[0].PackIds);
                AssertStrList(expB["wave1"], beforePlan.Waves[1].PackIds);
                AssertStrList(expB["wave2"], beforePlan.Waves[2].PackIds);
                AssertStrList(expB["criticalPath"], beforePlan.CriticalPath);
                AssertStrList(expB["blockedPackIds"], beforePlan.BlockedPackIds);
                var diamondTargets = new List<string>();
                for (int i = 0; i < beforePlan.DiamondConflicts.Count; i++)
                    diamondTargets.Add(beforePlan.DiamondConflicts[i].TargetPackId);
                AssertStrList(expB["diamondConflictTargets"], diamondTargets);
                Assert.AreEqual(1, beforePlan.CycleBackEdges.Count);
                Assert.AreEqual(expB.Str("cycleBackEdgeFrom", ""), beforePlan.CycleBackEdges[0].FromPackId);
                Assert.AreEqual(expB.Str("cycleBackEdgeTo", ""), beforePlan.CycleBackEdges[0].ToPackId);
                AssertStrList(expB["unsortedRequiresPackIds"], beforePlan.UnsortedRequiresPackIds);
                Assert.AreEqual(expB.Int("releaseReadinessScore", -1), beforePlan.ReleaseReadinessScore);

            }

            // Relay Network Station-Coverage Readiness Auditor & 1-Click Auto-Healer (engine #74)
            {
                var rcSec = fx["relayCoverageReadinessAndHealer"];
                var rcSt1 = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
                rcSt1.Rooms.Add(new StudioRoomEntry { Id = "room.c01_berth_gallery", Name = "Berth Gallery" });
                rcSt1.Rooms.Add(new StudioRoomEntry { Id = "room.c03_arrivals", Name = "Arrivals" });
                rcSt1.Rooms.Add(new StudioRoomEntry { Id = "room.c15_maintenance", Name = "Maintenance Spine" });
                var rcSt2 = new StudioStationEntry { PackId = "neighborhood.malapert_exchange", Version = 2 };
                rcSt2.Rooms.Add(new StudioRoomEntry { Id = "room.counter", Name = "Counter" });
                rcSt2.Rooms.Add(new StudioRoomEntry { Id = "room.relay", Name = "Relay Core" });
                var rcSt3 = new StudioStationEntry { PackId = "neighborhood.vesta_outpost", Version = 1 };
                rcSt3.Rooms.Add(new StudioRoomEntry { Id = "room.v01_dock", Name = "Vesta Dock" });
                rcSt3.Rooms.Add(new StudioRoomEntry { Id = "room.v02_ops", Name = "Vesta Ops" });
                var rcStations = new List<StudioStationEntry> { rcSt1, rcSt2, rcSt3 };

                var dirtyRelayDef = JsonNode.Parse(@"{
                    ""operator_name"": ""Malapert Exchange"",
                    ""nodes"": {
                        ""ceres"": {
                            ""label"": ""Ceres relay"",
                            ""place"": { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.deleted_spine"" },
                            ""coverage"": [
                                { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c01_berth_gallery"" },
                                { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c01_berth_gallery"" },
                                { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.deleted_airlock"" }
                            ]
                        },
                        ""malapert"": {
                            ""label"": ""Malapert relay"",
                            ""place"": { ""pack"": ""neighborhood.malapert_exchange"", ""entry"": ""room.relay"" },
                            ""coverage"": [
                                { ""pack"": ""neighborhood.malapert_exchange"", ""entry"": ""room.counter"" },
                                { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c01_berth_gallery"" },
                                { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c03_arrivals"" }
                            ]
                        }
                    },
                    ""pairs"": {}
                }");

                void AssertRcList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var rcBefore = TacSimRelayCoverageAuditModel.AnalyzeReadiness(dirtyRelayDef, rcStations);
                var rcExpB = rcSec["beforeHeal"];
                Assert.AreEqual(rcExpB.Int("totalCatalogStations", -1), rcBefore.TotalCatalogStations);
                Assert.AreEqual(rcExpB.Int("coveredStationCount", -1), rcBefore.CoveredStationCount);
                AssertRcList(rcExpB["darkStationPackIds"], rcBefore.DarkStationPackIds);
                Assert.AreEqual(rcExpB.Double("stationCoveragePct", -1), rcBefore.StationCoveragePct, 0.01);
                Assert.AreEqual(rcExpB.Int("totalAuditedRooms", -1), rcBefore.TotalAuditedRooms);
                Assert.AreEqual(rcExpB.Int("coveredAuditedRooms", -1), rcBefore.CoveredAuditedRooms);
                Assert.AreEqual(rcExpB.Double("roomCoveragePct", -1), rcBefore.RoomCoveragePct, 0.01);
                AssertRcList(rcExpB["orphanPlaceNodeIds"], rcBefore.OrphanPlaceNodeIds);
                AssertRcList(rcExpB["placeNotInCoverageNodeIds"], rcBefore.PlaceNotInCoverageNodeIds);
                Assert.AreEqual(rcExpB.Int("orphanCoverageCount", -1), rcBefore.OrphanCoverageCount);
                Assert.AreEqual(rcExpB.Int("intraNodeDuplicateCount", -1), rcBefore.IntraNodeDuplicateCount);
                Assert.AreEqual(rcExpB.Int("crossNodeCollisionCount", -1), rcBefore.CrossNodeCollisionCount);
                AssertRcList(rcExpB["multiNodeStationPackIds"], rcBefore.MultiNodeStationPackIds);
                Assert.AreEqual(rcExpB.Int("errorCount", -1), rcBefore.Audit.ErrorCount);
                Assert.AreEqual(rcExpB.Int("warningCount", -1), rcBefore.Audit.WarningCount);
                Assert.AreEqual(rcExpB.Int("readinessScore", -1), rcBefore.ReadinessScore);
            }

            // Station Port-Binding & Berth Access Readiness Auditor + Cross-Deck Optimizer (engine #77)
            {
                var paSec = fx["stationPortAccessReadinessAndOptimizer"];
                var paCat = ContentStudioCatalog.Empty();
                var paPort = new StudioPortEntry
                {
                    Id = "ceres_port",
                    Venue = "Ceres Freeport",
                    Location = "ceres_freeport",
                    Area = "neighborhood.ceres_freeport",
                    Gallery = "neighborhood.ceres_freeport.room.c01_berth_gallery",
                };
                paPort.Rooms["arrivals"] = "neighborhood.ceres_freeport.room.c03_arrivals";
                paPort.Rooms["exchange"] = "neighborhood.ceres_freeport.room.c07_exchange";
                paPort.Rooms["dockmaster"] = "neighborhood.ceres_freeport.room.c14_dockmaster";
                paPort.Rooms["spine"] = "neighborhood.ceres_freeport.room.c15_maintenance";
                paPort.Vendors.Add("freeport_exchange");
                paPort.Vendors.Add("occator");
                paCat.Ports.Add(paPort);

                var dirtyPortStation = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""structure.hub"": {
                            ""kind"": ""structure"",
                            ""def"": {
                                ""name"": ""Ceres Hub"",
                                ""floors"": [
                                    { ""index"": 0, ""name"": ""Freight Deck"", ""z_offset_m"": 0, ""height_m"": 4 },
                                    { ""index"": 1, ""name"": ""Public Deck"", ""z_offset_m"": 4, ""height_m"": 4 }
                                ]
                            }
                        },
                        ""room.c01_berth_gallery"": {
                            ""kind"": ""room"",
                            ""def"": {
                                ""name"": ""Berth Gallery"", ""short_desc"": ""Gallery."", ""desc"": ""Berth gallery overlooking dock slips."",
                                ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[0, 0], [20, 20]] }
                            }
                        },
                        ""room.c03_arrivals"": {
                            ""kind"": ""room"",
                            ""def"": {
                                ""name"": ""Arrivals"", ""short_desc"": ""Arrivals."", ""desc"": ""Main arrivals hall."",
                                ""markers"": [""port.dock""],
                                ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[25, 0], [45, 20]] }
                            }
                        },
                        ""room.c14_dockmaster"": {
                            ""kind"": ""room"",
                            ""def"": {
                                ""name"": ""Dockmaster Office"", ""short_desc"": ""Dockmaster."", ""desc"": ""Freight berth control office."",
                                ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[25, 0], [45, 20]] }
                            }
                        },
                        ""exit.freight"": {
                            ""kind"": ""exit"",
                            ""def"": {
                                ""from"": ""room.c03_arrivals"", ""to"": ""room.c14_dockmaster"",
                                ""names"": [""Freight <D>;down"", ""Arrivals <U>;up""],
                                ""portal"": { ""mode"": ""door"" }
                            }
                        }
                    }
                }");

                void AssertPaList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var paBpBefore = TacSimStationLayoutModel.ParseBlueprint(dirtyPortStation);
                var paBefore = TacSimStationPortBindingAuditModel.AnalyzeAccessReadiness(paBpBefore, paCat);
                var paExpB = paSec["beforeOptimize"];
                Assert.AreEqual(paExpB.Int("errorCount", -1), paBefore.Audit.ErrorCount);
                Assert.AreEqual(paExpB.Int("warningCount", -1), paBefore.Audit.WarningCount);
                Assert.AreEqual(paExpB.Int("missingRoles", -1), paBefore.Audit.MissingRoles);
                Assert.AreEqual(paExpB.Int("boundRoles", -1), paBefore.Audit.BoundRoles);
                AssertPaList(paExpB["dockMarkerRoomIds"], paBefore.DockMarkerRoomIds);
                AssertPaList(paExpB["extraDockMarkerRoomIds"], paBefore.ExtraDockMarkerRoomIds);
                Assert.AreEqual(paExpB.Str("berthStartRoomId", ""), paBefore.BerthStartRoomId);
                Assert.AreEqual(paExpB.Bool("galleryReachableFromArrivals", true), paBefore.GalleryReachableFromArrivals);
                AssertPaList(paExpB["missingRoleNames"], paBefore.MissingRoleNames);
                AssertPaList(paExpB["unreachableFromBerthRoles"], paBefore.UnreachableFromBerthRoles);
                Assert.AreEqual(paExpB.Int("maxHopsFromBerth", -1), paBefore.MaxHopsFromBerth);
                Assert.AreEqual(paExpB.Double("avgHopsFromBerth", -1), paBefore.AvgHopsFromBerth, 0.01);
                Assert.AreEqual(paExpB.Str("farthestRole", "x"), paBefore.FarthestRole);
                Assert.AreEqual(paExpB.Int("crossDeckRoleCount", -1), paBefore.CrossDeckRoleCount);
                AssertPaList(paExpB["crossDeckDoorExitIds"], paBefore.CrossDeckDoorExitIds);
                Assert.AreEqual(paExpB.Int("readinessScore", -1), paBefore.ReadinessScore);

                var paOptDoc = TacSimStationPortBindingAuditModel.OptimizePortAccess(dirtyPortStation, paBpBefore, paCat, out var paOpt);
                var paExpA = paSec["afterOptimize"];
                Assert.IsTrue(paOpt.Optimized);
                Assert.AreEqual(paExpA.Int("baseBindingFixes", -1), paOpt.BaseBindingFixes);
                Assert.AreEqual(paExpA.Int("extraDockMarkersStripped", -1), paOpt.ExtraDockMarkersStripped);
                Assert.AreEqual(paExpA.Int("galleryLinksAdded", -1), paOpt.GalleryLinksAdded);
                Assert.AreEqual(paExpA.Int("crossDeckPortalsFixed", -1), paOpt.CrossDeckPortalsFixed);
                Assert.AreEqual(paExpA.Int("totalFixes", -1), paOpt.TotalFixes);

                var paBpAfter = TacSimStationLayoutModel.ParseBlueprint(paOptDoc);
                var paAfter = TacSimStationPortBindingAuditModel.AnalyzeAccessReadiness(paBpAfter, paCat);
                AssertPaList(paExpA["dockMarkerRoomIdsAfter"], paAfter.DockMarkerRoomIds);
                Assert.AreEqual(paExpA.Int("extraDockMarkerCountAfter", -1), paAfter.ExtraDockMarkerRoomIds.Count);
                Assert.AreEqual(paExpA.Bool("galleryReachableFromArrivalsAfter", false), paAfter.GalleryReachableFromArrivals);
                Assert.AreEqual(paExpA.Int("maxHopsFromBerthAfter", -1), paAfter.MaxHopsFromBerth);
                Assert.AreEqual(paExpA.Double("avgHopsFromBerthAfter", -1), paAfter.AvgHopsFromBerth, 0.01);
                Assert.AreEqual(paExpA.Str("farthestRoleAfter", ""), paAfter.FarthestRole);
                Assert.AreEqual(paExpA.Int("crossDeckRoleCountAfter", -1), paAfter.CrossDeckRoleCount);
                Assert.AreEqual(paExpA.Int("crossDeckDoorExitCountAfter", -1), paAfter.CrossDeckDoorExitIds.Count);
                Assert.AreEqual(paExpA.Int("errorCountAfter", -1), paAfter.Audit.ErrorCount);
                Assert.AreEqual(paExpA.Int("warningCountAfter", -1), paAfter.Audit.WarningCount);
                Assert.AreEqual(paExpA.Int("readinessScoreAfter", -1), paAfter.ReadinessScore);

                TacSimStationPortBindingAuditModel.OptimizePortAccess(paOptDoc, paBpAfter, paCat, out var paOpt2);
                Assert.AreEqual(paExpA.Bool("secondRunOptimized", true), paOpt2.Optimized);
            }

            // Look Visual Readiness Scorecard & 1-Click Full Look Healer (engine #79)
            {
                var lvSec = fx["lookVisualReadinessAndHealer"];
                void AssertLvList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }
                var lvModels = new[]
                {
                    new StudioModelCatalogEntry { Id = "mc.lt.fox_biped", SizeWidthCm = 963, SizeHeightCm = 1100, AssetPack = "Mechs" },
                    new StudioModelCatalogEntry { Id = "mc.tank.line", SizeWidthCm = 520, SizeHeightCm = 320, AssetPack = "Armor" }
                };
                var lvSpriteDoc = JsonNode.Parse(@"{
                    ""id"": ""raider_skiff"", ""label"": ""Raider Skiff"", ""short"": ""SKF"",
                    ""model"": ""mc.missing.ghost"", ""size_cm"": [500, 300],
                    ""units"": [""tacsim.unit.line_tank""],
                    ""doll"": {
                        ""view"": ""top"",
                        ""legend"": {
                            ""L"": { ""section"": ""hull"", ""facet"": ""left"" },
                            ""R"": { ""section"": ""hull"", ""facet"": ""right"" }
                        },
                        ""rows"": [""LLL......."", ""LLLLLL...."", ""LLLLLL...."", ""LLL.......""]
                    },
                    ""sprites"": {
                        ""size"": [8, 6], ""anchor"": [1, 5],
                        ""palette"": { ""s"": ""steel-dark"", ""u"": ""rubber-light"" },
                        ""facings"": {
                            ""front"": {
                                ""still"": [""........"", ""suQ....."", ""ssu....."", ""suu....."", ""........"", ""........""],
                                ""moving"": [],
                                ""muzzles"": { ""cannon"": [2, 1] }
                            },
                            ""rear"": {
                                ""still"": [""........"", ""........"", ""........"", ""........"", ""........"", ""........""],
                                ""moving"": []
                            }
                        }
                    }
                }");

                var lvSb = lvSec["spriteBefore"];
                var lvSpriteBefore = TacSimLookSilhouetteAuditModel.AnalyzeVisualReadiness(lvSpriteDoc, lvModels);
                Assert.AreEqual(lvSb.Int("readinessScore", -1), lvSpriteBefore.ReadinessScore);
                Assert.AreEqual(lvSb.Bool("readyForRelease", true), lvSpriteBefore.ReadyForRelease);
                Assert.AreEqual(lvSb.Bool("hasModel", false), lvSpriteBefore.HasModel);
                Assert.AreEqual(lvSb.Bool("modelValid", true), lvSpriteBefore.ModelValid);
                AssertLvList(lvSb["missingRequiredFacings"], lvSpriteBefore.MissingRequiredFacings);
                Assert.AreEqual(lvSb.Int("emptyFacingCount", -1), lvSpriteBefore.EmptyFacingCount);
                Assert.AreEqual(lvSb.Int("offCenterFacingCount", -1), lvSpriteBefore.OffCenterFacingCount);
                AssertLvList(lvSb["unknownPaletteGlyphs"], lvSpriteBefore.UnknownPaletteGlyphs);
                Assert.AreEqual(lvSb.Int("autoFixableCount", -1), lvSpriteBefore.AutoFixableCount);
                Assert.AreEqual(lvSb.Int("manualActionCount", -1), lvSpriteBefore.ManualActionCount);

                var lvModelOnlyDoc = JsonNode.Parse(@"{
                    ""id"": ""walker_rebind"", ""label"": ""Walker Rebind"", ""short"": ""WLK"",
                    ""model"": ""mc.missing.walker"", ""size_cm"": [500, 1050],
                    ""units"": [""tacsim.unit.biped_mk1""],
                    ""doll"": {
                        ""view"": ""upright"",
                        ""legend"": { ""H"": { ""section"": ""hull"" } },
                        ""rows"": [""...."", "".HH."", "".HH."", ""....""]
                    }
                }");
                var lvMb = lvSec["modelOnlyBefore"];
                var lvModelBefore = TacSimLookSilhouetteAuditModel.AnalyzeVisualReadiness(lvModelOnlyDoc, lvModels);
                Assert.AreEqual(lvMb.Int("readinessScore", -1), lvModelBefore.ReadinessScore);
                Assert.AreEqual(lvMb.Bool("readyForRelease", true), lvModelBefore.ReadyForRelease);
                Assert.AreEqual(lvMb.Int("autoFixableCount", -1), lvModelBefore.AutoFixableCount);

                var lvLowContrastDoc = JsonNode.Parse(@"{
                    ""id"": ""stealth_skiff"", ""label"": ""Stealth Skiff"", ""short"": ""STL"",
                    ""size_cm"": [400, 200], ""units"": [""tacsim.unit.line_tank""],
                    ""doll"": {
                        ""view"": ""top"",
                        ""legend"": { ""H"": { ""section"": ""hull"" } },
                        ""rows"": [""...."", "".HH."", "".HH."", ""....""]
                    },
                    ""sprites"": {
                        ""size"": [6, 4], ""anchor"": [3, 3],
                        ""palette"": { ""d"": ""team-dark"", ""s"": ""steel-dark"" },
                        ""facings"": {
                            ""front"": { ""still"": [""......"", "".ddss."", "".ssdd."", ""......""], ""moving"": [] },
                            ""rear"":  { ""still"": [""......"", "".ddss."", "".ssdd."", ""......""], ""moving"": [] },
                            ""right"": { ""still"": [""......"", "".ddss."", "".ssdd."", ""......""], ""moving"": [] }
                        }
                    }
                }");
                var lvLb = lvSec["lowContrastBefore"];
                var lvLcBefore = TacSimLookSilhouetteAuditModel.AnalyzeVisualReadiness(lvLowContrastDoc, lvModels);
                Assert.AreEqual(lvLb["luminanceSpan"].AsDouble(-1), lvLcBefore.Audit.LuminanceSpan, 0.001);
                Assert.AreEqual(lvLb.Int("readinessScore", -1), lvLcBefore.ReadinessScore);
                Assert.AreEqual(lvLb.Int("autoFixableCount", -1), lvLcBefore.AutoFixableCount);
            }

            // Workshop Tariff & Cab Fleet Coverage Readiness + 1-Click Full Compliance Healers (engine #80)
            {
                var wcSec = fx["workshopTariffAndCabComplianceHealer"];
                void AssertWcList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var wcBrokenTariff = JsonNode.Parse(@"{
                    ""version"": 2,
                    ""tariff"": {
                        ""cost_per_structural_point_repair"": 100,
                        ""duration_ic_per_structural_point_repair"": 36,
                        ""base_cost_reconstruct_section"": 80000,
                        ""base_duration_ic_reconstruct_section"": 28800,
                        ""cost_repair_component"": 0,
                        ""duration_ic_repair_component"": 7200,
                        ""labor_cost_replace_component"": 50000,
                        ""duration_ic_replace_component"": 14400,
                        ""cost_per_ammo_round"": 2000000000,
                        ""min_multiplier_permille"": 1200,
                        ""max_multiplier_permille"": 2500
                    }
                }");
                var wcTb = wcSec["tariffBefore"];
                var wcTariffBefore = TacSimWorkshopCabAuditModel.AnalyzeWorkshopTariffReadiness(wcBrokenTariff);
                Assert.AreEqual(wcTb.Bool("versionValid", true), wcTariffBefore.VersionValid);
                AssertWcList(wcTb["missingFieldKeys"], wcTariffBefore.MissingFieldKeys);
                Assert.AreEqual(wcTb.Int("errorCount", -1), wcTariffBefore.Audit.ErrorCount);
                Assert.AreEqual(wcTb["bayCeilingHeadroomCr"].AsDouble(-999), wcTariffBefore.BayCeilingHeadroomCr, 0.01);
                Assert.AreEqual(wcTb.Int("bayCeilingUtilizationPct", -1), wcTariffBefore.BayCeilingUtilizationPct);
                Assert.AreEqual(wcTb.Int("autoFixableCount", -1), wcTariffBefore.AutoFixableCount);
                Assert.AreEqual(wcTb.Int("readinessScore", -1), wcTariffBefore.ReadinessScore);
                Assert.AreEqual(wcTb.Bool("readyForRelease", true), wcTariffBefore.ReadyForRelease);

                var wcUnits = new List<StudioUnitCatalogEntry>
                {
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", UnitClass = "vehicle", IsShip = false },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk1", UnitClass = "vehicle", IsShip = false },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", UnitClass = "walker", IsShip = false },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk2", UnitClass = "walker", IsShip = false },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", UnitClass = "ship", IsShip = true }
                };
                var wcBrokenCab = JsonNode.Parse(@"{
                    ""version"": 2,
                    ""templates"": {
                        ""armour_cab"": {
                            ""applies"": [""tacsim.unit.line_tank"", ""tacsim.unit.biped_mk1"", ""tacsim.unit.biped_mk2""],
                            ""logistics"": { ""berths"": 2, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 150 },
                            ""interior"": { ""space"": ""ghost_cab"", ""store"": ""ghost_locker"", ""rooms"": [{ ""id"": ""cab"" }, { ""id"": ""locker"" }] }
                        },
                        ""custom_cab"": {
                            ""applies"": [""tacsim.unit.scout_mk1""],
                            ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 },
                            ""interior"": { ""space"": ""cab"", ""store"": ""locker"", ""rooms"": [] }
                        },
                        ""walker_cab"": {
                            ""applies"": [""tacsim.unit.biped_mk1""],
                            ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 },
                            ""interior"": { ""space"": ""cab"", ""store"": ""locker"", ""rooms"": [] }
                        }
                    }
                }");
                var wcCb = wcSec["cabBefore"];
                var wcCabBefore = TacSimWorkshopCabAuditModel.AnalyzeCabTemplatesReadiness(wcBrokenCab, wcUnits);
                Assert.AreEqual(wcCb.Bool("versionValid", true), wcCabBefore.VersionValid);
                AssertWcList(wcCb["unknownTemplateClasses"], wcCabBefore.UnknownTemplateClasses);
                Assert.AreEqual(wcCb.Int("eligibleGroundUnitCount", -1), wcCabBefore.EligibleGroundUnitCount);
                Assert.AreEqual(wcCb.Int("fleetCoveragePct", -1), wcCabBefore.FleetCoveragePct);
                AssertWcList(wcCb["misclassifiedUnits"], wcCabBefore.MisclassifiedUnits);
                Assert.AreEqual(wcCb.Int("minCargoMarginKg", -999), wcCabBefore.MinCargoMarginKg);
                AssertWcList(wcCb["emptyRoomTemplates"], wcCabBefore.EmptyRoomTemplates);
                Assert.AreEqual(wcCb.Int("autoFixableCount", -1), wcCabBefore.AutoFixableCount);
                Assert.AreEqual(wcCb.Int("readinessScore", -1), wcCabBefore.ReadinessScore);
                Assert.AreEqual(wcCb.Bool("readyForRelease", true), wcCabBefore.ReadyForRelease);
            }

            // Sensor & EW Pack Readiness Scorecard & 1-Click 4-Stage Pack Healer (engine #85)
            {
                var sewSec = fx["sensorEwPackReadinessAndHealer"];
                void AssertSewList(JsonNode arrNode, List<string> actual)
                {
                    var expected = arrNode.AsArray();
                    Assert.IsNotNull(expected);
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (int i = 0; i < expected.Count; i++)
                        Assert.AreEqual(expected[i].AsString(), actual[i]);
                }

                var sewDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.ew_suite"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                    ""entries"": {
                        ""tacsim.sensor.recon_sight"": {
                            ""kind"": ""sensor"",
                            ""def"": {
                                ""label"": ""Recon Sight"",
                                ""max_range_cells"": 80,
                                ""max_attenuation"": 0,
                                ""classify_after_ms"": 4000,
                                ""sees_wrecks"": false,
                                ""share_range_cells"": 100,
                                ""signature"": [
                                    { ""class"": ""ground"", ""moving_permille"": 1000, ""stopped_permille"": 900 },
                                    { ""class"": ""woods_heavy"", ""moving_permille"": 600, ""stopped_permille"": 850 }
                                ],
                                ""emission"": null,
                                ""jamming"": null
                            }
                        },
                        ""tacsim.sensor.hybrid_ecm"": {
                            ""kind"": ""sensor"",
                            ""def"": {
                                ""label"": ""Hybrid Jammer Pod"",
                                ""max_range_cells"": 0,
                                ""max_attenuation"": 0,
                                ""classify_after_ms"": 0,
                                ""sees_wrecks"": false,
                                ""share_range_cells"": 0,
                                ""signature"": [],
                                ""jamming"": { ""radius_cells"": 0, ""attenuation_cost"": 25, ""signature_permille"": 600 },
                                ""emission"": { ""attenuation_recovery"": 10, ""signature_recovery_permille"": 50 }
                            }
                        },
                        ""tacsim.sensor.heavy_eccm"": {
                            ""kind"": ""sensor"",
                            ""def"": {
                                ""label"": ""Heavy Counter-Filter"",
                                ""max_range_cells"": 1,
                                ""max_attenuation"": 0,
                                ""classify_after_ms"": 0,
                                ""sees_wrecks"": false,
                                ""share_range_cells"": 0,
                                ""signature"": [],
                                ""emission"": { ""attenuation_recovery"": 25, ""signature_recovery_permille"": 500 },
                                ""jamming"": null
                            }
                        }
                    }
                }");

                var sewB = sewSec["beforeHeal"];
                var sewBefore = TacSimSensorEwMatrixModel.AnalyzePackReadiness(sewDoc);
                Assert.AreEqual(sewB.Bool("isSensorPack", false), sewBefore.IsSensorPack);
                Assert.AreEqual(sewB.Int("sensorCount", -1), sewBefore.SensorCount);
                Assert.AreEqual(sewB.Int("sightCount", -1), sewBefore.SightCount);
                Assert.AreEqual(sewB.Int("jammerCount", -1), sewBefore.JammerCount);
                Assert.AreEqual(sewB.Int("filterCount", -1), sewBefore.FilterCount);
                Assert.AreEqual(sewB.Bool("hasFullEwTriad", false), sewBefore.HasFullEwTriad);
                AssertSewList(sewB["dualRoleConflictIds"], sewBefore.DualRoleConflictIds);
                AssertSewList(sewB["ewFloorDriftIds"], sewBefore.EwFloorDriftIds);
                AssertSewList(sewB["overCancellingFilterIds"], sewBefore.OverCancellingFilterIds);
                Assert.AreEqual(sewB.Int("triadClearRangeM", -1), sewBefore.TriadClearRangeM);
                Assert.AreEqual(sewB.Int("triadJammedRangeM", -1), sewBefore.TriadJammedRangeM);
                Assert.AreEqual(sewB.Int("triadBurnThroughRangeM", -1), sewBefore.TriadBurnThroughRangeM);
                Assert.AreEqual(sewB.Int("totalErrors", -1), sewBefore.TotalErrors);
                Assert.AreEqual(sewB.Int("totalWarnings", -1), sewBefore.TotalWarnings);
                Assert.AreEqual(sewB.Int("autoFixableCount", -1), sewBefore.AutoFixableCount);
                Assert.AreEqual(sewB.Int("readinessScore", -1), sewBefore.ReadinessScore);
                Assert.AreEqual(sewB.Bool("readyForRelease", true), sewBefore.ReadyForRelease);

                var sewA = sewSec["afterHeal"];
                var sewHeal = TacSimSensorEwMatrixModel.HealPack(sewDoc);
                Assert.AreEqual(sewA.Bool("changed", false), sewHeal.Changed);
                Assert.AreEqual(sewA.Int("totalActions", -1), sewHeal.TotalActions);

                var sewHybrid = sewHeal.Doc["entries"]["tacsim.sensor.hybrid_ecm"]["def"];
                Assert.AreEqual(sewA.Int("hybridEcmRadiusAfter", -1), sewHybrid["jamming"].Int("radius_cells", -1));
                Assert.AreEqual(sewA.Int("hybridEcmMaxRangeAfter", -1), sewHybrid.Int("max_range_cells", -1));
                Assert.AreEqual(sewA.Bool("hybridEcmEmissionNullAfter", false), sewHybrid["emission"].IsNull);
                Assert.AreEqual(sewA.Int("heavyEccmSigRecAfter", -1), sewHeal.Doc["entries"]["tacsim.sensor.heavy_eccm"]["def"]["emission"].Int("signature_recovery_permille", -1));

                var sewAfter = TacSimSensorEwMatrixModel.AnalyzePackReadiness(sewHeal.Doc);
                Assert.AreEqual(sewA.Int("triadClearRangeAfter", -1), sewAfter.TriadClearRangeM);
                Assert.AreEqual(sewA.Int("triadJammedRangeAfter", -1), sewAfter.TriadJammedRangeM);
                Assert.AreEqual(sewA.Int("triadBurnThroughRangeAfter", -1), sewAfter.TriadBurnThroughRangeM);
                Assert.AreEqual(sewA.Int("totalErrorsAfter", -1), sewAfter.TotalErrors);
                Assert.AreEqual(sewA.Int("totalWarningsAfter", -1), sewAfter.TotalWarnings);
                Assert.AreEqual(sewA.Int("readinessScoreAfter", -1), sewAfter.ReadinessScore);
                Assert.AreEqual(sewA.Bool("readyForReleaseAfter", false), sewAfter.ReadyForRelease);
                Assert.AreEqual(sewA.Int("autoFixableCountAfter", -1), sewAfter.AutoFixableCount);
                Assert.AreEqual(sewA.Bool("secondRunChanged", true), TacSimSensorEwMatrixModel.HealPack(sewHeal.Doc).Changed);
            }

            // Resource Table & Mining Tool Readiness Scorecards & 4-Stage Healers (engine #87)
            {
                var rtmSec = fx["resourceTableAndMiningToolReadinessHealer"];
                void AssertRtmList(JsonNode arrNode, List<string> actual)
                {
                    var expected = arrNode.AsArray();
                    Assert.IsNotNull(expected);
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (int i = 0; i < expected.Count; i++)
                        Assert.AreEqual(expected[i].AsString(), actual[i]);
                }

                var rtmGoods = new List<StudioGoodEntry>
                {
                    new StudioGoodEntry { Id = "metals", Label = "Metal Concentrate", Family = "metals", ReferenceMajor = 200 },
                    new StudioGoodEntry { Id = "water_ice", Label = "Water Ice", Family = "volatiles", ReferenceMajor = 120 },
                };
                var rtmResDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""resources"": [
                        { ""id"": ""tacsim.metals"", ""family"": ""metals"", ""code"": ""met"", ""label"": ""Metals"", ""scale"": -1 },
                        { ""id"": ""tacsim.metals"", ""family"": ""metals"", ""code"": ""MET"", ""label"": """", ""scale"": 0 }
                    ]
                }");

                var rtmRB = rtmSec["resourceBefore"];
                var rtmResBefore = TacSimResourceToolAuditModel.AnalyzeResourceTableReadiness(rtmResDoc, rtmGoods);
                Assert.AreEqual(rtmRB.Int("resourceCount", -1), rtmResBefore.ResourceCount);
                Assert.AreEqual(rtmRB.Int("missingMetadataCount", -1), rtmResBefore.MissingMetadataCount);
                Assert.AreEqual(rtmRB.Int("invalidScaleCount", -1), rtmResBefore.InvalidScaleCount);
                AssertRtmList(rtmRB["missingGoodsFamilies"], rtmResBefore.MissingGoodsFamilies);
                Assert.AreEqual(rtmRB.Int("goodsFamilyCoveragePct", -1), rtmResBefore.GoodsFamilyCoveragePct);
                Assert.AreEqual(rtmRB.Int("totalErrors", -1), rtmResBefore.TotalErrors);
                Assert.AreEqual(rtmRB.Int("totalWarnings", -1), rtmResBefore.TotalWarnings);
                Assert.AreEqual(rtmRB.Int("autoFixableCount", -1), rtmResBefore.AutoFixableCount);
                Assert.AreEqual(rtmRB.Int("readinessScore", -1), rtmResBefore.ReadinessScore);
                Assert.AreEqual(rtmRB.Bool("readyForRelease", true), rtmResBefore.ReadyForRelease);

                var rtmToolDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""id"": """",
                    ""label"": ""Tiny Battery"",
                    ""role"": {
                        ""battery"": {
                            ""capacity_cu"": 2000,
                            ""bay_recharge_cu_per_ic_hour"": 100,
                            ""drive_cu_per_nominal_cell"": 0,
                            ""reserve_permille"": 400
                        }
                    }
                }");

                var rtmTB = rtmSec["toolBefore"];
                var rtmToolBefore = TacSimResourceToolAuditModel.AnalyzeMiningToolReadiness(rtmToolDoc, 8);
                Assert.AreEqual(rtmTB.Str("roleKind", ""), rtmToolBefore.Sortie.RoleKind);
                Assert.AreEqual(rtmTB.Bool("missingMetadata", false), rtmToolBefore.MissingMetadata);
                Assert.AreEqual(rtmTB.Bool("unknownRole", true), rtmToolBefore.UnknownRole);
                AssertRtmList(rtmTB["roleParamIssues"], rtmToolBefore.RoleParamIssues);
                Assert.AreEqual(rtmTB.Bool("unroutableShift", false), rtmToolBefore.UnroutableShift);
                Assert.AreEqual(rtmTB.Int("totalErrors", -1), rtmToolBefore.TotalErrors);
                Assert.AreEqual(rtmTB.Int("totalWarnings", -1), rtmToolBefore.TotalWarnings);
                Assert.AreEqual(rtmTB.Int("autoFixableCount", -1), rtmToolBefore.AutoFixableCount);
                Assert.AreEqual(rtmTB.Int("readinessScore", -1), rtmToolBefore.ReadinessScore);
                Assert.AreEqual(rtmTB.Bool("readyForRelease", true), rtmToolBefore.ReadyForRelease);
            }

            // Unified Encounter Suite Readiness Scorecard & 1-Click 3-Mode Healer (engine #91)
            {
                var esrSec = fx["encounterSuiteReadinessAndHealer"];
                void AssertEsrList(JsonNode arrNode, List<string> actual)
                {
                    var expected = arrNode.AsArray();
                    Assert.IsNotNull(expected);
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (int i = 0; i < expected.Count; i++)
                        Assert.AreEqual(expected[i].AsString(), actual[i]);
                }

                var esrCat = ContentStudioCatalog.Empty();
                esrCat.Ports.Add(new StudioPortEntry { Id = "ahuna_port" });
                esrCat.Ports.Add(new StudioPortEntry { Id = "urvara_port" });
                esrCat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", IsShip = true, TotalArmor = 200, TotalInternals = 200 });
                esrCat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", IsShip = false, TotalArmor = 1000, TotalInternals = 200 });
                esrCat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk1", IsShip = false, TotalArmor = 1400, TotalInternals = 300 });
                esrCat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.corvette", IsShip = true, TotalArmor = 400, TotalInternals = 300 });
                esrCat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.raider_heavy", IsShip = true, TotalArmor = 360, TotalInternals = 260 });

                // 1) Raiders table
                var esrRaidersDoc = JsonNode.Parse(@"{
                    ""schema"": 4,
                    ""raiders"": [
                        {
                            ""id"": ""raider_heavy"",
                            ""label"": ""Bastion Spearhead"",
                            ""leader"": ""Vex Korin"",
                            ""organization"": ""Red Bastion Reavers"",
                            ""resolve_permille"": 1200,
                            ""site"": ""ghost_port"",
                            ""carrier"": { ""unit"": ""tacsim.unit.ghost_barge"", ""name"": ""Bastion Barge"", ""cell"": [30, 0], ""heading_mdeg"": 90000, ""ramp"": [40, 0] },
                            ""units"": [
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Escort One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Escort Two"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.ghost_tank"", ""name"": ""Escort Three"", ""heading_mdeg"": 90000 }
                            ],
                            ""director"": { ""presence_flights"": 1, ""ore_kg"": 500, ""cooldown_ic_s"": 1800, ""threat"": 2 }
                        },
                        {
                            ""id"": ""raider_scout"",
                            ""label"": ""Outrider Probe"",
                            ""leader"": ""Dario Kest"",
                            ""organization"": ""Belt Outriders"",
                            ""resolve_permille"": 500,
                            ""site"": ""ahuna_port"",
                            ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""name"": ""Outrider Skiff"", ""cell"": [24, 0], ""heading_mdeg"": 90000, ""ramp"": [27, 0] },
                            ""units"": [
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Scout One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Scout Two"", ""heading_mdeg"": 90000 }
                            ],
                            ""director"": { ""presence_flights"": 1, ""ore_kg"": 500, ""cooldown_ic_s"": 28800, ""threat"": 3 }
                        }
                    ]
                }");
                var esrRbExp = esrSec["raidersBefore"];
                var esrRB = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(esrRaidersDoc, "raiders_table", esrCat);
                Assert.AreEqual(esrRbExp.Str("suiteKind", ""), esrRB.SuiteKind);
                Assert.AreEqual(esrRbExp.Int("itemCount", -1), esrRB.ItemCount);
                Assert.AreEqual(esrRbExp.Int("auditErrorCount", -1), esrRB.AuditErrorCount);
                Assert.AreEqual(esrRbExp.Int("auditWarningCount", -1), esrRB.AuditWarningCount);
                Assert.AreEqual(esrRbExp.Int("campaignCurveScore", -1), esrRB.CampaignCurveScore);
                Assert.AreEqual(esrRbExp.Int("totalErrors", -1), esrRB.TotalErrors);
                Assert.AreEqual(esrRbExp.Int("totalWarnings", -1), esrRB.TotalWarnings);
                Assert.AreEqual(esrRbExp.Int("autoFixableCount", -1), esrRB.AutoFixableCount);
                Assert.AreEqual(esrRbExp.Int("readinessScore", -1), esrRB.ReadinessScore);
                Assert.AreEqual(esrRbExp.Bool("readyForRelease", true), esrRB.ReadyForRelease);

                var esrRaExp = esrSec["raidersAfter"];
                var esrRH = TacSimEncounterStudioModel.HealEncounterSuite(esrRaidersDoc, "raiders_table", esrCat);
                Assert.AreEqual(esrRaExp.Bool("changed", false), esrRH.Changed);
                Assert.AreEqual(esrRaExp.Int("totalActions", -1), esrRH.TotalActions);
                Assert.AreEqual(esrRaExp.Int("itemCountAfter", -1), esrRH.AfterReadiness.ItemCount);
                Assert.AreEqual(esrRaExp.Int("campaignCurveScoreAfter", -1), esrRH.AfterReadiness.CampaignCurveScore);
                Assert.AreEqual(esrRaExp.Int("totalErrorsAfter", -1), esrRH.AfterReadiness.TotalErrors);
                Assert.AreEqual(esrRaExp.Int("totalWarningsAfter", -1), esrRH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(esrRaExp.Int("autoFixableCountAfter", -1), esrRH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(esrRaExp.Int("readinessScoreAfter", -1), esrRH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(esrRaExp.Bool("readyForReleaseAfter", false), esrRH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(esrRaExp.Bool("secondRunChanged", true), TacSimEncounterStudioModel.HealEncounterSuite(esrRH.Doc, "raiders_table", esrCat).Changed);

                // 2) Proving scenarios
                var esrProvingDoc = JsonNode.Parse(@"{
                    ""format"": 2,
                    ""ground"": """",
                    ""scenarios"": [{ ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97]], ""blue"": [[100, 97]] }]
                }");
                var esrPbExp = esrSec["provingBefore"];
                var esrPB = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(esrProvingDoc, "proving_scenarios", esrCat);
                Assert.AreEqual(esrPbExp.Str("suiteKind", ""), esrPB.SuiteKind);
                Assert.AreEqual(esrPbExp.Int("itemCount", -1), esrPB.ItemCount);
                AssertEsrList(esrPbExp["coveredModes"], esrPB.CoveredModes);
                AssertEsrList(esrPbExp["missingModes"], esrPB.MissingModes);
                Assert.AreEqual(esrPbExp.Int("auditErrorCount", -1), esrPB.AuditErrorCount);
                Assert.AreEqual(esrPbExp.Int("auditWarningCount", -1), esrPB.AuditWarningCount);
                Assert.AreEqual(esrPbExp.Int("totalErrors", -1), esrPB.TotalErrors);
                Assert.AreEqual(esrPbExp.Int("totalWarnings", -1), esrPB.TotalWarnings);
                Assert.AreEqual(esrPbExp.Int("autoFixableCount", -1), esrPB.AutoFixableCount);
                Assert.AreEqual(esrPbExp.Int("readinessScore", -1), esrPB.ReadinessScore);
                Assert.AreEqual(esrPbExp.Bool("readyForRelease", true), esrPB.ReadyForRelease);

                var esrPaExp = esrSec["provingAfter"];
                var esrPH = TacSimEncounterStudioModel.HealEncounterSuite(esrProvingDoc, "proving_scenarios", esrCat);
                Assert.AreEqual(esrPaExp.Bool("changed", false), esrPH.Changed);
                Assert.AreEqual(esrPaExp.Int("totalActions", -1), esrPH.TotalActions);
                Assert.AreEqual(esrPaExp.Int("itemCountAfter", -1), esrPH.AfterReadiness.ItemCount);
                AssertEsrList(esrPaExp["coveredModesAfter"], esrPH.AfterReadiness.CoveredModes);
                AssertEsrList(esrPaExp["missingModesAfter"], esrPH.AfterReadiness.MissingModes);
                Assert.AreEqual(esrPaExp.Int("totalErrorsAfter", -1), esrPH.AfterReadiness.TotalErrors);
                Assert.AreEqual(esrPaExp.Int("totalWarningsAfter", -1), esrPH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(esrPaExp.Int("autoFixableCountAfter", -1), esrPH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(esrPaExp.Int("readinessScoreAfter", -1), esrPH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(esrPaExp.Bool("readyForReleaseAfter", false), esrPH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(esrPaExp.Bool("secondRunChanged", true), TacSimEncounterStudioModel.HealEncounterSuite(esrPH.Doc, "proving_scenarios", esrCat).Changed);

                // 3) Picket cast
                var esrDoctrineSources = new Dictionary<string, string>
                {
                    ["kirkwood_picket"] = "fn think(v, c) { hold(); }\n",
                };
                var esrPicketDoc = JsonNode.Parse(@"{
                    ""corvette"": {
                        ""commander"": ""Customs Picket Commander"",
                        ""organization"": ""Republic Customs"",
                        ""hull_name"": ""Corvette"",
                        ""unit"": ""tacsim.unit.ghost_corvette"",
                        ""overlay"": ""tacsim.unit.corvette"",
                        ""doctrine"": ""kirkwood_picket"",
                        ""doctrine_sha256"": ""00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e"",
                        ""pos_m"": [0, 0, 0],
                        ""vel_mmps"": [0, 20000, 0]
                    },
                    ""raider"": {
                        ""commander"": ""Kaelen Vane"",
                        ""organization"": ""Kirkwood Corsairs"",
                        ""hull_name"": ""Belt Raider"",
                        ""unit"": ""tacsim.unit.raider_heavy"",
                        ""overlay"": ""tacsim.unit.raider_heavy"",
                        ""doctrine"": ""belt_raider"",
                        ""doctrine_sha256"": ""47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4"",
                        ""pos_m"": [100000, 0, 0],
                        ""vel_mmps"": [15000, 0, 0]
                    }
                }");
                var esrKbExp = esrSec["picketBefore"];
                var esrKB = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(esrPicketDoc, "picket_cast", esrCat, esrDoctrineSources);
                Assert.AreEqual(esrKbExp.Str("suiteKind", ""), esrKB.SuiteKind);
                Assert.AreEqual(esrKbExp.Int("itemCount", -1), esrKB.ItemCount);
                Assert.AreEqual(esrKbExp.Str("picketEngagementVerdict", ""), esrKB.PicketEngagementVerdict);
                Assert.AreEqual(esrKbExp.Int("auditErrorCount", -1), esrKB.AuditErrorCount);
                Assert.AreEqual(esrKbExp.Int("auditWarningCount", -1), esrKB.AuditWarningCount);
                Assert.AreEqual(esrKbExp.Int("totalErrors", -1), esrKB.TotalErrors);
                Assert.AreEqual(esrKbExp.Int("totalWarnings", -1), esrKB.TotalWarnings);
                Assert.AreEqual(esrKbExp.Int("autoFixableCount", -1), esrKB.AutoFixableCount);
                Assert.AreEqual(esrKbExp.Int("readinessScore", -1), esrKB.ReadinessScore);
                Assert.AreEqual(esrKbExp.Bool("readyForRelease", true), esrKB.ReadyForRelease);

                var esrKaExp = esrSec["picketAfter"];
                var esrKH = TacSimEncounterStudioModel.HealEncounterSuite(esrPicketDoc, "picket_cast", esrCat, esrDoctrineSources);
                Assert.AreEqual(esrKaExp.Bool("changed", false), esrKH.Changed);
                Assert.AreEqual(esrKaExp.Int("totalActions", -1), esrKH.TotalActions);
                Assert.AreEqual(esrKaExp.Int("itemCountAfter", -1), esrKH.AfterReadiness.ItemCount);
                Assert.AreEqual(esrKaExp.Str("picketEngagementVerdictAfter", ""), esrKH.AfterReadiness.PicketEngagementVerdict);
                Assert.AreEqual(esrKaExp.Int("totalErrorsAfter", -1), esrKH.AfterReadiness.TotalErrors);
                Assert.AreEqual(esrKaExp.Int("totalWarningsAfter", -1), esrKH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(esrKaExp.Int("autoFixableCountAfter", -1), esrKH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(esrKaExp.Int("readinessScoreAfter", -1), esrKH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(esrKaExp.Bool("readyForReleaseAfter", false), esrKH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(esrKaExp.Bool("secondRunChanged", true), TacSimEncounterStudioModel.HealEncounterSuite(esrKH.Doc, "picket_cast", esrCat, esrDoctrineSources).Changed);
            }

            // Unified Mind Suite Readiness Scorecard & 1-Click 3-Format Hygiene Healer (engine #92)
            {
                var msrSec = fx["mindSuiteReadinessAndHealer"];

                // 1) Mind Script
                var msrScriptDoc = JsonNode.NewObject();
                msrScriptDoc["kind"] = JsonNode.FromString("mind_script");
                msrScriptDoc["repo_path"] = JsonNode.FromString("minds/broken.rhai");
                msrScriptDoc["source"] = JsonNode.FromString(string.Join("\n", new[]
                {
                    "fn helper_live(v) { return contact(v, 1); }",
                    "fn dead_legacy(v) { return range_to(v, 0); }",
                    "/* unclosed note",
                }));
                var msrSbExp = msrSec["scriptBefore"];
                var msrSB = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(msrScriptDoc, "mind_script");
                Assert.AreEqual(msrSbExp.Str("suiteKind", ""), msrSB.SuiteKind);
                Assert.AreEqual(msrSbExp.Int("itemCount", -1), msrSB.ItemCount);
                Assert.AreEqual(msrSbExp.Int("totalErrors", -1), msrSB.TotalErrors);
                Assert.AreEqual(msrSbExp.Int("totalWarnings", -1), msrSB.TotalWarnings);
                Assert.AreEqual(msrSbExp.Int("autoFixableCount", -1), msrSB.AutoFixableCount);
                Assert.AreEqual(msrSbExp.Int("manualActionCount", -1), msrSB.ManualActionCount);
                Assert.AreEqual(msrSbExp.Int("readinessScore", -1), msrSB.ReadinessScore);
                Assert.AreEqual(msrSbExp.Bool("readyForRelease", true), msrSB.ReadyForRelease);

                var msrSaExp = msrSec["scriptAfter"];
                var msrSH = TacSimMindEnvelopeModel.HealMindSuite(msrScriptDoc, "mind_script");
                Assert.AreEqual(msrSaExp.Bool("changed", false), msrSH.Changed);
                Assert.AreEqual(msrSaExp.Int("totalActions", -1), msrSH.TotalActions);
                Assert.AreEqual(msrSaExp.Int("itemCountAfter", -1), msrSH.AfterReadiness.ItemCount);
                Assert.AreEqual(msrSaExp.Int("totalErrorsAfter", -1), msrSH.AfterReadiness.TotalErrors);
                Assert.AreEqual(msrSaExp.Int("totalWarningsAfter", -1), msrSH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(msrSaExp.Int("autoFixableCountAfter", -1), msrSH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(msrSaExp.Int("readinessScoreAfter", -1), msrSH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(msrSaExp.Bool("readyForReleaseAfter", false), msrSH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(msrSaExp.Bool("secondRunChanged", true), TacSimMindEnvelopeModel.HealMindSuite(msrSH.Doc, "mind_script").Changed);

                // 2) Mind Envelope
                var msrEnvDoc = JsonNode.Parse(@"{
                    ""declared_class"": ""IV"",
                    ""mind_abi"": ""rhai=1.26.0;api=10;stock=3"",
                    ""schema"": {
                        ""sections"": [
                            {
                                ""id"": ""helm"",
                                ""label"": ""Helm"",
                                ""station"": ""helm"",
                                ""fields"": [
                                    { ""id"": ""band_m"", ""label"": ""Band"", ""widget"": { ""kind"": ""slider"", ""min"": 400, ""max"": 100, ""step"": 0, ""scale"": 3, ""default"": 999, ""unit"": ""m"" } },
                                    { ""id"": ""stance"", ""label"": ""Stance"", ""widget"": { ""kind"": ""choice"", ""choices"": [], ""default"": ""hold"" } }
                                ]
                            },
                            {
                                ""id"": ""helm"",
                                ""label"": ""Helm Dup"",
                                ""station"": ""helm"",
                                ""fields"": [
                                    { ""id"": ""band_m"", ""label"": ""Band Extra"", ""widget"": { ""kind"": ""slider"", ""min"": 0, ""max"": 5, ""step"": 10, ""scale"": 1, ""default"": 0, ""unit"": ""m"" } }
                                ]
                            }
                        ]
                    },
                    ""presets"": {
                        ""Hold"": { ""band_m"": 9999, ""ghost"": 1 },
                        ""hold"": { ""band_m"": 200 }
                    }
                }");
                var msrEbExp = msrSec["envelopeBefore"];
                var msrEB = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(msrEnvDoc, "mind_envelope");
                Assert.AreEqual(msrEbExp.Str("suiteKind", ""), msrEB.SuiteKind);
                Assert.AreEqual(msrEbExp.Str("declaredClass", ""), msrEB.DeclaredClass);
                Assert.AreEqual(msrEbExp.Int("itemCount", -1), msrEB.ItemCount);
                Assert.AreEqual(msrEbExp.Int("presetCount", -1), msrEB.PresetCount);
                Assert.AreEqual(msrEbExp.Int("totalErrors", -1), msrEB.TotalErrors);
                Assert.AreEqual(msrEbExp.Int("totalWarnings", -1), msrEB.TotalWarnings);
                Assert.AreEqual(msrEbExp.Int("autoFixableCount", -1), msrEB.AutoFixableCount);
                Assert.AreEqual(msrEbExp.Int("manualActionCount", -1), msrEB.ManualActionCount);
                Assert.AreEqual(msrEbExp.Int("readinessScore", -1), msrEB.ReadinessScore);
                Assert.AreEqual(msrEbExp.Bool("readyForRelease", true), msrEB.ReadyForRelease);

                Assert.IsFalse(TacSimMindEnvelopeModel.HealMindSuite(msrEnvDoc, "mind_envelope").Changed);

                // 3) Mind Manifest (with companion triad)
                var msrTriad = new TacSimMindEnvelopeModel.StudioMindSuiteTriadContext
                {
                    ScriptSource = "fn think(v, c) { this.phase = 1; hold(); }\n",
                    EnvelopeDoc = JsonNode.Parse(@"{ ""declared_class"": ""II"", ""mind_abi"": ""rhai=1.26.0;api=10;stock=3"", ""schema"": { ""sections"": [] }, ""presets"": {} }"),
                    EnvelopeRawText = "{\"declared_class\":\"II\"}\n",
                };
                var msrManDoc = JsonNode.Parse($@"{{
                    ""name"": """",
                    ""content_id"": ""house.broken_drill"",
                    ""declared_class"": ""IV"",
                    ""ops_ceiling"": 9000,
                    ""mind_abi"": ""rhai=1.0.0"",
                    ""source_bytes"": 10,
                    ""source_sha256"": ""{new string('A', 64)}"",
                    ""envelope_sha256"": ""{new string('f', 64)}"",
                    ""functions"": [""helper"", ""helper""],
                    ""memory_keys"": [""very_long_memory_key_name_exceeding_24_chars"", ""dup"", ""dup""]
                }}");
                var msrMbExp = msrSec["manifestBefore"];
                var msrMB = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(msrManDoc, "mind_manifest", msrTriad);
                Assert.AreEqual(msrMbExp.Str("suiteKind", ""), msrMB.SuiteKind);
                Assert.AreEqual(msrMbExp.Str("declaredClass", ""), msrMB.DeclaredClass);
                Assert.AreEqual(msrMbExp.Int("totalErrors", -1), msrMB.TotalErrors);
                Assert.AreEqual(msrMbExp.Int("totalWarnings", -1), msrMB.TotalWarnings);
                Assert.AreEqual(msrMbExp.Int("autoFixableCount", -1), msrMB.AutoFixableCount);
                Assert.AreEqual(msrMbExp.Int("manualActionCount", -1), msrMB.ManualActionCount);
                Assert.AreEqual(msrMbExp.Int("readinessScore", -1), msrMB.ReadinessScore);
                Assert.AreEqual(msrMbExp.Bool("readyForRelease", true), msrMB.ReadyForRelease);

                Assert.IsFalse(TacSimMindEnvelopeModel.HealMindSuite(msrManDoc, "mind_manifest").Changed);
            }

            // Unified Goods Catalog Economy, Measures & Value-Chain Readiness Scorecard & Full Healer (engine #94)
            {
                var gcrSec = fx["goodsCatalogReadinessAndHealer"];
                var gcrDoc = JsonNode.Parse(@"{
                    ""version"": 10,
                    ""measures"": [{ ""id"": ""si.mass_kg"", ""unit"": ""kg"", ""word"": ""mass"" }],
                    ""goods"": [
                        { ""id"": ""metal_ore"", ""label"": ""Metal Ore"", ""family"": ""metals"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.ore"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 500 }, ""reference_major"": 70 },
                        { ""id"": ""metals"", ""label"": ""Metal Concentrate"", ""family"": ""metals"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 50 },
                        { ""id"": ""osmium_brick"", ""label"": ""Osmium Brick"", ""family"": ""alloys"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 20 }, ""reference_major"": 5000 },
                        { ""id"": """", ""label"": ""Bad Cargo"", ""family"": ""parts"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""crate"", ""measures"": { ""si.mass_kg"": 0, ""si.volume_l"": -10 }, ""reference_major"": 0 }
                    ]
                }");

                var gcrB = gcrSec["beforeHeal"];
                var gcrBefore = TacSimGoodsAuditModel.AnalyzeCatalogReadiness(gcrDoc);
                Assert.AreEqual(gcrB.Bool("isGoodsTable", false), gcrBefore.IsGoodsTable);
                Assert.AreEqual(gcrB.Int("totalGoods", -1), gcrBefore.TotalGoods);
                Assert.AreEqual(gcrB.Bool("hasRequiredMeasures", true), gcrBefore.HasRequiredMeasures);
                Assert.AreEqual(gcrB.Bool("hasPropellant", true), gcrBefore.HasPropellant);
                Assert.AreEqual(gcrB.Bool("hasProvisions", true), gcrBefore.HasProvisions);
                Assert.AreEqual(gcrB.Int("totalErrors", -1), gcrBefore.TotalErrors);
                Assert.AreEqual(gcrB.Int("totalWarnings", -1), gcrBefore.TotalWarnings);
                Assert.AreEqual(gcrB.Int("autoFixableCount", -1), gcrBefore.AutoFixableCount);
                Assert.AreEqual(gcrB.Int("manualActionCount", -1), gcrBefore.ManualActionCount);
                Assert.AreEqual(gcrB.Int("readinessScore", -1), gcrBefore.ReadinessScore);
                Assert.AreEqual(gcrB.Bool("readyForRelease", true), gcrBefore.ReadyForRelease);
            }

            // Unified Charter Contract & Passenger Economy Readiness Scorecard & 4-Stage Healer (engine #96)
            {
                var ccrSec = fx["charterContractReadinessAndHealer"];
                var ccrPorts = new List<StudioPortEntry>
                {
                    new StudioPortEntry { Id = "ceres", Venue = "ceres", Location = "ceres" },
                    new StudioPortEntry { Id = "stickney", Venue = "stickney", Location = "stickney" },
                };
                var ccrBrokenDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.charters.broken_golden"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""crew.orphan"": {
                            ""kind"": ""crew_offer"",
                            ""def"": {
                                ""npc"": ""npc.missing_driller"",
                                ""terms"": { ""schema"": 1, ""port"": ""ghost_station"", ""duties"": [""mining"", ""mining"", ""piracy""] }
                            }
                        },
                        ""npc.nadia"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Nadia"",
                                ""room_pack"": ""neighborhood.ceres_freeport"",
                                ""room"": ""room.c10_slack_line"",
                                ""tier"": ""minor"",
                                ""profile"": { ""command_refs"": [] }
                            }
                        },
                        ""passenger.nadia"": {
                            ""kind"": ""passenger"",
                            ""def"": {
                                ""npc"": ""npc.nadia"",
                                ""origin"": ""ceres"",
                                ""destination"": ""ghost_port"",
                                ""opening_fare_minor"": 40000,
                                ""max_fare_minor"": 40000,
                                ""funding_minor"": 20000
                            }
                        }
                    }
                }");

                var ccrB = ccrSec["brokenBefore"];
                var ccrBefore = TacSimCharterContractAuditModel.AnalyzePackReadiness(ccrBrokenDoc, ccrPorts);
                Assert.AreEqual(ccrB.Int("crewCount", -1), ccrBefore.CrewCount);
                Assert.AreEqual(ccrB.Int("passengerCount", -1), ccrBefore.PassengerCount);
                Assert.AreEqual(ccrB.Int("orphanNpcCount", -1), ccrBefore.OrphanNpcCount);
                Assert.AreEqual(ccrB.Int("unknownPortCount", -1), ccrBefore.UnknownPortCount);
                Assert.AreEqual(ccrB.Int("flatFareCount", -1), ccrBefore.FlatFareCount);
                Assert.AreEqual(ccrB.Int("totalErrors", -1), ccrBefore.TotalErrors);
                Assert.AreEqual(ccrB.Int("totalWarnings", -1), ccrBefore.TotalWarnings);
                Assert.AreEqual(ccrB.Int("readinessScore", -1), ccrBefore.ReadinessScore);
                Assert.AreEqual(ccrB.Bool("readyForRelease", true), ccrBefore.ReadyForRelease);

                // Empty pack bootstrap
                var ccrEmptyDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.charters.empty"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {}
                }");
                var ccrEbExp = ccrSec["emptyBefore"];
                var ccrEB = TacSimCharterContractAuditModel.AnalyzePackReadiness(ccrEmptyDoc, ccrPorts);
                Assert.AreEqual(ccrEbExp.Bool("hasCharters", true), ccrEB.HasCharters);
                Assert.AreEqual(ccrEbExp.Int("totalErrors", -1), ccrEB.TotalErrors);
                Assert.AreEqual(ccrEbExp.Int("totalWarnings", -1), ccrEB.TotalWarnings);
                Assert.AreEqual(ccrEbExp.Int("readinessScore", -1), ccrEB.ReadinessScore);
                Assert.AreEqual(ccrEbExp.Bool("readyForRelease", true), ccrEB.ReadyForRelease);
            }

            // Live Studio Command Center (31-Domain + Quality Delta + Cross-Pack) & 1-Click Fix (engine #108)
            {
                var lccSec = fx["liveStudioCommandCenterAndOneClickFix"];
                var lccStaged = new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = lccSec.Str("stationId", ""),
                        RepoPath = lccSec.Str("stationRepoPath", ""),
                        BaselinePrettyJson = lccSec["baseStation"].ToJson(),
                        CurrentDoc = lccSec["editedStation"],
                        IsChecked = true,
                        Digest = "s1",
                    },
                    new StagedContentFile
                    {
                        Id = lccSec.Str("castId", ""),
                        RepoPath = lccSec.Str("castRepoPath", ""),
                        BaselinePrettyJson = lccSec["baseCast"].ToJson(),
                        CurrentDoc = lccSec["brokenCast"],
                        IsChecked = true,
                        Digest = "c1",
                    },
                    new StagedContentFile
                    {
                        Id = lccSec.Str("regionId", ""),
                        RepoPath = lccSec.Str("regionRepoPath", ""),
                        BaselinePrettyJson = lccSec["baseRegion"].ToJson(),
                        CurrentDoc = lccSec["regressedRegion"],
                        IsChecked = true,
                        Digest = "r1",
                    },
                };

                var lccBExp = lccSec["expectedBefore"];
                var lccBefore = TacSimStudioHealthDashboardModel.BuildLiveCommandCenter(null, lccStaged);
                Assert.AreEqual(lccBExp.Int("stagedPackCount", -1), lccBefore.StagedPackCount);
                Assert.AreEqual(lccBExp.Int("auditedStagedCount", -1), lccBefore.AuditedStagedCount);
                Assert.AreEqual(lccBExp.Int("regressedPackCount", -1), lccBefore.RegressedPackCount);
                Assert.AreEqual(lccBExp.Int("improvedPackCount", -1), lccBefore.ImprovedPackCount);
                Assert.AreEqual(lccBExp.Int("crossPackBrokenCount", -1), lccBefore.CrossPackBrokenCount);
                Assert.AreEqual(lccBExp.Int("autoFixableTotal", -1), lccBefore.AutoFixableTotal);
                Assert.AreEqual(lccBExp.Int("blockerCount", -1), lccBefore.BlockerCount);
                Assert.AreEqual(lccBExp.Int("liveReadinessScore", -1), lccBefore.LiveReadinessScore);
                Assert.AreEqual(lccBExp.Str("releaseVerdict", ""), lccBefore.ReleaseVerdict);
                Assert.AreEqual(lccBExp.Bool("oneClickFixAvailable", false), lccBefore.OneClickFixAvailable);
                Assert.AreEqual(lccBExp.Str("oneClickFixSummary", ""), lccBefore.OneClickFixSummary);
                var lccHotArr = lccBExp["hotspots"].AsArray();
                Assert.AreEqual(lccHotArr.Count, lccBefore.LiveHotspots.Count);
                for (int lccHi = 0; lccHi < lccHotArr.Count; lccHi++)
                {
                    var expH = lccHotArr[lccHi];
                    var actH = lccBefore.LiveHotspots[lccHi];
                    Assert.AreEqual(expH.Str("packId", ""), actH.PackId);
                    Assert.AreEqual(expH.Str("domain", ""), actH.Domain);
                    Assert.AreEqual(expH.Str("pillarId", ""), actH.PillarId);
                    Assert.AreEqual(expH.Int("stagedErrorCount", -1), actH.StagedErrorCount);
                    Assert.AreEqual(expH.Int("stagedWarningCount", -1), actH.StagedWarningCount);
                    Assert.AreEqual(expH.Bool("regressed", false), actH.Regressed);
                    Assert.AreEqual(expH.Int("scoreDelta", -999), actH.ScoreDelta);
                    Assert.AreEqual(expH.Int("crossPackBreakCount", -1), actH.CrossPackBreakCount);
                    Assert.AreEqual(expH.Int("autoFixableCount", -1), actH.AutoFixableCount);
                    Assert.AreEqual(expH.Str("recommendedAction", ""), actH.RecommendedAction);
                    Assert.AreEqual(expH.Int("urgencyScore", -1), actH.UrgencyScore);
                    Assert.AreEqual(expH.Str("severityTier", ""), actH.SeverityTier);
                }
            }

            // Pack Cloner Post-Clone Verification, Slug-Leak Scrubber & Auto-Heal (engine #109)
            {
                var pcvSec = fx["packClonerVerificationAndAutoHeal"];
                void AssertPcvClone(JsonNode exp, StudioVerifiedCloneResult act)
                {
                    var ids = exp["entryIds"].AsArray();
                    var actIds = new List<string>(act.Result.Primary.Doc["entries"].AsObject().Keys);
                    Assert.AreEqual(string.Join("\n", ids.ConvertAll(n => n.AsString(""))), string.Join("\n", actIds));
                    Assert.AreEqual(exp.Int("renamedEntryCount", -1), act.RenamedEntryCount);
                    Assert.AreEqual(exp.Int("integrityScore", -1), act.Verification.IntegrityScore);
                    Assert.AreEqual(exp["collidingEntryIds"].Count, act.Verification.CollidingEntryIds.Count);
                    Assert.AreEqual(exp["leakedSlugPaths"].Count, act.Verification.LeakedSlugPaths.Count);
                    Assert.AreEqual(exp.Bool("readyToStage", false), act.Verification.ReadyToStage);
                    Assert.AreEqual(exp.Str("summary", ""), act.Verification.Summary);
                }

                AssertPcvClone(pcvSec["expectedStationClone"], TacSimPackClonerModel.CloneWithFreshEntryIds(
                    pcvSec["srcStationDoc"],
                    "neighborhood.ceres_dock",
                    "atlas/neighborhood.ceres_dock.json",
                    "pallas_dock",
                    "Pallas Dock",
                    null,
                    null));
                AssertPcvClone(pcvSec["expectedRegionClone"], TacSimPackClonerModel.CloneWithFreshEntryIds(
                    pcvSec["brokenRegionDoc"],
                    "region.old_crater",
                    "atlas/region.old_crater.json",
                    "juno_crater",
                    "",
                    null,
                    null));

                var pcvColExp = pcvSec["expectedCollision"];
                var pcvColDraft = TacSimPackClonerModel.CloneDocumentWithNewSlug(
                    pcvSec["brokenRegionDoc"],
                    "region.old_crater",
                    "atlas/region.old_crater.json",
                    "juno_crater",
                    "Juno Crater");
                var pcvColVer = TacSimPackClonerModel.VerifyClonedPack(
                    pcvSec["brokenRegionDoc"],
                    "region.old_crater",
                    "atlas/region.old_crater.json",
                    pcvColDraft,
                    null,
                    new List<StagedContentFile>
                    {
                        new StagedContentFile { Id = "region.juno_crater", RepoPath = "atlas/region.juno_crater.json" },
                    });
                Assert.AreEqual(pcvColExp.Bool("packIdCollision", false), pcvColVer.PackIdCollision);
                Assert.AreEqual(pcvColExp.Bool("readyToStage", true), pcvColVer.ReadyToStage);
                Assert.AreEqual(pcvColExp.Int("integrityScore", -1), pcvColVer.IntegrityScore);
                Assert.AreEqual(pcvColExp.Str("summary", ""), pcvColVer.Summary);
            }

            // Storefront 3-File Bundle Economics & 1-Click Auto-Tuner (engine #112)
            {
                var sbeSec = fx["storefrontBundleEconomicsAndAutoTune"];
                var sbeCat = ContentStudioCatalog.Empty();
                var sbeSt = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Name = "Ceres Freeport", Version = 4 };
                sbeSt.Rooms.Add(new StudioRoomEntry { Id = "room.c01_dock", Name = "Dock", Zone = "docks" });
                sbeSt.Rooms.Add(new StudioRoomEntry { Id = "room.c10_exchange", Name = "Main Exchange", Zone = "public" });
                sbeCat.Stations.Add(sbeSt);
                sbeCat.Ports.Add(new StudioPortEntry { Id = "ceres_port", Venue = "ceres_freeport", Location = "ceres_freeport", Area = "neighborhood.ceres_freeport" });
                sbeCat.Goods.Add(new StudioGoodEntry { Id = "structural_alloys", Label = "Structural Alloys", ReferenceMajor = 720.0 });
                sbeCat.Goods.Add(new StudioGoodEntry { Id = "water", Label = "Water Ice", ReferenceMajor = 140.0 });

                var sbeRaw = sbeSec["riskySpec"];
                var sbeSpec = new StudioStorefrontBundleSpec
                {
                    StationSlug = sbeRaw.Str("stationSlug", ""),
                    PortId = sbeRaw.Str("portId", ""),
                    RoomId = sbeRaw.Str("roomId", ""),
                    VendorSlug = sbeRaw.Str("vendorSlug", ""),
                    OrgName = sbeRaw.Str("orgName", ""),
                    ClerkName = sbeRaw.Str("clerkName", ""),
                    CapitalMajor = sbeRaw.Int("capitalMajor", 0),
                    Faction = sbeRaw.Str("faction", ""),
                };
                var sbeGoodsArr = sbeRaw["goods"].AsArray();
                for (int sbeGi = 0; sbeGi < sbeGoodsArr.Count; sbeGi++)
                {
                    var gNode = sbeGoodsArr[sbeGi];
                    sbeSpec.Goods.Add(new StorefrontGoodSpec
                    {
                        Good = gNode.Str("good", ""),
                        AskPriceMajor = gNode.Int("askPriceMajor", 0),
                        StockQty = gNode.Int("stockQty", 0),
                        BidPriceMajor = gNode.Int("bidPriceMajor", 0),
                        IntakeQty = gNode.Int("intakeQty", 0),
                    });
                }

                var sbeBExp = sbeSec["expectedBefore"];
                var sbeBefore = TacSimStorefrontBundleModel.AnalyzeBundleEconomics(sbeSpec, sbeCat);
                Assert.AreEqual(sbeBExp.Int("inventoryValueMajor", -1), sbeBefore.InventoryValueMajor);
                Assert.AreEqual(sbeBExp.Int("totalBidExposureMajor", -1), sbeBefore.TotalBidExposureMajor);
                Assert.AreEqual(sbeBExp.Int("recommendedCapitalMajor", -1), sbeBefore.RecommendedCapitalMajor);
                Assert.AreEqual(sbeBExp.Int("bidCoveragePct", -1), sbeBefore.BidCoveragePct);
                Assert.AreEqual(sbeBExp.Int("errorCount", -1), sbeBefore.ErrorCount);
                Assert.AreEqual(sbeBExp.Int("warningCount", -1), sbeBefore.WarningCount);
                Assert.AreEqual(sbeBExp.Int("autoFixableCount", -1), sbeBefore.AutoFixableCount);
                Assert.AreEqual(sbeBExp.Int("readinessScore", -1), sbeBefore.ReadinessScore);
                Assert.AreEqual(sbeBExp.Bool("clientAuditsClean", true), sbeBefore.ClientAuditsClean);
                Assert.AreEqual(sbeBExp.Str("summary", ""), sbeBefore.Summary);

                var sbeTExp = sbeSec["expectedTune1"];
                var sbeTune1 = TacSimStorefrontBundleModel.AutoTuneBundleSpec(sbeSpec, sbeCat);
                var sbeTune2 = TacSimStorefrontBundleModel.AutoTuneBundleSpec(sbeTune1.TunedSpec, sbeCat);
                Assert.AreEqual(sbeTExp.Bool("changed", false), sbeTune1.Changed);
                Assert.AreEqual(sbeTExp.Bool("tunedCapital", false), sbeTune1.TunedCapital);
                Assert.AreEqual(sbeTExp.Int("tunedPricesCount", -1), sbeTune1.TunedPricesCount);
                Assert.AreEqual(sbeTExp.Int("fixedRoomOrPortCount", -1), sbeTune1.FixedRoomOrPortCount);
                Assert.AreEqual(sbeTExp.Int("totalActions", -1), sbeTune1.TotalActions);
                Assert.AreEqual(sbeTExp.Str("tunedRoomId", ""), sbeTune1.TunedSpec.RoomId);
                Assert.AreEqual(sbeTExp.Str("tunedPortId", ""), sbeTune1.TunedSpec.PortId);
                Assert.AreEqual(sbeTExp.Int("tunedCapitalMajor", -1), sbeTune1.TunedSpec.CapitalMajor);
                Assert.AreEqual(sbeTExp["afterReport"].Int("readinessScore", -1), sbeTune1.AfterReport.ReadinessScore);
                Assert.AreEqual(sbeTExp["afterReport"].Int("bidCoveragePct", -1), sbeTune1.AfterReport.BidCoveragePct);
                Assert.AreEqual(sbeTExp.Str("summary", ""), sbeTune1.Summary);
                Assert.AreEqual(sbeSec.Bool("expectedTune2Changed", true), sbeTune2.Changed);
            }

            // Cast Pack Dialogue QA Battery, 2350 Lore Linter & 1-Click Auto-Grounder (engine #113)
            {
                var cdqSec = fx["castPackDialogueQaAndAutoGround"];
                var cdqBExp = cdqSec["expectedBefore"];
                var cdqBefore = TacSimNpcDialogueSimModel.RunCastPackDialogueQa(cdqSec["brokenCastDoc"]);
                Assert.AreEqual(cdqBExp.Int("npcCount", -1), cdqBefore.NpcCount);
                Assert.AreEqual(cdqBExp.Int("cleanNpcCount", -1), cdqBefore.CleanNpcCount);
                Assert.AreEqual(cdqBExp.Int("averageGroundingPct", -1), cdqBefore.AverageGroundingPct);
                Assert.AreEqual(cdqBExp.Int("bannedTermHitCount", -1), cdqBefore.BannedTermHitCount);
                Assert.AreEqual(cdqBExp.Int("selfConflictCount", -1), cdqBefore.SelfConflictCount);
                Assert.AreEqual(cdqBExp.Int("errorCount", -1), cdqBefore.ErrorCount);
                Assert.AreEqual(cdqBExp.Int("warningCount", -1), cdqBefore.WarningCount);
                Assert.AreEqual(cdqBExp.Int("autoFixableCount", -1), cdqBefore.AutoFixableCount);
                Assert.AreEqual(cdqBExp.Int("qaScore", -1), cdqBefore.QaScore);
                Assert.AreEqual(cdqBExp.Bool("readyForRelease", true), cdqBefore.ReadyForRelease);
                Assert.AreEqual(cdqBExp.Str("summary", ""), cdqBefore.Summary);
            }

            // Combat Unit Matchup Parity Gate & 1-Click Counter-Tuner (engine #115)
            {
                var umpSec = fx["unitMatchupParityAndCounterTuner"];
                var umpLeft = TacSimUnitDesignerModel.Parse(umpSec["protoDoc"]);
                var umpParityOpp = TacSimCombatDuelModel.BuildBenchmarkOpponentModel(umpSec.Str("parityTargetPreset", "heavy_mk1"));
                var umpParityOpts = new TacSimUnitCompareModel.StudioUnitMatchupParityOptions
                {
                    RangeM = 1000.0,
                    Facet = "front",
                    GoalMode = "parity",
                };
                var umpPBefore = TacSimUnitCompareModel.AnalyzeMatchupParity(umpLeft, umpParityOpp, umpParityOpts);
                var umpPBExp = umpSec["expectedParityBefore"];
                Assert.AreEqual(umpPBExp.Str("verdict", ""), umpPBefore.Verdict);
                Assert.AreEqual(umpPBExp.Double("leftTtkS", -1), umpPBefore.LeftTtkS.Value, 1e-6);
                Assert.AreEqual(umpPBExp.Double("rightTtkS", -1), umpPBefore.RightTtkS.Value, 1e-6);
                Assert.AreEqual(umpPBExp.Double("ttkRatio", -1), umpPBefore.TtkRatio.Value, 1e-6);
                Assert.AreEqual(umpPBExp.Int("rangeBandsWon", -1), umpPBefore.RangeBandsWon);
                Assert.AreEqual(umpPBExp.Int("rangeBandsEven", -1), umpPBefore.RangeBandsEven);
                Assert.AreEqual(umpPBExp.Int("rangeBandsLost", -1), umpPBefore.RangeBandsLost);
                Assert.AreEqual(umpPBExp.Int("errorCount", -1), umpPBefore.ErrorCount);
                Assert.AreEqual(umpPBExp.Int("warnCount", -1), umpPBefore.WarnCount);
                Assert.AreEqual(umpPBExp.Int("autoFixableCount", -1), umpPBefore.AutoFixableCount);
                Assert.AreEqual(umpPBExp.Int("matchupScore", -1), umpPBefore.MatchupScore);
                Assert.AreEqual(umpPBExp.Bool("meetsGoal", true), umpPBefore.MeetsGoal);
                Assert.AreEqual(umpPBExp.Str("summary", ""), umpPBefore.Summary);

                var umpPTExp = umpSec["expectedParityTune1"];
                var umpPTune1 = TacSimUnitCompareModel.AutoTuneUnitDocForMatchup(umpSec["protoDoc"], umpParityOpp, umpParityOpts);
                var umpPTune2 = TacSimUnitCompareModel.AutoTuneUnitDocForMatchup(umpPTune1.Doc, umpParityOpp, umpParityOpts);
                Assert.AreEqual(umpPTExp.Bool("changed", false), umpPTune1.Changed);
                Assert.AreEqual(umpPTExp.Int("fixesApplied", -1), umpPTune1.FixesApplied);
                Assert.AreEqual(umpPTExp.Bool("tunedThermal", false), umpPTune1.TunedThermal);
                Assert.AreEqual(umpPTExp.Bool("tunedHullScale", false), umpPTune1.TunedHullScale);
                Assert.AreEqual(umpPTExp.Double("hullScaleFactor", -1), umpPTune1.HullScaleFactor, 1e-6);
                Assert.AreEqual(umpPTExp.Int("heatDissipationBefore", -1), umpPTune1.HeatDissipationBefore.Value);
                Assert.AreEqual(umpPTExp.Int("heatDissipationAfter", -1), umpPTune1.HeatDissipationAfter.Value);
                Assert.AreEqual(umpPTExp["afterReport"].Int("matchupScore", -1), umpPTune1.AfterReport.MatchupScore);
                Assert.AreEqual(umpPTExp["afterReport"].Bool("meetsGoal", false), umpPTune1.AfterReport.MeetsGoal);
                Assert.AreEqual(umpPTExp["afterReport"].Str("summary", ""), umpPTune1.AfterReport.Summary);
                Assert.AreEqual(umpSec.Bool("expectedParityTune2Changed", true), umpPTune2.Changed);

                var umpCounterOpp = TacSimCombatDuelModel.BuildBenchmarkOpponentModel(umpSec.Str("counterTargetPreset", "heavy_mk1"));
                var umpCounterOpts = new TacSimUnitCompareModel.StudioUnitMatchupParityOptions
                {
                    RangeM = 1000.0,
                    Facet = "front",
                    GoalMode = "counter",
                };
                var umpCBefore = TacSimUnitCompareModel.AnalyzeMatchupParity(umpLeft, umpCounterOpp, umpCounterOpts);
                Assert.AreEqual(umpSec["expectedCounterBefore"].Int("matchupScore", -1), umpCBefore.MatchupScore);
                var umpCTExp = umpSec["expectedCounterTune1"];
                var umpCTune1 = TacSimUnitCompareModel.AutoTuneUnitDocForMatchup(umpSec["protoDoc"], umpCounterOpp, umpCounterOpts);
                var umpCTune2 = TacSimUnitCompareModel.AutoTuneUnitDocForMatchup(umpCTune1.Doc, umpCounterOpp, umpCounterOpts);
                Assert.AreEqual(umpCTExp.Bool("changed", false), umpCTune1.Changed);
                Assert.AreEqual(umpCTExp.Int("fixesApplied", -1), umpCTune1.FixesApplied);
                Assert.AreEqual(umpCTExp.Double("hullScaleFactor", -1), umpCTune1.HullScaleFactor, 1e-6);
                Assert.AreEqual(umpCTExp["afterReport"].Int("matchupScore", -1), umpCTune1.AfterReport.MatchupScore);
                Assert.AreEqual(umpCTExp["afterReport"].Bool("meetsGoal", false), umpCTune1.AfterReport.MeetsGoal);
                Assert.AreEqual(umpSec.Bool("expectedCounterTune2Changed", true), umpCTune2.Changed);
            }

            // Workspace Semantic Breaking-Change Classifier & Reviewer Checklist (engine #117)
            {
                var sbcSec = fx["semanticBreakingChangeClassifier"];
                var sbcArr = sbcSec["stagedFiles"].AsArray();
                var sbcFiles = new System.Collections.Generic.List<StagedContentFile>();
                for (int sbcI = 0; sbcI < sbcArr.Count; sbcI++)
                {
                    var sf = sbcArr[sbcI];
                    var baseNode = sf["baselineDoc"];
                    var curNode = sf["currentDoc"];
                    var sgnNode = sf["signedDoc"];
                    sbcFiles.Add(new StagedContentFile
                    {
                        Id = sf.Str("id", ""),
                        RepoPath = sf.Str("repoPath", ""),
                        BaselinePrettyJson = baseNode != null && !baseNode.IsNull ? baseNode.ToPrettyJson() : string.Empty,
                        CurrentDoc = curNode,
                        SignedDoc = sgnNode != null && !sgnNode.IsNull ? sgnNode : null,
                        LatchedVersion = sf["latchedVersion"] != null && !sf["latchedVersion"].IsNull ? (int?)sf.Int("latchedVersion", 0) : null,
                        PreserveHistorical = sf.Bool("preserveHistorical", false),
                    });
                }
                var sbcExp = sbcSec["expectedReport"];
                var sbcRep = TacSimSemanticDiffModel.ClassifyWorkspaceBreakingChanges(sbcFiles);
                Assert.AreEqual(sbcExp.Int("fileCount", -1), sbcRep.FileCount);
                Assert.AreEqual(sbcExp.Int("newFileCount", -1), sbcRep.NewFileCount);
                Assert.AreEqual(sbcExp.Str("semverBump", ""), sbcRep.SemverBump);
                Assert.AreEqual(sbcExp.Str("riskTier", ""), sbcRep.RiskTier);
                Assert.AreEqual(sbcExp.Int("breakingCount", -1), sbcRep.BreakingCount);
                Assert.AreEqual(sbcExp.Int("cautionCount", -1), sbcRep.CautionCount);
                Assert.AreEqual(sbcExp.Int("totalAddedEntries", -1), sbcRep.TotalAddedEntries);
                Assert.AreEqual(sbcExp.Int("totalRemovedEntries", -1), sbcRep.TotalRemovedEntries);
                Assert.AreEqual(sbcExp.Int("totalModifiedEntries", -1), sbcRep.TotalModifiedEntries);
                Assert.AreEqual(sbcExp.Int("safetyScore", -1), sbcRep.SafetyScore);
                Assert.AreEqual(sbcExp.Bool("safeForFastMerge", true), sbcRep.SafeForFastMerge);
                Assert.AreEqual(sbcExp.Str("summary", ""), sbcRep.Summary);
                var sbcExpChecklist = sbcExp["reviewerChecklist"].AsArray();
                Assert.AreEqual(sbcExpChecklist.Count, sbcRep.ReviewerChecklist.Count);
                for (int sbcCi = 0; sbcCi < sbcExpChecklist.Count; sbcCi++)
                    Assert.AreEqual(sbcExpChecklist[sbcCi].AsString(""), sbcRep.ReviewerChecklist[sbcCi]);
                Assert.AreEqual(sbcSec.Str("expectedMarkdown", ""), TacSimSemanticDiffModel.FormatWorkspaceMigrationMarkdown(sbcRep));
            }

            // In-World Live Context Inspector & Cross-Entity Jump Matrix (engine #121)
            {
                var iwSec = fx["inworldLiveContextInspector"];
                var iwCat = ContentStudioCatalog.Parse(iwSec["catalog"]);
                string[] iwKeys = { "staffedCase", "vacantCase" };
                for (int iwIdx = 0; iwIdx < iwKeys.Length; iwIdx++)
                {
                    var iwCase = iwSec[iwKeys[iwIdx]];
                    var iwRoom = TacSim.Net.MushProtocol.ParseRoomView(iwCase["room"]);
                    var iwStaged = new List<string>();
                    var iwStArr = iwCase["stagedPackIds"].AsArray();
                    for (int iwSi = 0; iwSi < iwStArr.Count; iwSi++)
                        iwStaged.Add(iwStArr[iwSi].AsString(""));
                    var iwActual = TacSimInWorldShortcutResolver.ResolveInworldEditContext(
                        iwRoom,
                        iwCat,
                        iwCase.Str("activeUnitQuery", ""),
                        iwStaged);
                    var iwExp = iwCase["expected"];

                    Assert.AreEqual(iwExp.Str("stationSlug", ""), iwActual.StationSlug);
                    Assert.AreEqual(iwExp.Int("stagedTouchCount", -1), iwActual.StagedTouchCount);
                    Assert.AreEqual(iwExp.Int("totalJumpCount", -1), iwActual.TotalJumpCount);
                    Assert.AreEqual(iwExp.Str("summary", ""), iwActual.Summary);

                    void AssertJump(JsonNode expJ, StudioInworldJumpItem actJ)
                    {
                        if (expJ == null || expJ.IsNull)
                        {
                            Assert.IsNull(actJ);
                            return;
                        }
                        Assert.IsNotNull(actJ);
                        Assert.AreEqual(expJ.Str("entityKind", ""), actJ.EntityKind);
                        Assert.AreEqual(expJ.Str("packId", ""), actJ.PackId);
                        Assert.AreEqual(expJ.Str("entryId", ""), actJ.EntryId);
                        Assert.AreEqual(expJ.Str("label", ""), actJ.Label);
                        Assert.AreEqual(expJ.Str("subtitle", ""), actJ.Subtitle);
                        Assert.AreEqual(expJ.Bool("stagedDirty", false), actJ.StagedDirty);
                    }

                    AssertJump(iwExp["roomTarget"], iwActual.RoomTarget);
                    AssertJump(iwExp["portTarget"], iwActual.PortTarget);
                    AssertJump(iwExp["unitTarget"], iwActual.UnitTarget);
                    AssertJump(iwExp["lookTarget"], iwActual.LookTarget);

                    var iwExpNpcs = iwExp["npcTargets"].AsArray();
                    Assert.AreEqual(iwExpNpcs.Count, iwActual.NpcTargets.Count);
                    for (int ni = 0; ni < iwExpNpcs.Count; ni++) AssertJump(iwExpNpcs[ni], iwActual.NpcTargets[ni]);

                    var iwExpQuests = iwExp["questPackTargets"].AsArray();
                    Assert.AreEqual(iwExpQuests.Count, iwActual.QuestPackTargets.Count);
                    for (int qi = 0; qi < iwExpQuests.Count; qi++) AssertJump(iwExpQuests[qi], iwActual.QuestPackTargets[qi]);

                    var iwExpActs = iwExp["quickCreateActions"].AsArray();
                    Assert.AreEqual(iwExpActs.Count, iwActual.QuickCreateActions.Count);
                    for (int ai = 0; ai < iwExpActs.Count; ai++)
                    {
                        var ea = iwExpActs[ai];
                        var aa = iwActual.QuickCreateActions[ai];
                        Assert.AreEqual(ea.Str("domain", ""), aa.Domain);
                        Assert.AreEqual(ea.Str("label", ""), aa.Label);
                        Assert.AreEqual(ea.Str("reason", ""), aa.Reason);
                        Assert.AreEqual(ea.Str("stationPackId", ""), aa.StationPackId);
                        Assert.AreEqual(ea.Str("stationSlug", ""), aa.StationSlug);
                        Assert.AreEqual(ea.Str("roomId", ""), aa.RoomId);
                        Assert.AreEqual(ea.Str("portId", ""), aa.PortId);
                        Assert.AreEqual(ea.Str("unitId", ""), aa.UnitId);
                    }
                }
            }

            // Quest Giver Workload & Narrative Graph Rebalancer (engine #126)
            {
                var gwSec = fx["questGiverWorkloadRebalancer"];
                var gwCat = ContentStudioCatalog.Parse(gwSec["catalog"]);
                int gwCap = gwSec.Int("maxQuestsPerGiver", 3);

                void AssertGwReport(JsonNode expGw, StudioQuestGiverWorkloadReport actGw)
                {
                    Assert.AreEqual(expGw.Int("questCount", -1), actGw.QuestCount);
                    Assert.AreEqual(expGw.Int("distinctGiverCount", -1), actGw.DistinctGiverCount);
                    Assert.AreEqual(expGw.Int("maxGiverLoad", -1), actGw.MaxGiverLoad);
                    Assert.AreEqual(expGw.Double("avgQuestsPerGiver", -1.0), actGw.AvgQuestsPerGiver, 0.001);
                    Assert.AreEqual(expGw.Int("overloadedGiverCount", -1), actGw.OverloadedGiverCount);
                    Assert.AreEqual(expGw.Int("heavyQuestCount", -1), actGw.HeavyQuestCount);
                    Assert.AreEqual(expGw.Int("duplicateTitleCount", -1), actGw.DuplicateTitleCount);
                    Assert.AreEqual(expGw.Int("errorCount", -1), actGw.ErrorCount);
                    Assert.AreEqual(expGw.Int("warnCount", -1), actGw.WarnCount);
                    Assert.AreEqual(expGw.Int("workloadBalanceScore", -1), actGw.WorkloadBalanceScore);
                    Assert.AreEqual(expGw.Bool("balanced", false), actGw.Balanced);
                    Assert.AreEqual(expGw.Str("summary", ""), actGw.Summary);

                    var expFindings = expGw["findings"].AsArray();
                    Assert.AreEqual(expFindings.Count, actGw.Findings.Count);
                    for (int fi = 0; fi < expFindings.Count; fi++)
                    {
                        Assert.AreEqual(expFindings[fi].Str("code", ""), actGw.Findings[fi].Code);
                        Assert.AreEqual(expFindings[fi].Str("severity", ""), actGw.Findings[fi].Severity);
                        Assert.AreEqual(expFindings[fi].Str("targetId", ""), actGw.Findings[fi].TargetId);
                        Assert.AreEqual(expFindings[fi].Str("message", ""), actGw.Findings[fi].Message);
                    }
                }

                var gwBefore = TacSimQuestNpcGraphModel.AuditGiverWorkload(
                    TacSimContentStudioModel.ExtractQuestModels(gwSec["overloadedDoc"]),
                    gwCat,
                    gwCap);
                AssertGwReport(gwSec["expectedBefore"], gwBefore);

                var gwRebExp = gwSec["expectedRebalance1"];
                var gwMovesExp = gwRebExp["moves"].AsArray();
                for (int mi = 0; mi < gwMovesExp.Count; mi++)
                {
                }
            }

            // Multi-Station Catalog Atmosphere & Sensory Depth Benchmark (engine #133)
            {
                var csaSec = fx["catalogStationAtmosphereBenchmark"];
                void AssertCsaBenchmark(JsonNode expCsa, TacSimStationDetailAuditModel.StudioCatalogStationAtmosphereBenchmark actCsa)
                {
                    Assert.AreEqual(expCsa.Int("totalStations", -1), actCsa.TotalStations);
                    Assert.AreEqual(expCsa.Int("totalRooms", -1), actCsa.TotalRooms);
                    Assert.AreEqual(expCsa.Int("totalDetailKeywords", -1), actCsa.TotalDetailKeywords);
                    Assert.AreEqual(expCsa.Int("totalEmptyRooms", -1), actCsa.TotalEmptyRooms);
                    Assert.AreEqual(expCsa.Int("flagshipCount", -1), actCsa.FlagshipCount);
                    Assert.AreEqual(expCsa.Int("solidCount", -1), actCsa.SolidCount);
                    Assert.AreEqual(expCsa.Int("sparseCount", -1), actCsa.SparseCount);
                    Assert.AreEqual(expCsa.Int("hollowCount", -1), actCsa.HollowCount);
                    Assert.AreEqual(expCsa.Int("meanAtmosphereScore", -1), actCsa.MeanAtmosphereScore);
                    Assert.AreEqual(expCsa.Int("overallDetailCoveragePct", -1), actCsa.OverallDetailCoveragePct);
                    Assert.AreEqual(expCsa.Str("topStationPackId", ""), actCsa.TopStationPackId);
                    Assert.AreEqual(expCsa.Str("weakestStationPackId", ""), actCsa.WeakestStationPackId);
                    Assert.AreEqual(expCsa.Str("summary", ""), actCsa.Summary);
                    Assert.AreEqual(expCsa.Str("markdown", ""), actCsa.Markdown);

                    var expRows = expCsa["stations"].AsArray();
                    Assert.AreEqual(expRows.Count, actCsa.Stations.Count);
                    for (int si = 0; si < expRows.Count; si++)
                    {
                        var er = expRows[si];
                        var ar = actCsa.Stations[si];
                        Assert.AreEqual(er.Str("packId", ""), ar.PackId);
                        Assert.AreEqual(er.Str("stationName", ""), ar.StationName);
                        Assert.AreEqual(er.Str("category", ""), ar.Category);
                        Assert.AreEqual(er.Int("roomCount", -1), ar.RoomCount);
                        Assert.AreEqual(er.Int("roomsWithDetails", -1), ar.RoomsWithDetails);
                        Assert.AreEqual(er.Int("emptyRoomCount", -1), ar.EmptyRoomCount);
                        Assert.AreEqual(er.Int("richRoomCount", -1), ar.RichRoomCount);
                        Assert.AreEqual(er.Int("totalDetailKeywords", -1), ar.TotalDetailKeywords);
                        Assert.AreEqual(er.Double("avgDetailsPerRoom", -1), ar.AvgDetailsPerRoom, 1e-6);
                        Assert.AreEqual(er.Int("detailCoveragePct", -1), ar.DetailCoveragePct);
                        Assert.AreEqual(er.Int("npcCount", -1), ar.NpcCount);
                        Assert.AreEqual(er.Int("storefrontCount", -1), ar.StorefrontCount);
                        Assert.AreEqual(er.Bool("hasDockMarker", false), ar.HasDockMarker);
                        Assert.AreEqual(er.Int("atmosphereScore", -1), ar.AtmosphereScore);
                        Assert.AreEqual(er.Str("tier", ""), ar.Tier);
                        Assert.AreEqual(er.Str("priorityAction", ""), ar.PriorityAction);
                    }
                }

                var csaMixedCat = ContentStudioCatalog.Parse(csaSec["mixedCatalog"]);
                AssertCsaBenchmark(csaSec["expectedMixed"], TacSimStationDetailAuditModel.AuditCatalogAtmosphere(csaMixedCat));
                AssertCsaBenchmark(csaSec["expectedEmpty"], TacSimStationDetailAuditModel.AuditCatalogAtmosphere(ContentStudioCatalog.Empty()));
            }

            // Catalog-Wide NPC & Hub Staffing Coverage Matrix (engine #135)
            {
                var cccSec = fx["catalogCastCoverageMatrix"];
                void AssertCccReport(JsonNode expCcc, TacSimCastPackAuditModel.StudioCatalogCastCoverageReport actCcc)
                {
                    Assert.AreEqual(expCcc.Int("totalStations", -1), actCcc.TotalStations);
                    Assert.AreEqual(expCcc.Int("staffedStationCount", -1), actCcc.StaffedStationCount);
                    Assert.AreEqual(expCcc.Int("unstaffedStationCount", -1), actCcc.UnstaffedStationCount);
                    Assert.AreEqual(expCcc.Int("understaffedStationCount", -1), actCcc.UnderstaffedStationCount);
                    Assert.AreEqual(expCcc.Int("unstaffedPortHubCount", -1), actCcc.UnstaffedPortHubCount);
                    Assert.AreEqual(expCcc.Int("stationCoveragePct", -1), actCcc.StationCoveragePct);
                    Assert.AreEqual(expCcc.Int("totalNpcs", -1), actCcc.TotalNpcs);
                    Assert.AreEqual(expCcc.Int("stationRoleNpcs", -1), actCcc.StationRoleNpcs);
                    Assert.AreEqual(expCcc.Int("crewNpcs", -1), actCcc.CrewNpcs);
                    Assert.AreEqual(expCcc.Int("passengerNpcs", -1), actCcc.PassengerNpcs);
                    Assert.AreEqual(expCcc.Int("questGiverNpcs", -1), actCcc.QuestGiverNpcs);
                    Assert.AreEqual(expCcc.Int("codeBoundNpcs", -1), actCcc.CodeBoundNpcs);
                    Assert.AreEqual(expCcc.Int("errorCount", -1), actCcc.ErrorCount);
                    Assert.AreEqual(expCcc.Int("warningCount", -1), actCcc.WarningCount);
                    Assert.AreEqual(expCcc.Int("coverageScore", -1), actCcc.CoverageScore);
                    Assert.AreEqual(expCcc.Bool("readyForRelease", false), actCcc.ReadyForRelease);
                    Assert.AreEqual(expCcc.Str("summary", ""), actCcc.Summary);
                    Assert.AreEqual(expCcc.Str("markdown", ""), actCcc.Markdown);

                    var expHubs = expCcc["hubs"].AsArray();
                    Assert.AreEqual(expHubs.Count, actCcc.Hubs.Count);
                    for (int hi = 0; hi < expHubs.Count; hi++)
                    {
                        var eh = expHubs[hi];
                        var ah = actCcc.Hubs[hi];
                        Assert.AreEqual(eh.Str("packId", ""), ah.PackId);
                        Assert.AreEqual(eh.Str("stationName", ""), ah.StationName);
                        Assert.AreEqual(eh.Bool("hasPort", false), ah.HasPort);
                        Assert.AreEqual(eh.Int("roomCount", -1), ah.RoomCount);
                        Assert.AreEqual(eh.Int("storefrontCount", -1), ah.StorefrontCount);
                        Assert.AreEqual(eh.Int("npcCount", -1), ah.NpcCount);
                        Assert.AreEqual(eh.Int("stationRoleCount", -1), ah.StationRoleCount);
                        Assert.AreEqual(eh.Int("crewCount", -1), ah.CrewCount);
                        Assert.AreEqual(eh.Int("passengerCount", -1), ah.PassengerCount);
                        Assert.AreEqual(eh.Int("questGiverCount", -1), ah.QuestGiverCount);
                        Assert.AreEqual(eh.Int("codeBoundCount", -1), ah.CodeBoundCount);
                        Assert.AreEqual(eh.Double("staffingRatio", -1), ah.StaffingRatio, 1e-6);
                        Assert.AreEqual(eh.Str("status", ""), ah.Status);
                        Assert.AreEqual(eh.Str("recommendedAction", ""), ah.RecommendedAction);
                    }

                    var expFind = expCcc["findings"].AsArray();
                    Assert.AreEqual(expFind.Count, actCcc.Findings.Count);
                    for (int fi = 0; fi < expFind.Count; fi++)
                    {
                        var ef = expFind[fi];
                        var af = actCcc.Findings[fi];
                        Assert.AreEqual(ef.Str("severity", ""), af.Severity);
                        Assert.AreEqual(ef.Str("code", ""), af.Code);
                        Assert.AreEqual(ef.Str("targetId", ""), af.TargetId);
                        Assert.AreEqual(ef.Str("message", ""), af.Message);
                    }
                }

                AssertCccReport(cccSec["expectedGapped"], TacSimCastPackAuditModel.AuditCatalogCastCoverage(ContentStudioCatalog.Parse(cccSec["gappedCatalog"])));
                AssertCccReport(cccSec["expectedHealthy"], TacSimCastPackAuditModel.AuditCatalogCastCoverage(ContentStudioCatalog.Parse(cccSec["healthyCatalog"])));
            }

            // Goods Economy Price-Tier, Value-Density & Stowage Balance Benchmark (engine #138)
            {
                var gedSec = fx["goodsEconomyDensityBenchmark"];
                void AssertGedReport(JsonNode expGed, TacSimGoodsAuditModel.StudioGoodsEconomyDensityBenchmark actGed)
                {
                    Assert.AreEqual(expGed.Int("totalBenchmarkedGoods", -1), actGed.TotalBenchmarkedGoods);
                    Assert.AreEqual(expGed.Int("stapleCount", -1), actGed.StapleCount);
                    Assert.AreEqual(expGed.Int("industrialCount", -1), actGed.IndustrialCount);
                    Assert.AreEqual(expGed.Int("specialtyCount", -1), actGed.SpecialtyCount);
                    Assert.AreEqual(expGed.Int("luxuryHighCount", -1), actGed.LuxuryHighCount);
                    Assert.AreEqual(expGed.Int("tiersCoveredCount", -1), actGed.TiersCoveredCount);
                    Assert.AreEqual(expGed.Int("massLimitedCount", -1), actGed.MassLimitedCount);
                    Assert.AreEqual(expGed.Int("volumeLimitedCount", -1), actGed.VolumeLimitedCount);
                    Assert.AreEqual(expGed.Int("balancedAxisCount", -1), actGed.BalancedAxisCount);
                    Assert.AreEqual(expGed.Str("topCrPerTonneGoodId", ""), actGed.TopCrPerTonneGoodId);
                    Assert.AreEqual(expGed.Int("topCrPerTonne", -1), actGed.TopCrPerTonne);
                    Assert.AreEqual(expGed.Str("topCrPerM3GoodId", ""), actGed.TopCrPerM3GoodId);
                    Assert.AreEqual(expGed.Int("topCrPerM3", -1), actGed.TopCrPerM3);
                    Assert.AreEqual(expGed.Int("minCrPerTonne", -1), actGed.MinCrPerTonne);
                    Assert.AreEqual(expGed.Int("medianCrPerTonne", -1), actGed.MedianCrPerTonne);
                    Assert.AreEqual(expGed.Double("priceSpreadRatio", -1), actGed.PriceSpreadRatio, 1e-6);
                    Assert.AreEqual(expGed.Int("diversityScore", -1), actGed.DiversityScore);
                    Assert.AreEqual(expGed.Str("summary", ""), actGed.Summary);
                    Assert.AreEqual(expGed.Str("markdown", ""), actGed.Markdown);

                    var expStow = expGed["stowageRows"].AsArray();
                    Assert.AreEqual(expStow.Count, actGed.StowageRows.Count);
                    for (int si = 0; si < expStow.Count; si++)
                    {
                        var es = expStow[si];
                        var asr = actGed.StowageRows[si];
                        Assert.AreEqual(es.Str("stowage", ""), asr.Stowage);
                        Assert.AreEqual(es.Int("count", -1), asr.Count);
                        Assert.AreEqual(es.Int("medianCrPerTonne", -1), asr.MedianCrPerTonne);
                        Assert.AreEqual(es.Int("medianCrPerM3", -1), asr.MedianCrPerM3);
                        Assert.AreEqual(es.Double("meanDensityKgPerL", -1), asr.MeanDensityKgPerL, 1e-6);
                        Assert.AreEqual(es.Str("highestValueGoodId", ""), asr.HighestValueGoodId);
                        Assert.AreEqual(es.Str("lowestValueGoodId", ""), asr.LowestValueGoodId);
                    }

                    var expEntries = expGed["entries"].AsArray();
                    Assert.AreEqual(expEntries.Count, actGed.Entries.Count);
                    for (int ei = 0; ei < expEntries.Count; ei++)
                    {
                        var ee = expEntries[ei];
                        var ae = actGed.Entries[ei];
                        Assert.AreEqual(ee.Str("id", ""), ae.Id);
                        Assert.AreEqual(ee.Str("label", ""), ae.Label);
                        Assert.AreEqual(ee.Str("family", ""), ae.Family);
                        Assert.AreEqual(ee.Str("stowage", ""), ae.Stowage);
                        Assert.AreEqual(ee.Str("goodClass", ""), ae.GoodClass);
                        Assert.AreEqual(ee.Double("densityKgPerL", -1), ae.DensityKgPerL, 1e-6);
                        Assert.AreEqual(ee.Int("crPerTonne", -1), ae.CrPerTonne);
                        Assert.AreEqual(ee.Int("crPerM3", -1), ae.CrPerM3);
                        Assert.AreEqual(ee.Str("priceTier", ""), ae.PriceTier);
                        Assert.AreEqual(ee.Str("limitingAxis", ""), ae.LimitingAxis);
                    }
                }

                AssertGedReport(gedSec["expectedDiverse"], TacSimGoodsAuditModel.BenchmarkEconomyDensity(gedSec["diverseDoc"]));
                AssertGedReport(gedSec["expectedNarrow"], TacSimGoodsAuditModel.BenchmarkEconomyDensity(gedSec["narrowDoc"]));
            }

            // Multi-Pack Catalog Quest Suite & Port Coverage Auditor (engine #140)
            {
                var cqcSec = fx["catalogQuestCoverageMatrix"];
                List<TacSimQuestIntegrityModel.StudioQuestSuitePackInput> ParseCqcPacks(JsonNode packsNode)
                {
                    var list = new List<TacSimQuestIntegrityModel.StudioQuestSuitePackInput>();
                    var arr = packsNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        var input = new TacSimQuestIntegrityModel.StudioQuestSuitePackInput
                        {
                            PackId = pn.Str("packId", ""),
                        };
                        var qArr = pn["quests"].AsArray();
                        for (int qi = 0; qi < qArr.Count; qi++)
                        {
                            var qn = qArr[qi];
                            var qm = new StudioQuestModel
                            {
                                EntryId = qn.Str("entryId", ""),
                                Npc = qn.Str("npc", ""),
                                NpcPack = qn.Str("npcPack", ""),
                                TurnInDestination = qn.Str("turnInDestination", ""),
                                PrerequisiteKind = qn.Str("prerequisiteKind", "open"),
                                PrerequisiteQuest = qn.Str("prerequisiteQuest", ""),
                                ChoiceGroup = qn.Str("choiceGroup", ""),
                                ChoicePath = qn.Str("choicePath", ""),
                                Title = qn.Str("title", ""),
                                Destination = qn.Str("destination", ""),
                                Introduction = qn.Str("introduction", ""),
                                Completion = qn.Str("completion", ""),
                            };
                            var cpArr = qn["checkpoints"].AsArray();
                            for (int ci = 0; ci < cpArr.Count; ci++)
                            {
                                var cn = cpArr[ci];
                                var on = cn["objective"];
                                qm.Checkpoints.Add(new StudioQuestCheckpoint
                                {
                                    Id = cn.Str("id", ""),
                                    Title = cn.Str("title", ""),
                                    RoomPack = cn.Str("roomPack", ""),
                                    RoomEntry = cn.Str("roomEntry", ""),
                                    Detail = cn.Str("detail", ""),
                                    Instructions = cn.Str("instructions", ""),
                                    Objective = new StudioQuestObjective
                                    {
                                        Kind = on.Str("kind", "observation"),
                                        Origin = on.Str("origin", ""),
                                        Destination = on.Str("destination", ""),
                                        Market = on.Str("market", ""),
                                        Unit = on.Str("unit", ""),
                                        Commodity = on.Str("commodity", ""),
                                        Quantity = on.Int("quantity", 1),
                                        NpcPack = on.Str("npcPack", ""),
                                        Npc = on.Str("npc", ""),
                                        Mode = on.Str("mode", "scan"),
                                    },
                                });
                            }
                            input.Quests.Add(qm);
                        }
                        list.Add(input);
                    }
                    return list;
                }

                void AssertCqcReport(JsonNode expCqc, TacSimQuestIntegrityModel.StudioCatalogQuestCoverageReport actCqc, bool checkDetailed)
                {
                    Assert.AreEqual(expCqc.Int("packCount", -1), actCqc.PackCount);
                    Assert.AreEqual(expCqc.Int("totalQuests", -1), actCqc.TotalQuests);
                    Assert.AreEqual(expCqc.Int("totalPortCount", -1), actCqc.TotalPortCount);
                    Assert.AreEqual(expCqc.Int("coveredPortCount", -1), actCqc.CoveredPortCount);
                    Assert.AreEqual(expCqc.Int("portCoveragePct", -1), actCqc.PortCoveragePct);
                    Assert.AreEqual(expCqc.Int("coveredPillarCount", -1), actCqc.CoveredPillarCount);
                    var expMissing = expCqc["missingPillars"].AsArray();
                    Assert.AreEqual(expMissing.Count, actCqc.MissingPillars.Count);
                    for (int mi = 0; mi < expMissing.Count; mi++)
                        Assert.AreEqual(expMissing[mi].AsString(""), actCqc.MissingPillars[mi]);
                    Assert.AreEqual(expCqc.Int("crossPackEdgeCount", -1), actCqc.CrossPackEdgeCount);
                    Assert.AreEqual(expCqc.Int("maxChainDepth", -1), actCqc.MaxChainDepth);
                    Assert.AreEqual(expCqc.Int("overCapGiverCount", -1), actCqc.OverCapGiverCount);
                    Assert.AreEqual(expCqc.Int("errorCount", -1), actCqc.ErrorCount);
                    Assert.AreEqual(expCqc.Int("warningCount", -1), actCqc.WarningCount);
                    Assert.AreEqual(expCqc.Int("score", -1), actCqc.Score);
                    Assert.AreEqual(expCqc.Str("summary", ""), actCqc.Summary);
                    Assert.AreEqual(expCqc.Str("markdownReport", ""), actCqc.MarkdownReport);

                    if (checkDetailed)
                    {
                        var expCodes = expCqc["findingCodes"].AsArray();
                        Assert.AreEqual(expCodes.Count, actCqc.Findings.Count);
                        for (int fi = 0; fi < expCodes.Count; fi++)
                            Assert.AreEqual(expCodes[fi].AsString(""), actCqc.Findings[fi].Code);

                        var expPorts = expCqc["portOrder"].AsArray();
                        Assert.AreEqual(expPorts.Count, actCqc.PortRows.Count);
                        for (int pi = 0; pi < expPorts.Count; pi++)
                            Assert.AreEqual(expPorts[pi].AsString(""), $"{actCqc.PortRows[pi].PortId}:{actCqc.PortRows[pi].QuestCount}");

                        var expGivers = expCqc["giverOrder"].AsArray();
                        Assert.AreEqual(expGivers.Count, actCqc.GiverRows.Count);
                        for (int gi = 0; gi < expGivers.Count; gi++)
                            Assert.AreEqual(expGivers[gi].AsString(""), $"{actCqc.GiverRows[gi].NpcId}:{actCqc.GiverRows[gi].QuestCount}:{(actCqc.GiverRows[gi].OverCap ? "true" : "false")}");
                    }
                }

                var cqcHealthyRep = TacSimQuestIntegrityModel.AuditCatalogQuestCoverage(
                    ParseCqcPacks(cqcSec["healthyPacks"]),
                    ContentStudioCatalog.Parse(cqcSec["healthyCatalog"]));
                AssertCqcReport(cqcSec["expectedHealthy"], cqcHealthyRep, false);

                var cqcDegradedRep = TacSimQuestIntegrityModel.AuditCatalogQuestCoverage(
                    ParseCqcPacks(cqcSec["degradedPacks"]),
                    ContentStudioCatalog.Parse(cqcSec["degradedCatalog"]));
                AssertCqcReport(cqcSec["expectedDegraded"], cqcDegradedRep, true);
            }

            // Multi-Leg Ship Convoy Voyage & Fuel-Stop Mission Planner (engine #141)
            {
                var smlSec = fx["shipMultiLegMissionPlanner"];
                void AssertSmlReport(JsonNode expSml, TacSimShipLogisticsRailAuditModel.StudioMultiLegShipMissionReport actSml)
                {
                    Assert.AreEqual(expSml.Bool("hasMissionPlan", false), actSml.HasMissionPlan);
                    Assert.AreEqual(expSml.Str("routeId", ""), actSml.RouteId);
                    Assert.AreEqual(expSml.Str("routeLabel", ""), actSml.RouteLabel);
                    Assert.AreEqual(expSml.Int("cargoLoadPct", -1), actSml.CargoLoadPct);
                    Assert.AreEqual(expSml.Bool("allowPortRefuel", false), actSml.AllowPortRefuel);
                    Assert.AreEqual(expSml.Double("loadedCargoTonnes", -1), actSml.LoadedCargoTonnes, 1e-6);
                    Assert.AreEqual(expSml.Double("propellantTankTonnes", -1), actSml.PropellantTankTonnes, 1e-6);
                    Assert.AreEqual(expSml.Double("totalDistanceAu", -1), actSml.TotalDistanceAu, 1e-6);
                    Assert.AreEqual(expSml.Double("totalFlightDays", -1), actSml.TotalFlightDays, 1e-6);
                    Assert.AreEqual(expSml.Double("totalLayoverDays", -1), actSml.TotalLayoverDays, 1e-6);
                    Assert.AreEqual(expSml.Double("totalMissionDays", -1), actSml.TotalMissionDays, 1e-6);
                    Assert.AreEqual(expSml.Double("totalDeltaVKms", -1), actSml.TotalDeltaVKms, 1e-6);
                    Assert.AreEqual(expSml.Double("totalBurnTonnes", -1), actSml.TotalBurnTonnes, 1e-6);
                    Assert.AreEqual(expSml.Double("totalRefuelTonnes", -1), actSml.TotalRefuelTonnes, 1e-6);
                    Assert.AreEqual(expSml.Int("refuelStopCount", -1), actSml.RefuelStopCount);
                    Assert.AreEqual(expSml.Int("provisionsKg", -1), actSml.ProvisionsKg);
                    Assert.AreEqual(expSml.Int("provisionsRequiredKg", -1), actSml.ProvisionsRequiredKg);
                    Assert.AreEqual(expSml.Int("provisionsSurplusKg", -1), actSml.ProvisionsSurplusKg);
                    Assert.AreEqual(expSml.Int("clearedLandingCount", -1), actSml.ClearedLandingCount);
                    Assert.AreEqual(expSml.Int("blockedLandingCount", -1), actSml.BlockedLandingCount);
                    Assert.AreEqual(expSml.Int("impossibleLegCount", -1), actSml.ImpossibleLegCount);
                    Assert.AreEqual(expSml.Double("minTwr", -1), actSml.MinTwr, 1e-6);
                    Assert.AreEqual(expSml.Int("minFuelReservePct", -1), actSml.MinFuelReservePct);
                    Assert.AreEqual(expSml.Str("bottleneckLegId", ""), actSml.BottleneckLegId);
                    Assert.AreEqual(expSml.Int("errorCount", -1), actSml.ErrorCount);
                    Assert.AreEqual(expSml.Int("warningCount", -1), actSml.WarningCount);
                    Assert.AreEqual(expSml.Bool("feasible", false), actSml.Feasible);
                    Assert.AreEqual(expSml.Int("missionScore", -1), actSml.MissionScore);
                    Assert.AreEqual(expSml.Str("summary", ""), actSml.Summary);
                    Assert.AreEqual(expSml.Str("markdownItinerary", ""), actSml.MarkdownItinerary);

                    var expLegs = expSml["legs"].AsArray();
                    Assert.AreEqual(expLegs.Count, actSml.Legs.Count);
                    for (int li = 0; li < expLegs.Count; li++)
                    {
                        var el = expLegs[li];
                        var al = actSml.Legs[li];
                        Assert.AreEqual(el.Str("legId", ""), al.LegId);
                        Assert.AreEqual(el.Double("durationDays", -1), al.DurationDays, 1e-6);
                        Assert.AreEqual(el.Double("deltaVKms", -1), al.DeltaVKms, 1e-6);
                        Assert.AreEqual(el.Double("burnTonnes", -1), al.BurnTonnes, 1e-6);
                        Assert.AreEqual(el.Double("startFuelTonnes", -1), al.StartFuelTonnes, 1e-6);
                        Assert.AreEqual(el.Double("endFuelTonnes", -1), al.EndFuelTonnes, 1e-6);
                        Assert.AreEqual(el.Int("fuelReservePct", -1), al.FuelReservePct);
                        Assert.AreEqual(el.Double("refuelAddedTonnes", -1), al.RefuelAddedTonnes, 1e-6);
                        Assert.AreEqual(el.Double("shortfallTonnes", -1), al.ShortfallTonnes, 1e-6);
                        Assert.AreEqual(el.Bool("canLand", false), al.CanLand);
                        Assert.AreEqual(el.Double("twr", -1), al.Twr, 1e-6);
                        Assert.AreEqual(el.Bool("feasible", false), al.Feasible);
                    }

                    var expFinds = expSml["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actSml.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actSml.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actSml.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("legId", ""), actSml.Findings[fi].LegId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actSml.Findings[fi].Message);
                    }
                }

                AssertSmlReport(smlSec["expectedInnerBelt"], TacSimShipLogisticsRailAuditModel.PlanMultiLegMission(smlSec["drayDoc"], "inner_belt_milk_run", 100, true));
                AssertSmlReport(smlSec["expectedMarsExpress"], TacSimShipLogisticsRailAuditModel.PlanMultiLegMission(smlSec["drayDoc"], "mars_corridor_express", 100, true));
                AssertSmlReport(smlSec["expectedOuterBlocked"], TacSimShipLogisticsRailAuditModel.PlanMultiLegMission(smlSec["shortTankDoc"], "outer_frontier_loop", 100, true));
            }
        }
    }
}
