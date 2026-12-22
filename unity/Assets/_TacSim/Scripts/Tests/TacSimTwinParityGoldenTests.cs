// T-11 (Content Studio): Shared Cross-Client Twin Parity Golden Suite (Unity half).
// Reads `crates/tacsim/tests/fixtures/studio_twin_parity.json` — the EXACT same
// fixture file consumed by Web's `twin-parity-golden.test.ts` — and asserts
// bit-for-bit identical numeric, rounding, and diagnostic parity across clients.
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
                    return TacSimStationTestGround.MendLift(JsonNode.Parse(File.ReadAllText(candidate)));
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
        public void HitCurveAndBeamDamage_MatchSharedGoldenFixture()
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

            var dmgCases = fx["beamDamage"].AsArray();
            for (int i = 0; i < dmgCases.Count; i++)
            {
                var c = dmgCases[i];
                TacSimCombatDuelModel.ResolveEngineHitDamage(
                    c.Int("armor", 0),
                    c.Int("damage", 0),
                    c.Bool("isBeam", false),
                    out int spent,
                    out int overflow);
                Assert.AreEqual(c.Int("armorSpent", 0), spent);
                Assert.AreEqual(c.Int("internalOverflow", 0), overflow);
            }
        }

        [Test]
        public void DuelSensorLaserAndCorridorEconomy_MatchSharedGoldenFixture()
        {
            var fx = LoadFixture();

            // Combat duel sim
            var duelCfg = fx["duelSim"];
            var attacker = new UnitShipModel { UnitId = "attacker", Label = "Twin Attacker" };
            attacker.Sections.Add(new UnitSectionInfo { Id = "hull", Internals = 200 });
            attacker.Sections[0].Facets.Add(new UnitFacetArmor { Id = "front", Armor = 300 });
            var wIds = duelCfg["attackerWeaponIds"].AsArray();
            for (int i = 0; i < wIds.Count; i++)
            {
                attacker.Components.Add(new UnitComponentInfo
                {
                    Id = $"w_{i}",
                    RoleKind = "weapon",
                    RefId = wIds[i].AsString(string.Empty),
                });
            }
            var tgtCfg = duelCfg["target"];
            var target = new UnitShipModel
            {
                UnitId = tgtCfg.Str("unitId", string.Empty),
                Label = tgtCfg.Str("label", string.Empty),
            };
            target.Sections.Add(new UnitSectionInfo { Id = "hull", Internals = tgtCfg.Int("internals", 0) });
            target.Sections[0].Facets.Add(new UnitFacetArmor { Id = "front", Armor = tgtCfg.Int("frontArmor", 0) });
            target.Sections[0].Facets.Add(new UnitFacetArmor { Id = "left", Armor = tgtCfg.Int("leftArmor", 0) });
            target.Sections[0].Facets.Add(new UnitFacetArmor { Id = "right", Armor = tgtCfg.Int("rightArmor", 0) });
            target.Silhouettes.Add(new UnitSilhouetteBand
            {
                Band = "left",
                WidthCm = tgtCfg.Int("leftWidthCm", 0),
                HeightCm = tgtCfg.Int("leftHeightCm", 0),
            });

            var duelRes = TacSimCombatDuelModel.SimulateUnitDuel(
                attacker,
                "line_tank",
                duelCfg.Double("rangeM", 1000.0),
                duelCfg.Str("facet", "side"),
                null,
                target);
            var duelExp = duelCfg["expected"];
            Assert.AreEqual(duelExp.Int("targetArmor", 0), duelRes.TargetArmor);
            Assert.AreEqual(duelExp.Int("targetInternals", 0), duelRes.TargetInternals);
            Assert.AreEqual(duelExp.Int("weaponCount", 0), duelRes.Weapons.Count);
            Assert.AreEqual(duelExp.Int("cannonHitProbPct", 0), duelRes.Weapons[0].HitProbPct);
            Assert.AreEqual(duelExp.Int("laserHitProbPct", 0), duelRes.Weapons[1].HitProbPct);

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

            // Corridor economy
            var laneDoc = fx["corridorEconomy"]["laneDoc"];
            var corrExp = fx["corridorEconomy"]["expected"];
            var net = TacSimCorridorNetworkAuditModel.Audit(laneDoc);
            Assert.AreEqual(corrExp.Int("asymmetricPairCount", 0), net.AsymmetricPairs.Count);

            var metals = new StudioGoodEntry { Id = "metals", Label = "Metals", Stowage = "stow.bulk", ReferenceMajor = 100.0 };
            metals.Measures["si.mass_kg"] = 1000.0;
            metals.Measures["si.volume_l"] = 1000.0;
            var corrGoods = new List<StudioGoodEntry> { metals };

            var arb = TacSimCorridorArbitrageModel.ComputeCorridorArbitrage(laneDoc, corrGoods);
            Assert.AreEqual(corrExp.Int("arbitrageCount", 0), arb.Count);
            Assert.AreEqual(corrExp.Long("fullHoldProfitCr", 0L), arb[0].FullHoldProfitCr);
            Assert.GreaterOrEqual(arb[0].RouteDays, corrExp.Double("routeDaysMin", 0.0));
            Assert.LessOrEqual(arb[0].RouteDays, corrExp.Double("routeDaysMax", 100.0));

            var voy = TacSimCorridorVoyageModel.Simulate(laneDoc, corrGoods, "dray");
            Assert.AreEqual(corrExp.Int("bestLegUnitsLoaded", 0), voy.BestLeg.UnitsLoaded);
        }

        [Test]
        public void NpcMindRelayIndustryWorkshopCabHardwareAndLook_MatchSharedGoldenFixture()
        {
            var fx = LoadFixture();

            // NPC dialogue
            var npcCfg = fx["npcDialogue"];
            var npc = new StudioNpcModel
            {
                EntryId = npcCfg.Str("entryId", string.Empty),
                Name = npcCfg.Str("name", string.Empty),
                Tier = npcCfg.Str("tier", "minor"),
                Role = npcCfg.Str("role", string.Empty),
                RoomPack = npcCfg.Str("roomPack", string.Empty),
                Room = npcCfg.Str("room", string.Empty),
                Persona = npcCfg.Str("persona", string.Empty),
                Background = npcCfg.Str("background", string.Empty),
                SpeechStyle = npcCfg.Str("speechStyle", string.Empty),
            };
            ContentStudioCatalog.ReadStringList(npcCfg["goals"], npc.Goals);
            ContentStudioCatalog.ReadStringList(npcCfg["knows"], npc.Knows);
            ContentStudioCatalog.ReadStringList(npcCfg["doesNotKnow"], npc.DoesNotKnow);
            ContentStudioCatalog.ReadStringList(npcCfg["tags"], npc.Tags);
            ContentStudioCatalog.ReadStringList(npcCfg["interfaces"], npc.Interfaces);
            ContentStudioCatalog.ReadStringList(npcCfg["commandRefs"], npc.CommandRefs);
            var rawLore = npcCfg["lore"].AsArray();
            for (int i = 0; i < rawLore.Count; i++)
            {
                npc.Lore.Add(new StudioLoreFact
                {
                    Subject = rawLore[i].Str("subject", string.Empty),
                    Fact = rawLore[i].Str("fact", string.Empty),
                    Tier = rawLore[i].Str("tier", "public"),
                });
            }
            var pools = new List<StudioLorePoolModel>();
            var rawPools = npcCfg["pools"].AsArray();
            for (int i = 0; i < rawPools.Count; i++)
            {
                var p = new StudioLorePoolModel { EntryId = $"pool_{i}", Tag = rawPools[i].Str("tag", string.Empty) };
                var ents = rawPools[i]["entries"].AsArray();
                for (int e = 0; e < ents.Count; e++)
                {
                    p.Entries.Add(new StudioLoreFact
                    {
                        Subject = ents[e].Str("subject", string.Empty),
                        Fact = ents[e].Str("fact", string.Empty),
                        Tier = ents[e].Str("tier", "public"),
                    });
                }
                pools.Add(p);
            }
            var preview = TacSimNpcDialogueSimModel.AssemblePromptPreview(npc, pools);
            var npcExp = npcCfg["expected"];
            Assert.AreEqual(npcExp.Int("attachedLoreCount", 0), preview.AttachedLoreCount);
            Assert.AreEqual(npcExp.Bool("overBudget", true), preview.OverBudget);
            Assert.AreEqual(npcExp.Int("missingCommandCount", 0), preview.MissingCommands.Count);
            StringAssert.Contains(npcExp.Str("mustContain", string.Empty), preview.AssembledPrompt);
            var forbidden = npcExp["mustNotContain"].AsArray();
            for (int i = 0; i < forbidden.Count; i++)
                StringAssert.DoesNotContain(forbidden[i].AsString(string.Empty), preview.AssembledPrompt);

            // Mind script
            var mindCfg = fx["mindScript"];
            var mindRes = TacSimMindScriptModel.Analyze(mindCfg.Str("source", string.Empty));
            Assert.AreEqual(mindCfg["expected"].Bool("hasThinkFn", false), mindRes.HasThinkFn);
            var expApis = new List<string>();
            ContentStudioCatalog.ReadStringList(mindCfg["expected"]["apiCalls"], expApis);
            CollectionAssert.AreEqual(expApis, mindRes.ApiCalls);
            var expUnk = new List<string>();
            ContentStudioCatalog.ReadStringList(mindCfg["expected"]["unknownCalls"], expUnk);
            var actualUnk = new List<string>(mindRes.UnknownCalls);
            actualUnk.Sort(StringComparer.Ordinal);
            CollectionAssert.AreEqual(expUnk, actualUnk);

            // Relay service SLA
            var relayRep = TacSimRelayConductModel.AuditRelayServiceSla(fx["relayServiceSla"]["doc"]);
            Assert.AreEqual(fx["relayServiceSla"]["expected"].Int("errorCount", 0), relayRep.ErrorCount);

            // Industry & supply chain
            var indCfg = fx["industryAndSupplyChain"];
            var indGoods = ParseGoods(indCfg["goods"]);
            var indAudit = TacSimIndustryAuditModel.Audit(indCfg["pack"], indGoods);
            var indExp = indCfg["expected"];
            Assert.AreEqual(indExp.Int("recipeCount", 0), indAudit.RecipeCount);
            Assert.AreEqual(indExp.Int("underwaterCount", 0), indAudit.UnderwaterCount);
            Assert.AreEqual(indExp.Int("errorCount", 0), indAudit.ErrorCount);
            var actualIndErrs = new List<string>();
            for (int i = 0; i < indAudit.Findings.Count; i++)
                if (indAudit.Findings[i].Severity == "error") actualIndErrs.Add(indAudit.Findings[i].Code);
            actualIndErrs.Sort(StringComparer.Ordinal);
            var expIndErrs = new List<string>();
            ContentStudioCatalog.ReadStringList(indExp["errorCodes"], expIndErrs);
            CollectionAssert.AreEqual(expIndErrs, actualIndErrs);

            var dag = TacSimSupplyChainModel.Build(indCfg["pack"], indGoods);
            Assert.AreEqual(indExp.Int("dagUnderwaterCount", 0), dag.UnderwaterRecipeIds.Count);
            Assert.AreEqual(indExp.Int("dagCommodityCount", 0), dag.Commodities.Count);
            Assert.AreEqual(indExp.Str("dagBestMarginRecipeId", string.Empty), dag.BestMarginRecipeId);

            // Workshop tariff div_ceil
            var tarCfg = fx["workshopTariff"];
            var tarRep = TacSimWorkshopCabAuditModel.AuditWorkshopTariff(tarCfg["doc"]);
            var tarExp = tarCfg["expected"];
            Assert.AreEqual(tarExp.Bool("exceedsBayCeiling", false), tarRep.ExceedsBayCeiling);
            Assert.AreEqual(tarExp.Double("refitMaxCr", 0.0), tarRep.RefitMaxCr, 0.001);
            Assert.AreEqual(tarExp.Int("errorCount", 0), tarRep.ErrorCount);
            Assert.AreEqual(tarExp.Long("lineTankBaseBillCr", 0L), tarRep.Estimates.Find(e => e.ArchetypeId == "line_tank").BaseBillCr);
            Assert.AreEqual(tarExp.Long("bipedWalkerBaseBillCr", 0L), tarRep.Estimates.Find(e => e.ArchetypeId == "biped_walker").BaseBillCr);
            Assert.AreEqual(tarExp.Long("drayFreighterBaseBillCr", 0L), tarRep.Estimates.Find(e => e.ArchetypeId == "dray_freighter").BaseBillCr);

            // Cab templates
            var cabCfg = fx["cabTemplates"];
            var cabRep = TacSimWorkshopCabAuditModel.AuditCabTemplates(cabCfg["doc"]);
            var cabExp = cabCfg["expected"];
            Assert.AreEqual(cabExp.Int("templateCount", 0), cabRep.TemplateCount);
            Assert.AreEqual(cabExp.Int("coveredUnitCount", 0), cabRep.CoveredUnitCount);
            Assert.AreEqual(cabExp.Int("errorCount", 0), cabRep.ErrorCount);
            var expDups = new List<string>();
            ContentStudioCatalog.ReadStringList(cabExp["duplicateUnits"], expDups);
            CollectionAssert.AreEqual(expDups, cabRep.DuplicateUnits);
            var actualCabErrs = new List<string>();
            for (int i = 0; i < cabRep.Findings.Count; i++)
                if (cabRep.Findings[i].Severity == "error") actualCabErrs.Add(cabRep.Findings[i].Code);
            actualCabErrs.Sort(StringComparer.Ordinal);
            var expCabErrs = new List<string>();
            ContentStudioCatalog.ReadStringList(cabExp["errorCodes"], expCabErrs);
            CollectionAssert.AreEqual(expCabErrs, actualCabErrs);

            // Governed hardware
            var hwCfg = fx["governedHardware"];
            var hwGoods = ParseGoods(hwCfg["goods"]);
            var hwRep = TacSimHardwareRelayModel.AnalyzeGovernedHardware(hwCfg["catalogueDef"], hwGoods);
            var hwExp = hwCfg["expected"];
            Assert.AreEqual(hwExp.Int("warningCount", 0), hwRep.Warnings.Count);
            Assert.AreEqual(hwExp.Double("tier0IntegrationFeeCr", 0.0), hwRep.Tiers[0].IntegrationFeeCr, 0.001);
            Assert.AreEqual(hwExp.Double("tier0MaterialCostCr", 0.0), hwRep.Tiers[0].MaterialCostCr, 0.001);
            Assert.AreEqual(hwExp.Double("tier0GrossMarginCr", 0.0), hwRep.Tiers[0].GrossMarginCr, 0.001);
            Assert.AreEqual(hwExp.Double("tier2MonthlyCapValueCr", 0.0), hwRep.Tiers[2].MonthlyCapValueCr, 0.001);

            // Look sRGB contrast
            var lookCfg = fx["lookContrast"];
            var lookRep = TacSimLookSilhouetteAuditModel.Audit(lookCfg["doc"]);
            Assert.AreEqual(lookCfg["expected"].Int("errorCount", 0), lookRep.ErrorCount);
            Assert.AreEqual(lookCfg["expected"].Double("luminanceSpan", 0.0), lookRep.LuminanceSpan, 0.001);
        }

        [Test]
        public void UnitWeaponCompareStationWalkRouteAndDiffFilter_MatchSharedGoldenFixture()
        {
            var fx = LoadFixture();

            // Unit compare
            var uc = fx["unitCompare"];
            var uExp = uc["expected"];
            var uRep = TacSimUnitCompareModel.Compare(
                TacSimUnitCompareModel.BuildBenchmarkUnit(uc.Str("leftPresetId", "heavy_mk1")),
                TacSimUnitCompareModel.BuildBenchmarkUnit(uc.Str("rightPresetId", "scout_mk1")),
                uc.Double("rangeM", 1000.0),
                uc.Str("facet", "front"));
            Assert.AreEqual(uExp.Str("verdict", ""), uRep.Verdict);
            Assert.AreEqual(uExp.Double("totalArmorDelta", 0.0), uRep.Metrics.Find(m => m.Key == "total_armor").Delta.Value, 0.01);
            Assert.AreEqual(uExp.Double("frontArmorDelta", 0.0), uRep.Metrics.Find(m => m.Key == "front_armor").Delta.Value, 0.01);
            Assert.AreEqual(uExp.Double("topSpeedDelta", 0.0), uRep.Metrics.Find(m => m.Key == "top_speed_kmh").Delta.Value, 0.01);
            Assert.AreEqual(uExp.Str("ttkWinner", ""), uRep.Metrics.Find(m => m.Key == "ttk_s").Winner);

            // Weapon compare
            var wc = fx["weaponCompare"];
            var wExp = wc["expected"];
            var wRep = TacSimWeaponCompareModel.CompareWeaponDefs(
                wc["leftDef"],
                wc.Str("leftLabel", "Railgun Mk2"),
                wc.Str("compareTargetId", "tacsim.weapon.cannon_105"),
                null,
                wc.Double("targetWidthM", 3.5));
            Assert.AreEqual(wExp.Int("leftMaxRangeM", 0), wRep.LeftMaxRangeM);
            Assert.AreEqual(wExp.Int("rightMaxRangeM", 0), wRep.RightMaxRangeM);
            Assert.AreEqual(wExp.Double("leftRpm", 0.0), wRep.LeftRpm, 0.01);
            Assert.AreEqual(wExp.Double("rightRpm", 0.0), wRep.RightRpm, 0.01);
            Assert.AreEqual(wExp.Double("leftHeatPerMin", 0.0), wRep.LeftHeatPerMin, 0.01);
            Assert.AreEqual(wExp.Double("rightHeatPerMin", 0.0), wRep.RightHeatPerMin, 0.01);
            Assert.AreEqual(wExp.Int("sampleCount", 0), wRep.Samples.Count);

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

            // Quest templates & auto-wire parity across live catalog stations/cast/goods
            var qCat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.stickney_yards", Version = 4 };
            var r1 = new StudioRoomEntry { Id = "room.s01_dock", Name = "Dock" };
            r1.Details.Add("dock manifest");
            st.Rooms.Add(r1);
            st.Rooms.Add(new StudioRoomEntry { Id = "room.s02_exchange", Name = "Exchange" });
            qCat.Stations.Add(st);
            var giverNpc = new StudioNpcCatalogEntry
            {
                PackId = "tacsim.cast.stickney_yards",
                EntryId = "npc.stickney_chief",
                Name = "Chief",
                RoomPack = "neighborhood.stickney_yards",
                Room = "room.s01_dock",
                Role = "station",
                QuestCount = 1,
            };
            giverNpc.Interfaces.Add("quest");
            qCat.Npcs.Add(giverNpc);
            qCat.Goods.Add(new StudioGoodEntry { Id = "water", Label = "Water", GoodClass = "trade" });

            var qBase = JsonNode.Parse(@"{""manifest"":{""id"":""tacsim.quests.twin_pack"",""version"":1,""requires"":[]},""entries"":{}}");
            var tplArr = fx["questTemplatesAndAutoWire"]["templates"].AsArray();
            for (int i = 0; i < tplArr.Count; i++)
            {
                var t = tplArr[i];
                string tid = t.Str("id", "");
                TacSimContentStudioModel.CreateQuestFromTemplate(qBase, tid, "tacsim.quests.twin_pack", qCat, out StudioQuestModel qm);
                var pacing = TacSimNpcDialogueSimModel.AnalyzeQuestPacing(qm);
                var integrity = TacSimQuestIntegrityModel.AuditPack(new List<StudioQuestModel> { qm }, qCat, "tacsim.quests.twin_pack");
                Assert.AreEqual(t.Int("checkpoints", 0), qm.Checkpoints.Count, $"tpl={tid}");
                Assert.AreEqual(t.Double("estimatedMinutes", 0.0), pacing.EstimatedMinutes, 0.01, $"tpl={tid}");
                Assert.AreEqual(t.Int("pacingScore", 0), pacing.PacingScore, $"tpl={tid}");
                Assert.AreEqual(0, integrity.ErrorCount, $"tpl={tid} errors");
                Assert.AreEqual(0, integrity.WarningCount, $"tpl={tid} warnings");
                Assert.AreEqual("room.s01_dock", qm.Checkpoints[0].RoomEntry, $"tpl={tid}");
            }

            // Corridor voyage sensitivity & quick trade leg upsert parity
            var cvs = fx["corridorVoyageSensitivity"];
            var cvsExp = cvs["expected"];
            var sensGoods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "metals", Label = "Metals", Stowage = "stow.bulk" },
                new StudioGoodEntry { Id = "water", Label = "Water", Stowage = "stow.bulk" },
            };
            var sensRep = TacSimCorridorVoyageModel.Simulate(
                cvs["doc"],
                sensGoods,
                "dray",
                cvs.Int("holdFillPct", 100),
                cvs.Double("fuelCostMultiplier", 1.0));
            Assert.IsNotNull(sensRep.BestLeg);
            Assert.AreEqual(cvsExp.Int("unitsLoaded", 0), sensRep.BestLeg.UnitsLoaded);
            Assert.AreEqual(cvsExp.Int("operatingCostCr", 0), sensRep.BestLeg.OperatingCostCr);
            Assert.AreEqual(cvsExp.Int("netProfitCr", 0), sensRep.BestLeg.NetProfitCr);
            Assert.AreEqual(cvsExp.Int("capitalRequiredCr", 0), sensRep.BestLeg.CapitalRequiredCr);
            Assert.AreEqual(cvsExp.Double("roiPct", 0.0), sensRep.BestLeg.RoiPct, 0.01);
            Assert.AreEqual(cvsExp.Int("breakEvenFillPct", 0), sensRep.BestLeg.BreakEvenFillPct.Value);

            var upsertedDoc = TacSimCorridorVoyageModel.UpsertCorridorTradeLeg(
                cvs["doc"], "ceres_port", "stickney_port", "water", 30.0, 90.0, out bool legApplied, 120, 75);
            Assert.IsTrue(legApplied);
            var afterRep = TacSimCorridorVoyageModel.Simulate(
                upsertedDoc,
                sensGoods,
                "dray",
                cvs.Int("holdFillPct", 100),
                cvs.Double("fuelCostMultiplier", 1.0));
            Assert.AreEqual(cvsExp.Int("afterUpsertLegCount", 0), afterRep.Legs.Count);
            Assert.AreEqual(cvsExp.Int("afterUpsertProfitableCount", 0), afterRep.ProfitableLegCount);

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

            // Station wing templates (all 8 wings including single port.dock guard & vertical_core multi-deck shaft)
            var baseStation = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.twin_station"", ""kind"": ""neighborhood"", ""version"": 1, ""requires"": [] },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 0, ""name"": ""Main Deck"", ""height_m"": 4.5, ""z_offset_m"": 0 }] } },
                    ""room.dock"": { ""kind"": ""room"", ""def"": { ""name"": ""Main Dock"", ""short_desc"": ""Dock"", ""desc"": ""Dock"", ""kind"": ""indoor"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[100, 100], [130, 120]] }, ""details"": {} } }
                }
            }"));
            var wingsArr = fx["stationWingStamps"]["wings"].AsArray();
            for (int i = 0; i < wingsArr.Count; i++)
            {
                var w = wingsArr[i];
                string kind = w.Str("kind", "");
                var stamped = TacSimStationAutoLayoutModel.StampWingTemplate(baseStation, 0, kind, "room.dock");
                Assert.AreEqual(w.Int("rooms", 0), stamped.CreatedRoomIds.Count, $"wing={kind}");
                Assert.AreEqual(w.Int("exits", 0), stamped.CreatedExitCount, $"wing={kind}");
                Assert.AreEqual(w.Bool("hasManifold", false), !string.IsNullOrEmpty(stamped.CreatedManifoldId), $"wing={kind}");
                var wBp = TacSimStationLayoutModel.ParseBlueprint(TacSimStationTestGround.MendLift(stamped.Doc));
                var issues = TacSimStationLayoutModel.Validate(wBp);
                int errCnt = 0;
                for (int j = 0; j < issues.Count; j++) if (issues[j].IsError) errCnt++;
                Assert.AreEqual(0, errCnt, $"wing={kind} errors");
                int dockCnt = 0;
                for (int j = 0; j < wBp.Rooms.Count; j++) if (wBp.Rooms[j].Markers.Contains("port.dock")) dockCnt++;
                Assert.AreEqual(1, dockCnt, $"wing={kind} single port.dock");
                if (kind == "vertical_core")
                {
                    var vStack = TacSimStationWalkabilityModel.ExtractMultiDeckStack(wBp);
                    Assert.AreEqual(2, vStack.Layers.Count);
                    Assert.AreEqual(1, vStack.Shafts.Count);
                }
            }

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

            // PR Readiness Gate, Unchanged File Detection, & Smart Metadata Parity (engine #25)
            var prSec = fx["prReadiness"];
            var prFiles = new List<StagedContentFile>
            {
                new StagedContentFile
                {
                    Id = "tacsim.pack.line_tank",
                    RepoPath = "units/line_tank.json",
                    BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 4, ""requires"": [] }, ""entries"": { ""tacsim.unit.line_tank"": { ""def"": { ""note"": ""Old"" } } } }",
                    CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 4, ""requires"": [] }, ""entries"": { ""tacsim.unit.line_tank"": { ""def"": { ""note"": ""New prose"" } } } }"),
                    IsChecked = true,
                    Digest = "abcdef123456",
                },
                new StagedContentFile
                {
                    Id = "tacsim.pack.noop",
                    RepoPath = "units/noop.json",
                    BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.pack.noop"", ""version"": 1, ""requires"": [] }, ""entries"": {} }",
                    CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.noop"", ""version"": 1, ""requires"": [] }, ""entries"": {} }"),
                    IsChecked = true,
                    Digest = "111111111111",
                },
                new StagedContentFile
                {
                    Id = "tacsim.cast.ceres_freeport",
                    RepoPath = "cast/ceres_freeport.json",
                    BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 1, ""requires"": [] }, ""entries"": { ""npc.qureshi"": { ""def"": { ""room"": ""room.c05"" } } } }",
                    CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 2, ""requires"": [] }, ""entries"": { ""npc.qureshi"": { ""def"": { ""room"": ""room.c09"" } } } }"),
                    IsChecked = true,
                    Digest = "222222222222",
                    LatchedVersion = 1,
                    PreserveHistorical = true,
                },
            };
            var cbList = new List<string>();
            foreach (var cbItem in prSec["codeBoundIds"].AsArray()) cbList.Add(cbItem.AsString(""));
            var noPf = TacSimPrReadinessModel.Evaluate(prFiles, null, cbList, null);
            var expNoPf = prSec["expectedNoPreflight"];
            Assert.AreEqual(expNoPf.Str("verdict", ""), noPf.Verdict);
            Assert.AreEqual(expNoPf.Str("highestRisk", ""), noPf.HighestRisk);
            Assert.AreEqual(expNoPf.Int("score", -1), noPf.Score);
            Assert.AreEqual(expNoPf.Int("blockCount", -1), noPf.BlockCount);
            Assert.AreEqual(expNoPf.Int("warnCount", -1), noPf.WarnCount);
            Assert.AreEqual(expNoPf.Int("payloadFileCount", -1), noPf.PayloadFileCount);
            Assert.AreEqual(expNoPf.Int("historicalSnapshotCount", -1), noPf.HistoricalSnapshotCount);
            Assert.AreEqual(1, noPf.UnchangedFileIds.Count);
            Assert.AreEqual(expNoPf["unchangedFileIds"][0].AsString(""), noPf.UnchangedFileIds[0]);
            var meta = TacSimPrReadinessModel.SuggestPrMetadata(prFiles);
            Assert.AreEqual(expNoPf.Str("suggestedTitle", ""), meta.Title);
            Assert.AreEqual(expNoPf.Str("suggestedBranchSlug", ""), meta.BranchSlug);

            var cleanPf = new ContentPrPreflightResponse
            {
                Ok = true,
                BaseBranch = "main",
                BaseSha = "abc1234",
                HasConflicts = false,
                HasErrors = false,
            };
            var withPf = TacSimPrReadinessModel.Evaluate(prFiles, null, cbList, cleanPf);
            var expCleanPf = prSec["expectedCleanPreflight"];
            Assert.AreEqual(expCleanPf.Str("verdict", ""), withPf.Verdict);
            Assert.AreEqual(expCleanPf.Int("score", -1), withPf.Score);
            Assert.AreEqual(expCleanPf.Int("blockCount", -1), withPf.BlockCount);
            Assert.AreEqual(expCleanPf.Int("warnCount", -1), withPf.WarnCount);

            var prunedProse = TacSimPrReadinessModel.Evaluate(new List<StagedContentFile> { prFiles[0] }, null, null, cleanPf);
            var expPruned = prSec["expectedPrunedCleanProse"];
            Assert.AreEqual(expPruned.Str("verdict", ""), prunedProse.Verdict);
            Assert.AreEqual(expPruned.Str("highestRisk", ""), prunedProse.HighestRisk);
            Assert.AreEqual(expPruned.Int("score", -1), prunedProse.Score);
            Assert.AreEqual(expPruned.Int("blockCount", -1), prunedProse.BlockCount);
            Assert.AreEqual(expPruned.Int("warnCount", -1), prunedProse.WarnCount);

            // Batch Rebalance Macros: Passenger Fares & Port Org Capital Parity (engine #26)
            var bSec = fx["batchRebalance"];
            var batchWs = new ContentWorkspaceChangeSet();
            batchWs.StageEdit(
                "tacsim.passengers.ceres",
                "passengers/ceres.json",
                null,
                JsonNode.Parse(@"{""entries"":{""passenger.nadia"":{""kind"":""passenger"",""def"":{""npc"":""npc.nadia"",""origin"":""ceres"",""destination"":""stickney"",""opening_fare_minor"":30000,""max_fare_minor"":50000,""funding_minor"":50000}},""passenger.edge"":{""kind"":""passenger"",""def"":{""npc"":""npc.edge"",""origin"":""vesta"",""destination"":""ceres"",""opening_fare_minor"":50,""max_fare_minor"":50,""funding_minor"":45}}}}"));
            batchWs.StageEdit(
                "tacsim.lane.ceres_phobos",
                "lane/ceres_phobos.json",
                null,
                JsonNode.Parse(@"{""entries"":{""ceres_port"":{""kind"":""port"",""def"":{""venue"":""ceres"",""location"":""ceres_freeport"",""orgs"":[{""id"":""coop"",""name"":""Belt Carriers"",""capital_major"":3100000,""faction"":""freeport""},{""id"":""tycho_mutual"",""name"":""Tycho Mutual"",""capital_major"":50000,""faction"":""concord""}]}}}}"));

            var nadiaPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(batchWs.GetAllFiles(), new StudioBatchMacroSpec
            {
                Kind = StudioBatchMacroKind.ScalePassengerFares,
                DeltaPct = bSec.Double("passengerDeltaPct", 0),
                FilterText = bSec.Str("passengerFilter", ""),
            });
            var expNadia = bSec["expectedNadia"];
            Assert.AreEqual(expNadia.Int("fieldsChanged", -1), nadiaPrev.TotalFieldsChanged);
            var nadiaDef = nadiaPrev.AffectedFiles[0].NextDoc["entries"]["passenger.nadia"]["def"];
            Assert.AreEqual(expNadia.Long("opening", -1), nadiaDef.Long("opening_fare_minor", -1));
            Assert.AreEqual(expNadia.Long("max", -1), nadiaDef.Long("max_fare_minor", -1));
            Assert.AreEqual(expNadia.Long("funding", -1), nadiaDef.Long("funding_minor", -1));

            var edgePrev = TacSimBatchRebalanceModel.PreviewBatchMacro(batchWs.GetAllFiles(), new StudioBatchMacroSpec
            {
                Kind = StudioBatchMacroKind.ScalePassengerFares,
                DeltaPct = bSec.Double("edgeDeltaPct", 0),
                FilterText = bSec.Str("edgeFilter", ""),
            });
            var expEdge = bSec["expectedEdge"];
            Assert.AreEqual(expEdge.Int("fieldsChanged", -1), edgePrev.TotalFieldsChanged);
            var edgeDef = edgePrev.AffectedFiles[0].NextDoc["entries"]["passenger.edge"]["def"];
            Assert.AreEqual(expEdge.Long("opening", -1), edgeDef.Long("opening_fare_minor", -1));
            Assert.AreEqual(expEdge.Long("max", -1), edgeDef.Long("max_fare_minor", -1));
            Assert.AreEqual(expEdge.Long("funding", -1), edgeDef.Long("funding_minor", -1));

            var orgPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(batchWs.GetAllFiles(), new StudioBatchMacroSpec
            {
                Kind = StudioBatchMacroKind.ScalePortOrgCapital,
                DeltaPct = bSec.Double("orgDeltaPct", 0),
                FilterText = bSec.Str("orgFilter", ""),
            });
            var expOrg = bSec["expectedOrg"];
            Assert.AreEqual(expOrg.Int("fieldsChanged", -1), orgPrev.TotalFieldsChanged);
            var orgsArr = orgPrev.AffectedFiles[0].NextDoc["entries"]["ceres_port"]["def"]["orgs"].AsArray();
            Assert.AreEqual(expOrg.Long("coopCapital", -1), orgsArr[0].Long("capital_major", -1));
            Assert.AreEqual(expOrg.Long("tychoCapital", -1), orgsArr[1].Long("capital_major", -1));

            // Encounter Raider Wave Presets, Threat Budget, & 6v6 Proving Formations (engine #27)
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

            var provingDoc = JsonNode.Parse(@"{ ""format"": 1, ""ground"": ""tacsim.arena.proving_ground"", ""chassis"": { ""I"": ""tacsim.unit.line_tank"", ""II"": ""tacsim.unit.line_tank"", ""III"": ""tacsim.unit.heavy_mk1"" }, ""scenarios"": [] }");
            var formsArr = encSec["provingFormations"].AsArray();
            for (int i = 0; i < formsArr.Count; i++)
            {
                var f = formsArr[i];
                string fid = f.Str("id", "");
                provingDoc = TacSimEncounterStudioModel.AddProvingScenarioFromPreset(provingDoc, fid, out int sIdx, out _);
                var sRep = TacSimEncounterStudioModel.AnalyzeProvingScenarios(provingDoc);
                var sc = sRep.Scenarios[sIdx];
                var audit = TacSimEncounterStudioModel.AuditProvingScenarios(provingDoc, null);
                Assert.AreEqual(f.Str("mode", ""), sc.Mode, $"form={fid} mode");
                Assert.AreEqual(f.Int("redCount", -1), sc.RedCount, $"form={fid} red");
                Assert.AreEqual(f.Int("blueCount", -1), sc.BlueCount, $"form={fid} blue");
                Assert.AreEqual(0, sc.SymmetryDelta, $"form={fid} sym");
                Assert.AreEqual(f.Int("engagementDistanceM", -1), sc.EngagementDistanceM, $"form={fid} dist");
                Assert.AreEqual(100, audit.EncounterScore, $"form={fid} audit");
            }

            // Outer Bodies Archetype Presets & Transfer Reachability Matrix (engine #28)
            var outSec = fx["outerBodiesPresetsAndMatrix"];
            var outerDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": {} }");
            var outPresets = outSec["presets"].AsArray();
            for (int i = 0; i < outPresets.Count; i++)
                outerDoc = TacSimOuterBodiesModel.StampOuterBodyPreset(outerDoc, outPresets[i].AsString(""), out _);

            var outAudit = TacSimOuterBodiesModel.AuditOuterBodies(outerDoc);
            var expOut = outSec["expected"];
            Assert.AreEqual(expOut.Int("bodyCount", -1), outAudit.BodyCount);
            Assert.AreEqual(0, outAudit.ErrorCount);
            Assert.AreEqual(0, outAudit.WarningCount);
            Assert.AreEqual(expOut.Int("healthScore", -1), outAudit.HealthScore);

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

            // Mind Combat Doctrine Templates & Envelope Posture Presets (engine #30)
            var mSec = fx["mindTemplatesAndEnvelopePostures"];
            var mTemplates = mSec["templates"].AsArray();
            for (int i = 0; i < mTemplates.Count; i++)
            {
                var tm = mTemplates[i];
                string kind = tm.Str("kind", "");
                var a = TacSimMindScriptModel.Analyze(TacSimMindScriptModel.BuildStarterTemplate(kind));
                Assert.IsTrue(a.HasThinkFn, $"mind={kind}");
                Assert.AreEqual(0, a.Warnings.Count, $"mind={kind} warnings");
                Assert.AreEqual(0, a.UnknownCalls.Count, $"mind={kind} unknown");
                Assert.AreEqual(0, a.ForbiddenSymbols.Count, $"mind={kind} forbidden");
                Assert.AreEqual(tm.Int("ops", -1), a.EstimatedOps, $"mind={kind} ops");
                Assert.AreEqual(tm.Str("recommendedClass", ""), a.RecommendedClass, $"mind={kind} cls");
                Assert.AreEqual(tm.Int("apis", -1), a.ApiCalls.Count, $"mind={kind} apis");
                Assert.AreEqual(tm.Int("memKeys", -1), a.MemoryKeys.Count, $"mind={kind} mem");
                Assert.AreEqual(tm.Int("cardParams", -1), a.CardParams.Count, $"mind={kind} card");
            }

            var envDoc = JsonNode.Parse(@"{
                ""declared_class"": ""II"",
                ""mind_abi"": ""tacsim.mind.v2"",
                ""schema"": {
                    ""sections"": [{
                        ""id"": ""combat"", ""label"": ""Combat"", ""station"": ""weapons"",
                        ""fields"": [
                            { ""id"": ""stand_off_m"", ""label"": ""Stand-Off"", ""widget"": { ""kind"": ""slider"", ""min"": 200, ""max"": 1000, ""step"": 100, ""default"": 600, ""unit"": ""m"" } },
                            { ""id"": ""doctrine_mode"", ""label"": ""Mode"", ""widget"": { ""kind"": ""choice"", ""choices"": [""hold"", ""screen"", ""assault""], ""default"": ""screen"" } },
                            { ""id"": ""emcon_auto"", ""label"": ""EMCON"", ""widget"": { ""kind"": ""toggle"", ""default"": true } }
                        ]
                    }]
                },
                ""presets"": {}
            }");
            string[] postureList = { "aggressive", "balanced", "defensive" };
            for (int i = 0; i < postureList.Length; i++)
                envDoc = TacSimMindEnvelopeModel.GeneratePosturePreset(envDoc, postureList[i], out _);
            var envRep = TacSimMindEnvelopeModel.AnalyzeEnvelope(envDoc);
            Assert.AreEqual(100, envRep.Score);
            Assert.AreEqual(0, envRep.Findings.Count);
            var expPostures = mSec["postures"];
            for (int i = 0; i < postureList.Length; i++)
            {
                string pn = postureList[i];
                var ep = expPostures[pn];
                var got = envRep.Presets[pn];
                Assert.AreEqual(ep.Int("stand_off_m", -1), got["stand_off_m"].AsInt(-1), $"posture={pn} stand_off_m");
                Assert.AreEqual(ep.Str("doctrine_mode", ""), got["doctrine_mode"].AsString(""), $"posture={pn} mode");
                Assert.AreEqual(ep.Bool("emcon_auto", false), got["emcon_auto"].AsBool(), $"posture={pn} emcon");
            }

            // Storefront Vendor Archetype Presets & 30-Day Solvency Stress-Test (engine #31)
            var sfSec = fx["storefrontPresetsAndSolvency"];
            var sfPort = JsonNode.Parse(@"{ ""venue"": ""Pallas Outpost"", ""area"": ""neighborhood.pallas_outpost"", ""orgs"": [], ""vendors"": [] }");
            var sfPresetsArr = sfSec["presets"].AsArray();
            for (int i = 0; i < sfPresetsArr.Count; i++)
                sfPort = TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(sfPort, sfPresetsArr[i].AsString(""), "pallas_port", out _);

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

            TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(sfPort, "water_chandlery", "pallas_port", out string dupOrgId);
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

            distressedPort = TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(distressedPort, "water_chandlery", "thin_hub", out _);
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

            var balDoc = TacSimIndustryAuditModel.AutoBalanceAllRecipeWorkUnits(bnPack, indGoods, out var balRep, 120.0);
            Assert.AreEqual(expBn.Int("adjustedCount", -1), balRep.AdjustedCount);
            Assert.AreEqual(expBn.Double("nextMedianCrPerHour", -1), balRep.NextMedianCrPerHour, 0.1);
            var bnAfter = TacSimIndustryAuditModel.AnalyzeSupplyChainBottlenecks(balDoc);
            Assert.AreEqual(expBn.Int("afterBottleneckCount", -1), bnAfter.BottleneckCount);
            Assert.AreEqual(expBn.Int("afterChainScore", -1), bnAfter.BalancedChainScore);
            Assert.AreEqual(expBn.Int("afterMetalsCoveragePct", -1), bnAfter.Intermediates[0].CoveragePct);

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
            var ewPresetsArr = ewSec["presets"].AsArray();
            for (int i = 0; i < ewPresetsArr.Count; i++)
            {
                string pid = ewPresetsArr[i].AsString("");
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
            Assert.AreEqual(expBefore.Str("grade", ""), beforeFail.Grade);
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
            Assert.AreEqual(expAfter.Str("grade", ""), afterFail.Grade);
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
                Assert.AreEqual(sp.Int("windowCapacityUnits", -1), thr.WindowCapacityUnits);
                Assert.AreEqual(sp.Double("utilizationPct", -1), thr.UtilizationPct, 0.01);
                Assert.AreEqual(sp.Int("backlogUnits", -1), thr.BacklogUnits);
                Assert.AreEqual(sp.Bool("congested", false), thr.Congested);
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
            var cpArr = ghSec["conductPresets"].AsArray();
            for (int i = 0; i < cpArr.Count; i++)
            {
                var cp = cpArr[i];
                string cpid = cp.Str("id", "");
                var applied = TacSimRelayConductModel.ApplyProvingConductPreset(conductSeed, cpid);
                var rep = TacSimRelayConductModel.AnalyzeProvingConduct(applied);
                var aud = TacSimRelayConductModel.AuditProvingConduct(applied, conductCatalog);
                Assert.AreEqual(0, rep.Warnings.Count, $"conduct={cpid} rep warnings");
                Assert.AreEqual(0, aud.Findings.Count, $"conduct={cpid} audit findings");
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

            var manifestSeed = JsonNode.Parse(@"{ ""name"": ""picket.doctrine"", ""mind_abi"": ""v1"" }");
            var manPresetArr = pmSec["manifestClassPresets"].AsArray();
            for (int i = 0; i < manPresetArr.Count; i++)
            {
                var mp = manPresetArr[i];
                string mpid = mp.Str("id", "");
                var applied = TacSimMindEnvelopeModel.ApplyDoctrineManifestClassPreset(manifestSeed, mpid);
                var rep = TacSimMindEnvelopeModel.AnalyzeDoctrineManifest(applied);
                Assert.AreEqual(0, rep.Warnings.Count, $"manifest={mpid} warnings");
                Assert.AreEqual(mp.Str("declaredClass", ""), rep.DeclaredClass);
                Assert.AreEqual(mp.Long("opsCeiling", -1), rep.OpsCeiling);
                Assert.AreEqual(mp.Int("functionCount", -1), rep.FunctionCount);
                Assert.AreEqual(mp.Int("memoryKeyCount", -1), rep.MemoryKeyCount);
                Assert.AreEqual(mp.Int("profileCount", -1), rep.ProfileCount);
            }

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
            Assert.AreEqual(expHeavy.Double("row1500MarginS", -999), swHeavy.Rows[3].SurvivabilityMarginS.Value, 0.01);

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
                Assert.AreEqual(expB.Str("safetyGrade", ""), evBefore.SafetyGrade);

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
                Assert.AreEqual(expA.Str("safetyGrade", ""), evAfter.SafetyGrade);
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
                Assert.IsTrue(TacSimPrReadinessModel.ComposeVerificationMarkdown(impBefore).Contains("cargo test -p tacsim --test unit_catalog"));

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

            // Corridor Multi-Hop Round-Trip & Triangular Trade Loop Optimizer + Backhaul Seeder (engine #48)
            {
                var clSec = fx["corridorMultiHopTradeLoops"];
                StudioGoodEntry MakeBulk(string id, string label)
                {
                    var g = new StudioGoodEntry { Id = id, Label = label, Stowage = "stow.bulk" };
                    g.Measures["si.mass_kg"] = 1000.0;
                    g.Measures["si.volume_l"] = 1000.0;
                    return g;
                }
                var loopGoods = new List<StudioGoodEntry>
                {
                    MakeBulk("metals", "Metals"),
                    MakeBulk("electronics", "Electronics"),
                    MakeBulk("fuel_cells", "Fuel Cells"),
                    MakeBulk("machinery", "Machinery"),
                    MakeBulk("polymers", "Polymers"),
                    MakeBulk("industrial_parts", "Industrial Parts"),
                };
                var loopDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.loop_test"", ""version"": 1 },
                    ""entries"": {
                        ""ceres_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Ceres Freeport"", ""location"": ""ceres"",
                                ""vendors"": [{
                                    ""asks"": [{ ""good"": ""metals"", ""price_major"": 200 }, { ""good"": ""fuel_cells"", ""price_major"": 100 }, { ""good"": ""polymers"", ""price_major"": 120 }],
                                    ""stock"": [{ ""good"": ""metals"", ""qty"": 200 }, { ""good"": ""fuel_cells"", ""qty"": 200 }, { ""good"": ""polymers"", ""qty"": 200 }],
                                    ""bids"": [{ ""good"": ""electronics"", ""price_major"": 400, ""intake"": 200 }]
                                }]
                            }
                        },
                        ""mars_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Mars Orbital"", ""location"": ""mars"",
                                ""vendors"": [{
                                    ""asks"": [{ ""good"": ""electronics"", ""price_major"": 300 }],
                                    ""stock"": [{ ""good"": ""electronics"", ""qty"": 200 }],
                                    ""bids"": [{ ""good"": ""metals"", ""price_major"": 280, ""intake"": 200 }, { ""good"": ""machinery"", ""price_major"": 310, ""intake"": 200 }]
                                }]
                            }
                        },
                        ""stickney_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Stickney Yards"", ""location"": ""stickney"",
                                ""vendors"": [{
                                    ""asks"": [{ ""good"": ""machinery"", ""price_major"": 220 }],
                                    ""stock"": [{ ""good"": ""machinery"", ""qty"": 200 }],
                                    ""bids"": [{ ""good"": ""fuel_cells"", ""price_major"": 170, ""intake"": 200 }]
                                }]
                            }
                        },
                        ""vesta_port"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Vesta Depot"", ""location"": ""vesta"",
                                ""vendors"": [{
                                    ""asks"": [], ""stock"": [],
                                    ""bids"": [{ ""good"": ""polymers"", ""price_major"": 200, ""intake"": 200 }]
                                }]
                            }
                        },
                        ""route.cm"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres"", ""to"": ""mars"", ""duration_days"": 4, ""hazard"": 2 } },
                        ""route.mc"": { ""kind"": ""route"", ""def"": { ""from"": ""mars"", ""to"": ""ceres"", ""duration_days"": 4, ""hazard"": 2 } },
                        ""route.cs"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres"", ""to"": ""stickney"", ""duration_days"": 4, ""hazard"": 2 } },
                        ""route.sc"": { ""kind"": ""route"", ""def"": { ""from"": ""stickney"", ""to"": ""ceres"", ""duration_days"": 4, ""hazard"": 2 } },
                        ""route.sm"": { ""kind"": ""route"", ""def"": { ""from"": ""stickney"", ""to"": ""mars"", ""duration_days"": 4, ""hazard"": 2 } },
                        ""route.ms"": { ""kind"": ""route"", ""def"": { ""from"": ""mars"", ""to"": ""stickney"", ""duration_days"": 4, ""hazard"": 2 } },
                        ""route.cv"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres"", ""to"": ""vesta"", ""duration_days"": 4, ""hazard"": 2 } },
                        ""route.vc"": { ""kind"": ""route"", ""def"": { ""from"": ""vesta"", ""to"": ""ceres"", ""duration_days"": 4, ""hazard"": 2 } }
                    }
                }");
                var vBefore = TacSimCorridorVoyageModel.Simulate(loopDoc, loopGoods, "dray");
                var lBefore = TacSimCorridorVoyageModel.PlanTradeLoops(vBefore);
                var expB = clSec["beforeSeed"];
                Assert.AreEqual(expB.Int("roundTripCount", -1), lBefore.RoundTripCount);
                Assert.AreEqual(expB.Int("triangularLoopCount", -1), lBefore.TriangularLoopCount);
                Assert.AreEqual(expB.Int("deadheadCount", -1), lBefore.DeadheadRoutes.Count);
                Assert.AreEqual(expB.Int("twoWayBalanceScore", -1), lBefore.TwoWayBalanceScore);
                Assert.IsNotNull(lBefore.BestLoop);
                Assert.AreEqual(expB.Str("bestLoopKind", ""), lBefore.BestLoop.Kind);
                var expPorts = expB["bestLoopPorts"].AsArray();
                Assert.AreEqual(expPorts.Count, lBefore.BestLoop.PortIds.Count);
                for (int i = 0; i < expPorts.Count; i++)
                    Assert.AreEqual(expPorts[i].AsString(""), lBefore.BestLoop.PortIds[i]);
                Assert.AreEqual(expB.Double("bestLoopTotalDays", -1), lBefore.BestLoop.TotalDays, 0.01);
                Assert.AreEqual(expB.Int("bestLoopTotalNetCr", -1), lBefore.BestLoop.TotalNetProfitCr);
                Assert.AreEqual(expB.Int("bestLoopNetPerDayCr", -1), lBefore.BestLoop.LoopNetPerDayCr);
                Assert.AreEqual(expB.Int("bestLoopRiskAdjPerDayCr", -1), lBefore.BestLoop.RiskAdjustedPerDayCr);
                Assert.AreEqual(expB.Int("bestLoopPeakCapitalCr", -1), lBefore.BestLoop.PeakCapitalRequiredCr);
                var tri = lBefore.Loops.Find(l => l.Kind == "triangular");
                Assert.IsNotNull(tri);
                Assert.AreEqual(expB.Double("triangularTotalDays", -1), tri.TotalDays, 0.01);
                Assert.AreEqual(expB.Int("triangularTotalNetCr", -1), tri.TotalNetProfitCr);
                Assert.AreEqual(expB.Int("triangularNetPerDayCr", -1), tri.LoopNetPerDayCr);
                Assert.AreEqual(expB.Int("triangularRiskAdjPerDayCr", -1), tri.RiskAdjustedPerDayCr);
                Assert.AreEqual(expB.Str("deadheadBuyPort", ""), lBefore.DeadheadRoutes[0].Leg.BuyPortId);
                Assert.AreEqual(expB.Str("deadheadSellPort", ""), lBefore.DeadheadRoutes[0].Leg.SellPortId);
                Assert.AreEqual(expB.Int("deadheadRoundTripNetCr", -1), lBefore.DeadheadRoutes[0].DeadheadRoundTripNetCr);
                Assert.AreEqual(expB.Int("deadheadNetPerDayCr", -1), lBefore.DeadheadRoutes[0].DeadheadNetPerDayCr);

                var seededDoc = TacSimCorridorVoyageModel.SeedBackhaulReturnLeg(
                    loopDoc, lBefore.DeadheadRoutes[0], out bool seededOk, "industrial_parts", 180.0, 35.0);
                Assert.IsTrue(seededOk);
                var lAfter = TacSimCorridorVoyageModel.PlanTradeLoops(
                    TacSimCorridorVoyageModel.Simulate(seededDoc, loopGoods, "dray"));
                var expA = clSec["afterSeed"];
                Assert.AreEqual(expA.Int("roundTripCount", -1), lAfter.RoundTripCount);
                Assert.AreEqual(expA.Int("triangularLoopCount", -1), lAfter.TriangularLoopCount);
                Assert.AreEqual(expA.Int("deadheadCount", -1), lAfter.DeadheadRoutes.Count);
                Assert.AreEqual(expA.Int("twoWayBalanceScore", -1), lAfter.TwoWayBalanceScore);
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
                Assert.AreEqual(expB.Str("fairnessGrade", ""), afBefore.FairnessGrade);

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
                Assert.AreEqual(expA.Str("fairnessGrade", ""), afAfter.FairnessGrade);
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
                Assert.AreEqual(expFB.Str("armourGrade", ""), armB.BalanceGrade);
                Assert.AreEqual(expFB.Str("haulerGrade", ""), haulB.BalanceGrade);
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
                Assert.AreEqual(expFA.Str("armourGrade", ""), armA.BalanceGrade);
                Assert.AreEqual(expFA.Int("fleetBalanceScore", -1), ftAudAfter.FleetBalanceScore);
            }

            // Station Theme Prose 1-Click Auto-Sanitizer & Cliche Replacer (engine #55)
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

                var psSanDoc = TacSimStationProseLinterModel.AutoSanitizeStationProse(dirtyPsDoc, out var psRes);
                Assert.AreEqual(psSec.Int("roomsTouched", -1), psRes.RoomsTouched);
                Assert.AreEqual(psSec.Int("termsReplaced", -1), psRes.TermsReplaced);
                Assert.AreEqual(psSec.Int("stubsFilled", -1), psRes.StubsFilled);
                Assert.AreEqual(psSec.Int("shortExpanded", -1), psRes.ShortExpanded);
                Assert.AreEqual(psSec.Int("truncatedCount", -1), psRes.TruncatedCount);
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

                var sbFixedDoc = TacSimSupplyChainModel.RebalanceUnderwaterRecipes(sbDoc, sbGoods, out var sbFixedIds, 25.0);
                var expSA = sbSec["afterFix"];
                Assert.AreEqual(1, sbFixedIds.Count);
                Assert.AreEqual(expSA["fixedRecipeIds"].AsArray()[0].AsString(""), sbFixedIds[0]);
                var sbAfter = TacSimSupplyChainModel.Build(sbFixedDoc, sbGoods);
                Assert.AreEqual(expSA.Int("underwaterCount", -1), sbAfter.UnderwaterRecipeIds.Count);
                Assert.AreEqual(expSA.Long("alloyOutUnitsAfter", -1), sbFixedDoc["entries"]["rec.alloy"]["def"]["outputs"].AsArray()[0].Long("units", -1));
                var bomA = TacSimSupplyChainModel.ExpandBom(sbAfter, "fittings", 1.0);
                Assert.AreEqual(expSA.Double("rawOreUnits", -1), bomA.RawFeedstock[0].Units, 1e-6);
                Assert.AreEqual(expSA.Double("totalRawCostCr", -1), bomA.TotalRawCostCr, 1e-6);
                Assert.AreEqual(expSA.Double("endToEndMarginCr", -1), bomA.EndToEndMarginCr, 1e-6);
                Assert.AreEqual(expSA.Double("endToEndMarginPct", -1), bomA.EndToEndMarginPct, 1e-6);
                Assert.AreEqual(expSA.Double("totalChainWorkUnits", -1), bomA.TotalChainWorkUnits, 1e-6);
                Assert.AreEqual(expSA.Double("endToEndCrPerHour", -1), bomA.EndToEndCrPerHour, 1e-6);
            }

            // Frontier Raider Campaign Escalation Curve & Director Pacing Tuner (engine #58)
            {
                var rcSec = fx["raiderCampaignEscalationAndTuner"];
                var rcDoc = JsonNode.Parse(@"{
                    ""schema"": 5,
                    ""raiders"": [
                        {
                            ""id"": ""raider_heavy"", ""label"": ""Bastion Spearhead"", ""leader"": ""Vex Korin"", ""organization"": ""Red Bastion Reavers"",
                            ""resolve_permille"": 800, ""site"": ""ahuna_port"",
                            ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""name"": ""Bastion Barge"", ""cell"": [32, 0], ""heading_mdeg"": 90000, ""ramp"": [35, 0] },
                            ""units"": [
                                { ""unit"": ""tacsim.unit.heavy_mk1"", ""name"": ""Bastion One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.heavy_mk1"", ""name"": ""Bastion Two"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Escort One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Escort Two"", ""heading_mdeg"": 90000 }
                            ],
                            ""director"": { ""presence_flights"": 2, ""ore_kg"": 1000, ""cooldown_ic_s"": 1800, ""threat"": 2 }
                        },
                        {
                            ""id"": ""raider_scout"", ""label"": ""Outrider Probe"", ""leader"": ""Dario Kest"", ""organization"": ""Belt Outriders"",
                            ""resolve_permille"": 400, ""site"": ""ahuna_port"",
                            ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""name"": ""Outrider Skiff"", ""cell"": [24, 0], ""heading_mdeg"": 90000, ""ramp"": [27, 0] },
                            ""units"": [
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Scout One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Scout Two"", ""heading_mdeg"": 90000 }
                            ],
                            ""director"": { ""presence_flights"": 1, ""ore_kg"": 500, ""cooldown_ic_s"": 28800, ""threat"": 2 }
                        },
                        {
                            ""id"": ""raider_mid"", ""label"": ""Picket Lance"", ""leader"": ""Sora Lind"", ""organization"": ""Iron Picket Guild"",
                            ""resolve_permille"": 500, ""site"": ""ahuna_port"",
                            ""carrier"": { ""unit"": ""tacsim.unit.dray"", ""name"": ""Picket Barge"", ""cell"": [28, 4], ""heading_mdeg"": 90000, ""ramp"": [31, 4] },
                            ""units"": [
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Picket One"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Picket Two"", ""heading_mdeg"": 90000 },
                                { ""unit"": ""tacsim.unit.heavy_mk1"", ""name"": ""Picket Hammer"", ""heading_mdeg"": 90000 }
                            ],
                            ""director"": { ""presence_flights"": 2, ""ore_kg"": 1000, ""cooldown_ic_s"": 36000, ""threat"": 3 }
                        }
                    ]
                }");
                var expB = rcSec["beforeTune"];
                var rcBefore = TacSimEncounterStudioModel.AnalyzeRaiderCampaignCurve(rcDoc, null);
                Assert.AreEqual(expB.Int("waveCount", -1), rcBefore.WaveCount);
                Assert.AreEqual(expB.Int("minBudgetScore", -1), rcBefore.MinBudgetScore);
                Assert.AreEqual(expB.Int("maxBudgetScore", -1), rcBefore.MaxBudgetScore);
                Assert.AreEqual(expB.Double("maxStepRatio", -1), rcBefore.MaxStepRatio, 1e-6);
                Assert.AreEqual(expB.Int("invertedGateCount", -1), rcBefore.InvertedGateCount);
                Assert.AreEqual(expB.Int("spikeCount", -1), rcBefore.SpikeCount);
                Assert.AreEqual(expB.Int("cooldownWarningCount", -1), rcBefore.CooldownWarningCount);
                Assert.AreEqual(expB.Int("duplicateGateCount", -1), rcBefore.DuplicateGateCount);
                Assert.AreEqual(expB.Int("campaignCurveScore", -1), rcBefore.CampaignCurveScore);
                Assert.AreEqual(expB.Str("curveGrade", ""), rcBefore.CurveGrade);
                var expOrderB = expB["orderedWaveIds"].AsArray();
                Assert.AreEqual(expOrderB.Count, rcBefore.OrderedWaves.Count);
                for (int i = 0; i < expOrderB.Count; i++)
                    Assert.AreEqual(expOrderB[i].AsString(""), rcBefore.OrderedWaves[i].Id);
                var expCodes = expB["findingCodes"].AsArray();
                Assert.AreEqual(expCodes.Count, rcBefore.Findings.Count);
                for (int i = 0; i < expCodes.Count; i++)
                    Assert.AreEqual(expCodes[i].AsString(""), rcBefore.Findings[i].Code);

                var expA = rcSec["afterTune"];
                var rcTunedDoc = TacSimEncounterStudioModel.AutoTuneRaiderEscalation(rcDoc, null, out int tunedCount);
                Assert.AreEqual(expA.Int("tunedPartyCount", -1), tunedCount);
                TacSimEncounterStudioModel.AutoTuneRaiderEscalation(rcTunedDoc, null, out int secondCount);
                Assert.AreEqual(expA.Int("secondTuneCount", -1), secondCount);
                var rcAfter = TacSimEncounterStudioModel.AnalyzeRaiderCampaignCurve(rcTunedDoc, null);
                Assert.AreEqual(expA.Double("maxStepRatio", -1), rcAfter.MaxStepRatio, 1e-6);
                Assert.AreEqual(expA.Int("invertedGateCount", -1), rcAfter.InvertedGateCount);
                Assert.AreEqual(expA.Int("spikeCount", -1), rcAfter.SpikeCount);
                Assert.AreEqual(expA.Int("cooldownWarningCount", -1), rcAfter.CooldownWarningCount);
                Assert.AreEqual(expA.Int("duplicateGateCount", -1), rcAfter.DuplicateGateCount);
                Assert.AreEqual(expA.Int("campaignCurveScore", -1), rcAfter.CampaignCurveScore);
                Assert.AreEqual(expA.Str("curveGrade", ""), rcAfter.CurveGrade);
                var expOrderA = expA["orderedWaveIds"].AsArray();
                for (int i = 0; i < expOrderA.Count; i++)
                    Assert.AreEqual(expOrderA[i].AsString(""), rcAfter.OrderedWaves[i].Id);

                void AssertGate(string id, JsonNode expGate)
                {
                    var arr = expGate.AsArray();
                    var w = rcAfter.OrderedWaves.Find(x => x.Id == id);
                    Assert.IsNotNull(w);
                    Assert.AreEqual(arr[0].AsInt(), w.PresenceFlights);
                    Assert.AreEqual(arr[1].AsLong(), w.OreKg);
                    Assert.AreEqual(arr[2].AsInt(), w.CooldownIcS);
                    Assert.AreEqual(arr[3].AsInt(), w.DirectorThreat);
                }
                AssertGate("raider_scout", expA["scoutGate"]);
                AssertGate("raider_mid", expA["midGate"]);
                AssertGate("raider_heavy", expA["heavyGate"]);
                Assert.AreEqual(0, TacSimEncounterStudioModel.AuditRaiders(rcTunedDoc, null).Findings.Count);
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
                Assert.AreEqual(expB.Str("readinessGrade", ""), ccBefore.ReadinessGrade);

                var expA = ccSec["afterSeed"];
                var ccSeededDoc = TacSimCharterContractAuditModel.SeedMissingCharterCoverage(
                    ccDoc, out var seededCrew, out var seededReturns);
                var expSC = expA["seededCrewDuties"].AsArray();
                Assert.AreEqual(expSC.Count, seededCrew.Count);
                for (int i = 0; i < expSC.Count; i++) Assert.AreEqual(expSC[i].AsString(""), seededCrew[i]);
                var expSR = expA["seededReturnRoutes"].AsArray();
                Assert.AreEqual(expSR.Count, seededReturns.Count);
                for (int i = 0; i < expSR.Count; i++) Assert.AreEqual(expSR[i].AsString(""), seededReturns[i]);
                Assert.AreEqual(expA.Int("totalSeeded", -1), seededCrew.Count + seededReturns.Count);

                TacSimCharterContractAuditModel.SeedMissingCharterCoverage(
                    ccSeededDoc, out var secondCrew, out var secondReturns);
                Assert.AreEqual(expA.Int("secondSeedTotal", -1), secondCrew.Count + secondReturns.Count);

                var ccAfter = TacSimCharterContractAuditModel.AnalyzeCoverageAndYield(ccSeededDoc);
                Assert.AreEqual(expA.Int("crewCount", -1), ccAfter.CrewCount);
                Assert.AreEqual(expA.Int("passengerCount", -1), ccAfter.PassengerCount);
                Assert.AreEqual(expA.Int("coveredDutyCount", -1), ccAfter.CoveredDutyCount);
                Assert.AreEqual(expA.Int("dutyCoveragePct", -1), ccAfter.DutyCoveragePct);
                Assert.AreEqual(expA.Int("distinctDirectedRouteCount", -1), ccAfter.DistinctDirectedRouteCount);
                Assert.AreEqual(expA.Int("returnCoveragePct", -1), ccAfter.ReturnCoveragePct);
                Assert.AreEqual(expA.Long("totalOpeningFarePoolCr", -1), ccAfter.TotalOpeningFarePoolCr);
                Assert.AreEqual(expA.Long("totalMaxFarePoolCr", -1), ccAfter.TotalMaxFarePoolCr);
                Assert.AreEqual(expA.Long("totalFundingPoolCr", -1), ccAfter.TotalFundingPoolCr);
                Assert.AreEqual(expA.Long("avgOpeningFareCr", -1), ccAfter.AvgOpeningFareCr);
                Assert.AreEqual(expA.Long("avgMaxFareCr", -1), ccAfter.AvgMaxFareCr);
                Assert.AreEqual(expA.Double("avgHeadroomPct", -1), ccAfter.AvgHeadroomPct, 1e-6);
                Assert.AreEqual(expA.Int("charterReadinessScore", -1), ccAfter.CharterReadinessScore);
                Assert.AreEqual(expA.Str("readinessGrade", ""), ccAfter.ReadinessGrade);
                Assert.AreEqual(0, TacSimCharterContractAuditModel.Audit(ccSeededDoc).Findings.Count);
            }

            // Unit Matchup Matrix & Fleet Round-Robin Tournament Simulator (Milestone Engine #60)
            {
                var umSec = fx["unitMatchupMatrixAndFleetTournament"];
                var umLt = TacSimCombatDuelModel.BuildBenchmarkOpponentModel("line_tank");
                var umHv = TacSimCombatDuelModel.BuildBenchmarkOpponentModel("heavy_mk1");
                var umSc = TacSimCombatDuelModel.BuildBenchmarkOpponentModel("scout_mk1");
                var umBp = TacSimCombatDuelModel.BuildBenchmarkOpponentModel("biped_mk1");
                var umDray = TacSimCombatDuelModel.BuildBenchmarkOpponentModel("dray");

                var expLt = umSec["lineTankBenchmark"];
                var ltBench = TacSimCombatDuelModel.EvaluateUnitAgainstBenchmarks(umLt, 1000.0, "front");
                Assert.AreEqual(expLt.Int("winCount", -1), ltBench.WinCount);
                Assert.AreEqual(expLt.Int("drawCount", -1), ltBench.DrawCount);
                Assert.AreEqual(expLt.Int("lossCount", -1), ltBench.LossCount);
                Assert.AreEqual(expLt.Int("winRatePct", -1), ltBench.WinRatePct);
                Assert.AreEqual(expLt.Double("avgAttackerTtkS", -1), ltBench.AvgAttackerTtkS.Value, 1e-6);
                Assert.AreEqual(expLt.Str("fastestKillTargetId", ""), ltBench.FastestKillTargetId);
                Assert.AreEqual(expLt.Str("toughestMatchupTargetId", ""), ltBench.ToughestMatchupTargetId);
                Assert.AreEqual(expLt.Str("metaVerdict", ""), ltBench.MetaVerdict);
                var bpRow = ltBench.Rows.Find(r => r.OpponentId == "biped_mk1");
                Assert.AreEqual(expLt.Str("bipedOutcome", ""), bpRow.Outcome);
                Assert.AreEqual(expLt.Double("bipedDeltaS", -999), bpRow.TtkDeltaS.Value, 1e-6);
                var hvRow = ltBench.Rows.Find(r => r.OpponentId == "heavy_mk1");
                Assert.AreEqual(expLt.Str("heavyOutcome", ""), hvRow.Outcome);
                Assert.AreEqual(expLt.Double("heavyDeltaS", -999), hvRow.TtkDeltaS.Value, 1e-6);
                var cvRow = ltBench.Rows.Find(r => r.OpponentId == "corvette");
                Assert.AreEqual(expLt.Str("corvetteOutcome", ""), cvRow.Outcome);
                Assert.AreEqual(expLt.Double("corvetteDeltaS", -999), cvRow.TtkDeltaS.Value, 1e-6);

                var expHv = umSec["heavyBenchmark"];
                var hvBench = TacSimCombatDuelModel.EvaluateUnitAgainstBenchmarks(umHv, 1000.0, "front");
                Assert.AreEqual(expHv.Int("winCount", -1), hvBench.WinCount);
                Assert.AreEqual(expHv.Int("drawCount", -1), hvBench.DrawCount);
                Assert.AreEqual(expHv.Int("lossCount", -1), hvBench.LossCount);
                Assert.AreEqual(expHv.Int("winRatePct", -1), hvBench.WinRatePct);
                Assert.AreEqual(expHv.Double("avgAttackerTtkS", -1), hvBench.AvgAttackerTtkS.Value, 1e-6);
                Assert.AreEqual(expHv.Str("fastestKillTargetId", ""), hvBench.FastestKillTargetId);
                Assert.AreEqual(expHv.Str("toughestMatchupTargetId", ""), hvBench.ToughestMatchupTargetId);
                Assert.AreEqual(expHv.Str("metaVerdict", ""), hvBench.MetaVerdict);

                var expDr = umSec["drayBenchmark"];
                var drayBench = TacSimCombatDuelModel.EvaluateUnitAgainstBenchmarks(umDray, 1000.0, "front");
                Assert.AreEqual(expDr.Int("winCount", -1), drayBench.WinCount);
                Assert.AreEqual(expDr.Int("drawCount", -1), drayBench.DrawCount);
                Assert.AreEqual(expDr.Int("lossCount", -1), drayBench.LossCount);
                Assert.AreEqual(expDr.Int("winRatePct", -1), drayBench.WinRatePct);
                Assert.IsFalse(drayBench.AvgAttackerTtkS.HasValue);
                Assert.AreEqual(expDr.Str("fastestKillTargetId", ""), drayBench.FastestKillTargetId);
                Assert.AreEqual(expDr.Str("toughestMatchupTargetId", ""), drayBench.ToughestMatchupTargetId);
                Assert.AreEqual(expDr.Str("metaVerdict", ""), drayBench.MetaVerdict);

                var expRr = umSec["groundTournament"];
                var rr = TacSimCombatDuelModel.RunFleetRoundRobinTournament(
                    new[] { umLt, umHv, umSc, umBp }, 1000.0, "front");
                Assert.AreEqual(expRr.Int("combatantCount", -1), rr.CombatantCount);
                Assert.AreEqual(expRr.Int("matchCount", -1), rr.MatchCount);
                var expIds = expRr["orderedUnitIds"].AsArray();
                var expWrs = expRr["winRates"].AsArray();
                var expTtks = expRr["avgOutgoingTtks"].AsArray();
                var expDeltas = expRr["avgTtkDeltas"].AsArray();
                for (int i = 0; i < expIds.Count; i++)
                {
                    Assert.AreEqual(expIds[i].AsString(""), rr.Standings[i].UnitId);
                    Assert.AreEqual(expWrs[i].AsInt(), rr.Standings[i].WinRatePct);
                    Assert.AreEqual(expTtks[i].AsDouble(), rr.Standings[i].AvgOutgoingTtkS.Value, 1e-6);
                    Assert.AreEqual(expDeltas[i].AsDouble(), rr.Standings[i].AvgTtkDeltaS.Value, 1e-6);
                }
                Assert.AreEqual(1, rr.OvertunedIds.Count);
                Assert.AreEqual(expRr["overtunedIds"].AsArray()[0].AsString(""), rr.OvertunedIds[0]);
                Assert.AreEqual(1, rr.UnderpoweredIds.Count);
                Assert.AreEqual(expRr["underpoweredIds"].AsArray()[0].AsString(""), rr.UnderpoweredIds[0]);
                Assert.AreEqual(expRr.Int("winRateSpreadPct", -1), rr.WinRateSpreadPct);
                Assert.AreEqual(expRr.Int("metaBalanceScore", -1), rr.MetaBalanceScore);
                Assert.AreEqual(expRr.Str("metaGrade", ""), rr.MetaGrade);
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
                Assert.AreEqual(expDB.Str("efficiencyGrade", ""), mbDrillB.EfficiencyGrade);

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
                Assert.AreEqual(expDA.Str("efficiencyGrade", ""), mbDrillA.EfficiencyGrade);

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
                Assert.AreEqual(expBB.Str("efficiencyGrade", ""), mbBatB.EfficiencyGrade);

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
                Assert.AreEqual(expBA.Str("efficiencyGrade", ""), mbBatA.EfficiencyGrade);
            }

            // 1-Click Port Solvency & Stockout Auto-Stabilizer (engine #62)
            {
                var psSec = fx["portSolvencyStabilizer"];
                var psPort = JsonNode.Parse(@"{
                    ""venue"": ""Thin Hub"",
                    ""area"": ""neighborhood.thin_hub"",
                    ""orgs"": [{ ""id"": ""thin_buyer"", ""name"": ""Thin Buyer"", ""capital_major"": 10000, ""faction"": ""freeport"" }],
                    ""vendors"": [{
                        ""org"": ""thin_buyer"",
                        ""storefront"": ""neighborhood.thin_hub.item.thin"",
                        ""stock"": [], ""asks"": [],
                        ""bids"": [{ ""good"": ""structural_alloys"", ""price_major"": 500, ""intake"": 60, ""boards"": [""exchange""], ""refresh"": { ""per_ic_day"": 10, ""cap"": 60 } }]
                    }]
                }");
                psPort = TacSimStorefrontEconomicsModel.StampStorefrontVendorPresetDef(psPort, "water_chandlery", "thin_hub", out _);
                var psBefore = TacSimStorefrontEconomicsModel.SimulatePortSolvencyStress(psPort, null, 30, 100);
                Assert.AreEqual(psSec.Int("beforeScore", -1), psBefore.SolvencyHealthScore);
                Assert.AreEqual(psSec.Long("thinMinCashBefore", 0), psBefore.Vendors[0].MinCashCr);

                var psNext = TacSimStorefrontEconomicsModel.StabilizePortSolvencyDef(psPort, null, out var psRep, 30, 100, 20);
                Assert.AreEqual(psSec.Int("vendorsStabilized", -1), psRep.VendorsStabilized);
                Assert.AreEqual(psSec.Int("restockBidsAdded", -1), psRep.RestockBidsAdded);
                Assert.AreEqual(psSec.Int("capitalTopUpsApplied", -1), psRep.CapitalTopUpsApplied);
                Assert.AreEqual(psSec.Long("totalCapitalInjectedCr", -1), psRep.TotalCapitalInjectedCr);
                Assert.AreEqual(psSec.Int("afterScore", -1), psRep.AfterScore);

                var psAfter = TacSimStorefrontEconomicsModel.SimulatePortSolvencyStress(psNext, null, 30, 100);
                Assert.AreEqual(psSec.Int("afterHealthy", -1), psAfter.HealthyVendorCount);
                Assert.AreEqual(psSec.Long("afterNetDailyCashflowCr", 0), psAfter.TotalNetDailyCashflowCr);
                Assert.AreEqual(psSec.Long("afterEndingCapitalCr", 0), psAfter.TotalProjectedEndingCapitalCr);
                Assert.AreEqual(psSec.Long("thinEndingAfter", 0), psAfter.Vendors[0].ProjectedEndingCapitalCr);
                Assert.AreEqual(psSec.Long("chandleryEndingAfter", 0), psAfter.Vendors[1].ProjectedEndingCapitalCr);
                Assert.AreEqual(0, TacSimStorefrontEconomicsModel.AnalyzePort(psNext).SamePortArbitrageGoods.Count);

                TacSimStorefrontEconomicsModel.StabilizePortSolvencyDef(psNext, null, out var psRep2, 30, 100, 20);
                Assert.AreEqual(psSec.Int("secondRunVendorsStabilized", -1), psRep2.VendorsStabilized);
            }

            // Rhai Mind Script Call-Graph Reachability, Memory Hygiene & Dead-Function Pruner (engine #63)
            {
                var cgSec = fx["mindScriptCallGraphAndPruner"];
                string cgDirty = string.Join("\n", new[]
                {
                    "fn helper_live(v) {",
                    "    return best_hostile(v);",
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
                Assert.AreEqual(expB.Str("qualityGrade", ""), cgBefore.QualityGrade);

                var expA = cgSec["afterPrune"];
                string cgPrunedSrc = TacSimMindScriptModel.PruneDeadFunctions(cgDirty, out var prunedFns, out int bytesSaved);
                AssertStrList(expA["prunedFunctions"], prunedFns);
                Assert.AreEqual(expA.Int("bytesSaved", -1), bytesSaved);
                TacSimMindScriptModel.PruneDeadFunctions(cgPrunedSrc, out var prunedFns2, out _);
                Assert.AreEqual(expA.Int("secondPruneCount", -1), prunedFns2.Count);
                var cgAfter = TacSimMindScriptModel.AuditCallGraph(cgPrunedSrc);
                Assert.AreEqual(0, cgAfter.DeadFunctions.Count);
                Assert.AreEqual(expA.Int("qualityScore", -1), cgAfter.QualityScore);
                Assert.AreEqual(expA.Str("qualityGrade", ""), cgAfter.QualityGrade);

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
                Assert.AreEqual(expB.Str("resilienceGrade", ""), srBefore.ResilienceGrade);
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
                Assert.AreEqual(expA1.Str("resilienceGrade", ""), srAfter1.ResilienceGrade);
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
                Assert.AreEqual(expA2.Str("resilienceGrade", ""), srAfter2.ResilienceGrade);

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
                Assert.AreEqual(expRing.Str("resilienceGrade", ""), srRing.ResilienceGrade);
                Assert.IsNull(srRing.RecommendedBypass);
            }

            // Ground Weapon Thermal Duty-Cycle, Multi-Range Effective Hit-Throughput & Auto-Tuner (engine #65)
            {
                var wtSec = fx["groundWeaponThermalEnvelopeAndAutoTuner"];
                var laserPack = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.laser_golden"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.weapon.laser_exp"": {
                            ""kind"": ""weapon"",
                            ""def"": {
                                ""label"": ""Experimental Pulse Laser"",
                                ""delivery"": ""beam"",
                                ""cycle_ms"": 5000,
                                ""burst_rounds"": 1,
                                ""muzzle_speed_cms"": 0,
                                ""heat_per_shot"": 20,
                                ""ammunition"": ""tacsim.ammunition.laser_charge"",
                                ""bands"": [
                                    { ""max_range_cm"": 120000, ""dispersion_mrad"": 2 },
                                    { ""max_range_cm"": 240000, ""dispersion_mrad"": 4 }
                                ]
                            }
                        }
                    }
                }");
                var lBefore = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(laserPack["entries"]["tacsim.weapon.laser_exp"]["def"], 3.5);
                var expLB = wtSec["laserBefore"];
                Assert.AreEqual(expLB.Int("theoreticalPullsPerMin", -1), lBefore.TheoreticalPullsPerMin);
                Assert.AreEqual(expLB.Int("sustainedPullsPerMin", -1), lBefore.SustainedPullsPerMin);
                Assert.AreEqual(expLB.Int("sustainedRoundsPerMin", -1), lBefore.SustainedRoundsPerMin);
                Assert.AreEqual(expLB.Double("thermalDutyCyclePct", -1), lBefore.ThermalDutyCyclePct, 0.01);
                Assert.AreEqual(expLB.Int("overheatLockoutsPerMin", -1), lBefore.OverheatLockoutsPerMin);
                Assert.AreEqual(expLB.Double("peakHeat", -1), lBefore.PeakHeat, 0.01);
                Assert.AreEqual(expLB.Str("thermalStatus", ""), lBefore.ThermalStatus);
                Assert.AreEqual(expLB.Int("optimalRangeM", -1), lBefore.OptimalRangeM);
                Assert.AreEqual(expLB.Double("compositeEffectiveHitsPerMin", -1), lBefore.CompositeEffectiveHitsPerMin, 0.01);
                Assert.AreEqual(expLB.Str("closestBenchmarkId", ""), lBefore.ClosestBenchmarkId);
                Assert.AreEqual(expLB.Double("throughputRatioVsPeerPct", -1), lBefore.ThroughputRatioVsPeerPct, 0.01);
                Assert.AreEqual(expLB.Int("balanceScore", -1), lBefore.BalanceScore);
                Assert.AreEqual(expLB.Str("balanceGrade", ""), lBefore.BalanceGrade);

                var lHeatDoc = TacSimWeaponCompareModel.AutoTuneThermalEnvelope(laserPack, "tacsim.weapon.laser_exp", out var lHeatRes, "preserve_cadence");
                var expLH = wtSec["laserAfterHeatTune"];
                Assert.IsTrue(lHeatRes.Tuned);
                Assert.AreEqual(expLH.Int("nextHeatPerShot", -1), lHeatRes.NextHeatPerShot);
                Assert.AreEqual(expLH.Int("nextCycleMs", -1), lHeatRes.NextCycleMs);
                var lHeatEnv = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(lHeatDoc["entries"]["tacsim.weapon.laser_exp"]["def"], 3.5);
                Assert.AreEqual(expLH.Int("sustainedPullsPerMin", -1), lHeatEnv.SustainedPullsPerMin);
                Assert.AreEqual(expLH.Double("thermalDutyCyclePct", -1), lHeatEnv.ThermalDutyCyclePct, 0.01);
                Assert.AreEqual(expLH.Int("overheatLockoutsPerMin", -1), lHeatEnv.OverheatLockoutsPerMin);
                Assert.AreEqual(expLH.Double("peakHeat", -1), lHeatEnv.PeakHeat, 0.01);
                Assert.AreEqual(expLH.Double("compositeEffectiveHitsPerMin", -1), lHeatEnv.CompositeEffectiveHitsPerMin, 0.01);
                Assert.AreEqual(expLH.Double("throughputRatioVsPeerPct", -1), lHeatEnv.ThroughputRatioVsPeerPct, 0.01);
                Assert.AreEqual(expLH.Int("balanceScore", -1), lHeatEnv.BalanceScore);
                Assert.AreEqual(expLH.Str("balanceGrade", ""), lHeatEnv.BalanceGrade);
                TacSimWeaponCompareModel.AutoTuneThermalEnvelope(lHeatDoc, "tacsim.weapon.laser_exp", out var lHeatRes2, "preserve_cadence");
                Assert.IsFalse(lHeatRes2.Tuned);

                var lCycDoc = TacSimWeaponCompareModel.AutoTuneThermalEnvelope(laserPack, "tacsim.weapon.laser_exp", out var lCycRes, "preserve_heat_per_shot");
                var expLC = wtSec["laserAfterCycleTune"];
                Assert.IsTrue(lCycRes.Tuned);
                Assert.AreEqual(expLC.Int("nextHeatPerShot", -1), lCycRes.NextHeatPerShot);
                Assert.AreEqual(expLC.Int("nextCycleMs", -1), lCycRes.NextCycleMs);
                var lCycEnv = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(lCycDoc["entries"]["tacsim.weapon.laser_exp"]["def"], 3.5);
                Assert.AreEqual(expLC.Int("sustainedPullsPerMin", -1), lCycEnv.SustainedPullsPerMin);
                Assert.AreEqual(expLC.Double("thermalDutyCyclePct", -1), lCycEnv.ThermalDutyCyclePct, 0.01);
                Assert.AreEqual(expLC.Int("overheatLockoutsPerMin", -1), lCycEnv.OverheatLockoutsPerMin);
                Assert.AreEqual(expLC.Double("peakHeat", -1), lCycEnv.PeakHeat, 0.01);
                Assert.AreEqual(expLC.Double("compositeEffectiveHitsPerMin", -1), lCycEnv.CompositeEffectiveHitsPerMin, 0.01);
                Assert.AreEqual(expLC.Double("throughputRatioVsPeerPct", -1), lCycEnv.ThroughputRatioVsPeerPct, 0.01);
                Assert.AreEqual(expLC.Int("balanceScore", -1), lCycEnv.BalanceScore);
                Assert.AreEqual(expLC.Str("balanceGrade", ""), lCycEnv.BalanceGrade);

                var lockPack = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.hot_ac_golden"", ""version"": 1 },
                    ""entries"": {
                        ""tacsim.weapon.hot_ac"": {
                            ""kind"": ""weapon"",
                            ""def"": {
                                ""label"": ""Overheated Autocannon"",
                                ""delivery"": ""direct"",
                                ""cycle_ms"": 4000,
                                ""burst_rounds"": 4,
                                ""muzzle_speed_cms"": 110000,
                                ""heat_per_shot"": 18,
                                ""ammunition"": ""tacsim.ammunition.ap_30"",
                                ""bands"": [
                                    { ""max_range_cm"": 80000, ""dispersion_mrad"": 5 },
                                    { ""max_range_cm"": 150000, ""dispersion_mrad"": 10 }
                                ]
                            }
                        }
                    }
                }");
                var kBefore = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(lockPack["entries"]["tacsim.weapon.hot_ac"]["def"], 3.5);
                var expKB = wtSec["lockoutBefore"];
                Assert.AreEqual(expKB.Bool("singlePullLockout", false), kBefore.SinglePullLockout);
                Assert.AreEqual(expKB.Str("thermalStatus", ""), kBefore.ThermalStatus);
                Assert.AreEqual(expKB.Int("theoreticalPullsPerMin", -1), kBefore.TheoreticalPullsPerMin);
                Assert.AreEqual(expKB.Int("sustainedPullsPerMin", -1), kBefore.SustainedPullsPerMin);
                Assert.AreEqual(expKB.Double("thermalDutyCyclePct", -1), kBefore.ThermalDutyCyclePct, 0.01);
                Assert.AreEqual(expKB.Double("compositeEffectiveHitsPerMin", -1), kBefore.CompositeEffectiveHitsPerMin, 0.01);
                Assert.AreEqual(expKB.Str("closestBenchmarkId", ""), kBefore.ClosestBenchmarkId);
                Assert.AreEqual(expKB.Int("balanceScore", -1), kBefore.BalanceScore);
                Assert.AreEqual(expKB.Str("balanceGrade", ""), kBefore.BalanceGrade);

                var kHeatDoc = TacSimWeaponCompareModel.AutoTuneThermalEnvelope(lockPack, "tacsim.weapon.hot_ac", out var kHeatRes, "preserve_cadence");
                var expKH = wtSec["lockoutAfterHeatTune"];
                Assert.AreEqual(expKH.Int("nextHeatPerShot", -1), kHeatRes.NextHeatPerShot);
                Assert.AreEqual(expKH.Int("nextCycleMs", -1), kHeatRes.NextCycleMs);
                var kHeatEnv = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(kHeatDoc["entries"]["tacsim.weapon.hot_ac"]["def"], 3.5);
                Assert.AreEqual(expKH.Int("sustainedRoundsPerMin", -1), kHeatEnv.SustainedRoundsPerMin);
                Assert.AreEqual(expKH.Double("thermalDutyCyclePct", -1), kHeatEnv.ThermalDutyCyclePct, 0.01);
                Assert.AreEqual(expKH.Int("overheatLockoutsPerMin", -1), kHeatEnv.OverheatLockoutsPerMin);
                Assert.AreEqual(expKH.Double("compositeEffectiveHitsPerMin", -1), kHeatEnv.CompositeEffectiveHitsPerMin, 0.01);
                Assert.AreEqual(expKH.Str("closestBenchmarkId", ""), kHeatEnv.ClosestBenchmarkId);
                Assert.AreEqual(expKH.Double("throughputRatioVsPeerPct", -1), kHeatEnv.ThroughputRatioVsPeerPct, 0.01);
                Assert.AreEqual(expKH.Int("balanceScore", -1), kHeatEnv.BalanceScore);
                Assert.AreEqual(expKH.Str("balanceGrade", ""), kHeatEnv.BalanceGrade);

                var kCycDoc = TacSimWeaponCompareModel.AutoTuneThermalEnvelope(lockPack, "tacsim.weapon.hot_ac", out var kCycRes, "preserve_heat_per_shot");
                var expKC = wtSec["lockoutAfterCycleTune"];
                Assert.AreEqual(expKC.Int("nextHeatPerShot", -1), kCycRes.NextHeatPerShot);
                Assert.AreEqual(expKC.Int("nextCycleMs", -1), kCycRes.NextCycleMs);
                var kCycEnv = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(kCycDoc["entries"]["tacsim.weapon.hot_ac"]["def"], 3.5);
                Assert.AreEqual(expKC.Int("sustainedRoundsPerMin", -1), kCycEnv.SustainedRoundsPerMin);
                Assert.AreEqual(expKC.Double("thermalDutyCyclePct", -1), kCycEnv.ThermalDutyCyclePct, 0.01);
                Assert.AreEqual(expKC.Int("overheatLockoutsPerMin", -1), kCycEnv.OverheatLockoutsPerMin);
                Assert.AreEqual(expKC.Double("compositeEffectiveHitsPerMin", -1), kCycEnv.CompositeEffectiveHitsPerMin, 0.01);
                Assert.AreEqual(expKC.Str("closestBenchmarkId", ""), kCycEnv.ClosestBenchmarkId);
                Assert.AreEqual(expKC.Double("throughputRatioVsPeerPct", -1), kCycEnv.ThroughputRatioVsPeerPct, 0.01);
                Assert.AreEqual(expKC.Int("balanceScore", -1), kCycEnv.BalanceScore);
                Assert.AreEqual(expKC.Str("balanceGrade", ""), kCycEnv.BalanceGrade);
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
                Assert.AreEqual(expIB.Str("enduranceGrade", ""), smInB.EnduranceGrade);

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
                Assert.AreEqual(expIA.Str("enduranceGrade", ""), smInA.EnduranceGrade);

                var smDeepB = TacSimShipLogisticsRailAuditModel.AnalyzeMissionEnvelope(inSizedDoc, "deep_roundtrip");
                var expDB = smSec["deepBefore"];
                Assert.AreEqual(expDB.Int("requiredPropellantT", -1), smDeepB.RequiredPropellantT);
                Assert.AreEqual(expDB.Double("propellantDeficitT", -1), smDeepB.PropellantDeficitT, 0.01);
                Assert.AreEqual(expDB.Int("enduranceScore", -1), smDeepB.EnduranceScore);
                Assert.AreEqual(expDB.Str("enduranceGrade", ""), smDeepB.EnduranceGrade);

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
                Assert.AreEqual(expDA.Str("enduranceGrade", ""), smDeepA.EnduranceGrade);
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
                Assert.AreEqual(expB.Str("valueChainGrade", ""), gvBefore.ValueChainGrade);

                var gvNormDoc = TacSimGoodsAuditModel.NormalizePriceTiers(dirtyGoodsDoc, out var gvNormRes);
                var expA = gvSec["afterNormalize"];
                Assert.AreEqual(expA.Int("adjustedCount", -1), gvNormRes.AdjustedCount);
                var expIds = expA["adjustedGoodIds"].AsArray();
                Assert.AreEqual(expIds.Count, gvNormRes.AdjustedGoodIds.Count);
                for (int i = 0; i < expIds.Count; i++)
                    Assert.AreEqual(expIds[i].AsString(""), gvNormRes.AdjustedGoodIds[i]);
                var nGoods = gvNormDoc["goods"].AsArray();
                long FindPrice(List<JsonNode> list, string gid)
                {
                    for (int i = 0; i < list.Count; i++)
                        if (list[i].Str("id", "") == gid) return list[i].Long("reference_major", -1L);
                    return -1L;
                }
                Assert.AreEqual(expA.Long("metalsPriceAfter", -1L), FindPrice(nGoods, "metals"));
                Assert.AreEqual(expA.Long("volatilesPriceAfter", -1L), FindPrice(nGoods, "volatiles"));
                Assert.AreEqual(expA.Long("rareIngotPriceAfter", -1L), FindPrice(nGoods, "rare_ingot"));

                var gvAfter = TacSimGoodsAuditModel.AnalyzeValueChain(gvNormDoc);
                Assert.AreEqual(expA.Int("healthyLinkCount", -1), gvAfter.HealthyLinkCount);
                Assert.AreEqual(expA.Int("underBreakEvenCount", -1), gvAfter.UnderBreakEvenCount);
                Assert.AreEqual(expA.Int("invertedLinkCount", -1), gvAfter.InvertedLinkCount);
                Assert.AreEqual(expA.Int("holdOutlierCount", -1), gvAfter.HoldOutlierCount);
                Assert.AreEqual(expA.Int("oreAvgCrPerTonne", -1), gvAfter.OreAvgCrPerTonne);
                Assert.AreEqual(expA.Int("refinedAvgCrPerTonne", -1), gvAfter.RefinedAvgCrPerTonne);
                Assert.AreEqual(expA.Double("overallRefinedToOreRatio", -1), gvAfter.OverallRefinedToOreRatio, 0.01);
                Assert.AreEqual(expA.Int("valueChainScore", -1), gvAfter.ValueChainScore);
                Assert.AreEqual(expA.Str("valueChainGrade", ""), gvAfter.ValueChainGrade);
                TacSimGoodsAuditModel.NormalizePriceTiers(gvNormDoc, out var gvNormRes2);
                Assert.AreEqual(expA.Int("secondRunAdjustedCount", -1), gvNormRes2.AdjustedCount);

                var luxDoc = JsonNode.Parse(@"{
                    ""version"": 10,
                    ""goods"": [
                        { ""id"": ""lux_ore"", ""label"": ""Luxury Ore"", ""family"": ""lux"", ""class"": ""trade"", ""stowage"": ""stow.ore"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 500 }, ""reference_major"": 1200 },
                        { ""id"": ""lux_bar"", ""label"": ""Luxury Bar"", ""family"": ""lux"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 1500 }
                    ]
                }");
                var luxNormDoc = TacSimGoodsAuditModel.NormalizePriceTiers(luxDoc, out var luxRes);
                var expLux = gvSec["highOreOutlierCase"];
                Assert.AreEqual(expLux.Int("adjustedCount", -1), luxRes.AdjustedCount);
                var lGoods = luxNormDoc["goods"].AsArray();
                Assert.AreEqual(expLux.Long("luxBarPriceAfter", -1L), FindPrice(lGoods, "lux_bar"));
                Assert.AreEqual(expLux.Long("luxOrePriceAfter", -1L), FindPrice(lGoods, "lux_ore"));
                var luxAfter = TacSimGoodsAuditModel.AnalyzeValueChain(luxNormDoc);
                Assert.AreEqual(expLux.Double("millRatioAfter", -1), luxAfter.Links[0].MillRatio, 0.01);
                Assert.AreEqual(expLux.Int("holdOutlierCountAfter", -1), luxAfter.HoldOutlierCount);
                Assert.AreEqual(expLux.Int("valueChainScoreAfter", -1), luxAfter.ValueChainScore);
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
                Assert.AreEqual(expB.Str("readinessGrade", ""), csBefore.ReadinessGrade);

                var csHealedDoc = TacSimCorridorNetworkAuditModel.HealNetworkServices(dirtyLaneDoc, out var csHealRes);
                var expA = csSec["afterHeal"];
                Assert.IsTrue(csHealRes.Healed);
                Assert.AreEqual(expA.Int("asymmetricFixed", -1), csHealRes.AsymmetricFixed);
                Assert.AreEqual(expA.Int("returnRoutesAdded", -1), csHealRes.ReturnRoutesAdded);
                Assert.AreEqual(expA.Int("essentialSuppliesAdded", -1), csHealRes.EssentialSuppliesAdded);
                Assert.AreEqual(expA.Int("hubsRecapitalized", -1), csHealRes.HubsRecapitalized);

                var csAfter = TacSimCorridorNetworkAuditModel.AnalyzeServiceReadiness(csHealedDoc);
                var csAuditAfter = TacSimCorridorNetworkAuditModel.Audit(csHealedDoc);
                Assert.AreEqual(expA.Int("routeCount", -1), csAfter.RouteCount);
                Assert.AreEqual(expA.Int("bidirectionalPairs", -1), csAfter.BidirectionalPairs);
                Assert.AreEqual(expA.Double("routeSymmetryPct", -1), csAfter.RouteSymmetryPct, 0.01);
                Assert.AreEqual(expA.Double("fuelCoveragePct", -1), csAfter.FuelCoveragePct, 0.01);
                Assert.AreEqual(expA.Double("provisionsCoveragePct", -1), csAfter.ProvisionsCoveragePct, 0.01);
                Assert.AreEqual(expA.Int("networkErrorCount", -1), csAfter.NetworkErrorCount);
                Assert.AreEqual(expA.Bool("stronglyConnected", false), csAuditAfter.StronglyConnected);
                Assert.AreEqual(expA.Long("totalCorridorCapitalCr", -1L), csAuditAfter.TotalCorridorCapitalCr);
                Assert.AreEqual(expA.Int("readinessScore", -1), csAfter.ReadinessScore);
                Assert.AreEqual(expA.Str("readinessGrade", ""), csAfter.ReadinessGrade);
                TacSimCorridorNetworkAuditModel.HealNetworkServices(csHealedDoc, out var csHealRes2);
                Assert.AreEqual(expA.Bool("secondRunHealed", true), csHealRes2.Healed);
            }

            // Cast Pack Token Budget, Lore Hygiene & 1-Click Ops Readiness Healer (engine #69)
            {
                var cpSec = fx["castPackHygieneAndTokenBudget"];
                var dirtyCastDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.cast.ops_golden"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""lore.ceres_docks"": {
                            ""kind"": ""lore"",
                            ""def"": {
                                ""tag"": ""ceres_docks"",
                                ""entries"": [
                                    { ""tier"": ""public"", ""subject"": ""Berths"", ""fact"": ""Docks stay open all shift."", ""source"": """" },
                                    { ""tier"": ""guarded"", ""subject"": ""Fees"", ""fact"": ""Fuel surcharges vary."", ""source"": """" }
                                ]
                            }
                        },
                        ""lore.belt_smugglers"": {
                            ""kind"": ""lore"",
                            ""def"": {
                                ""tag"": ""belt_smugglers"",
                                ""entries"": [
                                    { ""tier"": ""secret"", ""subject"": ""Coves"", ""fact"": ""Unlit caches orbit out-ecliptic."", ""source"": """" }
                                ]
                            }
                        },
                        ""npc.captain"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Captain Vale"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c05_registry"",
                                ""tier"": ""major"", ""tags"": [""ceres_docks"", ""ghost_rumor""],
                                ""profile"": { ""enabled"": true, ""daily_tokens"": 4000, ""persona"": ""Seasoned dock captain."", ""background"": ""Twenty shifts on the Ceres quay."", ""speech_style"": ""Direct."", ""interfaces"": [""quest""], ""command_refs"": [], ""fallback"": [] }
                            }
                        },
                        ""npc.broker"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Broker Sien"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c05_registry"",
                                ""tier"": ""minor"", ""tags"": [""ceres_docks""],
                                ""profile"": { ""enabled"": true, ""daily_tokens"": 2400, ""persona"": ""Crew hiring broker."", ""background"": ""Tracks sortie rosters."", ""speech_style"": ""Clipped."", ""interfaces"": [""hire""], ""command_refs"": [], ""fallback"": [""Keep moving.""] }
                            }
                        },
                        ""npc.porter"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Dock Porter"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c05_registry"",
                                ""tier"": ""extra"", ""tags"": [],
                                ""profile"": { ""enabled"": true, ""daily_tokens"": 800, ""persona"": ""Cargo loader."", ""background"": ""Hauls canisters."", ""speech_style"": ""Terse."", ""interfaces"": [], ""command_refs"": [], ""fallback"": [] }
                            }
                        }
                    }
                }");

                long cpCap = cpSec.Long("dailyTokenCap", 6000L);
                var cpBefore = TacSimCastPackAuditModel.AnalyzeTokenAndLoreBudget(dirtyCastDoc, null, cpCap);
                var expB = cpSec["beforeHeal"];
                Assert.AreEqual(expB.Long("majorTokens", -1L), cpBefore.MajorTokens);
                Assert.AreEqual(expB.Long("minorTokens", -1L), cpBefore.MinorTokens);
                Assert.AreEqual(expB.Long("extraTokens", -1L), cpBefore.ExtraTokens);
                Assert.AreEqual(expB.Long("totalDailyTokens", -1L), cpBefore.TotalDailyTokens);
                Assert.AreEqual(expB.Double("budgetUtilizationPct", -1), cpBefore.BudgetUtilizationPct, 0.01);
                Assert.AreEqual(expB.Long("overBudgetTokens", -1L), cpBefore.OverBudgetTokens);
                Assert.AreEqual(expB.Bool("isOverBudget", false), cpBefore.IsOverBudget);
                void AssertStrArr(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }
                AssertStrArr(expB["missingFallbackNpcIds"], cpBefore.MissingFallbackNpcIds);
                Assert.AreEqual(expB.Double("fallbackCoveragePct", -1), cpBefore.FallbackCoveragePct, 0.01);
                AssertStrArr(expB["orphanPoolTags"], cpBefore.OrphanPoolTags);
                Assert.AreEqual(expB.Double("loreCoveragePct", -1), cpBefore.LoreCoveragePct, 0.01);
                Assert.AreEqual(expB.Int("danglingTagCount", -1), cpBefore.DanglingTagCount);
                Assert.AreEqual(expB.Int("driftedCommandCount", -1), cpBefore.DriftedCommandCount);
                Assert.AreEqual(expB.Int("opsReadinessScore", -1), cpBefore.OpsReadinessScore);
                Assert.AreEqual(expB.Str("opsReadinessGrade", ""), cpBefore.OpsReadinessGrade);

                var cpHealedDoc = TacSimCastPackAuditModel.HealPackHygieneAndBudget(dirtyCastDoc, null, out var cpHeal, cpCap);
                var expA = cpSec["afterHeal"];
                Assert.IsTrue(cpHeal.Healed);
                Assert.AreEqual(expA.Int("commandsFixed", -1), cpHeal.CommandsFixed);
                Assert.AreEqual(expA.Int("fallbacksAdded", -1), cpHeal.FallbacksAdded);
                Assert.AreEqual(expA.Int("danglingTagsPruned", -1), cpHeal.DanglingTagsPruned);
                Assert.AreEqual(expA.Int("orphanPoolsBound", -1), cpHeal.OrphanPoolsBound);
                Assert.AreEqual(expA.Int("tokenBudgetsScaled", -1), cpHeal.TokenBudgetsScaled);

                var npcsAfter = TacSimContentStudioModel.ExtractNpcModels(cpHealedDoc);
                Assert.AreEqual(expA.Long("captainTokensAfter", -1L), npcsAfter.Find(n => n.EntryId == "npc.captain").DailyTokens.Value);
                Assert.AreEqual(expA.Long("brokerTokensAfter", -1L), npcsAfter.Find(n => n.EntryId == "npc.broker").DailyTokens.Value);
                Assert.AreEqual(expA.Long("porterTokensAfter", -1L), npcsAfter.Find(n => n.EntryId == "npc.porter").DailyTokens.Value);

                var cpAfter = TacSimCastPackAuditModel.AnalyzeTokenAndLoreBudget(cpHealedDoc, null, cpCap);
                Assert.AreEqual(expA.Long("totalDailyTokensAfter", -1L), cpAfter.TotalDailyTokens);
                Assert.AreEqual(expA.Double("budgetUtilizationPctAfter", -1), cpAfter.BudgetUtilizationPct, 0.01);
                Assert.AreEqual(expA.Double("fallbackCoveragePctAfter", -1), cpAfter.FallbackCoveragePct, 0.01);
                Assert.AreEqual(expA.Double("loreCoveragePctAfter", -1), cpAfter.LoreCoveragePct, 0.01);
                Assert.AreEqual(expA.Int("opsReadinessScoreAfter", -1), cpAfter.OpsReadinessScore);
                Assert.AreEqual(expA.Str("opsReadinessGradeAfter", ""), cpAfter.OpsReadinessGrade);

                TacSimCastPackAuditModel.HealPackHygieneAndBudget(cpHealedDoc, null, out var cpHeal2, cpCap);
                Assert.AreEqual(expA.Bool("secondRunHealed", true), cpHeal2.Healed);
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
                Assert.AreEqual(expB.Str("releaseReadinessGrade", ""), beforePlan.ReleaseReadinessGrade);

                int touched = TacSimPackDependencyDagModel.HealReleaseGraph(ws, catPacks, out var healRes, true);
                var expA = prwSec["afterHeal"];
                Assert.IsTrue(healRes.Healed);
                Assert.AreEqual(expA.Int("filesTouched", -1), touched);
                Assert.AreEqual(expA.Int("selfCyclesRemoved", -1), healRes.SelfCyclesRemoved);
                Assert.AreEqual(expA.Int("cyclesBroken", -1), healRes.CyclesBroken);
                Assert.AreEqual(expA.Int("duplicatesRemoved", -1), healRes.DuplicatesRemoved);
                Assert.AreEqual(expA.Int("missingPruned", -1), healRes.MissingPruned);
                Assert.AreEqual(expA.Int("pinsSynced", -1), healRes.PinsSynced);
                Assert.AreEqual(expA.Int("reorderedPacks", -1), healRes.ReorderedPacks);

                var afterPlan = TacSimPackDependencyDagModel.PlanReleaseWaves(ws.GetAllFiles(), catPacks);
                Assert.AreEqual(expA.Int("waveCount", -1), afterPlan.WaveCount);
                Assert.AreEqual(expA.Int("maxParallelism", -1), afterPlan.MaxParallelism);
                AssertStrList(expA["wave0"], afterPlan.Waves[0].PackIds);
                AssertStrList(expA["wave1"], afterPlan.Waves[1].PackIds);
                AssertStrList(expA["wave2"], afterPlan.Waves[2].PackIds);
                AssertStrList(expA["criticalPath"], afterPlan.CriticalPath);
                Assert.AreEqual(expA.Int("blockedPackCount", -1), afterPlan.BlockedPackIds.Count);
                Assert.AreEqual(expA.Int("diamondConflictCount", -1), afterPlan.DiamondConflicts.Count);
                Assert.AreEqual(expA.Int("cycleBackEdgeCount", -1), afterPlan.CycleBackEdges.Count);
                Assert.AreEqual(expA.Int("unsortedRequiresCount", -1), afterPlan.UnsortedRequiresPackIds.Count);
                Assert.AreEqual(expA.Int("releaseReadinessScore", -1), afterPlan.ReleaseReadinessScore);
                Assert.AreEqual(expA.Str("releaseReadinessGrade", ""), afterPlan.ReleaseReadinessGrade);

                TacSimPackDependencyDagModel.HealReleaseGraph(ws, catPacks, out var healRes2, true);
                Assert.AreEqual(expA.Bool("secondRunHealed", true), healRes2.Healed);
            }

            // Unit Directional Survivability Profile & 1-Click Vulnerability Integrity Healer (engine #71)
            {
                var uvSec = fx["unitSurvivabilityAndVulnerabilityHealer"];
                var brokenIfvDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.broken_ifv"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.unit.broken_ifv"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Broken IFV"",
                                ""class"": ""armour"",
                                ""sections"": [
                                    { ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 300 }, { ""id"": ""left"", ""armor"": 200 }, { ""id"": ""right"", ""armor"": 200 }, { ""id"": ""rear"", ""armor"": 120 }, { ""id"": ""top"", ""armor"": 80 }], ""internals"": 200, ""consequences"": [] },
                                    { ""id"": ""turret"", ""facets"": [{ ""id"": ""front"", ""armor"": 260 }, { ""id"": ""left"", ""armor"": 180 }, { ""id"": ""right"", ""armor"": 180 }, { ""id"": ""rear"", ""armor"": 100 }, { ""id"": ""top"", ""armor"": 80 }], ""internals"": 140, ""consequences"": [{ ""kind"": ""remove_weapons"", ""section"": ""ghost_turret"" }] },
                                    { ""id"": ""left_track"", ""facets"": [{ ""id"": ""left"", ""armor"": 100 }], ""internals"": 80, ""consequences"": [{ ""kind"": ""disable_motion_when_all_of"", ""sections"": [""left_track"", ""missing_track""] }] },
                                    { ""id"": ""right_track"", ""facets"": [{ ""id"": ""right"", ""armor"": 100 }], ""internals"": 80, ""consequences"": [{ ""kind"": ""disable_motion_when_all_of"", ""sections"": [""left_track"", ""right_track""] }] },
                                    { ""id"": ""engine"", ""facets"": [], ""internals"": 100, ""consequences"": [{ ""kind"": ""disable_motion"" }], ""struck_through"": { ""section"": ""hull"", ""facet"": ""bad_facet"" } }
                                ],
                                ""components"": [],
                                ""facets"": [
                                    { ""band"": ""front"", ""sections"": [{ ""section"": ""hull"", ""weight"": 60 }, { ""section"": ""turret"", ""weight"": 60 }, { ""section"": ""phantom"", ""weight"": 20 }] },
                                    { ""band"": ""left"", ""sections"": [{ ""section"": ""hull"", ""weight"": 40 }, { ""section"": ""left_track"", ""weight"": 30 }, { ""section"": ""turret"", ""weight"": 30 }] },
                                    { ""band"": ""rear"", ""sections"": [{ ""section"": ""hull"", ""weight"": 50 }, { ""section"": ""engine"", ""weight"": 50 }] }
                                ],
                                ""silhouettes"": [
                                    { ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240 },
                                    { ""band"": ""left"", ""width_cm"": 650, ""height_cm"": 240 },
                                    { ""band"": ""right"", ""width_cm"": 650, ""height_cm"": 240 },
                                    { ""band"": ""rear"", ""width_cm"": 350, ""height_cm"": 240 },
                                    { ""band"": ""top"", ""width_cm"": 650, ""height_cm"": 350 }
                                ]
                            }
                        }
                    }
                }");

                var uvBefore = TacSimUnitVulnerabilityModel.AnalyzeSurvivabilityProfile(brokenIfvDoc);
                var expB = uvSec["beforeHeal"];
                Assert.AreEqual(expB.Int("presentStandardBandCount", -1), uvBefore.PresentStandardBandCount);
                var missArr = expB["missingStandardBands"].AsArray();
                Assert.AreEqual(missArr.Count, uvBefore.MissingStandardBands.Count);
                for (int i = 0; i < missArr.Count; i++)
                    Assert.AreEqual(missArr[i].AsString(""), uvBefore.MissingStandardBands[i]);
                Assert.AreEqual(expB.Int("unnormalizedBandCount", -1), uvBefore.UnnormalizedBandCount);
                Assert.AreEqual(expB.Int("brokenRefCount", -1), uvBefore.BrokenRefCount);
                Assert.AreEqual(expB.Int("zeroArmorExposureCount", -1), uvBefore.ZeroArmorExposureCount);
                Assert.AreEqual(expB.Bool("hasKillCondition", true), uvBefore.HasKillCondition);
                Assert.AreEqual(expB.Double("bilateralLeftRightDeltaArmor", -1), uvBefore.BilateralLeftRightDeltaArmor, 0.01);
                Assert.AreEqual(expB.Double("avgWeightedEffectiveArmor", -1), uvBefore.AvgWeightedEffectiveArmor, 0.01);
                Assert.AreEqual(expB.Double("avgWeightedEffectiveHp", -1), uvBefore.AvgWeightedEffectiveHp, 0.01);
                Assert.AreEqual(expB.Int("integrityErrorCount", -1), uvBefore.IntegrityErrorCount);
                Assert.AreEqual(expB.Int("integrityWarningCount", -1), uvBefore.IntegrityWarningCount);
                Assert.AreEqual(expB.Int("survivabilityScore", -1), uvBefore.SurvivabilityScore);
                Assert.AreEqual(expB.Str("survivabilityGrade", ""), uvBefore.SurvivabilityGrade);

                var uvHealedDoc = TacSimUnitVulnerabilityModel.HealVulnerabilityIntegrity(brokenIfvDoc, out var uvHeal);
                var expA = uvSec["afterHeal"];
                Assert.IsTrue(uvHeal.Healed);
                Assert.AreEqual(expA.Int("struckThroughFixed", -1), uvHeal.StruckThroughFixed);
                Assert.AreEqual(expA.Int("consequencesFixed", -1), uvHeal.ConsequencesFixed);
                Assert.AreEqual(expA.Int("killConditionAdded", -1), uvHeal.KillConditionAdded);
                Assert.AreEqual(expA.Int("unknownFacetRefsRemoved", -1), uvHeal.UnknownFacetRefsRemoved);
                Assert.AreEqual(expA.Int("missingBandsAdded", -1), uvHeal.MissingBandsAdded);
                Assert.AreEqual(expA.Int("bandsNormalized", -1), uvHeal.BandsNormalized);
                Assert.AreEqual(expA.Int("totalFixes", -1), uvHeal.TotalFixes);

                var uvAfter = TacSimUnitVulnerabilityModel.AnalyzeSurvivabilityProfile(uvHealedDoc);
                Assert.AreEqual(expA.Int("presentStandardBandCount", -1), uvAfter.PresentStandardBandCount);
                Assert.AreEqual(expA.Int("brokenRefCount", -1), uvAfter.BrokenRefCount);
                Assert.AreEqual(expA.Int("unnormalizedBandCount", -1), uvAfter.UnnormalizedBandCount);
                Assert.AreEqual(expA.Int("zeroArmorExposureCount", -1), uvAfter.ZeroArmorExposureCount);
                Assert.AreEqual(expA.Bool("hasKillCondition", false), uvAfter.HasKillCondition);
                Assert.AreEqual(expA.Double("bilateralLeftRightDeltaArmor", -1), uvAfter.BilateralLeftRightDeltaArmor, 0.01);
                Assert.AreEqual(expA.Double("avgWeightedEffectiveArmor", -1), uvAfter.AvgWeightedEffectiveArmor, 0.01);
                Assert.AreEqual(expA.Double("avgWeightedEffectiveHp", -1), uvAfter.AvgWeightedEffectiveHp, 0.01);
                Assert.AreEqual(expA.Double("maxCatastrophicExposurePct", -1), uvAfter.MaxCatastrophicExposurePct, 0.01);
                Assert.AreEqual(expA.Str("highestRiskBand", ""), uvAfter.HighestRiskBand);
                Assert.AreEqual(expA.Int("survivabilityScore", -1), uvAfter.SurvivabilityScore);
                Assert.AreEqual(expA.Str("survivabilityGrade", ""), uvAfter.SurvivabilityGrade);

                TacSimUnitVulnerabilityModel.HealVulnerabilityIntegrity(uvHealedDoc, out var uvHeal2);
                Assert.AreEqual(expA.Bool("secondRunHealed", true), uvHeal2.Healed);
            }

            // Quest Pack Campaign Readiness Auditor & 1-Click Prerequisite Cycle/Ref Healer (engine #72)
            {
                var qpSec = fx["questPackCampaignReadinessAndHealer"];
                string qpPackId = qpSec.Str("packId", "tacsim.quests.golden_ops");
                var qpCat = ContentStudioCatalog.Empty();
                var qpSt = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
                var qpRm = new StudioRoomEntry { Id = "room.c05_registry", Name = "Registry Desk" };
                qpRm.Details.Add("registry board");
                qpSt.Rooms.Add(qpRm);
                qpCat.Stations.Add(qpSt);
                var qpN1 = new StudioNpcCatalogEntry { EntryId = "npc.oduya", Name = "Oduya" };
                qpN1.Interfaces.Add("quest");
                var qpN2 = new StudioNpcCatalogEntry { EntryId = "npc.sien", Name = "Sien" };
                qpN2.Interfaces.Add("quest");
                qpCat.Npcs.Add(qpN1);
                qpCat.Npcs.Add(qpN2);
                qpCat.Goods.Add(new StudioGoodEntry { Id = "metals", Label = "Metals", ReferenceMajor = 200 });
                qpCat.Goods.Add(new StudioGoodEntry { Id = "propellant", Label = "Propellant", ReferenceMajor = 45 });
                qpCat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray_p", Label = "Dray-P", IsShip = true });

                string longComp = new string('x', 530);
                var dirtyQuestDoc = JsonNode.Parse($@"{{
                    ""manifest"": {{ ""id"": ""{qpPackId}"", ""version"": 1, ""kind"": ""campaign_seed"" }},
                    ""entries"": {{
                        ""quest.alpha"": {{
                            ""kind"": ""quest"",
                            ""def"": {{
                                ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""prerequisite"": {{ ""completed"": {{ ""quest"": ""{qpPackId}/quest.beta"" }} }},
                                ""title"": ""Alpha"", ""destination"": ""ceres"",
                                ""introduction"": ""Inspect the board."", ""completion"": ""{longComp}"",
                                ""checkpoints"": [{{
                                    ""id"": ""step_1"", ""title"": ""Observe"",
                                    ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.deleted"",
                                    ""detail"": """", ""instructions"": ""Look closely."",
                                    ""objective"": {{ ""kind"": ""observation"" }}
                                }}]
                            }}
                        }},
                        ""quest.beta"": {{
                            ""kind"": ""quest"",
                            ""def"": {{
                                ""npc"": ""npc.ghost"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""prerequisite"": {{ ""completed"": {{ ""quest"": ""quest.alpha"" }} }},
                                ""title"": ""Beta"", ""destination"": ""ceres"",
                                ""introduction"": ""Deliver metals."", ""completion"": ""Done."",
                                ""checkpoints"": [{{
                                    ""id"": ""step_1"", ""title"": ""Deliver"",
                                    ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"",
                                    ""instructions"": ""Haul freight."",
                                    ""objective"": {{ ""kind"": ""trade"", ""origin"": ""ceres"", ""destination"": ""ceres"", ""commodity"": ""unobtanium"", ""quantity"": 0 }}
                                }}]
                            }}
                        }},
                        ""quest.gamma"": {{
                            ""kind"": ""quest"",
                            ""def"": {{
                                ""npc"": ""npc.oduya"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""prerequisite"": {{ ""completed"": {{ ""quest"": ""{qpPackId}/quest.missing"" }} }},
                                ""title"": ""Gamma"", ""destination"": ""ceres"",
                                ""introduction"": ""Refit hull."", ""completion"": ""Refit done."",
                                ""checkpoints"": [{{
                                    ""id"": ""step_1"", ""title"": ""Refit"",
                                    ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"",
                                    ""instructions"": ""Upgrade ship."",
                                    ""objective"": {{ ""kind"": ""ship_refit"", ""unit"": ""tacsim.unit.missing_hull"" }}
                                }}]
                            }}
                        }},
                        ""quest.delta"": {{
                            ""kind"": ""quest"",
                            ""def"": {{
                                ""npc"": ""npc.sien"", ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""prerequisite"": ""open"",
                                ""title"": ""Delta"", ""destination"": ""ceres"",
                                ""introduction"": ""Talk to Oduya."", ""completion"": ""Reported."",
                                ""checkpoints"": [{{
                                    ""id"": ""step_1"", ""title"": ""Meet"",
                                    ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c05_registry"",
                                    ""instructions"": ""Speak with Oduya."",
                                    ""objective"": {{ ""kind"": ""contact"", ""npc_pack"": ""neighborhood.ceres_freeport"", ""npc"": ""npc.oduya"" }}
                                }}]
                            }}
                        }}
                    }}
                }}");

                void AssertStrList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var qpBefore = TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(
                    TacSimContentStudioModel.ExtractQuestModels(dirtyQuestDoc), qpCat, qpPackId);
                var expB = qpSec["beforeHeal"];
                Assert.AreEqual(expB.Int("questCount", -1), qpBefore.QuestCount);
                Assert.AreEqual(expB.Int("rootQuestCount", -1), qpBefore.RootQuestCount);
                Assert.AreEqual(expB.Int("chainedQuestCount", -1), qpBefore.ChainedQuestCount);
                Assert.AreEqual(expB.Int("choiceQuestCount", -1), qpBefore.ChoiceQuestCount);
                Assert.AreEqual(expB.Int("totalCheckpoints", -1), qpBefore.TotalCheckpoints);
                Assert.AreEqual(expB.Double("avgCheckpointsPerQuest", -1), qpBefore.AvgCheckpointsPerQuest, 0.01);
                AssertStrList(expB["distinctObjectiveKinds"], qpBefore.DistinctObjectiveKinds);
                AssertStrList(expB["cycleQuestIds"], qpBefore.CycleQuestIds);
                Assert.AreEqual(expB.Int("missingPrereqCount", -1), qpBefore.MissingPrereqCount);
                Assert.AreEqual(expB.Int("unqualifiedPrereqCount", -1), qpBefore.UnqualifiedPrereqCount);
                Assert.AreEqual(expB.Int("brokenRefCount", -1), qpBefore.BrokenRefCount);
                Assert.AreEqual(expB.Int("byteOverflowCount", -1), qpBefore.ByteOverflowCount);
                Assert.AreEqual(expB.Int("errorCount", -1), qpBefore.Audit.ErrorCount);
                Assert.AreEqual(expB.Int("campaignReadinessScore", -1), qpBefore.CampaignReadinessScore);
                Assert.AreEqual(expB.Str("campaignReadinessGrade", ""), qpBefore.CampaignReadinessGrade);

                var qpHealedDoc = TacSimQuestIntegrityModel.HealPackIntegrity(dirtyQuestDoc, qpCat, qpPackId, out var qpHeal);
                var expA = qpSec["afterHeal"];
                Assert.IsTrue(qpHeal.Healed);
                Assert.AreEqual(expA.Int("questsTouched", -1), qpHeal.QuestsTouched);
                Assert.AreEqual(expA.Int("structuralFixes", -1), qpHeal.StructuralFixes);
                Assert.AreEqual(expA.Int("refsRepaired", -1), qpHeal.RefsRepaired);
                Assert.AreEqual(expA.Int("proseClamped", -1), qpHeal.ProseClamped);
                Assert.AreEqual(expA.Int("prereqsRepaired", -1), qpHeal.PrereqsRepaired);
                Assert.AreEqual(expA.Int("cyclesBroken", -1), qpHeal.CyclesBroken);
                Assert.AreEqual(expA.Int("giversRebalanced", -1), qpHeal.GiversRebalanced);
                Assert.AreEqual(expA.Int("totalFixes", -1), qpHeal.TotalFixes);

                var qpAfter = TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(
                    TacSimContentStudioModel.ExtractQuestModels(qpHealedDoc), qpCat, qpPackId);
                Assert.AreEqual(expA.Int("rootQuestCount", -1), qpAfter.RootQuestCount);
                Assert.AreEqual(expA.Int("chainedQuestCount", -1), qpAfter.ChainedQuestCount);
                Assert.AreEqual(expA.Int("errorCount", -1), qpAfter.Audit.ErrorCount);
                Assert.AreEqual(expA.Int("warningCount", -1), qpAfter.Audit.WarningCount);
                Assert.AreEqual(expA.Int("campaignReadinessScore", -1), qpAfter.CampaignReadinessScore);
                Assert.AreEqual(expA.Str("campaignReadinessGrade", ""), qpAfter.CampaignReadinessGrade);

                TacSimQuestIntegrityModel.HealPackIntegrity(qpHealedDoc, qpCat, qpPackId, out var qpHeal2);
                Assert.AreEqual(expA.Bool("secondRunHealed", true), qpHeal2.Healed);
            }

            // Unit Combat Hardpoint Loadout Readiness Auditor & 1-Click Optimizer/Healer (engine #73)
            {
                var hpSec = fx["unitHardpointLoadoutOptimizer"];
                var dirtyLaserTank = JsonNode.Parse(@"{
                    ""manifest"": {
                        ""id"": ""tacsim.pack.golden_laser_tank"",
                        ""version"": 1,
                        ""kind"": ""rules_definition"",
                        ""requires"": [{ ""id"": ""tacsim.pack.missile_lr"", ""version"": 1 }]
                    },
                    ""entries"": {
                        ""tacsim.unit.golden_laser_tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Golden Laser Tank"",
                                ""class"": ""armour"",
                                ""sections"": [
                                    { ""id"": ""hull"", ""internals"": 200, ""facets"": [] },
                                    { ""id"": ""turret"", ""internals"": 150, ""facets"": [] }
                                ],
                                ""components"": [
                                    { ""id"": ""main_beam"", ""section"": ""turret"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                    { ""id"": ""main_beam"", ""section"": ""ghost_pod"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                    { ""id"": ""aux_core"", ""section"": ""hull"", ""role"": { ""kind"": ""core"", ""core"": """" } },
                                    { ""id"": ""ecm_suite"", ""section"": ""hull"", ""role"": { ""kind"": ""sensor"", ""sensor"": ""tacsim.sensor.ecm_mk1"" } }
                                ]
                            }
                        }
                    }
                }");

                var hpBefore = TacSimUnitHardpointAuditModel.AnalyzeLoadoutReadiness(dirtyLaserTank);
                var hpExpB = hpSec["beforeHeal"];
                Assert.AreEqual(hpExpB.Int("componentCount", -1), hpBefore.ComponentCount);
                Assert.AreEqual(hpExpB.Int("duplicateIdCount", -1), hpBefore.DuplicateIdCount);
                Assert.AreEqual(hpExpB.Int("orphanSectionCount", -1), hpBefore.OrphanSectionCount);
                Assert.AreEqual(hpExpB.Int("emptyRefCount", -1), hpBefore.EmptyRefCount);
                Assert.AreEqual(hpExpB.Double("totalHeatPerS", -1), hpBefore.Audit.TotalHeatPerS, 0.01);
                Assert.AreEqual(hpExpB.Long("salvoHeat", -1L), hpBefore.Audit.SalvoHeat);
                Assert.AreEqual(hpExpB.Double("sustainedThermalMarginPerS", -999), hpBefore.SustainedThermalMarginPerS, 0.01);
                Assert.AreEqual(hpExpB.Long("recommendedHeatMax", -1L), hpBefore.RecommendedHeatMax);
                Assert.AreEqual(hpExpB.Long("recommendedDissipationPerS", -1L), hpBefore.RecommendedDissipationPerS);
                Assert.AreEqual(hpExpB.Double("sensorSightCoveragePct", -1), hpBefore.SensorSightCoveragePct, 0.01);
                Assert.AreEqual(hpExpB.Str("ewProtectionTier", ""), hpBefore.EwProtectionTier);
                Assert.AreEqual(hpExpB.Int("missingRequiresCount", -1), hpBefore.Audit.MissingRequires.Count);
                Assert.AreEqual(hpExpB.Int("unusedRequiresCount", -1), hpBefore.Audit.UnusedRequires.Count);
                Assert.AreEqual(hpExpB.Int("loadoutReadinessScore", -1), hpBefore.LoadoutReadinessScore);
                Assert.AreEqual(hpExpB.Str("loadoutReadinessGrade", ""), hpBefore.LoadoutReadinessGrade);

                var hpHealedDoc = TacSimUnitHardpointAuditModel.HealLoadout(dirtyLaserTank, out var hpHeal);
                var hpExpA = hpSec["afterHeal"];
                Assert.IsTrue(hpHeal.Healed);
                Assert.AreEqual(hpExpA.Int("idsFixed", -1), hpHeal.IdsFixed);
                Assert.AreEqual(hpExpA.Int("sectionsRebound", -1), hpHeal.SectionsRebound);
                Assert.AreEqual(hpExpA.Int("emptyRefsFixed", -1), hpHeal.EmptyRefsFixed);
                Assert.AreEqual(hpExpA.Int("essentialsAdded", -1), hpHeal.EssentialsAdded);
                Assert.AreEqual(hpExpA.Bool("thermalSinkTuned", false), hpHeal.ThermalSinkTuned);
                Assert.AreEqual(hpExpA.Int("requiresAdded", -1), hpHeal.RequiresAdded);
                Assert.AreEqual(hpExpA.Int("requiresRemoved", -1), hpHeal.RequiresRemoved);
                Assert.AreEqual(hpExpA.Int("totalFixes", -1), hpHeal.TotalFixes);

                var hpAfter = TacSimUnitHardpointAuditModel.AnalyzeLoadoutReadiness(hpHealedDoc);
                Assert.AreEqual(hpExpA.Int("componentCountAfter", -1), hpAfter.ComponentCount);
                Assert.AreEqual(hpExpA.Long("heatMaxAfter", -1L), hpAfter.Audit.HeatMax);
                Assert.AreEqual(hpExpA.Long("heatDissipationPerSAfter", -1L), hpAfter.Audit.HeatDissipationPerS);
                Assert.AreEqual(hpExpA.Double("sustainedThermalMarginPerSAfter", -999), hpAfter.SustainedThermalMarginPerS, 0.01);
                Assert.AreEqual(hpExpA.Int("sustainableDutyPctAfter", -1), hpAfter.Audit.SustainableDutyPct);
                Assert.AreEqual(hpExpA.Double("sensorSightCoveragePctAfter", -1), hpAfter.SensorSightCoveragePct, 0.01);
                Assert.AreEqual(hpExpA.Int("errorCountAfter", -1), hpAfter.Audit.ErrorCount);
                Assert.AreEqual(hpExpA.Int("warningCountAfter", -1), hpAfter.Audit.WarningCount);
                Assert.AreEqual(hpExpA.Int("loadoutReadinessScoreAfter", -1), hpAfter.LoadoutReadinessScore);
                Assert.AreEqual(hpExpA.Str("loadoutReadinessGradeAfter", ""), hpAfter.LoadoutReadinessGrade);

                TacSimUnitHardpointAuditModel.HealLoadout(hpHealedDoc, out var hpHeal2);
                Assert.AreEqual(hpExpA.Bool("secondRunHealed", true), hpHeal2.Healed);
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
                Assert.AreEqual(rcExpB.Str("readinessGrade", ""), rcBefore.ReadinessGrade);

                var rcHealedDef = TacSimRelayCoverageAuditModel.HealCoverageDef(dirtyRelayDef, rcStations, out var rcHeal);
                var rcExpA = rcSec["afterHeal"];
                Assert.IsTrue(rcHeal.Healed);
                Assert.AreEqual(rcExpA.Int("orphanPlacesRepaired", -1), rcHeal.OrphanPlacesRepaired);
                Assert.AreEqual(rcExpA.Int("hostPlacesAdded", -1), rcHeal.HostPlacesAdded);
                Assert.AreEqual(rcExpA.Int("orphansRemoved", -1), rcHeal.OrphansRemoved);
                Assert.AreEqual(rcExpA.Int("duplicatesRemoved", -1), rcHeal.DuplicatesRemoved);
                Assert.AreEqual(rcExpA.Int("splitConflictsResolved", -1), rcHeal.SplitConflictsResolved);
                Assert.AreEqual(rcExpA.Int("deadZonesFilled", -1), rcHeal.DeadZonesFilled);
                Assert.AreEqual(rcExpA.Int("emptyOrMalformedRemoved", -1), rcHeal.EmptyOrMalformedRemoved);
                Assert.AreEqual(rcExpA.Int("totalFixes", -1), rcHeal.TotalFixes);
                Assert.AreEqual(rcExpA.Str("ceresPlaceEntryAfter", ""), rcHealedDef["nodes"]["ceres"]["place"].Str("entry", ""));
                Assert.AreEqual(rcExpA.Int("ceresCoverageCountAfter", -1), rcHealedDef["nodes"]["ceres"]["coverage"].AsArray().Count);
                Assert.AreEqual(rcExpA.Int("malapertCoverageCountAfter", -1), rcHealedDef["nodes"]["malapert"]["coverage"].AsArray().Count);

                var rcAfter = TacSimRelayCoverageAuditModel.AnalyzeReadiness(rcHealedDef, rcStations);
                Assert.AreEqual(rcExpA.Int("coveredStationCountAfter", -1), rcAfter.CoveredStationCount);
                AssertRcList(rcExpA["darkStationPackIdsAfter"], rcAfter.DarkStationPackIds);
                Assert.AreEqual(rcExpA.Double("roomCoveragePctAfter", -1), rcAfter.RoomCoveragePct, 0.01);
                Assert.AreEqual(rcExpA.Int("orphanPlaceNodeCountAfter", -1), rcAfter.OrphanPlaceNodeIds.Count);
                Assert.AreEqual(rcExpA.Int("multiNodeStationCountAfter", -1), rcAfter.MultiNodeStationPackIds.Count);
                Assert.AreEqual(rcExpA.Int("errorCountAfter", -1), rcAfter.Audit.ErrorCount);
                Assert.AreEqual(rcExpA.Int("warningCountAfter", -1), rcAfter.Audit.WarningCount);
                Assert.AreEqual(rcExpA.Int("readinessScoreAfter", -1), rcAfter.ReadinessScore);
                Assert.AreEqual(rcExpA.Str("readinessGradeAfter", ""), rcAfter.ReadinessGrade);

                TacSimRelayCoverageAuditModel.HealCoverageDef(rcHealedDef, rcStations, out var rcHeal2);
                Assert.AreEqual(rcExpA.Bool("secondRunHealed", true), rcHeal2.Healed);
            }

            // Station Detail Richness Readiness Auditor & 1-Click Polish Healer (engine #75)
            {
                var sdSec = fx["stationDetailRichnessAndPolishHealer"];
                string sdBoilerplate = "Heavy riveted steel bulkhead plate worn smooth by freight handlers.";
                string sdLongManual = new string('m', 8220);
                var dirtyDetailStation = JsonNode.Parse($@"{{
                    ""manifest"": {{ ""id"": ""neighborhood.detail_golden"", ""version"": 1, ""kind"": ""neighborhood"" }},
                    ""entries"": {{
                        ""structure.hub"": {{
                            ""kind"": ""structure"",
                            ""def"": {{
                                ""name"": ""Detail Hub"",
                                ""floors"": [{{ ""index"": 0, ""name"": ""Main Deck"", ""z_offset_m"": 0, ""height_m"": 4.5 }}]
                            }}
                        }},
                        ""room.a_dock"": {{
                            ""kind"": ""room"",
                            ""def"": {{
                                ""name"": ""Berth Alpha"",
                                ""kind"": ""docking"",
                                ""short_desc"": """",
                                ""desc"": """",
                                ""surface"": {{ ""floor"": [""structure.hub"", 0] }},
                                ""footprint"": {{ ""rect"": [[0, 0], [20, 20]] }},
                                ""details"": {{}}
                            }}
                        }},
                        ""room.b_concourse"": {{
                            ""kind"": ""room"",
                            ""def"": {{
                                ""name"": ""Central Concourse"",
                                ""kind"": ""exchange"",
                                ""short_desc"": ""Main gallery"",
                                ""desc"": ""Riveted trade concourse linking docks and shops."",
                                ""surface"": {{ ""floor"": [""structure.hub"", 0] }},
                                ""footprint"": {{ ""rect"": [[20, 0], [40, 20]] }},
                                ""details"": {{
                                    ""   "": ""Blank keyword entry."",
                                    ""beacon"": ""Dim lamp"",
                                    ""plaque"": ""{sdBoilerplate}"",
                                    ""sign"": ""{sdBoilerplate}""
                                }}
                            }}
                        }},
                        ""room.c_ops"": {{
                            ""kind"": ""room"",
                            ""def"": {{
                                ""name"": ""Ops Annex"",
                                ""kind"": ""ops"",
                                ""short_desc"": ""Control annex"",
                                ""desc"": ""Compact telemetry gallery overseeing berth traffic."",
                                ""surface"": {{ ""floor"": [""structure.hub"", 0] }},
                                ""footprint"": {{ ""rect"": [[40, 0], [60, 20]] }},
                                ""details"": {{
                                    ""console"": ""{sdBoilerplate}"",
                                    ""manual"": ""{sdLongManual}""
                                }}
                            }}
                        }},
                        ""item.stall"": {{
                            ""kind"": ""item"",
                            ""def"": {{
                                ""name"": ""Cargo Desk"",
                                ""desc"": ""Trade desk"",
                                ""room"": ""room.a_dock""
                            }}
                        }}
                    }}
                }}");

                var sdBpBefore = TacSimStationLayoutModel.ParseBlueprint(dirtyDetailStation);
                var sdBefore = TacSimStationDetailAuditModel.AnalyzeReadiness(sdBpBefore);
                var sdExpB = sdSec["beforeHeal"];
                Assert.AreEqual(sdExpB.Int("totalRooms", -1), sdBefore.Audit.TotalRooms);
                Assert.AreEqual(sdExpB.Int("richRoomCount", -1), sdBefore.RichRoomCount);
                Assert.AreEqual(sdExpB.Int("standardRoomCount", -1), sdBefore.StandardRoomCount);
                Assert.AreEqual(sdExpB.Int("sparseRoomCount", -1), sdBefore.SparseRoomCount);
                Assert.AreEqual(sdExpB.Int("emptyRoomCount", -1), sdBefore.EmptyRoomCount);
                Assert.AreEqual(sdExpB.Int("totalDetails", -1), sdBefore.Audit.TotalDetails);
                Assert.AreEqual(sdExpB.Int("coveragePct", -1), sdBefore.Audit.CoveragePct);
                Assert.AreEqual(sdExpB.Int("missingRoomProseCount", -1), sdBefore.MissingRoomProseCount);
                Assert.AreEqual(sdExpB.Int("emptyKeywordCount", -1), sdBefore.EmptyKeywordCount);
                Assert.AreEqual(sdExpB.Int("overflowDetailCount", -1), sdBefore.OverflowDetailCount);
                Assert.AreEqual(sdExpB.Int("shortProseCount", -1), sdBefore.ShortProseCount);
                Assert.AreEqual(sdExpB.Int("intraRoomDuplicateCount", -1), sdBefore.IntraRoomDuplicateCount);
                Assert.AreEqual(sdExpB.Int("storefrontDetailGapCount", -1), sdBefore.StorefrontDetailGapCount);
                Assert.AreEqual(sdExpB.Int("crossRoomDuplicateCount", -1), sdBefore.CrossRoomDuplicateCount);
                var sdDupArr = sdExpB["crossRoomDuplicateRoomIds"].AsArray();
                Assert.AreEqual(sdDupArr.Count, sdBefore.CrossRoomDuplicateRoomIds.Count);
                for (int i = 0; i < sdDupArr.Count; i++)
                    Assert.AreEqual(sdDupArr[i].AsString(""), sdBefore.CrossRoomDuplicateRoomIds[i]);
                Assert.AreEqual(sdExpB.Int("uniqueDetailProseCount", -1), sdBefore.UniqueDetailProseCount);
                Assert.AreEqual(sdExpB.Double("uniquenessPct", -1), sdBefore.UniquenessPct, 0.01);
                Assert.AreEqual(sdExpB.Int("readinessScore", -1), sdBefore.ReadinessScore);
                Assert.AreEqual(sdExpB.Str("readinessGrade", ""), sdBefore.ReadinessGrade);

                var sdHealedDoc = TacSimStationDetailAuditModel.HealDetails(dirtyDetailStation, sdBpBefore, out var sdHeal);
                var sdExpA = sdSec["afterHeal"];
                Assert.IsTrue(sdHeal.Healed);
                Assert.AreEqual(sdExpA.Int("roomsTouched", -1), sdHeal.RoomsTouched);
                Assert.AreEqual(sdExpA.Int("roomProseFilled", -1), sdHeal.RoomProseFilled);
                Assert.AreEqual(sdExpA.Int("blankKeywordsDropped", -1), sdHeal.BlankKeywordsDropped);
                Assert.AreEqual(sdExpA.Int("shortDetailsExpanded", -1), sdHeal.ShortDetailsExpanded);
                Assert.AreEqual(sdExpA.Int("longDetailsClamped", -1), sdHeal.LongDetailsClamped);
                Assert.AreEqual(sdExpA.Int("duplicatesDifferentiated", -1), sdHeal.DuplicatesDifferentiated);
                Assert.AreEqual(sdExpA.Int("emptyRoomsSeeded", -1), sdHeal.EmptyRoomsSeeded);
                Assert.AreEqual(sdExpA.Int("detailsAdded", -1), sdHeal.DetailsAdded);
                Assert.AreEqual(sdExpA.Int("totalFixes", -1), sdHeal.TotalFixes);

                var sdBpAfter = TacSimStationLayoutModel.ParseBlueprint(sdHealedDoc);
                var sdAfter = TacSimStationDetailAuditModel.AnalyzeReadiness(sdBpAfter);
                Assert.AreEqual(sdExpA.Int("totalDetailsAfter", -1), sdAfter.Audit.TotalDetails);
                Assert.AreEqual(sdExpA.Int("coveragePctAfter", -1), sdAfter.Audit.CoveragePct);
                Assert.AreEqual(sdExpA.Double("uniquenessPctAfter", -1), sdAfter.UniquenessPct, 0.01);
                Assert.AreEqual(sdExpA.Int("emptyRoomCountAfter", -1), sdAfter.EmptyRoomCount);
                Assert.AreEqual(sdExpA.Int("findingCountAfter", -1), sdAfter.Audit.Findings.Count);
                Assert.AreEqual(sdExpA.Int("crossRoomDuplicateCountAfter", -1), sdAfter.CrossRoomDuplicateCount);
                string manualAfter = sdHealedDoc["entries"]["room.c_ops"]["def"]["details"].Str("manual", "");
                Assert.AreEqual(sdExpA.Int("manualBytesAfter", -1), System.Text.Encoding.UTF8.GetByteCount(manualAfter));
                Assert.AreEqual(sdExpA.Int("readinessScoreAfter", -1), sdAfter.ReadinessScore);
                Assert.AreEqual(sdExpA.Str("readinessGradeAfter", ""), sdAfter.ReadinessGrade);

                TacSimStationDetailAuditModel.HealDetails(sdHealedDoc, sdBpAfter, out var sdHeal2);
                Assert.AreEqual(sdExpA.Bool("secondRunHealed", true), sdHeal2.Healed);
            }

            // Ship Interior Resilience Profiler & 1-Click Full Interior/Bay/Store/Payload Healer (engine #76)
            {
                var siSec = fx["shipInteriorResilienceAndFullHealer"];
                var dirtyFreighterDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.golden_freighter"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.unit.golden_freighter"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Golden Freighter"",
                                ""class"": ""hauler"",
                                ""sections"": [{ ""id"": ""hull"", ""internals"": 400, ""facets"": [] }],
                                ""components"": [],
                                ""logistics"": {
                                    ""dry_mass_t"": 240,
                                    ""berths"": 4,
                                    ""occupant_allowance_kg"": 100,
                                    ""payload_ceiling_kg"": 80000,
                                    ""stowage"": {
                                        ""cargo"": { ""limits"": { ""si.mass_kg"": 85000 } },
                                        ""provisions"": { ""limits"": { ""si.mass_kg"": 480 } }
                                    }
                                },
                                ""interior"": {
                                    ""space"": ""airlock"",
                                    ""store"": ""bridge"",
                                    ""berths_slot"": { ""id"": ""berths"", ""maximum_items"": 2 },
                                    ""rooms"": [
                                        { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"" },
                                        { ""id"": ""corridor"", ""name"": ""Corridor"", ""kind"": ""walkable"" },
                                        { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"" },
                                        { ""id"": ""engine"", ""name"": ""Engineering"", ""kind"": ""walkable"" },
                                        { ""id"": ""bay_aft"", ""name"": ""Aft Bay"", ""kind"": ""bay"" },
                                        { ""id"": ""bay_side"", ""name"": ""Side Bay"", ""kind"": ""bay"" }
                                    ],
                                    ""exits"": [
                                        { ""from"": ""airlock"", ""to"": ""corridor"", ""names"": [""Corridor;c"", ""Airlock;a""] },
                                        { ""from"": ""corridor"", ""to"": ""bridge"", ""names"": [""Bridge;a"", ""Corridor;c""] }
                                    ],
                                    ""gauges"": {
                                        ""cargo"": [""corridor"", ""bay_aft""],
                                        ""ghost_fuel"": [""bridge""]
                                    },
                                    ""bays"": [
                                        {
                                            ""room"": ""bay_aft"",
                                            ""slot"": { ""id"": ""berths"", ""maximum_items"": 6 },
                                            ""egress"": { ""x_cm"": 12000, ""y_cm"": -15000, ""heading_mdeg"": -90000 }
                                        }
                                    ]
                                }
                            }
                        }
                    }
                }");

                void AssertSiList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var siBefore = TacSimShipInteriorAuditModel.AnalyzeResilience(dirtyFreighterDoc);
                var siExpB = siSec["beforeHeal"];
                Assert.AreEqual(siExpB.Int("walkableRoomCount", -1), siBefore.Audit.WalkableRoomCount);
                Assert.AreEqual(siExpB.Int("reachableWalkableCount", -1), siBefore.Audit.ReachableWalkableCount);
                Assert.AreEqual(siExpB.Int("maxHopsFromAirlock", -1), siBefore.MaxHopsFromAirlock);
                Assert.AreEqual(siExpB.Double("avgHopsFromAirlock", -1), siBefore.AvgHopsFromAirlock, 0.01);
                Assert.AreEqual(siExpB.Str("farthestRoomId", ""), siBefore.FarthestRoomId);
                AssertSiList(siExpB["chokePointRoomIds"], siBefore.ChokePointRoomIds);
                AssertSiList(siExpB["deadEndRoomIds"], siBefore.DeadEndRoomIds);
                Assert.AreEqual(siExpB.Int("storeRoomIssueCount", -1), siBefore.StoreRoomIssueCount);
                Assert.AreEqual(siExpB.Int("bayConfigIssueCount", -1), siBefore.BayConfigIssueCount);
                Assert.AreEqual(siExpB.Int("gaugeIssueCount", -1), siBefore.GaugeIssueCount);
                Assert.AreEqual(siExpB.Int("aliasCollisionCount", -1), siBefore.AliasCollisionCount);
                Assert.AreEqual(siExpB.Bool("payloadOverCeiling", false), siBefore.PayloadOverCeiling);
                Assert.AreEqual(siExpB.Int("errorCount", -1), siBefore.Audit.ErrorCount);
                Assert.AreEqual(siExpB.Int("warningCount", -1), siBefore.Audit.WarningCount);
                Assert.AreEqual(siExpB.Int("resilienceScore", -1), siBefore.ResilienceScore);
                Assert.AreEqual(siExpB.Str("resilienceGrade", ""), siBefore.ResilienceGrade);

                var siHealedDoc = TacSimShipInteriorAuditModel.HealInteriorFull(dirtyFreighterDoc, out var siHeal);
                var siExpA = siSec["afterHeal"];
                Assert.IsTrue(siHeal.Healed);
                Assert.AreEqual(siExpA.Int("baseFixes", -1), siHeal.BaseFixes);
                Assert.AreEqual(siExpA.Bool("payloadCeilingRaised", false), siHeal.PayloadCeilingRaised);
                Assert.AreEqual(siExpA.Int("storeRoomFixed", -1), siHeal.StoreRoomFixed);
                Assert.AreEqual(siExpA.Int("aliasesFixed", -1), siHeal.AliasesFixed);
                Assert.AreEqual(siExpA.Int("baysFixed", -1), siHeal.BaysFixed);
                Assert.AreEqual(siExpA.Int("totalFixes", -1), siHeal.TotalFixes);

                var siAfter = TacSimShipInteriorAuditModel.AnalyzeResilience(siHealedDoc);
                Assert.AreEqual(siExpA.Int("reachableWalkableCountAfter", -1), siAfter.Audit.ReachableWalkableCount);
                Assert.AreEqual(siExpA.Int("maxHopsFromAirlockAfter", -1), siAfter.MaxHopsFromAirlock);
                Assert.AreEqual(siExpA.Double("avgHopsFromAirlockAfter", -1), siAfter.AvgHopsFromAirlock, 0.01);
                Assert.AreEqual(siExpA.Str("farthestRoomIdAfter", ""), siAfter.FarthestRoomId);
                AssertSiList(siExpA["chokePointRoomIdsAfter"], siAfter.ChokePointRoomIds);
                AssertSiList(siExpA["deadEndRoomIdsAfter"], siAfter.DeadEndRoomIds);
                Assert.AreEqual(siExpA.Str("storeRoomIdAfter", ""), siAfter.Audit.StoreRoomId);
                Assert.AreEqual(siExpA.Double("payloadCeilingKgAfter", -1), siAfter.Audit.PayloadCeilingKg, 0.01);
                var healedBays = siHealedDoc["entries"]["tacsim.unit.golden_freighter"]["def"]["interior"]["bays"].AsArray();
                Assert.AreEqual(siExpA.Int("bayCountAfter", -1), healedBays.Count);
                Assert.AreEqual(siExpA.Int("bayAftHeadingAfter", -1), healedBays[0]["egress"].Int("heading_mdeg", -1));
                Assert.AreEqual(siExpA.Int("errorCountAfter", -1), siAfter.Audit.ErrorCount);
                Assert.AreEqual(siExpA.Int("warningCountAfter", -1), siAfter.Audit.WarningCount);
                Assert.AreEqual(siExpA.Int("resilienceScoreAfter", -1), siAfter.ResilienceScore);
                Assert.AreEqual(siExpA.Str("resilienceGradeAfter", ""), siAfter.ResilienceGrade);

                TacSimShipInteriorAuditModel.HealInteriorFull(siHealedDoc, out var siHeal2);
                Assert.AreEqual(siExpA.Bool("secondRunHealed", true), siHeal2.Healed);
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
                Assert.AreEqual(paExpB.Str("readinessGrade", ""), paBefore.ReadinessGrade);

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
                Assert.AreEqual(paExpA.Str("readinessGradeAfter", ""), paAfter.ReadinessGrade);

                TacSimStationPortBindingAuditModel.OptimizePortAccess(paOptDoc, paBpAfter, paCat, out var paOpt2);
                Assert.AreEqual(paExpA.Bool("secondRunOptimized", true), paOpt2.Optimized);
            }

            // Workspace PR Release-Prep Auditor & 1-Click Latched Version-Bump Cascade (engine #78)
            {
                var wpSec = fx["workspacePrReleasePrepAndVersionCascade"];
                var wpCatalog = new List<StudioPackSummary>
                {
                    new StudioPackSummary { Id = "neighborhood.ceres_freeport", RepoPath = "world/neighborhood.ceres_freeport.json", Version = 4 },
                    new StudioPackSummary { Id = "tacsim.cast.ceres_freeport", RepoPath = "cast/ceres_freeport.json", Version = 2 },
                };
                var wpFiles = new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = "neighborhood.ceres_freeport",
                        RepoPath = "world/neighborhood.ceres_freeport.json",
                        BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""requires"": [] }, ""entries"": { ""room.c01"": { ""kind"": ""room"", ""def"": { ""name"": ""Berth"" } }, ""room.c99_old"": { ""kind"": ""room"", ""def"": { ""name"": ""Old"" } } } }",
                        CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""digest"": ""olddigest"", ""requires"": [] }, ""entries"": { ""room.c01"": { ""kind"": ""room"", ""def"": { ""name"": ""Berth Gallery"" } } } }"),
                        IsChecked = true,
                        Digest = "olddigest",
                        LatchedVersion = 4,
                        PreserveHistorical = false,
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.cast.ceres_freeport",
                        RepoPath = "cast/ceres_freeport.json",
                        BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 2, ""requires"": [{ ""id"": ""neighborhood.ceres_freeport"", ""version"": 4 }] }, ""entries"": { ""npc.oduya"": { ""def"": { ""name"": ""Oduya"" } } } }",
                        CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 3, ""requires"": [{ ""id"": ""neighborhood.ceres_freeport"", ""version"": 4 }] }, ""entries"": { ""npc.oduya"": { ""def"": { ""name"": ""Oduya"" } } } }"),
                        IsChecked = true,
                        Digest = "castdigest",
                        LatchedVersion = 2,
                        PreserveHistorical = false,
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.pack.untouched",
                        RepoPath = "units/untouched.json",
                        BaselinePrettyJson = @"{ ""manifest"": { ""id"": ""tacsim.pack.untouched"", ""version"": 1, ""requires"": [] }, ""entries"": {} }",
                        CurrentDoc = JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.untouched"", ""version"": 1, ""requires"": [] }, ""entries"": {} }"),
                        IsChecked = true,
                        Digest = "noopdigest",
                    },
                };

                void AssertWpList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var wpBefore = TacSimPrReadinessModel.AnalyzeReleasePrep(wpFiles, wpCatalog);
                var wpExpB = wpSec["beforePrep"];
                AssertWpList(wpExpB["latchedNeedsBumpIds"], wpBefore.LatchedNeedsBumpIds);
                AssertWpList(wpExpB["latchedNeedsSnapshotIds"], wpBefore.LatchedNeedsSnapshotIds);
                Assert.AreEqual(wpExpB.Int("projectedDriftedPinCount", -1), wpBefore.ProjectedDriftedPinCount);
                AssertWpList(wpExpB["projectedDriftedPackIds"], wpBefore.ProjectedDriftedPackIds);
                AssertWpList(wpExpB["unchangedPrunableIds"], wpBefore.UnchangedPrunableIds);
                AssertWpList(wpExpB["breakingRemovalFileIds"], wpBefore.BreakingRemovalFileIds);
                Assert.AreEqual(wpExpB.Int("breakingRemovedEntriesCount", -1), wpBefore.BreakingRemovedEntriesCount);
                Assert.AreEqual(wpExpB.Int("prepScore", -1), wpBefore.PrepScore);
                Assert.AreEqual(wpExpB.Str("prepGrade", ""), wpBefore.PrepGrade);
                Assert.AreEqual(wpExpB.Bool("needsAutoPrep", false), wpBefore.NeedsAutoPrep);

                var wpRes = TacSimPrReadinessModel.PrepareWorkspaceForPr(wpFiles, wpCatalog);
                var wpExpA = wpSec["afterPrep"];
                Assert.IsTrue(wpRes.Prepared);
                AssertWpList(wpExpA["prunedIds"], wpRes.PrunedIds);
                Assert.AreEqual(wpExpA.Int("bumpedCount", -1), wpRes.BumpedVersions.Count);
                Assert.AreEqual(wpExpA.Str("bumpedPackId", ""), wpRes.BumpedVersions[0].Id);
                Assert.AreEqual(wpExpA.Int("bumpedFromVersion", -1), wpRes.BumpedVersions[0].FromVersion);
                Assert.AreEqual(wpExpA.Int("bumpedToVersion", -1), wpRes.BumpedVersions[0].ToVersion);
                AssertWpList(wpExpA["snapshotsEnabledIds"], wpRes.SnapshotsEnabledIds);
                Assert.AreEqual(wpExpA.Int("pinsSyncedCount", -1), wpRes.PinsSyncedCount);
                AssertWpList(wpExpA["pinsSyncedFileIds"], wpRes.PinsSyncedFileIds);
                Assert.AreEqual(wpExpA.Int("totalActions", -1), wpRes.TotalActions);
                Assert.AreEqual(wpExpA.Int("remainingFileCountAfter", -1), wpRes.Files.Count);

                var ceresAfterFile = wpRes.Files.Find(f => f.Id == "neighborhood.ceres_freeport");
                Assert.AreEqual(wpExpA.Int("ceresVersionAfter", -1), ceresAfterFile.CurrentDoc["manifest"].Int("version", -1));
                Assert.IsFalse(ceresAfterFile.CurrentDoc["manifest"].ContainsKey("digest"));
                var castAfterFile = wpRes.Files.Find(f => f.Id == "tacsim.cast.ceres_freeport");
                Assert.AreEqual(wpExpA.Int("castCeresPinAfter", -1), castAfterFile.CurrentDoc["manifest"]["requires"][0].Int("version", -1));

                var wpAfter = TacSimPrReadinessModel.AnalyzeReleasePrep(wpRes.Files, wpCatalog);
                Assert.AreEqual(wpExpA.Int("latchedNeedsBumpCountAfter", -1), wpAfter.LatchedNeedsBumpIds.Count);
                Assert.AreEqual(wpExpA.Int("latchedNeedsSnapshotCountAfter", -1), wpAfter.LatchedNeedsSnapshotIds.Count);
                Assert.AreEqual(wpExpA.Int("projectedDriftedPinCountAfter", -1), wpAfter.ProjectedDriftedPinCount);
                Assert.AreEqual(wpExpA.Int("unchangedPrunableCountAfter", -1), wpAfter.UnchangedPrunableIds.Count);
                Assert.AreEqual(wpExpA.Int("breakingRemovalFileCountAfter", -1), wpAfter.BreakingRemovalFileIds.Count);
                Assert.AreEqual(wpExpA.Int("prepScoreAfter", -1), wpAfter.PrepScore);
                Assert.AreEqual(wpExpA.Str("prepGradeAfter", ""), wpAfter.PrepGrade);
                Assert.AreEqual(wpExpA.Bool("needsAutoPrepAfter", true), wpAfter.NeedsAutoPrep);

                var wpRes2 = TacSimPrReadinessModel.PrepareWorkspaceForPr(wpRes.Files, wpCatalog);
                Assert.AreEqual(wpExpA.Bool("secondRunPrepared", true), wpRes2.Prepared);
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
                Assert.AreEqual(lvSb.Str("grade", ""), lvSpriteBefore.Grade);
                Assert.AreEqual(lvSb.Bool("readyForRelease", true), lvSpriteBefore.ReadyForRelease);
                Assert.AreEqual(lvSb.Bool("hasModel", false), lvSpriteBefore.HasModel);
                Assert.AreEqual(lvSb.Bool("modelValid", true), lvSpriteBefore.ModelValid);
                AssertLvList(lvSb["missingRequiredFacings"], lvSpriteBefore.MissingRequiredFacings);
                Assert.AreEqual(lvSb.Int("emptyFacingCount", -1), lvSpriteBefore.EmptyFacingCount);
                Assert.AreEqual(lvSb.Int("offCenterFacingCount", -1), lvSpriteBefore.OffCenterFacingCount);
                AssertLvList(lvSb["unknownPaletteGlyphs"], lvSpriteBefore.UnknownPaletteGlyphs);
                Assert.AreEqual(lvSb.Int("autoFixableCount", -1), lvSpriteBefore.AutoFixableCount);
                Assert.AreEqual(lvSb.Int("manualActionCount", -1), lvSpriteBefore.ManualActionCount);

                var lvSa = lvSec["spriteAfter"];
                var lvSpriteHeal = TacSimLookSilhouetteAuditModel.HealVisualQuality(lvSpriteDoc, lvModels);
                Assert.AreEqual(lvSa.Bool("changed", false), lvSpriteHeal.Changed);
                Assert.AreEqual(lvSa.Int("totalFixes", -1), lvSpriteHeal.TotalFixes);
                Assert.AreEqual(lvSa.Bool("modelRepaired", false), lvSpriteHeal.ModelRepaired);
                Assert.AreEqual(lvSa.Bool("modelSizeSnapped", true), lvSpriteHeal.ModelSizeSnapped);
                Assert.AreEqual(lvSa.Bool("dollCentered", false), lvSpriteHeal.DollCentered);
                Assert.AreEqual(lvSa.Bool("dollMirrored", false), lvSpriteHeal.DollMirrored);
                Assert.AreEqual(lvSa.Int("unknownGlyphsRegistered", -1), lvSpriteHeal.UnknownGlyphsRegistered);
                Assert.AreEqual(lvSa.Int("emptyFacingsRepaired", -1), lvSpriteHeal.EmptyFacingsRepaired);
                Assert.AreEqual(lvSa.Int("missingFacingsSeeded", -1), lvSpriteHeal.MissingFacingsSeeded);
                Assert.AreEqual(lvSa.Int("spriteFramesCentered", -1), lvSpriteHeal.SpriteFramesCentered);
                Assert.AreEqual(lvSa.Bool("teamLiveryBoosted", false), lvSpriteHeal.TeamLiveryBoosted);
                Assert.AreEqual(lvSa.Bool("contrastEnhanced", true), lvSpriteHeal.ContrastEnhanced);
                Assert.AreEqual(lvSa.Int("frontMuzzleX", -1), lvSpriteHeal.Doc["sprites"]["facings"]["front"]["muzzles"]["cannon"][0].AsInt());
                Assert.AreEqual(lvSa.Int("frontMuzzleY", -1), lvSpriteHeal.Doc["sprites"]["facings"]["front"]["muzzles"]["cannon"][1].AsInt());
                Assert.AreEqual(lvSa.Int("anchorX", -1), lvSpriteHeal.Doc["sprites"]["anchor"][0].AsInt());
                Assert.AreEqual(lvSa.Int("anchorY", -1), lvSpriteHeal.Doc["sprites"]["anchor"][1].AsInt());
                Assert.AreEqual(lvSa.Str("dollRow0", ""), lvSpriteHeal.Doc["doll"]["rows"][0].AsString());

                var lvSpriteAfter = TacSimLookSilhouetteAuditModel.AnalyzeVisualReadiness(lvSpriteHeal.Doc, lvModels);
                Assert.AreEqual(lvSa.Int("readinessScoreAfter", -1), lvSpriteAfter.ReadinessScore);
                Assert.AreEqual(lvSa.Str("gradeAfter", ""), lvSpriteAfter.Grade);
                Assert.AreEqual(lvSa.Bool("readyForReleaseAfter", false), lvSpriteAfter.ReadyForRelease);
                Assert.AreEqual(lvSa.Int("autoFixableCountAfter", -1), lvSpriteAfter.AutoFixableCount);
                Assert.AreEqual(lvSa.Bool("secondRunChanged", true), TacSimLookSilhouetteAuditModel.HealVisualQuality(lvSpriteHeal.Doc, lvModels).Changed);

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
                Assert.AreEqual(lvMb.Str("grade", ""), lvModelBefore.Grade);
                Assert.AreEqual(lvMb.Bool("readyForRelease", true), lvModelBefore.ReadyForRelease);
                Assert.AreEqual(lvMb.Int("autoFixableCount", -1), lvModelBefore.AutoFixableCount);

                var lvMa = lvSec["modelOnlyAfter"];
                var lvModelHeal = TacSimLookSilhouetteAuditModel.HealVisualQuality(lvModelOnlyDoc, lvModels);
                Assert.AreEqual(lvMa.Bool("changed", false), lvModelHeal.Changed);
                Assert.AreEqual(lvMa.Int("totalFixes", -1), lvModelHeal.TotalFixes);
                Assert.AreEqual(lvMa.Bool("modelRepaired", false), lvModelHeal.ModelRepaired);
                Assert.AreEqual(lvMa.Bool("modelSizeSnapped", false), lvModelHeal.ModelSizeSnapped);
                Assert.AreEqual(lvMa.Str("modelAfter", ""), lvModelHeal.Doc.Str("model", ""));
                Assert.AreEqual(lvMa.Int("sizeWidthAfter", -1), lvModelHeal.Doc["size_cm"][0].AsInt());
                Assert.AreEqual(lvMa.Int("sizeHeightAfter", -1), lvModelHeal.Doc["size_cm"][1].AsInt());
                var lvModelAfter = TacSimLookSilhouetteAuditModel.AnalyzeVisualReadiness(lvModelHeal.Doc, lvModels);
                Assert.AreEqual(lvMa.Int("readinessScoreAfter", -1), lvModelAfter.ReadinessScore);
                Assert.AreEqual(lvMa.Str("gradeAfter", ""), lvModelAfter.Grade);
                Assert.AreEqual(lvMa.Bool("readyForReleaseAfter", false), lvModelAfter.ReadyForRelease);
                Assert.AreEqual(lvMa.Bool("secondRunChanged", true), TacSimLookSilhouetteAuditModel.HealVisualQuality(lvModelHeal.Doc, lvModels).Changed);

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

                var lvLa = lvSec["lowContrastAfter"];
                var lvLcHeal = TacSimLookSilhouetteAuditModel.HealVisualQuality(lvLowContrastDoc, lvModels);
                Assert.AreEqual(lvLa.Bool("changed", false), lvLcHeal.Changed);
                Assert.AreEqual(lvLa.Int("totalFixes", -1), lvLcHeal.TotalFixes);
                Assert.AreEqual(lvLa.Bool("contrastEnhanced", false), lvLcHeal.ContrastEnhanced);
                Assert.AreEqual(lvLa.Bool("teamLiveryBoosted", true), lvLcHeal.TeamLiveryBoosted);
                var lvLcAfter = TacSimLookSilhouetteAuditModel.AnalyzeVisualReadiness(lvLcHeal.Doc, lvModels);
                Assert.AreEqual(lvLa["luminanceSpanAfter"].AsDouble(-1), lvLcAfter.Audit.LuminanceSpan, 0.001);
                Assert.AreEqual(lvLa.Int("readinessScoreAfter", -1), lvLcAfter.ReadinessScore);
                Assert.AreEqual(lvLa.Int("autoFixableCountAfter", -1), lvLcAfter.AutoFixableCount);
                Assert.AreEqual(lvLa.Bool("secondRunChanged", true), TacSimLookSilhouetteAuditModel.HealVisualQuality(lvLcHeal.Doc, lvModels).Changed);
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
                Assert.AreEqual(wcTb.Str("grade", ""), wcTariffBefore.Grade);
                Assert.AreEqual(wcTb.Bool("readyForRelease", true), wcTariffBefore.ReadyForRelease);

                var wcTa = wcSec["tariffAfter"];
                var wcTariffHeal = TacSimWorkshopCabAuditModel.HealWorkshopTariffCompliance(wcBrokenTariff);
                Assert.AreEqual(wcTa.Bool("changed", false), wcTariffHeal.Changed);
                Assert.AreEqual(wcTa.Int("totalFixes", -1), wcTariffHeal.TotalFixes);
                Assert.AreEqual(wcTa.Bool("versionFixed", false), wcTariffHeal.VersionFixed);
                Assert.AreEqual(wcTa.Int("missingFieldsAdded", -1), wcTariffHeal.MissingFieldsAdded);
                Assert.AreEqual(wcTa.Int("ratesRepaired", -1), wcTariffHeal.RatesRepaired);
                Assert.AreEqual(wcTa.Bool("multiplierBandFixed", false), wcTariffHeal.MultiplierBandFixed);
                Assert.AreEqual(wcTa.Bool("bayCeilingClamped", false), wcTariffHeal.BayCeilingClamped);

                var wcTariffAfter = TacSimWorkshopCabAuditModel.AnalyzeWorkshopTariffReadiness(wcTariffHeal.Doc);
                Assert.AreEqual(wcTa.Int("maxMultAfter", -1), (int)wcTariffAfter.Audit.MaxMultPermille);
                Assert.AreEqual(wcTa["bayCeilingHeadroomCrAfter"].AsDouble(-999), wcTariffAfter.BayCeilingHeadroomCr, 0.01);
                Assert.AreEqual(wcTa.Int("bayCeilingUtilizationPctAfter", -1), wcTariffAfter.BayCeilingUtilizationPct);
                Assert.AreEqual(wcTa.Int("readinessScoreAfter", -1), wcTariffAfter.ReadinessScore);
                Assert.AreEqual(wcTa.Str("gradeAfter", ""), wcTariffAfter.Grade);
                Assert.AreEqual(wcTa.Bool("readyForReleaseAfter", false), wcTariffAfter.ReadyForRelease);
                Assert.AreEqual(wcTa.Int("autoFixableCountAfter", -1), wcTariffAfter.AutoFixableCount);
                Assert.AreEqual(wcTa.Bool("secondRunChanged", true), TacSimWorkshopCabAuditModel.HealWorkshopTariffCompliance(wcTariffHeal.Doc).Changed);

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
                Assert.AreEqual(wcCb.Str("grade", ""), wcCabBefore.Grade);
                Assert.AreEqual(wcCb.Bool("readyForRelease", true), wcCabBefore.ReadyForRelease);

                var wcCa = wcSec["cabAfter"];
                var wcCabHeal = TacSimWorkshopCabAuditModel.HealCabTemplatesFull(wcBrokenCab, wcUnits);
                Assert.AreEqual(wcCa.Bool("changed", false), wcCabHeal.Changed);
                Assert.AreEqual(wcCa.Int("totalFixes", -1), wcCabHeal.TotalFixes);
                Assert.AreEqual(wcCa.Bool("versionFixed", false), wcCabHeal.VersionFixed);
                Assert.AreEqual(wcCa.Int("unknownClassesRemoved", -1), wcCabHeal.UnknownClassesRemoved);
                Assert.AreEqual(wcCa.Int("migratedFromUnknown", -1), wcCabHeal.MigratedFromUnknown);
                Assert.AreEqual(wcCa.Int("templatesSynthesized", -1), wcCabHeal.TemplatesSynthesized);
                Assert.AreEqual(wcCa.Int("duplicatesRemoved", -1), wcCabHeal.DuplicatesRemoved);
                Assert.AreEqual(wcCa.Int("misclassifiedReassigned", -1), wcCabHeal.MisclassifiedReassigned);
                Assert.AreEqual(wcCa.Int("uncoveredAssigned", -1), wcCabHeal.UncoveredAssigned);
                Assert.AreEqual(wcCa.Int("payloadCeilingsRaised", -1), wcCabHeal.PayloadCeilingsRaised);
                Assert.AreEqual(wcCa.Int("interiorsSeeded", -1), wcCabHeal.InteriorsSeeded);
                Assert.AreEqual(wcCa.Int("anchorsRepaired", -1), wcCabHeal.AnchorsRepaired);

                var armourAppliesActual = new List<string>();
                foreach (var n in wcCabHeal.Doc["templates"]["armour_cab"]["applies"].AsArray()) armourAppliesActual.Add(n.AsString(""));
                var walkerAppliesActual = new List<string>();
                foreach (var n in wcCabHeal.Doc["templates"]["walker_cab"]["applies"].AsArray()) walkerAppliesActual.Add(n.AsString(""));
                AssertWcList(wcCa["armourAppliesAfter"], armourAppliesActual);
                AssertWcList(wcCa["walkerAppliesAfter"], walkerAppliesActual);
                Assert.AreEqual(wcCa.Int("armourPayloadAfter", -1), wcCabHeal.Doc["templates"]["armour_cab"]["logistics"].Int("payload_ceiling_kg", -1));

                var wcCabAfter = TacSimWorkshopCabAuditModel.AnalyzeCabTemplatesReadiness(wcCabHeal.Doc, wcUnits);
                Assert.AreEqual(wcCa.Int("fleetCoveragePctAfter", -1), wcCabAfter.FleetCoveragePct);
                Assert.AreEqual(wcCa.Int("minCargoMarginKgAfter", -999), wcCabAfter.MinCargoMarginKg);
                Assert.AreEqual(wcCa.Int("readinessScoreAfter", -1), wcCabAfter.ReadinessScore);
                Assert.AreEqual(wcCa.Str("gradeAfter", ""), wcCabAfter.Grade);
                Assert.AreEqual(wcCa.Bool("readyForReleaseAfter", false), wcCabAfter.ReadyForRelease);
                Assert.AreEqual(wcCa.Int("autoFixableCountAfter", -1), wcCabAfter.AutoFixableCount);
                Assert.AreEqual(wcCa.Bool("secondRunChanged", true), TacSimWorkshopCabAuditModel.HealCabTemplatesFull(wcCabHeal.Doc, wcUnits).Changed);
            }

            // Shipyard Hull Layup Fleet Coverage & Slipway Readiness + 1-Click Full Fleet Healer (engine #81)
            {
                var hlSec = fx["hullLayupFleetReadinessAndHealer"];
                void AssertHlList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var hlUnits = new List<StudioUnitCatalogEntry>
                {
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", Label = "Dray", UnitClass = "hauler", IsShip = true, DryMassT = 240.0 },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", Label = "Biped Mk1", UnitClass = "walker", IsShip = false, DryMassT = 54.0 },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk2", Label = "Heavy Mk2", UnitClass = "vehicle", IsShip = false, DryMassT = 65.0 },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.tv_prospector", Label = "Prospector", UnitClass = "vehicle", IsShip = false, DryMassT = 8.0 },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.corvette", Label = "Corvette", UnitClass = "capital", IsShip = true, DryMassT = 600.0 },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.drone_mk1", Label = "Drone", UnitClass = "drone", IsShip = false, DryMassT = 4.0 }
                };
                var hlGoods = new List<StudioGoodEntry>
                {
                    new StudioGoodEntry { Id = "structural_alloys", ReferenceMajor = 450.0 },
                    new StudioGoodEntry { Id = "industrial_parts", ReferenceMajor = 520.0 }
                };
                var hlDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.hulls"", ""version"": 3 },
                    ""entries"": {
                        ""dray"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Dray hull"", ""output_lots"": ""pooled"",
                                ""inputs"": [
                                    { ""commodity"": ""structural_alloys"", ""units"": 300 },
                                    { ""commodity"": ""industrial_parts"", ""units"": 10 }
                                ],
                                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.wrong"", ""units"": 2 }],
                                ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                                ""work_units"": 48
                            }
                        },
                        ""biped_mk1"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Mk1 biped hull"", ""output_lots"": ""each"",
                                ""inputs"": [
                                    { ""commodity"": ""structural_alloys"", ""units"": 34 },
                                    { ""commodity"": ""industrial_parts"", ""units"": 15 }
                                ],
                                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.biped_mk1"", ""units"": 1 }],
                                ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                                ""work_units"": 72
                            }
                        },
                        ""ghost_hull"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Ghost hull"", ""output_lots"": ""each"",
                                ""inputs"": [
                                    { ""commodity"": ""structural_alloys"", ""units"": 20 },
                                    { ""commodity"": ""industrial_parts"", ""units"": 7 }
                                ],
                                ""outputs"": [{ ""commodity"": ""tacsim.hull_kit.ghost_hull"", ""units"": 1 }],
                                ""requires"": [""tacsim.yard"", ""tacsim.yard.heavy""],
                                ""work_units"": 48
                            }
                        }
                    }
                }");

                var hlB = hlSec["beforeHeal"];
                var hlBefore = TacSimHullLayupAuditModel.AnalyzeReadiness(hlDoc, hlUnits, hlGoods, 2, 1);
                AssertHlList(hlB["eligibleFleetUnitIds"], hlBefore.EligibleFleetUnitIds);
                AssertHlList(hlB["uncoveredUnitIds"], hlBefore.UncoveredUnitIds);
                AssertHlList(hlB["orphanHullEntryIds"], hlBefore.OrphanHullEntryIds);
                Assert.AreEqual(hlB.Int("fleetCoveragePct", -1), hlBefore.FleetCoveragePct);
                Assert.AreEqual(hlB.Int("errorCount", -1), hlBefore.Audit.ErrorCount);
                Assert.AreEqual(hlB.Int("warningCount", -1), hlBefore.Audit.WarningCount);
                Assert.AreEqual(hlB.Int("bomFindingsCount", -1), hlBefore.BomFindingsCount);
                Assert.AreEqual(hlB.Int("autoFixableCount", -1), hlBefore.AutoFixableCount);
                Assert.AreEqual(hlB.Int("readinessScore", -1), hlBefore.ReadinessScore);
                Assert.AreEqual(hlB.Str("grade", ""), hlBefore.Grade);
                Assert.AreEqual(hlB.Bool("readyForRelease", true), hlBefore.ReadyForRelease);

                var hlA = hlSec["afterHeal"];
                var hlHeal = TacSimHullLayupAuditModel.HealFleetPack(hlDoc, hlUnits, hlGoods);
                Assert.AreEqual(hlA.Bool("changed", false), hlHeal.Changed);
                Assert.AreEqual(hlA.Int("totalFixes", -1), hlHeal.TotalFixes);
                Assert.AreEqual(hlA.Int("bomFixes", -1), hlHeal.BomFixes);
                AssertHlList(hlA["prunedOrphanIds"], hlHeal.PrunedOrphanIds);
                AssertHlList(hlA["synthesizedEntryIds"], hlHeal.SynthesizedEntryIds);

                var hlAfter = TacSimHullLayupAuditModel.AnalyzeReadiness(hlHeal.Doc, hlUnits, hlGoods, 2, 1);
                Assert.AreEqual(hlA.Int("hullCountAfter", -1), hlAfter.Audit.HullCount);
                Assert.AreEqual(hlA.Int("lightHullCountAfter", -1), hlAfter.Audit.LightHullCount);
                Assert.AreEqual(hlA.Int("heavyHullCountAfter", -1), hlAfter.Audit.HeavyHullCount);
                Assert.AreEqual(hlA.Int("fleetCoveragePctAfter", -1), hlAfter.FleetCoveragePct);
                Assert.AreEqual(hlA.Int("stdSlipwayUtilizationPctAfter", -1), hlAfter.StdSlipwayUtilizationPct);
                Assert.AreEqual(hlA.Int("heavySlipwayUtilizationPctAfter", -1), hlAfter.HeavySlipwayUtilizationPct);
                var heavyRow = hlAfter.Audit.Rows.Find(r => r.EntryId == "heavy_mk2");
                Assert.IsNotNull(heavyRow);
                Assert.AreEqual(hlA.Int("heavyMk2AlloysAfter", -1), heavyRow.AlloysT);
                Assert.AreEqual(hlA.Int("heavyMk2FittingsAfter", -1), heavyRow.FittingsT);
                Assert.AreEqual(hlA.Int("heavyMk2WorkUnitsAfter", -1), heavyRow.WorkUnits);
                var prospRow = hlAfter.Audit.Rows.Find(r => r.EntryId == "tv_prospector");
                Assert.IsNotNull(prospRow);
                Assert.AreEqual(hlA.Int("prospectorAlloysAfter", -1), prospRow.AlloysT);
                Assert.AreEqual(hlA.Int("prospectorFittingsAfter", -1), prospRow.FittingsT);
                Assert.AreEqual(hlA.Int("prospectorWorkUnitsAfter", -1), prospRow.WorkUnits);
                Assert.AreEqual(hlA.Int("readinessScoreAfter", -1), hlAfter.ReadinessScore);
                Assert.AreEqual(hlA.Str("gradeAfter", ""), hlAfter.Grade);
                Assert.AreEqual(hlA.Bool("readyForReleaseAfter", false), hlAfter.ReadyForRelease);
                Assert.AreEqual(hlA.Int("autoFixableCountAfter", -1), hlAfter.AutoFixableCount);
                Assert.AreEqual(hlA.Bool("secondRunChanged", true), TacSimHullLayupAuditModel.HealFleetPack(hlHeal.Doc, hlUnits, hlGoods).Changed);
            }

            // Ground Weapon Pack Arsenal Readiness & 1-Click Full Compliance Healer (engine #82)
            {
                var gwSec = fx["groundWeaponArsenalReadinessAndHealer"];
                void AssertGwList(JsonNode arrNode, List<string> actual)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actual.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actual[i]);
                }

                var gwDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.arsenal_mix"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                    ""entries"": {
                        ""tacsim.weapon.hot_laser"": {
                            ""kind"": ""weapon"",
                            ""def"": {
                                ""label"": ""Overcharged Pulse Laser"", ""delivery"": ""beam"",
                                ""bands"": [
                                    { ""max_range_cm"": 240000, ""dispersion_mrad"": 0 },
                                    { ""max_range_cm"": 120000, ""dispersion_mrad"": 5 }
                                ],
                                ""cycle_ms"": 2000, ""ammunition"": ""tacsim.ammunition.ghost_cell"",
                                ""burst_rounds"": 2, ""muzzle_speed_cms"": 50000,
                                ""heat_per_shot"": 40, ""automatic_defence"": true
                            }
                        },
                        ""tacsim.weapon.field_autocannon"": {
                            ""kind"": ""weapon"",
                            ""def"": {
                                ""label"": ""30 mm Field Autocannon"", ""delivery"": ""direct"",
                                ""bands"": [
                                    { ""max_range_cm"": 150000, ""dispersion_mrad"": 4 },
                                    { ""max_range_cm"": 250000, ""dispersion_mrad"": 8 }
                                ],
                                ""cycle_ms"": 5000, ""ammunition"": ""tacsim.ammunition.ap_30"",
                                ""burst_rounds"": 4, ""muzzle_speed_cms"": 90000, ""heat_per_shot"": 20
                            }
                        },
                        ""tacsim.ammunition.custom_slug"": {
                            ""kind"": ""ammunition"",
                            ""def"": { ""label"": ""Custom Slug"", ""damage"": 40 }
                        },
                        ""tacsim.weapon.custom_rail"": {
                            ""kind"": ""weapon"",
                            ""def"": {
                                ""label"": ""Custom Rail"", ""delivery"": ""direct"",
                                ""bands"": [{ ""max_range_cm"": 200000, ""dispersion_mrad"": 3 }],
                                ""cycle_ms"": 10000, ""ammunition"": ""tacsim.ammunition.custom_slug"",
                                ""burst_rounds"": 1, ""muzzle_speed_cms"": 150000, ""heat_per_shot"": 10
                            }
                        }
                    }
                }");

                var gwB = gwSec["beforeHeal"];
                var gwBefore = TacSimGroundWeaponAuditModel.AnalyzePackReadiness(gwDoc);
                Assert.AreEqual(gwB.Bool("isWeaponPack", false), gwBefore.IsWeaponPack);
                Assert.AreEqual(gwB.Int("weaponCount", -1), gwBefore.WeaponCount);
                Assert.AreEqual(gwB.Int("directCount", -1), gwBefore.DirectCount);
                Assert.AreEqual(gwB.Int("beamCount", -1), gwBefore.BeamCount);
                Assert.AreEqual(gwB.Int("sustainableCount", -1), gwBefore.SustainableCount);
                Assert.AreEqual(gwB.Int("maxArsenalRangeM", -1), gwBefore.MaxArsenalRangeM);
                Assert.AreEqual(gwB.Int("weaponErrorCount", -1), gwBefore.WeaponErrorCount);
                Assert.AreEqual(gwB.Int("weaponWarningCount", -1), gwBefore.WeaponWarningCount);
                AssertGwList(gwB["unknownAmmoWeaponIds"], gwBefore.UnknownAmmoWeaponIds);
                AssertGwList(gwB["missingAmmoPackRequires"], gwBefore.MissingAmmoPackRequires);
                AssertGwList(gwB["overheatingWeaponIds"], gwBefore.OverheatingWeaponIds);
                Assert.AreEqual(gwB.Int("autoFixableCount", -1), gwBefore.AutoFixableCount);
                Assert.AreEqual(gwB.Int("readinessScore", -1), gwBefore.ReadinessScore);
                Assert.AreEqual(gwB.Str("grade", ""), gwBefore.Grade);
                Assert.AreEqual(gwB.Bool("readyForRelease", true), gwBefore.ReadyForRelease);

                var gwA = gwSec["afterHeal"];
                var gwHeal = TacSimGroundWeaponAuditModel.HealPack(gwDoc);
                Assert.AreEqual(gwA.Bool("changed", false), gwHeal.Changed);
                Assert.AreEqual(gwA.Int("totalFixes", -1), gwHeal.TotalFixes);
                Assert.AreEqual(gwA.Int("boundsFixed", -1), gwHeal.BoundsFixed);
                Assert.AreEqual(gwA.Int("overheatClamped", -1), gwHeal.OverheatClamped);
                Assert.AreEqual(gwA.Int("ammoRefsRepaired", -1), gwHeal.AmmoRefsRepaired);
                AssertGwList(gwA["ammoRequiresAdded"], gwHeal.AmmoRequiresAdded);

                var hotLaserDef = gwHeal.Doc["entries"]["tacsim.weapon.hot_laser"]["def"];
                Assert.AreEqual(gwA.Str("hotLaserAmmoAfter", ""), hotLaserDef.Str("ammunition", ""));
                Assert.AreEqual(gwA.Int("hotLaserHeatAfter", -1), hotLaserDef.Int("heat_per_shot", -1));
                Assert.AreEqual(gwA.Int("hotLaserCycleAfter", -1), (int)hotLaserDef.Long("cycle_ms", -1));
                Assert.AreEqual(gwA.Int("autocannonHeatAfter", -1), gwHeal.Doc["entries"]["tacsim.weapon.field_autocannon"]["def"].Int("heat_per_shot", -1));

                var gwAfter = TacSimGroundWeaponAuditModel.AnalyzePackReadiness(gwHeal.Doc);
                Assert.AreEqual(gwA.Int("weaponErrorCountAfter", -1), gwAfter.WeaponErrorCount);
                Assert.AreEqual(gwA.Int("weaponWarningCountAfter", -1), gwAfter.WeaponWarningCount);
                Assert.AreEqual(gwA.Int("readinessScoreAfter", -1), gwAfter.ReadinessScore);
                Assert.AreEqual(gwA.Str("gradeAfter", ""), gwAfter.Grade);
                Assert.AreEqual(gwA.Bool("readyForReleaseAfter", false), gwAfter.ReadyForRelease);
                Assert.AreEqual(gwA.Int("autoFixableCountAfter", -1), gwAfter.AutoFixableCount);
                Assert.AreEqual(gwA.Bool("secondRunChanged", true), TacSimGroundWeaponAuditModel.HealPack(gwHeal.Doc).Changed);
            }

            // Space Fit Fleet Readiness Scorecard & 1-Click 6-Stage Pack Healer (engine #83)
            {
                var sfpSec = fx["spaceFitFleetReadinessAndPackHealer"];
                void AssertSfpList(JsonNode arrNode, List<string> actual)
                {
                    var expected = arrNode.AsArray();
                    Assert.IsNotNull(expected);
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (int i = 0; i < expected.Count; i++)
                        Assert.AreEqual(expected[i].AsString(), actual[i]);
                }

                var sfpUnits = new List<StudioUnitCatalogEntry>
                {
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", Label = "Dray-class bulk hauler", UnitClass = "hauler", IsShip = true },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.corvette", Label = "Republic Customs corvette", UnitClass = "capital", IsShip = true },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.frigate_mk1", Label = "Frontier Frigate Mk1", UnitClass = "capital", IsShip = true },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.tycho_lifter", Label = "Tycho heavy lifter", UnitClass = "hauler", IsShip = true },
                    new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", Label = "Line tank", UnitClass = "armour", IsShip = false },
                };

                var sfpDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.space_fits"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                    ""entries"": {
                        ""tacsim.space_fit.corvette"": {
                            ""kind"": ""space_fit"",
                            ""def"": {
                                ""label"": ""Broken Corvette"",
                                ""unit"": ""tacsim.unit.ghost_hull"",
                                ""decoys"": 0,
                                ""rcs"": {
                                    ""trans_dv_mmps_per_frame"": 40,
                                    ""attitude_rate_mdeg_s_per_frame"": 200,
                                    ""roll_rate_mdeg_s_per_frame"": 240,
                                    ""damp_trans_mmps_per_frame"": 4,
                                    ""damp_attitude_mdeg_s_per_frame"": 100,
                                    ""damp_roll_mdeg_s_per_frame"": 120
                                },
                                ""mounts"": [
                                    { ""id"": ""laser_1"", ""mount"": ""tacsim.space_mount.old_beam"", ""modes"": [""offence"", ""defence""], ""mode"": ""offence"" },
                                    { ""id"": ""torp_bow"", ""mount"": ""tacsim.space_mount.twin_tubes"", ""magazine"": 0 },
                                    { ""id"": ""rail_spinal"", ""mount"": ""tacsim.space_mount.spinal_gun"", ""magazine"": 24 }
                                ]
                            }
                        },
                        ""tacsim.space_fit.dray"": {
                            ""kind"": ""space_fit"",
                            ""def"": {
                                ""label"": ""Dray bulk hauler"",
                                ""unit"": ""tacsim.unit.dray"",
                                ""decoys"": 4,
                                ""rcs"": {
                                    ""trans_dv_mmps_per_frame"": 30,
                                    ""attitude_rate_mdeg_s_per_frame"": 180,
                                    ""roll_rate_mdeg_s_per_frame"": 240,
                                    ""damp_trans_mmps_per_frame"": 15,
                                    ""damp_attitude_mdeg_s_per_frame"": 90,
                                    ""damp_roll_mdeg_s_per_frame"": 120
                                },
                                ""mounts"": [
                                    { ""id"": ""pdc_dorsal"", ""mount"": ""tacsim.space_mount.legacy_pd"", ""magazine"": 2000 }
                                ]
                            }
                        }
                    }
                }");

                var sfpB = sfpSec["beforeHeal"];
                var sfpBefore = TacSimSpaceFitAuditModel.AnalyzePackReadiness(sfpDoc, sfpUnits);
                Assert.AreEqual(sfpB.Bool("isSpaceFitPack", false), sfpBefore.IsSpaceFitPack);
                Assert.AreEqual(sfpB.Int("fitCount", -1), sfpBefore.FitCount);
                Assert.AreEqual(sfpB.Int("warshipCount", -1), sfpBefore.WarshipCount);
                Assert.AreEqual(sfpB.Int("haulerCount", -1), sfpBefore.HaulerCount);
                Assert.AreEqual(sfpB.Int("unscreenedCount", -1), sfpBefore.UnscreenedCount);
                AssertSfpList(sfpB["unscreenedFitIds"], sfpBefore.UnscreenedFitIds);
                AssertSfpList(sfpB["unbalancedRcsFitIds"], sfpBefore.UnbalancedRcsFitIds);
                Assert.AreEqual(sfpB.Int("unknownMountRefCount", -1), sfpBefore.UnknownMountRefCount);
                AssertSfpList(sfpB["unknownMountFitIds"], sfpBefore.UnknownMountFitIds);
                AssertSfpList(sfpB["unknownUnitRefFitIds"], sfpBefore.UnknownUnitRefFitIds);
                Assert.AreEqual(sfpB.Bool("missingSpaceMountsRequire", false), sfpBefore.MissingSpaceMountsRequire);
                Assert.AreEqual(sfpB.Int("eligibleShipUnitCount", -1), sfpBefore.EligibleShipUnitCount);
                Assert.AreEqual(sfpB.Int("coveredShipUnitCount", -1), sfpBefore.CoveredShipUnitCount);
                AssertSfpList(sfpB["uncoveredShipUnitIds"], sfpBefore.UncoveredShipUnitIds);
                Assert.AreEqual(sfpB.Int("fleetCoveragePct", -1), sfpBefore.FleetCoveragePct);
                Assert.AreEqual(sfpB.Int("totalErrors", -1), sfpBefore.TotalErrors);
                Assert.AreEqual(sfpB.Int("totalWarnings", -1), sfpBefore.TotalWarnings);
                Assert.AreEqual(sfpB.Int("autoFixableCount", -1), sfpBefore.AutoFixableCount);
                Assert.AreEqual(sfpB.Int("readinessScore", -1), sfpBefore.ReadinessScore);
                Assert.AreEqual(sfpB.Str("grade", ""), sfpBefore.Grade);
                Assert.AreEqual(sfpB.Bool("readyForRelease", true), sfpBefore.ReadyForRelease);

                var sfpA = sfpSec["afterHeal"];
                var sfpHeal = TacSimSpaceFitAuditModel.HealPack(sfpDoc, sfpUnits);
                Assert.AreEqual(sfpA.Bool("changed", false), sfpHeal.Changed);
                Assert.AreEqual(sfpA.Int("repairedMountRefs", -1), sfpHeal.RepairedMountRefs);
                Assert.AreEqual(sfpA.Int("repairedUnitRefs", -1), sfpHeal.RepairedUnitRefs);
                Assert.AreEqual(sfpA.Int("repairedFitFields", -1), sfpHeal.RepairedFitFields);
                Assert.AreEqual(sfpA.Int("screenedHulls", -1), sfpHeal.ScreenedHulls);
                Assert.AreEqual(sfpA.Int("synthesizedFits", -1), sfpHeal.SynthesizedFits);
                Assert.AreEqual(sfpA.Int("pinnedManifestRequires", -1), sfpHeal.PinnedManifestRequires);
                Assert.AreEqual(sfpA.Int("totalActions", -1), sfpHeal.TotalActions);

                var sfpCorvDef = sfpHeal.Doc["entries"]["tacsim.space_fit.corvette"]["def"];
                Assert.AreEqual(sfpA.Str("corvetteUnitAfter", ""), sfpCorvDef.Str("unit", ""));
                Assert.AreEqual(sfpA.Str("corvetteLaserModeAfter", ""), sfpCorvDef["mounts"][0].Str("mode", ""));
                Assert.AreEqual(sfpA.Int("drayMountCountAfter", -1), sfpHeal.Doc["entries"]["tacsim.space_fit.dray"]["def"]["mounts"].AsArray().Count);
                Assert.AreEqual(sfpA.Str("frigateLabelAfter", ""), sfpHeal.Doc["entries"]["tacsim.space_fit.frigate_mk1"]["def"].Str("label", ""));

                var sfpAfter = TacSimSpaceFitAuditModel.AnalyzePackReadiness(sfpHeal.Doc, sfpUnits);
                Assert.AreEqual(sfpA.Int("fitCountAfter", -1), sfpAfter.FitCount);
                Assert.AreEqual(sfpA.Int("warshipCountAfter", -1), sfpAfter.WarshipCount);
                Assert.AreEqual(sfpA.Int("haulerCountAfter", -1), sfpAfter.HaulerCount);
                Assert.AreEqual(sfpA.Int("unscreenedCountAfter", -1), sfpAfter.UnscreenedCount);
                Assert.AreEqual(sfpA.Int("fleetCoveragePctAfter", -1), sfpAfter.FleetCoveragePct);
                Assert.AreEqual(sfpA.Int("totalErrorsAfter", -1), sfpAfter.TotalErrors);
                Assert.AreEqual(sfpA.Int("totalWarningsAfter", -1), sfpAfter.TotalWarnings);
                Assert.AreEqual(sfpA.Int("readinessScoreAfter", -1), sfpAfter.ReadinessScore);
                Assert.AreEqual(sfpA.Str("gradeAfter", ""), sfpAfter.Grade);
                Assert.AreEqual(sfpA.Bool("readyForReleaseAfter", false), sfpAfter.ReadyForRelease);
                Assert.AreEqual(sfpA.Int("autoFixableCountAfter", -1), sfpAfter.AutoFixableCount);
                Assert.AreEqual(sfpA.Bool("secondRunChanged", true), TacSimSpaceFitAuditModel.HealPack(sfpHeal.Doc, sfpUnits).Changed);
            }

            // Space Mount Ordnance Pack Readiness Scorecard & 1-Click 4-Stage Pack Healer (engine #84)
            {
                var smpSec = fx["spaceMountOrdnanceReadinessAndHealer"];
                void AssertSmpList(JsonNode arrNode, List<string> actual)
                {
                    var expected = arrNode.AsArray();
                    Assert.IsNotNull(expected);
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (int i = 0; i < expected.Count; i++)
                        Assert.AreEqual(expected[i].AsString(), actual[i]);
                }

                var smpDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.space_mounts"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                    ""entries"": {
                        ""tacsim.space_mount.overheated_laser"": {
                            ""kind"": ""space_mount"",
                            ""def"": {
                                ""label"": ""Overheated Turret Laser"",
                                ""family"": {
                                    ""laser"": {
                                        ""base_damage"": 35,
                                        ""falloff_half_m"": 25000,
                                        ""max_range_m"": 100000,
                                        ""defence_range_m"": 120000,
                                        ""heat_per_shot_permille"": 250,
                                        ""modes"": {
                                            ""offence"": { ""cycle_ms"": 2000 },
                                            ""defence"": { ""cycle_ms"": 4000 }
                                        }
                                    }
                                }
                            }
                        },
                        ""tacsim.space_mount.weak_tubes"": {
                            ""kind"": ""space_mount"",
                            ""def"": {
                                ""label"": ""Weak Torpedo Tubes"",
                                ""family"": {
                                    ""tubes"": {
                                        ""salvo"": 2,
                                        ""reload_ms"": 3000,
                                        ""accel_mps2"": 250,
                                        ""dv_mps"": 2500,
                                        ""warhead_damage"": 180
                                    }
                                }
                            }
                        },
                        ""tacsim.space_mount.broken_spinal"": {
                            ""kind"": ""space_mount"",
                            ""def"": {
                                ""label"": ""Broken Spinal Gun"",
                                ""family"": {}
                            }
                        }
                    }
                }");

                var smpB = smpSec["beforeHeal"];
                var smpBefore = TacSimSpaceMountBallisticsModel.AnalyzePackReadiness(smpDoc);
                Assert.AreEqual(smpB.Bool("isSpaceMountPack", false), smpBefore.IsSpaceMountPack);
                Assert.AreEqual(smpB.Int("mountCount", -1), smpBefore.MountCount);
                Assert.AreEqual(smpB.Int("tubesCount", -1), smpBefore.TubesCount);
                Assert.AreEqual(smpB.Int("laserCount", -1), smpBefore.LaserCount);
                Assert.AreEqual(smpB.Int("spinalCount", -1), smpBefore.SpinalCount);
                Assert.AreEqual(smpB.Int("pointDefenceCount", -1), smpBefore.PointDefenceCount);
                AssertSmpList(smpB["unknownFamilyMountIds"], smpBefore.UnknownFamilyMountIds);
                AssertSmpList(smpB["missingFamilies"], smpBefore.MissingFamilies);
                Assert.AreEqual(smpB.Int("familyCoveragePct", -1), smpBefore.FamilyCoveragePct);
                Assert.AreEqual(smpB["maxReachKm"].AsDouble(-1), smpBefore.MaxReachKm, 0.01);
                Assert.AreEqual(smpB.Int("peakSustainedDpm", -1), smpBefore.PeakSustainedDpm);
                AssertSmpList(smpB["overheatingLaserIds"], smpBefore.OverheatingLaserIds);
                Assert.AreEqual(smpB.Int("totalErrors", -1), smpBefore.TotalErrors);
                Assert.AreEqual(smpB.Int("totalWarnings", -1), smpBefore.TotalWarnings);
                Assert.AreEqual(smpB.Int("autoFixableCount", -1), smpBefore.AutoFixableCount);
                Assert.AreEqual(smpB.Int("readinessScore", -1), smpBefore.ReadinessScore);
                Assert.AreEqual(smpB.Str("grade", ""), smpBefore.Grade);
                Assert.AreEqual(smpB.Bool("readyForRelease", true), smpBefore.ReadyForRelease);

                var smpA = smpSec["afterHeal"];
                var smpHeal = TacSimSpaceMountBallisticsModel.HealPack(smpDoc);
                Assert.AreEqual(smpA.Bool("changed", false), smpHeal.Changed);
                Assert.AreEqual(smpA.Int("repairedUnknownFamilies", -1), smpHeal.RepairedUnknownFamilies);
                Assert.AreEqual(smpA.Int("normalizedBoundFields", -1), smpHeal.NormalizedBoundFields);
                Assert.AreEqual(smpA.Int("clampedThermalLasers", -1), smpHeal.ClampedThermalLasers);
                Assert.AreEqual(smpA.Int("synthesizedFamilyMounts", -1), smpHeal.SynthesizedFamilyMounts);
                AssertSmpList(smpA["synthesizedMountIds"], smpHeal.SynthesizedMountIds);
                Assert.AreEqual(smpA.Int("totalActions", -1), smpHeal.TotalActions);

                var smpLaserDef = smpHeal.Doc["entries"]["tacsim.space_mount.overheated_laser"]["def"];
                Assert.AreEqual(smpA.Int("overheatedLaserHeatAfter", -1), smpLaserDef["family"]["laser"].Int("heat_per_shot_permille", -1));
                Assert.AreEqual(smpA.Int("overheatedLaserHeatPerMinAfter", -1), TacSimSpaceMountBallisticsModel.Analyze(smpLaserDef).HeatPerMinPermille);
                var smpTubesDef = smpHeal.Doc["entries"]["tacsim.space_mount.weak_tubes"]["def"]["family"]["tubes"];
                Assert.AreEqual(smpA.Int("weakTubesReloadAfter", -1), smpTubesDef.Int("reload_ms", -1));
                Assert.AreEqual(smpA.Int("weakTubesDvAfter", -1), smpTubesDef.Int("dv_mps", -1));
                Assert.AreEqual(smpA.Str("brokenSpinalFamilyAfter", ""), TacSimSpaceMountBallisticsModel.Analyze(smpHeal.Doc["entries"]["tacsim.space_mount.broken_spinal"]["def"]).FamilyKind);

                var smpAfter = TacSimSpaceMountBallisticsModel.AnalyzePackReadiness(smpHeal.Doc);
                Assert.AreEqual(smpA.Int("mountCountAfter", -1), smpAfter.MountCount);
                Assert.AreEqual(smpA.Int("tubesCountAfter", -1), smpAfter.TubesCount);
                Assert.AreEqual(smpA.Int("laserCountAfter", -1), smpAfter.LaserCount);
                Assert.AreEqual(smpA.Int("spinalCountAfter", -1), smpAfter.SpinalCount);
                Assert.AreEqual(smpA.Int("pointDefenceCountAfter", -1), smpAfter.PointDefenceCount);
                Assert.AreEqual(smpA.Int("familyCoveragePctAfter", -1), smpAfter.FamilyCoveragePct);
                Assert.AreEqual(smpA.Int("totalErrorsAfter", -1), smpAfter.TotalErrors);
                Assert.AreEqual(smpA.Int("totalWarningsAfter", -1), smpAfter.TotalWarnings);
                Assert.AreEqual(smpA.Int("readinessScoreAfter", -1), smpAfter.ReadinessScore);
                Assert.AreEqual(smpA.Str("gradeAfter", ""), smpAfter.Grade);
                Assert.AreEqual(smpA.Bool("readyForReleaseAfter", false), smpAfter.ReadyForRelease);
                Assert.AreEqual(smpA.Int("autoFixableCountAfter", -1), smpAfter.AutoFixableCount);
                Assert.AreEqual(smpA.Bool("secondRunChanged", true), TacSimSpaceMountBallisticsModel.HealPack(smpHeal.Doc).Changed);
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
                Assert.AreEqual(sewB.Str("grade", ""), sewBefore.Grade);
                Assert.AreEqual(sewB.Bool("readyForRelease", true), sewBefore.ReadyForRelease);

                var sewA = sewSec["afterHeal"];
                var sewHeal = TacSimSensorEwMatrixModel.HealPack(sewDoc);
                Assert.AreEqual(sewA.Bool("changed", false), sewHeal.Changed);
                Assert.AreEqual(sewA.Int("resolvedDualRoleConflicts", -1), sewHeal.ResolvedDualRoleConflicts);
                Assert.AreEqual(sewA.Int("repairedEwFloorFields", -1), sewHeal.RepairedEwFloorFields);
                Assert.AreEqual(sewA.Int("normalizedSensorFields", -1), sewHeal.NormalizedSensorFields);
                Assert.AreEqual(sewA.Int("cappedOverCancellingFilters", -1), sewHeal.CappedOverCancellingFilters);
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
                Assert.AreEqual(sewA.Str("gradeAfter", ""), sewAfter.Grade);
                Assert.AreEqual(sewA.Bool("readyForReleaseAfter", false), sewAfter.ReadyForRelease);
                Assert.AreEqual(sewA.Int("autoFixableCountAfter", -1), sewAfter.AutoFixableCount);
                Assert.AreEqual(sewA.Bool("secondRunChanged", true), TacSimSensorEwMatrixModel.HealPack(sewHeal.Doc).Changed);
            }

            // Unified Ship Flight & Logistics Readiness Scorecard & 5-Stage Healer (engine #86)
            {
                var sflSec = fx["shipFlightLogisticsReadinessAndHealer"];
                var sflDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.frontier_hauler"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.unit.frontier_hauler"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Frontier Hauler"",
                                ""class"": ""hauler"",
                                ""logistics"": {
                                    ""dry_mass_t"": 0,
                                    ""berths"": 0,
                                    ""occupant_allowance_kg"": 1500,
                                    ""payload_ceiling_kg"": 90000,
                                    ""stowage"": {
                                        ""cargo"": { ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 100000, ""si.volume_l"": 120000 } },
                                        ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 5000 } },
                                        ""provisions"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 10, ""si.volume_l"": 25 } }
                                    },
                                    ""drive"": {
                                        ""class"": ""coast_hauler"",
                                        ""law"": { ""flip"": { ""accel_mg"": 1000, ""exhaust_kms"": 26833, ""landing_accel_mg"": 20 } }
                                    }
                                }
                            }
                        }
                    }
                }");

                var sflB = sflSec["beforeHeal"];
                var sflBefore = TacSimShipLogisticsRailAuditModel.AnalyzeFlightReadiness(sflDoc, "inner_corridor");
                Assert.AreEqual(sflB.Bool("hasLogistics", false), sflBefore.HasLogistics);
                Assert.AreEqual(sflB.Bool("dryMassInvalid", false), sflBefore.DryMassInvalid);
                Assert.AreEqual(sflB.Bool("cannotLandOnCeres", false), sflBefore.CannotLandOnCeres);
                Assert.AreEqual(sflB.Bool("missingDriveLaw", true), sflBefore.MissingDriveLaw);
                Assert.AreEqual(sflB.Int("totalErrors", -1), sflBefore.TotalErrors);
                Assert.AreEqual(sflB.Int("totalWarnings", -1), sflBefore.TotalWarnings);
                Assert.AreEqual(sflB.Int("autoFixableCount", -1), sflBefore.AutoFixableCount);
                Assert.AreEqual(sflB.Int("readinessScore", -1), sflBefore.ReadinessScore);
                Assert.AreEqual(sflB.Str("grade", ""), sflBefore.Grade);
                Assert.AreEqual(sflB.Bool("readyForFlight", true), sflBefore.ReadyForFlight);

                var sflA = sflSec["afterHeal"];
                var sflHeal = TacSimShipLogisticsRailAuditModel.HealFlightLogistics(sflDoc, "inner_corridor");
                Assert.AreEqual(sflA.Bool("changed", false), sflHeal.Changed);
                Assert.AreEqual(sflA.Int("repairedDryMass", -1), sflHeal.RepairedDryMass);
                Assert.AreEqual(sflA.Int("synthesizedDriveLaw", -1), sflHeal.SynthesizedDriveLaw);
                Assert.AreEqual(sflA.Int("repairedRailFields", -1), sflHeal.RepairedRailFields);
                Assert.AreEqual(sflA.Int("boostedLandingThrusters", -1), sflHeal.BoostedLandingThrusters);
                Assert.AreEqual(sflA.Bool("missionResized", false), sflHeal.MissionResized);
                Assert.AreEqual(sflA.Int("totalActions", -1), sflHeal.TotalActions);

                var sflAfter = TacSimShipLogisticsRailAuditModel.AnalyzeFlightReadiness(sflHeal.Doc, "inner_corridor");
                Assert.AreEqual(sflA["dryMassTAfter"].AsDouble(-1), sflAfter.Rail.DryMassT, 0.01);
                Assert.AreEqual(sflA.Int("effectiveLandingMgAfter", -1), sflAfter.Rail.EffectiveLandingMg);
                Assert.AreEqual(sflA["propellantTankTAfter"].AsDouble(-1), sflAfter.Envelope.PropellantTankT, 0.01);
                Assert.AreEqual(sflA.Int("provisionsKgAfter", -1), sflAfter.Envelope.ProvisionsKg);
                Assert.AreEqual(sflA.Long("payloadCeilingKgAfter", -1), sflAfter.Rail.PayloadCeilingKg);
                Assert.AreEqual(sflA.Int("totalErrorsAfter", -1), sflAfter.TotalErrors);
                Assert.AreEqual(sflA.Int("totalWarningsAfter", -1), sflAfter.TotalWarnings);
                Assert.AreEqual(sflA.Int("readinessScoreAfter", -1), sflAfter.ReadinessScore);
                Assert.AreEqual(sflA.Str("gradeAfter", ""), sflAfter.Grade);
                Assert.AreEqual(sflA.Bool("readyForFlightAfter", false), sflAfter.ReadyForFlight);
                Assert.AreEqual(sflA.Int("autoFixableCountAfter", -1), sflAfter.AutoFixableCount);
                Assert.AreEqual(sflA.Bool("secondRunChanged", true), TacSimShipLogisticsRailAuditModel.HealFlightLogistics(sflHeal.Doc, "inner_corridor").Changed);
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
                Assert.AreEqual(rtmRB.Str("grade", ""), rtmResBefore.Grade);
                Assert.AreEqual(rtmRB.Bool("readyForRelease", true), rtmResBefore.ReadyForRelease);

                var rtmRA = rtmSec["resourceAfter"];
                var rtmResHeal = TacSimResourceToolAuditModel.HealResourceTable(rtmResDoc, rtmGoods);
                Assert.AreEqual(rtmRA.Bool("changed", false), rtmResHeal.Changed);
                Assert.AreEqual(rtmRA.Int("repairedMetadataRows", -1), rtmResHeal.RepairedMetadataRows);
                Assert.AreEqual(rtmRA.Int("normalizedScaleRows", -1), rtmResHeal.NormalizedScaleRows);
                Assert.AreEqual(rtmRA.Int("normalizedCodeRows", -1), rtmResHeal.NormalizedCodeRows);
                Assert.AreEqual(rtmRA.Int("synthesizedFamilyRows", -1), rtmResHeal.SynthesizedFamilyRows);
                AssertRtmList(rtmRA["synthesizedFamilies"], rtmResHeal.SynthesizedFamilies);
                Assert.AreEqual(rtmRA.Int("totalActions", -1), rtmResHeal.TotalActions);

                var rtmResAfter = TacSimResourceToolAuditModel.AnalyzeResourceTableReadiness(rtmResHeal.Doc, rtmGoods);
                Assert.AreEqual(rtmRA.Int("resourceCountAfter", -1), rtmResAfter.ResourceCount);
                Assert.AreEqual(rtmRA.Int("goodsFamilyCoveragePctAfter", -1), rtmResAfter.GoodsFamilyCoveragePct);
                Assert.AreEqual(rtmRA.Int("totalErrorsAfter", -1), rtmResAfter.TotalErrors);
                Assert.AreEqual(rtmRA.Int("totalWarningsAfter", -1), rtmResAfter.TotalWarnings);
                Assert.AreEqual(rtmRA.Int("readinessScoreAfter", -1), rtmResAfter.ReadinessScore);
                Assert.AreEqual(rtmRA.Str("gradeAfter", ""), rtmResAfter.Grade);
                Assert.AreEqual(rtmRA.Bool("readyForReleaseAfter", false), rtmResAfter.ReadyForRelease);
                Assert.AreEqual(rtmRA.Int("autoFixableCountAfter", -1), rtmResAfter.AutoFixableCount);
                Assert.AreEqual(rtmRA.Bool("secondRunChanged", true), TacSimResourceToolAuditModel.HealResourceTable(rtmResHeal.Doc, rtmGoods).Changed);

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
                Assert.AreEqual(rtmTB.Str("grade", ""), rtmToolBefore.Grade);
                Assert.AreEqual(rtmTB.Bool("readyForRelease", true), rtmToolBefore.ReadyForRelease);

                var rtmTA = rtmSec["toolAfter"];
                var rtmToolHeal = TacSimResourceToolAuditModel.HealMiningTool(rtmToolDoc, 8);
                Assert.AreEqual(rtmTA.Bool("changed", false), rtmToolHeal.Changed);
                Assert.AreEqual(rtmTA.Int("repairedMetadata", -1), rtmToolHeal.RepairedMetadata);
                Assert.AreEqual(rtmTA.Int("synthesizedRole", -1), rtmToolHeal.SynthesizedRole);
                Assert.AreEqual(rtmTA.Int("repairedRoleParams", -1), rtmToolHeal.RepairedRoleParams);
                Assert.AreEqual(rtmTA.Int("normalizedSortieFields", -1), rtmToolHeal.NormalizedSortieFields);
                Assert.AreEqual(rtmTA.Int("totalActions", -1), rtmToolHeal.TotalActions);

                var rtmBat = rtmToolHeal.Doc["role"]["battery"];
                Assert.AreEqual(rtmTA.Str("toolIdAfter", ""), rtmToolHeal.Doc.Str("id", ""));
                Assert.AreEqual(rtmTA.Int("capacityAfter", -1), rtmBat.Int("capacity_cu", -1));
                Assert.AreEqual(rtmTA.Int("rechargeAfter", -1), rtmBat.Int("bay_recharge_cu_per_ic_hour", -1));
                Assert.AreEqual(rtmTA.Int("driveDrawAfter", -1), rtmBat.Int("drive_cu_per_nominal_cell", -1));
                Assert.AreEqual(rtmTA.Int("reserveAfter", -1), rtmBat.Int("reserve_permille", -1));

                var rtmToolAfter = TacSimResourceToolAuditModel.AnalyzeMiningToolReadiness(rtmToolHeal.Doc, 8);
                Assert.AreEqual(rtmTA.Int("totalErrorsAfter", -1), rtmToolAfter.TotalErrors);
                Assert.AreEqual(rtmTA.Int("totalWarningsAfter", -1), rtmToolAfter.TotalWarnings);
                Assert.AreEqual(rtmTA.Int("readinessScoreAfter", -1), rtmToolAfter.ReadinessScore);
                Assert.AreEqual(rtmTA.Str("gradeAfter", ""), rtmToolAfter.Grade);
                Assert.AreEqual(rtmTA.Bool("readyForReleaseAfter", false), rtmToolAfter.ReadyForRelease);
                Assert.AreEqual(rtmTA.Int("autoFixableCountAfter", -1), rtmToolAfter.AutoFixableCount);
                Assert.AreEqual(rtmTA.Bool("secondRunChanged", true), TacSimResourceToolAuditModel.HealMiningTool(rtmToolHeal.Doc, 8).Changed);
            }

            // Outer Bodies & Asteroid Cluster Pack Readiness Scorecard & 6-Stage Healer (engine #88)
            {
                var obhSec = fx["outerBodiesAndClusterReadinessHealer"];
                void AssertObhList(JsonNode arrNode, List<string> actual)
                {
                    var expected = arrNode.AsArray();
                    Assert.IsNotNull(expected);
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (int i = 0; i < expected.Count; i++)
                        Assert.AreEqual(expected[i].AsString(), actual[i]);
                }

                var obhDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.sky.outer_bodies"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""broken_cluster"": {
                            ""kind"": ""body"",
                            ""def"": {
                                ""outer_kind"": ""asteroid_cluster"",
                                ""orbit_au"": 0,
                                ""period_days"": 0,
                                ""phase_deg_at_epoch"": 15,
                                ""radius_km"": 0,
                                ""surface_mg"": 0,
                                ""zone"": ""deep_void"",
                                ""ore_families"": [""unobtainium""],
                                ""spectral_classes"": [""z_type""],
                                ""elements"": []
                            }
                        },
                        ""rogue_moon"": {
                            ""kind"": ""body"",
                            ""def"": {
                                ""outer_kind"": ""moon"",
                                ""parent"": ""planet_x"",
                                ""orbit_au"": 0.01,
                                ""period_days"": 0,
                                ""phase_deg_at_epoch"": 90,
                                ""epoch_ic"": 74152540800,
                                ""radius_km"": 1200,
                                ""surface_mg"": 90,
                                ""elements"": [[74152540800, 0.01, 0.01, 1.0, 0, 0, 90, 50.0]]
                            }
                        },
                        ""sub_moon"": {
                            ""kind"": ""body"",
                            ""def"": {
                                ""outer_kind"": ""moon"",
                                ""parent"": ""rogue_moon"",
                                ""orbit_au"": 0.002,
                                ""period_days"": 2.0,
                                ""phase_deg_at_epoch"": 45,
                                ""epoch_ic"": 74152540800,
                                ""radius_km"": 300,
                                ""surface_mg"": 15,
                                ""elements"": [[74152540800, 0.002, 0.01, 1.0, 0, 0, 45, 180.0]]
                            }
                        }
                    }
                }");

                var obhB = obhSec["beforeHeal"];
                var obhBefore = TacSimOuterBodiesModel.AnalyzeOuterBodiesReadiness(obhDoc);
                Assert.AreEqual(obhB.Int("bodyCount", -1), obhBefore.BodyCount);
                Assert.AreEqual(obhB.Int("planetCount", -1), obhBefore.PlanetCount);
                Assert.AreEqual(obhB.Int("moonCount", -1), obhBefore.MoonCount);
                Assert.AreEqual(obhB.Int("clusterCount", -1), obhBefore.ClusterCount);
                Assert.AreEqual(obhB.Int("coreClusterCount", -1), obhBefore.CoreClusterCount);
                Assert.AreEqual(obhB.Int("frontierClusterCount", -1), obhBefore.FrontierClusterCount);
                AssertObhList(obhB["coveredOreFamilies"], obhBefore.CoveredOreFamilies);
                AssertObhList(obhB["missingOreFamilies"], obhBefore.MissingOreFamilies);
                AssertObhList(obhB["coveredSpectralClasses"], obhBefore.CoveredSpectralClasses);
                AssertObhList(obhB["missingSpectralClasses"], obhBefore.MissingSpectralClasses);
                Assert.AreEqual(obhB.Int("schemaErrorCount", -1), obhBefore.SchemaErrorCount);
                Assert.AreEqual(obhB.Int("schemaWarningCount", -1), obhBefore.SchemaWarningCount);
                Assert.AreEqual(obhB.Int("coverageGapCount", -1), obhBefore.CoverageGapCount);
                Assert.AreEqual(obhB.Int("totalErrorCount", -1), obhBefore.TotalErrorCount);
                Assert.AreEqual(obhB.Int("totalWarningCount", -1), obhBefore.TotalWarningCount);
                Assert.AreEqual(obhB.Int("autoFixableCount", -1), obhBefore.AutoFixableCount);
                Assert.AreEqual(obhB.Int("readinessScore", -1), obhBefore.ReadinessScore);
                Assert.AreEqual(obhB.Str("readinessGrade", ""), obhBefore.ReadinessGrade);
                Assert.AreEqual(obhB.Bool("readyForRelease", true), obhBefore.ReadyForRelease);

                var obhA = obhSec["afterHeal"];
                var obhHealedDoc = TacSimOuterBodiesModel.HealOuterBodiesPack(obhDoc, out var obhHeal);
                Assert.AreEqual(obhA.Int("repairedParents", -1), obhHeal.RepairedParents);
                Assert.AreEqual(obhA.Int("repairedOrbitsAndPeriods", -1), obhHeal.RepairedOrbitsAndPeriods);
                Assert.AreEqual(obhA.Int("repairedElements", -1), obhHeal.RepairedElements);
                Assert.AreEqual(obhA.Int("repairedMetadata", -1), obhHeal.RepairedMetadata);
                Assert.AreEqual(obhA.Int("synthesizedPresets", -1), obhHeal.SynthesizedPresets);
                Assert.AreEqual(obhA.Int("filledCoverageGaps", -1), obhHeal.FilledCoverageGaps);
                Assert.AreEqual(obhA.Int("totalChanges", -1), obhHeal.TotalChanges);

                var obhAfter = obhHeal.AfterReadiness;
                Assert.AreEqual(obhA.Int("bodyCountAfter", -1), obhAfter.BodyCount);
                Assert.AreEqual(obhA.Int("planetCountAfter", -1), obhAfter.PlanetCount);
                Assert.AreEqual(obhA.Int("moonCountAfter", -1), obhAfter.MoonCount);
                Assert.AreEqual(obhA.Int("clusterCountAfter", -1), obhAfter.ClusterCount);
                Assert.AreEqual(obhA.Int("coreClusterCountAfter", -1), obhAfter.CoreClusterCount);
                Assert.AreEqual(obhA.Int("frontierClusterCountAfter", -1), obhAfter.FrontierClusterCount);
                AssertObhList(obhA["coveredOreFamiliesAfter"], obhAfter.CoveredOreFamilies);
                AssertObhList(obhA["coveredSpectralClassesAfter"], obhAfter.CoveredSpectralClasses);
                Assert.AreEqual(obhA.Int("totalErrorCountAfter", -1), obhAfter.TotalErrorCount);
                Assert.AreEqual(obhA.Int("totalWarningCountAfter", -1), obhAfter.TotalWarningCount);
                Assert.AreEqual(obhA.Int("autoFixableCountAfter", -1), obhAfter.AutoFixableCount);
                Assert.AreEqual(obhA.Int("readinessScoreAfter", -1), obhAfter.ReadinessScore);
                Assert.AreEqual(obhA.Str("readinessGradeAfter", ""), obhAfter.ReadinessGrade);
                Assert.AreEqual(obhA.Bool("readyForReleaseAfter", false), obhAfter.ReadyForRelease);

                Assert.AreEqual(obhA["brokenClusterOrbitAfter"].AsDouble(-1), obhHealedDoc["entries"]["broken_cluster"]["def"].Double("orbit_au", -1), 0.001);
                Assert.AreEqual(obhA["brokenClusterPeriodAfter"].AsDouble(-1), obhHealedDoc["entries"]["broken_cluster"]["def"].Double("period_days", -1), 0.001);
                Assert.AreEqual(obhA.Str("rogueMoonParentAfter", ""), obhHealedDoc["entries"]["rogue_moon"]["def"].Str("parent", ""));
                Assert.AreEqual(obhA["rogueMoonPeriodAfter"].AsDouble(-1), obhHealedDoc["entries"]["rogue_moon"]["def"].Double("period_days", -1), 0.001);
                Assert.AreEqual(obhA.Str("subMoonParentAfter", ""), obhHealedDoc["entries"]["sub_moon"]["def"].Str("parent", ""));
                TacSimOuterBodiesModel.HealOuterBodiesPack(obhHealedDoc, out var obhSecond);
                Assert.AreEqual(obhA.Int("secondRunTotalChanges", -1), obhSecond.TotalChanges);
            }

            // Governed Hardware Pack Compliance Readiness Scorecard & 5-Stage Healer (engine #89)
            {
                var ghpSec = fx["governedHardwarePackReadinessAndHealer"];
                void AssertGhpList(JsonNode arrNode, List<string> actual)
                {
                    var expected = arrNode.AsArray();
                    Assert.IsNotNull(expected);
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (int i = 0; i < expected.Count; i++)
                        Assert.AreEqual(expected[i].AsString(), actual[i]);
                }

                var ghpGoods = new List<StudioGoodEntry>
                {
                    new StudioGoodEntry { Id = "instrument_boards", Label = "Instrument Boards", Family = "electronics", ReferenceMajor = 500 },
                    new StudioGoodEntry { Id = "strategic_ore", Label = "Strategic Ore", Family = "strategic_ore", ReferenceMajor = 200 },
                };
                var ghpDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.governed_hardware"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.hardware.catalogue"": {
                            ""kind"": ""hardware_catalogue"",
                            ""def"": {
                                ""format"": 1,
                                ""instrument"": ""tacsim.credit"",
                                ""scale"": 2,
                                ""tank"": """",
                                ""tank_minor"": 0,
                                ""core_minor"": [50000, 40000, 30000],
                                ""integration_permille"": 1500,
                                ""fitting_minor"": 5000,
                                ""ungovern_minor"": 0,
                                ""monthly_dies"": [0, 8, 16],
                                ""die_chain"": [
                                    [
                                        { ""good"": ""tacsim.electronics"", ""units"": 1 },
                                        { ""good"": ""bogus_chip"", ""units"": 2 }
                                    ],
                                    [
                                        { ""good"": ""strategic_ore"", ""units"": 2 },
                                        { ""good"": ""instrument_boards"", ""units"": 2 }
                                    ],
                                    []
                                ]
                            }
                        },
                        ""core_weird"": {
                            ""kind"": ""hardware_recipe"",
                            ""def"": {
                                ""format"": 1,
                                ""label"": """",
                                ""process"": ""overclock"",
                                ""work_units"": [8, 4, 0]
                            }
                        }
                    }
                }");

                var ghpB = ghpSec["beforeHeal"];
                var ghpBefore = TacSimHardwareRelayModel.AnalyzePackReadiness(ghpDoc, ghpGoods);
                Assert.AreEqual(ghpB.Bool("isGovernedHardwarePack", false), ghpBefore.IsGovernedHardwarePack);
                Assert.AreEqual(ghpB.Int("catalogueCount", -1), ghpBefore.CatalogueCount);
                Assert.AreEqual(ghpB.Int("recipeCount", -1), ghpBefore.RecipeCount);
                AssertGhpList(ghpB["coveredProcesses"], ghpBefore.CoveredProcesses);
                AssertGhpList(ghpB["missingProcesses"], ghpBefore.MissingProcesses);
                AssertGhpList(ghpB["duplicateProcesses"], ghpBefore.DuplicateProcesses);
                Assert.AreEqual(ghpB.Int("catalogueWarningCount", -1), ghpBefore.CatalogueWarningCount);
                Assert.AreEqual(ghpB.Int("recipeWarningCount", -1), ghpBefore.RecipeWarningCount);
                Assert.AreEqual(ghpB.Int("emptyDieChainTierCount", -1), ghpBefore.EmptyDieChainTierCount);
                Assert.AreEqual(ghpB.Int("unknownDieChainGoodCount", -1), ghpBefore.UnknownDieChainGoodCount);
                Assert.AreEqual(ghpB.Int("totalErrors", -1), ghpBefore.TotalErrors);
                Assert.AreEqual(ghpB.Int("totalWarnings", -1), ghpBefore.TotalWarnings);
                Assert.AreEqual(ghpB.Int("autoFixableCount", -1), ghpBefore.AutoFixableCount);
                Assert.AreEqual(ghpB.Int("readinessScore", -1), ghpBefore.ReadinessScore);
                Assert.AreEqual(ghpB.Str("grade", ""), ghpBefore.Grade);
                Assert.AreEqual(ghpB.Bool("readyForRelease", true), ghpBefore.ReadyForRelease);

                var ghpA = ghpSec["afterHeal"];
                var ghpHeal = TacSimHardwareRelayModel.HealPack(ghpDoc, ghpGoods);
                Assert.AreEqual(ghpA.Bool("changed", false), ghpHeal.Changed);
                Assert.AreEqual(ghpA.Int("synthesizedCatalogue", -1), ghpHeal.SynthesizedCatalogue);
                Assert.AreEqual(ghpA.Int("repairedCatalogues", -1), ghpHeal.RepairedCatalogues);
                Assert.AreEqual(ghpA.Int("seededDieChainTiers", -1), ghpHeal.SeededDieChainTiers);
                Assert.AreEqual(ghpA.Int("repairedRecipes", -1), ghpHeal.RepairedRecipes);
                Assert.AreEqual(ghpA.Int("synthesizedRecipes", -1), ghpHeal.SynthesizedRecipes);
                Assert.AreEqual(ghpA.Int("totalActions", -1), ghpHeal.TotalActions);

                var ghpAfter = ghpHeal.AfterReadiness;
                Assert.AreEqual(ghpA.Int("catalogueCountAfter", -1), ghpAfter.CatalogueCount);
                Assert.AreEqual(ghpA.Int("recipeCountAfter", -1), ghpAfter.RecipeCount);
                AssertGhpList(ghpA["coveredProcessesAfter"], ghpAfter.CoveredProcesses);
                AssertGhpList(ghpA["missingProcessesAfter"], ghpAfter.MissingProcesses);
                AssertGhpList(ghpA["duplicateProcessesAfter"], ghpAfter.DuplicateProcesses);
                Assert.AreEqual(ghpA.Int("emptyDieChainTierCountAfter", -1), ghpAfter.EmptyDieChainTierCount);
                Assert.AreEqual(ghpA.Int("unknownDieChainGoodCountAfter", -1), ghpAfter.UnknownDieChainGoodCount);
                Assert.AreEqual(ghpA.Int("totalMonthlyDiesAfter", -1), ghpAfter.TotalMonthlyDies);
                Assert.AreEqual(ghpA.Int("totalErrorsAfter", -1), ghpAfter.TotalErrors);
                Assert.AreEqual(ghpA.Int("totalWarningsAfter", -1), ghpAfter.TotalWarnings);
                Assert.AreEqual(ghpA.Int("autoFixableCountAfter", -1), ghpAfter.AutoFixableCount);
                Assert.AreEqual(ghpA.Int("readinessScoreAfter", -1), ghpAfter.ReadinessScore);
                Assert.AreEqual(ghpA.Str("gradeAfter", ""), ghpAfter.Grade);
                Assert.AreEqual(ghpA.Bool("readyForReleaseAfter", false), ghpAfter.ReadyForRelease);

                var ghpCatDef = ghpHeal.Doc["entries"]["tacsim.hardware.catalogue"]["def"];
                var ghpExpCores = ghpA["coreMinorAfter"].AsArray();
                var ghpActCores = ghpCatDef["core_minor"].AsArray();
                for (int i = 0; i < 3; i++)
                    Assert.AreEqual(ghpExpCores[i].AsLong(-1), ghpActCores[i].AsLong(-1));
                var ghpExpDies = ghpA["monthlyDiesAfter"].AsArray();
                var ghpActDies = ghpCatDef["monthly_dies"].AsArray();
                for (int i = 0; i < 3; i++)
                    Assert.AreEqual(ghpExpDies[i].AsLong(-1), ghpActDies[i].AsLong(-1));

                Assert.AreEqual(ghpA.Bool("secondRunChanged", true), TacSimHardwareRelayModel.HealPack(ghpHeal.Doc, ghpGoods).Changed);
            }

            // Ballistics Resolution, Ammunition, Compute Core & Power Plant Pack Readiness & 4-Domain Healer (engine #90)
            {
                var bppSec = fx["ballisticsPowerPackReadinessAndHealer"];
                void AssertBppList(JsonNode arrNode, List<string> actual)
                {
                    var expected = arrNode.AsArray();
                    Assert.IsNotNull(expected);
                    Assert.AreEqual(expected.Count, actual.Count);
                    for (int i = 0; i < expected.Count; i++)
                        Assert.AreEqual(expected[i].AsString(), actual[i]);
                }

                var bppDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.ballistics_power_mix"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.resolution.broken"": {
                            ""kind"": ""resolution"",
                            ""def"": {
                                ""label"": """",
                                ""p_min"": 800,
                                ""p_max"": 200,
                                ""hit_curve"": [[2000, 700], [500, 400], [600, 100]],
                                ""error_terms"": {
                                    ""shooter_speed"": -10,
                                    ""target_lateral_speed"": 800,
                                    ""gunnery"": 1000,
                                    ""sensor_condition"": 500
                                }
                            }
                        },
                        ""tacsim.ammunition.weak_beam"": {
                            ""kind"": ""ammunition"",
                            ""def"": {
                                ""label"": """",
                                ""damage"": 3,
                                ""penetration_class"": ""beam"",
                                ""count_per_load"": 0
                            }
                        },
                        ""tacsim.core.weird"": {
                            ""kind"": ""core"",
                            ""def"": {
                                ""label"": """",
                                ""class"": ""IV""
                            }
                        },
                        ""tacsim.plant.broken"": {
                            ""kind"": ""plant"",
                            ""def"": {
                                ""label"": """",
                                ""mass_kg"": 0,
                                ""states"": [""online"", ""online""]
                            }
                        }
                    }
                }");

                var bppB = bppSec["beforeHeal"];
                var bppBefore = TacSimBallisticsPowerModel.AnalyzePackReadiness(bppDoc);
                Assert.AreEqual(bppB.Bool("isBallisticsPowerPack", false), bppBefore.IsBallisticsPowerPack);
                Assert.AreEqual(bppB.Int("resolutionCount", -1), bppBefore.ResolutionCount);
                Assert.AreEqual(bppB.Int("ammunitionCount", -1), bppBefore.AmmunitionCount);
                Assert.AreEqual(bppB.Int("coreCount", -1), bppBefore.CoreCount);
                Assert.AreEqual(bppB.Int("plantCount", -1), bppBefore.PlantCount);
                Assert.AreEqual(bppB.Int("totalEntries", -1), bppBefore.TotalEntries);
                AssertBppList(bppB["coveredCoreClasses"], bppBefore.CoveredCoreClasses);
                AssertBppList(bppB["missingCoreClasses"], bppBefore.MissingCoreClasses);
                Assert.AreEqual(bppB.Bool("hasGovernedCore", true), bppBefore.HasGovernedCore);
                Assert.AreEqual(bppB.Bool("hasUngovernedCore", true), bppBefore.HasUngovernedCore);
                AssertBppList(bppB["coveredPlantTiers"], bppBefore.CoveredPlantTiers);
                AssertBppList(bppB["missingPlantTiers"], bppBefore.MissingPlantTiers);
                Assert.AreEqual(bppB.Int("totalErrors", -1), bppBefore.TotalErrors);
                Assert.AreEqual(bppB.Int("totalWarnings", -1), bppBefore.TotalWarnings);
                Assert.AreEqual(bppB.Int("autoFixableCount", -1), bppBefore.AutoFixableCount);
                Assert.AreEqual(bppB.Int("readinessScore", -1), bppBefore.ReadinessScore);
                Assert.AreEqual(bppB.Str("grade", ""), bppBefore.Grade);
                Assert.AreEqual(bppB.Bool("readyForRelease", true), bppBefore.ReadyForRelease);

                var bppA = bppSec["afterHeal"];
                var bppHeal = TacSimBallisticsPowerModel.HealPack(bppDoc);
                Assert.AreEqual(bppA.Bool("changed", false), bppHeal.Changed);
                Assert.AreEqual(bppA.Int("repairedResolutions", -1), bppHeal.RepairedResolutions);
                Assert.AreEqual(bppA.Int("repairedAmmunition", -1), bppHeal.RepairedAmmunition);
                Assert.AreEqual(bppA.Int("repairedCores", -1), bppHeal.RepairedCores);
                Assert.AreEqual(bppA.Int("synthesizedCores", -1), bppHeal.SynthesizedCores);
                Assert.AreEqual(bppA.Int("repairedPlants", -1), bppHeal.RepairedPlants);
                Assert.AreEqual(bppA.Int("synthesizedPlants", -1), bppHeal.SynthesizedPlants);
                Assert.AreEqual(bppA.Int("totalActions", -1), bppHeal.TotalActions);

                var bppAfter = bppHeal.AfterReadiness;
                Assert.AreEqual(bppA.Int("resolutionCountAfter", -1), bppAfter.ResolutionCount);
                Assert.AreEqual(bppA.Int("ammunitionCountAfter", -1), bppAfter.AmmunitionCount);
                Assert.AreEqual(bppA.Int("coreCountAfter", -1), bppAfter.CoreCount);
                Assert.AreEqual(bppA.Int("plantCountAfter", -1), bppAfter.PlantCount);
                Assert.AreEqual(bppA.Int("totalEntriesAfter", -1), bppAfter.TotalEntries);
                AssertBppList(bppA["coveredCoreClassesAfter"], bppAfter.CoveredCoreClasses);
                Assert.AreEqual(bppA.Bool("hasGovernedCoreAfter", false), bppAfter.HasGovernedCore);
                Assert.AreEqual(bppA.Bool("hasUngovernedCoreAfter", false), bppAfter.HasUngovernedCore);
                AssertBppList(bppA["coveredPlantTiersAfter"], bppAfter.CoveredPlantTiers);
                Assert.AreEqual(bppA.Int("totalErrorsAfter", -1), bppAfter.TotalErrors);
                Assert.AreEqual(bppA.Int("totalWarningsAfter", -1), bppAfter.TotalWarnings);
                Assert.AreEqual(bppA.Int("autoFixableCountAfter", -1), bppAfter.AutoFixableCount);
                Assert.AreEqual(bppA.Int("readinessScoreAfter", -1), bppAfter.ReadinessScore);
                Assert.AreEqual(bppA.Str("gradeAfter", ""), bppAfter.Grade);
                Assert.AreEqual(bppA.Bool("readyForReleaseAfter", false), bppAfter.ReadyForRelease);

                Assert.AreEqual(bppA.Int("pMaxAfter", -1), bppHeal.Doc["entries"]["tacsim.resolution.broken"]["def"].Int("p_max", -1));
                Assert.AreEqual(bppA.Int("beamDamageAfter", -1), bppHeal.Doc["entries"]["tacsim.ammunition.weak_beam"]["def"].Int("damage", -1));
                Assert.AreEqual(bppA.Int("beamLoadAfter", -1), bppHeal.Doc["entries"]["tacsim.ammunition.weak_beam"]["def"].Int("count_per_load", -1));
                Assert.AreEqual(bppA.Str("coreClassAfter", ""), bppHeal.Doc["entries"]["tacsim.core.weird"]["def"].Str("class", ""));
                Assert.AreEqual(bppA.Int("plantMassAfter", -1), bppHeal.Doc["entries"]["tacsim.plant.broken"]["def"].Int("mass_kg", -1));
                Assert.AreEqual(bppA.Bool("secondRunChanged", true), TacSimBallisticsPowerModel.HealPack(bppHeal.Doc).Changed);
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
                Assert.AreEqual(esrRbExp.Str("grade", ""), esrRB.Grade);
                Assert.AreEqual(esrRbExp.Bool("readyForRelease", true), esrRB.ReadyForRelease);

                var esrRaExp = esrSec["raidersAfter"];
                var esrRH = TacSimEncounterStudioModel.HealEncounterSuite(esrRaidersDoc, "raiders_table", esrCat);
                Assert.AreEqual(esrRaExp.Bool("changed", false), esrRH.Changed);
                Assert.AreEqual(esrRaExp.Int("repairedSchemaFields", -1), esrRH.RepairedSchemaFields);
                Assert.AreEqual(esrRaExp.Int("tunedCampaignParties", -1), esrRH.TunedCampaignParties);
                Assert.AreEqual(esrRaExp.Int("synthesizedItems", -1), esrRH.SynthesizedItems);
                Assert.AreEqual(esrRaExp.Int("alignedVectorsAndDigests", -1), esrRH.AlignedVectorsAndDigests);
                Assert.AreEqual(esrRaExp.Int("totalActions", -1), esrRH.TotalActions);
                Assert.AreEqual(esrRaExp.Int("itemCountAfter", -1), esrRH.AfterReadiness.ItemCount);
                Assert.AreEqual(esrRaExp.Int("campaignCurveScoreAfter", -1), esrRH.AfterReadiness.CampaignCurveScore);
                Assert.AreEqual(esrRaExp.Int("totalErrorsAfter", -1), esrRH.AfterReadiness.TotalErrors);
                Assert.AreEqual(esrRaExp.Int("totalWarningsAfter", -1), esrRH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(esrRaExp.Int("autoFixableCountAfter", -1), esrRH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(esrRaExp.Int("readinessScoreAfter", -1), esrRH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(esrRaExp.Str("gradeAfter", ""), esrRH.AfterReadiness.Grade);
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
                Assert.AreEqual(esrPbExp.Str("grade", ""), esrPB.Grade);
                Assert.AreEqual(esrPbExp.Bool("readyForRelease", true), esrPB.ReadyForRelease);

                var esrPaExp = esrSec["provingAfter"];
                var esrPH = TacSimEncounterStudioModel.HealEncounterSuite(esrProvingDoc, "proving_scenarios", esrCat);
                Assert.AreEqual(esrPaExp.Bool("changed", false), esrPH.Changed);
                Assert.AreEqual(esrPaExp.Int("repairedSchemaFields", -1), esrPH.RepairedSchemaFields);
                Assert.AreEqual(esrPaExp.Int("tunedCampaignParties", -1), esrPH.TunedCampaignParties);
                Assert.AreEqual(esrPaExp.Int("synthesizedItems", -1), esrPH.SynthesizedItems);
                Assert.AreEqual(esrPaExp.Int("alignedVectorsAndDigests", -1), esrPH.AlignedVectorsAndDigests);
                Assert.AreEqual(esrPaExp.Int("totalActions", -1), esrPH.TotalActions);
                Assert.AreEqual(esrPaExp.Int("itemCountAfter", -1), esrPH.AfterReadiness.ItemCount);
                AssertEsrList(esrPaExp["coveredModesAfter"], esrPH.AfterReadiness.CoveredModes);
                AssertEsrList(esrPaExp["missingModesAfter"], esrPH.AfterReadiness.MissingModes);
                Assert.AreEqual(esrPaExp.Int("totalErrorsAfter", -1), esrPH.AfterReadiness.TotalErrors);
                Assert.AreEqual(esrPaExp.Int("totalWarningsAfter", -1), esrPH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(esrPaExp.Int("autoFixableCountAfter", -1), esrPH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(esrPaExp.Int("readinessScoreAfter", -1), esrPH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(esrPaExp.Str("gradeAfter", ""), esrPH.AfterReadiness.Grade);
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
                Assert.AreEqual(esrKbExp.Str("grade", ""), esrKB.Grade);
                Assert.AreEqual(esrKbExp.Bool("readyForRelease", true), esrKB.ReadyForRelease);

                var esrKaExp = esrSec["picketAfter"];
                var esrKH = TacSimEncounterStudioModel.HealEncounterSuite(esrPicketDoc, "picket_cast", esrCat, esrDoctrineSources);
                Assert.AreEqual(esrKaExp.Bool("changed", false), esrKH.Changed);
                Assert.AreEqual(esrKaExp.Int("repairedSchemaFields", -1), esrKH.RepairedSchemaFields);
                Assert.AreEqual(esrKaExp.Int("tunedCampaignParties", -1), esrKH.TunedCampaignParties);
                Assert.AreEqual(esrKaExp.Int("synthesizedItems", -1), esrKH.SynthesizedItems);
                Assert.AreEqual(esrKaExp.Int("alignedVectorsAndDigests", -1), esrKH.AlignedVectorsAndDigests);
                Assert.AreEqual(esrKaExp.Int("totalActions", -1), esrKH.TotalActions);
                Assert.AreEqual(esrKaExp.Int("itemCountAfter", -1), esrKH.AfterReadiness.ItemCount);
                Assert.AreEqual(esrKaExp.Str("picketEngagementVerdictAfter", ""), esrKH.AfterReadiness.PicketEngagementVerdict);
                Assert.AreEqual(esrKaExp.Int("totalErrorsAfter", -1), esrKH.AfterReadiness.TotalErrors);
                Assert.AreEqual(esrKaExp.Int("totalWarningsAfter", -1), esrKH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(esrKaExp.Int("autoFixableCountAfter", -1), esrKH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(esrKaExp.Int("readinessScoreAfter", -1), esrKH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(esrKaExp.Str("gradeAfter", ""), esrKH.AfterReadiness.Grade);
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
                    "fn helper_live(v) { return best_hostile(v); }",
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
                Assert.AreEqual(msrSbExp.Str("grade", ""), msrSB.Grade);
                Assert.AreEqual(msrSbExp.Bool("readyForRelease", true), msrSB.ReadyForRelease);

                var msrSaExp = msrSec["scriptAfter"];
                var msrSH = TacSimMindEnvelopeModel.HealMindSuite(msrScriptDoc, "mind_script");
                Assert.AreEqual(msrSaExp.Bool("changed", false), msrSH.Changed);
                Assert.AreEqual(msrSaExp.Int("repairedSchemaFields", -1), msrSH.RepairedSchemaFields);
                Assert.AreEqual(msrSaExp.Int("repairedPresetValues", -1), msrSH.RepairedPresetValues);
                Assert.AreEqual(msrSaExp.Int("prunedOrTrimmedItems", -1), msrSH.PrunedOrTrimmedItems);
                Assert.AreEqual(msrSaExp.Int("synthesizedItems", -1), msrSH.SynthesizedItems);
                Assert.AreEqual(msrSaExp.Int("syncedTriadFields", -1), msrSH.SyncedTriadFields);
                Assert.AreEqual(msrSaExp.Int("totalActions", -1), msrSH.TotalActions);
                Assert.AreEqual(msrSaExp.Int("itemCountAfter", -1), msrSH.AfterReadiness.ItemCount);
                Assert.AreEqual(msrSaExp.Int("totalErrorsAfter", -1), msrSH.AfterReadiness.TotalErrors);
                Assert.AreEqual(msrSaExp.Int("totalWarningsAfter", -1), msrSH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(msrSaExp.Int("autoFixableCountAfter", -1), msrSH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(msrSaExp.Int("readinessScoreAfter", -1), msrSH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(msrSaExp.Str("gradeAfter", ""), msrSH.AfterReadiness.Grade);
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
                Assert.AreEqual(msrEbExp.Str("grade", ""), msrEB.Grade);
                Assert.AreEqual(msrEbExp.Bool("readyForRelease", true), msrEB.ReadyForRelease);

                var msrEaExp = msrSec["envelopeAfter"];
                var msrEH = TacSimMindEnvelopeModel.HealMindSuite(msrEnvDoc, "mind_envelope");
                Assert.AreEqual(msrEaExp.Bool("changed", false), msrEH.Changed);
                Assert.AreEqual(msrEaExp.Int("repairedSchemaFields", -1), msrEH.RepairedSchemaFields);
                Assert.AreEqual(msrEaExp.Int("repairedPresetValues", -1), msrEH.RepairedPresetValues);
                Assert.AreEqual(msrEaExp.Int("prunedOrTrimmedItems", -1), msrEH.PrunedOrTrimmedItems);
                Assert.AreEqual(msrEaExp.Int("synthesizedItems", -1), msrEH.SynthesizedItems);
                Assert.AreEqual(msrEaExp.Int("syncedTriadFields", -1), msrEH.SyncedTriadFields);
                Assert.AreEqual(msrEaExp.Int("totalActions", -1), msrEH.TotalActions);
                Assert.AreEqual(msrEaExp.Str("declaredClassAfter", ""), msrEH.AfterReadiness.DeclaredClass);
                Assert.AreEqual(msrEaExp.Int("itemCountAfter", -1), msrEH.AfterReadiness.ItemCount);
                Assert.AreEqual(msrEaExp.Int("presetCountAfter", -1), msrEH.AfterReadiness.PresetCount);
                Assert.AreEqual(msrEaExp.Int("totalErrorsAfter", -1), msrEH.AfterReadiness.TotalErrors);
                Assert.AreEqual(msrEaExp.Int("totalWarningsAfter", -1), msrEH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(msrEaExp.Int("autoFixableCountAfter", -1), msrEH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(msrEaExp.Int("readinessScoreAfter", -1), msrEH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(msrEaExp.Str("gradeAfter", ""), msrEH.AfterReadiness.Grade);
                Assert.AreEqual(msrEaExp.Bool("readyForReleaseAfter", false), msrEH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(msrEaExp.Bool("secondRunChanged", true), TacSimMindEnvelopeModel.HealMindSuite(msrEH.Doc, "mind_envelope").Changed);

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
                Assert.AreEqual(msrMbExp.Str("grade", ""), msrMB.Grade);
                Assert.AreEqual(msrMbExp.Bool("readyForRelease", true), msrMB.ReadyForRelease);

                var msrMaExp = msrSec["manifestAfter"];
                var msrMH = TacSimMindEnvelopeModel.HealMindSuite(msrManDoc, "mind_manifest", msrTriad);
                Assert.AreEqual(msrMaExp.Bool("changed", false), msrMH.Changed);
                Assert.AreEqual(msrMaExp.Int("repairedSchemaFields", -1), msrMH.RepairedSchemaFields);
                Assert.AreEqual(msrMaExp.Int("repairedPresetValues", -1), msrMH.RepairedPresetValues);
                Assert.AreEqual(msrMaExp.Int("prunedOrTrimmedItems", -1), msrMH.PrunedOrTrimmedItems);
                Assert.AreEqual(msrMaExp.Int("synthesizedItems", -1), msrMH.SynthesizedItems);
                Assert.AreEqual(msrMaExp.Int("syncedTriadFields", -1), msrMH.SyncedTriadFields);
                Assert.AreEqual(msrMaExp.Int("totalActions", -1), msrMH.TotalActions);
                Assert.AreEqual(msrMaExp.Str("declaredClassAfter", ""), msrMH.AfterReadiness.DeclaredClass);
                Assert.AreEqual(msrMaExp.Int("totalErrorsAfter", -1), msrMH.AfterReadiness.TotalErrors);
                Assert.AreEqual(msrMaExp.Int("totalWarningsAfter", -1), msrMH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(msrMaExp.Int("autoFixableCountAfter", -1), msrMH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(msrMaExp.Int("readinessScoreAfter", -1), msrMH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(msrMaExp.Str("gradeAfter", ""), msrMH.AfterReadiness.Grade);
                Assert.AreEqual(msrMaExp.Bool("readyForReleaseAfter", false), msrMH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(msrMaExp.Bool("secondRunChanged", true), TacSimMindEnvelopeModel.HealMindSuite(msrMH.Doc, "mind_manifest", msrTriad).Changed);
            }

            // Unified Arena Geometry, Route & Match Fairness Readiness Scorecard & 1-Click Full Arena Healer (engine #93)
            {
                var arSec = fx["arenaReadinessAndFullHealer"];
                var arDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.broken_basin"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""tacsim.arena.broken_basin"": {
                            ""kind"": ""arena"",
                            ""def"": {
                                ""label"": ""Broken Basin"",
                                ""cols"": 256,
                                ""rows"": 256,
                                ""cell_cm"": 1000,
                                ""entry_zones"": [
                                    { ""team"": ""red"", ""x0"": 0, ""y0"": 0, ""x1"": 15, ""y1"": 255 },
                                    { ""team"": ""blue"", ""x0"": 248, ""y0"": 0, ""x1"": 255, ""y1"": 255 }
                                ],
                                ""key_spots"": [
                                    { ""name"": ""Center Pass"", ""x"": 128, ""y"": 128 },
                                    { ""name"": ""North Overlook"", ""x"": 128, ""y"": 190 }
                                ],
                                ""waypoints"": {
                                    ""nodes"": [
                                        { ""id"": ""muster_red"", ""x"": 8, ""y"": 128 },
                                        { ""id"": ""xroads"", ""x"": 128, ""y"": 128 },
                                        { ""id"": ""muster_blue"", ""x"": 248, ""y"": 128 }
                                    ],
                                    ""edges"": [
                                        [""muster_red"", ""xroads""],
                                        [""xroads"", ""xroads""],
                                        [""xroads"", ""ghost_node""]
                                    ]
                                },
                                ""modes"": [{ ""mode"": ""hold"", ""spot"": ""Deleted Spot"", ""radius_cells"": 99, ""hold_ms"": 5000 }],
                                ""tanks"": [
                                    { ""id"": ""red_1"", ""name"": ""Red 1"", ""team"": ""red"", ""x"": 8, ""y"": 128, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                    { ""id"": ""red_2"", ""name"": ""Red 2"", ""team"": ""red"", ""x"": 8, ""y"": 128, ""heading_mdeg"": -45000, ""unit"": ""tacsim.unit.line_tank"" },
                                    { ""id"": ""red_3"", ""name"": ""Red 3"", ""team"": ""red"", ""x"": 90, ""y"": 128, ""heading_mdeg"": 90000, ""unit"": ""tacsim.unit.line_tank"" },
                                    { ""id"": ""blue_1"", ""name"": ""Blue 1"", ""team"": ""blue"", ""x"": 248, ""y"": 128, ""heading_mdeg"": 270000, ""unit"": ""tacsim.unit.line_tank"" }
                                ]
                            }
                        }
                    }
                }");

                var arB = arSec["beforeHeal"];
                var arBefore = TacSimArenaRouteAuditModel.AnalyzeArenaReadiness(arDoc);
                Assert.AreEqual(arB.Bool("isArenaPack", false), arBefore.IsArenaPack);
                Assert.AreEqual(arB.Int("redSpawnCount", -1), arBefore.RedSpawnCount);
                Assert.AreEqual(arB.Int("blueSpawnCount", -1), arBefore.BlueSpawnCount);
                Assert.AreEqual(arB.Int("waypointNodeCount", -1), arBefore.WaypointNodeCount);
                Assert.AreEqual(arB.Int("waypointEdgeCount", -1), arBefore.WaypointEdgeCount);
                Assert.AreEqual(arB.Int("componentCount", -1), arBefore.ComponentCount);
                Assert.AreEqual(arB.Int("keySpotCount", -1), arBefore.KeySpotCount);
                Assert.AreEqual(arB.Int("holdModeCount", -1), arBefore.HoldModeCount);
                Assert.AreEqual(arB.Int("totalErrors", -1), arBefore.TotalErrors);
                Assert.AreEqual(arB.Int("totalWarnings", -1), arBefore.TotalWarnings);
                Assert.AreEqual(arB.Int("autoFixableCount", -1), arBefore.AutoFixableCount);
                Assert.AreEqual(arB.Int("manualActionCount", -1), arBefore.ManualActionCount);
                Assert.AreEqual(arB.Int("readinessScore", -1), arBefore.ReadinessScore);
                Assert.AreEqual(arB.Str("grade", ""), arBefore.Grade);
                Assert.AreEqual(arB.Bool("readyForRelease", true), arBefore.ReadyForRelease);

                var arA = arSec["afterHeal"];
                var arHeal = TacSimArenaRouteAuditModel.HealArenaFull(arDoc);
                Assert.AreEqual(arA.Bool("changed", false), arHeal.Changed);
                Assert.AreEqual(arA.Int("synthesizedAnchors", -1), arHeal.SynthesizedAnchors);
                Assert.AreEqual(arA.Int("connectedOffRoadSpots", -1), arHeal.ConnectedOffRoadSpots);
                Assert.AreEqual(arA.Int("healedGraphAndSpawns", -1), arHeal.HealedGraphAndSpawns);
                Assert.AreEqual(arA.Int("balancedFairnessFixes", -1), arHeal.BalancedFairnessFixes);
                Assert.AreEqual(arA.Int("totalActions", -1), arHeal.TotalActions);

                var arAfter = arHeal.AfterReadiness;
                Assert.AreEqual(arA.Int("redSpawnCountAfter", -1), arAfter.RedSpawnCount);
                Assert.AreEqual(arA.Int("blueSpawnCountAfter", -1), arAfter.BlueSpawnCount);
                Assert.AreEqual(arA.Int("waypointNodeCountAfter", -1), arAfter.WaypointNodeCount);
                Assert.AreEqual(arA.Int("waypointEdgeCountAfter", -1), arAfter.WaypointEdgeCount);
                Assert.AreEqual(arA.Int("componentCountAfter", -1), arAfter.ComponentCount);
                Assert.AreEqual(arA.Int("routeHealthScoreAfter", -1), arAfter.RouteHealthScore);
                Assert.AreEqual(arA.Int("matchFairnessScoreAfter", -1), arAfter.MatchFairnessScore);
                Assert.AreEqual(arA.Int("totalErrorsAfter", -1), arAfter.TotalErrors);
                Assert.AreEqual(arA.Int("totalWarningsAfter", -1), arAfter.TotalWarnings);
                Assert.AreEqual(arA.Int("autoFixableCountAfter", -1), arAfter.AutoFixableCount);
                Assert.AreEqual(arA.Int("readinessScoreAfter", -1), arAfter.ReadinessScore);
                Assert.AreEqual(arA.Str("gradeAfter", ""), arAfter.Grade);
                Assert.AreEqual(arA.Bool("readyForReleaseAfter", false), arAfter.ReadyForRelease);
                Assert.AreEqual(arA.Bool("secondRunChanged", true), TacSimArenaRouteAuditModel.HealArenaFull(arHeal.Doc).Changed);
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
                Assert.AreEqual(gcrB.Str("grade", ""), gcrBefore.Grade);
                Assert.AreEqual(gcrB.Bool("readyForRelease", true), gcrBefore.ReadyForRelease);

                var gcrA = gcrSec["afterHeal"];
                var gcrHeal = TacSimGoodsAuditModel.HealCatalogFull(gcrDoc);
                Assert.AreEqual(gcrA.Bool("changed", false), gcrHeal.Changed);
                Assert.AreEqual(gcrA.Int("synthesizedMeasuresAndConsumables", -1), gcrHeal.SynthesizedMeasuresAndConsumables);
                Assert.AreEqual(gcrA.Int("repairedMeasuresAndIds", -1), gcrHeal.RepairedMeasuresAndIds);
                Assert.AreEqual(gcrA.Int("clampedExtremeDensities", -1), gcrHeal.ClampedExtremeDensities);
                Assert.AreEqual(gcrA.Int("normalizedPriceTiers", -1), gcrHeal.NormalizedPriceTiers);
                Assert.AreEqual(gcrA.Int("totalActions", -1), gcrHeal.TotalActions);

                var gcrAfter = gcrHeal.AfterReadiness;
                Assert.AreEqual(gcrA.Int("totalGoodsAfter", -1), gcrAfter.TotalGoods);
                Assert.AreEqual(gcrA.Bool("hasRequiredMeasuresAfter", false), gcrAfter.HasRequiredMeasures);
                Assert.AreEqual(gcrA.Bool("hasPropellantAfter", false), gcrAfter.HasPropellant);
                Assert.AreEqual(gcrA.Bool("hasProvisionsAfter", false), gcrAfter.HasProvisions);
                Assert.AreEqual(gcrA.Int("economyScoreAfter", -1), gcrAfter.EconomyScore);
                Assert.AreEqual(gcrA.Int("valueChainScoreAfter", -1), gcrAfter.ValueChainScore);
                Assert.AreEqual(gcrA.Int("totalErrorsAfter", -1), gcrAfter.TotalErrors);
                Assert.AreEqual(gcrA.Int("totalWarningsAfter", -1), gcrAfter.TotalWarnings);
                Assert.AreEqual(gcrA.Int("autoFixableCountAfter", -1), gcrAfter.AutoFixableCount);
                Assert.AreEqual(gcrA.Int("readinessScoreAfter", -1), gcrAfter.ReadinessScore);
                Assert.AreEqual(gcrA.Str("gradeAfter", ""), gcrAfter.Grade);
                Assert.AreEqual(gcrA.Bool("readyForReleaseAfter", false), gcrAfter.ReadyForRelease);

                JsonNode gcrOsmium = null, gcrMetals = null;
                foreach (var item in gcrHeal.Doc["goods"].AsArray())
                {
                    if (item.Str("id", "") == "osmium_brick") gcrOsmium = item;
                    else if (item.Str("id", "") == "metals") gcrMetals = item;
                }
                Assert.IsNotNull(gcrOsmium);
                Assert.IsNotNull(gcrMetals);
                Assert.AreEqual(gcrA.Int("osmiumVolAfter", -1), gcrOsmium["measures"].Int("si.volume_l", -1));
                Assert.AreEqual(gcrA.Int("osmiumPriceAfter", -1), gcrOsmium.Int("reference_major", -1));
                Assert.AreEqual(gcrA.Int("metalsPriceAfter", -1), gcrMetals.Int("reference_major", -1));
                Assert.AreEqual(gcrA.Bool("secondRunChanged", true), TacSimGoodsAuditModel.HealCatalogFull(gcrHeal.Doc).Changed);
            }

            // Unified Industry Facility & Supply-Chain Readiness Scorecard & 4-Stage Healer (engine #95)
            {
                var iscSec = fx["industrySupplyChainReadinessAndHealer"];
                var iscGoods = new List<StudioGoodEntry>
                {
                    new StudioGoodEntry { Id = "metal_ore", Label = "Metal Ore", Family = "ore", ReferenceMajor = 70.0 },
                    new StudioGoodEntry { Id = "metals", Label = "Metals", Family = "metals", ReferenceMajor = 200.0 },
                    new StudioGoodEntry { Id = "carbon_ore", Label = "Carbon Ore", Family = "ore", ReferenceMajor = 50.0 },
                    new StudioGoodEntry { Id = "structural_alloys", Label = "Structural Alloys", Family = "metals", ReferenceMajor = 400.0 },
                    new StudioGoodEntry { Id = "industrial_parts", Label = "Industrial Parts", Family = "manufactured", ReferenceMajor = 400.0 },
                };
                var iscBrokenDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.broken_golden"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""empty_io_job"": {
                            ""kind"": ""recipe"",
                            ""def"": { ""label"": ""Empty Job"", ""output_lots"": ""bogus"", ""requires"": [], ""work_units"": 0, ""inputs"": [], ""outputs"": [] }
                        },
                        ""self_loop_job"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Self Loop"",
                                ""requires"": [""tacsim.works""],
                                ""work_units"": 4,
                                ""inputs"": [
                                    { ""commodity"": ""carbon_ore"", ""units"": 0 },
                                    { ""commodity"": ""carbon_ore"", ""units"": 2 }
                                ],
                                ""outputs"": [
                                    { ""commodity"": ""carbon_ore"", ""units"": 1 },
                                    { ""commodity"": ""structural_alloys"", ""units"": 3 }
                                ]
                            }
                        },
                        ""underwater_job"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Underwater Fittings"",
                                ""requires"": [""tacsim.works""],
                                ""work_units"": 1,
                                ""inputs"": [
                                    { ""commodity"": ""structural_alloys"", ""units"": 8 },
                                    { ""commodity"": ""carbon_ore"", ""units"": 1 }
                                ],
                                ""outputs"": [{ ""commodity"": ""industrial_parts"", ""units"": 5 }]
                            }
                        },
                        ""exploit_job"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Exploit Print"",
                                ""requires"": [""tacsim.yard""],
                                ""work_units"": 1,
                                ""inputs"": [{ ""commodity"": ""metal_ore"", ""units"": 1 }],
                                ""outputs"": [{ ""commodity"": ""industrial_parts"", ""units"": 5 }]
                            }
                        }
                    }
                }");

                var iscB = iscSec["brokenBefore"];
                var iscBefore = TacSimIndustryAuditModel.AnalyzePackReadiness(iscBrokenDoc, iscGoods);
                Assert.AreEqual(iscB.Int("recipeCount", -1), iscBefore.RecipeCount);
                Assert.AreEqual(iscB.Int("facilityCount", -1), iscBefore.FacilityCount);
                Assert.AreEqual(iscB.Int("bottleneckCount", -1), iscBefore.BottleneckCount);
                Assert.AreEqual(iscB.Int("underwaterCount", -1), iscBefore.UnderwaterCount);
                Assert.AreEqual(iscB.Int("outlierCount", -1), iscBefore.OutlierCount);
                Assert.AreEqual(iscB.Int("totalErrors", -1), iscBefore.TotalErrors);
                Assert.AreEqual(iscB.Int("totalWarnings", -1), iscBefore.TotalWarnings);
                Assert.AreEqual(iscB.Int("autoFixableCount", -1), iscBefore.AutoFixableCount);
                Assert.AreEqual(iscB.Int("readinessScore", -1), iscBefore.ReadinessScore);
                Assert.AreEqual(iscB.Str("grade", ""), iscBefore.Grade);
                Assert.AreEqual(iscB.Bool("readyForRelease", true), iscBefore.ReadyForRelease);

                var iscA = iscSec["brokenAfter"];
                var iscHeal = TacSimIndustryAuditModel.HealPackFull(iscBrokenDoc, iscGoods, 120.0, 25.0);
                Assert.AreEqual(iscA.Bool("changed", false), iscHeal.Changed);
                Assert.AreEqual(iscA.Bool("stampedStarterChain", true), iscHeal.StampedStarterChain);
                Assert.AreEqual(iscA.Int("seededRecipesCount", -1), iscHeal.SeededRecipesCount);
                Assert.AreEqual(iscA.Int("structuralFixCount", -1), iscHeal.StructuralFixCount);
                Assert.AreEqual(iscA.Int("schemaFixCount", -1), iscHeal.SchemaFixCount);
                Assert.AreEqual(iscA.Int("underwaterFixedCount", -1), iscHeal.UnderwaterFixedCount);
                Assert.AreEqual(iscA.Int("convergenceFixCount", -1), iscHeal.ConvergenceFixCount);
                Assert.AreEqual(iscA.Int("totalFixes", -1), iscHeal.TotalFixes);

                var iscAfter = TacSimIndustryAuditModel.AnalyzePackReadiness(iscHeal.Doc, iscGoods);
                Assert.AreEqual(iscA.Int("recipeCountAfter", -1), iscAfter.RecipeCount);
                Assert.AreEqual(iscA.Int("facilityCountAfter", -1), iscAfter.FacilityCount);
                Assert.AreEqual(iscA.Int("edgeCountAfter", -1), iscAfter.EdgeCount);
                Assert.AreEqual(iscA.Int("intermediateCountAfter", -1), iscAfter.IntermediateCount);
                Assert.AreEqual(iscA.Int("bottleneckCountAfter", -1), iscAfter.BottleneckCount);
                Assert.AreEqual(iscA.Int("underwaterCountAfter", -1), iscAfter.UnderwaterCount);
                Assert.AreEqual(iscA.Int("outlierCountAfter", -1), iscAfter.OutlierCount);
                Assert.AreEqual(iscA.Int("maxChainDepthAfter", -1), iscAfter.MaxChainDepth);
                Assert.AreEqual(iscA.Int("totalErrorsAfter", -1), iscAfter.TotalErrors);
                Assert.AreEqual(iscA.Int("totalWarningsAfter", -1), iscAfter.TotalWarnings);
                Assert.AreEqual(iscA.Int("autoFixableCountAfter", -1), iscAfter.AutoFixableCount);
                Assert.AreEqual(iscA.Int("readinessScoreAfter", -1), iscAfter.ReadinessScore);
                Assert.AreEqual(iscA.Str("gradeAfter", ""), iscAfter.Grade);
                Assert.AreEqual(iscA.Bool("readyForReleaseAfter", false), iscAfter.ReadyForRelease);
                Assert.AreEqual(iscA.Int("underwaterOutUnitsAfter", -1), iscHeal.Doc["entries"]["underwater_job"]["def"]["outputs"].AsArray()[0].Int("units", -1));
                Assert.AreEqual(iscA.Int("underwaterWorkUnitsAfter", -1), iscHeal.Doc["entries"]["underwater_job"]["def"].Int("work_units", -1));
                Assert.AreEqual(iscA.Int("exploitWorkUnitsAfter", -1), iscHeal.Doc["entries"]["exploit_job"]["def"].Int("work_units", -1));
                Assert.AreEqual(iscA.Bool("secondRunChanged", true), TacSimIndustryAuditModel.HealPackFull(iscHeal.Doc, iscGoods, 120.0, 25.0).Changed);

                // Empty pack bootstrap
                var iscEmptyDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.empty"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {}
                }");
                var iscEbExp = iscSec["emptyBefore"];
                var iscEB = TacSimIndustryAuditModel.AnalyzePackReadiness(iscEmptyDoc, iscGoods);
                Assert.AreEqual(iscEbExp.Int("recipeCount", -1), iscEB.RecipeCount);
                Assert.AreEqual(iscEbExp.Int("totalErrors", -1), iscEB.TotalErrors);
                Assert.AreEqual(iscEbExp.Int("totalWarnings", -1), iscEB.TotalWarnings);
                Assert.AreEqual(iscEbExp.Int("autoFixableCount", -1), iscEB.AutoFixableCount);
                Assert.AreEqual(iscEbExp.Int("readinessScore", -1), iscEB.ReadinessScore);
                Assert.AreEqual(iscEbExp.Str("grade", ""), iscEB.Grade);
                Assert.AreEqual(iscEbExp.Bool("readyForRelease", true), iscEB.ReadyForRelease);

                var iscEaExp = iscSec["emptyAfter"];
                var iscEH = TacSimIndustryAuditModel.HealPackFull(iscEmptyDoc, iscGoods, 120.0, 25.0);
                Assert.AreEqual(iscEaExp.Bool("changed", false), iscEH.Changed);
                Assert.AreEqual(iscEaExp.Bool("stampedStarterChain", false), iscEH.StampedStarterChain);
                Assert.AreEqual(iscEaExp.Int("seededRecipesCount", -1), iscEH.SeededRecipesCount);
                Assert.AreEqual(iscEaExp.Int("totalFixes", -1), iscEH.TotalFixes);
                var iscEA = TacSimIndustryAuditModel.AnalyzePackReadiness(iscEH.Doc, iscGoods);
                Assert.AreEqual(iscEaExp.Int("recipeCountAfter", -1), iscEA.RecipeCount);
                Assert.AreEqual(iscEaExp.Int("maxChainDepthAfter", -1), iscEA.MaxChainDepth);
                Assert.AreEqual(iscEaExp.Int("bottleneckCountAfter", -1), iscEA.BottleneckCount);
                Assert.AreEqual(iscEaExp.Int("readinessScoreAfter", -1), iscEA.ReadinessScore);
                Assert.AreEqual(iscEaExp.Str("gradeAfter", ""), iscEA.Grade);
                Assert.AreEqual(iscEaExp.Bool("readyForReleaseAfter", false), iscEA.ReadyForRelease);
                Assert.AreEqual(iscEaExp.Bool("secondRunChanged", true), TacSimIndustryAuditModel.HealPackFull(iscEH.Doc, iscGoods, 120.0, 25.0).Changed);

                // Multi-hop BOM cycle detection
                var iscCycleDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.industry.cycle"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""step_a"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Step A"",
                                ""requires"": [""tacsim.works""],
                                ""work_units"": 4,
                                ""inputs"": [{ ""commodity"": ""metals"", ""units"": 1 }],
                                ""outputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 1 }]
                            }
                        },
                        ""step_b"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Step B"",
                                ""requires"": [""tacsim.works""],
                                ""work_units"": 4,
                                ""inputs"": [{ ""commodity"": ""structural_alloys"", ""units"": 1 }],
                                ""outputs"": [{ ""commodity"": ""metals"", ""units"": 2 }]
                            }
                        }
                    }
                }");
                var iscCycExp = iscSec["cyclePack"];
                var iscCycRep = TacSimIndustryAuditModel.AnalyzePackReadiness(iscCycleDoc, iscGoods);
                var iscCycArr = iscCycExp["bomCycleCommodities"].AsArray();
                Assert.AreEqual(iscCycArr.Count, iscCycRep.BomCycleCommodities.Count);
                for (int i = 0; i < iscCycArr.Count; i++)
                    Assert.AreEqual(iscCycArr[i].AsString(), iscCycRep.BomCycleCommodities[i]);
                Assert.AreEqual(iscCycExp.Int("totalErrors", -1), iscCycRep.TotalErrors);
                Assert.AreEqual(iscCycExp.Int("autoFixableCount", -1), iscCycRep.AutoFixableCount);
                Assert.AreEqual(iscCycExp.Bool("readyForRelease", true), iscCycRep.ReadyForRelease);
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
                Assert.AreEqual(ccrB.Int("autoFixableCount", -1), ccrBefore.AutoFixableCount);
                Assert.AreEqual(ccrB.Int("readinessScore", -1), ccrBefore.ReadinessScore);
                Assert.AreEqual(ccrB.Str("grade", ""), ccrBefore.Grade);
                Assert.AreEqual(ccrB.Bool("readyForRelease", true), ccrBefore.ReadyForRelease);

                var ccrA = ccrSec["brokenAfter"];
                var ccrHeal = TacSimCharterContractAuditModel.HealPackFull(ccrBrokenDoc, ccrPorts);
                Assert.AreEqual(ccrA.Bool("changed", false), ccrHeal.Changed);
                Assert.AreEqual(ccrA.Int("bootstrappedContractsCount", -1), ccrHeal.BootstrappedContractsCount);
                Assert.AreEqual(ccrA.Int("synthesizedNpcCount", -1), ccrHeal.SynthesizedNpcCount);
                Assert.AreEqual(ccrA.Int("reboundPortCount", -1), ccrHeal.ReboundPortCount);
                Assert.AreEqual(ccrA.Int("repairedContractCount", -1), ccrHeal.RepairedContractCount);
                Assert.AreEqual(ccrA.Int("expandedFlatFareCount", -1), ccrHeal.ExpandedFlatFareCount);
                Assert.AreEqual(ccrA.Int("seededCoverageCount", -1), ccrHeal.SeededCoverageCount);
                Assert.AreEqual(ccrA.Int("totalActions", -1), ccrHeal.TotalActions);

                var ccrAfter = TacSimCharterContractAuditModel.AnalyzePackReadiness(ccrHeal.Doc, ccrPorts);
                Assert.AreEqual(ccrA.Int("crewCountAfter", -1), ccrAfter.CrewCount);
                Assert.AreEqual(ccrA.Int("passengerCountAfter", -1), ccrAfter.PassengerCount);
                Assert.AreEqual(ccrA.Int("coveredDutyCountAfter", -1), ccrAfter.CoveredDutyCount);
                Assert.AreEqual(ccrA.Int("dutyCoveragePctAfter", -1), ccrAfter.DutyCoveragePct);
                Assert.AreEqual(ccrA.Int("returnCoveragePctAfter", -1), ccrAfter.ReturnCoveragePct);
                Assert.AreEqual(ccrA.Double("avgHeadroomPctAfter", -1.0), ccrAfter.AvgHeadroomPct, 0.05);
                Assert.AreEqual(ccrA.Int("flatFareCountAfter", -1), ccrAfter.FlatFareCount);
                Assert.AreEqual(ccrA.Int("orphanNpcCountAfter", -1), ccrAfter.OrphanNpcCount);
                Assert.AreEqual(ccrA.Int("unknownPortCountAfter", -1), ccrAfter.UnknownPortCount);
                Assert.AreEqual(ccrA.Int("totalErrorsAfter", -1), ccrAfter.TotalErrors);
                Assert.AreEqual(ccrA.Int("totalWarningsAfter", -1), ccrAfter.TotalWarnings);
                Assert.AreEqual(ccrA.Int("autoFixableCountAfter", -1), ccrAfter.AutoFixableCount);
                Assert.AreEqual(ccrA.Int("readinessScoreAfter", -1), ccrAfter.ReadinessScore);
                Assert.AreEqual(ccrA.Str("gradeAfter", ""), ccrAfter.Grade);
                Assert.AreEqual(ccrA.Bool("readyForReleaseAfter", false), ccrAfter.ReadyForRelease);
                Assert.AreEqual(ccrA.Long("nadiaMaxFareAfter", -1L), ccrHeal.Doc["entries"]["passenger.nadia"]["def"].Long("max_fare_minor", -1L));
                Assert.AreEqual(ccrA.Long("nadiaFundingAfter", -1L), ccrHeal.Doc["entries"]["passenger.nadia"]["def"].Long("funding_minor", -1L));
                Assert.AreEqual(ccrA.Bool("secondRunChanged", true), TacSimCharterContractAuditModel.HealPackFull(ccrHeal.Doc, ccrPorts).Changed);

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
                Assert.AreEqual(ccrEbExp.Int("autoFixableCount", -1), ccrEB.AutoFixableCount);
                Assert.AreEqual(ccrEbExp.Int("readinessScore", -1), ccrEB.ReadinessScore);
                Assert.AreEqual(ccrEbExp.Str("grade", ""), ccrEB.Grade);
                Assert.AreEqual(ccrEbExp.Bool("readyForRelease", true), ccrEB.ReadyForRelease);

                var ccrEaExp = ccrSec["emptyAfter"];
                var ccrEH = TacSimCharterContractAuditModel.HealPackFull(ccrEmptyDoc, ccrPorts);
                Assert.AreEqual(ccrEaExp.Bool("changed", false), ccrEH.Changed);
                Assert.AreEqual(ccrEaExp.Int("bootstrappedContractsCount", -1), ccrEH.BootstrappedContractsCount);
                Assert.AreEqual(ccrEaExp.Int("seededCoverageCount", -1), ccrEH.SeededCoverageCount);
                Assert.AreEqual(ccrEaExp.Int("totalActions", -1), ccrEH.TotalActions);
                var ccrEA = TacSimCharterContractAuditModel.AnalyzePackReadiness(ccrEH.Doc, ccrPorts);
                Assert.AreEqual(ccrEaExp.Int("crewCountAfter", -1), ccrEA.CrewCount);
                Assert.AreEqual(ccrEaExp.Int("passengerCountAfter", -1), ccrEA.PassengerCount);
                Assert.AreEqual(ccrEaExp.Int("dutyCoveragePctAfter", -1), ccrEA.DutyCoveragePct);
                Assert.AreEqual(ccrEaExp.Int("returnCoveragePctAfter", -1), ccrEA.ReturnCoveragePct);
                Assert.AreEqual(ccrEaExp.Int("readinessScoreAfter", -1), ccrEA.ReadinessScore);
                Assert.AreEqual(ccrEaExp.Str("gradeAfter", ""), ccrEA.Grade);
                Assert.AreEqual(ccrEaExp.Bool("readyForReleaseAfter", false), ccrEA.ReadyForRelease);
                Assert.AreEqual(ccrEaExp.Bool("secondRunChanged", true), TacSimCharterContractAuditModel.HealPackFull(ccrEH.Doc, ccrPorts).Changed);
            }

            // Unified Relay Service & Proving Conduct Readiness Scorecard & 2-Format Healer (engine #97)
            {
                var rcrSec = fx["relayConductSuiteReadinessAndHealer"];
                var rcrCatalog = ContentStudioCatalog.Empty();
                rcrCatalog.Ports.Add(new StudioPortEntry { Id = "ceres_port", Venue = "ceres", Location = "ceres" });
                rcrCatalog.Ports.Add(new StudioPortEntry { Id = "luna_port", Venue = "luna", Location = "luna" });
                rcrCatalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", IsShip = false });
                rcrCatalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.conduct_carrier", IsShip = false });
                var rcrMetals = new StudioGoodEntry { Id = "metals", Label = "Metals", Stowage = "stow.bulk", ReferenceMajor = 200.0 };
                rcrMetals.Measures["si.mass_kg"] = 1000.0;
                rcrMetals.Measures["si.volume_l"] = 400.0;
                rcrCatalog.Goods.Add(rcrMetals);

                var rcrRelayDoc = JsonNode.Parse(@"{
                    ""policy"": {
                        ""bytes_per_unit"": 64,
                        ""short_message_bytes"": 512,
                        ""burst_units"": 4,
                        ""standard_delay_s"": 300,
                        ""deferred_min_s"": 120,
                        ""window_period_s"": 86400,
                        ""window_start_s"": 85000,
                        ""window_duration_s"": 3600
                    },
                    ""scandal_title"": """",
                    ""scandal_summary"": """",
                    ""retail"": { ""standard_minor"": 500, ""priority_minor"": 100 },
                    ""billing"": {
                        ""tariff"": { ""standard_minor"": 10000, ""priority_minor"": 5000, ""sovereign_minor"": 2000 },
                        ""governments"": [
                            { ""port"": ""ghost_port"", ""institution"": ""bogus"", ""government"": ""Ghost"" },
                            { ""port"": ""ghost_port"", ""institution"": ""dup"", ""government"": ""Ghost"" }
                        ]
                    }
                }");

                var rcrRbExp = rcrSec["relayBefore"];
                var rcrRB = TacSimRelayConductModel.AnalyzeSuiteReadiness(rcrRelayDoc, "relay_service", rcrCatalog);
                Assert.AreEqual(rcrRbExp.Str("suiteKind", ""), rcrRB.SuiteKind);
                Assert.AreEqual(rcrRbExp.Int("itemCount", -1), rcrRB.ItemCount);
                Assert.AreEqual(rcrRbExp.Bool("baselineCongested", false), rcrRB.BaselineCongested);
                Assert.AreEqual(rcrRbExp.Int("totalErrors", -1), rcrRB.TotalErrors);
                Assert.AreEqual(rcrRbExp.Int("totalWarnings", -1), rcrRB.TotalWarnings);
                Assert.AreEqual(rcrRbExp.Int("autoFixableCount", -1), rcrRB.AutoFixableCount);
                Assert.AreEqual(rcrRbExp.Int("readinessScore", -1), rcrRB.ReadinessScore);
                Assert.AreEqual(rcrRbExp.Str("grade", ""), rcrRB.Grade);
                Assert.AreEqual(rcrRbExp.Bool("readyForRelease", true), rcrRB.ReadyForRelease);

                var rcrRaExp = rcrSec["relayAfter"];
                var rcrRH = TacSimRelayConductModel.HealSuite(rcrRelayDoc, "relay_service", rcrCatalog);
                Assert.AreEqual(rcrRaExp.Bool("changed", false), rcrRH.Changed);
                Assert.AreEqual(rcrRaExp.Int("repairedPolicyAndSchemaCount", -1), rcrRH.RepairedPolicyAndSchemaCount);
                Assert.AreEqual(rcrRaExp.Int("reboundCatalogRefsCount", -1), rcrRH.ReboundCatalogRefsCount);
                Assert.AreEqual(rcrRaExp.Int("capacityAndRoleFixesCount", -1), rcrRH.CapacityAndRoleFixesCount);
                Assert.AreEqual(rcrRaExp.Int("metadataAndConcessionFixesCount", -1), rcrRH.MetadataAndConcessionFixesCount);
                Assert.AreEqual(rcrRaExp.Int("totalActions", -1), rcrRH.TotalActions);
                Assert.AreEqual(rcrRaExp.Int("itemCountAfter", -1), rcrRH.AfterReadiness.ItemCount);
                Assert.AreEqual(rcrRaExp.Int("burstUnitsAfter", -1), rcrRH.Doc["policy"].Int("burst_units", -1));
                Assert.AreEqual(rcrRaExp.Double("baselineUtilizationPctAfter", -1.0), rcrRH.AfterReadiness.BaselineUtilizationPct, 0.05);
                Assert.AreEqual(rcrRaExp.Bool("baselineCongestedAfter", true), rcrRH.AfterReadiness.BaselineCongested);
                Assert.AreEqual(rcrRaExp.Int("totalErrorsAfter", -1), rcrRH.AfterReadiness.TotalErrors);
                Assert.AreEqual(rcrRaExp.Int("totalWarningsAfter", -1), rcrRH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(rcrRaExp.Int("autoFixableCountAfter", -1), rcrRH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(rcrRaExp.Int("readinessScoreAfter", -1), rcrRH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(rcrRaExp.Str("gradeAfter", ""), rcrRH.AfterReadiness.Grade);
                Assert.AreEqual(rcrRaExp.Bool("readyForReleaseAfter", false), rcrRH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(rcrRaExp.Bool("secondRunChanged", true), TacSimRelayConductModel.HealSuite(rcrRH.Doc, "relay_service", rcrCatalog).Changed);

                var rcrConductDoc = JsonNode.Parse(@"{
                    ""format"": 1,
                    ""name"": """",
                    ""escort"": ""tacsim.unit.ghost_escort"",
                    ""carrier"": ""tacsim.unit.ghost_carrier"",
                    ""core"": """",
                    ""ground"": """",
                    ""cargo"": {
                        ""compartment"": ""cargo"",
                        ""accepts"": [""stow.liquid""],
                        ""limits"": { ""si.mass_kg"": 500, ""si.volume_l"": 100 },
                        ""commodity"": ""unobtainium"",
                        ""quantity"": 0,
                        ""grade"": 150
                    },
                    ""seeds"": [-5, 2350, 2350],
                    ""maximum_ms"": 5000,
                    ""cases"": [],
                    ""escort_cases"": [""ghost_case""],
                    ""transit_cases"": []
                }");

                var rcrCbExp = rcrSec["conductBefore"];
                var rcrCB = TacSimRelayConductModel.AnalyzeSuiteReadiness(rcrConductDoc, "proving_conduct", rcrCatalog);
                Assert.AreEqual(rcrCbExp.Str("suiteKind", ""), rcrCB.SuiteKind);
                Assert.AreEqual(rcrCbExp.Int("itemCount", -1), rcrCB.ItemCount);
                Assert.AreEqual(rcrCbExp.Int("escortCaseCount", -1), rcrCB.EscortCaseCount);
                Assert.AreEqual(rcrCbExp.Int("transitCaseCount", -1), rcrCB.TransitCaseCount);
                Assert.AreEqual(rcrCbExp.Int("totalErrors", -1), rcrCB.TotalErrors);
                Assert.AreEqual(rcrCbExp.Int("totalWarnings", -1), rcrCB.TotalWarnings);
                Assert.AreEqual(rcrCbExp.Int("autoFixableCount", -1), rcrCB.AutoFixableCount);
                Assert.AreEqual(rcrCbExp.Int("readinessScore", -1), rcrCB.ReadinessScore);
                Assert.AreEqual(rcrCbExp.Str("grade", ""), rcrCB.Grade);
                Assert.AreEqual(rcrCbExp.Bool("readyForRelease", true), rcrCB.ReadyForRelease);

                var rcrCaExp = rcrSec["conductAfter"];
                var rcrCH = TacSimRelayConductModel.HealSuite(rcrConductDoc, "proving_conduct", rcrCatalog);
                Assert.AreEqual(rcrCaExp.Bool("changed", false), rcrCH.Changed);
                Assert.AreEqual(rcrCaExp.Int("repairedPolicyAndSchemaCount", -1), rcrCH.RepairedPolicyAndSchemaCount);
                Assert.AreEqual(rcrCaExp.Int("reboundCatalogRefsCount", -1), rcrCH.ReboundCatalogRefsCount);
                Assert.AreEqual(rcrCaExp.Int("capacityAndRoleFixesCount", -1), rcrCH.CapacityAndRoleFixesCount);
                Assert.AreEqual(rcrCaExp.Int("metadataAndConcessionFixesCount", -1), rcrCH.MetadataAndConcessionFixesCount);
                Assert.AreEqual(rcrCaExp.Int("totalActions", -1), rcrCH.TotalActions);
                Assert.AreEqual(rcrCaExp.Int("itemCountAfter", -1), rcrCH.AfterReadiness.ItemCount);
                Assert.AreEqual(rcrCaExp.Int("escortCaseCountAfter", -1), rcrCH.AfterReadiness.EscortCaseCount);
                Assert.AreEqual(rcrCaExp.Int("transitCaseCountAfter", -1), rcrCH.AfterReadiness.TransitCaseCount);
                Assert.AreEqual(rcrCaExp.Int("totalErrorsAfter", -1), rcrCH.AfterReadiness.TotalErrors);
                Assert.AreEqual(rcrCaExp.Int("totalWarningsAfter", -1), rcrCH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(rcrCaExp.Int("autoFixableCountAfter", -1), rcrCH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(rcrCaExp.Int("readinessScoreAfter", -1), rcrCH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(rcrCaExp.Str("gradeAfter", ""), rcrCH.AfterReadiness.Grade);
                Assert.AreEqual(rcrCaExp.Bool("readyForReleaseAfter", false), rcrCH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(rcrCaExp.Bool("secondRunChanged", true), TacSimRelayConductModel.HealSuite(rcrCH.Doc, "proving_conduct", rcrCatalog).Changed);
            }

            // Unified Storefront Economics & Solvency Readiness Scorecard & 5-Stage Healer (engine #98)
            {
                var sfrSec = fx["storefrontEconomicsReadinessAndHealer"];
                var sfrGoods = new List<StudioGoodEntry>
                {
                    new StudioGoodEntry { Id = "metal_ore", ReferenceMajor = 70.0 },
                    new StudioGoodEntry { Id = "metals", ReferenceMajor = 200.0 },
                    new StudioGoodEntry { Id = "volatiles", ReferenceMajor = 100.0 },
                };
                var sfrBrokenPort = JsonNode.Parse(@"{
                    ""venue"": ""Broken Freeport"",
                    ""area"": ""neighborhood.broken"",
                    ""orgs"": [{ ""id"": ""thin_smelter"", ""name"": ""Thin Smelter"", ""capital_major"": 5000, ""faction"": ""freeport"" }],
                    ""vendors"": [
                        {
                            ""org"": ""thin_smelter"",
                            ""stock"": [{ ""good"": ""metals"", ""qty"": 200 }],
                            ""asks"": [
                                { ""good"": ""metals"", ""price_major"": 100 },
                                { ""good"": ""volatiles"", ""price_major"": 0 }
                            ],
                            ""bids"": [
                                { ""good"": ""metal_ore"", ""price_major"": 70, ""intake"": 1000, ""refresh"": { ""per_ic_day"": 40, ""cap"": 1000 } },
                                { ""good"": ""metals"", ""price_major"": 220, ""intake"": 50 }
                            ],
                            ""mill"": [
                                { ""kind"": ""smelt"", ""ore"": ""metal_ore"", ""into"": ""metals"", ""ratio"": { ""ore"": 5, ""product"": 2 }, ""per_ic_day_t"": 40 },
                                { ""kind"": ""smelt"", ""ore"": ""metals"", ""into"": ""metals"", ""ratio"": { ""ore"": 0, ""product"": 1 }, ""per_ic_day_t"": 0 }
                            ]
                        },
                        {
                            ""org"": ""orphan_chandler"",
                            ""stock"": [{ ""good"": ""volatiles"", ""qty"": 500 }],
                            ""asks"": [{ ""good"": ""volatiles"", ""price_major"": 100 }],
                            ""bids"": []
                        }
                    ]
                }");

                var sfrBExp = sfrSec["brokenBefore"];
                var sfrB = TacSimStorefrontEconomicsModel.AnalyzePortReadiness(sfrBrokenPort, sfrGoods, 30, 100);
                Assert.AreEqual(sfrBExp.Int("vendorCount", -1), sfrB.VendorCount);
                Assert.AreEqual(sfrBExp.Int("orphanOrgCount", -1), sfrB.OrphanOrgCount);
                Assert.AreEqual(sfrBExp.Int("arbitrageLoopCount", -1), sfrB.ArbitrageLoopCount);
                Assert.AreEqual(sfrBExp.Int("unpricedQuoteCount", -1), sfrB.UnpricedQuoteCount);
                Assert.AreEqual(sfrBExp.Int("unstockedAskCount", -1), sfrB.UnstockedAskCount);
                Assert.AreEqual(sfrBExp.Int("invalidMillCount", -1), sfrB.InvalidMillCount);
                Assert.AreEqual(sfrBExp.Int("unprofitableMillCount", -1), sfrB.UnprofitableMillCount);
                Assert.AreEqual(sfrBExp.Int("insolventVendorCount", -1), sfrB.InsolventVendorCount);
                Assert.AreEqual(sfrBExp.Int("stockoutVendorCount", -1), sfrB.StockoutVendorCount);
                Assert.AreEqual(sfrBExp.Int("totalErrors", -1), sfrB.TotalErrors);
                Assert.AreEqual(sfrBExp.Int("totalWarnings", -1), sfrB.TotalWarnings);
                Assert.AreEqual(sfrBExp.Int("autoFixableCount", -1), sfrB.AutoFixableCount);
                Assert.AreEqual(sfrBExp.Int("readinessScore", -1), sfrB.ReadinessScore);
                Assert.AreEqual(sfrBExp.Str("grade", ""), sfrB.Grade);
                Assert.AreEqual(sfrBExp.Bool("readyForRelease", true), sfrB.ReadyForRelease);

                var sfrAExp = sfrSec["brokenAfter"];
                var sfrH = TacSimStorefrontEconomicsModel.HealPortStorefrontFullDef(sfrBrokenPort, sfrGoods, "broken_port", 30, 100);
                Assert.AreEqual(sfrAExp.Bool("changed", false), sfrH.Changed);
                Assert.AreEqual(sfrAExp.Bool("bootstrappedVendor", true), sfrH.BootstrappedVendor);
                Assert.AreEqual(sfrAExp.Int("synthesizedOrgsCount", -1), sfrH.SynthesizedOrgsCount);
                Assert.AreEqual(sfrAExp.Int("repairedMillsCount", -1), sfrH.RepairedMillsCount);
                Assert.AreEqual(sfrAExp.Int("repairedQuotesAndStockCount", -1), sfrH.RepairedQuotesAndStockCount);
                Assert.AreEqual(sfrAExp.Int("stabilizedVendorsCount", -1), sfrH.StabilizedVendorsCount);
                Assert.AreEqual(sfrAExp.Int("restockBidsCount", -1), sfrH.RestockBidsCount);
                Assert.AreEqual(sfrAExp.Int("capitalTopUpsCount", -1), sfrH.CapitalTopUpsCount);
                Assert.AreEqual(sfrAExp.Long("totalCapitalInjectedCr", -1L), sfrH.TotalCapitalInjectedCr);
                Assert.AreEqual(sfrAExp.Int("totalActions", -1), sfrH.TotalActions);
                Assert.AreEqual(sfrAExp.Int("vendorCountAfter", -1), sfrH.AfterReadiness.VendorCount);
                Assert.AreEqual(sfrAExp.Int("arbitrageLoopCountAfter", -1), sfrH.AfterReadiness.ArbitrageLoopCount);
                Assert.AreEqual(sfrAExp.Int("unpricedQuoteCountAfter", -1), sfrH.AfterReadiness.UnpricedQuoteCount);
                Assert.AreEqual(sfrAExp.Int("unstockedAskCountAfter", -1), sfrH.AfterReadiness.UnstockedAskCount);
                Assert.AreEqual(sfrAExp.Int("invalidMillCountAfter", -1), sfrH.AfterReadiness.InvalidMillCount);
                Assert.AreEqual(sfrAExp.Int("unprofitableMillCountAfter", -1), sfrH.AfterReadiness.UnprofitableMillCount);
                Assert.AreEqual(sfrAExp.Int("insolventVendorCountAfter", -1), sfrH.AfterReadiness.InsolventVendorCount);
                Assert.AreEqual(sfrAExp.Int("stockoutVendorCountAfter", -1), sfrH.AfterReadiness.StockoutVendorCount);
                Assert.AreEqual(sfrAExp.Int("totalErrorsAfter", -1), sfrH.AfterReadiness.TotalErrors);
                Assert.AreEqual(sfrAExp.Int("totalWarningsAfter", -1), sfrH.AfterReadiness.TotalWarnings);
                Assert.AreEqual(sfrAExp.Int("autoFixableCountAfter", -1), sfrH.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(sfrAExp.Int("readinessScoreAfter", -1), sfrH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(sfrAExp.Str("gradeAfter", ""), sfrH.AfterReadiness.Grade);
                Assert.AreEqual(sfrAExp.Bool("readyForReleaseAfter", false), sfrH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(sfrAExp.Bool("secondRunChanged", true), TacSimStorefrontEconomicsModel.HealPortStorefrontFullDef(sfrH.NextDef, sfrGoods, "broken_port", 30, 100).Changed);

                var sfrEmptyPort = JsonNode.Parse(@"{
                    ""venue"": ""New Outpost"",
                    ""area"": ""neighborhood.outpost"",
                    ""orgs"": [],
                    ""vendors"": []
                }");
                var sfrEbExp = sfrSec["emptyBefore"];
                var sfrEB = TacSimStorefrontEconomicsModel.AnalyzePortReadiness(sfrEmptyPort, sfrGoods, 30, 50);
                Assert.AreEqual(sfrEbExp.Int("vendorCount", -1), sfrEB.VendorCount);
                Assert.AreEqual(sfrEbExp.Int("totalErrors", -1), sfrEB.TotalErrors);
                Assert.AreEqual(sfrEbExp.Int("totalWarnings", -1), sfrEB.TotalWarnings);
                Assert.AreEqual(sfrEbExp.Int("autoFixableCount", -1), sfrEB.AutoFixableCount);
                Assert.AreEqual(sfrEbExp.Int("readinessScore", -1), sfrEB.ReadinessScore);
                Assert.AreEqual(sfrEbExp.Str("grade", ""), sfrEB.Grade);
                Assert.AreEqual(sfrEbExp.Bool("readyForRelease", true), sfrEB.ReadyForRelease);

                var sfrEaExp = sfrSec["emptyAfter"];
                var sfrEH = TacSimStorefrontEconomicsModel.HealPortStorefrontFullDef(sfrEmptyPort, sfrGoods, "new_outpost", 30, 50);
                Assert.AreEqual(sfrEaExp.Bool("changed", false), sfrEH.Changed);
                Assert.AreEqual(sfrEaExp.Bool("bootstrappedVendor", false), sfrEH.BootstrappedVendor);
                Assert.AreEqual(sfrEaExp.Int("totalActions", -1), sfrEH.TotalActions);
                Assert.AreEqual(sfrEaExp.Int("vendorCountAfter", -1), sfrEH.AfterReadiness.VendorCount);
                Assert.AreEqual(sfrEaExp.Int("readinessScoreAfter", -1), sfrEH.AfterReadiness.ReadinessScore);
                Assert.AreEqual(sfrEaExp.Str("gradeAfter", ""), sfrEH.AfterReadiness.Grade);
                Assert.AreEqual(sfrEaExp.Bool("readyForReleaseAfter", false), sfrEH.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(sfrEaExp.Bool("secondRunChanged", true), TacSimStorefrontEconomicsModel.HealPortStorefrontFullDef(sfrEH.NextDef, sfrGoods, "new_outpost", 30, 50).Changed);
            }

            // Unified Station Release Gate Scorecard & 5-Stage Full Healer (engine #99)
            {
                var srgSec = fx["stationReleaseGateAndFullHealer"];
                var srgCat = ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                    ""ports"": [{
                        ""id"": ""broken_freeport"",
                        ""venue"": ""Broken Freeport"",
                        ""location"": ""broken_freeport"",
                        ""area"": ""neighborhood.broken_freeport"",
                        ""gallery"": ""neighborhood.broken_freeport.room.berth_gallery"",
                        ""rooms"": {
                            ""arrivals"": ""neighborhood.broken_freeport.room.arrivals"",
                            ""exchange"": ""neighborhood.broken_freeport.room.exchange""
                        }
                    }]
                }"));
                var srgBrokenDoc = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.broken_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""neighborhood"": { ""kind"": ""neighborhood"", ""def"": { ""name"": ""Broken Freeport"", ""region"": ""sol"", ""setting"": ""station"" } },
                        ""site.hub"": { ""kind"": ""site"", ""def"": { ""name"": ""Broken Hub"", ""site_kind"": ""site.transit"", ""footprint"": [[0,0],[300,300]] } },
                        ""structure.hub"": {
                            ""kind"": ""structure"",
                            ""def"": {
                                ""site"": ""site.hub"", ""name"": ""Broken Hub"",
                                ""floors"": [
                                    { ""index"": 0, ""name"": ""Freight Deck"", ""z_offset_m"": 0, ""height_m"": 4.5 },
                                    { ""index"": 1, ""name"": ""Concourse Deck"", ""z_offset_m"": 4.5, ""height_m"": 4.5 }
                                ]
                            }
                        },
                        ""room.arrivals"": {
                            ""kind"": ""room"",
                            ""def"": {
                                ""name"": ""Arrivals Hall"", ""short_desc"": ""Arrival hall."",
                                ""desc"": ""You see warp travelers crossing gravity plating."",
                                ""kind"": ""hangar_invalid"",
                                ""surface"": { ""floor"": [""structure.hub"", 1] },
                                ""footprint"": { ""rect"": [[10, 10], [40, 35]] },
                                ""markers"": [""port.dock"", ""port.dock"", ""invalid.flag""],
                                ""details"": { ""   "": ""blank key"", ""plaque"": ""Too short"" }
                            }
                        },
                        ""room.overlap_shop"": {
                            ""kind"": ""room"",
                            ""def"": {
                                ""name"": ""Overlap Market"", ""short_desc"": """", ""desc"": ""Tiny."", ""kind"": ""indoor"", ""access"": ""staff"",
                                ""surface"": { ""floor"": [""structure.hub"", 1] },
                                ""footprint"": { ""rect"": [[39.6, 15], [69.6, 40]] },
                                ""details"": {}
                            }
                        },
                        ""room.orphan_bay"": {
                            ""kind"": ""room"",
                            ""def"": {
                                ""name"": ""Orphan Freight Bay"", ""short_desc"": ""Freight bay."",
                                ""desc"": ""Heavy hydraulic loaders and pallet tracks line the lower freight bay floor."",
                                ""kind"": ""indoor"", ""footprint"": { ""rect"": [[10, 60], [40, 85]] }, ""details"": {}
                            }
                        },
                        ""exit.one_way"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.arrivals"", ""to"": ""room.overlap_shop"", ""names"": [""east""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.dangling"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.arrivals"", ""to"": ""room.ghost_chamber"", ""names"": [""north"", ""south""], ""portal"": { ""mode"": ""door"" } } },
                        ""exit.self_loop"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.arrivals"", ""to"": ""room.arrivals"", ""names"": [""spin""], ""portal"": { ""mode"": ""door"" } } },
                        ""item.dangling_kiosk"": { ""kind"": ""item"", ""def"": { ""name"": ""Customs Kiosk"", ""desc"": ""A brass-framed customs manifold."", ""room"": ""room.ghost_chamber"" } }
                    }
                }"));

                var srgBExp = srgSec["brokenBefore"];
                var srgB = TacSimStationReleaseGateModel.AnalyzeReleaseGate(srgBrokenDoc, srgCat);
                Assert.AreEqual(srgBExp.Int("roomCount", -1), srgB.RoomCount);
                Assert.AreEqual(srgBExp.Int("layoutScore", -1), srgB.LayoutScore);
                Assert.AreEqual(srgBExp.Int("walkabilityScore", -1), srgB.WalkabilityScore);
                Assert.AreEqual(srgBExp.Int("evacuationScore", -1), srgB.EvacuationScore);
                Assert.AreEqual(srgBExp.Int("topologyScore", -1), srgB.TopologyScore);
                Assert.AreEqual(srgBExp.Int("proseScore", -1), srgB.ProseScore);
                Assert.AreEqual(srgBExp.Int("detailScore", -1), srgB.DetailScore);
                Assert.AreEqual(srgBExp.Int("portAccessScore", -1), srgB.PortAccessScore);
                Assert.AreEqual(srgBExp.Int("layoutErrorCount", -1), srgB.LayoutErrorCount);
                Assert.AreEqual(srgBExp.Int("errorCount", -1), srgB.ErrorCount);
                Assert.AreEqual(srgBExp.Int("warningCount", -1), srgB.WarningCount);
                Assert.AreEqual(srgBExp.Int("autoFixableCount", -1), srgB.AutoFixableCount);
                Assert.AreEqual(srgBExp.Int("readinessScore", -1), srgB.ReadinessScore);
                Assert.AreEqual(srgBExp.Str("grade", ""), srgB.Grade);
                Assert.AreEqual(srgBExp.Bool("readyForRelease", true), srgB.ReadyForRelease);

                var srgAExp = srgSec["brokenAfter"];
                var srgH = TacSimStationReleaseGateModel.HealStationFull(srgBrokenDoc, srgCat);
                Assert.AreEqual(srgAExp.Bool("healed", false), srgH.Healed);
                Assert.AreEqual(srgAExp.Bool("bootstrappedEmptyStation", true), srgH.BootstrappedEmptyStation);
                Assert.AreEqual(srgAExp.Int("layoutSchemaFixes", -1), srgH.LayoutSchemaFixes);
                Assert.AreEqual(srgAExp.Int("portAccessFixes", -1), srgH.PortAccessFixes);
                Assert.AreEqual(srgAExp.Int("walkabilityFixes", -1), srgH.WalkabilityFixes);
                Assert.AreEqual(srgAExp.Int("emergencyHatchesAdded", -1), srgH.EmergencyHatchesAdded);
                Assert.AreEqual(srgAExp.Int("proseFixes", -1), srgH.ProseFixes);
                Assert.AreEqual(srgAExp.Int("detailFixes", -1), srgH.DetailFixes);
                Assert.AreEqual(srgAExp.Int("totalActions", -1), srgH.TotalActions);
                Assert.AreEqual(srgAExp.Int("roomCountAfter", -1), srgH.ReportAfter.RoomCount);
                Assert.AreEqual(srgAExp.Int("layoutScoreAfter", -1), srgH.ReportAfter.LayoutScore);
                Assert.AreEqual(srgAExp.Int("walkabilityScoreAfter", -1), srgH.ReportAfter.WalkabilityScore);
                Assert.AreEqual(srgAExp.Int("evacuationScoreAfter", -1), srgH.ReportAfter.EvacuationScore);
                Assert.AreEqual(srgAExp.Int("topologyScoreAfter", -1), srgH.ReportAfter.TopologyScore);
                Assert.AreEqual(srgAExp.Int("proseScoreAfter", -1), srgH.ReportAfter.ProseScore);
                Assert.AreEqual(srgAExp.Int("detailScoreAfter", -1), srgH.ReportAfter.DetailScore);
                Assert.AreEqual(srgAExp.Int("portAccessScoreAfter", -1), srgH.ReportAfter.PortAccessScore);
                Assert.AreEqual(srgAExp.Int("errorCountAfter", -1), srgH.ReportAfter.ErrorCount);
                // The hall is public here, so the gate also advises on it as the one way through.
                Assert.AreEqual(
                    srgAExp.Int("warningCountAfter", -1),
                    srgH.ReportAfter.Findings.FindAll(f => f.Severity == "warning" && f.Code != "STRUCTURAL_CHOKE_ADVISORY").Count);
                Assert.AreEqual(srgAExp.Int("autoFixableCountAfter", -1), srgH.ReportAfter.AutoFixableCount);
                Assert.AreEqual(srgAExp.Int("readinessScoreAfter", -1), srgH.ReportAfter.ReadinessScore);
                Assert.AreEqual(srgAExp.Str("gradeAfter", ""), srgH.ReportAfter.Grade);
                Assert.AreEqual(srgAExp.Bool("readyForReleaseAfter", false), srgH.ReportAfter.ReadyForRelease);
                Assert.AreEqual(srgAExp.Bool("secondRunHealed", true), TacSimStationReleaseGateModel.HealStationFull(srgH.Doc, srgCat).Healed);

                var srgEmptyDoc = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.blank_outpost"", ""version"": 1, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""neighborhood"": { ""kind"": ""neighborhood"", ""def"": { ""name"": ""Blank Outpost"", ""region"": ""sol"", ""setting"": ""station"" } },
                        ""structure.outpost"": { ""kind"": ""structure"", ""def"": { ""name"": ""Outpost Core"", ""floors"": [{ ""index"": 0, ""name"": ""Deck 0"", ""z_offset_m"": 0, ""height_m"": 4.5 }] } }
                    }
                }"));
                var srgEbExp = srgSec["emptyBefore"];
                var srgEB = TacSimStationReleaseGateModel.AnalyzeReleaseGate(srgEmptyDoc, null);
                Assert.AreEqual(srgEbExp.Int("roomCount", -1), srgEB.RoomCount);
                Assert.AreEqual(srgEbExp.Int("errorCount", -1), srgEB.ErrorCount);
                Assert.AreEqual(srgEbExp.Int("warningCount", -1), srgEB.WarningCount);
                Assert.AreEqual(srgEbExp.Int("autoFixableCount", -1), srgEB.AutoFixableCount);
                Assert.AreEqual(srgEbExp.Int("readinessScore", -1), srgEB.ReadinessScore);
                Assert.AreEqual(srgEbExp.Str("grade", ""), srgEB.Grade);
                Assert.AreEqual(srgEbExp.Bool("readyForRelease", true), srgEB.ReadyForRelease);

                var srgEaExp = srgSec["emptyAfter"];
                var srgEH = TacSimStationReleaseGateModel.HealStationFull(srgEmptyDoc, null);
                Assert.AreEqual(srgEaExp.Bool("healed", false), srgEH.Healed);
                Assert.AreEqual(srgEaExp.Bool("bootstrappedEmptyStation", false), srgEH.BootstrappedEmptyStation);
                Assert.AreEqual(srgEaExp.Int("totalActions", -1), srgEH.TotalActions);
                Assert.AreEqual(srgEaExp.Int("roomCountAfter", -1), srgEH.ReportAfter.RoomCount);
                Assert.AreEqual(srgEaExp.Int("readinessScoreAfter", -1), srgEH.ReportAfter.ReadinessScore);
                Assert.AreEqual(srgEaExp.Str("gradeAfter", ""), srgEH.ReportAfter.Grade);
                Assert.AreEqual(srgEaExp.Bool("readyForReleaseAfter", false), srgEH.ReportAfter.ReadyForRelease);
                Assert.AreEqual(srgEaExp.Bool("secondRunHealed", true), TacSimStationReleaseGateModel.HealStationFull(srgEH.Doc, null).Healed);
            }

            // Cross-Workspace Multi-Pack Content Quality Rollup & 1-Click Batch Studio Healer (engine #100 — Century Milestone)
            {
                var wqrSec = fx["workspaceMultiPackQualityRollupAndHealer"];
                var wqrFiles = new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = "neighborhood.broken_hub",
                        RepoPath = "atlas/neighborhood.broken_hub.json",
                        CurrentDoc = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                            ""manifest"": { ""id"": ""neighborhood.broken_hub"", ""version"": 1, ""kind"": ""neighborhood"" },
                            ""entries"": {
                                ""neighborhood"": { ""kind"": ""neighborhood"", ""def"": { ""name"": ""Broken Hub"", ""region"": ""sol"", ""setting"": ""station"" } },
                                ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""name"": ""Hub"", ""floors"": [{ ""index"": 0, ""name"": ""Deck 0"", ""z_offset_m"": 0, ""height_m"": 4.5 }] } },
                                ""room.dock"": {
                                    ""kind"": ""room"",
                                    ""def"": {
                                        ""name"": ""Main Dock"", ""short_desc"": """",
                                        ""desc"": ""You see warp hulls landing on gravity plating."",
                                        ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] },
                                        ""footprint"": { ""rect"": [[0, 0], [20, 20]] }, ""markers"": [""port.dock""], ""details"": {}
                                    }
                                },
                                ""room.orphan"": {
                                    ""kind"": ""room"",
                                    ""def"": {
                                        ""name"": ""Orphan Vault"", ""short_desc"": ""Vault."", ""desc"": ""Short."",
                                        ""kind"": ""indoor"", ""surface"": { ""floor"": [""structure.hub"", 0] },
                                        ""footprint"": { ""rect"": [[40, 0], [60, 20]] }, ""details"": {}
                                    }
                                }
                            }
                        }")),
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.goods.table",
                        RepoPath = "market/goods.json",
                        CurrentDoc = JsonNode.Parse(@"{
                            ""version"": 10, ""measures"": [],
                            ""goods"": [{
                                ""id"": ""metals"", ""label"": ""Metals"", ""family"": ""metals"", ""class"": ""trade"",
                                ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.bulk"",
                                ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 0
                            }]
                        }"),
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.market.workshop_tariff",
                        RepoPath = "market/workshop_tariff.json",
                        CurrentDoc = JsonNode.Parse(@"{
                            ""version"": 99,
                            ""tariff"": {
                                ""cost_per_structural_point_repair"": 0,
                                ""duration_ic_per_structural_point_repair"": 36,
                                ""base_cost_reconstruct_section"": 80000,
                                ""base_duration_ic_reconstruct_section"": 28800,
                                ""cost_repair_component"": 20000,
                                ""duration_ic_repair_component"": 7200,
                                ""labor_cost_replace_component"": 40000,
                                ""duration_ic_replace_component"": 14400,
                                ""cost_per_ammo_round"": 25,
                                ""duration_ic_rearm_component"": 1800,
                                ""min_multiplier_permille"": 2500,
                                ""max_multiplier_permille"": 500
                            }
                        }"),
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.relays.service",
                        RepoPath = "relays/service-v1.json",
                        CurrentDoc = JsonNode.Parse(@"{
                            ""policy"": {
                                ""version"": 1, ""bytes_per_unit"": 128, ""short_message_bytes"": 64,
                                ""burst_units"": 1, ""standard_delay_s"": 600, ""deferred_min_s"": 300,
                                ""window_period_s"": 86400, ""window_start_s"": 0, ""window_duration_s"": 3600, ""aging_s"": 0
                            },
                            ""scandal_title"": """", ""scandal_summary"": """",
                            ""retail"": { ""version"": 1, ""standard_minor"": 500, ""priority_minor"": 100, ""quote_secs"": 0, ""reservation_secs"": 60 },
                            ""billing"": {
                                ""tariff"": { ""version"": 1, ""period_secs"": 86400, ""standard_minor"": 5000, ""priority_minor"": 2000, ""sovereign_minor"": 1000, ""quote_secs"": 0 },
                                ""governments"": []
                            }
                        }"),
                    },
                    new StagedContentFile
                    {
                        Id = "minds/patrol.rhai",
                        RepoPath = "minds/patrol.rhai",
                        CurrentDoc = JsonNode.Parse(@"{ ""kind"": ""mind_script"", ""source"": ""fn think() {}\n"" }"),
                    },
                };

                var wqrBExp = wqrSec["before"];
                var wqrB = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(wqrFiles, null);
                Assert.AreEqual(wqrBExp.Int("totalFiles", -1), wqrB.TotalFiles);
                Assert.AreEqual(wqrBExp.Int("auditedFiles", -1), wqrB.AuditedFiles);
                Assert.AreEqual(wqrBExp.Int("unsupportedFiles", -1), wqrB.UnsupportedFiles);
                Assert.AreEqual(wqrBExp.Int("passingFiles", -1), wqrB.PassingFiles);
                Assert.AreEqual(wqrBExp.Int("blockedFiles", -1), wqrB.BlockedFiles);
                Assert.AreEqual(wqrBExp.Int("healableFiles", -1), wqrB.HealableFiles);
                Assert.AreEqual(wqrBExp.Int("totalErrors", -1), wqrB.TotalErrors);
                Assert.AreEqual(wqrBExp.Int("totalWarnings", -1), wqrB.TotalWarnings);
                Assert.AreEqual(wqrBExp.Int("totalAutoFixable", -1), wqrB.TotalAutoFixable);
                Assert.AreEqual(wqrBExp.Int("lowestScore", -1), wqrB.LowestScore);
                Assert.AreEqual(wqrBExp.Int("averageScore", -1), wqrB.AverageScore);
                Assert.AreEqual(wqrBExp.Int("overallScore", -1), wqrB.OverallScore);
                Assert.AreEqual(wqrBExp.Str("overallGrade", ""), wqrB.OverallGrade);
                Assert.AreEqual(wqrBExp.Bool("readyForRelease", true), wqrB.ReadyForRelease);
                Assert.AreEqual(wqrBExp.Str("worstFileId", ""), wqrB.WorstFileId);
                var wqrExpRowOrder = wqrBExp["rowOrder"].AsArray();
                Assert.AreEqual(wqrExpRowOrder.Count, wqrB.Rows.Count);
                for (int wqrRi = 0; wqrRi < wqrExpRowOrder.Count; wqrRi++)
                    Assert.AreEqual(wqrExpRowOrder[wqrRi].AsString(""), wqrB.Rows[wqrRi].Id);

                var wqrAExp = wqrSec["after"];
                var wqrH = TacSimWorkspaceQualityRollupModel.HealStagedPacks(wqrFiles, null);
                Assert.AreEqual(wqrAExp.Bool("healed", false), wqrH.Healed);
                Assert.AreEqual(wqrAExp.Int("healedFilesCount", -1), wqrH.HealedFilesCount);
                Assert.AreEqual(wqrAExp.Int("totalActions", -1), wqrH.TotalActions);
                Assert.AreEqual(wqrAExp.Int("scoreBefore", -1), wqrH.ScoreBefore);
                Assert.AreEqual(wqrAExp.Int("scoreAfter", -1), wqrH.ScoreAfter);
                Assert.AreEqual(wqrAExp.Str("gradeBefore", ""), wqrH.GradeBefore);
                Assert.AreEqual(wqrAExp.Str("gradeAfter", ""), wqrH.GradeAfter);
                var wqrExpHealedIds = wqrAExp["healedIds"].AsArray();
                var wqrExpPerFileActions = wqrAExp["perFileActions"].AsArray();
                Assert.AreEqual(wqrExpHealedIds.Count, wqrH.HealedFiles.Count);
                for (int wqrHi = 0; wqrHi < wqrExpHealedIds.Count; wqrHi++)
                {
                    Assert.AreEqual(wqrExpHealedIds[wqrHi].AsString(""), wqrH.HealedFiles[wqrHi].Id);
                    Assert.AreEqual(wqrExpPerFileActions[wqrHi].AsInt(-1), wqrH.HealedFiles[wqrHi].ActionsCount);
                }
                Assert.AreEqual(wqrAExp.Int("passingFilesAfter", -1), wqrH.ReportAfter.PassingFiles);
                Assert.AreEqual(wqrAExp.Int("blockedFilesAfter", -1), wqrH.ReportAfter.BlockedFiles);
                Assert.AreEqual(wqrAExp.Int("totalErrorsAfter", -1), wqrH.ReportAfter.TotalErrors);
                Assert.AreEqual(wqrAExp.Int("totalWarningsAfter", -1), wqrH.ReportAfter.TotalWarnings);
                Assert.AreEqual(wqrAExp.Int("totalAutoFixableAfter", -1), wqrH.ReportAfter.TotalAutoFixable);
                Assert.AreEqual(wqrAExp.Int("overallScoreAfter", -1), wqrH.ReportAfter.OverallScore);
                Assert.AreEqual(wqrAExp.Str("overallGradeAfter", ""), wqrH.ReportAfter.OverallGrade);
                Assert.AreEqual(wqrAExp.Bool("readyForReleaseAfter", false), wqrH.ReportAfter.ReadyForRelease);

                var wqrNextMap = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
                for (int wqrMi = 0; wqrMi < wqrH.HealedFiles.Count; wqrMi++)
                    wqrNextMap[wqrH.HealedFiles[wqrMi].Id] = wqrH.HealedFiles[wqrMi].NextDoc;
                var wqrNextFiles = new List<StagedContentFile>(wqrFiles.Count);
                for (int wqrFi = 0; wqrFi < wqrFiles.Count; wqrFi++)
                {
                    var f = wqrFiles[wqrFi];
                    wqrNextFiles.Add(new StagedContentFile
                    {
                        Id = f.Id,
                        RepoPath = f.RepoPath,
                        CurrentDoc = wqrNextMap.TryGetValue(f.Id, out var nd) ? nd : f.CurrentDoc,
                    });
                }
                Assert.AreEqual(wqrAExp.Bool("secondRunHealed", true), TacSimWorkspaceQualityRollupModel.HealStagedPacks(wqrNextFiles, null).Healed);
            }

            // Unified Combat Unit & Ship Design Release Gate & 4-Stage Full Healer (engine #101)
            {
                var urgSec = fx["unitShipReleaseGateAndFullHealer"];
                var urgShipDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.broken_ship"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                    ""entries"": {
                        ""tacsim.unit.broken_ship"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Broken Freighter"", ""class"": ""hauler"",
                                ""sections"": [{
                                    ""id"": ""hull"", ""internals"": 120,
                                    ""facets"": [
                                        { ""id"": ""front"", ""armor"": 60 },
                                        { ""id"": ""left"", ""armor"": 50 },
                                        { ""id"": ""right"", ""armor"": 50 },
                                        { ""id"": ""rear"", ""armor"": 40 }
                                    ],
                                    ""consequences"": []
                                }],
                                ""components"": [
                                    { ""id"": ""laser_a"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                    { ""id"": ""laser_a"", ""section"": ""ghost_section"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } }
                                ],
                                ""silhouettes"": [
                                    { ""band"": ""front"", ""width_cm"": 1200, ""height_cm"": 600, ""weights"": [{ ""section"": ""hull"", ""facet"": ""front"", ""weight"": 50 }] }
                                ],
                                ""logistics"": {
                                    ""dry_mass_t"": 0, ""berths"": 4, ""occupant_allowance_kg"": 1500, ""payload_ceiling_kg"": 90000,
                                    ""stowage"": {
                                        ""cargo"": { ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 100000, ""si.volume_l"": 120000 } },
                                        ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 5000 } },
                                        ""provisions"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 10, ""si.volume_l"": 25 } }
                                    },
                                    ""drive"": { ""class"": ""coast_hauler"", ""law"": { ""flip"": { ""accel_mg"": 1000, ""exhaust_kms"": 26833, ""landing_accel_mg"": 20 } } }
                                },
                                ""interior"": {
                                    ""airlock"": ""room.airlock"",
                                    ""berths_slot"": { ""room"": ""room.airlock"", ""maximum_items"": 1 },
                                    ""rooms"": [
                                        { ""id"": ""room.airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"", ""desc"": ""Main ship airlock."" },
                                        { ""id"": ""room.bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"", ""desc"": ""Flight bridge."" },
                                        { ""id"": ""room.isolated"", ""name"": ""Isolated Bay"", ""kind"": ""walkable"", ""desc"": ""Sealed bay."" }
                                    ],
                                    ""exits"": [{ ""from"": ""room.airlock"", ""to"": ""room.bridge"", ""name"": ""bridge"" }]
                                }
                            }
                        }
                    }
                }");

                var urgSbExp = urgSec["shipBefore"];
                var urgSB = TacSimUnitReleaseGateModel.AnalyzeReleaseGate(urgShipDoc, "inner_corridor");
                Assert.AreEqual(urgSbExp.Bool("isShip", false), urgSB.IsShip);
                Assert.AreEqual(urgSbExp.Bool("hasInterior", false), urgSB.HasInterior);
                Assert.AreEqual(urgSbExp.Bool("hasLogistics", false), urgSB.HasLogistics);
                Assert.AreEqual(urgSbExp.Int("loadoutScore", -1), urgSB.LoadoutScore);
                Assert.AreEqual(urgSbExp.Int("survivabilityScore", -1), urgSB.SurvivabilityScore);
                Assert.AreEqual(urgSbExp.Int("interiorScore", -1), urgSB.InteriorScore);
                Assert.AreEqual(urgSbExp.Int("flightScore", -1), urgSB.FlightScore);
                Assert.AreEqual(urgSbExp.Int("errorCount", -1), urgSB.ErrorCount);
                Assert.AreEqual(urgSbExp.Int("warningCount", -1), urgSB.WarningCount);
                Assert.AreEqual(urgSbExp.Int("autoFixableCount", -1), urgSB.AutoFixableCount);
                Assert.AreEqual(urgSbExp.Int("readinessScore", -1), urgSB.ReadinessScore);
                Assert.AreEqual(urgSbExp.Str("grade", ""), urgSB.Grade);
                Assert.AreEqual(urgSbExp.Bool("readyForRelease", true), urgSB.ReadyForRelease);

                var urgSaExp = urgSec["shipAfter"];
                var urgSH = TacSimUnitReleaseGateModel.HealUnitFull(urgShipDoc, "inner_corridor");
                Assert.AreEqual(urgSaExp.Bool("healed", false), urgSH.Healed);
                Assert.AreEqual(urgSaExp.Int("loadoutFixes", -1), urgSH.LoadoutFixes);
                Assert.AreEqual(urgSaExp.Int("survivabilityFixes", -1), urgSH.SurvivabilityFixes);
                Assert.AreEqual(urgSaExp.Int("flightFixes", -1), urgSH.FlightFixes);
                Assert.AreEqual(urgSaExp.Int("interiorFixes", -1), urgSH.InteriorFixes);
                Assert.AreEqual(urgSaExp.Int("totalActions", -1), urgSH.TotalActions);
                Assert.AreEqual(urgSaExp.Int("loadoutScoreAfter", -1), urgSH.ReportAfter.LoadoutScore);
                Assert.AreEqual(urgSaExp.Int("survivabilityScoreAfter", -1), urgSH.ReportAfter.SurvivabilityScore);
                Assert.AreEqual(urgSaExp.Int("interiorScoreAfter", -1), urgSH.ReportAfter.InteriorScore);
                Assert.AreEqual(urgSaExp.Int("flightScoreAfter", -1), urgSH.ReportAfter.FlightScore);
                Assert.AreEqual(urgSaExp.Int("errorCountAfter", -1), urgSH.ReportAfter.ErrorCount);
                Assert.AreEqual(urgSaExp.Int("warningCountAfter", -1), urgSH.ReportAfter.WarningCount);
                Assert.AreEqual(urgSaExp.Int("autoFixableCountAfter", -1), urgSH.ReportAfter.AutoFixableCount);
                Assert.AreEqual(urgSaExp.Int("readinessScoreAfter", -1), urgSH.ReportAfter.ReadinessScore);
                Assert.AreEqual(urgSaExp.Str("gradeAfter", ""), urgSH.ReportAfter.Grade);
                Assert.AreEqual(urgSaExp.Bool("readyForReleaseAfter", false), urgSH.ReportAfter.ReadyForRelease);
                Assert.AreEqual(urgSaExp.Bool("secondRunHealed", true), TacSimUnitReleaseGateModel.HealUnitFull(urgSH.Doc, "inner_corridor").Healed);

                var urgTankDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.broken_tank"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                    ""entries"": {
                        ""tacsim.unit.broken_tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Broken Line Tank"", ""class"": ""armour"",
                                ""sections"": [{
                                    ""id"": ""hull"", ""internals"": 200,
                                    ""facets"": [
                                        { ""id"": ""front"", ""armor"": 400 },
                                        { ""id"": ""left"", ""armor"": 250 },
                                        { ""id"": ""right"", ""armor"": 250 },
                                        { ""id"": ""rear"", ""armor"": 150 },
                                        { ""id"": ""top"", ""armor"": 100 }
                                    ],
                                    ""consequences"": []
                                }],
                                ""components"": [
                                    { ""id"": ""gun"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                    { ""id"": ""gun"", ""section"": ""missing_turret"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } }
                                ],
                                ""silhouettes"": [
                                    { ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240, ""weights"": [{ ""section"": ""hull"", ""facet"": ""front"", ""weight"": 50 }] }
                                ]
                            }
                        }
                    }
                }");

                var urgTbExp = urgSec["tankBefore"];
                var urgTB = TacSimUnitReleaseGateModel.AnalyzeReleaseGate(urgTankDoc);
                Assert.AreEqual(urgTbExp.Bool("isShip", true), urgTB.IsShip);
                Assert.AreEqual(urgTbExp.Bool("hasInterior", true), urgTB.HasInterior);
                Assert.AreEqual(urgTbExp.Bool("hasLogistics", true), urgTB.HasLogistics);
                Assert.AreEqual(urgTbExp.Int("loadoutScore", -1), urgTB.LoadoutScore);
                Assert.AreEqual(urgTbExp.Int("survivabilityScore", -1), urgTB.SurvivabilityScore);
                Assert.AreEqual(urgTbExp.Int("errorCount", -1), urgTB.ErrorCount);
                Assert.AreEqual(urgTbExp.Int("warningCount", -1), urgTB.WarningCount);
                Assert.AreEqual(urgTbExp.Int("autoFixableCount", -1), urgTB.AutoFixableCount);
                Assert.AreEqual(urgTbExp.Int("readinessScore", -1), urgTB.ReadinessScore);
                Assert.AreEqual(urgTbExp.Str("grade", ""), urgTB.Grade);
                Assert.AreEqual(urgTbExp.Bool("readyForRelease", true), urgTB.ReadyForRelease);

                var urgTaExp = urgSec["tankAfter"];
                var urgTH = TacSimUnitReleaseGateModel.HealUnitFull(urgTankDoc);
                Assert.AreEqual(urgTaExp.Bool("healed", false), urgTH.Healed);
                Assert.AreEqual(urgTaExp.Int("loadoutFixes", -1), urgTH.LoadoutFixes);
                Assert.AreEqual(urgTaExp.Int("survivabilityFixes", -1), urgTH.SurvivabilityFixes);
                Assert.AreEqual(urgTaExp.Int("flightFixes", -1), urgTH.FlightFixes);
                Assert.AreEqual(urgTaExp.Int("interiorFixes", -1), urgTH.InteriorFixes);
                Assert.AreEqual(urgTaExp.Int("totalActions", -1), urgTH.TotalActions);
                Assert.AreEqual(urgTaExp.Int("readinessScoreAfter", -1), urgTH.ReportAfter.ReadinessScore);
                Assert.AreEqual(urgTaExp.Str("gradeAfter", ""), urgTH.ReportAfter.Grade);
                Assert.AreEqual(urgTaExp.Bool("readyForReleaseAfter", false), urgTH.ReportAfter.ReadyForRelease);
                Assert.AreEqual(urgTaExp.Bool("secondRunHealed", true), TacSimUnitReleaseGateModel.HealUnitFull(urgTH.Doc).Healed);
            }

            // Full 28-Domain Workspace Quality Rollup & Multi-Domain Batch Healer (engine #102)
            {
                var w28Sec = fx["workspaceFull28DomainBatchHealer"];
                var w28Files = new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = "tacsim.unit.broken_tank",
                        RepoPath = "units/broken_tank.json",
                        CurrentDoc = JsonNode.Parse(@"{
                            ""manifest"": { ""id"": ""tacsim.pack.broken_tank"", ""version"": 1, ""kind"": ""rules_definition"", ""requires"": [] },
                            ""entries"": {
                                ""tacsim.unit.broken_tank"": {
                                    ""kind"": ""unit"",
                                    ""def"": {
                                        ""label"": ""Broken Tank"", ""class"": ""armour"",
                                        ""sections"": [{
                                            ""id"": ""hull"", ""internals"": 200,
                                            ""facets"": [
                                                { ""id"": ""front"", ""armor"": 400 },
                                                { ""id"": ""left"", ""armor"": 250 },
                                                { ""id"": ""right"", ""armor"": 250 },
                                                { ""id"": ""rear"", ""armor"": 150 },
                                                { ""id"": ""top"", ""armor"": 100 }
                                            ],
                                            ""consequences"": []
                                        }],
                                        ""components"": [
                                            { ""id"": ""gun"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } },
                                            { ""id"": ""gun"", ""section"": ""missing_turret"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.laser_mk1"" } }
                                        ],
                                        ""silhouettes"": [
                                            { ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240, ""weights"": [{ ""section"": ""hull"", ""facet"": ""front"", ""weight"": 50 }] }
                                        ]
                                    }
                                }
                            }
                        }"),
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.tool.broken_drill",
                        RepoPath = "tools/broken_drill.json",
                        CurrentDoc = JsonNode.Parse(@"{ ""version"": 1, ""id"": """", ""label"": """", ""role"": { ""kind"": ""drill"", ""power_w"": 0, ""rate_kg_per_s"": 0 } }"),
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.resources.broken",
                        RepoPath = "resources.json",
                        CurrentDoc = JsonNode.Parse(@"{ ""version"": 1, ""resources"": [{ ""id"": ""iron_ore"", ""label"": """", ""code"": ""iron_ore"", ""family"": ""metals"", ""scale"": 0 }] }"),
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.mind.broken_manifest",
                        RepoPath = "minds/broken.json",
                        CurrentDoc = JsonNode.Parse(@"{ ""name"": """", ""rated_class"": ""invalid_class"", ""ops_ceiling"": 0, ""api"": [], ""stock"": {} }"),
                    },
                    new StagedContentFile
                    {
                        Id = "tacsim.hardware.broken",
                        RepoPath = "hardware/governed_hardware.json",
                        CurrentDoc = JsonNode.Parse(@"{
                            ""manifest"": { ""id"": ""tacsim.hardware.broken"", ""version"": 1, ""kind"": ""rules_definition"" },
                            ""entries"": { ""tacsim.hardware.catalogue"": { ""kind"": ""hardware_catalogue"", ""def"": { ""tiers"": [] } } }
                        }"),
                    },
                };

                var w28BExp = w28Sec["before"];
                var w28B = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(w28Files, null);
                Assert.AreEqual(w28BExp.Int("totalFiles", -1), w28B.TotalFiles);
                Assert.AreEqual(w28BExp.Int("auditedFiles", -1), w28B.AuditedFiles);
                Assert.AreEqual(w28BExp.Int("blockedFiles", -1), w28B.BlockedFiles);
                Assert.AreEqual(w28BExp.Int("passingFiles", -1), w28B.PassingFiles);
                Assert.AreEqual(w28BExp.Int("healableFiles", -1), w28B.HealableFiles);
                Assert.AreEqual(w28BExp.Int("totalErrors", -1), w28B.TotalErrors);
                Assert.AreEqual(w28BExp.Int("totalWarnings", -1), w28B.TotalWarnings);
                Assert.AreEqual(w28BExp.Int("totalAutoFixable", -1), w28B.TotalAutoFixable);
                Assert.AreEqual(w28BExp.Int("overallScore", -1), w28B.OverallScore);
                Assert.AreEqual(w28BExp.Str("overallGrade", ""), w28B.OverallGrade);
                Assert.AreEqual(w28BExp.Bool("readyForRelease", true), w28B.ReadyForRelease);
                var w28ExpDoms = w28BExp["domains"].AsArray();
                Assert.AreEqual(w28ExpDoms.Count, w28B.Rows.Count);
                for (int w28Di = 0; w28Di < w28ExpDoms.Count; w28Di++)
                    Assert.AreEqual(w28ExpDoms[w28Di].AsString(""), $"{w28B.Rows[w28Di].Id}:{w28B.Rows[w28Di].Domain}:{w28B.Rows[w28Di].ReadinessScore}");

                var w28AExp = w28Sec["after"];
                var w28H = TacSimWorkspaceQualityRollupModel.HealStagedPacks(w28Files, null);
                Assert.AreEqual(w28AExp.Bool("healed", false), w28H.Healed);
                Assert.AreEqual(w28AExp.Int("healedFilesCount", -1), w28H.HealedFilesCount);
                Assert.AreEqual(w28AExp.Int("totalActions", -1), w28H.TotalActions);
                Assert.AreEqual(w28AExp.Int("scoreBefore", -1), w28H.ScoreBefore);
                Assert.AreEqual(w28AExp.Int("scoreAfter", -1), w28H.ScoreAfter);
                Assert.AreEqual(w28AExp.Str("gradeBefore", ""), w28H.GradeBefore);
                Assert.AreEqual(w28AExp.Str("gradeAfter", ""), w28H.GradeAfter);
                var w28ExpIds = w28AExp["healedIds"].AsArray();
                var w28ExpAct = w28AExp["perFileActions"].AsArray();
                Assert.AreEqual(w28ExpIds.Count, w28H.HealedFiles.Count);
                for (int w28Hi = 0; w28Hi < w28ExpIds.Count; w28Hi++)
                {
                    Assert.AreEqual(w28ExpIds[w28Hi].AsString(""), w28H.HealedFiles[w28Hi].Id);
                    Assert.AreEqual(w28ExpAct[w28Hi].AsInt(-1), w28H.HealedFiles[w28Hi].ActionsCount);
                }
                Assert.AreEqual(w28AExp.Int("blockedFilesAfter", -1), w28H.ReportAfter.BlockedFiles);
                Assert.AreEqual(w28AExp.Int("passingFilesAfter", -1), w28H.ReportAfter.PassingFiles);
                Assert.AreEqual(w28AExp.Int("totalErrorsAfter", -1), w28H.ReportAfter.TotalErrors);
                Assert.AreEqual(w28AExp.Int("totalWarningsAfter", -1), w28H.ReportAfter.TotalWarnings);
                Assert.AreEqual(w28AExp.Int("overallScoreAfter", -1), w28H.ReportAfter.OverallScore);
                Assert.AreEqual(w28AExp.Str("overallGradeAfter", ""), w28H.ReportAfter.OverallGrade);
                Assert.AreEqual(w28AExp.Bool("readyForReleaseAfter", false), w28H.ReportAfter.ReadyForRelease);

                var w28NextMap = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
                for (int w28Mi = 0; w28Mi < w28H.HealedFiles.Count; w28Mi++)
                    w28NextMap[w28H.HealedFiles[w28Mi].Id] = w28H.HealedFiles[w28Mi].NextDoc;
                var w28NextFiles = new List<StagedContentFile>(w28Files.Count);
                for (int w28Fi = 0; w28Fi < w28Files.Count; w28Fi++)
                {
                    var f = w28Files[w28Fi];
                    w28NextFiles.Add(new StagedContentFile
                    {
                        Id = f.Id,
                        RepoPath = f.RepoPath,
                        CurrentDoc = w28NextMap.TryGetValue(f.Id, out var nd) ? nd : f.CurrentDoc,
                    });
                }
                Assert.AreEqual(w28AExp.Bool("secondRunHealed", true), TacSimWorkspaceQualityRollupModel.HealStagedPacks(w28NextFiles, null).Healed);
            }

            // Cast & NPC Pack Release Gate + 30-Domain Workspace Quality Rollup (engine #103)
            {
                var crgSec = fx["castReleaseGateAnd30DomainRollup"];
                var crgCat = ContentStudioCatalog.Empty();
                var crgSt = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4, LatchedVersion = 4 };
                crgSt.Rooms.Add(new StudioRoomEntry { Id = "room.c01_berth_gallery", Name = "Berth Gallery", Zone = "public" });
                crgSt.Rooms.Add(new StudioRoomEntry { Id = "room.c04_concourse", Name = "Concourse", Zone = "public" });
                crgSt.Rooms.Add(new StudioRoomEntry { Id = "room.c15_maintenance", Name = "Maintenance", Zone = "restricted" });
                crgCat.Stations.Add(crgSt);

                var crgCastDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.cast.ceres_broken"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""lore.blank_tag"": { ""kind"": ""lore"", ""def"": { ""tag"": """", ""entries"": [] } },
                        ""lore.orphan_pool"": {
                            ""kind"": ""lore"",
                            ""def"": { ""tag"": ""orphan_pool"", ""entries"": [{ ""tier"": ""public"", ""subject"": ""Notice"", ""fact"": ""Standing berth tariff."", ""source"": """" }] }
                        },
                        ""npc.alpha"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": """",
                                ""room_pack"": ""neighborhood.unknown_port"",
                                ""room"": ""room.void"",
                                ""tier"": ""major"",
                                ""tags"": [""ghost_tag""],
                                ""profile"": {
                                    ""persona"": ""Short"",
                                    ""speech_style"": """",
                                    ""daily_tokens"": 2600,
                                    ""interfaces"": [""quest"", ""coop""],
                                    ""command_refs"": [""+a"", ""+b"", ""+c"", ""+d"", ""+e"", ""+f"", ""+g"", ""+h"", ""+i""],
                                    ""fallback"": []
                                }
                            }
                        },
                        ""npc.beta"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Beta Clerk"",
                                ""room_pack"": ""neighborhood.ceres_freeport"",
                                ""room"": ""room.missing_bay"",
                                ""tier"": ""minor"",
                                ""tags"": [""orphan_pool""],
                                ""profile"": {
                                    ""persona"": ""Registry clerk who stamps shipping manifests with crisp precision."",
                                    ""speech_style"": ""Clipped."",
                                    ""daily_tokens"": 1800,
                                    ""interfaces"": [""hire""],
                                    ""command_refs"": [],
                                    ""fallback"": [""Stand by.""]
                                }
                            }
                        },
                        ""npc.gamma"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Gamma Clerk"",
                                ""room_pack"": ""neighborhood.ceres_freeport"",
                                ""room"": ""room.c04_concourse"",
                                ""tier"": ""minor"",
                                ""tags"": [],
                                ""profile"": {
                                    ""persona"": ""Registry clerk who stamps shipping manifests with crisp precision."",
                                    ""speech_style"": ""Dry."",
                                    ""daily_tokens"": 1800,
                                    ""interfaces"": [],
                                    ""command_refs"": [],
                                    ""fallback"": []
                                }
                            }
                        }
                    }
                }");

                var crgRelayDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.relay.broken"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""network"": {
                            ""kind"": ""relay_network"",
                            ""def"": {
                                ""operator"": ""Freeport Relay"",
                                ""nodes"": {
                                    ""ceres"": {
                                        ""label"": ""Ceres Node"",
                                        ""place"": { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.deleted_anchor"" },
                                        ""coverage"": [
                                            { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c04_concourse"" },
                                            { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c04_concourse"" },
                                            { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.ghost_room"" }
                                        ]
                                    }
                                },
                                ""links"": []
                            }
                        }
                    }
                }");

                var crgGbExp = crgSec["gateBefore"];
                var crgGb = TacSimCastPackAuditModel.AnalyzeReleaseGate(crgCastDoc, crgCat, 3000L);
                Assert.AreEqual(crgGbExp.Int("readinessScore", -1), crgGb.ReadinessScore);
                Assert.AreEqual(crgGbExp.Str("grade", ""), crgGb.Grade);
                Assert.AreEqual(crgGbExp.Bool("readyForRelease", true), crgGb.ReadyForRelease);
                Assert.AreEqual(crgGbExp.Int("errorCount", -1), crgGb.ErrorCount);
                Assert.AreEqual(crgGbExp.Int("warningCount", -1), crgGb.WarningCount);
                Assert.AreEqual(crgGbExp.Int("autoFixableCount", -1), crgGb.AutoFixableCount);
                var crgExpPillars = crgGbExp["pillarScores"].AsArray();
                Assert.AreEqual(crgExpPillars.Count, crgGb.Pillars.Count);
                for (int crgPi = 0; crgPi < crgExpPillars.Count; crgPi++)
                    Assert.AreEqual(crgExpPillars[crgPi].AsInt(-1), crgGb.Pillars[crgPi].Score);
                Assert.AreEqual(crgGbExp.Str("nextPriorityAction", ""), crgGb.NextPriorityAction);

                var crgGaExp = crgSec["gateAfter"];
                var crgGh = TacSimCastPackAuditModel.HealPackFull(crgCastDoc, crgCat, 3000L);
                Assert.AreEqual(crgGaExp.Bool("changed", false), crgGh.Changed);
                Assert.AreEqual(crgGaExp.Int("placementRepaired", -1), crgGh.PlacementRepaired);
                Assert.AreEqual(crgGaExp.Int("profilesEnriched", -1), crgGh.ProfilesEnriched);
                Assert.AreEqual(crgGaExp.Int("lorePoolsSeeded", -1), crgGh.LorePoolsSeeded);
                Assert.AreEqual(crgGaExp.Int("hygieneActions", -1), crgGh.HygieneActions);
                Assert.AreEqual(crgGaExp.Int("totalActions", -1), crgGh.TotalActions);
                Assert.AreEqual(crgGaExp.Int("readinessScoreAfter", -1), crgGh.AfterReadiness.ReadinessScore);
                Assert.AreEqual(crgGaExp.Str("gradeAfter", ""), crgGh.AfterReadiness.Grade);
                Assert.AreEqual(crgGaExp.Bool("readyForReleaseAfter", false), crgGh.AfterReadiness.ReadyForRelease);
                Assert.AreEqual(crgGaExp.Int("errorCountAfter", -1), crgGh.AfterReadiness.ErrorCount);
                Assert.AreEqual(crgGaExp.Int("warningCountAfter", -1), crgGh.AfterReadiness.WarningCount);
                Assert.AreEqual(crgGaExp.Int("autoFixableCountAfter", -1), crgGh.AfterReadiness.AutoFixableCount);
                Assert.AreEqual(crgGaExp.Bool("secondRunChanged", true), TacSimCastPackAuditModel.HealPackFull(crgGh.Doc, crgCat, 3000L).Changed);

                var crgStaged = new List<StagedContentFile>
                {
                    new StagedContentFile { Id = "tacsim.cast.ceres_broken", RepoPath = "crates/tacsim/content/cast/ceres_broken.json", CurrentDoc = crgCastDoc },
                    new StagedContentFile { Id = "tacsim.relay.broken", RepoPath = "crates/tacsim/content/relays/luna_ceres.json", CurrentDoc = crgRelayDoc },
                };
                var crgRbExp = crgSec["rollupBefore"];
                var crgRb = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(crgStaged, crgCat);
                Assert.AreEqual(crgRbExp.Int("totalFiles", -1), crgRb.TotalFiles);
                Assert.AreEqual(crgRbExp.Int("auditedFiles", -1), crgRb.AuditedFiles);
                Assert.AreEqual(crgRbExp.Int("blockedFiles", -1), crgRb.BlockedFiles);
                Assert.AreEqual(crgRbExp.Int("passingFiles", -1), crgRb.PassingFiles);
                Assert.AreEqual(crgRbExp.Int("totalErrors", -1), crgRb.TotalErrors);
                Assert.AreEqual(crgRbExp.Int("totalWarnings", -1), crgRb.TotalWarnings);
                Assert.AreEqual(crgRbExp.Int("totalAutoFixable", -1), crgRb.TotalAutoFixable);
                Assert.AreEqual(crgRbExp.Int("overallScore", -1), crgRb.OverallScore);
                Assert.AreEqual(crgRbExp.Str("overallGrade", ""), crgRb.OverallGrade);
                Assert.AreEqual(crgRbExp.Bool("readyForRelease", true), crgRb.ReadyForRelease);
                var crgExpDoms = crgRbExp["domains"].AsArray();
                Assert.AreEqual(crgExpDoms.Count, crgRb.Rows.Count);
                for (int crgDi = 0; crgDi < crgExpDoms.Count; crgDi++)
                    Assert.AreEqual(crgExpDoms[crgDi].AsString(""), $"{crgRb.Rows[crgDi].Id}:{crgRb.Rows[crgDi].Domain}:{crgRb.Rows[crgDi].ReadinessScore}");

                var crgRaExp = crgSec["rollupAfter"];
                var crgRh = TacSimWorkspaceQualityRollupModel.HealStagedPacks(crgStaged, crgCat);
                Assert.AreEqual(crgRaExp.Bool("healed", false), crgRh.Healed);
                Assert.AreEqual(crgRaExp.Int("healedFilesCount", -1), crgRh.HealedFilesCount);
                Assert.AreEqual(crgRaExp.Int("totalActions", -1), crgRh.TotalActions);
                Assert.AreEqual(crgRaExp.Int("scoreBefore", -1), crgRh.ScoreBefore);
                Assert.AreEqual(crgRaExp.Int("scoreAfter", -1), crgRh.ScoreAfter);
                Assert.AreEqual(crgRaExp.Str("gradeBefore", ""), crgRh.GradeBefore);
                Assert.AreEqual(crgRaExp.Str("gradeAfter", ""), crgRh.GradeAfter);
                Assert.AreEqual(crgRaExp.Int("blockedFilesAfter", -1), crgRh.ReportAfter.BlockedFiles);
                Assert.AreEqual(crgRaExp.Int("passingFilesAfter", -1), crgRh.ReportAfter.PassingFiles);
                Assert.AreEqual(crgRaExp.Int("totalErrorsAfter", -1), crgRh.ReportAfter.TotalErrors);
                Assert.AreEqual(crgRaExp.Int("totalWarningsAfter", -1), crgRh.ReportAfter.TotalWarnings);
                Assert.AreEqual(crgRaExp.Int("overallScoreAfter", -1), crgRh.ReportAfter.OverallScore);
                Assert.AreEqual(crgRaExp.Str("overallGradeAfter", ""), crgRh.ReportAfter.OverallGrade);
                Assert.AreEqual(crgRaExp.Bool("readyForReleaseAfter", false), crgRh.ReportAfter.ReadyForRelease);

                var crgNextMap = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
                for (int crgMi = 0; crgMi < crgRh.HealedFiles.Count; crgMi++)
                    crgNextMap[crgRh.HealedFiles[crgMi].Id] = crgRh.HealedFiles[crgMi].NextDoc;
                var crgNextFiles = new List<StagedContentFile>(crgStaged.Count);
                for (int crgFi = 0; crgFi < crgStaged.Count; crgFi++)
                {
                    var f = crgStaged[crgFi];
                    crgNextFiles.Add(new StagedContentFile
                    {
                        Id = f.Id,
                        RepoPath = f.RepoPath,
                        CurrentDoc = crgNextMap.TryGetValue(f.Id, out var nd) ? nd : f.CurrentDoc,
                    });
                }
                Assert.AreEqual(crgRaExp.Bool("secondRunHealed", true), TacSimWorkspaceQualityRollupModel.HealStagedPacks(crgNextFiles, crgCat).Healed);
            }

            // Unified Workspace PR Release Pipeline & Baseline-vs-Staged Quality Delta (engine #104)
            {
                var wrpSec = fx["workspaceReleasePipelineAndQualityDelta"];
                string wrpGoodDrillJson = @"{
                    ""version"": 1,
                    ""id"": ""tacsim.tool.drill_core_mk1"",
                    ""label"": ""Mk1 core drill"",
                    ""role"": { ""drill"": { ""cycle_s"": 1800, ""rock_factor"": 2, ""energy_cu"": 2000, ""yield_t"": { ""lean"": 1, ""fair"": 2, ""rich"": 3 } } },
                    ""note"": ""Standard Mk1 drill rig.""
                }";
                var wrpBrokenDrill = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""id"": ""tacsim.tool.drill_core_mk1"",
                    ""label"": """",
                    ""role"": { ""drill"": { ""cycle_s"": 0, ""rock_factor"": 0, ""energy_cu"": 0, ""yield_t"": { ""lean"": 0, ""fair"": 0, ""rich"": 0 } } }
                }");
                string wrpCastBaseJson = @"{
                    ""manifest"": { ""id"": ""tacsim.cast.ceres_latched"", ""version"": 2, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""npc.clerk"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Clerk"",
                                ""room_pack"": ""neighborhood.ceres_freeport"",
                                ""room"": ""room.c04_concourse"",
                                ""tier"": ""minor"",
                                ""tags"": [],
                                ""profile"": { ""persona"": ""Short"", ""speech_style"": ""Crisp."", ""interfaces"": [], ""command_refs"": [], ""fallback"": [] }
                            }
                        }
                    }
                }";
                var wrpCastEdited = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.cast.ceres_latched"", ""version"": 2, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""npc.clerk"": {
                            ""kind"": ""npc"",
                            ""def"": {
                                ""name"": ""Clerk"",
                                ""room_pack"": ""neighborhood.ceres_freeport"",
                                ""room"": ""room.c04_concourse"",
                                ""tier"": ""minor"",
                                ""tags"": [],
                                ""profile"": { ""persona"": ""Short"", ""speech_style"": """", ""interfaces"": [""quest""], ""command_refs"": [], ""fallback"": [] }
                            }
                        }
                    }
                }");
                string wrpQuestBaseJson = @"{
                    ""manifest"": { ""id"": ""tacsim.quests.dependent"", ""version"": 1, ""kind"": ""campaign_seed"", ""requires"": [{ ""id"": ""tacsim.cast.ceres_latched"", ""version"": 2 }] },
                    ""entries"": {
                        ""quest.intro"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.clerk"",
                                ""npc_pack"": ""tacsim.cast.ceres_latched"",
                                ""prerequisite"": ""open"",
                                ""title"": ""Dockside Orientation"",
                                ""introduction"": ""Check in at the concourse desk when you are ready."",
                                ""destination"": ""ceres"",
                                ""checkpoints"": [{ ""id"": ""cp1"", ""title"": ""Meet Clerk"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c04_concourse"", ""instructions"": ""Speak with the clerk on duty."", ""objective"": { ""kind"": ""coop_enrolment"" } }],
                                ""completion"": ""Orientation logged in the port register.""
                            }
                        }
                    }
                }";
                var wrpQuestEdited = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.quests.dependent"", ""version"": 1, ""kind"": ""campaign_seed"", ""requires"": [{ ""id"": ""tacsim.cast.ceres_latched"", ""version"": 2 }] },
                    ""entries"": {
                        ""quest.intro"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.clerk"",
                                ""npc_pack"": ""tacsim.cast.ceres_latched"",
                                ""prerequisite"": ""open"",
                                ""title"": ""Dockside Orientation (Revised)"",
                                ""introduction"": ""Check in at the concourse desk when you are ready."",
                                ""destination"": ""ceres"",
                                ""checkpoints"": [{ ""id"": ""cp1"", ""title"": ""Meet Clerk"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c04_concourse"", ""instructions"": ""Speak with the clerk on duty."", ""objective"": { ""kind"": ""coop_enrolment"" } }],
                                ""completion"": ""Orientation logged in the port register.""
                            }
                        }
                    }
                }");
                var wrpNewMindBroken = JsonNode.Parse(@"{ ""name"": """", ""rated_class"": ""invalid_class"", ""ops_ceiling"": 0, ""api"": [], ""stock"": {} }");

                var wrpFiles = new List<StagedContentFile>
                {
                    new StagedContentFile { Id = "tacsim.tool.regressed_drill", RepoPath = "tools/drill_regressed.json", BaselinePrettyJson = wrpGoodDrillJson, CurrentDoc = wrpBrokenDrill },
                    new StagedContentFile { Id = "tacsim.cast.ceres_latched", RepoPath = "cast/ceres_latched.json", BaselinePrettyJson = wrpCastBaseJson, CurrentDoc = wrpCastEdited, LatchedVersion = 2, PreserveHistorical = false },
                    new StagedContentFile { Id = "tacsim.quests.dependent", RepoPath = "quests/dependent.json", BaselinePrettyJson = wrpQuestBaseJson, CurrentDoc = wrpQuestEdited },
                    new StagedContentFile { Id = "tacsim.noise.unchanged", RepoPath = "tools/unchanged.json", BaselinePrettyJson = wrpGoodDrillJson, CurrentDoc = JsonNode.Parse(wrpGoodDrillJson), IsChecked = true, Digest = "abc" },
                    new StagedContentFile { Id = "tacsim.mind.new_manifest", RepoPath = "minds/new_doctrine.json", BaselinePrettyJson = string.Empty, CurrentDoc = wrpNewMindBroken },
                };
                var wrpPacks = new List<StudioPackSummary>
                {
                    new StudioPackSummary { Id = "tacsim.cast.ceres_latched", RepoPath = "cast/ceres_latched.json", Version = 2 },
                    new StudioPackSummary { Id = "tacsim.quests.dependent", RepoPath = "quests/dependent.json", Version = 1 },
                };

                var wrpDbExp = wrpSec["deltaBefore"];
                var wrpDb = TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(wrpFiles, null);
                Assert.AreEqual(wrpDbExp.Int("totalFiles", -1), wrpDb.TotalFiles);
                Assert.AreEqual(wrpDbExp.Int("comparedFiles", -1), wrpDb.ComparedFiles);
                Assert.AreEqual(wrpDbExp.Int("newFiles", -1), wrpDb.NewFiles);
                Assert.AreEqual(wrpDbExp.Int("improvedCount", -1), wrpDb.ImprovedCount);
                Assert.AreEqual(wrpDbExp.Int("regressedCount", -1), wrpDb.RegressedCount);
                Assert.AreEqual(wrpDbExp.Int("unchangedCount", -1), wrpDb.UnchangedCount);
                Assert.AreEqual(wrpDbExp.Int("netScoreDelta", -999), wrpDb.NetScoreDelta);
                Assert.AreEqual(wrpDbExp.Int("netErrorDelta", -999), wrpDb.NetErrorDelta);
                Assert.AreEqual(wrpDbExp.Bool("hasRegressions", false), wrpDb.HasRegressions);
                var wrpExpRegr = wrpDbExp["regressedFileIds"].AsArray();
                Assert.AreEqual(wrpExpRegr.Count, wrpDb.RegressedFileIds.Count);
                for (int wrpRi = 0; wrpRi < wrpExpRegr.Count; wrpRi++)
                    Assert.AreEqual(wrpExpRegr[wrpRi].AsString(""), wrpDb.RegressedFileIds[wrpRi]);

                var wrpPExp = wrpSec["pipeline"];
                var wrpRes = TacSimWorkspaceQualityRollupModel.RunWorkspaceReleasePipeline(wrpFiles, null, wrpPacks);
                Assert.AreEqual(wrpPExp.Bool("changed", false), wrpRes.Changed);
                Assert.AreEqual(wrpPExp.Int("qualityActionsCount", -1), wrpRes.QualityActionsCount);
                Assert.AreEqual(wrpPExp.Int("prepActionsCount", -1), wrpRes.PrepActionsCount);
                Assert.AreEqual(wrpPExp.Int("totalActions", -1), wrpRes.TotalActions);
                Assert.AreEqual(wrpPExp.Int("finalFileCount", -1), wrpRes.Files.Count);
                var wrpExpHealed = wrpPExp["healedFileIds"].AsArray();
                Assert.AreEqual(wrpExpHealed.Count, wrpRes.HealedFileIds.Count);
                for (int wrpHi = 0; wrpHi < wrpExpHealed.Count; wrpHi++)
                    Assert.AreEqual(wrpExpHealed[wrpHi].AsString(""), wrpRes.HealedFileIds[wrpHi]);
                var wrpExpUpd = wrpPExp["updatedDocIds"].AsArray();
                Assert.AreEqual(wrpExpUpd.Count, wrpRes.UpdatedDocs.Count);
                for (int wrpUi = 0; wrpUi < wrpExpUpd.Count; wrpUi++)
                    Assert.AreEqual(wrpExpUpd[wrpUi].AsString(""), wrpRes.UpdatedDocs[wrpUi].Id);
                var wrpExpPruned = wrpPExp["prunedIds"].AsArray();
                Assert.AreEqual(wrpExpPruned.Count, wrpRes.PrunedIds.Count);
                for (int wrpPri = 0; wrpPri < wrpExpPruned.Count; wrpPri++)
                    Assert.AreEqual(wrpExpPruned[wrpPri].AsString(""), wrpRes.PrunedIds[wrpPri]);
                var wrpExpSnaps = wrpPExp["snapshotsEnabledIds"].AsArray();
                Assert.AreEqual(wrpExpSnaps.Count, wrpRes.SnapshotsEnabledIds.Count);
                for (int wrpSi = 0; wrpSi < wrpExpSnaps.Count; wrpSi++)
                    Assert.AreEqual(wrpExpSnaps[wrpSi].AsString(""), wrpRes.SnapshotsEnabledIds[wrpSi]);
                Assert.AreEqual(wrpPExp.Int("bumpedVersionCount", -1), wrpRes.BumpedVersionCount);
                Assert.AreEqual(wrpPExp.Int("pinsSyncedCount", -1), wrpRes.PinsSyncedCount);
                Assert.AreEqual(wrpPExp.Int("qualityScoreBefore", -1), wrpRes.QualityScoreBefore);
                Assert.AreEqual(wrpPExp.Int("qualityScoreAfter", -1), wrpRes.QualityScoreAfter);
                Assert.AreEqual(wrpPExp.Str("qualityGradeBefore", ""), wrpRes.QualityGradeBefore);
                Assert.AreEqual(wrpPExp.Str("qualityGradeAfter", ""), wrpRes.QualityGradeAfter);
                Assert.AreEqual(wrpPExp.Int("prepScoreBefore", -1), wrpRes.PrepScoreBefore);
                Assert.AreEqual(wrpPExp.Int("prepScoreAfter", -1), wrpRes.PrepScoreAfter);
                Assert.AreEqual(wrpPExp.Int("regressionsBefore", -1), wrpRes.RegressionsBefore);
                Assert.AreEqual(wrpPExp.Int("regressionsAfter", -1), wrpRes.RegressionsAfter);
                Assert.AreEqual(wrpPExp.Bool("readyForPr", false), wrpRes.ReadyForPr);
                Assert.AreEqual(wrpPExp.Str("suggestedTitle", ""), wrpRes.SuggestedTitle);
                Assert.AreEqual(wrpPExp.Str("suggestedBranchSlug", ""), wrpRes.SuggestedBranchSlug);
                Assert.AreEqual(wrpPExp.Bool("hasQualitySectionInBody", false), wrpRes.ComposedPrBody.Contains("### Content Studio Quality Gate (30 Domains)"));
                Assert.AreEqual(wrpPExp.Bool("hasDeltaLineInBody", false), wrpRes.ComposedPrBody.Contains("Quality Delta vs. Baseline:"));

                var wrpDaExp = wrpSec["deltaAfter"];
                Assert.AreEqual(wrpDaExp.Int("totalFiles", -1), wrpRes.DeltaAfter.TotalFiles);
                Assert.AreEqual(wrpDaExp.Int("comparedFiles", -1), wrpRes.DeltaAfter.ComparedFiles);
                Assert.AreEqual(wrpDaExp.Int("newFiles", -1), wrpRes.DeltaAfter.NewFiles);
                Assert.AreEqual(wrpDaExp.Int("improvedCount", -1), wrpRes.DeltaAfter.ImprovedCount);
                Assert.AreEqual(wrpDaExp.Int("regressedCount", -1), wrpRes.DeltaAfter.RegressedCount);
                Assert.AreEqual(wrpDaExp.Int("unchangedCount", -1), wrpRes.DeltaAfter.UnchangedCount);
                Assert.AreEqual(wrpDaExp.Int("netScoreDelta", -999), wrpRes.DeltaAfter.NetScoreDelta);
                Assert.AreEqual(wrpDaExp.Int("netErrorDelta", -999), wrpRes.DeltaAfter.NetErrorDelta);
                Assert.AreEqual(wrpDaExp.Bool("hasRegressions", true), wrpRes.DeltaAfter.HasRegressions);

                var wrpRes2 = TacSimWorkspaceQualityRollupModel.RunWorkspaceReleasePipeline(wrpRes.Files, null, wrpPacks);
                Assert.AreEqual(wrpPExp.Bool("secondRunChanged", true), wrpRes2.Changed);
                Assert.AreEqual(wrpPExp.Int("secondRunTotalActions", -1), wrpRes2.TotalActions);
            }

            // Live Staged-Catalog Overlay & Cross-Pack Staged Reference Auto-Sync (engine #105)
            {
                var cpoSec = fx["stagedCatalogOverlayAndCrossPackSync"];
                string cpoStationBaseJson = @"{
                    ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 4, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""room.c04_concourse"": { ""kind"": ""room"", ""def"": { ""name"": ""Freeport Concourse"", ""zone"": ""public"" } },
                        ""room.c10_slack_line"": { ""kind"": ""room"", ""def"": { ""name"": ""The Slack Line"", ""zone"": ""public"" } },
                        ""room.c15_maintenance"": { ""kind"": ""room"", ""def"": { ""name"": ""Maintenance Bay"", ""zone"": ""restricted"" } }
                    }
                }";
                var cpoStationEdited = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 5, ""kind"": ""neighborhood"" },
                    ""entries"": {
                        ""room.c04_concourse"": { ""kind"": ""room"", ""def"": { ""name"": ""Freeport Concourse"", ""zone"": ""public"" } },
                        ""room.c10_crew_lounge"": { ""kind"": ""room"", ""def"": { ""name"": ""Crew Lounge"", ""zone"": ""public"" } },
                        ""room.c15_relay_bay"": { ""kind"": ""room"", ""def"": { ""name"": ""Maintenance Bay"", ""zone"": ""restricted"" } },
                        ""room.c18_customs"": { ""kind"": ""room"", ""def"": { ""name"": ""Customs Desk"", ""zone"": ""public"" } }
                    }
                }");
                string cpoCastJson = @"{
                    ""manifest"": { ""id"": ""tacsim.cast.ceres_freeport"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""npc.nadia"": { ""kind"": ""npc"", ""def"": { ""name"": ""Nadia"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c10_slack_line"", ""tier"": ""minor"", ""profile"": {} } },
                        ""npc.new_officer"": { ""kind"": ""npc"", ""def"": { ""name"": ""Customs Officer"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c18_customs"", ""tier"": ""minor"", ""profile"": {} } }
                    }
                }";
                string cpoQuestJson = @"{
                    ""manifest"": { ""id"": ""tacsim.quests.ceres_errand"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""quest.meet_nadia"": {
                            ""kind"": ""quest"",
                            ""def"": {
                                ""npc"": ""npc.deleted_giver"",
                                ""npc_pack"": ""neighborhood.ceres_freeport"",
                                ""title"": ""Meet Nadia"",
                                ""checkpoints"": [{ ""id"": ""cp1"", ""title"": ""Find Nadia"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room_entry"": ""room.c10_slack_line"" }]
                            }
                        }
                    }
                }";
                string cpoRelayJson = @"{
                    ""manifest"": { ""id"": ""tacsim.relay.luna_ceres"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""network"": {
                            ""kind"": ""relay_network"",
                            ""def"": {
                                ""operator"": ""Freeport Relay"",
                                ""nodes"": {
                                    ""ceres"": {
                                        ""label"": ""Ceres Node"",
                                        ""place"": { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c15_maintenance"" },
                                        ""coverage"": [
                                            { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c04_concourse"" },
                                            { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c10_slack_line"" },
                                            { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c15_maintenance"" }
                                        ]
                                    }
                                },
                                ""links"": []
                            }
                        }
                    }
                }";
                string cpoGoodsBaseJson = @"{
                    ""version"": 1,
                    ""goods"": [
                        { ""id"": ""metal_ore"", ""label"": ""Metal Ore"", ""family"": ""ore"", ""class"": ""raw"", ""reference_major"": 70 },
                        { ""id"": ""metals"", ""label"": ""Refined Metals"", ""family"": ""metals"", ""class"": ""refined"", ""reference_major"": 200 }
                    ]
                }";
                var cpoGoodsEdited = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""goods"": [
                        { ""id"": ""belt_metal_ore"", ""label"": ""Metal Ore"", ""family"": ""ore"", ""class"": ""raw"", ""reference_major"": 70 },
                        { ""id"": ""metals"", ""label"": ""Refined Metals"", ""family"": ""metals"", ""class"": ""refined"", ""reference_major"": 200 }
                    ]
                }");
                string cpoIndJson = @"{
                    ""manifest"": { ""id"": ""tacsim.industry.recipes"", ""version"": 1, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""smelt_metal"": {
                            ""kind"": ""recipe"",
                            ""def"": {
                                ""label"": ""Smelt Metal"",
                                ""work_units"": 8,
                                ""inputs"": [{ ""commodity"": ""metal_ore"", ""units"": 2 }],
                                ""outputs"": [{ ""commodity"": ""metals"", ""units"": 1 }]
                            }
                        }
                    }
                }";

                // The quest's giver was renamed to npc.nadia: only a known rename is synced (B-160).
                var cpoStaged = new List<StagedContentFile>
                {
                    new StagedContentFile { Id = "neighborhood.ceres_freeport", RepoPath = "atlas/neighborhood.ceres_freeport.json", BaselinePrettyJson = cpoStationBaseJson, CurrentDoc = cpoStationEdited },
                    new StagedContentFile { Id = "tacsim.cast.ceres_freeport", RepoPath = "cast/ceres_freeport.json", BaselinePrettyJson = cpoCastJson.Replace("\"npc.nadia\"", "\"npc.deleted_giver\""), CurrentDoc = JsonNode.Parse(cpoCastJson) },
                    new StagedContentFile { Id = "tacsim.quests.ceres_errand", RepoPath = "quests/ceres_errand.json", BaselinePrettyJson = cpoQuestJson, CurrentDoc = JsonNode.Parse(cpoQuestJson) },
                    new StagedContentFile { Id = "tacsim.relay.luna_ceres", RepoPath = "relays/luna_ceres.json", BaselinePrettyJson = cpoRelayJson, CurrentDoc = JsonNode.Parse(cpoRelayJson) },
                    new StagedContentFile { Id = "tacsim.market.goods", RepoPath = "market/goods.json", BaselinePrettyJson = cpoGoodsBaseJson, CurrentDoc = cpoGoodsEdited },
                    new StagedContentFile { Id = "tacsim.industry.recipes", RepoPath = "industry/recipes-v2.json", BaselinePrettyJson = cpoIndJson, CurrentDoc = JsonNode.Parse(cpoIndJson) },
                };

                var cpoOvExp = cpoSec["overlay"];
                var cpoBExp = cpoSec["before"];
                var cpoB = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(cpoStaged, null);
                Assert.AreEqual(cpoOvExp.Int("overlaidStationCount", -1), cpoB.OverlaySummary.OverlaidStationCount);
                Assert.AreEqual(cpoOvExp.Int("overlaidRoomCount", -1), cpoB.OverlaySummary.OverlaidRoomCount);
                Assert.AreEqual(cpoOvExp.Int("overlaidNpcCount", -1), cpoB.OverlaySummary.OverlaidNpcCount);
                Assert.AreEqual(cpoOvExp.Int("overlaidGoodCount", -1), cpoB.OverlaySummary.OverlaidGoodCount);
                var cpoExpRemR = cpoOvExp["removedRoomRefs"].AsArray();
                Assert.AreEqual(cpoExpRemR.Count, cpoB.OverlaySummary.RemovedRoomRefs.Count);
                for (int cpoRi = 0; cpoRi < cpoExpRemR.Count; cpoRi++)
                    Assert.AreEqual(cpoExpRemR[cpoRi].AsString(""), cpoB.OverlaySummary.RemovedRoomRefs[cpoRi]);
                var cpoExpRemG = cpoOvExp["removedGoodIds"].AsArray();
                Assert.AreEqual(cpoExpRemG.Count, cpoB.OverlaySummary.RemovedGoodIds.Count);
                for (int cpoGi = 0; cpoGi < cpoExpRemG.Count; cpoGi++)
                    Assert.AreEqual(cpoExpRemG[cpoGi].AsString(""), cpoB.OverlaySummary.RemovedGoodIds[cpoGi]);

                Assert.AreEqual(cpoBExp.Int("totalLinksChecked", -1), cpoB.TotalLinksChecked);
                Assert.AreEqual(cpoBExp.Int("brokenLinksCount", -1), cpoB.BrokenLinksCount);
                // The fixture still counts the lost giver as somebody else's fault.
                Assert.AreEqual(cpoBExp.Int("causedByStagedEditCount", -1) + 1, cpoB.CausedByStagedEditCount);
                Assert.AreEqual(cpoBExp.Int("autoSyncableCount", -1), cpoB.AutoSyncableCount);
                Assert.AreEqual(cpoBExp.Int("consistencyScore", -1), cpoB.ConsistencyScore);
                Assert.AreEqual(cpoBExp.Str("grade", ""), cpoB.Grade);
                Assert.AreEqual(cpoBExp.Bool("clean", true), cpoB.Clean);
                CollectionAssert.AreEquivalent(
                    cpoBExp["findingCodes"].AsArray().ConvertAll(c => c.AsString("")),
                    cpoB.Findings.ConvertAll(x => $"{x.Code}:{x.SourceEntryId}"));

                var cpoAExp = cpoSec["after"];
                var cpoS = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(cpoStaged, null);
                Assert.AreEqual(cpoAExp.Bool("synced", false), cpoS.Synced);
                Assert.AreEqual(cpoAExp.Int("syncedFilesCount", -1), cpoS.SyncedFilesCount);
                Assert.AreEqual(cpoAExp.Int("linksRepaired", -1), cpoS.LinksRepaired);
                Assert.AreEqual(cpoAExp.Int("npcRoomsSynced", -1), cpoS.NpcRoomsSynced);
                Assert.AreEqual(cpoAExp.Int("questRefsSynced", -1), cpoS.QuestRefsSynced);
                Assert.AreEqual(cpoAExp.Int("relayRefsSynced", -1), cpoS.RelayRefsSynced);
                Assert.AreEqual(cpoAExp.Int("goodRefsSynced", -1), cpoS.GoodRefsSynced);
                var cpoExpUpd = cpoAExp["updatedDocIds"].AsArray();
                Assert.AreEqual(cpoExpUpd.Count, cpoS.UpdatedDocs.Count);
                var cpoUpdMap = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
                for (int cpoUi = 0; cpoUi < cpoExpUpd.Count; cpoUi++)
                {
                    Assert.AreEqual(cpoExpUpd[cpoUi].AsString(""), cpoS.UpdatedDocs[cpoUi].Id);
                    cpoUpdMap[cpoS.UpdatedDocs[cpoUi].Id] = cpoS.UpdatedDocs[cpoUi].NextDoc;
                }
                Assert.AreEqual(cpoAExp.Int("brokenLinksAfter", -1), cpoS.ReportAfter.BrokenLinksCount);
                Assert.AreEqual(cpoAExp.Int("consistencyScoreAfter", -1), cpoS.ReportAfter.ConsistencyScore);
                Assert.AreEqual(cpoAExp.Str("gradeAfter", ""), cpoS.ReportAfter.Grade);
                Assert.AreEqual(cpoAExp.Bool("cleanAfter", false), cpoS.ReportAfter.Clean);

                Assert.AreEqual(cpoAExp.Str("nadiaRoomAfter", ""), cpoUpdMap["tacsim.cast.ceres_freeport"]["entries"]["npc.nadia"]["def"].Str("room", ""));
                Assert.AreEqual(cpoAExp.Str("questGiverAfter", ""), cpoUpdMap["tacsim.quests.ceres_errand"]["entries"]["quest.meet_nadia"]["def"].Str("npc", ""));
                Assert.AreEqual(cpoAExp.Str("questCheckpointRoomAfter", ""), cpoUpdMap["tacsim.quests.ceres_errand"]["entries"]["quest.meet_nadia"]["def"]["checkpoints"].AsArray()[0].Str("room_entry", ""));
                var cpoRNode = cpoUpdMap["tacsim.relay.luna_ceres"]["entries"]["network"]["def"]["nodes"]["ceres"];
                Assert.AreEqual(cpoAExp.Str("relayPlaceAfter", ""), cpoRNode["place"].Str("entry", ""));
                var cpoExpCov = cpoAExp["relayCoverageAfter"].AsArray();
                var cpoActCov = cpoRNode["coverage"].AsArray();
                Assert.AreEqual(cpoExpCov.Count, cpoActCov.Count);
                for (int cpoCi = 0; cpoCi < cpoExpCov.Count; cpoCi++)
                    Assert.AreEqual(cpoExpCov[cpoCi].AsString(""), cpoActCov[cpoCi].Str("entry", ""));
                Assert.AreEqual(cpoAExp.Str("recipeInputCommodityAfter", ""), cpoUpdMap["tacsim.industry.recipes"]["entries"]["smelt_metal"]["def"]["inputs"].AsArray()[0].Str("commodity", ""));

                var cpoNext = new List<StagedContentFile>(cpoStaged.Count);
                for (int cpoNi = 0; cpoNi < cpoStaged.Count; cpoNi++)
                {
                    var f = cpoStaged[cpoNi];
                    cpoNext.Add(new StagedContentFile
                    {
                        Id = f.Id, RepoPath = f.RepoPath, BaselinePrettyJson = f.BaselinePrettyJson,
                        CurrentDoc = cpoUpdMap.TryGetValue(f.Id, out var nd) ? nd : f.CurrentDoc,
                    });
                }
                var cpoS2 = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(cpoNext, null);
                Assert.AreEqual(cpoAExp.Bool("secondRunSynced", true), cpoS2.Synced);
                Assert.AreEqual(cpoAExp.Int("secondRunLinksRepaired", -1), cpoS2.LinksRepaired);
            }

            // Batch Rebalance Dry-Run Safety Guard & 1-Click Auto-Heal Regressions (engine #106)
            {
                var bsgSec = fx["batchRebalanceSafetyGuardAndAutoHeal"];
                var bsgGoodsDoc = JsonNode.Parse(@"{
                    ""version"": 10,
                    ""measures"": [
                        { ""id"": ""si.mass_kg"", ""unit"": ""kg"", ""word"": ""mass"" },
                        { ""id"": ""si.volume_l"", ""unit"": ""L"", ""word"": ""packed volume"" }
                    ],
                    ""goods"": [
                        { ""id"": ""metal_ore"", ""label"": ""Metal Ore"", ""family"": ""metals"", ""class"": ""ore"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.ore"", ""consumable"": null, ""reference_major"": 70, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 } },
                        { ""id"": ""metals"", ""label"": ""Refined Metals"", ""family"": ""metals"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.bulk"", ""consumable"": null, ""reference_major"": 200, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 } },
                        { ""id"": ""industrial_parts"", ""label"": ""Industrial Parts"", ""family"": ""industrial_parts"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.bulk"", ""consumable"": null, ""reference_major"": 400, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 2300 } },
                        { ""id"": ""propellant"", ""label"": ""reaction mass"", ""family"": ""propellant"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.propellant"", ""consumable"": ""propellant"", ""reference_major"": 40, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 1000 } },
                        { ""id"": ""provisions"", ""label"": ""voyage provisions"", ""family"": null, ""class"": ""ship_supply"", ""ledger_unit"": ""crew_day"", ""quote_unit"": ""crew_day"", ""stowage"": ""stow.provisions"", ""consumable"": ""provisions"", ""reference_major"": 10, ""measures"": { ""si.mass_kg"": 4, ""si.volume_l"": 10 } }
                    ]
                }");
                var bsgCorridorDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.lane.golden_batch"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""ceres"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Ceres"", ""location"": ""ceres"", ""area"": ""neighborhood.ceres_freeport"", ""rooms"": {},
                                ""orgs"": [{ ""id"": ""org.ceres_port"", ""name"": ""Ceres Port Authority"", ""faction"": ""ceres"", ""capital_major"": 100000 }],
                                ""vendors"": [{ ""org"": ""org.ceres_port"", ""storefront"": """", ""signatory"": """", ""agent"": """", ""stock"": [{ ""good"": ""propellant"", ""qty"": 500, ""grade"": 0, ""issue"": 0 }, { ""good"": ""provisions"", ""qty"": 500, ""grade"": 0, ""issue"": 0 }], ""asks"": [{ ""good"": ""propellant"", ""price_major"": 45, ""boards"": [] }, { ""good"": ""provisions"", ""price_major"": 12, ""boards"": [] }], ""bids"": [] }]
                            }
                        },
                        ""stickney"": {
                            ""kind"": ""port"",
                            ""def"": {
                                ""venue"": ""Stickney"", ""location"": ""stickney"", ""area"": ""neighborhood.stickney_yards"", ""rooms"": {},
                                ""orgs"": [{ ""id"": ""org.stickney_port"", ""name"": ""Stickney Port Authority"", ""faction"": ""stickney"", ""capital_major"": 100000 }],
                                ""vendors"": [{ ""org"": ""org.stickney_port"", ""storefront"": """", ""signatory"": """", ""agent"": """", ""stock"": [{ ""good"": ""propellant"", ""qty"": 500, ""grade"": 0, ""issue"": 0 }, { ""good"": ""provisions"", ""qty"": 500, ""grade"": 0, ""issue"": 0 }], ""asks"": [{ ""good"": ""propellant"", ""price_major"": 45, ""boards"": [] }, { ""good"": ""provisions"", ""price_major"": 12, ""boards"": [] }], ""bids"": [] }]
                            }
                        },
                        ""route.ceres_stickney"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres"", ""to"": ""stickney"", ""duration_s"": 864000, ""propellant"": 40 } },
                        ""route.stickney_ceres"": { ""kind"": ""route"", ""def"": { ""from"": ""stickney"", ""to"": ""ceres"", ""duration_s"": 864000, ""propellant"": 40 } }
                    }
                }");
                var bsgStaged = new List<StagedContentFile>
                {
                    new StagedContentFile { Id = "tacsim.market.goods", RepoPath = "market/goods.json", CurrentDoc = bsgGoodsDoc, IsChecked = true, Digest = "a" },
                    new StagedContentFile { Id = "tacsim.lane.golden_batch", RepoPath = "lane/golden_batch.json", CurrentDoc = bsgCorridorDoc, IsChecked = true, Digest = "b" },
                };

                var bsgBExp = bsgSec["blockedScenario"];
                var bsgPB = TacSimBatchRebalanceModel.PreviewBatchMacro(bsgStaged, new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleGoodsPrices, DeltaPct = 300, FilterText = "metal_ore" });
                var bsgGB = TacSimBatchRebalanceModel.EvaluateBatchSafetyGuard(bsgStaged, bsgPB.AffectedFiles, null);
                var bsgHB = TacSimBatchRebalanceModel.ApplyBatchWithRegressionHeal(bsgStaged, bsgPB.AffectedFiles, null);
                Assert.AreEqual(bsgBExp.Str("safetyVerdict", ""), bsgGB.SafetyVerdict);
                Assert.AreEqual(bsgBExp.Int("scoreBefore", -1), bsgGB.ScoreBefore);
                Assert.AreEqual(bsgBExp.Int("scoreAfter", -1), bsgGB.ScoreAfter);
                Assert.AreEqual(bsgBExp.Int("scoreDelta", -999), bsgGB.ScoreDelta);
                Assert.AreEqual(bsgBExp.Str("gradeBefore", ""), bsgGB.GradeBefore);
                Assert.AreEqual(bsgBExp.Str("gradeAfter", ""), bsgGB.GradeAfter);
                Assert.AreEqual(bsgBExp.Int("newErrorsCount", -1), bsgGB.NewErrorsCount);
                Assert.AreEqual(bsgBExp["blockedFileIds"].AsArray().Count, bsgGB.BlockedFileIds.Count);
                Assert.AreEqual(bsgBExp["blockedFileIds"].AsArray()[0].AsString(""), bsgGB.BlockedFileIds[0]);
                Assert.AreEqual(bsgBExp.Bool("autoHealAvailable", false), bsgGB.AutoHealAvailable);
                Assert.AreEqual(bsgBExp.Int("healActionsCount", -1), bsgHB.HealActionsCount);
                Assert.AreEqual(bsgBExp.Int("resolvedRegressionsCount", -1), bsgHB.ResolvedRegressionsCount);
                Assert.AreEqual(bsgBExp.Str("afterHealVerdict", ""), bsgHB.SafetyAfterHeal.SafetyVerdict);
                Assert.AreEqual(bsgBExp.Int("afterHealScore", -1), bsgHB.SafetyAfterHeal.ScoreAfter);
                Assert.AreEqual(bsgBExp.Str("afterHealGrade", ""), bsgHB.SafetyAfterHeal.GradeAfter);

                var bsgCExp = bsgSec["cautionScenario"];
                var bsgPC = TacSimBatchRebalanceModel.PreviewBatchMacro(bsgStaged, new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePortOrgCapital, DeltaPct = -90, FilterText = "" });
                var bsgGC = TacSimBatchRebalanceModel.EvaluateBatchSafetyGuard(bsgStaged, bsgPC.AffectedFiles, null);
                var bsgHC = TacSimBatchRebalanceModel.ApplyBatchWithRegressionHeal(bsgStaged, bsgPC.AffectedFiles, null);
                Assert.AreEqual(bsgCExp.Str("safetyVerdict", ""), bsgGC.SafetyVerdict);
                Assert.AreEqual(bsgCExp.Int("scoreBefore", -1), bsgGC.ScoreBefore);
                Assert.AreEqual(bsgCExp.Int("scoreAfter", -1), bsgGC.ScoreAfter);
                Assert.AreEqual(bsgCExp.Int("scoreDelta", -999), bsgGC.ScoreDelta);
                Assert.AreEqual(bsgCExp.Str("gradeBefore", ""), bsgGC.GradeBefore);
                Assert.AreEqual(bsgCExp.Str("gradeAfter", ""), bsgGC.GradeAfter);
                Assert.AreEqual(bsgCExp.Int("newWarningsCount", -1), bsgGC.NewWarningsCount);
                Assert.AreEqual(bsgCExp.Bool("autoHealAvailable", false), bsgGC.AutoHealAvailable);
                Assert.AreEqual(bsgCExp.Int("healActionsCount", -1), bsgHC.HealActionsCount);
                Assert.AreEqual(bsgCExp.Int("resolvedRegressionsCount", -1), bsgHC.ResolvedRegressionsCount);
                Assert.AreEqual(bsgCExp.Str("afterHealVerdict", ""), bsgHC.SafetyAfterHeal.SafetyVerdict);
                Assert.AreEqual(bsgCExp.Int("afterHealScore", -1), bsgHC.SafetyAfterHeal.ScoreAfter);
                Assert.AreEqual(bsgCExp.Str("afterHealGrade", ""), bsgHC.SafetyAfterHeal.GradeAfter);

                var bsgSExp = bsgSec["safeScenario"];
                var bsgPS = TacSimBatchRebalanceModel.PreviewBatchMacro(bsgStaged, new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleGoodsPrices, DeltaPct = 10, FilterText = "industrial_parts" });
                var bsgGS = TacSimBatchRebalanceModel.EvaluateBatchSafetyGuard(bsgStaged, bsgPS.AffectedFiles, null);
                Assert.AreEqual(bsgSExp.Str("safetyVerdict", ""), bsgGS.SafetyVerdict);
                Assert.AreEqual(bsgSExp.Int("scoreBefore", -1), bsgGS.ScoreBefore);
                Assert.AreEqual(bsgSExp.Int("scoreAfter", -1), bsgGS.ScoreAfter);
                Assert.AreEqual(bsgSExp.Int("scoreDelta", -999), bsgGS.ScoreDelta);
                Assert.AreEqual(bsgSExp.Int("regressedCount", -1), bsgGS.RegressedFileIds.Count);
            }

            // Region Biome & Locality Readiness Gate + 31-Domain Rollup + Wizard Preview (engine #107)
            {
                var rbgSec = fx["regionBiomeReadinessAnd31DomainRollup"];
                var rbgBrokenExp = rbgSec["expectedBrokenBefore"];
                var rbgBrokenBefore = TacSimRegionBiomeAuditModel.AnalyzeReadiness(rbgSec["brokenRegionDoc"]);
                Assert.AreEqual(rbgBrokenExp.Int("regionCount", -1), rbgBrokenBefore.RegionCount);
                Assert.AreEqual(rbgBrokenExp.Int("localityCount", -1), rbgBrokenBefore.LocalityCount);
                Assert.AreEqual(rbgBrokenExp.Double("totalAreaKm2", -1), rbgBrokenBefore.TotalAreaKm2, 0.001);
                Assert.AreEqual(rbgBrokenExp.Int("bannedTermCount", -1), rbgBrokenBefore.BannedTermCount);
                Assert.AreEqual(rbgBrokenExp.Bool("has2350ThemeGuardrails", true), rbgBrokenBefore.Has2350ThemeGuardrails);
                Assert.AreEqual(rbgBrokenExp.Int("errorCount", -1), rbgBrokenBefore.ErrorCount);
                Assert.AreEqual(rbgBrokenExp.Int("warningCount", -1), rbgBrokenBefore.WarningCount);
                Assert.AreEqual(rbgBrokenExp.Int("autoFixableCount", -1), rbgBrokenBefore.AutoFixableCount);
                Assert.AreEqual(rbgBrokenExp.Int("readinessScore", -1), rbgBrokenBefore.ReadinessScore);
                Assert.AreEqual(rbgBrokenExp.Str("grade", ""), rbgBrokenBefore.Grade);
                Assert.AreEqual(rbgBrokenExp.Bool("readyForRelease", true), rbgBrokenBefore.ReadyForRelease);
                Assert.AreEqual(rbgBrokenExp.Str("nextPriorityAction", ""), rbgBrokenBefore.NextPriorityAction);
                var rbgBrokenExpFindings = rbgBrokenExp["findings"].AsArray();
                Assert.AreEqual(rbgBrokenExpFindings.Count, rbgBrokenBefore.Findings.Count);
                for (int rbgFi = 0; rbgFi < rbgBrokenExpFindings.Count; rbgFi++)
                {
                    Assert.AreEqual(rbgBrokenExpFindings[rbgFi].Str("code", ""), rbgBrokenBefore.Findings[rbgFi].Code);
                    Assert.AreEqual(rbgBrokenExpFindings[rbgFi].Str("severity", ""), rbgBrokenBefore.Findings[rbgFi].Severity);
                    Assert.AreEqual(rbgBrokenExpFindings[rbgFi].Str("entryId", ""), rbgBrokenBefore.Findings[rbgFi].EntryId);
                    Assert.AreEqual(rbgBrokenExpFindings[rbgFi].Str("message", ""), rbgBrokenBefore.Findings[rbgFi].Message);
                }

                var rbgBrokenHealExp = rbgSec["expectedBrokenHeal"];
                var rbgBrokenHeal = TacSimRegionBiomeAuditModel.HealPack(rbgSec["brokenRegionDoc"]);
                var rbgBrokenHeal2 = TacSimRegionBiomeAuditModel.HealPack(rbgBrokenHeal.Doc);
                Assert.AreEqual(rbgBrokenHealExp.Bool("changed", false), rbgBrokenHeal.Changed);
                Assert.AreEqual(rbgBrokenHealExp.Int("synthesizedRegions", -1), rbgBrokenHeal.SynthesizedRegions);
                Assert.AreEqual(rbgBrokenHealExp.Int("repairedRegions", -1), rbgBrokenHeal.RepairedRegions);
                Assert.AreEqual(rbgBrokenHealExp.Int("repairedThemes", -1), rbgBrokenHeal.RepairedThemes);
                Assert.AreEqual(rbgBrokenHealExp.Int("repairedLocalities", -1), rbgBrokenHeal.RepairedLocalities);
                Assert.AreEqual(rbgBrokenHealExp.Int("totalActions", -1), rbgBrokenHeal.TotalActions);
                Assert.AreEqual(rbgBrokenHealExp["afterReadiness"].Int("readinessScore", -1), rbgBrokenHeal.AfterReadiness.ReadinessScore);
                Assert.AreEqual(rbgBrokenHealExp["afterReadiness"].Str("grade", ""), rbgBrokenHeal.AfterReadiness.Grade);
                Assert.AreEqual(rbgBrokenHealExp["afterReadiness"].Int("bannedTermCount", -1), rbgBrokenHeal.AfterReadiness.BannedTermCount);
                Assert.AreEqual(rbgBrokenHealExp.Str("summary", ""), rbgBrokenHeal.Summary);
                Assert.AreEqual(rbgBrokenHealExp.Bool("idempotentSecondChanged", true), rbgBrokenHeal2.Changed);

                var rbgEmptyHealExp = rbgSec["expectedEmptyHeal"];
                var rbgEmptyHeal = TacSimRegionBiomeAuditModel.HealPack(rbgSec["emptyRegionDoc"]);
                var rbgEmptyHeal2 = TacSimRegionBiomeAuditModel.HealPack(rbgEmptyHeal.Doc);
                Assert.AreEqual(rbgEmptyHealExp.Bool("changed", false), rbgEmptyHeal.Changed);
                Assert.AreEqual(rbgEmptyHealExp.Int("synthesizedRegions", -1), rbgEmptyHeal.SynthesizedRegions);
                Assert.AreEqual(rbgEmptyHealExp.Int("totalActions", -1), rbgEmptyHeal.TotalActions);
                Assert.AreEqual(rbgEmptyHealExp["afterReadiness"].Int("readinessScore", -1), rbgEmptyHeal.AfterReadiness.ReadinessScore);
                Assert.AreEqual(rbgEmptyHealExp["afterReadiness"].Str("grade", ""), rbgEmptyHeal.AfterReadiness.Grade);
                Assert.AreEqual(rbgEmptyHealExp.Str("summary", ""), rbgEmptyHeal.Summary);
                Assert.AreEqual(rbgEmptyHealExp.Bool("idempotentSecondChanged", true), rbgEmptyHeal2.Changed);

                var rbgWizExp = rbgSec["expectedWizardPreview"];
                var rbgWizDraft = TacSimContentWizardModel.BuildNewStationDraft("vesta_outpost", "Vesta Outpost", "orbital_hub", 2, true, true);
                rbgWizDraft.Primary.Doc = TacSimStationTestGround.MendLift(rbgWizDraft.Primary.Doc);
                var rbgWizPrev = TacSimContentWizardModel.PreviewDraftQuality(rbgWizDraft, null);
                Assert.AreEqual(rbgWizExp.Int("fileCount", -1), rbgWizPrev.FileCount);
                Assert.AreEqual(rbgWizExp.Int("auditedCount", -1), rbgWizPrev.AuditedCount);
                Assert.AreEqual(rbgWizExp.Str("overallGrade", ""), rbgWizPrev.Rollup.OverallGrade);
                Assert.AreEqual(rbgWizExp.Int("overallScore", -1), rbgWizPrev.Rollup.OverallScore);
                Assert.AreEqual(rbgWizExp.Int("totalErrors", -1), rbgWizPrev.Rollup.TotalErrors);
                Assert.AreEqual(rbgWizExp.Int("totalWarnings", -1), rbgWizPrev.Rollup.TotalWarnings);
                var rbgWizDomArr = rbgWizExp["domains"].AsArray();
                Assert.AreEqual(rbgWizDomArr.Count, rbgWizPrev.Rollup.Rows.Count);
                for (int rbgDi = 0; rbgDi < rbgWizDomArr.Count; rbgDi++)
                    Assert.AreEqual(rbgWizDomArr[rbgDi].AsString(""), rbgWizPrev.Rollup.Rows[rbgDi].Domain);
                Assert.AreEqual(rbgWizExp.Str("crossPackGrade", ""), rbgWizPrev.CrossPack.Grade);
                Assert.AreEqual(rbgWizExp.Int("crossPackScore", -1), rbgWizPrev.CrossPack.ConsistencyScore);
                Assert.AreEqual(rbgWizExp.Bool("clientAuditsClean", false), rbgWizPrev.ClientAuditsClean);
                Assert.AreEqual(rbgWizExp.Str("summary", ""), rbgWizPrev.Summary);

                var rbgMbExp = rbgSec["expectedMultiBatch"];
                var rbgBatch = new List<StagedContentFile>
                {
                    new StagedContentFile { Id = "region.broken_frontier", RepoPath = "atlas/region.broken_frontier.json", CurrentDoc = rbgSec["brokenRegionDoc"] },
                    new StagedContentFile { Id = "tacsim.lane.test_lane", RepoPath = "lane/test_lane.json", CurrentDoc = rbgSec["corridorWithRegionDoc"] },
                };
                var rbgRollBefore = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(rbgBatch, null);
                var rbgRollHeal = TacSimWorkspaceQualityRollupModel.HealStagedPacks(rbgBatch, null);
                var rbgMbDomArr = rbgMbExp["domains"].AsArray();
                Assert.AreEqual(rbgMbDomArr.Count, rbgRollBefore.Rows.Count);
                for (int rbgMi = 0; rbgMi < rbgMbDomArr.Count; rbgMi++)
                {
                    Assert.AreEqual(rbgMbDomArr[rbgMi].Str("id", ""), rbgRollBefore.Rows[rbgMi].Id);
                    Assert.AreEqual(rbgMbDomArr[rbgMi].Str("domain", ""), rbgRollBefore.Rows[rbgMi].Domain);
                    Assert.AreEqual(rbgMbDomArr[rbgMi].Str("grade", ""), rbgRollBefore.Rows[rbgMi].Grade);
                    Assert.AreEqual(rbgMbDomArr[rbgMi].Int("score", -1), rbgRollBefore.Rows[rbgMi].ReadinessScore);
                }
                Assert.AreEqual(rbgMbExp.Str("overallGradeBefore", ""), rbgRollBefore.OverallGrade);
                Assert.AreEqual(rbgMbExp.Int("overallScoreBefore", -1), rbgRollBefore.OverallScore);
                Assert.AreEqual(rbgMbExp.Int("healedFilesCount", -1), rbgRollHeal.HealedFilesCount);
                Assert.AreEqual(rbgMbExp.Int("totalActions", -1), rbgRollHeal.TotalActions);
                Assert.AreEqual(rbgMbExp.Str("overallGradeAfter", ""), rbgRollHeal.ReportAfter.OverallGrade);
                Assert.AreEqual(rbgMbExp.Int("overallScoreAfter", -1), rbgRollHeal.ReportAfter.OverallScore);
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
                Assert.AreEqual(lccBExp.Str("liveGrade", ""), lccBefore.LiveGrade);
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

                var lccFExp = lccSec["expectedFix1"];
                var lccFix1 = TacSimStudioHealthDashboardModel.ExecuteLiveOneClickFix(null, lccStaged);
                Assert.AreEqual(lccFExp.Bool("applied", false), lccFix1.Applied);
                Assert.AreEqual(lccFExp.Int("healedDomainFilesCount", -1), lccFix1.HealedDomainFilesCount);
                Assert.AreEqual(lccFExp.Int("healedDomainActions", -1), lccFix1.HealedDomainActions);
                Assert.AreEqual(lccFExp.Int("syncedCrossPackFilesCount", -1), lccFix1.SyncedCrossPackFilesCount);
                Assert.AreEqual(lccFExp.Int("syncedCrossPackLinks", -1), lccFix1.SyncedCrossPackLinks);
                var lccUpdIds = lccFExp["updatedIds"].AsArray();
                Assert.AreEqual(lccUpdIds.Count, lccFix1.UpdatedDocs.Count);
                for (int lccUi = 0; lccUi < lccUpdIds.Count; lccUi++)
                    Assert.AreEqual(lccUpdIds[lccUi].AsString(""), lccFix1.UpdatedDocs[lccUi].Id);
                Assert.AreEqual(lccFExp.Int("beforeScore", -1), lccFix1.BeforeScore);
                Assert.AreEqual(lccFExp.Int("afterScore", -1), lccFix1.AfterScore);
                Assert.AreEqual(lccFExp.Str("beforeGrade", ""), lccFix1.BeforeGrade);
                Assert.AreEqual(lccFExp.Str("afterGrade", ""), lccFix1.AfterGrade);
                Assert.AreEqual(lccFExp.Str("beforeVerdict", ""), lccFix1.BeforeVerdict);
                Assert.AreEqual(lccFExp.Str("afterVerdict", ""), lccFix1.AfterVerdict);
                Assert.AreEqual(lccFExp.Int("afterRegressedPackCount", -1), lccFix1.AfterReport.RegressedPackCount);
                Assert.AreEqual(lccFExp.Int("afterCrossPackBrokenCount", -1), lccFix1.AfterReport.CrossPackBrokenCount);
                Assert.AreEqual(lccFExp.Str("summary", ""), lccFix1.Summary);

                var lccUpdMap = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
                for (int lccUi = 0; lccUi < lccFix1.UpdatedDocs.Count; lccUi++)
                    lccUpdMap[lccFix1.UpdatedDocs[lccUi].Id] = lccFix1.UpdatedDocs[lccUi].NextDoc;
                var lccAfterStaged = new List<StagedContentFile>();
                for (int lccSi = 0; lccSi < lccStaged.Count; lccSi++)
                {
                    var f = lccStaged[lccSi];
                    lccAfterStaged.Add(new StagedContentFile
                    {
                        Id = f.Id,
                        RepoPath = f.RepoPath,
                        BaselinePrettyJson = f.BaselinePrettyJson,
                        CurrentDoc = lccUpdMap.TryGetValue(f.Id, out var nd) ? nd : f.CurrentDoc,
                        IsChecked = f.IsChecked,
                        Digest = f.Digest,
                    });
                }
                var lccFix2 = TacSimStudioHealthDashboardModel.ExecuteLiveOneClickFix(null, lccAfterStaged);
                Assert.AreEqual(lccSec.Bool("expectedFix2Applied", true), lccFix2.Applied);
            }

            // Pack Cloner Post-Clone Verification, Slug-Leak Scrubber & Auto-Heal (engine #109)
            {
                var pcvSec = fx["packClonerVerificationAndAutoHeal"];
                var pcvStExp = pcvSec["expectedStation"];
                var pcvSt = TacSimPackClonerModel.CloneAndHealDocumentWithNewSlug(
                    pcvSec["srcStationDoc"],
                    "neighborhood.ceres_dock",
                    "atlas/neighborhood.ceres_dock.json",
                    "pallas_dock",
                    "Pallas Dock",
                    null,
                    null);
                Assert.AreEqual(pcvStExp["before"].Str("grade", ""), pcvSt.BeforeVerification.Grade);
                Assert.AreEqual(pcvStExp["before"].Int("integrityScore", -1), pcvSt.BeforeVerification.IntegrityScore);
                Assert.AreEqual(pcvStExp["before"]["collidingEntryIds"].AsArray().Count, pcvSt.BeforeVerification.CollidingEntryIds.Count);
                Assert.AreEqual(pcvStExp["before"]["leakedSlugPaths"].AsArray().Count, pcvSt.BeforeVerification.LeakedSlugPaths.Count);
                Assert.AreEqual(pcvStExp["after"].Str("grade", ""), pcvSt.AfterVerification.Grade);
                Assert.AreEqual(pcvStExp["after"].Int("integrityScore", -1), pcvSt.AfterVerification.IntegrityScore);
                Assert.AreEqual(pcvStExp["after"]["collidingEntryIds"].AsArray().Count, pcvSt.AfterVerification.CollidingEntryIds.Count);
                Assert.AreEqual(pcvStExp["after"]["leakedSlugPaths"].AsArray().Count, pcvSt.AfterVerification.LeakedSlugPaths.Count);
                Assert.AreEqual(pcvStExp["after"].Bool("readyToStage", false), pcvSt.AfterVerification.ReadyToStage);
                Assert.AreEqual(pcvStExp.Int("scrubbedSlugLeaks", -1), pcvSt.ScrubbedSlugLeaks);
                Assert.AreEqual(pcvStExp.Int("remappedCollisions", -1), pcvSt.RemappedCollisions);
                Assert.AreEqual(pcvStExp.Int("domainHealActions", -1), pcvSt.DomainHealActions);
                Assert.AreEqual(pcvStExp.Int("totalFixes", -1), pcvSt.TotalFixes);
                Assert.AreEqual(pcvStExp.Str("summary", ""), pcvSt.Summary);

                var pcvRegExp = pcvSec["expectedRegion"];
                var pcvReg = TacSimPackClonerModel.CloneAndHealDocumentWithNewSlug(
                    pcvSec["brokenRegionDoc"],
                    "region.old_crater",
                    "atlas/region.old_crater.json",
                    "juno_crater",
                    "",
                    null,
                    null);
                Assert.AreEqual(pcvRegExp["before"].Str("grade", ""), pcvReg.BeforeVerification.Grade);
                Assert.AreEqual(pcvRegExp["before"].Int("integrityScore", -1), pcvReg.BeforeVerification.IntegrityScore);
                Assert.AreEqual(pcvRegExp["after"].Str("grade", ""), pcvReg.AfterVerification.Grade);
                Assert.AreEqual(pcvRegExp["after"].Int("integrityScore", -1), pcvReg.AfterVerification.IntegrityScore);
                Assert.AreEqual(pcvRegExp["after"].Bool("readyToStage", false), pcvReg.AfterVerification.ReadyToStage);
                Assert.AreEqual(pcvRegExp.Int("scrubbedSlugLeaks", -1), pcvReg.ScrubbedSlugLeaks);
                Assert.AreEqual(pcvRegExp.Int("remappedCollisions", -1), pcvReg.RemappedCollisions);
                Assert.AreEqual(pcvRegExp.Int("domainHealActions", -1), pcvReg.DomainHealActions);
                Assert.AreEqual(pcvRegExp.Int("totalFixes", -1), pcvReg.TotalFixes);
                Assert.AreEqual(pcvRegExp.Str("summary", ""), pcvReg.Summary);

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
                Assert.AreEqual(pcvColExp.Str("grade", ""), pcvColVer.Grade);
                Assert.AreEqual(pcvColExp.Int("integrityScore", -1), pcvColVer.IntegrityScore);
                Assert.AreEqual(pcvColExp.Str("summary", ""), pcvColVer.Summary);
            }

            // Global Cross-Pack Find-and-Replace Refactoring Workbench + Safety Guard (engine #110)
            {
                var cfrSec = fx["crossPackFindReplaceRefactor"];
                var cfrStaged = new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = cfrSec.Str("stationId", ""),
                        RepoPath = cfrSec.Str("stationRepoPath", ""),
                        BaselinePrettyJson = cfrSec["stationDoc"].ToJson(),
                        CurrentDoc = cfrSec["stationDoc"],
                        IsChecked = true,
                        Digest = "s",
                    },
                    new StagedContentFile
                    {
                        Id = cfrSec.Str("castId", ""),
                        RepoPath = cfrSec.Str("castRepoPath", ""),
                        BaselinePrettyJson = cfrSec["castDoc"].ToJson(),
                        CurrentDoc = cfrSec["castDoc"],
                        IsChecked = true,
                        Digest = "c",
                    },
                };

                var cfrSafeExp = cfrSec["expectedSafe"];
                var cfrSafe = TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(
                    cfrStaged,
                    new StudioWorkspaceRefactorSpec
                    {
                        FindText = cfrSec.Str("targetRoomKey", ""),
                        ReplaceText = cfrSec.Str("renamedRoomKey", ""),
                        IncludeKeys = true,
                        ExactStringOnly = false,
                        MatchCase = true,
                        FileFilter = "",
                    },
                    null);
                Assert.AreEqual(cfrSafeExp.Str("safetyVerdict", ""), cfrSafe.SafetyVerdict);
                Assert.AreEqual(cfrSafeExp.Int("affectedFilesCount", -1), cfrSafe.AffectedFilesCount);
                Assert.AreEqual(cfrSafeExp.Int("totalReplacements", -1), cfrSafe.TotalReplacements);
                Assert.AreEqual(cfrSafeExp.Int("totalKeyRenames", -1), cfrSafe.TotalKeyRenames);
                Assert.AreEqual(cfrSafeExp.Int("totalValueReplacements", -1), cfrSafe.TotalValueReplacements);
                Assert.AreEqual(cfrSafeExp.Int("crossPackScoreBefore", -1), cfrSafe.CrossPackScoreBefore);
                Assert.AreEqual(cfrSafeExp.Int("crossPackScoreAfter", -1), cfrSafe.CrossPackScoreAfter);
                Assert.AreEqual(cfrSafeExp.Str("summary", ""), cfrSafe.Summary);

                var cfrBrkExp = cfrSec["expectedBrokenRef"];
                var cfrBrk = TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(
                    cfrStaged,
                    new StudioWorkspaceRefactorSpec
                    {
                        FindText = cfrSec.Str("targetRoomKey", ""),
                        ReplaceText = cfrSec.Str("renamedRoomKey", ""),
                        IncludeKeys = true,
                        ExactStringOnly = false,
                        MatchCase = true,
                        FileFilter = "neighborhood",
                    },
                    null);
                Assert.AreEqual(cfrBrkExp.Str("safetyVerdict", ""), cfrBrk.SafetyVerdict);
                Assert.AreEqual(cfrBrkExp.Int("crossPackBrokenDelta", -1), cfrBrk.CrossPackBrokenDelta);
                Assert.AreEqual(cfrBrkExp.Int("crossPackScoreAfter", -1), cfrBrk.CrossPackScoreAfter);
                Assert.AreEqual(cfrBrkExp.Str("summary", ""), cfrBrk.Summary);

                var cfrCat = ContentStudioCatalog.Empty();
                cfrCat.Npcs.Add(new StudioNpcCatalogEntry
                {
                    PackId = cfrSec.Str("castId", ""),
                    EntryId = cfrSec.Str("npcKey", ""),
                    Name = "Vesta Dockmaster",
                    Role = "clerk",
                    RoomPack = cfrSec.Str("stationId", ""),
                    Room = cfrSec.Str("targetRoomKey", ""),
                    CodeBound = true,
                });
                var cfrCodeExp = cfrSec["expectedCodeBound"];
                var cfrCode = TacSimGlobalSearchModel.PreviewWorkspaceFindReplace(
                    cfrStaged,
                    new StudioWorkspaceRefactorSpec
                    {
                        FindText = cfrSec.Str("npcKey", ""),
                        ReplaceText = cfrSec.Str("npcKey", "") + "_v2",
                        IncludeKeys = true,
                        ExactStringOnly = true,
                        MatchCase = true,
                        FileFilter = "",
                    },
                    cfrCat);
                Assert.AreEqual(cfrCodeExp.Str("safetyVerdict", ""), cfrCode.SafetyVerdict);
                Assert.AreEqual(cfrCodeExp.Bool("codeBoundBlocked", false), cfrCode.CodeBoundBlocked);
                Assert.AreEqual(cfrCodeExp["codeBoundMatches"].AsArray().Count, cfrCode.CodeBoundMatches.Count);
                Assert.AreEqual(cfrCodeExp["codeBoundMatches"].AsArray()[0].AsString(""), cfrCode.CodeBoundMatches[0]);
                Assert.AreEqual(cfrCodeExp.Str("summary", ""), cfrCode.Summary);
            }

            // Unified Content Studio Release Dossier & Offline Patch Bundle Exporter (engine #111)
            {
                var urdSec = fx["unifiedReleaseDossierExporter"];
                Assert.AreEqual(
                    urdSec.Str("expectedFnvTestHex", ""),
                    TacSimReleaseDossierModel.ComputeFnv1a32Hex(urdSec.Str("fnvTestInput", "")));

                var urdReadyStaged = new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = "region.vesta_ridge",
                        RepoPath = "atlas/region.vesta_ridge.json",
                        BaselinePrettyJson = urdSec["cleanRegionBase"].ToPrettyJson(),
                        CurrentDoc = urdSec["cleanRegionNext"],
                        IsChecked = true,
                        Digest = new string('a', 64),
                        LatchedVersion = 2,
                        PreserveHistorical = true,
                    },
                };
                var urdRExp = urdSec["expectedReady"];
                var urdReady = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(
                    urdReadyStaged,
                    null,
                    null,
                    null,
                    null,
                    "feat(atlas): update Vesta High Ridge biome",
                    "vesta-high-ridge");
                Assert.AreEqual(urdRExp.Str("schema", ""), urdReady.Schema);
                Assert.AreEqual(urdRExp.Str("suggestedTitle", ""), urdReady.SuggestedTitle);
                Assert.AreEqual(urdRExp.Str("suggestedBranchSlug", ""), urdReady.SuggestedBranchSlug);
                Assert.AreEqual(urdRExp.Str("overallVerdict", ""), urdReady.OverallVerdict);
                Assert.AreEqual(urdRExp.Int("releaseScore", -1), urdReady.ReleaseScore);
                Assert.AreEqual(urdRExp.Str("releaseGrade", ""), urdReady.ReleaseGrade);
                Assert.AreEqual(urdRExp.Int("stagedFilesCount", -1), urdReady.StagedFilesCount);
                Assert.AreEqual(urdRExp.Int("payloadFilesCount", -1), urdReady.PayloadFilesCount);
                Assert.AreEqual(urdRExp.Int("historicalSnapshotsCount", -1), urdReady.HistoricalSnapshotsCount);
                Assert.AreEqual(urdRExp.Int("totalBytes", -1), urdReady.TotalBytes);
                Assert.AreEqual(urdRExp["blockerReasons"].AsArray().Count, urdReady.BlockerReasons.Count);
                var urdFilesExp = urdRExp["files"].AsArray();
                Assert.AreEqual(urdFilesExp.Count, urdReady.Files.Count);
                for (int urdFi = 0; urdFi < urdFilesExp.Count; urdFi++)
                {
                    Assert.AreEqual(urdFilesExp[urdFi].Str("path", ""), urdReady.Files[urdFi].Path);
                    Assert.AreEqual(urdFilesExp[urdFi].Int("bytes", -1), urdReady.Files[urdFi].Bytes);
                    Assert.AreEqual(urdFilesExp[urdFi].Str("fnv1a32", ""), urdReady.Files[urdFi].Fnv1a32);
                    Assert.AreEqual(urdFilesExp[urdFi].Bool("isHistoricalSnapshot", false), urdReady.Files[urdFi].IsHistoricalSnapshot);
                }
                Assert.AreEqual(urdRExp.Str("summary", ""), urdReady.Summary);
                Assert.AreEqual(urdRExp.Str("schema", ""), JsonNode.Parse(urdReady.AuditManifestJson).Str("schema", ""));
                Assert.That(urdReady.OfflineApplyScript, Does.Contain("fnv1a32Hex"));

                var urdBlockedStaged = new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = "region.broken_shelf",
                        RepoPath = "atlas/region.broken_shelf.json",
                        CurrentDoc = urdSec["brokenRegion"],
                        IsChecked = false,
                        Digest = string.Empty,
                    },
                };
                var urdBExp = urdSec["expectedBlocked"];
                var urdBlocked = TacSimReleaseDossierModel.BuildWorkspaceReleaseDossier(urdBlockedStaged, null);
                Assert.AreEqual(urdBExp.Str("overallVerdict", ""), urdBlocked.OverallVerdict);
                Assert.AreEqual(urdBExp.Int("releaseScore", -1), urdBlocked.ReleaseScore);
                Assert.AreEqual(urdBExp.Str("releaseGrade", ""), urdBlocked.ReleaseGrade);
                Assert.AreEqual(urdBExp["blockerReasons"].AsArray().Count, urdBlocked.BlockerReasons.Count);
                Assert.AreEqual(urdBExp["blockerReasons"].AsArray()[0].AsString(""), urdBlocked.BlockerReasons[0]);
                Assert.AreEqual(urdBExp.Str("summary", ""), urdBlocked.Summary);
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
                Assert.AreEqual(sbeBExp.Str("grade", ""), sbeBefore.Grade);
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
                Assert.AreEqual(sbeTExp["afterReport"].Str("grade", ""), sbeTune1.AfterReport.Grade);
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
                Assert.AreEqual(cdqBExp.Str("grade", ""), cdqBefore.Grade);
                Assert.AreEqual(cdqBExp.Bool("readyForRelease", true), cdqBefore.ReadyForRelease);
                Assert.AreEqual(cdqBExp.Str("summary", ""), cdqBefore.Summary);

                var cdqHExp = cdqSec["expectedHeal1"];
                var cdqHeal1 = TacSimNpcDialogueSimModel.AutoGroundCastPackDialogue(cdqSec["brokenCastDoc"]);
                var cdqHeal2 = TacSimNpcDialogueSimModel.AutoGroundCastPackDialogue(cdqHeal1.Doc);
                Assert.AreEqual(cdqHExp.Bool("changed", false), cdqHeal1.Changed);
                Assert.AreEqual(cdqHExp.Int("scrubbedBannedTermsCount", -1), cdqHeal1.ScrubbedBannedTermsCount);
                Assert.AreEqual(cdqHExp.Int("resolvedGuardrailConflictsCount", -1), cdqHeal1.ResolvedGuardrailConflictsCount);
                Assert.AreEqual(cdqHExp.Int("seededGroundingFieldsCount", -1), cdqHeal1.SeededGroundingFieldsCount);
                Assert.AreEqual(cdqHExp.Int("syncedCommandsCount", -1), cdqHeal1.SyncedCommandsCount);
                Assert.AreEqual(cdqHExp.Int("totalActions", -1), cdqHeal1.TotalActions);
                Assert.AreEqual(cdqHExp["afterReport"].Str("grade", ""), cdqHeal1.AfterReport.Grade);
                Assert.AreEqual(cdqHExp["afterReport"].Int("qaScore", -1), cdqHeal1.AfterReport.QaScore);
                Assert.AreEqual(cdqHExp["afterReport"].Int("cleanNpcCount", -1), cdqHeal1.AfterReport.CleanNpcCount);
                Assert.AreEqual(cdqHExp["afterReport"].Int("averageGroundingPct", -1), cdqHeal1.AfterReport.AverageGroundingPct);
                Assert.AreEqual(cdqHExp.Str("summary", ""), cdqHeal1.Summary);
                Assert.AreEqual(cdqSec.Bool("expectedHeal2Changed", true), cdqHeal2.Changed);
            }

            // Corridor Arbitrage Exploit & Stability Gate + 1-Click Auto-Stabilizer (engine #114)
            {
                var casSec = fx["corridorArbitrageStabilityGate"];
                var casBExp = casSec["expectedBefore"];
                var casBefore = TacSimCorridorArbitrageModel.AuditArbitrageStability(casSec["brokenDoc"]);
                Assert.AreEqual(casBExp.Int("portCount", -1), casBefore.PortCount);
                Assert.AreEqual(casBExp.Int("commercialPortCount", -1), casBefore.CommercialPortCount);
                Assert.AreEqual(casBExp.Int("miningSiteCount", -1), casBefore.MiningSiteCount);
                Assert.AreEqual(casBExp.Int("pricedCommodityCount", -1), casBefore.PricedCommodityCount);
                Assert.AreEqual(casBExp.Int("profitableCommodityCount", -1), casBefore.ProfitableCommodityCount);
                Assert.AreEqual(casBExp.Int("intraPortLoopCount", -1), casBefore.IntraPortLoopCount);
                Assert.AreEqual(casBExp.Int("runawaySpreadCount", -1), casBefore.RunawaySpreadCount);
                Assert.AreEqual(casBExp.Int("invertedSpreadCount", -1), casBefore.InvertedSpreadCount);
                Assert.AreEqual(casBExp.Int("zeroIntakeBidCount", -1), casBefore.ZeroIntakeBidCount);
                Assert.AreEqual(casBExp.Int("nonPositivePriceCount", -1), casBefore.NonPositivePriceCount);
                Assert.AreEqual(casBExp.Int("lockedMiningSiteCount", -1), casBefore.LockedMiningSiteCount);
                Assert.AreEqual(casBExp.Int("depletedMiningSiteCount", -1), casBefore.DepletedMiningSiteCount);
                Assert.AreEqual(casBExp.Double("maxMarginPctObserved", -1), casBefore.MaxMarginPctObserved, 1e-6);
                Assert.AreEqual(casBExp.Int("totalPositiveHoldProfitCr", -1), casBefore.TotalPositiveHoldProfitCr);
                Assert.AreEqual(casBExp.Str("topGoodId", ""), casBefore.TopGoodId ?? string.Empty);
                Assert.AreEqual(casBExp.Double("topProfitSharePct", -1), casBefore.TopProfitSharePct, 1e-6);
                Assert.AreEqual(casBExp.Int("errorCount", -1), casBefore.ErrorCount);
                Assert.AreEqual(casBExp.Int("warnCount", -1), casBefore.WarnCount);
                Assert.AreEqual(casBExp.Int("autoFixableCount", -1), casBefore.AutoFixableCount);
                Assert.AreEqual(casBExp.Int("score", -1), casBefore.Score);
                Assert.AreEqual(casBExp.Str("grade", ""), casBefore.Grade);
                Assert.AreEqual(casBExp.Bool("ready", true), casBefore.Ready);
                Assert.AreEqual(casBExp.Str("summary", ""), casBefore.Summary);
                var casBFindings = casBExp["findings"].AsArray();
                Assert.AreEqual(casBFindings.Count, casBefore.Findings.Count);
                for (int casFi = 0; casFi < casBFindings.Count; casFi++)
                {
                    Assert.AreEqual(casBFindings[casFi].Str("code", ""), casBefore.Findings[casFi].Code);
                    Assert.AreEqual(casBFindings[casFi].Str("severity", ""), casBefore.Findings[casFi].Severity);
                    Assert.AreEqual(casBFindings[casFi].Str("portId", ""), casBefore.Findings[casFi].PortId);
                    Assert.AreEqual(casBFindings[casFi].Str("goodId", ""), casBefore.Findings[casFi].GoodId);
                }

                var casSExp = casSec["expectedStabilize1"];
                var casStab1 = TacSimCorridorArbitrageModel.StabilizeArbitrage(casSec["brokenDoc"]);
                var casStab2 = TacSimCorridorArbitrageModel.StabilizeArbitrage(casStab1.Doc);
                Assert.AreEqual(casSExp.Bool("changed", false), casStab1.Changed);
                Assert.AreEqual(casSExp.Int("fixesApplied", -1), casStab1.FixesApplied);
                Assert.AreEqual(casSExp.Int("adjustedPrices", -1), casStab1.AdjustedPrices);
                Assert.AreEqual(casSExp.Int("seededIntakes", -1), casStab1.SeededIntakes);
                Assert.AreEqual(casSExp.Int("repairedMiningBlocks", -1), casStab1.RepairedMiningBlocks);
                Assert.AreEqual(casSExp.Int("actionsCount", -1), casStab1.Actions.Count);
                var casAExp = casSExp["afterReport"];
                Assert.AreEqual(casAExp.Int("score", -1), casStab1.AfterReport.Score);
                Assert.AreEqual(casAExp.Str("grade", ""), casStab1.AfterReport.Grade);
                Assert.AreEqual(casAExp.Bool("ready", false), casStab1.AfterReport.Ready);
                Assert.AreEqual(casAExp.Int("errorCount", -1), casStab1.AfterReport.ErrorCount);
                Assert.AreEqual(casAExp.Int("warnCount", -1), casStab1.AfterReport.WarnCount);
                Assert.AreEqual(casAExp.Int("intraPortLoopCount", -1), casStab1.AfterReport.IntraPortLoopCount);
                Assert.AreEqual(casAExp.Int("runawaySpreadCount", -1), casStab1.AfterReport.RunawaySpreadCount);
                Assert.AreEqual(casAExp.Str("summary", ""), casStab1.AfterReport.Summary);
                Assert.AreEqual(casSec.Bool("expectedStabilize2Changed", true), casStab2.Changed);
            }

            // Combat Unit Matchup Parity Gate & 1-Click Counter-Tuner (engine #115)
            {
                var umpSec = fx["unitMatchupParityAndCounterTuner"];
                var umpLeft = TacSimUnitDesignerModel.Parse(umpSec["protoDoc"]);
                var umpParityOpp = TacSimUnitCompareModel.BuildBenchmarkUnit(umpSec.Str("parityTargetPreset", "heavy_mk1"));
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
                Assert.AreEqual(umpPBExp.Str("grade", ""), umpPBefore.Grade);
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
                Assert.AreEqual(umpPTExp["afterReport"].Str("grade", ""), umpPTune1.AfterReport.Grade);
                Assert.AreEqual(umpPTExp["afterReport"].Bool("meetsGoal", false), umpPTune1.AfterReport.MeetsGoal);
                Assert.AreEqual(umpPTExp["afterReport"].Str("summary", ""), umpPTune1.AfterReport.Summary);
                Assert.AreEqual(umpSec.Bool("expectedParityTune2Changed", true), umpPTune2.Changed);

                var umpCounterOpp = TacSimUnitCompareModel.BuildBenchmarkUnit(umpSec.Str("counterTargetPreset", "heavy_mk1"));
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
                Assert.AreEqual(umpCTExp["afterReport"].Str("grade", ""), umpCTune1.AfterReport.Grade);
                Assert.AreEqual(umpCTExp["afterReport"].Bool("meetsGoal", false), umpCTune1.AfterReport.MeetsGoal);
                Assert.AreEqual(umpSec.Bool("expectedCounterTune2Changed", true), umpCTune2.Changed);
            }

            // Station Multi-Deck Spatial Geometry & Lift Alignment Gate (engine #116)
            {
                var smgSec = fx["stationMultiDeckGeometryGate"];
                var smgBExp = smgSec["expectedBefore"];
                var smgBefore = TacSimStationAutoLayoutModel.AuditFloorplanGeometry(smgSec["brokenStationDoc"]);
                Assert.AreEqual(smgBExp.Int("primaryDeckIndex", -1), smgBefore.PrimaryDeckIndex);
                Assert.AreEqual(smgBExp.Int("deckCount", -1), smgBefore.DeckCount);
                Assert.AreEqual(smgBExp.Int("populatedDeckCount", -1), smgBefore.PopulatedDeckCount);
                Assert.AreEqual(smgBExp.Int("roomCount", -1), smgBefore.RoomCount);
                Assert.AreEqual(smgBExp.Int("totalFloorAreaM2", -1), smgBefore.TotalFloorAreaM2);
                Assert.AreEqual(smgBExp.Int("overlapPairCount", -1), smgBefore.OverlapPairCount);
                Assert.AreEqual(smgBExp.Int("degenerateRoomCount", -1), smgBefore.DegenerateRoomCount);
                Assert.AreEqual(smgBExp.Int("offGridRoomCount", -1), smgBefore.OffGridRoomCount);
                Assert.AreEqual(smgBExp.Int("crossDeckExitCount", -1), smgBefore.CrossDeckExitCount);
                Assert.AreEqual(smgBExp.Int("disconnectedDeckCount", -1), smgBefore.DisconnectedDeckCount);
                Assert.AreEqual(smgBExp.Int("misalignedShaftCount", -1), smgBefore.MisalignedShaftCount);
                Assert.AreEqual(smgBExp.Int("errorCount", -1), smgBefore.ErrorCount);
                Assert.AreEqual(smgBExp.Int("warnCount", -1), smgBefore.WarnCount);
                Assert.AreEqual(smgBExp.Int("autoFixableCount", -1), smgBefore.AutoFixableCount);
                Assert.AreEqual(smgBExp.Int("geometryScore", -1), smgBefore.GeometryScore);
                Assert.AreEqual(smgBExp.Str("grade", ""), smgBefore.Grade);
                Assert.AreEqual(smgBExp.Bool("ready", true), smgBefore.Ready);
                Assert.AreEqual(smgBExp.Str("summary", ""), smgBefore.Summary);

                var smgRExp = smgSec["expectedRepair1"];
                var smgRep1 = TacSimStationAutoLayoutModel.AutoPackAndRepairGeometry(smgSec["brokenStationDoc"]);
                var smgRep2 = TacSimStationAutoLayoutModel.AutoPackAndRepairGeometry(smgRep1.Doc);
                Assert.AreEqual(smgRExp.Bool("changed", false), smgRep1.Changed);
                Assert.AreEqual(smgRExp.Int("fixesApplied", -1), smgRep1.FixesApplied);
                Assert.AreEqual(smgRExp.Int("repairedRooms", -1), smgRep1.RepairedRooms);
                Assert.AreEqual(smgRExp.Int("packedDecks", -1), smgRep1.PackedDecks);
                Assert.AreEqual(smgRExp.Int("addedLiftExits", -1), smgRep1.AddedLiftExits);
                // B-016: the exits that join isolated decks have a portal mode that the server knows.
                int smgLadders = 0;
                foreach (var kv in smgRep1.Doc["entries"].AsObject())
                {
                    if (kv.Value.Str("kind", "") == "exit" && !smgSec["brokenStationDoc"]["entries"].ContainsKey(kv.Key)
                        && kv.Value["def"]["portal"].Str("mode", "") == "ladder") smgLadders++;
                }
                Assert.AreEqual(smgRep1.AddedLiftExits, smgLadders);
                Assert.AreEqual(smgRExp.Int("alignedShafts", -1), smgRep1.AlignedShafts);
                var smgAExp = smgRExp["afterReport"];
                Assert.AreEqual(smgAExp.Int("geometryScore", -1), smgRep1.AfterReport.GeometryScore);
                Assert.AreEqual(smgAExp.Str("grade", ""), smgRep1.AfterReport.Grade);
                Assert.AreEqual(smgAExp.Bool("ready", false), smgRep1.AfterReport.Ready);
                Assert.AreEqual(smgAExp.Int("overlapPairCount", -1), smgRep1.AfterReport.OverlapPairCount);
                Assert.AreEqual(smgAExp.Int("disconnectedDeckCount", -1), smgRep1.AfterReport.DisconnectedDeckCount);
                Assert.AreEqual(smgAExp.Int("misalignedShaftCount", -1), smgRep1.AfterReport.MisalignedShaftCount);
                Assert.AreEqual(smgAExp.Str("summary", ""), smgRep1.AfterReport.Summary);
                Assert.AreEqual(smgSec.Bool("expectedRepair2Changed", true), smgRep2.Changed);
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
                Assert.AreEqual(sbcExp.Str("grade", ""), sbcRep.Grade);
                Assert.AreEqual(sbcExp.Bool("safeForFastMerge", true), sbcRep.SafeForFastMerge);
                Assert.AreEqual(sbcExp.Str("summary", ""), sbcRep.Summary);
                var sbcExpChecklist = sbcExp["reviewerChecklist"].AsArray();
                Assert.AreEqual(sbcExpChecklist.Count, sbcRep.ReviewerChecklist.Count);
                for (int sbcCi = 0; sbcCi < sbcExpChecklist.Count; sbcCi++)
                    Assert.AreEqual(sbcExpChecklist[sbcCi].AsString(""), sbcRep.ReviewerChecklist[sbcCi]);
                Assert.AreEqual(sbcSec.Str("expectedMarkdown", ""), TacSimSemanticDiffModel.FormatWorkspaceMigrationMarkdown(sbcRep));
            }

            // Live-World Drift Reconciliation Planner & 1-Click Staged Reconciler (engine #118)
            {
                var ldrSec = fx["liveWorldDriftReconciliationPlanner"];
                var ldrAuditRaw = ldrSec["auditReport"];
                var ldrAudit = new EvaluatedAuditReport
                {
                    CatalogLoaded = ldrAuditRaw.Bool("catalogLoaded", true),
                    CheckedPacks = ldrAuditRaw.Int("checkedPacks", 0),
                    ErrorCount = ldrAuditRaw.Int("errorCount", 0),
                    WarningCount = ldrAuditRaw.Int("warningCount", 0),
                    DriftCount = ldrAuditRaw.Int("driftCount", 0),
                    ReadinessScore = ldrAuditRaw.Int("readinessScore", 100),
                    ReleaseReady = ldrAuditRaw.Bool("releaseReady", true),
                };
                var ldrDriftArr = ldrAuditRaw["drift"].AsArray();
                for (int ldrDi = 0; ldrDi < ldrDriftArr.Count; ldrDi++)
                {
                    var d = ldrDriftArr[ldrDi];
                    ldrAudit.Drift.Add(new StudioAuditDrift
                    {
                        PackId = d.Str("pack_id", ""),
                        RepoPath = d.Str("repo_path", ""),
                        Status = d.Str("status", ""),
                        ShippedVersion = d.Int("shipped_version", 1),
                        LiveVersion = d["live_version"] != null && !d["live_version"].IsNull ? (int?)d.Int("live_version", 0) : null,
                        Detail = d.Str("detail", ""),
                    });
                }

                var ldrStaged = new System.Collections.Generic.List<StagedContentFile>();
                var ldrStArr = ldrSec["stagedFiles"].AsArray();
                for (int ldrSi = 0; ldrSi < ldrStArr.Count; ldrSi++)
                {
                    var sf = ldrStArr[ldrSi];
                    ldrStaged.Add(new StagedContentFile
                    {
                        Id = sf.Str("id", ""),
                        RepoPath = sf.Str("repoPath", ""),
                        CurrentDoc = sf["currentDoc"],
                        PreserveHistorical = sf.Bool("preserveHistorical", false),
                    });
                }

                var ldrBExp = ldrSec["expectedBeforePlan"];
                var ldrBefore = TacSimIntegrityAuditModel.PlanLiveWorldDriftSync(ldrAudit, ldrStaged);
                Assert.AreEqual(ldrBExp.Int("totalDriftCount", -1), ldrBefore.TotalDriftCount);
                Assert.AreEqual(ldrBExp.Int("blockerCount", -1), ldrBefore.BlockerCount);
                Assert.AreEqual(ldrBExp.Int("warningCount", -1), ldrBefore.WarningCount);
                Assert.AreEqual(ldrBExp.Int("autoFixableCount", -1), ldrBefore.AutoFixableCount);
                Assert.AreEqual(ldrBExp.Int("retiredConflictCount", -1), ldrBefore.RetiredConflictCount);
                Assert.AreEqual(ldrBExp.Int("retiredArchiveCount", -1), ldrBefore.RetiredArchiveCount);
                Assert.AreEqual(ldrBExp.Int("stagedCollisionCount", -1), ldrBefore.StagedCollisionCount);
                Assert.AreEqual(ldrBExp.Int("liveAheadCount", -1), ldrBefore.LiveAheadCount);
                Assert.AreEqual(ldrBExp.Int("sourceAheadCount", -1), ldrBefore.SourceAheadCount);
                Assert.AreEqual(ldrBExp.Int("syncedStagedCount", -1), ldrBefore.SyncedStagedCount);
                Assert.AreEqual(ldrBExp.Int("syncScore", -1), ldrBefore.SyncScore);
                Assert.AreEqual(ldrBExp.Str("grade", ""), ldrBefore.Grade);
                Assert.AreEqual(ldrBExp.Bool("readyForPr", true), ldrBefore.ReadyForPr);
                Assert.AreEqual(ldrBExp.Str("summary", ""), ldrBefore.Summary);

                var ldrRExp = ldrSec["expectedReconcile1"];
                var ldrRec1 = TacSimIntegrityAuditModel.ReconcileStagedDriftVersions(ldrAudit, ldrStaged);
                Assert.AreEqual(ldrRExp.Int("reconciledCount", -1), ldrRec1.ReconciledCount);
                Assert.AreEqual(ldrRExp["skippedRetiredIds"].AsArray().Count, ldrRec1.SkippedRetiredIds.Count);
                Assert.AreEqual(ldrRExp["skippedRetiredIds"].AsArray()[0].AsString(""), ldrRec1.SkippedRetiredIds[0]);
                Assert.AreEqual(ldrRExp["afterPlan"].Int("syncScore", -1), ldrRec1.AfterPlan.SyncScore);
                Assert.AreEqual(ldrRExp["afterPlan"].Str("grade", ""), ldrRec1.AfterPlan.Grade);
                Assert.AreEqual(ldrRExp["afterPlan"].Int("stagedCollisionCount", -1), ldrRec1.AfterPlan.StagedCollisionCount);
                Assert.AreEqual(ldrRExp["afterPlan"].Str("summary", ""), ldrRec1.AfterPlan.Summary);

                var ldrNextStaged = new System.Collections.Generic.List<StagedContentFile>();
                for (int ldrSi = 0; ldrSi < ldrStaged.Count; ldrSi++)
                {
                    var f = ldrStaged[ldrSi];
                    var upd = ldrRec1.Updates.Find(u => u.Id == f.Id);
                    ldrNextStaged.Add(upd != null
                        ? new StagedContentFile { Id = f.Id, RepoPath = f.RepoPath, CurrentDoc = upd.NextDoc, PreserveHistorical = upd.PreserveHistorical }
                        : f);
                }
                var ldrRec2 = TacSimIntegrityAuditModel.ReconcileStagedDriftVersions(ldrAudit, ldrNextStaged);
                Assert.AreEqual(ldrSec.Int("expectedReconcile2Count", -1), ldrRec2.ReconciledCount);
            }

            // Visual Solar Corridor Trade Lane Creation Wizard (engine #119)
            {
                var cwSec = fx["corridorTradeLaneWizard"];
                var cwCases = cwSec["cases"].AsArray();
                for (int cwIdx = 0; cwIdx < cwCases.Count; cwIdx++)
                {
                    var cwCase = cwCases[cwIdx];
                    var cwOpts = cwCase["opts"];
                    var cwExp = cwCase["expected"];
                    var cwDraft = TacSimContentWizardModel.BuildNewCorridorDraft(
                        cwOpts.Str("slug", ""),
                        cwOpts.Str("label", ""),
                        cwOpts.Str("archetype", "belt_trade_spur"),
                        cwOpts.Str("originName", ""),
                        cwOpts.Str("terminusName", ""),
                        cwOpts.Bool("includeMiningSite", true));
                    var cwPrev = TacSimContentWizardModel.PreviewDraftQuality(cwDraft, null);
                    var cwNet = TacSimCorridorNetworkAuditModel.Audit(cwDraft.Primary.Doc);
                    var cwSvc = TacSimCorridorNetworkAuditModel.AnalyzeServiceReadiness(cwDraft.Primary.Doc);
                    var cwArb = TacSimCorridorArbitrageModel.AuditArbitrageStability(cwDraft.Primary.Doc);
                    int cwEntries = cwDraft.Primary.Doc["entries"].AsObject().Count;

                    Assert.AreEqual(cwExp.Str("id", ""), cwDraft.Primary.Id);
                    Assert.AreEqual(cwExp.Str("repoPath", ""), cwDraft.Primary.RepoPath);
                    Assert.AreEqual(cwExp.Str("summary", ""), cwDraft.Summary);
                    Assert.AreEqual(cwExp.Int("entryCount", -1), cwEntries);
                    Assert.AreEqual(cwExp.Bool("previewClientAuditsClean", false), cwPrev.ClientAuditsClean);
                    Assert.AreEqual(cwExp.Int("previewOverallScore", -1), cwPrev.Rollup.OverallScore);
                    Assert.AreEqual(cwExp.Str("previewOverallGrade", ""), cwPrev.Rollup.OverallGrade);
                    Assert.AreEqual(cwExp.Str("previewSummary", ""), cwPrev.Summary);
                    Assert.AreEqual(cwExp.Int("networkPortCount", -1), cwNet.PortCount);
                    Assert.AreEqual(cwExp.Int("networkHubCount", -1), cwNet.HubCount);
                    Assert.AreEqual(cwExp.Int("networkSiteCount", -1), cwNet.SiteCount);
                    Assert.AreEqual(cwExp.Int("networkRouteCount", -1), cwNet.RouteCount);
                    Assert.AreEqual(cwExp.Bool("networkStronglyConnected", false), cwNet.StronglyConnected);
                    Assert.AreEqual((long)cwExp.Int("networkTotalCapitalCr", -1), cwNet.TotalCorridorCapitalCr);
                    Assert.AreEqual(cwExp.Int("networkFindingCount", -1), cwNet.Findings.Count);
                    Assert.AreEqual(cwExp.Int("serviceReadinessScore", -1), cwSvc.ReadinessScore);
                    Assert.AreEqual(cwExp.Str("serviceReadinessGrade", ""), cwSvc.ReadinessGrade);
                    Assert.AreEqual(cwExp.Bool("serviceNeedsHealing", true), cwSvc.NeedsHealing);
                    Assert.AreEqual(cwExp.Int("arbitrageScore", -1), cwArb.Score);
                    Assert.AreEqual(cwExp.Str("arbitrageGrade", ""), cwArb.Grade);
                    Assert.AreEqual(cwExp.Bool("arbitrageReady", false), cwArb.Ready);
                    Assert.AreEqual(cwExp.Int("arbitrageProfitableCommodityCount", -1), cwArb.ProfitableCommodityCount);
                    Assert.AreEqual(cwExp.Int("arbitrageMaxMarginPctObserved", -1), cwArb.MaxMarginPctObserved);
                    Assert.AreEqual(cwExp.Int("arbitrageFindingCount", -1), cwArb.Findings.Count);
                    Assert.AreEqual(cwExp.Str("arbitrageSummary", ""), cwArb.Summary);
                }
            }

            // Visual Quest Pack & Multi-Step Mission Chain Creation Wizard (engine #120)
            {
                var qwSec = fx["questPackCreationWizard"];
                var qwCases = qwSec["cases"].AsArray();
                for (int qwIdx = 0; qwIdx < qwCases.Count; qwIdx++)
                {
                    var qwCase = qwCases[qwIdx];
                    var qwOpts = qwCase["opts"];
                    var qwExp = qwCase["expected"];
                    var qwDraft = TacSimContentWizardModel.BuildNewQuestPackDraft(
                        qwOpts.Str("slug", ""),
                        qwOpts.Str("label", ""),
                        qwOpts.Str("archetype", "station_onboarding"),
                        qwOpts.Str("stationPackId", ""),
                        qwOpts.Str("roomEntry", ""),
                        qwOpts.Str("giverNpc", ""),
                        qwOpts.Str("giverNpcPack", ""),
                        qwOpts.Str("destination", ""));
                    var qwPrev = TacSimContentWizardModel.PreviewDraftQuality(qwDraft, null);
                    var qwQuests = TacSimContentStudioModel.ExtractQuestModels(qwDraft.Primary.Doc);
                    var qwAudit = TacSimQuestIntegrityModel.AuditPack(qwQuests, null, qwDraft.Primary.Id);
                    var qwCamp = TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(qwQuests, null, qwDraft.Primary.Id);

                    Assert.AreEqual(qwExp.Str("id", ""), qwDraft.Primary.Id);
                    Assert.AreEqual(qwExp.Str("repoPath", ""), qwDraft.Primary.RepoPath);
                    Assert.AreEqual(qwExp.Str("summary", ""), qwDraft.Summary);
                    Assert.AreEqual(qwExp.Int("questCount", -1), qwQuests.Count);
                    Assert.AreEqual(qwExp.Bool("previewClientAuditsClean", false), qwPrev.ClientAuditsClean);
                    Assert.AreEqual(qwExp.Int("previewOverallScore", -1), qwPrev.Rollup.OverallScore);
                    Assert.AreEqual(qwExp.Str("previewOverallGrade", ""), qwPrev.Rollup.OverallGrade);
                    Assert.AreEqual(qwExp.Str("previewSummary", ""), qwPrev.Summary);
                    Assert.AreEqual(qwExp.Int("auditPackScore", -1), qwAudit.PackScore);
                    Assert.AreEqual(qwExp.Int("auditErrorCount", -1), qwAudit.ErrorCount);
                    Assert.AreEqual(qwExp.Int("auditWarningCount", -1), qwAudit.WarningCount);
                    Assert.AreEqual(qwExp.Int("choiceGroupCount", -1), qwAudit.ChoiceGroups.Count);
                    Assert.AreEqual(qwExp.Bool("allChoiceGroupsBalanced", false), qwAudit.ChoiceGroups.TrueForAll(g => g.Balanced));
                    Assert.AreEqual(qwExp.Int("rootQuestCount", -1), qwCamp.RootQuestCount);
                    Assert.AreEqual(qwExp.Int("chainedQuestCount", -1), qwCamp.ChainedQuestCount);
                    Assert.AreEqual(qwExp.Int("choiceQuestCount", -1), qwCamp.ChoiceQuestCount);
                    Assert.AreEqual(qwExp.Int("totalCheckpoints", -1), qwCamp.TotalCheckpoints);
                    var qwExpKinds = qwExp["distinctObjectiveKinds"].AsArray();
                    Assert.AreEqual(qwExpKinds.Count, qwCamp.DistinctObjectiveKinds.Count);
                    for (int qwKi = 0; qwKi < qwExpKinds.Count; qwKi++)
                        Assert.AreEqual(qwExpKinds[qwKi].AsString(""), qwCamp.DistinctObjectiveKinds[qwKi]);
                    Assert.AreEqual(qwExp.Int("campaignReadinessScore", -1), qwCamp.CampaignReadinessScore);
                    Assert.AreEqual(qwExp.Str("campaignReadinessGrade", ""), qwCamp.CampaignReadinessGrade);
                    Assert.AreEqual(qwExp.Bool("needsHealing", true), qwCamp.NeedsHealing);
                }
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

            // Source-Tree PR Payload & Offline Patch Bundle Verifier + Sanitizer (engine #122)
            {
                var pvSec = fx["prPayloadBundleVerifier"];
                List<PrPayloadFileEntry> ReadPrFiles(JsonNode arrNode)
                {
                    var outList = new List<PrPayloadFileEntry>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        outList.Add(new PrPayloadFileEntry
                        {
                            Path = arr[pi].Str("path", ""),
                            Content = arr[pi].Str("content", ""),
                        });
                    }
                    return outList;
                }
                void AssertPrReport(JsonNode expR, PrPayloadVerificationReport actR)
                {
                    Assert.AreEqual(expR.Int("fileCount", -1), actR.FileCount);
                    Assert.AreEqual(expR.Int("totalBytes", -1), actR.TotalBytes);
                    Assert.AreEqual(expR.Int("duplicatePathCount", -1), actR.DuplicatePathCount);
                    Assert.AreEqual(expR.Int("errorCount", -1), actR.ErrorCount);
                    Assert.AreEqual(expR.Int("warnCount", -1), actR.WarnCount);
                    Assert.AreEqual(expR.Int("autoFixableCount", -1), actR.AutoFixableCount);
                    Assert.AreEqual(expR.Int("score", -1), actR.Score);
                    Assert.AreEqual(expR.Str("grade", ""), actR.Grade);
                    Assert.AreEqual(expR.Bool("readyToSubmit", false), actR.ReadyToSubmit);
                    Assert.AreEqual(expR.Str("bundleFingerprintHex", ""), actR.BundleFingerprintHex);
                    Assert.AreEqual(expR.Str("summary", ""), actR.Summary);
                    var expF = expR["findings"].AsArray();
                    Assert.AreEqual(expF.Count, actR.Findings.Count);
                    for (int fi = 0; fi < expF.Count; fi++)
                    {
                        Assert.AreEqual(expF[fi].Str("code", ""), actR.Findings[fi].Code);
                        Assert.AreEqual(expF[fi].Str("severity", ""), actR.Findings[fi].Severity);
                        Assert.AreEqual(expF[fi].Bool("autoFixable", false), actR.Findings[fi].AutoFixable);
                        Assert.AreEqual(expF[fi].Str("path", ""), actR.Findings[fi].Path);
                        Assert.AreEqual(expF[fi].Str("message", ""), actR.Findings[fi].Message);
                    }
                }

                var pvUnsafe = TacSimContentPrCoordinator.VerifyPrFilePayloads(ReadPrFiles(pvSec["unsafeFiles"]));
                AssertPrReport(pvSec["expectedUnsafeReport"], pvUnsafe);

                var pvSan1 = TacSimContentPrCoordinator.SanitizePrFilePayloads(ReadPrFiles(pvSec["fixableFiles"]));
                var pvSanExp = pvSec["expectedSanitize1"];
                Assert.AreEqual(pvSanExp.Bool("changed", false), pvSan1.Changed);
                Assert.AreEqual(pvSanExp.Int("fixesApplied", -1), pvSan1.FixesApplied);
                Assert.AreEqual(pvSanExp.Int("normalizedPaths", -1), pvSan1.NormalizedPaths);
                Assert.AreEqual(pvSanExp.Int("dedupedFiles", -1), pvSan1.DedupedFiles);
                Assert.AreEqual(pvSanExp.Int("normalizedLineEndings", -1), pvSan1.NormalizedLineEndings);
                Assert.AreEqual(pvSanExp.Int("addedTrailingNewlines", -1), pvSan1.AddedTrailingNewlines);
                AssertPrReport(pvSanExp["beforeReport"], pvSan1.BeforeReport);
                AssertPrReport(pvSanExp["afterReport"], pvSan1.AfterReport);
                var pvSan2 = TacSimContentPrCoordinator.SanitizePrFilePayloads(pvSan1.Files);
                Assert.AreEqual(pvSec.Bool("expectedSanitize2Changed", true), pvSan2.Changed);

                var pvClean = TacSimContentPrCoordinator.ParseAndVerifyOfflinePrBundle(pvSec.Str("cleanBundleJson", ""));
                var pvCleanExp = pvSec["expectedCleanBundle"];
                Assert.AreEqual(pvCleanExp.Bool("ok", false), pvClean.Ok);
                Assert.AreEqual(pvCleanExp.Int("schema", -1), pvClean.Schema);
                Assert.AreEqual(pvCleanExp.Str("branch", ""), pvClean.Branch);
                Assert.AreEqual(pvCleanExp.Str("baseBranch", ""), pvClean.BaseBranch);
                Assert.AreEqual(pvCleanExp.Str("title", ""), pvClean.Title);
                AssertPrReport(pvCleanExp["verification"], pvClean.Verification);

                var pvBadBranch = TacSimContentPrCoordinator.ParseAndVerifyOfflinePrBundle(pvSec.Str("badBranchBundleJson", ""));
                var pvBadExp = pvSec["expectedBadBranchBundle"];
                Assert.AreEqual(pvBadExp.Bool("ok", false), pvBadBranch.Ok);
                AssertPrReport(pvBadExp["verification"], pvBadBranch.Verification);
            }

            // Fleet Roster Role Coverage & Missing-Archetype Gap Advisor (engine #123)
            {
                var fcSec = fx["fleetRosterCoverageAdvisor"];
                List<StudioUnitCatalogEntry> ReadFleetUnits(JsonNode arrNode)
                {
                    var list = new List<StudioUnitCatalogEntry>();
                    var arr = arrNode.AsArray();
                    for (int fi = 0; fi < arr.Count; fi++)
                    {
                        var u = arr[fi];
                        list.Add(new StudioUnitCatalogEntry
                        {
                            PackId = u.Str("pack_id", ""),
                            RepoPath = u.Str("repo_path", ""),
                            UnitId = u.Str("unit_id", ""),
                            Label = u.Str("label", ""),
                            UnitClass = u.Str("class", ""),
                            IsShip = u.Bool("is_ship", false),
                            TotalArmor = u.Int("total_armor", 0),
                            TotalInternals = u.Int("total_internals", 0),
                            SectionCount = u.Int("section_count", 0),
                            WeaponCount = u.Int("weapon_count", 0),
                            InteriorRoomCount = u.Int("interior_room_count", 0),
                            DryMassT = u.Double("dry_mass_t", 0.0),
                        });
                    }
                    return list;
                }
                void AssertFleetCoverage(JsonNode expC, StudioFleetRosterCoverageReport actC)
                {
                    Assert.AreEqual(expC.Int("totalUnitCount", -1), actC.TotalUnitCount);
                    Assert.AreEqual(expC.Int("shipCount", -1), actC.ShipCount);
                    Assert.AreEqual(expC.Int("groundUnitCount", -1), actC.GroundUnitCount);
                    Assert.AreEqual(expC.Int("totalFleetEhp", -1), actC.TotalFleetEhp);
                    Assert.AreEqual(expC.Double("avgShipDryMassT", -1.0), actC.AvgShipDryMassT, 0.001);
                    Assert.AreEqual(expC.Int("avgGroundEhp", -1), actC.AvgGroundEhp);
                    Assert.AreEqual(expC.Int("coveredRoleCount", -1), actC.CoveredRoleCount);
                    Assert.AreEqual(expC.Int("totalRoleCount", -1), actC.TotalRoleCount);
                    Assert.AreEqual(expC.Int("roleCoveragePct", -1), actC.RoleCoveragePct);
                    Assert.AreEqual(expC.Int("errorCount", -1), actC.ErrorCount);
                    Assert.AreEqual(expC.Int("warnCount", -1), actC.WarnCount);
                    Assert.AreEqual(expC.Int("score", -1), actC.Score);
                    Assert.AreEqual(expC.Str("grade", ""), actC.Grade);
                    Assert.AreEqual(expC.Bool("readyForCampaign", false), actC.ReadyForCampaign);
                    Assert.AreEqual(expC.Str("summary", ""), actC.Summary);

                    var expMissing = expC["missingWizardArchetypes"].AsArray();
                    Assert.AreEqual(expMissing.Count, actC.MissingWizardArchetypes.Count);
                    for (int mi = 0; mi < expMissing.Count; mi++)
                        Assert.AreEqual(expMissing[mi].AsString(""), actC.MissingWizardArchetypes[mi]);

                    var expRoles = expC["roles"].AsArray();
                    Assert.AreEqual(expRoles.Count, actC.Roles.Count);
                    for (int ri = 0; ri < expRoles.Count; ri++)
                    {
                        var er = expRoles[ri];
                        var ar = actC.Roles[ri];
                        Assert.AreEqual(er.Str("roleId", ""), ar.RoleId);
                        Assert.AreEqual(er.Str("label", ""), ar.Label);
                        Assert.AreEqual(er.Str("recommendedWizardArchetype", ""), ar.RecommendedWizardArchetype);
                        Assert.AreEqual(er.Bool("covered", false), ar.Covered);
                        Assert.AreEqual(er.Int("unitCount", -1), ar.UnitCount);
                        Assert.AreEqual(er.Int("avgEhp", -1), ar.AvgEhp);
                        Assert.AreEqual(er.Double("avgMassT", -1.0), ar.AvgMassT, 0.001);
                    }

                    var expFindings = expC["findings"].AsArray();
                    Assert.AreEqual(expFindings.Count, actC.Findings.Count);
                    for (int fi = 0; fi < expFindings.Count; fi++)
                    {
                        var ef = expFindings[fi];
                        var af = actC.Findings[fi];
                        Assert.AreEqual(ef.Str("code", ""), af.Code);
                        Assert.AreEqual(ef.Str("severity", ""), af.Severity);
                        Assert.AreEqual(ef.Str("unitId", ""), af.UnitId);
                        Assert.AreEqual(ef.Str("roleId", ""), af.RoleId);
                        Assert.AreEqual(ef.Str("recommendedArchetype", ""), af.RecommendedArchetype);
                        Assert.AreEqual(ef.Str("message", ""), af.Message);
                    }
                }

                var fcComplete = TacSimFleetBalanceModel.AuditRosterCoverage(
                    TacSimFleetBalanceModel.BuildReport(ReadFleetUnits(fcSec["completeUnits"]), null));
                AssertFleetCoverage(fcSec["expectedComplete"], fcComplete);

                var fcGapped = TacSimFleetBalanceModel.AuditRosterCoverage(
                    TacSimFleetBalanceModel.BuildReport(ReadFleetUnits(fcSec["gappedUnits"]), null));
                AssertFleetCoverage(fcSec["expectedGapped"], fcGapped);
            }

            // Supply-Chain Resilience, Bottleneck Chokepoint & Circular-Craft Auditor (engine #124)
            {
                var scSec = fx["supplyChainResilienceAuditor"];
                var scGoods = new List<StudioGoodEntry>();
                var scGArr = scSec["goods"].AsArray();
                for (int gi = 0; gi < scGArr.Count; gi++)
                {
                    var scGood = scGArr[gi];
                    scGoods.Add(new StudioGoodEntry
                    {
                        Id = scGood.Str("id", ""),
                        Label = scGood.Str("label", ""),
                        Family = scGood.Str("family", ""),
                        GoodClass = scGood.Str("class", ""),
                        ReferenceMajor = scGood.Double("reference_major", 0.0),
                    });
                }

                void AssertSupplyResilience(JsonNode expS, StudioSupplyChainResilienceReport actS)
                {
                    Assert.AreEqual(expS.Int("recipeCount", -1), actS.RecipeCount);
                    Assert.AreEqual(expS.Int("rawCount", -1), actS.RawCount);
                    Assert.AreEqual(expS.Int("intermediateCount", -1), actS.IntermediateCount);
                    Assert.AreEqual(expS.Int("finishedCount", -1), actS.FinishedCount);
                    Assert.AreEqual(expS.Int("totalEdgeCount", -1), actS.TotalEdgeCount);
                    Assert.AreEqual(expS.Int("maxChainDepth", -1), actS.MaxChainDepth);
                    Assert.AreEqual(expS.Str("deepestCommodityId", ""), actS.DeepestCommodityId);
                    Assert.AreEqual(expS.Int("errorCount", -1), actS.ErrorCount);
                    Assert.AreEqual(expS.Int("warnCount", -1), actS.WarnCount);
                    Assert.AreEqual(expS.Int("resilienceScore", -1), actS.ResilienceScore);
                    Assert.AreEqual(expS.Str("grade", ""), actS.Grade);
                    Assert.AreEqual(expS.Bool("resilient", false), actS.Resilient);
                    Assert.AreEqual(expS.Str("summary", ""), actS.Summary);

                    void AssertStrArr(JsonNode arrNode, List<string> actList)
                    {
                        var a = arrNode.AsArray();
                        Assert.AreEqual(a.Count, actList.Count);
                        for (int idx = 0; idx < a.Count; idx++)
                            Assert.AreEqual(a[idx].AsString(""), actList[idx]);
                    }
                    AssertStrArr(expS["cycleCommodityIds"], actS.CycleCommodityIds);
                    AssertStrArr(expS["chokepointCommodityIds"], actS.ChokepointCommodityIds);
                    AssertStrArr(expS["underwaterRecipeIds"], actS.UnderwaterRecipeIds);
                    AssertStrArr(expS["zeroWorkRecipeIds"], actS.ZeroWorkRecipeIds);
                    AssertStrArr(expS["runawayRecipeIds"], actS.RunawayRecipeIds);
                    AssertStrArr(expS["unpricedCommodities"], actS.UnpricedCommodities);

                    var expF = expS["findings"].AsArray();
                    Assert.AreEqual(expF.Count, actS.Findings.Count);
                    for (int fi = 0; fi < expF.Count; fi++)
                    {
                        Assert.AreEqual(expF[fi].Str("code", ""), actS.Findings[fi].Code);
                        Assert.AreEqual(expF[fi].Str("severity", ""), actS.Findings[fi].Severity);
                        Assert.AreEqual(expF[fi].Str("targetId", ""), actS.Findings[fi].TargetId);
                        Assert.AreEqual(expF[fi].Str("message", ""), actS.Findings[fi].Message);
                    }
                }

                var scHealthy = TacSimSupplyChainModel.AuditResilience(TacSimSupplyChainModel.Build(scSec["healthyDoc"], scGoods));
                AssertSupplyResilience(scSec["expectedHealthy"], scHealthy);
                Assert.AreEqual(scSec.Str("expectedHealthyMarkdown", ""), TacSimSupplyChainModel.FormatResilienceMarkdown(scHealthy));

                var scFragile = TacSimSupplyChainModel.AuditResilience(TacSimSupplyChainModel.Build(scSec["fragileDoc"], scGoods));
                AssertSupplyResilience(scSec["expectedFragile"], scFragile);
                Assert.AreEqual(scSec.Str("expectedFragileMarkdown", ""), TacSimSupplyChainModel.FormatResilienceMarkdown(scFragile));
            }

            // Visual Tactical Arena Creation Wizard (engine #125)
            {
                var awSec = fx["tacticalArenaCreationWizard"];
                var awCases = awSec["cases"].AsArray();
                for (int awIdx = 0; awIdx < awCases.Count; awIdx++)
                {
                    var awCase = awCases[awIdx];
                    var awOpts = awCase["opts"];
                    var awExp = awCase["expected"];
                    var awDraft = TacSimContentWizardModel.BuildNewArenaDraft(
                        awOpts.Str("slug", ""),
                        awOpts.Str("label", ""),
                        awOpts.Str("archetype", "crossroads_skirmish"),
                        awOpts.Str("unitId", ""),
                        awOpts.Int("holdSeconds", 120));
                    var awPrev = TacSimContentWizardModel.PreviewDraftQuality(awDraft, null);
                    var awPack = TacSimArenaStudioModel.Analyze(awDraft.Primary.Doc);
                    var awRoutes = TacSimArenaRouteAuditModel.Analyze(awDraft.Primary.Doc);
                    var awFair = TacSimArenaRouteAuditModel.AnalyzeMatchFairness(awDraft.Primary.Doc);
                    var awReady = TacSimArenaRouteAuditModel.AnalyzeArenaReadiness(awDraft.Primary.Doc);

                    Assert.AreEqual(awExp.Str("id", ""), awDraft.Primary.Id);
                    Assert.AreEqual(awExp.Str("repoPath", ""), awDraft.Primary.RepoPath);
                    Assert.AreEqual(awExp.Str("summary", ""), awDraft.Summary);
                    Assert.AreEqual(awExp.Bool("previewClientAuditsClean", false), awPrev.ClientAuditsClean);
                    Assert.AreEqual(awExp.Int("previewOverallScore", -1), awPrev.Rollup.OverallScore);
                    Assert.AreEqual(awExp.Str("previewOverallGrade", ""), awPrev.Rollup.OverallGrade);
                    Assert.AreEqual(awExp.Str("previewSummary", ""), awPrev.Summary);
                    Assert.AreEqual(awExp.Int("redCount", -1), awPack.RedCount);
                    Assert.AreEqual(awExp.Int("blueCount", -1), awPack.BlueCount);
                    Assert.AreEqual(awExp.Int("connectedComponents", -1), awPack.ConnectedComponents);
                    Assert.AreEqual(awExp.Bool("mustersConnected", false), awPack.MustersConnected);
                    Assert.AreEqual(awExp.Int("packDiagCount", -1), awPack.Diagnostics.Count);
                    Assert.AreEqual(awExp.Int("routeHealthScore", -1), awRoutes.RouteHealthScore);
                    Assert.AreEqual(awExp.Int("routeFindingCount", -1), awRoutes.Findings.Count);
                    Assert.AreEqual(awExp.Int("matchFairnessScore", -1), awFair.MatchFairnessScore);
                    Assert.AreEqual(awExp.Str("fairnessGrade", ""), awFair.FairnessGrade);
                    Assert.AreEqual(awExp.Int("fairnessFindingCount", -1), awFair.Findings.Count);
                    Assert.AreEqual(awExp.Int("readinessScore", -1), awReady.ReadinessScore);
                    Assert.AreEqual(awExp.Str("readinessGrade", ""), awReady.Grade);
                    Assert.AreEqual(awExp.Bool("readyForRelease", false), awReady.ReadyForRelease);
                    Assert.AreEqual(awExp.Int("totalErrors", -1), awReady.TotalErrors);
                    Assert.AreEqual(awExp.Int("totalWarnings", -1), awReady.TotalWarnings);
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
                    Assert.AreEqual(expGw.Str("grade", ""), actGw.Grade);
                    Assert.AreEqual(expGw.Bool("balanced", false), actGw.Balanced);
                    Assert.AreEqual(expGw.Int("rebalanceableCount", -1), actGw.RebalanceableCount);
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

                var gwReb1 = TacSimQuestNpcGraphModel.RebalanceGiverWorkload(gwSec["overloadedDoc"], gwCat, gwCap);
                var gwRebExp = gwSec["expectedRebalance1"];
                Assert.AreEqual(gwRebExp.Bool("changed", false), gwReb1.Changed);
                Assert.AreEqual(gwRebExp.Int("reassignedCount", -1), gwReb1.ReassignedCount);
                var gwMovesExp = gwRebExp["moves"].AsArray();
                Assert.AreEqual(gwMovesExp.Count, gwReb1.Moves.Count);
                for (int mi = 0; mi < gwMovesExp.Count; mi++)
                {
                    Assert.AreEqual(gwMovesExp[mi].Str("questEntryId", ""), gwReb1.Moves[mi].QuestEntryId);
                    Assert.AreEqual(gwMovesExp[mi].Str("fromNpcId", ""), gwReb1.Moves[mi].FromNpcId);
                    Assert.AreEqual(gwMovesExp[mi].Str("toNpcId", ""), gwReb1.Moves[mi].ToNpcId);
                    Assert.AreEqual(gwMovesExp[mi].Str("toNpcPack", ""), gwReb1.Moves[mi].ToNpcPack);
                }
                AssertGwReport(gwRebExp["afterReport"], gwReb1.AfterReport);

                var gwReb2 = TacSimQuestNpcGraphModel.RebalanceGiverWorkload(gwReb1.Doc, gwCat, gwCap);
                Assert.AreEqual(gwSec.Bool("expectedRebalance2Changed", true), gwReb2.Changed);
            }

            // Visual Frontier Raider Encounter Pack Creation Wizard (engine #127)
            {
                var rewSec = fx["frontierRaiderEncounterWizard"];
                var rewCases = rewSec["cases"].AsArray();
                for (int rewIdx = 0; rewIdx < rewCases.Count; rewIdx++)
                {
                    var rewCase = rewCases[rewIdx];
                    var rewOpts = rewCase["opts"];
                    var rewExp = rewCase["expected"];
                    var rewDraft = TacSimContentWizardModel.BuildNewEncounterDraft(
                        rewOpts.Str("slug", ""),
                        rewOpts.Str("label", ""),
                        rewOpts.Str("archetype", "frontier_skirmish"),
                        rewOpts.Str("sitePortId", null),
                        rewOpts.Str("carrierUnit", null),
                        rewOpts.Str("primaryHullUnit", null),
                        rewOpts.Str("heavyHullUnit", null));
                    var rewPrev = TacSimContentWizardModel.PreviewDraftQuality(rewDraft, null);
                    var rewParsed = TacSimEncounterStudioModel.AnalyzeRaiders(rewDraft.Primary.Doc);
                    var rewAudit = TacSimEncounterStudioModel.AuditRaiders(rewDraft.Primary.Doc, null);
                    var rewCurve = TacSimEncounterStudioModel.AnalyzeRaiderCampaignCurve(rewDraft.Primary.Doc, null);
                    var rewReady = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(rewDraft.Primary.Doc, "raiders_table", null);

                    int rewTotalHulls = 0;
                    bool rewAllRamps = true;
                    for (int p = 0; p < rewParsed.Parties.Count; p++)
                    {
                        rewTotalHulls += rewParsed.Parties[p].UnitCount;
                        if (!rewParsed.Parties[p].RampValid) rewAllRamps = false;
                    }

                    Assert.AreEqual(rewExp.Str("id", ""), rewDraft.Primary.Id);
                    Assert.AreEqual(rewExp.Str("repoPath", ""), rewDraft.Primary.RepoPath);
                    Assert.AreEqual(rewExp.Str("summary", ""), rewDraft.Summary);
                    Assert.AreEqual(rewExp.Bool("previewClientAuditsClean", false), rewPrev.ClientAuditsClean);
                    Assert.AreEqual(rewExp.Int("previewOverallScore", -1), rewPrev.Rollup.OverallScore);
                    Assert.AreEqual(rewExp.Str("previewOverallGrade", ""), rewPrev.Rollup.OverallGrade);
                    Assert.AreEqual(rewExp.Str("previewSummary", ""), rewPrev.Summary);
                    Assert.AreEqual(rewExp.Int("schema", -1), rewParsed.Schema);
                    Assert.AreEqual(rewExp.Int("partyCount", -1), rewParsed.Parties.Count);
                    Assert.AreEqual(rewExp.Int("totalHulls", -1), rewTotalHulls);
                    Assert.AreEqual(rewExp.Bool("allRampsValid", false), rewAllRamps);
                    Assert.AreEqual(rewExp.Int("auditScore", -1), rewAudit.EncounterScore);
                    Assert.AreEqual(rewExp.Int("auditErrorCount", -1), rewAudit.ErrorCount);
                    Assert.AreEqual(rewExp.Int("auditWarningCount", -1), rewAudit.WarningCount);
                    Assert.AreEqual(rewExp.Int("waveCount", -1), rewCurve.WaveCount);
                    Assert.AreEqual(rewExp.Int("minBudgetScore", -1), rewCurve.MinBudgetScore);
                    Assert.AreEqual(rewExp.Int("maxBudgetScore", -1), rewCurve.MaxBudgetScore);
                    Assert.AreEqual(rewExp.Double("maxStepRatio", -1.0), rewCurve.MaxStepRatio, 0.001);
                    Assert.AreEqual(rewExp.Int("campaignCurveScore", -1), rewCurve.CampaignCurveScore);
                    Assert.AreEqual(rewExp.Str("curveGrade", ""), rewCurve.CurveGrade);
                    Assert.AreEqual(rewExp.Int("readinessScore", -1), rewReady.ReadinessScore);
                    Assert.AreEqual(rewExp.Str("readinessGrade", ""), rewReady.Grade);
                    Assert.AreEqual(rewExp.Bool("readyForRelease", false), rewReady.ReadyForRelease);
                    Assert.AreEqual(rewExp.Int("totalErrors", -1), rewReady.TotalErrors);
                    Assert.AreEqual(rewExp.Int("totalWarnings", -1), rewReady.TotalWarnings);
                }
            }

            // Executive Studio Authoring Backlog Prioritizer & Wizard Action Router (engine #128)
            {
                var abpSec = fx["authoringBacklogPrioritizer"];
                void AssertAbpPlan(JsonNode expAbp, StudioAuthoringBacklogPlan actAbp)
                {
                    Assert.AreEqual(expAbp.Int("totalItems", -1), actAbp.TotalItems);
                    Assert.AreEqual(expAbp.Int("criticalCount", -1), actAbp.CriticalCount);
                    Assert.AreEqual(expAbp.Int("highCount", -1), actAbp.HighCount);
                    Assert.AreEqual(expAbp.Int("mediumCount", -1), actAbp.MediumCount);
                    Assert.AreEqual(expAbp.Int("lowCount", -1), actAbp.LowCount);
                    Assert.AreEqual(expAbp.Int("wizardLaunchCount", -1), actAbp.WizardLaunchCount);
                    Assert.AreEqual(expAbp.Int("inspectPackCount", -1), actAbp.InspectPackCount);
                    Assert.AreEqual(expAbp.Int("autoHealCount", -1), actAbp.AutoHealCount);
                    Assert.AreEqual(expAbp.Int("estimatedTotalMinutes", -1), actAbp.EstimatedTotalMinutes);
                    Assert.AreEqual(expAbp.Int("coverageScore", -1), actAbp.CoverageScore);
                    Assert.AreEqual(expAbp.Str("coverageGrade", ""), actAbp.CoverageGrade);
                    Assert.AreEqual(expAbp.Str("nextRecommendedActionId", ""), actAbp.NextRecommendedActionId);
                    Assert.AreEqual(expAbp.Str("summary", ""), actAbp.Summary);
                    Assert.AreEqual(expAbp.Str("markdownPlan", ""), actAbp.MarkdownPlan);

                    var expItems = expAbp["items"].AsArray();
                    Assert.AreEqual(expItems.Count, actAbp.Items.Count);
                    for (int ii = 0; ii < expItems.Count; ii++)
                    {
                        var ei = expItems[ii];
                        var ai = actAbp.Items[ii];
                        Assert.AreEqual(ei.Str("id", ""), ai.Id);
                        Assert.AreEqual(ei.Str("priority", ""), ai.Priority);
                        Assert.AreEqual(ei.Int("impactScore", -1), ai.ImpactScore);
                        Assert.AreEqual(ei.Str("pillarId", ""), ai.PillarId);
                        Assert.AreEqual(ei.Str("actionKind", ""), ai.ActionKind);
                        Assert.AreEqual(ei.Str("wizardDomain", ""), ai.WizardDomain);
                        Assert.AreEqual(ei.Str("targetPackId", ""), ai.TargetPackId);
                        Assert.AreEqual(ei.Str("targetEntityId", ""), ai.TargetEntityId);
                        Assert.AreEqual(ei.Int("estimatedMinutes", -1), ai.EstimatedMinutes);
                        Assert.AreEqual(ei.Str("title", ""), ai.Title);
                        Assert.AreEqual(ei.Str("rationale", ""), ai.Rationale);
                    }
                }

                var abpGappedCat = ContentStudioCatalog.Parse(abpSec["gappedCatalog"]);
                var abpStaged = new List<StagedContentFile>
                {
                    new StagedContentFile
                    {
                        Id = "region.test_belt",
                        RepoPath = "atlas/region.test_belt.json",
                        BaselinePrettyJson = "",
                        CurrentDoc = abpSec["gappedStagedRegionDoc"],
                        IsChecked = true,
                        Digest = "r1",
                    },
                };
                var abpActGapped = TacSimStudioHealthDashboardModel.BuildAuthoringBacklogPlan(abpGappedCat, abpStaged);
                AssertAbpPlan(abpSec["expectedGapped"], abpActGapped);

                var abpCompleteCat = ContentStudioCatalog.Parse(abpSec["completeCatalog"]);
                var abpActComplete = TacSimStudioHealthDashboardModel.BuildAuthoringBacklogPlan(abpCompleteCat, new List<StagedContentFile>());
                AssertAbpPlan(abpSec["expectedComplete"], abpActComplete);
            }

            // Cross-Pack Global Dependency Blast-Radius Risk Scorer & PR Impact Matrix (engine #129)
            {
                var brsSec = fx["packBlastRadiusRiskScorer"];
                List<StagedContentFile> ParseBrsFiles(JsonNode arrNode)
                {
                    var list = new List<StagedContentFile>();
                    var arr = arrNode.AsArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        var f = arr[i];
                        var lvNode = f["latchedVersion"];
                        int? lv = (lvNode != null && (lvNode.Kind == JsonKind.Int || lvNode.Kind == JsonKind.Float))
                            ? (int?)lvNode.AsInt()
                            : null;
                        list.Add(new StagedContentFile
                        {
                            Id = f.Str("id", ""),
                            RepoPath = f.Str("repoPath", ""),
                            LatchedVersion = lv,
                            CurrentDoc = f["currentDoc"],
                        });
                    }
                    return list;
                }
                List<StudioPackSummary> ParseBrsCatalog(JsonNode arrNode)
                {
                    var list = new List<StudioPackSummary>();
                    if (arrNode == null || !arrNode.IsArray) return list;
                    var arr = arrNode.AsArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        var c = arr[i];
                        var lvNode = c["latched_version"];
                        int? lv = (lvNode != null && (lvNode.Kind == JsonKind.Int || lvNode.Kind == JsonKind.Float))
                            ? (int?)lvNode.AsInt()
                            : null;
                        list.Add(new StudioPackSummary
                        {
                            Id = c.Str("id", ""),
                            RepoPath = c.Str("repo_path", ""),
                            Version = c.Int("version", 1),
                            LatchedVersion = lv,
                        });
                    }
                    return list;
                }
                void AssertBrsReport(JsonNode expBrs, TacSimPackDependencyDagModel.StudioWorkspaceBlastRadiusReport actBrs)
                {
                    Assert.AreEqual(expBrs.Int("stagedPackCount", -1), actBrs.StagedPackCount);
                    Assert.AreEqual(expBrs.Int("systemicCount", -1), actBrs.SystemicCount);
                    Assert.AreEqual(expBrs.Int("regionalCount", -1), actBrs.RegionalCount);
                    Assert.AreEqual(expBrs.Int("localCount", -1), actBrs.LocalCount);
                    Assert.AreEqual(expBrs.Int("isolatedCount", -1), actBrs.IsolatedCount);
                    Assert.AreEqual(expBrs.Int("maxCascadeDepth", -1), actBrs.MaxCascadeDepth);
                    Assert.AreEqual(expBrs.Int("maxBlastRadiusCount", -1), actBrs.MaxBlastRadiusCount);
                    Assert.AreEqual(expBrs.Int("latchedImpactedCount", -1), actBrs.LatchedImpactedCount);
                    Assert.AreEqual(expBrs.Str("highestRiskPackId", ""), actBrs.HighestRiskPackId);
                    Assert.AreEqual(expBrs.Int("overallRiskScore", -1), actBrs.OverallRiskScore);
                    Assert.AreEqual(expBrs.Str("overallRiskTier", ""), actBrs.OverallRiskTier);
                    Assert.AreEqual(expBrs.Str("summary", ""), actBrs.Summary);
                    Assert.AreEqual(expBrs.Str("markdownMatrix", ""), actBrs.MarkdownMatrix);

                    var expRows = expBrs["rows"].AsArray();
                    Assert.AreEqual(expRows.Count, actBrs.Rows.Count);
                    for (int ri = 0; ri < expRows.Count; ri++)
                    {
                        var er = expRows[ri];
                        var ar = actBrs.Rows[ri];
                        Assert.AreEqual(er.Str("packId", ""), ar.PackId);
                        Assert.AreEqual(er.Str("repoPath", ""), ar.RepoPath);
                        Assert.AreEqual(er.Bool("latched", false), ar.Latched);
                        Assert.AreEqual(er.Bool("inCycle", false), ar.InCycle);
                        Assert.AreEqual(er.Int("directDependentCount", -1), ar.DirectDependentCount);
                        Assert.AreEqual(er.Int("transitiveDependentCount", -1), ar.TransitiveDependentCount);
                        Assert.AreEqual(er.Int("latchedDependentCount", -1), ar.LatchedDependentCount);
                        Assert.AreEqual(er.Int("cascadeDepth", -1), ar.CascadeDepth);
                        Assert.AreEqual(er.Int("driftedIncomingCount", -1), ar.DriftedIncomingCount);
                        Assert.AreEqual(er.Int("riskScore", -1), ar.RiskScore);
                        Assert.AreEqual(er.Str("riskTier", ""), ar.RiskTier);
                        var expDown = er["downstreamPackIds"].AsArray();
                        Assert.AreEqual(expDown.Count, ar.DownstreamPackIds.Count);
                        for (int di = 0; di < expDown.Count; di++)
                            Assert.AreEqual(expDown[di].AsString(""), ar.DownstreamPackIds[di]);
                    }
                }

                AssertBrsReport(
                    brsSec["expectedCascade"],
                    TacSimPackDependencyDagModel.AnalyzeWorkspaceBlastRadius(
                        ParseBrsFiles(brsSec["cascadeFiles"]),
                        ParseBrsCatalog(brsSec["cascadeCatalog"])));
                AssertBrsReport(
                    brsSec["expectedIsolated"],
                    TacSimPackDependencyDagModel.AnalyzeWorkspaceBlastRadius(
                        ParseBrsFiles(brsSec["isolatedFiles"]),
                        null));
            }

            // Catalog-Wide Unit Look & Sprite-Sheet Coverage Matrix & Auto-Scaffold Planner (engine #130)
            {
                var clcSec = fx["catalogLookCoveragePlanner"];
                void AssertClcReport(JsonNode expClc, StudioCatalogLookCoverageReport actClc)
                {
                    Assert.AreEqual(expClc.Int("groundUnitCount", -1), actClc.GroundUnitCount);
                    Assert.AreEqual(expClc.Int("coveredGroundUnitCount", -1), actClc.CoveredGroundUnitCount);
                    Assert.AreEqual(expClc.Int("uncoveredGroundUnitCount", -1), actClc.UncoveredGroundUnitCount);
                    Assert.AreEqual(expClc.Int("coveragePct", -1), actClc.CoveragePct);
                    Assert.AreEqual(expClc.Int("totalLookCount", -1), actClc.TotalLookCount);
                    Assert.AreEqual(expClc.Int("spritesLookCount", -1), actClc.SpritesLookCount);
                    Assert.AreEqual(expClc.Int("modelLookCount", -1), actClc.ModelLookCount);
                    Assert.AreEqual(expClc.Int("dollReadyLookCount", -1), actClc.DollReadyLookCount);
                    Assert.AreEqual(expClc.Int("conflictUnitCount", -1), actClc.ConflictUnitCount);
                    Assert.AreEqual(expClc.Int("errorCount", -1), actClc.ErrorCount);
                    Assert.AreEqual(expClc.Int("warnCount", -1), actClc.WarnCount);
                    Assert.AreEqual(expClc.Int("readinessScore", -1), actClc.ReadinessScore);
                    Assert.AreEqual(expClc.Str("grade", ""), actClc.Grade);
                    Assert.AreEqual(expClc.Bool("readyForRelease", false), actClc.ReadyForRelease);
                    Assert.AreEqual(expClc.Str("summary", ""), actClc.Summary);
                    Assert.AreEqual(expClc.Str("markdownMatrix", ""), actClc.MarkdownMatrix);

                    var expScaf = expClc["scaffoldTargets"].AsArray();
                    Assert.AreEqual(expScaf.Count, actClc.ScaffoldTargets.Count);
                    for (int si = 0; si < expScaf.Count; si++)
                    {
                        var es = expScaf[si];
                        var ascf = actClc.ScaffoldTargets[si];
                        Assert.AreEqual(es.Str("unitId", ""), ascf.UnitId);
                        Assert.AreEqual(es.Str("slug", ""), ascf.Slug);
                        Assert.AreEqual(es.Str("label", ""), ascf.Label);
                        Assert.AreEqual(es.Str("shortCode", ""), ascf.ShortCode);
                        Assert.AreEqual(es.Str("spriteKind", ""), ascf.SpriteKind);
                        Assert.AreEqual(es.Str("recommendedDollView", ""), ascf.RecommendedDollView);
                    }

                    var expFinds = expClc["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actClc.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        var ef = expFinds[fi];
                        var af = actClc.Findings[fi];
                        Assert.AreEqual(ef.Str("severity", ""), af.Severity);
                        Assert.AreEqual(ef.Str("code", ""), af.Code);
                        Assert.AreEqual(ef.Str("targetId", ""), af.TargetId);
                        Assert.AreEqual(ef.Str("message", ""), af.Message);
                    }
                }

                AssertClcReport(
                    clcSec["expectedHealthy"],
                    TacSimLookStudioModel.AuditCatalogLookCoverage(ContentStudioCatalog.Parse(clcSec["healthyCatalog"])));
                AssertClcReport(
                    clcSec["expectedGapped"],
                    TacSimLookStudioModel.AuditCatalogLookCoverage(ContentStudioCatalog.Parse(clcSec["gappedCatalog"])));
            }

            // Multi-Hull Fleet Trade-Route Convoy Assignment & Profitability Matrix (engine #131)
            {
                var fcmSec = fx["fleetTradeAssignmentMatrix"];
                var fcmGoods = new List<StudioGoodEntry>();
                var fcmGoodsArr = fcmSec["goods"].AsArray();
                for (int gi = 0; gi < fcmGoodsArr.Count; gi++)
                {
                    var gn = fcmGoodsArr[gi];
                    var ge = new StudioGoodEntry
                    {
                        Id = gn.Str("id", ""),
                        Label = gn.Str("label", ""),
                        Stowage = gn.Str("stowage", ""),
                    };
                    var mObj = gn["measures"];
                    if (mObj != null && mObj.IsObject)
                    {
                        foreach (var kv in mObj.AsObject())
                            ge.Measures[kv.Key] = kv.Value.AsDouble(0.0);
                    }
                    fcmGoods.Add(ge);
                }

                void AssertFcmMatrix(JsonNode expFcm, StudioFleetTradeAssignmentMatrix actFcm)
                {
                    Assert.AreEqual(expFcm.Int("holdFillPct", -1), actFcm.HoldFillPct);
                    Assert.AreEqual(expFcm.Double("fuelCostMultiplier", -1.0), actFcm.FuelCostMultiplier, 0.001);
                    Assert.AreEqual(expFcm.Int("totalAssignedLegs", -1), actFcm.TotalAssignedLegs);
                    Assert.AreEqual(expFcm.Int("activeHullCount", -1), actFcm.ActiveHullCount);
                    Assert.AreEqual(expFcm.Str("dominantHullId", ""), actFcm.DominantHullId);
                    Assert.AreEqual(expFcm.Int("dominantHullSharePct", -1), actFcm.DominantHullSharePct);
                    Assert.AreEqual(expFcm.Int("combinedConvoyDailyNetCr", -1), actFcm.CombinedConvoyDailyNetCr);
                    Assert.AreEqual(expFcm.Int("hullDiversityScore", -1), actFcm.HullDiversityScore);
                    Assert.AreEqual(expFcm.Str("grade", ""), actFcm.Grade);
                    Assert.AreEqual(expFcm.Str("summary", ""), actFcm.Summary);
                    Assert.AreEqual(expFcm.Str("markdownMatrix", ""), actFcm.MarkdownMatrix);

                    var expObs = expFcm["obsoleteHullIds"].AsArray();
                    Assert.AreEqual(expObs.Count, actFcm.ObsoleteHullIds.Count);
                    for (int oi = 0; oi < expObs.Count; oi++)
                        Assert.AreEqual(expObs[oi].AsString(""), actFcm.ObsoleteHullIds[oi]);

                    var expRows = expFcm["hullRows"].AsArray();
                    Assert.AreEqual(expRows.Count, actFcm.HullRows.Count);
                    for (int ri = 0; ri < expRows.Count; ri++)
                    {
                        var er = expRows[ri];
                        var ar = actFcm.HullRows[ri];
                        Assert.AreEqual(er.Str("hullId", ""), ar.HullId);
                        Assert.AreEqual(er.Str("hullLabel", ""), ar.HullLabel);
                        Assert.AreEqual(er.Int("profitableLegCount", -1), ar.ProfitableLegCount);
                        Assert.AreEqual(er.Int("incompatibleLegCount", -1), ar.IncompatibleLegCount);
                        Assert.AreEqual(er.Int("medianNetPerDayCr", -1), ar.MedianNetPerDayCr);
                        Assert.AreEqual(er.Str("bestLegGoodId", ""), ar.BestLegGoodId);
                        Assert.AreEqual(er.Int("bestLegNetPerDayCr", -1), ar.BestLegNetPerDayCr);
                        Assert.AreEqual(er.Int("bestLegRiskAdjPerDayCr", -1), ar.BestLegRiskAdjPerDayCr);
                        Assert.AreEqual(er.Int("bestLoopNetPerDayCr", -1), ar.BestLoopNetPerDayCr);
                        Assert.AreEqual(er.Int("wonLegCount", -1), ar.WonLegCount);
                        Assert.AreEqual(er.Bool("obsolete", false), ar.Obsolete);
                    }

                    var expAsgn = expFcm["assignments"].AsArray();
                    Assert.AreEqual(expAsgn.Count, actFcm.Assignments.Count);
                    for (int ai = 0; ai < expAsgn.Count; ai++)
                    {
                        var ea = expAsgn[ai];
                        var aa = actFcm.Assignments[ai];
                        Assert.AreEqual(ea.Str("goodId", ""), aa.GoodId);
                        Assert.AreEqual(ea.Str("buyPortId", ""), aa.BuyPortId);
                        Assert.AreEqual(ea.Str("sellPortId", ""), aa.SellPortId);
                        Assert.AreEqual(ea.Str("recommendedHullId", ""), aa.RecommendedHullId);
                        Assert.AreEqual(ea.Int("bestRiskAdjPerDayCr", -1), aa.BestRiskAdjPerDayCr);
                        Assert.AreEqual(ea.Int("bestNetPerDayCr", -1), aa.BestNetPerDayCr);
                        Assert.AreEqual(ea.Str("runnerUpHullId", ""), aa.RunnerUpHullId);
                        Assert.AreEqual(ea.Int("advantagePct", -1), aa.AdvantagePct);
                    }
                }

                AssertFcmMatrix(
                    fcmSec["expectedDiverse"],
                    TacSimCorridorVoyageModel.BuildFleetTradeAssignmentMatrix(fcmSec["diverseDoc"], fcmGoods));
                AssertFcmMatrix(
                    fcmSec["expectedNarrow"],
                    TacSimCorridorVoyageModel.BuildFleetTradeAssignmentMatrix(fcmSec["narrowDoc"], fcmGoods, 80, 1.25));
            }

            // Variant Family Batch Cloner & Multi-Tier Spec Generator (engine #132)
            {
                var vfbSec = fx["variantFamilyBatchCloner"];
                void AssertVfbBatch(JsonNode expVfb, StudioVariantFamilyBatchResult actVfb)
                {
                    Assert.AreEqual(expVfb.Str("sourceId", ""), actVfb.SourceId);
                    Assert.AreEqual(expVfb.Str("sourceRepoPath", ""), actVfb.SourceRepoPath);
                    Assert.AreEqual(expVfb.Int("requestedCount", -1), actVfb.RequestedCount);
                    Assert.AreEqual(expVfb.Int("readyCount", -1), actVfb.ReadyCount);
                    Assert.AreEqual(expVfb.Int("blockedCount", -1), actVfb.BlockedCount);
                    Assert.AreEqual(expVfb.Int("duplicateTargetCount", -1), actVfb.DuplicateTargetCount);
                    Assert.AreEqual(expVfb.Int("totalFixesApplied", -1), actVfb.TotalFixesApplied);
                    Assert.AreEqual(expVfb.Int("lowestIntegrityScore", -1), actVfb.LowestIntegrityScore);
                    Assert.AreEqual(expVfb.Int("averageIntegrityScore", -1), actVfb.AverageIntegrityScore);
                    Assert.AreEqual(expVfb.Str("batchGrade", ""), actVfb.BatchGrade);
                    Assert.AreEqual(expVfb.Bool("allReadyToStage", false), actVfb.AllReadyToStage);
                    Assert.AreEqual(expVfb.Str("combinedPrimaryId", ""), actVfb.CombinedWizardResult != null ? actVfb.CombinedWizardResult.Primary.Id : "");
                    var expComp = expVfb["combinedCompanionIds"].AsArray();
                    int actCompCnt = actVfb.CombinedWizardResult != null ? actVfb.CombinedWizardResult.Companions.Count : 0;
                    Assert.AreEqual(expComp.Count, actCompCnt);
                    for (int ci = 0; ci < expComp.Count; ci++)
                        Assert.AreEqual(expComp[ci].AsString(""), actVfb.CombinedWizardResult.Companions[ci].Id);
                    Assert.AreEqual(expVfb.Str("summary", ""), actVfb.Summary);
                    Assert.AreEqual(expVfb.Str("markdownSummary", ""), actVfb.MarkdownSummary);

                    var expVars = expVfb["variants"].AsArray();
                    Assert.AreEqual(expVars.Count, actVfb.Variants.Count);
                    for (int vi = 0; vi < expVars.Count; vi++)
                    {
                        var ev = expVars[vi];
                        var av = actVfb.Variants[vi];
                        Assert.AreEqual(ev.Str("slug", ""), av.Slug);
                        Assert.AreEqual(ev.Str("label", ""), av.Label);
                        Assert.AreEqual(ev.Str("targetId", ""), av.TargetId);
                        Assert.AreEqual(ev.Str("targetRepoPath", ""), av.TargetRepoPath);
                        Assert.AreEqual(ev.Bool("duplicateInBatch", false), av.DuplicateInBatch);
                        Assert.AreEqual(ev.Bool("packIdCollision", false), av.PackIdCollision);
                        Assert.AreEqual(ev.Bool("readyToStage", false), av.ReadyToStage);
                        Assert.AreEqual(ev.Int("integrityScore", -1), av.IntegrityScore);
                        Assert.AreEqual(ev.Str("grade", ""), av.Grade);
                        Assert.AreEqual(ev.Int("totalFixes", -1), av.TotalFixes);
                        Assert.AreEqual(ev.Int("errorCount", -1), av.ErrorCount);
                        Assert.AreEqual(ev.Int("warningCount", -1), av.WarningCount);
                        Assert.AreEqual(ev.Str("summary", ""), av.Summary);
                    }
                }

                var vfbClean = TacSimPackClonerModel.CloneVariantFamilyBatch(
                    vfbSec["sourceRegionDoc"],
                    "region.old_crater",
                    "atlas/region.old_crater.json",
                    TacSimPackClonerModel.ParseVariantFamilySpecs(vfbSec.Str("cleanCsv", "")),
                    null,
                    null);
                AssertVfbBatch(vfbSec["expectedClean"], vfbClean);

                var vfbDup = TacSimPackClonerModel.CloneVariantFamilyBatch(
                    vfbSec["sourceRegionDoc"],
                    "region.old_crater",
                    "atlas/region.old_crater.json",
                    TacSimPackClonerModel.ParseVariantFamilySpecs(vfbSec.Str("dupCsv", "")),
                    null,
                    new List<StagedContentFile>
                    {
                        new StagedContentFile { Id = "region.vesta_ridge", RepoPath = "atlas/region.vesta_ridge.json" },
                    });
                AssertVfbBatch(vfbSec["expectedDupAndCollision"], vfbDup);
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
                    Assert.AreEqual(expCsa.Str("overallGrade", ""), actCsa.OverallGrade);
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
                        Assert.AreEqual(er.Str("grade", ""), ar.Grade);
                        Assert.AreEqual(er.Str("tier", ""), ar.Tier);
                        Assert.AreEqual(er.Str("priorityAction", ""), ar.PriorityAction);
                    }
                }

                var csaMixedCat = ContentStudioCatalog.Parse(csaSec["mixedCatalog"]);
                AssertCsaBenchmark(csaSec["expectedMixed"], TacSimStationDetailAuditModel.AuditCatalogAtmosphere(csaMixedCat));
                AssertCsaBenchmark(csaSec["expectedEmpty"], TacSimStationDetailAuditModel.AuditCatalogAtmosphere(ContentStudioCatalog.Empty()));
            }

            // Release Dossier Revision Diff & Cross-Branch Change-Impact Comparator (engine #134)
            {
                var rddSec = fx["releaseDossierDiffComparator"];
                void AssertRddStringList(JsonNode expArr, List<string> actList)
                {
                    var arr = expArr.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int i = 0; i < arr.Count; i++)
                        Assert.AreEqual(arr[i].AsString(""), actList[i]);
                }
                void AssertRddDiff(JsonNode expRdd, StudioReleaseDossierDiffReport actRdd)
                {
                    Assert.AreEqual(expRdd.Str("baselineTitle", ""), actRdd.BaselineTitle);
                    Assert.AreEqual(expRdd.Str("candidateTitle", ""), actRdd.CandidateTitle);
                    Assert.AreEqual(expRdd.Str("verdictBefore", ""), actRdd.VerdictBefore);
                    Assert.AreEqual(expRdd.Str("verdictAfter", ""), actRdd.VerdictAfter);
                    Assert.AreEqual(expRdd.Str("verdictTransition", ""), actRdd.VerdictTransition);
                    Assert.AreEqual(expRdd.Int("scoreBefore", -1), actRdd.ScoreBefore);
                    Assert.AreEqual(expRdd.Int("scoreAfter", -1), actRdd.ScoreAfter);
                    Assert.AreEqual(expRdd.Int("scoreDelta", -999), actRdd.ScoreDelta);
                    Assert.AreEqual(expRdd.Str("gradeBefore", ""), actRdd.GradeBefore);
                    Assert.AreEqual(expRdd.Str("gradeAfter", ""), actRdd.GradeAfter);
                    Assert.AreEqual(expRdd.Int("bytesBefore", -1), actRdd.BytesBefore);
                    Assert.AreEqual(expRdd.Int("bytesAfter", -1), actRdd.BytesAfter);
                    Assert.AreEqual(expRdd.Int("bytesDelta", -999), actRdd.BytesDelta);
                    Assert.AreEqual(expRdd.Int("qualityErrorsDelta", -999), actRdd.QualityErrorsDelta);
                    Assert.AreEqual(expRdd.Int("qualityWarningsDelta", -999), actRdd.QualityWarningsDelta);
                    Assert.AreEqual(expRdd.Int("brokenLinksDelta", -999), actRdd.BrokenLinksDelta);
                    Assert.AreEqual(expRdd.Int("addedFilesCount", -1), actRdd.AddedFilesCount);
                    Assert.AreEqual(expRdd.Int("modifiedFilesCount", -1), actRdd.ModifiedFilesCount);
                    Assert.AreEqual(expRdd.Int("removedFilesCount", -1), actRdd.RemovedFilesCount);
                    Assert.AreEqual(expRdd.Int("unchangedFilesCount", -1), actRdd.UnchangedFilesCount);
                    AssertRddStringList(expRdd["resolvedBlockers"], actRdd.ResolvedBlockers);
                    AssertRddStringList(expRdd["introducedBlockers"], actRdd.IntroducedBlockers);
                    AssertRddStringList(expRdd["persistingBlockers"], actRdd.PersistingBlockers);
                    Assert.AreEqual(expRdd.Bool("hasChanges", false), actRdd.HasChanges);
                    Assert.AreEqual(expRdd.Str("revisionVerdict", ""), actRdd.RevisionVerdict);
                    Assert.AreEqual(expRdd.Str("summary", ""), actRdd.Summary);
                    Assert.AreEqual(expRdd.Str("markdownChangelog", ""), actRdd.MarkdownChangelog);

                    var expFc = expRdd["fileChanges"].AsArray();
                    Assert.AreEqual(expFc.Count, actRdd.FileChanges.Count);
                    for (int fi = 0; fi < expFc.Count; fi++)
                    {
                        var ef = expFc[fi];
                        var af = actRdd.FileChanges[fi];
                        Assert.AreEqual(ef.Str("path", ""), af.Path);
                        Assert.AreEqual(ef.Str("status", ""), af.Status);
                        Assert.AreEqual(ef.Int("bytesBefore", -1), af.BytesBefore);
                        Assert.AreEqual(ef.Int("bytesAfter", -1), af.BytesAfter);
                        Assert.AreEqual(ef.Int("bytesDelta", -999), af.BytesDelta);
                        Assert.AreEqual(ef.Str("fnv1a32Before", ""), af.Fnv1a32Before);
                        Assert.AreEqual(ef.Str("fnv1a32After", ""), af.Fnv1a32After);
                        Assert.AreEqual(ef.Bool("isHistoricalSnapshot", false), af.IsHistoricalSnapshot);
                    }
                }

                var rddBaseSnap = TacSimReleaseDossierModel.ParseReleaseDossierManifest(rddSec["baselineManifest"].ToJson());
                var rddCandSnap = TacSimReleaseDossierModel.ParseReleaseDossierManifest(rddSec["candidateManifest"].ToJson());
                var rddRegrSnap = TacSimReleaseDossierModel.ParseReleaseDossierManifest(rddSec["regressedManifest"].ToJson());
                Assert.IsNotNull(rddBaseSnap);
                Assert.IsNotNull(rddCandSnap);
                Assert.IsNotNull(rddRegrSnap);
                AssertRddDiff(rddSec["expectedPromoted"], TacSimReleaseDossierModel.CompareReleaseDossiers(rddBaseSnap, rddCandSnap));
                AssertRddDiff(rddSec["expectedRegressed"], TacSimReleaseDossierModel.CompareReleaseDossiers(rddCandSnap, rddRegrSnap));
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
                    Assert.AreEqual(expCcc.Str("grade", ""), actCcc.Grade);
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

            // Visual Standalone Cast Pack Creation Wizard (engine #136)
            {
                var cpwSec = fx["castPackCreationWizard"];
                var cpwCases = cpwSec["cases"].AsArray();
                for (int ci = 0; ci < cpwCases.Count; ci++)
                {
                    var tc = cpwCases[ci];
                    var exp = tc["expected"];
                    var draft = TacSimContentWizardModel.BuildNewCastPackDraft(
                        tc.Str("slug", ""),
                        tc.Str("label", ""),
                        tc.Str("archetype", "station_operations"),
                        tc.Str("stationPackId", ""),
                        tc.Str("primaryRoom", ""),
                        tc.Str("secondaryRoom", ""));
                    Assert.AreEqual(exp.Str("packId", ""), draft.Primary.Id);
                    Assert.AreEqual(exp.Str("repoPath", ""), draft.Primary.RepoPath);
                    Assert.AreEqual(exp.Str("summary", ""), draft.Summary);

                    var gate = TacSimCastPackAuditModel.AnalyzeReleaseGate(draft.Primary.Doc, null);
                    Assert.AreEqual(exp.Int("npcCount", -1), gate.NpcCount);
                    Assert.AreEqual(exp.Int("lorePoolCount", -1), gate.LorePoolCount);
                    Assert.AreEqual(exp.Str("releaseGrade", ""), gate.Grade);
                    Assert.AreEqual(exp.Int("releaseScore", -1), gate.ReadinessScore);
                    Assert.AreEqual(exp.Int("errorCount", -1), gate.ErrorCount);
                    Assert.AreEqual(exp.Int("warningCount", -1), gate.WarningCount);
                    Assert.AreEqual(exp.Str("loreTag", ""), gate.Audit.LoreCoverage[0].Tag);

                    var actNpcIds = new List<string>();
                    foreach (var kv in draft.Primary.Doc["entries"].AsObject())
                    {
                        if (kv.Key.StartsWith("npc.", StringComparison.Ordinal))
                            actNpcIds.Add(kv.Key);
                    }
                    actNpcIds.Sort(StringComparer.Ordinal);
                    var expNpcIds = exp["npcEntryIds"].AsArray();
                    Assert.AreEqual(expNpcIds.Count, actNpcIds.Count);
                    for (int ni = 0; ni < expNpcIds.Count; ni++)
                        Assert.AreEqual(expNpcIds[ni].AsString(""), actNpcIds[ni]);

                    var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                    Assert.AreEqual(exp.Str("previewGrade", ""), prev.Rollup.OverallGrade);
                    Assert.AreEqual(exp.Int("previewScore", -1), prev.Rollup.OverallScore);
                    Assert.AreEqual(exp.Bool("clientAuditsClean", false), prev.ClientAuditsClean);
                }
            }

            // Multi-Range Counter-Pick & Optimal Engagement Band Matrix (engine #137)
            {
                var cpmSec = fx["unitCounterPickMatrix"];
                void AssertCpmReport(JsonNode expCpm, TacSimCombatDuelModel.StudioUnitCounterPickMatrixReport actCpm)
                {
                    Assert.AreEqual(expCpm.Str("targetFacet", ""), actCpm.TargetFacet);
                    var expRanges = expCpm["rangesTested"].AsArray();
                    Assert.AreEqual(expRanges.Count, actCpm.RangesTested.Count);
                    for (int ri = 0; ri < expRanges.Count; ri++)
                        Assert.AreEqual(expRanges[ri].AsInt(-1), actCpm.RangesTested[ri]);
                    Assert.AreEqual(expCpm.Int("totalOpponents", -1), actCpm.TotalOpponents);
                    Assert.AreEqual(expCpm.Int("hardCounterCount", -1), actCpm.HardCounterCount);
                    Assert.AreEqual(expCpm.Int("favorableCount", -1), actCpm.FavorableCount);
                    Assert.AreEqual(expCpm.Int("contestedCount", -1), actCpm.ContestedCount);
                    Assert.AreEqual(expCpm.Int("hardCounteredCount", -1), actCpm.HardCounteredCount);
                    Assert.AreEqual(expCpm.Int("bandWinRatePct", -1), actCpm.BandWinRatePct);
                    Assert.AreEqual(expCpm.Int("preferredRangeM", -1), actCpm.PreferredRangeM);
                    Assert.AreEqual(expCpm.Str("bestMatchupId", ""), actCpm.BestMatchupId);
                    Assert.AreEqual(expCpm.Str("worstCounterId", ""), actCpm.WorstCounterId);
                    Assert.AreEqual(expCpm.Str("tacticalProfile", ""), actCpm.TacticalProfile);
                    Assert.AreEqual(expCpm.Str("summary", ""), actCpm.Summary);
                    Assert.AreEqual(expCpm.Str("markdown", ""), actCpm.Markdown);

                    var expRows = expCpm["rows"].AsArray();
                    Assert.AreEqual(expRows.Count, actCpm.Rows.Count);
                    for (int i = 0; i < expRows.Count; i++)
                    {
                        var er = expRows[i];
                        var ar = actCpm.Rows[i];
                        Assert.AreEqual(er.Str("opponentId", ""), ar.OpponentId);
                        Assert.AreEqual(er.Str("opponentLabel", ""), ar.OpponentLabel);
                        Assert.AreEqual(er.Int("winRangesCount", -1), ar.WinRangesCount);
                        Assert.AreEqual(er.Int("drawRangesCount", -1), ar.DrawRangesCount);
                        Assert.AreEqual(er.Int("lossRangesCount", -1), ar.LossRangesCount);
                        Assert.AreEqual(er.Int("engagedRangesCount", -1), ar.EngagedRangesCount);
                        Assert.AreEqual(er.Int("bestRangeM", -1), ar.BestRangeM);
                        Assert.AreEqual(er.Str("bestOutcome", ""), ar.BestOutcome);
                        if (er["bestAttackerTtkS"].IsNull) Assert.IsFalse(ar.BestAttackerTtkS.HasValue);
                        else Assert.AreEqual(er.Double("bestAttackerTtkS", -1), ar.BestAttackerTtkS.Value, 1e-6);
                        if (er["bestOpponentTtkS"].IsNull) Assert.IsFalse(ar.BestOpponentTtkS.HasValue);
                        else Assert.AreEqual(er.Double("bestOpponentTtkS", -1), ar.BestOpponentTtkS.Value, 1e-6);
                        if (er["bestTtkDeltaS"].IsNull) Assert.IsFalse(ar.BestTtkDeltaS.HasValue);
                        else Assert.AreEqual(er.Double("bestTtkDeltaS", -1), ar.BestTtkDeltaS.Value, 1e-6);
                        Assert.AreEqual(er.Str("counterVerdict", ""), ar.CounterVerdict);
                        Assert.AreEqual(er.Str("tacticalAdvice", ""), ar.TacticalAdvice);
                    }
                }

                AssertCpmReport(
                    cpmSec["expectedLineTankFront"],
                    TacSimCombatDuelModel.BuildUnitCounterPickMatrix(
                        TacSimCombatDuelModel.BuildBenchmarkOpponentModel("line_tank"), "front"));
                AssertCpmReport(
                    cpmSec["expectedDrayFront"],
                    TacSimCombatDuelModel.BuildUnitCounterPickMatrix(
                        TacSimCombatDuelModel.BuildBenchmarkOpponentModel("dray"), "front"));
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
                    Assert.AreEqual(expGed.Str("diversityGrade", ""), actGed.DiversityGrade);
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

            // Visual Region Biome & Locality Creation Wizard (engine #139)
            {
                var rbwSec = fx["regionBiomeCreationWizard"];
                var rbwCases = rbwSec["cases"].AsArray();
                for (int ci = 0; ci < rbwCases.Count; ci++)
                {
                    var tc = rbwCases[ci];
                    var exp = tc["expected"];
                    var draft = TacSimContentWizardModel.BuildNewRegionBiomeDraft(
                        tc.Str("slug", ""),
                        tc.Str("label", ""),
                        tc.Str("archetype", "regolith_crater_basin"),
                        tc.Str("body", ""),
                        tc.Int("groundResolutionCm", 1000));
                    Assert.AreEqual(exp.Str("packId", ""), draft.Primary.Id);
                    Assert.AreEqual(exp.Str("repoPath", ""), draft.Primary.RepoPath);
                    Assert.AreEqual(exp.Str("summary", ""), draft.Summary);

                    var ready = TacSimRegionBiomeAuditModel.AnalyzeReadiness(draft.Primary.Doc);
                    Assert.AreEqual(exp.Int("regionCount", -1), ready.RegionCount);
                    Assert.AreEqual(exp.Int("localityCount", -1), ready.LocalityCount);
                    Assert.AreEqual(exp.Double("totalAreaKm2", -1), ready.TotalAreaKm2, 1e-6);
                    Assert.AreEqual(exp.Int("bannedTermCount", -1), ready.BannedTermCount);
                    Assert.AreEqual(exp.Bool("has2350ThemeGuardrails", false), ready.Has2350ThemeGuardrails);
                    Assert.AreEqual(exp.Int("readinessScore", -1), ready.ReadinessScore);
                    Assert.AreEqual(exp.Str("grade", ""), ready.Grade);
                    Assert.AreEqual(exp.Bool("readyForRelease", false), ready.ReadyForRelease);
                    Assert.AreEqual(exp.Int("errorCount", -1), ready.ErrorCount);
                    Assert.AreEqual(exp.Int("warningCount", -1), ready.WarningCount);

                    var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                    Assert.AreEqual(exp.Str("previewGrade", ""), prev.Rollup.OverallGrade);
                    Assert.AreEqual(exp.Int("previewScore", -1), prev.Rollup.OverallScore);
                    Assert.AreEqual(exp.Bool("clientAuditsClean", false), prev.ClientAuditsClean);
                }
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
                    Assert.AreEqual(expCqc.Str("grade", ""), actCqc.Grade);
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
                    Assert.AreEqual(expSml.Str("grade", ""), actSml.Grade);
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

            // Fleet-Wide Mind Doctrine Suite Compatibility & ABI Coverage Matrix (engine #142)
            {
                var mfmSec = fx["mindDoctrineFleetMatrix"];
                List<TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput> ParseMfmBundles(JsonNode arrNode)
                {
                    var list = new List<TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput>();
                    var arr = arrNode.AsArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        var bn = arr[i];
                        list.Add(new TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput
                        {
                            Id = bn.Str("id", ""),
                            ManifestDoc = bn["manifestDoc"].IsObject ? bn["manifestDoc"] : null,
                            EnvelopeDoc = bn["envelopeDoc"].IsObject ? bn["envelopeDoc"] : null,
                            EnvelopeRawText = bn["envelopeRawText"].AsString(null),
                            ScriptSource = bn["scriptSource"].AsString(null),
                        });
                    }
                    return list;
                }

                void AssertMfmReport(JsonNode expMfm, TacSimMindEnvelopeModel.StudioMindDoctrineFleetMatrixReport actMfm)
                {
                    Assert.AreEqual(expMfm.Str("canonicalAbi", ""), actMfm.CanonicalAbi);
                    Assert.AreEqual(expMfm.Int("totalDoctrines", -1), actMfm.TotalDoctrines);
                    Assert.AreEqual(expMfm.Int("completeTriadCount", -1), actMfm.CompleteTriadCount);
                    Assert.AreEqual(expMfm.Int("abiAlignedCount", -1), actMfm.AbiAlignedCount);
                    Assert.AreEqual(expMfm.Int("abiDriftedCount", -1), actMfm.AbiDriftedCount);
                    Assert.AreEqual(expMfm.Int("readyDoctrineCount", -1), actMfm.ReadyDoctrineCount);
                    Assert.AreEqual(expMfm.Int("coveredClassCount", -1), actMfm.CoveredClassCount);
                    var expMissing = expMfm["missingClasses"].AsArray();
                    Assert.AreEqual(expMissing.Count, actMfm.MissingClasses.Count);
                    for (int mi = 0; mi < expMissing.Count; mi++)
                        Assert.AreEqual(expMissing[mi].AsString(""), actMfm.MissingClasses[mi]);
                    Assert.AreEqual(expMfm.Int("avgReadinessScore", -1), actMfm.AvgReadinessScore);
                    Assert.AreEqual(expMfm.Int("errorCount", -1), actMfm.ErrorCount);
                    Assert.AreEqual(expMfm.Int("warningCount", -1), actMfm.WarningCount);
                    Assert.AreEqual(expMfm.Int("fleetScore", -1), actMfm.FleetScore);
                    Assert.AreEqual(expMfm.Str("grade", ""), actMfm.Grade);
                    Assert.AreEqual(expMfm.Str("summary", ""), actMfm.Summary);
                    Assert.AreEqual(expMfm.Str("markdownMatrix", ""), actMfm.MarkdownMatrix);

                    var expRows = expMfm["rows"].AsArray();
                    Assert.AreEqual(expRows.Count, actMfm.Rows.Count);
                    for (int ri = 0; ri < expRows.Count; ri++)
                    {
                        var er = expRows[ri];
                        var ar = actMfm.Rows[ri];
                        Assert.AreEqual(er.Str("id", ""), ar.Id);
                        Assert.AreEqual(er.Str("declaredClass", ""), ar.DeclaredClass);
                        Assert.AreEqual(er.Long("opsCeiling", -1L), ar.OpsCeiling);
                        Assert.AreEqual(er.Bool("abiAligned", false), ar.AbiAligned);
                        Assert.AreEqual(er.Bool("triadComplete", false), ar.TriadComplete);
                        Assert.AreEqual(er.Int("presetCount", -1), ar.PresetCount);
                        Assert.AreEqual(er.Int("readinessScore", -1), ar.ReadinessScore);
                        Assert.AreEqual(er.Str("readinessGrade", ""), ar.ReadinessGrade);
                        Assert.AreEqual(er.Bool("readyForFleet", false), ar.ReadyForFleet);
                    }

                    var expFinds = expMfm["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actMfm.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actMfm.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actMfm.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("doctrineId", ""), actMfm.Findings[fi].DoctrineId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actMfm.Findings[fi].Message);
                    }
                }

                AssertMfmReport(mfmSec["expectedHealthy"], TacSimMindEnvelopeModel.AuditMindDoctrineFleetMatrix(ParseMfmBundles(mfmSec["healthyBundles"])));
                AssertMfmReport(mfmSec["expectedDrifted"], TacSimMindEnvelopeModel.AuditMindDoctrineFleetMatrix(ParseMfmBundles(mfmSec["driftedBundles"])));
            }

            // Visual Mind Doctrine Triad Creation Wizard (engine #143)
            {
                var mdwSec = fx["mindDoctrineCreationWizard"];
                var mdwCases = mdwSec["cases"].AsArray();
                var mdwFleet = new List<TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput>();
                for (int ci = 0; ci < mdwCases.Count; ci++)
                {
                    var tc = mdwCases[ci];
                    var exp = tc["expected"];
                    var mdwDraft = TacSimContentWizardModel.BuildNewMindDoctrineDraft(
                        tc.Str("slug", ""),
                        tc.Str("label", ""),
                        tc.Str("archetype", "skirmish_picket"),
                        tc.Str("publisher", "house"));
                    Assert.AreEqual(exp.Str("packId", ""), mdwDraft.Primary.Id);
                    Assert.AreEqual(exp.Str("repoPath", ""), mdwDraft.Primary.RepoPath);
                    Assert.AreEqual(2, mdwDraft.Companions.Count);
                    Assert.AreEqual(exp.Str("envelopeRepoPath", ""), mdwDraft.Companions[0].RepoPath);
                    Assert.AreEqual(exp.Str("scriptRepoPath", ""), mdwDraft.Companions[1].RepoPath);
                    Assert.AreEqual(exp.Str("summary", ""), mdwDraft.Summary);

                    var mdwManDoc = mdwDraft.Primary.Doc;
                    var mdwEnvDoc = mdwDraft.Companions[0].Doc;
                    var mdwScrDoc = mdwDraft.Companions[1].Doc;
                    string mdwScriptSource = mdwScrDoc.Str("source", "");

                    Assert.AreEqual(exp.Str("declaredClass", ""), mdwManDoc.Str("declared_class", ""));
                    Assert.AreEqual(exp.Long("opsCeiling", -1L), mdwManDoc.Long("ops_ceiling", -1L));
                    Assert.AreEqual(exp.Long("sourceBytes", -1L), mdwManDoc.Long("source_bytes", -1L));
                    Assert.AreEqual(exp.Str("sourceSha256", ""), mdwManDoc.Str("source_sha256", ""));
                    Assert.AreEqual(exp.Str("envelopeSha256", ""), mdwManDoc.Str("envelope_sha256", ""));

                    var mdwManReady = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(
                        mdwManDoc,
                        "mind_manifest",
                        new TacSimMindEnvelopeModel.StudioMindSuiteTriadContext
                        {
                            ScriptSource = mdwScriptSource,
                            EnvelopeDoc = mdwEnvDoc,
                        });
                    Assert.AreEqual(exp.Int("manifestReadinessScore", -1), mdwManReady.ReadinessScore);
                    Assert.AreEqual(exp.Str("manifestGrade", ""), mdwManReady.Grade);
                    Assert.AreEqual(exp.Int("manifestErrors", -1), mdwManReady.TotalErrors);
                    Assert.AreEqual(exp.Int("manifestWarnings", -1), mdwManReady.TotalWarnings);

                    Assert.AreEqual(
                        exp.Int("envelopeReadinessScore", -1),
                        TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(mdwEnvDoc, "mind_envelope").ReadinessScore);
                    Assert.AreEqual(
                        exp.Int("scriptReadinessScore", -1),
                        TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(mdwScrDoc, "mind_script").ReadinessScore);

                    var mdwTriad = TacSimMindEnvelopeModel.AuditDoctrineTriad(mdwScriptSource, mdwEnvDoc, mdwManDoc);
                    Assert.AreEqual(exp.Int("triadScore", -1), mdwTriad.Score);
                    Assert.AreEqual(exp.Int("triadErrors", -1), mdwTriad.ErrorCount);
                    Assert.AreEqual(exp.Int("triadWarnings", -1), mdwTriad.WarningCount);

                    var mdwPrev = TacSimContentWizardModel.PreviewDraftQuality(mdwDraft, null);
                    Assert.AreEqual(exp.Str("previewGrade", ""), mdwPrev.Rollup.OverallGrade);
                    Assert.AreEqual(exp.Int("previewScore", -1), mdwPrev.Rollup.OverallScore);
                    Assert.AreEqual(exp.Bool("clientAuditsClean", false), mdwPrev.ClientAuditsClean);

                    mdwFleet.Add(new TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput
                    {
                        Id = tc.Str("slug", ""),
                        ManifestDoc = mdwManDoc,
                        EnvelopeDoc = mdwEnvDoc,
                        ScriptSource = mdwScriptSource,
                    });
                }

                var combinedFleet = TacSimMindEnvelopeModel.AuditMindDoctrineFleetMatrix(mdwFleet);
                Assert.AreEqual(mdwSec.Str("expectedCombinedFleetSummary", ""), combinedFleet.Summary);
                Assert.AreEqual(mdwSec.Int("expectedCombinedFleetScore", -1), combinedFleet.FleetScore);
                Assert.AreEqual(mdwSec.Str("expectedCombinedFleetGrade", ""), combinedFleet.Grade);
                Assert.AreEqual(mdwSec.Int("expectedCombinedCoveredClasses", -1), combinedFleet.CoveredClassCount);
            }

            // 12-Domain Catalog Coverage & Next-Wizard Gap Matrix (engine #144)
            {
                var cdcSec = fx["catalogDomainCoverageMatrix"];
                void AssertCdcReport(JsonNode expCdc, StudioCatalogDomainCoverageReport actCdc)
                {
                    Assert.AreEqual(expCdc.Int("totalDomains", -1), actCdc.TotalDomains);
                    Assert.AreEqual(expCdc.Int("coveredDomainCount", -1), actCdc.CoveredDomainCount);
                    Assert.AreEqual(expCdc.Int("thinDomainCount", -1), actCdc.ThinDomainCount);
                    Assert.AreEqual(expCdc.Int("missingDomainCount", -1), actCdc.MissingDomainCount);
                    Assert.AreEqual(expCdc.Int("coverageScore", -1), actCdc.CoverageScore);
                    Assert.AreEqual(expCdc.Str("coverageGrade", ""), actCdc.CoverageGrade);
                    Assert.AreEqual(expCdc.Str("recommendedNextWizardDomain", ""), actCdc.RecommendedNextWizardDomain);
                    Assert.AreEqual(expCdc.Str("summary", ""), actCdc.Summary);
                    Assert.AreEqual(expCdc.Str("markdownMatrix", ""), actCdc.MarkdownMatrix);

                    var expRows = expCdc["rows"].AsArray();
                    Assert.AreEqual(expRows.Count, actCdc.Rows.Count);
                    for (int ri = 0; ri < expRows.Count; ri++)
                    {
                        var er = expRows[ri];
                        var ar = actCdc.Rows[ri];
                        Assert.AreEqual(er.Str("domain", ""), ar.Domain);
                        Assert.AreEqual(er.Str("label", ""), ar.Label);
                        Assert.AreEqual(er.Int("existingCount", -1), ar.ExistingCount);
                        Assert.AreEqual(er.Int("stagedCount", -1), ar.StagedCount);
                        Assert.AreEqual(er.Int("totalCount", -1), ar.TotalCount);
                        Assert.AreEqual(er.Int("targetMin", -1), ar.TargetMin);
                        Assert.AreEqual(er.Str("status", ""), ar.Status);
                        Assert.AreEqual(er.Int("domainScore", -1), ar.DomainScore);
                        Assert.AreEqual(er.Str("nextAction", ""), ar.NextAction);
                    }
                }

                var cdcWs = new ContentWorkspaceChangeSet();
                var cdcStagedArr = cdcSec["partialStaged"].AsArray();
                for (int si = 0; si < cdcStagedArr.Count; si++)
                {
                    var sn = cdcStagedArr[si];
                    cdcWs.StageEdit(sn.Str("id", ""), sn.Str("repoPath", ""), null, sn["currentDoc"], null);
                }

                AssertCdcReport(
                    cdcSec["expectedPartial"],
                    TacSimStudioHealthDashboardModel.AuditCatalogDomainCoverage(
                        ContentStudioCatalog.Parse(cdcSec["partialCatalog"]),
                        cdcWs));
                AssertCdcReport(
                    cdcSec["expectedComplete"],
                    TacSimStudioHealthDashboardModel.AuditCatalogDomainCoverage(
                        ContentStudioCatalog.Parse(cdcSec["completeCatalog"]),
                        new ContentWorkspaceChangeSet()));
            }

            // Multi-Pack Arena Map Suite Diversity, Scale & Competitive Balance Benchmark (engine #145)
            {
                var asbSec = fx["arenaSuiteBenchmark"];
                List<TacSimArenaRouteAuditModel.StudioArenaSuitePackInput> ParseAsbPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimArenaRouteAuditModel.StudioArenaSuitePackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimArenaRouteAuditModel.StudioArenaSuitePackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertAsbStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertAsbReport(JsonNode expAsb, TacSimArenaRouteAuditModel.StudioArenaSuiteBenchmarkReport actAsb)
                {
                    Assert.AreEqual(expAsb.Int("totalMaps", -1), actAsb.TotalMaps);
                    Assert.AreEqual(expAsb.Int("readyMapCount", -1), actAsb.ReadyMapCount);
                    Assert.AreEqual(expAsb.Int("blockedMapCount", -1), actAsb.BlockedMapCount);
                    Assert.AreEqual(expAsb.Int("totalSpawns", -1), actAsb.TotalSpawns);
                    Assert.AreEqual(expAsb.Int("averageReadinessScore", -1), actAsb.AverageReadinessScore);
                    Assert.AreEqual(expAsb.Int("averageFairnessScore", -1), actAsb.AverageFairnessScore);
                    Assert.AreEqual(expAsb.Int("averageRouteScore", -1), actAsb.AverageRouteScore);
                    Assert.AreEqual(expAsb["scaleCounts"].Int("compact", -1), actAsb.CompactCount);
                    Assert.AreEqual(expAsb["scaleCounts"].Int("medium", -1), actAsb.MediumCount);
                    Assert.AreEqual(expAsb["scaleCounts"].Int("large", -1), actAsb.LargeCount);
                    Assert.AreEqual(expAsb["pacingCounts"].Int("none", -1), actAsb.NonePacingCount);
                    Assert.AreEqual(expAsb["pacingCounts"].Int("rapid", -1), actAsb.RapidPacingCount);
                    Assert.AreEqual(expAsb["pacingCounts"].Int("standard", -1), actAsb.StandardPacingCount);
                    Assert.AreEqual(expAsb["pacingCounts"].Int("endurance", -1), actAsb.EndurancePacingCount);
                    AssertAsbStringList(expAsb["coveredScaleTiers"], actAsb.CoveredScaleTiers);
                    AssertAsbStringList(expAsb["missingScaleTiers"], actAsb.MissingScaleTiers);
                    AssertAsbStringList(expAsb["coveredPacingTiers"], actAsb.CoveredPacingTiers);
                    AssertAsbStringList(expAsb["missingPacingTiers"], actAsb.MissingPacingTiers);
                    AssertAsbStringList(expAsb["distinctUnitHulls"], actAsb.DistinctUnitHulls);
                    AssertAsbStringList(expAsb["distinctRegions"], actAsb.DistinctRegions);
                    Assert.AreEqual(expAsb.Int("errorCount", -1), actAsb.ErrorCount);
                    Assert.AreEqual(expAsb.Int("warningCount", -1), actAsb.WarningCount);
                    Assert.AreEqual(expAsb.Int("playlistScore", -1), actAsb.PlaylistScore);
                    Assert.AreEqual(expAsb.Str("grade", ""), actAsb.Grade);
                    Assert.AreEqual(expAsb.Str("summary", ""), actAsb.Summary);
                    Assert.AreEqual(expAsb.Str("markdownReport", ""), actAsb.MarkdownReport);

                    var expMaps = expAsb["maps"].AsArray();
                    Assert.AreEqual(expMaps.Count, actAsb.Maps.Count);
                    for (int mi = 0; mi < expMaps.Count; mi++)
                    {
                        var em = expMaps[mi];
                        var am = actAsb.Maps[mi];
                        Assert.AreEqual(em.Str("packId", ""), am.PackId);
                        Assert.AreEqual(em.Str("entryId", ""), am.EntryId);
                        Assert.AreEqual(em.Str("label", ""), am.Label);
                        Assert.AreEqual(em.Str("region", ""), am.Region);
                        Assert.AreEqual(em.Int("widthM", -1), am.WidthM);
                        Assert.AreEqual(em.Int("heightM", -1), am.HeightM);
                        Assert.AreEqual(em.Str("scaleTier", ""), am.ScaleTier);
                        Assert.AreEqual(em.Str("pacingTier", ""), am.PacingTier);
                        Assert.AreEqual(em.Int("primaryHoldSeconds", -1), am.PrimaryHoldSeconds);
                        Assert.AreEqual(em.Int("redSpawns", -1), am.RedSpawns);
                        Assert.AreEqual(em.Int("blueSpawns", -1), am.BlueSpawns);
                        Assert.AreEqual(em.Int("totalSpawns", -1), am.TotalSpawns);
                        Assert.AreEqual(em.Int("holdModeCount", -1), am.HoldModeCount);
                        Assert.AreEqual(em.Int("keySpotCount", -1), am.KeySpotCount);
                        AssertAsbStringList(em["distinctUnitHulls"], am.DistinctUnitHulls);
                        Assert.AreEqual(em.Int("routeHealthScore", -1), am.RouteHealthScore);
                        Assert.AreEqual(em.Int("matchFairnessScore", -1), am.MatchFairnessScore);
                        Assert.AreEqual(em.Int("readinessScore", -1), am.ReadinessScore);
                        Assert.AreEqual(em.Str("grade", ""), am.Grade);
                        Assert.AreEqual(em.Bool("readyForRelease", false), am.ReadyForRelease);
                        Assert.AreEqual(em.Int("errorCount", -1), am.ErrorCount);
                        Assert.AreEqual(em.Int("warningCount", -1), am.WarningCount);
                    }

                    var expFinds = expAsb["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actAsb.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actAsb.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actAsb.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("arenaId", ""), actAsb.Findings[fi].ArenaId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actAsb.Findings[fi].Message);
                    }
                }

                AssertAsbReport(
                    asbSec["expectedHealthy"],
                    TacSimArenaRouteAuditModel.BenchmarkArenaSuite(ParseAsbPacks(asbSec["diverseHealthyPacks"])));
                AssertAsbReport(
                    asbSec["expectedDegraded"],
                    TacSimArenaRouteAuditModel.BenchmarkArenaSuite(ParseAsbPacks(asbSec["degradedNarrowPacks"])));
            }

            // Multi-Pack Region Biome Atlas & Celestial Body Coverage Matrix (engine #146)
            {
                var craSec = fx["catalogRegionAtlasMatrix"];
                List<TacSimRegionBiomeAuditModel.StudioRegionAtlasPackInput> ParseCraPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimRegionBiomeAuditModel.StudioRegionAtlasPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimRegionBiomeAuditModel.StudioRegionAtlasPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertCraStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertCraReport(JsonNode expCra, TacSimRegionBiomeAuditModel.StudioCatalogRegionAtlasReport actCra)
                {
                    Assert.AreEqual(expCra.Int("totalPacks", -1), actCra.TotalPacks);
                    Assert.AreEqual(expCra.Int("readyPackCount", -1), actCra.ReadyPackCount);
                    Assert.AreEqual(expCra.Int("blockedPackCount", -1), actCra.BlockedPackCount);
                    Assert.AreEqual(expCra.Int("totalRegions", -1), actCra.TotalRegions);
                    Assert.AreEqual(expCra.Int("totalLocalities", -1), actCra.TotalLocalities);
                    Assert.AreEqual(expCra.Int("packsWithoutLocalityCount", -1), actCra.PacksWithoutLocalityCount);
                    Assert.AreEqual(expCra.Double("totalAreaKm2", -1), actCra.TotalAreaKm2, 1e-6);
                    Assert.AreEqual(expCra.Int("themeCompliantPackCount", -1), actCra.ThemeCompliantPackCount);
                    Assert.AreEqual(expCra.Int("averageReadinessScore", -1), actCra.AverageReadinessScore);
                    AssertCraStringList(expCra["distinctBodies"], actCra.DistinctBodies);
                    AssertCraStringList(expCra["distinctSurfaces"], actCra.DistinctSurfaces);
                    AssertCraStringList(expCra["distinctRegionKinds"], actCra.DistinctRegionKinds);
                    Assert.AreEqual(expCra.Int("errorCount", -1), actCra.ErrorCount);
                    Assert.AreEqual(expCra.Int("warningCount", -1), actCra.WarningCount);
                    Assert.AreEqual(expCra.Int("atlasScore", -1), actCra.AtlasScore);
                    Assert.AreEqual(expCra.Str("grade", ""), actCra.Grade);
                    Assert.AreEqual(expCra.Str("summary", ""), actCra.Summary);
                    Assert.AreEqual(expCra.Str("markdownReport", ""), actCra.MarkdownReport);

                    var expBodies = expCra["bodySummaries"].AsArray();
                    Assert.AreEqual(expBodies.Count, actCra.BodySummaries.Count);
                    for (int bi = 0; bi < expBodies.Count; bi++)
                    {
                        var eb = expBodies[bi];
                        var ab = actCra.BodySummaries[bi];
                        Assert.AreEqual(eb.Str("body", ""), ab.Body);
                        Assert.AreEqual(eb.Int("packCount", -1), ab.PackCount);
                        Assert.AreEqual(eb.Int("regionCount", -1), ab.RegionCount);
                        Assert.AreEqual(eb.Int("localityCount", -1), ab.LocalityCount);
                        Assert.AreEqual(eb.Double("totalAreaKm2", -1), ab.TotalAreaKm2, 1e-6);
                        AssertCraStringList(eb["surfaces"], ab.Surfaces);
                        Assert.AreEqual(eb.Int("readyPackCount", -1), ab.ReadyPackCount);
                    }

                    var expPacks = expCra["packs"].AsArray();
                    Assert.AreEqual(expPacks.Count, actCra.Packs.Count);
                    for (int pi = 0; pi < expPacks.Count; pi++)
                    {
                        var ep = expPacks[pi];
                        var ap = actCra.Packs[pi];
                        Assert.AreEqual(ep.Str("packId", ""), ap.PackId);
                        Assert.AreEqual(ep.Str("primaryRegionId", ""), ap.PrimaryRegionId);
                        Assert.AreEqual(ep.Str("primaryName", ""), ap.PrimaryName);
                        Assert.AreEqual(ep.Str("body", ""), ap.Body);
                        Assert.AreEqual(ep.Str("regionKind", ""), ap.RegionKind);
                        Assert.AreEqual(ep.Str("surface", ""), ap.Surface);
                        Assert.AreEqual(ep.Int("groundResolutionCm", -1), ap.GroundResolutionCm);
                        Assert.AreEqual(ep.Int("regionCount", -1), ap.RegionCount);
                        Assert.AreEqual(ep.Int("localityCount", -1), ap.LocalityCount);
                        Assert.AreEqual(ep.Double("totalAreaKm2", -1), ap.TotalAreaKm2, 1e-6);
                        Assert.AreEqual(ep.Bool("has2350ThemeGuardrails", false), ap.Has2350ThemeGuardrails);
                        Assert.AreEqual(ep.Int("readinessScore", -1), ap.ReadinessScore);
                        Assert.AreEqual(ep.Str("grade", ""), ap.Grade);
                        Assert.AreEqual(ep.Bool("readyForRelease", false), ap.ReadyForRelease);
                        Assert.AreEqual(ep.Int("errorCount", -1), ap.ErrorCount);
                        Assert.AreEqual(ep.Int("warningCount", -1), ap.WarningCount);
                    }

                    var expFinds = expCra["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actCra.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actCra.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actCra.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actCra.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actCra.Findings[fi].Message);
                    }
                }

                AssertCraReport(
                    craSec["expectedHealthy"],
                    TacSimRegionBiomeAuditModel.AuditCatalogRegionAtlas(ParseCraPacks(craSec["diverseHealthyPacks"])));
                AssertCraReport(
                    craSec["expectedDegraded"],
                    TacSimRegionBiomeAuditModel.AuditCatalogRegionAtlas(ParseCraPacks(craSec["degradedNarrowPacks"])));
            }

            // Multi-Pack Frontier Encounter Portfolio & Escalation Diversity Matrix (engine #147)
            {
                var epmSec = fx["encounterPortfolioMatrix"];
                List<TacSimEncounterStudioModel.StudioEncounterCatalogPackInput> ParseEpmPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimEncounterStudioModel.StudioEncounterCatalogPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimEncounterStudioModel.StudioEncounterCatalogPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                            SuiteKind = pn.Str("suiteKind", ""),
                        });
                    }
                    return list;
                }
                void AssertEpmStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertEpmReport(JsonNode expEpm, TacSimEncounterStudioModel.StudioEncounterCatalogMatrixReport actEpm)
                {
                    Assert.AreEqual(expEpm.Int("totalPacks", -1), actEpm.TotalPacks);
                    Assert.AreEqual(expEpm.Int("readyPackCount", -1), actEpm.ReadyPackCount);
                    Assert.AreEqual(expEpm.Int("blockedPackCount", -1), actEpm.BlockedPackCount);
                    Assert.AreEqual(expEpm.Int("totalRaiderParties", -1), actEpm.TotalRaiderParties);
                    Assert.AreEqual(expEpm.Int("totalProvingScenarios", -1), actEpm.TotalProvingScenarios);
                    Assert.AreEqual(expEpm.Int("totalPicketActors", -1), actEpm.TotalPicketActors);
                    Assert.AreEqual(expEpm["kindCounts"].Int("raiders_table", -1), actEpm.RaidersPackCount);
                    Assert.AreEqual(expEpm["kindCounts"].Int("proving_scenarios", -1), actEpm.ProvingScenariosPackCount);
                    Assert.AreEqual(expEpm["kindCounts"].Int("picket_cast", -1), actEpm.PicketCastPackCount);
                    AssertEpmStringList(expEpm["coveredKinds"], actEpm.CoveredKinds);
                    AssertEpmStringList(expEpm["missingKinds"], actEpm.MissingKinds);
                    AssertEpmStringList(expEpm["distinctSites"], actEpm.DistinctSites);
                    AssertEpmStringList(expEpm["distinctUnitHulls"], actEpm.DistinctUnitHulls);
                    AssertEpmStringList(expEpm["distinctDifficultyTiers"], actEpm.DistinctDifficultyTiers);
                    AssertEpmStringList(expEpm["distinctProvingModes"], actEpm.DistinctProvingModes);
                    AssertEpmStringList(expEpm["distinctDoctrines"], actEpm.DistinctDoctrines);
                    Assert.AreEqual(expEpm.Int("averageReadinessScore", -1), actEpm.AverageReadinessScore);
                    Assert.AreEqual(expEpm.Int("errorCount", -1), actEpm.ErrorCount);
                    Assert.AreEqual(expEpm.Int("warningCount", -1), actEpm.WarningCount);
                    Assert.AreEqual(expEpm.Int("portfolioScore", -1), actEpm.PortfolioScore);
                    Assert.AreEqual(expEpm.Str("grade", ""), actEpm.Grade);
                    Assert.AreEqual(expEpm.Str("summary", ""), actEpm.Summary);
                    Assert.AreEqual(expEpm.Str("markdownReport", ""), actEpm.MarkdownReport);

                    var expPacks = expEpm["packs"].AsArray();
                    Assert.AreEqual(expPacks.Count, actEpm.Packs.Count);
                    for (int pi = 0; pi < expPacks.Count; pi++)
                    {
                        var ep = expPacks[pi];
                        var ap = actEpm.Packs[pi];
                        Assert.AreEqual(ep.Str("packId", ""), ap.PackId);
                        Assert.AreEqual(ep.Str("suiteKind", ""), ap.SuiteKind);
                        Assert.AreEqual(ep.Int("itemCount", -1), ap.ItemCount);
                        Assert.AreEqual(ep.Int("distinctHullCount", -1), ap.DistinctHullCount);
                        Assert.AreEqual(ep.Int("readinessScore", -1), ap.ReadinessScore);
                        Assert.AreEqual(ep.Str("grade", ""), ap.Grade);
                        Assert.AreEqual(ep.Bool("readyForRelease", false), ap.ReadyForRelease);
                        Assert.AreEqual(ep.Int("errorCount", -1), ap.ErrorCount);
                        Assert.AreEqual(ep.Int("warningCount", -1), ap.WarningCount);
                        Assert.AreEqual(ep.Int("autoFixableCount", -1), ap.AutoFixableCount);
                    }

                    var expFinds = expEpm["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actEpm.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actEpm.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actEpm.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actEpm.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actEpm.Findings[fi].Message);
                    }
                }

                AssertEpmReport(
                    epmSec["expectedHealthy"],
                    TacSimEncounterStudioModel.AuditEncounterCatalogMatrix(ParseEpmPacks(epmSec["healthyPortfolio"]), null));
                AssertEpmReport(
                    epmSec["expectedDegraded"],
                    TacSimEncounterStudioModel.AuditEncounterCatalogMatrix(ParseEpmPacks(epmSec["degradedPortfolio"]), null));
            }

            // Dependency-Safe Multi-PR Workspace Wave Splitter & Stacked PR Batch Planner (engine #148)
            {
                var wpwSec = fx["workspacePrWavePlanner"];
                List<StagedContentFile> ParseWpwFiles(JsonNode arrNode)
                {
                    var list = new List<StagedContentFile>();
                    var arr = arrNode.AsArray();
                    for (int fi = 0; fi < arr.Count; fi++)
                    {
                        var fn = arr[fi];
                        var sf = new StagedContentFile
                        {
                            Id = fn.Str("id", ""),
                            RepoPath = fn.Str("repoPath", ""),
                            CurrentDoc = fn["currentDoc"],
                            IsChecked = fn.Bool("checked", true),
                        };
                        var refs = fn["refusals"].AsArray();
                        if (refs != null)
                        {
                            for (int ri = 0; ri < refs.Count; ri++)
                                sf.Refusals.Add(refs[ri].AsString(""));
                        }
                        list.Add(sf);
                    }
                    return list;
                }
                void AssertWpwStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertWpwReport(JsonNode expWpw, TacSimPrReadinessModel.StudioWorkspacePrWavePlanReport actWpw)
                {
                    Assert.AreEqual(expWpw.Str("baseBranch", ""), actWpw.BaseBranch);
                    Assert.AreEqual(expWpw.Int("maxFilesPerWave", -1), actWpw.MaxFilesPerWave);
                    Assert.AreEqual(expWpw.Int("maxBytesPerWave", -1), actWpw.MaxBytesPerWave);
                    Assert.AreEqual(expWpw.Bool("splitByDomain", false), actWpw.SplitByDomain);
                    Assert.AreEqual(expWpw.Int("totalFiles", -1), actWpw.TotalFiles);
                    Assert.AreEqual(expWpw.Int("totalBytes", -1), actWpw.TotalBytes);
                    Assert.AreEqual(expWpw.Int("totalWaves", -1), actWpw.TotalWaves);
                    Assert.AreEqual(expWpw.Int("independentWaveCount", -1), actWpw.IndependentWaveCount);
                    Assert.AreEqual(expWpw.Int("stackedWaveCount", -1), actWpw.StackedWaveCount);
                    Assert.AreEqual(expWpw.Int("readyWaveCount", -1), actWpw.ReadyWaveCount);
                    Assert.AreEqual(expWpw.Int("blockedWaveCount", -1), actWpw.BlockedWaveCount);
                    Assert.AreEqual(expWpw.Int("maxDependencyDepth", -1), actWpw.MaxDependencyDepth);
                    Assert.AreEqual(expWpw.Int("mindTriadGroupsKeptAtomic", -1), actWpw.MindTriadGroupsKeptAtomic);
                    Assert.AreEqual(expWpw.Int("cycleGroupCount", -1), actWpw.CycleGroupCount);
                    Assert.AreEqual(expWpw.Int("errorCount", -1), actWpw.ErrorCount);
                    Assert.AreEqual(expWpw.Int("warningCount", -1), actWpw.WarningCount);
                    Assert.AreEqual(expWpw.Int("planScore", -1), actWpw.PlanScore);
                    Assert.AreEqual(expWpw.Str("grade", ""), actWpw.Grade);
                    Assert.AreEqual(expWpw.Str("summary", ""), actWpw.Summary);
                    Assert.AreEqual(expWpw.Str("markdownPlan", ""), actWpw.MarkdownPlan);

                    var expWaves = expWpw["waves"].AsArray();
                    Assert.AreEqual(expWaves.Count, actWpw.Waves.Count);
                    for (int wi = 0; wi < expWaves.Count; wi++)
                    {
                        var ew = expWaves[wi];
                        var aw = actWpw.Waves[wi];
                        Assert.AreEqual(ew.Int("waveIndex", -1), aw.WaveIndex);
                        Assert.AreEqual(ew.Str("waveId", ""), aw.WaveId);
                        Assert.AreEqual(ew.Int("tier", -1), aw.Tier);
                        Assert.AreEqual(ew.Str("suggestedBranch", ""), aw.SuggestedBranch);
                        Assert.AreEqual(ew.Str("baseBranch", ""), aw.BaseBranch);
                        Assert.AreEqual(ew.Str("suggestedTitle", ""), aw.SuggestedTitle);
                        AssertWpwStringList(ew["domains"], aw.Domains);
                        AssertWpwStringList(ew["fileIds"], aw.FileIds);
                        AssertWpwStringList(ew["repoPaths"], aw.RepoPaths);
                        Assert.AreEqual(ew.Int("fileCount", -1), aw.FileCount);
                        Assert.AreEqual(ew.Int("totalBytes", -1), aw.TotalBytes);
                        AssertWpwStringList(ew["requiresWaveIds"], aw.RequiresWaveIds);
                        Assert.AreEqual(ew.Bool("hasMindTriad", false), aw.HasMindTriad);
                        Assert.AreEqual(ew.Bool("hasCycle", false), aw.HasCycle);
                        Assert.AreEqual(ew.Bool("oversized", false), aw.Oversized);
                        AssertWpwStringList(ew["refusedFileIds"], aw.RefusedFileIds);
                        Assert.AreEqual(ew.Bool("readyToOpen", false), aw.ReadyToOpen);
                    }

                    var expFinds = expWpw["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actWpw.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actWpw.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actWpw.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actWpw.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actWpw.Findings[fi].Message);
                    }
                }

                AssertWpwReport(
                    wpwSec["expectedStacked"],
                    TacSimPrReadinessModel.PlanWorkspacePrWaves(ParseWpwFiles(wpwSec["stackedMultiDomainFiles"]), maxFilesPerWave: 4, splitByDomain: true));
                AssertWpwReport(
                    wpwSec["expectedCyclic"],
                    TacSimPrReadinessModel.PlanWorkspacePrWaves(ParseWpwFiles(wpwSec["cyclicRefusedOversizedFiles"]), maxFilesPerWave: 2, splitByDomain: true));
            }

            // Multi-Pack Ground Weapon Arsenal Balance, Thermal Envelope & Range-Band Coverage Matrix (engine #149)
            {
                var gwaSec = fx["catalogWeaponArsenalMatrix"];
                List<TacSimGroundWeaponAuditModel.StudioGroundWeaponCatalogPackInput> ParseGwaPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimGroundWeaponAuditModel.StudioGroundWeaponCatalogPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimGroundWeaponAuditModel.StudioGroundWeaponCatalogPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertGwaStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertGwaReport(JsonNode expGwa, TacSimGroundWeaponAuditModel.StudioCatalogWeaponArsenalReport actGwa)
                {
                    Assert.AreEqual(expGwa.Int("totalPacks", -1), actGwa.TotalPacks);
                    Assert.AreEqual(expGwa.Int("readyPackCount", -1), actGwa.ReadyPackCount);
                    Assert.AreEqual(expGwa.Int("blockedPackCount", -1), actGwa.BlockedPackCount);
                    Assert.AreEqual(expGwa.Int("totalWeapons", -1), actGwa.TotalWeapons);
                    Assert.AreEqual(expGwa.Int("directCount", -1), actGwa.DirectCount);
                    Assert.AreEqual(expGwa.Int("beamCount", -1), actGwa.BeamCount);
                    Assert.AreEqual(expGwa.Int("thermalSustainableCount", -1), actGwa.ThermalSustainableCount);
                    Assert.AreEqual(expGwa.Int("thermalLimitedCount", -1), actGwa.ThermalLimitedCount);
                    Assert.AreEqual(expGwa["rangeBracketCounts"].Int("close", -1), actGwa.CloseRangeCount);
                    Assert.AreEqual(expGwa["rangeBracketCounts"].Int("medium", -1), actGwa.MediumRangeCount);
                    Assert.AreEqual(expGwa["rangeBracketCounts"].Int("long", -1), actGwa.LongRangeCount);
                    AssertGwaStringList(expGwa["coveredRangeBrackets"], actGwa.CoveredRangeBrackets);
                    AssertGwaStringList(expGwa["missingRangeBrackets"], actGwa.MissingRangeBrackets);
                    AssertGwaStringList(expGwa["distinctAmmunitionIds"], actGwa.DistinctAmmunitionIds);
                    Assert.AreEqual(expGwa.Int("minArsenalRangeM", -1), actGwa.MinArsenalRangeM);
                    Assert.AreEqual(expGwa.Int("maxArsenalRangeM", -1), actGwa.MaxArsenalRangeM);
                    Assert.AreEqual(expGwa.Int("averageHealthScore", -1), actGwa.AverageHealthScore);
                    Assert.AreEqual(expGwa.Int("errorCount", -1), actGwa.ErrorCount);
                    Assert.AreEqual(expGwa.Int("warningCount", -1), actGwa.WarningCount);
                    Assert.AreEqual(expGwa.Int("arsenalScore", -1), actGwa.ArsenalScore);
                    Assert.AreEqual(expGwa.Str("grade", ""), actGwa.Grade);
                    Assert.AreEqual(expGwa.Str("summary", ""), actGwa.Summary);
                    Assert.AreEqual(expGwa.Str("markdownReport", ""), actGwa.MarkdownReport);

                    var expWpns = expGwa["weapons"].AsArray();
                    Assert.AreEqual(expWpns.Count, actGwa.Weapons.Count);
                    for (int wi = 0; wi < expWpns.Count; wi++)
                    {
                        var ew = expWpns[wi];
                        var aw = actGwa.Weapons[wi];
                        Assert.AreEqual(ew.Str("packId", ""), aw.PackId);
                        Assert.AreEqual(ew.Str("entryId", ""), aw.EntryId);
                        Assert.AreEqual(ew.Str("label", ""), aw.Label);
                        Assert.AreEqual(ew.Str("delivery", ""), aw.Delivery);
                        Assert.AreEqual(ew.Str("rangeBracket", ""), aw.RangeBracket);
                        Assert.AreEqual(ew.Int("maxRangeM", -1), aw.MaxRangeM);
                        Assert.AreEqual(ew.Long("cycleMs", -1), aw.CycleMs);
                        Assert.AreEqual(ew.Double("roundsPerMinute", -1), aw.RoundsPerMinute, 1e-6);
                        Assert.AreEqual(ew.Double("heatPerMinute", -1), aw.HeatPerMinute, 1e-6);
                        Assert.AreEqual(ew.Bool("thermalSustainable", false), aw.ThermalSustainable);
                        Assert.AreEqual(ew.Str("ammunition", ""), aw.Ammunition);
                        Assert.AreEqual(ew.Int("healthScore", -1), aw.HealthScore);
                        Assert.AreEqual(ew.Int("packReadinessScore", -1), aw.PackReadinessScore);
                        Assert.AreEqual(ew.Bool("packReady", false), aw.PackReady);
                        Assert.AreEqual(ew.Int("errorCount", -1), aw.ErrorCount);
                        Assert.AreEqual(ew.Int("warningCount", -1), aw.WarningCount);
                    }

                    var expFinds = expGwa["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actGwa.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actGwa.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actGwa.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actGwa.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actGwa.Findings[fi].Message);
                    }
                }

                AssertGwaReport(
                    gwaSec["expectedBalanced"],
                    TacSimGroundWeaponAuditModel.AuditCatalogWeaponArsenal(ParseGwaPacks(gwaSec["balancedArsenal"])));
                AssertGwaReport(
                    gwaSec["expectedDegraded"],
                    TacSimGroundWeaponAuditModel.AuditCatalogWeaponArsenal(ParseGwaPacks(gwaSec["degradedArsenal"])));
            }

            // Multi-Pack Sensor & Electronic Warfare Suite Coverage & Countermeasure Parity Matrix (engine #150)
            {
                var sewSec = fx["catalogSensorEwSuiteMatrix"];
                List<TacSimSensorEwMatrixModel.StudioSensorEwCatalogPackInput> ParseSewPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimSensorEwMatrixModel.StudioSensorEwCatalogPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimSensorEwMatrixModel.StudioSensorEwCatalogPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertSewStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertSewReport(JsonNode expSew, TacSimSensorEwMatrixModel.StudioCatalogSensorEwSuiteReport actSew)
                {
                    Assert.AreEqual(expSew.Int("totalPacks", -1), actSew.TotalPacks);
                    Assert.AreEqual(expSew.Int("readyPackCount", -1), actSew.ReadyPackCount);
                    Assert.AreEqual(expSew.Int("blockedPackCount", -1), actSew.BlockedPackCount);
                    Assert.AreEqual(expSew.Int("totalEntries", -1), actSew.TotalEntries);
                    Assert.AreEqual(expSew.Int("sightCount", -1), actSew.SightCount);
                    Assert.AreEqual(expSew.Int("jammerCount", -1), actSew.JammerCount);
                    Assert.AreEqual(expSew.Int("filterCount", -1), actSew.FilterCount);
                    AssertSewStringList(expSew["coveredRoles"], actSew.CoveredRoles);
                    AssertSewStringList(expSew["missingRoles"], actSew.MissingRoles);
                    Assert.AreEqual(expSew.Bool("hasFullEwTriad", false), actSew.HasFullEwTriad);
                    Assert.AreEqual(expSew.Str("leadSightId", ""), actSew.LeadSightId);
                    Assert.AreEqual(expSew.Str("leadJammerId", ""), actSew.LeadJammerId);
                    Assert.AreEqual(expSew.Str("leadFilterId", ""), actSew.LeadFilterId);
                    Assert.AreEqual(expSew.Int("triadClearRangeM", -1), actSew.TriadClearRangeM);
                    Assert.AreEqual(expSew.Int("triadJammedOnePodRangeM", -1), actSew.TriadJammedOnePodRangeM);
                    Assert.AreEqual(expSew.Int("triadBurnThroughOnePodRangeM", -1), actSew.TriadBurnThroughOnePodRangeM);
                    Assert.AreEqual(expSew.Int("triadBurnThroughTwoPodsRangeM", -1), actSew.TriadBurnThroughTwoPodsRangeM);
                    Assert.AreEqual(expSew.Bool("triadRestoresLightWoods", false), actSew.TriadRestoresLightWoods);
                    Assert.AreEqual(expSew.Int("filterNetRecoveryPct", -999), actSew.FilterNetRecoveryPct);
                    Assert.AreEqual(expSew.Bool("countermeasureBalanced", false), actSew.CountermeasureBalanced);
                    Assert.AreEqual(expSew.Int("errorCount", -1), actSew.ErrorCount);
                    Assert.AreEqual(expSew.Int("warningCount", -1), actSew.WarningCount);
                    Assert.AreEqual(expSew.Int("suiteScore", -1), actSew.SuiteScore);
                    Assert.AreEqual(expSew.Str("grade", ""), actSew.Grade);
                    Assert.AreEqual(expSew.Str("summary", ""), actSew.Summary);
                    Assert.AreEqual(expSew.Str("markdownReport", ""), actSew.MarkdownReport);

                    var expEntries = expSew["entries"].AsArray();
                    Assert.AreEqual(expEntries.Count, actSew.Entries.Count);
                    for (int ei = 0; ei < expEntries.Count; ei++)
                    {
                        var ee = expEntries[ei];
                        var ae = actSew.Entries[ei];
                        Assert.AreEqual(ee.Str("packId", ""), ae.PackId);
                        Assert.AreEqual(ee.Str("entryId", ""), ae.EntryId);
                        Assert.AreEqual(ee.Str("label", ""), ae.Label);
                        Assert.AreEqual(ee.Str("role", ""), ae.Role);
                        Assert.AreEqual(ee.Int("clearRangeM", -1), ae.ClearRangeM);
                        Assert.AreEqual(ee.Int("jammedOnePodRangeM", -1), ae.JammedOnePodRangeM);
                        Assert.AreEqual(ee.Int("burnThroughOnePodRangeM", -1), ae.BurnThroughOnePodRangeM);
                        Assert.AreEqual(ee.Int("attenuationMetric", -1), ae.AttenuationMetric);
                        Assert.AreEqual(ee.Int("signaturePermille", -1), ae.SignaturePermille);
                        Assert.AreEqual(ee.Int("errorCount", -1), ae.ErrorCount);
                        Assert.AreEqual(ee.Int("warnCount", -1), ae.WarnCount);
                        Assert.AreEqual(ee.Int("packReadinessScore", -1), ae.PackReadinessScore);
                        Assert.AreEqual(ee.Bool("packReady", false), ae.PackReady);
                    }

                    var expFinds = expSew["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actSew.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actSew.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actSew.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actSew.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actSew.Findings[fi].Message);
                    }
                }

                AssertSewReport(
                    sewSec["expectedShipped"],
                    TacSimSensorEwMatrixModel.AuditCatalogSensorEwSuite(ParseSewPacks(sewSec["shippedTriadPacks"])));
                AssertSewReport(
                    sewSec["expectedDegraded"],
                    TacSimSensorEwMatrixModel.AuditCatalogSensorEwSuite(ParseSewPacks(sewSec["degradedTriadPacks"])));
                AssertSewReport(
                    sewSec["expectedPartial"],
                    TacSimSensorEwMatrixModel.AuditCatalogSensorEwSuite(ParseSewPacks(sewSec["partialSightOnlyPacks"])));
            }

            // Multi-Pack Ship & Combat Unit Catalog Fleet Release Matrix (engine #151)
            {
                var ufmSec = fx["catalogUnitFleetMatrix"];
                List<TacSimUnitReleaseGateModel.StudioUnitCatalogPackInput> ParseUfmPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimUnitReleaseGateModel.StudioUnitCatalogPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimUnitReleaseGateModel.StudioUnitCatalogPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertUfmStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertUfmReport(JsonNode expUfm, TacSimUnitReleaseGateModel.StudioCatalogUnitFleetMatrixReport actUfm)
                {
                    Assert.AreEqual(expUfm.Str("missionTargetId", ""), actUfm.MissionTargetId);
                    Assert.AreEqual(expUfm.Int("totalPacks", -1), actUfm.TotalPacks);
                    Assert.AreEqual(expUfm.Int("readyPackCount", -1), actUfm.ReadyPackCount);
                    Assert.AreEqual(expUfm.Int("blockedPackCount", -1), actUfm.BlockedPackCount);
                    Assert.AreEqual(expUfm.Int("shipCount", -1), actUfm.ShipCount);
                    Assert.AreEqual(expUfm.Int("groundCount", -1), actUfm.GroundCount);
                    Assert.AreEqual(expUfm.Int("interiorCount", -1), actUfm.InteriorCount);
                    Assert.AreEqual(expUfm.Int("logisticsCount", -1), actUfm.LogisticsCount);
                    AssertUfmStringList(expUfm["coveredClasses"], actUfm.CoveredClasses);
                    AssertUfmStringList(expUfm["missingClasses"], actUfm.MissingClasses);
                    Assert.AreEqual(expUfm.Int("averageReadinessScore", -1), actUfm.AverageReadinessScore);
                    Assert.AreEqual(expUfm.Int("minReadinessScore", -1), actUfm.MinReadinessScore);
                    Assert.AreEqual(expUfm.Int("maxReadinessScore", -1), actUfm.MaxReadinessScore);
                    Assert.AreEqual(expUfm.Int("totalArmorPool", -1), actUfm.TotalArmorPool);
                    Assert.AreEqual(expUfm.Int("totalInternalsPool", -1), actUfm.TotalInternalsPool);
                    Assert.AreEqual(expUfm.Int("totalHardpoints", -1), actUfm.TotalHardpoints);
                    Assert.AreEqual(expUfm.Int("totalAutoFixableCount", -1), actUfm.TotalAutoFixableCount);
                    Assert.AreEqual(expUfm.Int("errorCount", -1), actUfm.ErrorCount);
                    Assert.AreEqual(expUfm.Int("warningCount", -1), actUfm.WarningCount);
                    Assert.AreEqual(expUfm.Int("fleetScore", -1), actUfm.FleetScore);
                    Assert.AreEqual(expUfm.Str("grade", ""), actUfm.Grade);
                    Assert.AreEqual(expUfm.Str("summary", ""), actUfm.Summary);
                    Assert.AreEqual(expUfm.Str("markdownReport", ""), actUfm.MarkdownReport);

                    var expUnits = expUfm["units"].AsArray();
                    Assert.AreEqual(expUnits.Count, actUfm.Units.Count);
                    for (int ui = 0; ui < expUnits.Count; ui++)
                    {
                        var eu = expUnits[ui];
                        var au = actUfm.Units[ui];
                        Assert.AreEqual(eu.Str("packId", ""), au.PackId);
                        Assert.AreEqual(eu.Str("unitId", ""), au.UnitId);
                        Assert.AreEqual(eu.Str("label", ""), au.Label);
                        Assert.AreEqual(eu.Str("unitClass", ""), au.UnitClass);
                        Assert.AreEqual(eu.Bool("isShip", false), au.IsShip);
                        Assert.AreEqual(eu.Bool("hasInterior", false), au.HasInterior);
                        Assert.AreEqual(eu.Bool("hasLogistics", false), au.HasLogistics);
                        Assert.AreEqual(eu.Int("totalArmor", -1), au.TotalArmor);
                        Assert.AreEqual(eu.Int("totalInternals", -1), au.TotalInternals);
                        Assert.AreEqual(eu.Int("sectionCount", -1), au.SectionCount);
                        Assert.AreEqual(eu.Int("hardpointCount", -1), au.HardpointCount);
                        Assert.AreEqual(eu.Int("loadoutScore", -1), au.LoadoutScore);
                        Assert.AreEqual(eu.Int("survivabilityScore", -1), au.SurvivabilityScore);
                        Assert.AreEqual(eu.Int("interiorScore", -1), au.InteriorScore);
                        Assert.AreEqual(eu.Int("flightScore", -1), au.FlightScore);
                        Assert.AreEqual(eu.Int("readinessScore", -1), au.ReadinessScore);
                        Assert.AreEqual(eu.Str("grade", ""), au.Grade);
                        Assert.AreEqual(eu.Bool("readyForRelease", false), au.ReadyForRelease);
                        Assert.AreEqual(eu.Int("errorCount", -1), au.ErrorCount);
                        Assert.AreEqual(eu.Int("warningCount", -1), au.WarningCount);
                        Assert.AreEqual(eu.Int("autoFixableCount", -1), au.AutoFixableCount);
                    }

                    var expFinds = expUfm["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actUfm.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actUfm.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actUfm.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actUfm.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actUfm.Findings[fi].Message);
                    }
                }

                AssertUfmReport(
                    ufmSec["expectedSixClass"],
                    TacSimUnitReleaseGateModel.AuditCatalogUnitFleetMatrix(ParseUfmPacks(ufmSec["representativeSixClassFleet"]), "inner_corridor"));
                AssertUfmReport(
                    ufmSec["expectedDegraded"],
                    TacSimUnitReleaseGateModel.AuditCatalogUnitFleetMatrix(ParseUfmPacks(ufmSec["degradedFleet"]), "inner_corridor"));
                AssertUfmReport(
                    ufmSec["expectedSingleGround"],
                    TacSimUnitReleaseGateModel.AuditCatalogUnitFleetMatrix(ParseUfmPacks(ufmSec["singleGroundOnly"]), "inner_corridor"));
            }

            // Multi-Pack Space Ship-Fit & Mount Cross-Pack Ordnance Compatibility Matrix (engine #152)
            {
                var sosSec = fx["catalogSpaceOrdnanceSuiteMatrix"];
                List<TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput> ParseSosPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertSosStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertSosReport(JsonNode expSos, TacSimSpaceFitAuditModel.StudioCatalogSpaceOrdnanceSuiteReport actSos)
                {
                    Assert.AreEqual(expSos.Int("totalPacks", -1), actSos.TotalPacks);
                    Assert.AreEqual(expSos.Int("fitPackCount", -1), actSos.FitPackCount);
                    Assert.AreEqual(expSos.Int("mountPackCount", -1), actSos.MountPackCount);
                    Assert.AreEqual(expSos.Int("readyPackCount", -1), actSos.ReadyPackCount);
                    Assert.AreEqual(expSos.Int("blockedPackCount", -1), actSos.BlockedPackCount);
                    Assert.AreEqual(expSos.Int("totalFits", -1), actSos.TotalFits);
                    Assert.AreEqual(expSos.Int("warshipFitCount", -1), actSos.WarshipFitCount);
                    Assert.AreEqual(expSos.Int("haulerFitCount", -1), actSos.HaulerFitCount);
                    Assert.AreEqual(expSos.Int("unscreenedFitCount", -1), actSos.UnscreenedFitCount);
                    Assert.AreEqual(expSos.Int("totalMounts", -1), actSos.TotalMounts);
                    Assert.AreEqual(expSos.Int("usedMountCount", -1), actSos.UsedMountCount);
                    Assert.AreEqual(expSos.Int("unusedMountCount", -1), actSos.UnusedMountCount);
                    AssertSosStringList(expSos["coveredFamilies"], actSos.CoveredFamilies);
                    AssertSosStringList(expSos["missingFamilies"], actSos.MissingFamilies);
                    Assert.AreEqual(expSos.Int("totalSlotCount", -1), actSos.TotalSlotCount);
                    Assert.AreEqual(expSos.Int("resolvedSlotCount", -1), actSos.ResolvedSlotCount);
                    Assert.AreEqual(expSos.Int("unresolvedSlotCount", -1), actSos.UnresolvedSlotCount);
                    Assert.AreEqual(expSos.Int("errorCount", -1), actSos.ErrorCount);
                    Assert.AreEqual(expSos.Int("warningCount", -1), actSos.WarningCount);
                    Assert.AreEqual(expSos.Int("suiteScore", -1), actSos.SuiteScore);
                    Assert.AreEqual(expSos.Str("grade", ""), actSos.Grade);
                    Assert.AreEqual(expSos.Str("summary", ""), actSos.Summary);
                    Assert.AreEqual(expSos.Str("markdownReport", ""), actSos.MarkdownReport);

                    var expFits = expSos["fits"].AsArray();
                    Assert.AreEqual(expFits.Count, actSos.Fits.Count);
                    for (int fi = 0; fi < expFits.Count; fi++)
                    {
                        var ef = expFits[fi];
                        var af = actSos.Fits[fi];
                        Assert.AreEqual(ef.Str("packId", ""), af.PackId);
                        Assert.AreEqual(ef.Str("fitId", ""), af.FitId);
                        Assert.AreEqual(ef.Str("label", ""), af.Label);
                        Assert.AreEqual(ef.Str("unitId", ""), af.UnitId);
                        Assert.AreEqual(ef.Str("screenRating", ""), af.ScreenRating);
                        Assert.AreEqual(ef.Double("screenCapacity", -1), af.ScreenCapacity, 1e-6);
                        Assert.AreEqual(ef.Bool("rcsBalanced", false), af.RcsBalanced);
                        Assert.AreEqual(ef.Int("mountCount", -1), af.MountCount);
                        Assert.AreEqual(ef.Int("resolvedMountCount", -1), af.ResolvedMountCount);
                        Assert.AreEqual(ef.Int("unresolvedMountCount", -1), af.UnresolvedMountCount);
                        Assert.AreEqual(ef.Int("combinedSustainedDpm", -1), af.CombinedSustainedDpm);
                        Assert.AreEqual(ef.Int("fitReadinessScore", -1), af.FitReadinessScore);
                        Assert.AreEqual(ef.Int("packReadinessScore", -1), af.PackReadinessScore);
                        Assert.AreEqual(ef.Bool("packReady", false), af.PackReady);
                    }

                    var expMounts = expSos["mounts"].AsArray();
                    Assert.AreEqual(expMounts.Count, actSos.Mounts.Count);
                    for (int mi = 0; mi < expMounts.Count; mi++)
                    {
                        var em = expMounts[mi];
                        var am = actSos.Mounts[mi];
                        Assert.AreEqual(em.Str("packId", ""), am.PackId);
                        Assert.AreEqual(em.Str("mountId", ""), am.MountId);
                        Assert.AreEqual(em.Str("label", ""), am.Label);
                        Assert.AreEqual(em.Str("familyKind", ""), am.FamilyKind);
                        Assert.AreEqual(em.Int("sustainedDpm", -1), am.SustainedDpm);
                        Assert.AreEqual(em.Double("maxRangeKm", -1), am.MaxRangeKm, 1e-6);
                        Assert.AreEqual(em.Int("fittedSlotCount", -1), am.FittedSlotCount);
                        Assert.AreEqual(em.Int("errorCount", -1), am.ErrorCount);
                        Assert.AreEqual(em.Int("warnCount", -1), am.WarnCount);
                        Assert.AreEqual(em.Int("packReadinessScore", -1), am.PackReadinessScore);
                        Assert.AreEqual(em.Bool("packReady", false), am.PackReady);
                    }

                    var expFinds = expSos["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actSos.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actSos.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actSos.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actSos.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actSos.Findings[fi].Message);
                    }
                }

                AssertSosReport(
                    sosSec["expectedShipped"],
                    TacSimSpaceFitAuditModel.AuditCatalogSpaceOrdnanceSuite(ParseSosPacks(sosSec["shippedSpaceOrdnance"])));
                AssertSosReport(
                    sosSec["expectedDegraded"],
                    TacSimSpaceFitAuditModel.AuditCatalogSpaceOrdnanceSuite(ParseSosPacks(sosSec["degradedSpaceOrdnance"])));
                AssertSosReport(
                    sosSec["expectedFitsOnly"],
                    TacSimSpaceFitAuditModel.AuditCatalogSpaceOrdnanceSuite(ParseSosPacks(sosSec["fitsOnlyHalf"])));
            }

            // Cross-Catalog Goods & Multi-Pack Industry Economy Supply Network Matrix (engine #153)
            {
                var ecnSec = fx["catalogEconomyNetworkMatrix"];
                List<TacSimSupplyChainModel.StudioEconomyNetworkPackInput> ParseEcnPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimSupplyChainModel.StudioEconomyNetworkPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimSupplyChainModel.StudioEconomyNetworkPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertEcnStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertEcnReport(JsonNode expEcn, TacSimSupplyChainModel.StudioCatalogEconomyNetworkReport actEcn)
                {
                    Assert.AreEqual(expEcn.Int("totalPacks", -1), actEcn.TotalPacks);
                    Assert.AreEqual(expEcn.Int("goodsPackCount", -1), actEcn.GoodsPackCount);
                    Assert.AreEqual(expEcn.Int("recipePackCount", -1), actEcn.RecipePackCount);
                    Assert.AreEqual(expEcn.Int("hullPackCount", -1), actEcn.HullPackCount);
                    Assert.AreEqual(expEcn.Int("totalGoods", -1), actEcn.TotalGoods);
                    Assert.AreEqual(expEcn.Int("activeGoodCount", -1), actEcn.ActiveGoodCount);
                    Assert.AreEqual(expEcn.Int("unusedGoodCount", -1), actEcn.UnusedGoodCount);
                    Assert.AreEqual(expEcn.Int("totalRecipes", -1), actEcn.TotalRecipes);
                    Assert.AreEqual(expEcn.Int("standardRecipeCount", -1), actEcn.StandardRecipeCount);
                    Assert.AreEqual(expEcn.Int("hullKitRecipeCount", -1), actEcn.HullKitRecipeCount);
                    Assert.AreEqual(expEcn.Int("rawCount", -1), actEcn.RawCount);
                    Assert.AreEqual(expEcn.Int("intermediateCount", -1), actEcn.IntermediateCount);
                    Assert.AreEqual(expEcn.Int("finishedCount", -1), actEcn.FinishedCount);
                    Assert.AreEqual(expEcn.Int("maxChainDepth", -1), actEcn.MaxChainDepth);
                    Assert.AreEqual(expEcn.Str("deepestCommodityId", ""), actEcn.DeepestCommodityId);
                    Assert.AreEqual(expEcn.Int("chokepointCount", -1), actEcn.ChokepointCount);
                    Assert.AreEqual(expEcn.Int("underwaterCount", -1), actEcn.UnderwaterCount);
                    Assert.AreEqual(expEcn.Int("cycleCount", -1), actEcn.CycleCount);
                    Assert.AreEqual(expEcn.Int("unpricedCount", -1), actEcn.UnpricedCount);
                    AssertEcnStringList(expEcn["facilityTags"], actEcn.FacilityTags);
                    AssertEcnStringList(expEcn["unusedGoodIds"], actEcn.UnusedGoodIds);
                    Assert.AreEqual(expEcn.Int("errorCount", -1), actEcn.ErrorCount);
                    Assert.AreEqual(expEcn.Int("warningCount", -1), actEcn.WarningCount);
                    Assert.AreEqual(expEcn.Int("networkScore", -1), actEcn.NetworkScore);
                    Assert.AreEqual(expEcn.Str("grade", ""), actEcn.Grade);
                    Assert.AreEqual(expEcn.Str("summary", ""), actEcn.Summary);
                    Assert.AreEqual(expEcn.Str("markdownReport", ""), actEcn.MarkdownReport);

                    var expPacks = expEcn["packs"].AsArray();
                    Assert.AreEqual(expPacks.Count, actEcn.Packs.Count);
                    for (int pi = 0; pi < expPacks.Count; pi++)
                    {
                        var ep = expPacks[pi];
                        var ap = actEcn.Packs[pi];
                        Assert.AreEqual(ep.Str("packId", ""), ap.PackId);
                        Assert.AreEqual(ep.Str("packKind", ""), ap.PackKind);
                        Assert.AreEqual(ep.Int("entryCount", -1), ap.EntryCount);
                        Assert.AreEqual(ep.Int("underwaterCount", -1), ap.UnderwaterCount);
                        Assert.AreEqual(ep.Int("unpricedRefCount", -1), ap.UnpricedRefCount);
                        Assert.AreEqual(ep.Double("averageMarginPct", -999), ap.AverageMarginPct, 1e-6);
                        Assert.AreEqual(ep.Int("totalWorkUnits", -1), ap.TotalWorkUnits);
                    }

                    var expFinds = expEcn["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actEcn.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actEcn.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actEcn.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actEcn.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actEcn.Findings[fi].Message);
                    }
                }

                AssertEcnReport(
                    ecnSec["expectedHealthy"],
                    TacSimSupplyChainModel.AuditCatalogEconomyNetwork(ParseEcnPacks(ecnSec["healthyEconomyNetwork"])));
                AssertEcnReport(
                    ecnSec["expectedDegraded"],
                    TacSimSupplyChainModel.AuditCatalogEconomyNetwork(ParseEcnPacks(ecnSec["degradedEconomyNetwork"])));
                AssertEcnReport(
                    ecnSec["expectedGoodsOnly"],
                    TacSimSupplyChainModel.AuditCatalogEconomyNetwork(ParseEcnPacks(ecnSec["goodsOnlyHalf"])));
            }

            // Multi-PR Workspace Wave Stack Exporter & Stacked gh CLI Script Generator (engine #154)
            {
                var wpwSrc = fx["workspacePrWavePlanner"];
                var wseSec = fx["workspacePrWaveStackExport"];
                List<StagedContentFile> ParseWseFiles(JsonNode arrNode)
                {
                    var list = new List<StagedContentFile>();
                    var arr = arrNode.AsArray();
                    for (int fi = 0; fi < arr.Count; fi++)
                    {
                        var fn = arr[fi];
                        var sf = new StagedContentFile
                        {
                            Id = fn.Str("id", ""),
                            RepoPath = fn.Str("repoPath", ""),
                            CurrentDoc = fn["currentDoc"],
                            IsChecked = fn.Bool("checked", false),
                            Digest = fn.Str("digest", ""),
                            IsCascade = fn.Bool("cascade", false),
                            PreserveHistorical = fn.Bool("preserveHistorical", false),
                        };
                        var refs = fn["refusals"].AsArray();
                        if (refs != null)
                        {
                            for (int ri = 0; ri < refs.Count; ri++)
                                sf.Refusals.Add(refs[ri].AsString(""));
                        }
                        list.Add(sf);
                    }
                    return list;
                }
                void AssertWseStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertWseReport(JsonNode expWse, TacSimPrReadinessModel.StudioWorkspacePrWaveStackExportReport actWse)
                {
                    Assert.AreEqual(expWse.Str("baseBranch", ""), actWse.BaseBranch);
                    Assert.AreEqual(expWse.Str("remoteName", ""), actWse.RemoteName);
                    Assert.AreEqual(expWse.Str("contentPrefix", ""), actWse.ContentPrefix);
                    Assert.AreEqual(expWse.Bool("draftPr", false), actWse.DraftPr);
                    Assert.AreEqual(expWse.Int("totalFiles", -1), actWse.TotalFiles);
                    Assert.AreEqual(expWse.Int("totalBytes", -1), actWse.TotalBytes);
                    Assert.AreEqual(expWse.Int("totalWaves", -1), actWse.TotalWaves);
                    Assert.AreEqual(expWse.Int("independentWaveCount", -1), actWse.IndependentWaveCount);
                    Assert.AreEqual(expWse.Int("stackedWaveCount", -1), actWse.StackedWaveCount);
                    Assert.AreEqual(expWse.Int("executableWaveCount", -1), actWse.ExecutableWaveCount);
                    Assert.AreEqual(expWse.Int("blockedWaveCount", -1), actWse.BlockedWaveCount);
                    Assert.AreEqual(expWse.Int("unsignedTotalCount", -1), actWse.UnsignedTotalCount);
                    Assert.AreEqual(expWse.Int("refusedTotalCount", -1), actWse.RefusedTotalCount);
                    Assert.AreEqual(expWse.Bool("readyToExecute", false), actWse.ReadyToExecute);
                    Assert.AreEqual(expWse.Int("errorCount", -1), actWse.ErrorCount);
                    Assert.AreEqual(expWse.Int("warningCount", -1), actWse.WarningCount);
                    Assert.AreEqual(expWse.Int("exportScore", -1), actWse.ExportScore);
                    Assert.AreEqual(expWse.Str("grade", ""), actWse.Grade);
                    Assert.AreEqual(expWse.Str("bashScript", ""), actWse.BashScript);
                    Assert.AreEqual(expWse.Str("powershellScript", ""), actWse.PowershellScript);
                    Assert.AreEqual(expWse.Str("manifestJson", ""), actWse.ManifestJson);
                    Assert.AreEqual(expWse.Str("summary", ""), actWse.Summary);

                    var expSteps = expWse["steps"].AsArray();
                    Assert.AreEqual(expSteps.Count, actWse.Steps.Count);
                    for (int wi = 0; wi < expSteps.Count; wi++)
                    {
                        var es = expSteps[wi];
                        var actStep = actWse.Steps[wi];
                        Assert.AreEqual(es.Int("waveIndex", -1), actStep.WaveIndex);
                        Assert.AreEqual(es.Str("waveId", ""), actStep.WaveId);
                        Assert.AreEqual(es.Str("suggestedBranch", ""), actStep.SuggestedBranch);
                        Assert.AreEqual(es.Str("baseBranch", ""), actStep.BaseBranch);
                        Assert.AreEqual(es.Str("suggestedTitle", ""), actStep.SuggestedTitle);
                        Assert.AreEqual(es.Str("commitMessage", ""), actStep.CommitMessage);
                        AssertWseStringList(es["domains"], actStep.Domains);
                        AssertWseStringList(es["fileIds"], actStep.FileIds);
                        AssertWseStringList(es["repoPaths"], actStep.RepoPaths);
                        AssertWseStringList(es["sourcePaths"], actStep.SourcePaths);
                        Assert.AreEqual(es.Int("fileCount", -1), actStep.FileCount);
                        Assert.AreEqual(es.Int("totalBytes", -1), actStep.TotalBytes);
                        AssertWseStringList(es["requiresWaveIds"], actStep.RequiresWaveIds);
                        Assert.AreEqual(es.Int("unsignedFileCount", -1), actStep.UnsignedFileCount);
                        Assert.AreEqual(es.Int("refusedFileCount", -1), actStep.RefusedFileCount);
                        Assert.AreEqual(es.Bool("readyToOpen", false), actStep.ReadyToOpen);
                        Assert.AreEqual(es.Bool("executable", false), actStep.Executable);
                        Assert.AreEqual(es.Str("stackChainLabel", ""), actStep.StackChainLabel);
                        Assert.AreEqual(es.Str("prBodyMarkdown", ""), actStep.PrBodyMarkdown);
                    }

                    var expFinds = expWse["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actWse.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actWse.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actWse.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actWse.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actWse.Findings[fi].Message);
                    }
                }

                AssertWseReport(
                    wseSec["expectedReadyStack"],
                    TacSimPrReadinessModel.BuildWorkspacePrWaveStackExport(
                        ParseWseFiles(wpwSrc["stackedMultiDomainFiles"]),
                        maxFilesPerWave: 4,
                        splitByDomain: true,
                        baseBranch: "main",
                        draftPr: false));
                AssertWseReport(
                    wseSec["expectedBlockedDraftStack"],
                    TacSimPrReadinessModel.BuildWorkspacePrWaveStackExport(
                        ParseWseFiles(wpwSrc["cyclicRefusedOversizedFiles"]),
                        maxFilesPerWave: 2,
                        splitByDomain: true,
                        baseBranch: "main",
                        draftPr: true));
            }

            // Multi-Pack Station Portfolio & Cast Room-Placement Cross-Catalog Matrix (engine #155)
            {
                var stpmSec = fx["catalogStationPortfolioMatrix"];
                List<TacSimStationReleaseGateModel.StudioStationPortfolioPackInput> ParseStpmPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimStationReleaseGateModel.StudioStationPortfolioPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimStationReleaseGateModel.StudioStationPortfolioPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertStpmStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertStpmReport(JsonNode expStpm, TacSimStationReleaseGateModel.StudioCatalogStationPortfolioMatrixReport actStpm)
                {
                    Assert.AreEqual(expStpm.Int("totalPacks", -1), actStpm.TotalPacks);
                    Assert.AreEqual(expStpm.Int("stationPackCount", -1), actStpm.StationPackCount);
                    Assert.AreEqual(expStpm.Int("castPackCount", -1), actStpm.CastPackCount);
                    Assert.AreEqual(expStpm.Int("readyStationCount", -1), actStpm.ReadyStationCount);
                    Assert.AreEqual(expStpm.Int("blockedStationCount", -1), actStpm.BlockedStationCount);
                    Assert.AreEqual(expStpm.Int("majorHubCount", -1), actStpm.MajorHubCount);
                    Assert.AreEqual(expStpm.Int("populatedHubCount", -1), actStpm.PopulatedHubCount);
                    Assert.AreEqual(expStpm.Int("outpostCount", -1), actStpm.OutpostCount);
                    Assert.AreEqual(expStpm.Int("totalRooms", -1), actStpm.TotalRooms);
                    Assert.AreEqual(expStpm.Int("totalExits", -1), actStpm.TotalExits);
                    Assert.AreEqual(expStpm.Int("averageStationScore", -1), actStpm.AverageStationScore);
                    Assert.AreEqual(expStpm.Int("totalNpcs", -1), actStpm.TotalNpcs);
                    Assert.AreEqual(expStpm.Int("placedNpcCount", -1), actStpm.PlacedNpcCount);
                    Assert.AreEqual(expStpm.Int("orphanNpcCount", -1), actStpm.OrphanNpcCount);
                    Assert.AreEqual(expStpm.Int("errorCount", -1), actStpm.ErrorCount);
                    Assert.AreEqual(expStpm.Int("warningCount", -1), actStpm.WarningCount);
                    Assert.AreEqual(expStpm.Int("portfolioScore", -1), actStpm.PortfolioScore);
                    Assert.AreEqual(expStpm.Str("grade", ""), actStpm.Grade);
                    Assert.AreEqual(expStpm.Str("summary", ""), actStpm.Summary);
                    Assert.AreEqual(expStpm.Str("markdownReport", ""), actStpm.MarkdownReport);

                    var expSts = expStpm["stations"].AsArray();
                    Assert.AreEqual(expSts.Count, actStpm.Stations.Count);
                    for (int si = 0; si < expSts.Count; si++)
                    {
                        var es = expSts[si];
                        var actSt = actStpm.Stations[si];
                        Assert.AreEqual(es.Str("packId", ""), actSt.PackId);
                        Assert.AreEqual(es.Str("stationPackId", ""), actSt.StationPackId);
                        Assert.AreEqual(es.Str("stationName", ""), actSt.StationName);
                        Assert.AreEqual(es.Int("roomCount", -1), actSt.RoomCount);
                        Assert.AreEqual(es.Int("exitCount", -1), actSt.ExitCount);
                        Assert.AreEqual(es.Bool("isMajorHub", false), actSt.IsMajorHub);
                        Assert.AreEqual(es.Int("placedNpcCount", -1), actSt.PlacedNpcCount);
                        Assert.AreEqual(es.Int("readinessScore", -1), actSt.ReadinessScore);
                        Assert.AreEqual(es.Str("grade", ""), actSt.Grade);
                        Assert.AreEqual(es.Bool("readyForRelease", false), actSt.ReadyForRelease);
                        Assert.AreEqual(es.Int("errorCount", -1), actSt.ErrorCount);
                        Assert.AreEqual(es.Int("warningCount", -1), actSt.WarningCount);
                        Assert.AreEqual(es.Int("autoFixableCount", -1), actSt.AutoFixableCount);
                    }

                    var expCasts = expStpm["casts"].AsArray();
                    Assert.AreEqual(expCasts.Count, actStpm.Casts.Count);
                    for (int ci = 0; ci < expCasts.Count; ci++)
                    {
                        var ec = expCasts[ci];
                        var ac = actStpm.Casts[ci];
                        Assert.AreEqual(ec.Str("packId", ""), ac.PackId);
                        Assert.AreEqual(ec.Int("npcCount", -1), ac.NpcCount);
                        Assert.AreEqual(ec.Int("placedNpcCount", -1), ac.PlacedNpcCount);
                        Assert.AreEqual(ec.Int("orphanNpcCount", -1), ac.OrphanNpcCount);
                        AssertStpmStringList(ec["targetStationPackIds"], ac.TargetStationPackIds);
                    }

                    var expFinds = expStpm["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actStpm.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actStpm.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actStpm.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actStpm.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actStpm.Findings[fi].Message);
                    }
                }

                AssertStpmReport(
                    stpmSec["expectedHealthy"],
                    TacSimStationReleaseGateModel.AuditCatalogStationPortfolioMatrix(ParseStpmPacks(stpmSec["healthyHubAndOutpost"]), null));
                // These stations require no region pack, and two have no ground, footprint or dock. Those are
                // atlas errors, but not the faults that this portfolio is about.
                foreach (var pack in stpmSec["degradedPortfolio"].AsArray())
                {
                    var spmDoc = pack["doc"];
                    if (spmDoc["manifest"].Str("kind") != "atlas_neighborhood") continue;
                    var spmEntries = spmDoc["entries"];
                    if (!spmEntries.ContainsKey("neighborhood"))
                    {
                        foreach (var room in spmEntries.AsObject())
                        {
                            if (room.Value.Str("kind") != "room") continue;
                            var bare = JsonNode.Parse(@"{ ""footprint"": { ""rect"": [[0, 0], [20, 20]] }, ""markers"": [""port.dock""] }");
                            bare["name"] = room.Value["def"]["name"];
                            bare["desc"] = room.Value["def"]["desc"];
                            room.Value["def"] = bare;
                        }
                        spmEntries["neighborhood"] = JsonNode.Parse(@"{ ""kind"": ""neighborhood"", ""def"": {
                            ""name"": ""neighborhood.dup_outpost"", ""region"": ""region.dup_outpost"", ""locality"": ""locality.dup_outpost"",
                            ""setting"": ""station"", ""room_budget"": { ""target"": 4, ""maximum"": 8 },
                            ""footprint"": [[0, 0], [300, 0], [300, 300], [0, 300]] } }");
                    }
                    var spmNeed = JsonNode.Parse(@"[{ ""version"": 1 }]");
                    spmNeed[0]["id"] = spmEntries["neighborhood"]["def"]["region"];
                    spmDoc["manifest"]["requires"] = spmNeed;
                }
                AssertStpmReport(
                    stpmSec["expectedDegraded"],
                    TacSimStationReleaseGateModel.AuditCatalogStationPortfolioMatrix(ParseStpmPacks(stpmSec["degradedPortfolio"]), null));
                AssertStpmReport(
                    stpmSec["expectedStationsOnly"],
                    TacSimStationReleaseGateModel.AuditCatalogStationPortfolioMatrix(ParseStpmPacks(stpmSec["stationsOnlyHalf"]), null));
            }

            // Multi-Pack Ground Ballistics, Ammunition, Compute Core & Power Plant Support Suite Matrix (engine #156)
            {
                var bpsSec = fx["catalogBallisticsPowerSuiteMatrix"];
                List<TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput> ParseBpsPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertBpsStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertBpsReport(JsonNode expBps, TacSimBallisticsPowerModel.StudioCatalogBallisticsPowerSuiteReport actBps)
                {
                    Assert.AreEqual(expBps.Int("totalSupportPacks", -1), actBps.TotalSupportPacks);
                    Assert.AreEqual(expBps.Int("readyPackCount", -1), actBps.ReadyPackCount);
                    Assert.AreEqual(expBps.Int("blockedPackCount", -1), actBps.BlockedPackCount);
                    Assert.AreEqual(expBps.Int("resolutionCount", -1), actBps.ResolutionCount);
                    Assert.AreEqual(expBps.Int("ammunitionCount", -1), actBps.AmmunitionCount);
                    Assert.AreEqual(expBps.Int("coreCount", -1), actBps.CoreCount);
                    Assert.AreEqual(expBps.Int("plantCount", -1), actBps.PlantCount);
                    Assert.AreEqual(expBps.Int("totalSupportEntries", -1), actBps.TotalSupportEntries);
                    AssertBpsStringList(expBps["coveredPenetrationClasses"], actBps.CoveredPenetrationClasses);
                    AssertBpsStringList(expBps["missingPenetrationClasses"], actBps.MissingPenetrationClasses);
                    AssertBpsStringList(expBps["coveredCoreClasses"], actBps.CoveredCoreClasses);
                    AssertBpsStringList(expBps["missingCoreClasses"], actBps.MissingCoreClasses);
                    Assert.AreEqual(expBps.Bool("hasGovernedCore", false), actBps.HasGovernedCore);
                    Assert.AreEqual(expBps.Bool("hasUngovernedCore", false), actBps.HasUngovernedCore);
                    AssertBpsStringList(expBps["coveredPlantTiers"], actBps.CoveredPlantTiers);
                    AssertBpsStringList(expBps["missingPlantTiers"], actBps.MissingPlantTiers);
                    Assert.AreEqual(expBps.Int("totalWeaponsChecked", -1), actBps.TotalWeaponsChecked);
                    Assert.AreEqual(expBps.Int("linkedWeaponAmmoCount", -1), actBps.LinkedWeaponAmmoCount);
                    Assert.AreEqual(expBps.Int("unresolvedWeaponAmmoCount", -1), actBps.UnresolvedWeaponAmmoCount);
                    AssertBpsStringList(expBps["unusedAmmoIds"], actBps.UnusedAmmoIds);
                    Assert.AreEqual(expBps.Int("errorCount", -1), actBps.ErrorCount);
                    Assert.AreEqual(expBps.Int("warningCount", -1), actBps.WarningCount);
                    Assert.AreEqual(expBps.Int("suiteScore", -1), actBps.SuiteScore);
                    Assert.AreEqual(expBps.Str("grade", ""), actBps.Grade);
                    Assert.AreEqual(expBps.Str("summary", ""), actBps.Summary);
                    Assert.AreEqual(expBps.Str("markdownReport", ""), actBps.MarkdownReport);

                    var expPacks = expBps["packs"].AsArray();
                    Assert.AreEqual(expPacks.Count, actBps.Packs.Count);
                    for (int pi = 0; pi < expPacks.Count; pi++)
                    {
                        var ep = expPacks[pi];
                        var ap = actBps.Packs[pi];
                        Assert.AreEqual(ep.Str("packId", ""), ap.PackId);
                        Assert.AreEqual(ep.Int("resolutionCount", -1), ap.ResolutionCount);
                        Assert.AreEqual(ep.Int("ammunitionCount", -1), ap.AmmunitionCount);
                        Assert.AreEqual(ep.Int("coreCount", -1), ap.CoreCount);
                        Assert.AreEqual(ep.Int("plantCount", -1), ap.PlantCount);
                        Assert.AreEqual(ep.Int("entryCount", -1), ap.EntryCount);
                        Assert.AreEqual(ep.Int("readinessScore", -1), ap.ReadinessScore);
                        Assert.AreEqual(ep.Str("grade", ""), ap.Grade);
                        Assert.AreEqual(ep.Bool("readyForRelease", false), ap.ReadyForRelease);
                        Assert.AreEqual(ep.Int("errorCount", -1), ap.ErrorCount);
                        Assert.AreEqual(ep.Int("warningCount", -1), ap.WarningCount);
                    }

                    var expFinds = expBps["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actBps.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actBps.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actBps.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actBps.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actBps.Findings[fi].Message);
                    }
                }

                AssertBpsReport(
                    bpsSec["expectedShipped"],
                    TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(ParseBpsPacks(bpsSec["shippedSupportAndWeapons"])));
                AssertBpsReport(
                    bpsSec["expectedDegraded"],
                    TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(ParseBpsPacks(bpsSec["degradedSupportSuite"])));
            }

            // Multi-Pack Relay Infrastructure, Service Tariff & Governed Hardware Ecosystem Matrix (engine #157)
            {
                var rheSec = fx["catalogRelayHardwareEcosystemMatrix"];
                var rheGoods = new List<StudioGoodEntry>();
                var rheGoodsArr = rheSec["goodsCatalog"].AsArray();
                for (int gi = 0; gi < rheGoodsArr.Count; gi++)
                {
                    var gn = rheGoodsArr[gi];
                    rheGoods.Add(new StudioGoodEntry
                    {
                        Id = gn.Str("id", ""),
                        Label = gn.Str("label", ""),
                        Family = gn.Str("family", ""),
                        ReferenceMajor = gn.Double("reference_major", 0.0),
                    });
                }

                List<TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput> ParseRhePacks(JsonNode arrNode)
                {
                    var list = new List<TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertRheStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertRheReport(JsonNode expRhe, TacSimHardwareRelayModel.StudioCatalogRelayHardwareEcosystemReport actRhe)
                {
                    Assert.AreEqual(expRhe.Int("totalEcosystemPacks", -1), actRhe.TotalEcosystemPacks);
                    Assert.AreEqual(expRhe.Int("activePackCount", -1), actRhe.ActivePackCount);
                    Assert.AreEqual(expRhe.Int("historicalSnapshotCount", -1), actRhe.HistoricalSnapshotCount);
                    Assert.AreEqual(expRhe.Int("readyPackCount", -1), actRhe.ReadyPackCount);
                    Assert.AreEqual(expRhe.Int("blockedPackCount", -1), actRhe.BlockedPackCount);
                    Assert.AreEqual(expRhe.Int("relayNetworkCount", -1), actRhe.RelayNetworkCount);
                    Assert.AreEqual(expRhe.Int("relayServiceCount", -1), actRhe.RelayServiceCount);
                    Assert.AreEqual(expRhe.Int("relayManufactureCount", -1), actRhe.RelayManufactureCount);
                    Assert.AreEqual(expRhe.Int("governedHardwareCount", -1), actRhe.GovernedHardwareCount);
                    Assert.AreEqual(expRhe.Int("activeRelayNodeCount", -1), actRhe.ActiveRelayNodeCount);
                    Assert.AreEqual(expRhe.Int("activeRelayPairCount", -1), actRhe.ActiveRelayPairCount);
                    Assert.AreEqual(expRhe.Int("activeTotalBandwidth", -1), actRhe.ActiveTotalBandwidth);
                    Assert.AreEqual(expRhe.Int("activeCoveredRoomCount", -1), actRhe.ActiveCoveredRoomCount);
                    Assert.AreEqual(expRhe.Int("distinctStationsCovered", -1), actRhe.DistinctStationsCovered);
                    Assert.AreEqual(expRhe.Int("verifiedStationRoomRefs", -1), actRhe.VerifiedStationRoomRefs);
                    Assert.AreEqual(expRhe.Int("brokenStationRoomRefs", -1), actRhe.BrokenStationRoomRefs);
                    Assert.AreEqual(expRhe.Int("billingGovernmentCount", -1), actRhe.BillingGovernmentCount);
                    AssertRheStringList(expRhe["relayManufactureProducts"], actRhe.RelayManufactureProducts);
                    Assert.AreEqual(expRhe.Int("totalMonthlyHardwareDies", -1), actRhe.TotalMonthlyHardwareDies);
                    Assert.AreEqual(expRhe.Int("errorCount", -1), actRhe.ErrorCount);
                    Assert.AreEqual(expRhe.Int("warningCount", -1), actRhe.WarningCount);
                    Assert.AreEqual(expRhe.Int("ecosystemScore", -1), actRhe.EcosystemScore);
                    Assert.AreEqual(expRhe.Str("grade", ""), actRhe.Grade);
                    Assert.AreEqual(expRhe.Str("summary", ""), actRhe.Summary);
                    Assert.AreEqual(expRhe.Str("markdownReport", ""), actRhe.MarkdownReport);

                    var expPacks = expRhe["packs"].AsArray();
                    Assert.AreEqual(expPacks.Count, actRhe.Packs.Count);
                    for (int pi = 0; pi < expPacks.Count; pi++)
                    {
                        var ep = expPacks[pi];
                        var ap = actRhe.Packs[pi];
                        Assert.AreEqual(ep.Str("packId", ""), ap.PackId);
                        Assert.AreEqual(ep.Str("role", ""), ap.Role);
                        Assert.AreEqual(ep.Str("manifestId", ""), ap.ManifestId);
                        Assert.AreEqual(ep.Int("manifestVersion", -1), ap.ManifestVersion);
                        Assert.AreEqual(ep.Bool("isHistoricalSnapshot", false), ap.IsHistoricalSnapshot);
                        Assert.AreEqual(ep.Int("nodeCount", -1), ap.NodeCount);
                        Assert.AreEqual(ep.Int("pairCount", -1), ap.PairCount);
                        Assert.AreEqual(ep.Int("bandwidthUnitsPerSec", -1), ap.BandwidthUnitsPerSec);
                        Assert.AreEqual(ep.Int("coveredRoomCount", -1), ap.CoveredRoomCount);
                        Assert.AreEqual(ep.Int("failoverResiliencePct", -1), ap.FailoverResiliencePct);
                        Assert.AreEqual(ep.Int("billingGovernmentCount", -1), ap.BillingGovernmentCount);
                        Assert.AreEqual(ep.Int("recipeCount", -1), ap.RecipeCount);
                        Assert.AreEqual(ep.Int("monthlyDies", -1), ap.MonthlyDies);
                        Assert.AreEqual(ep.Int("readinessScore", -1), ap.ReadinessScore);
                        Assert.AreEqual(ep.Str("grade", ""), ap.Grade);
                        Assert.AreEqual(ep.Bool("readyForRelease", false), ap.ReadyForRelease);
                        Assert.AreEqual(ep.Int("errorCount", -1), ap.ErrorCount);
                        Assert.AreEqual(ep.Int("warningCount", -1), ap.WarningCount);
                    }

                    var expFinds = expRhe["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actRhe.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actRhe.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actRhe.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actRhe.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actRhe.Findings[fi].Message);
                    }
                }

                AssertRheReport(
                    rheSec["expectedShipped"],
                    TacSimHardwareRelayModel.AuditCatalogRelayHardwareEcosystem(ParseRhePacks(rheSec["shippedInfrastructure"]), rheGoods));
                AssertRheReport(
                    rheSec["expectedDegraded"],
                    TacSimHardwareRelayModel.AuditCatalogRelayHardwareEcosystem(ParseRhePacks(rheSec["degradedInfrastructure"]), rheGoods));
                AssertRheReport(
                    rheSec["expectedPartialServiceOnly"],
                    TacSimHardwareRelayModel.AuditCatalogRelayHardwareEcosystem(ParseRhePacks(rheSec["partialServiceOnly"]), rheGoods));
            }

            // Multi-Pack Passenger, Crew & Corridor Traffic Charter Portfolio Matrix (engine #158)
            {
                var cpmSec = fx["catalogCharterPortfolioMatrix"];
                List<TacSimCharterContractAuditModel.StudioCharterPortfolioPackInput> ParseCpmPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimCharterContractAuditModel.StudioCharterPortfolioPackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimCharterContractAuditModel.StudioCharterPortfolioPackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertCpmStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertCpmReport(JsonNode expCpm, TacSimCharterContractAuditModel.StudioCatalogCharterPortfolioReport actCpm)
                {
                    Assert.AreEqual(expCpm.Int("totalCharterPacks", -1), actCpm.TotalCharterPacks);
                    Assert.AreEqual(expCpm.Int("activePackCount", -1), actCpm.ActivePackCount);
                    Assert.AreEqual(expCpm.Int("historicalSnapshotCount", -1), actCpm.HistoricalSnapshotCount);
                    Assert.AreEqual(expCpm.Int("readyPackCount", -1), actCpm.ReadyPackCount);
                    Assert.AreEqual(expCpm.Int("blockedPackCount", -1), actCpm.BlockedPackCount);
                    Assert.AreEqual(expCpm.Int("corridorPacksLinked", -1), actCpm.CorridorPacksLinked);
                    Assert.AreEqual(expCpm.Int("activeCrewCount", -1), actCpm.ActiveCrewCount);
                    Assert.AreEqual(expCpm.Int("activePassengerCount", -1), actCpm.ActivePassengerCount);
                    Assert.AreEqual((long)expCpm.Int("totalActiveFundingCr", -1), actCpm.TotalActiveFundingCr);
                    AssertCpmStringList(expCpm["coveredDuties"], actCpm.CoveredDuties);
                    AssertCpmStringList(expCpm["missingDuties"], actCpm.MissingDuties);
                    AssertCpmStringList(expCpm["activeRouteLegs"], actCpm.ActiveRouteLegs);
                    AssertCpmStringList(expCpm["oneWayRouteLegs"], actCpm.OneWayRouteLegs);
                    Assert.AreEqual(expCpm.Int("returnSymmetryPct", -1), actCpm.ReturnSymmetryPct);
                    Assert.AreEqual(expCpm.Int("routablePassengerCount", -1), actCpm.RoutablePassengerCount);
                    Assert.AreEqual(expCpm.Int("unroutablePassengerCount", -1), actCpm.UnroutablePassengerCount);
                    AssertCpmStringList(expCpm["distinctActivePorts"], actCpm.DistinctActivePorts);
                    Assert.AreEqual(expCpm.Int("errorCount", -1), actCpm.ErrorCount);
                    Assert.AreEqual(expCpm.Int("warningCount", -1), actCpm.WarningCount);
                    Assert.AreEqual(expCpm.Int("portfolioScore", -1), actCpm.PortfolioScore);
                    Assert.AreEqual(expCpm.Str("grade", ""), actCpm.Grade);
                    Assert.AreEqual(expCpm.Str("summary", ""), actCpm.Summary);
                    Assert.AreEqual(expCpm.Str("markdownReport", ""), actCpm.MarkdownReport);

                    var expPacks = expCpm["packs"].AsArray();
                    Assert.AreEqual(expPacks.Count, actCpm.Packs.Count);
                    for (int pi = 0; pi < expPacks.Count; pi++)
                    {
                        var ep = expPacks[pi];
                        var ap = actCpm.Packs[pi];
                        Assert.AreEqual(ep.Str("packId", ""), ap.PackId);
                        Assert.AreEqual(ep.Str("manifestId", ""), ap.ManifestId);
                        Assert.AreEqual(ep.Int("manifestVersion", -1), ap.ManifestVersion);
                        Assert.AreEqual(ep.Bool("isHistoricalSnapshot", false), ap.IsHistoricalSnapshot);
                        Assert.AreEqual(ep.Int("crewCount", -1), ap.CrewCount);
                        Assert.AreEqual(ep.Int("passengerCount", -1), ap.PassengerCount);
                        Assert.AreEqual((long)ep.Int("totalPassengerFundingCr", -1), ap.TotalPassengerFundingCr);
                        Assert.AreEqual(ep.Int("contractScore", -1), ap.ContractScore);
                        Assert.AreEqual(ep.Str("grade", ""), ap.Grade);
                        Assert.AreEqual(ep.Bool("readyForRelease", false), ap.ReadyForRelease);
                        Assert.AreEqual(ep.Int("errorCount", -1), ap.ErrorCount);
                        Assert.AreEqual(ep.Int("warningCount", -1), ap.WarningCount);
                    }

                    var expFinds = expCpm["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actCpm.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actCpm.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actCpm.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actCpm.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actCpm.Findings[fi].Message);
                    }
                }

                AssertCpmReport(
                    cpmSec["expectedShipped"],
                    TacSimCharterContractAuditModel.AuditCatalogCharterPortfolio(ParseCpmPacks(cpmSec["shippedPortfolio"]), null));
                AssertCpmReport(
                    cpmSec["expectedDegraded"],
                    TacSimCharterContractAuditModel.AuditCatalogCharterPortfolio(ParseCpmPacks(cpmSec["degradedPortfolio"]), null));
                AssertCpmReport(
                    cpmSec["expectedCrewOnly"],
                    TacSimCharterContractAuditModel.AuditCatalogCharterPortfolio(ParseCpmPacks(cpmSec["crewOnlyHalf"]), null));
            }

            // Multi-Pack Surface Mining Triad, Resource Table & Workshop/Cab Field-Ops Suite Matrix (engine #159)
            {
                var fosSec = fx["catalogFieldOpsSuiteMatrix"];
                List<TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput> ParseFosPacks(JsonNode arrNode)
                {
                    var list = new List<TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput>();
                    var arr = arrNode.AsArray();
                    for (int pi = 0; pi < arr.Count; pi++)
                    {
                        var pn = arr[pi];
                        list.Add(new TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput
                        {
                            PackId = pn.Str("packId", ""),
                            Doc = pn["doc"],
                        });
                    }
                    return list;
                }
                void AssertFosStringList(JsonNode expArrNode, List<string> actList)
                {
                    var arr = expArrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertFosReport(JsonNode expFos, TacSimResourceToolAuditModel.StudioCatalogFieldOpsSuiteReport actFos)
                {
                    Assert.AreEqual(expFos.Int("totalFieldOpsPacks", -1), actFos.TotalFieldOpsPacks);
                    Assert.AreEqual(expFos.Int("readyPackCount", -1), actFos.ReadyPackCount);
                    Assert.AreEqual(expFos.Int("blockedPackCount", -1), actFos.BlockedPackCount);
                    Assert.AreEqual(expFos.Int("toolPackCount", -1), actFos.ToolPackCount);
                    Assert.AreEqual(expFos.Int("resourceTableCount", -1), actFos.ResourceTableCount);
                    Assert.AreEqual(expFos.Int("workshopTariffCount", -1), actFos.WorkshopTariffCount);
                    Assert.AreEqual(expFos.Int("cabTemplatesCount", -1), actFos.CabTemplatesCount);
                    AssertFosStringList(expFos["coveredToolRoles"], actFos.CoveredToolRoles);
                    AssertFosStringList(expFos["missingToolRoles"], actFos.MissingToolRoles);
                    Assert.AreEqual(expFos.Int("totalResourcesDefined", -1), actFos.TotalResourcesDefined);
                    Assert.AreEqual(expFos.Int("templatedGroundUnits", -1), actFos.TemplatedGroundUnits);
                    Assert.AreEqual(expFos.Int("pairedBatteryUsableCu", -1), actFos.PairedBatteryUsableCu);
                    Assert.AreEqual(expFos.Int("pairedDrillCycles", -1), actFos.PairedDrillCycles);
                    Assert.AreEqual(expFos.Int("pairedRichOrePerSortieT", -1), actFos.PairedRichOrePerSortieT);
                    Assert.AreEqual(expFos.Double("pairedSortieHours", -1.0), actFos.PairedSortieHours, 0.001);
                    Assert.AreEqual(expFos.Int("pairedScansPerBattery", -1), actFos.PairedScansPerBattery);
                    Assert.AreEqual(expFos.Int("pairedSoundingsPerBattery", -1), actFos.PairedSoundingsPerBattery);
                    Assert.AreEqual(expFos.Int("workshopMaxRefitCr", -1), actFos.WorkshopMaxRefitCr);
                    Assert.AreEqual(expFos.Bool("workshopWithinBayCeiling", false), actFos.WorkshopWithinBayCeiling);
                    Assert.AreEqual(expFos.Int("errorCount", -1), actFos.ErrorCount);
                    Assert.AreEqual(expFos.Int("warningCount", -1), actFos.WarningCount);
                    Assert.AreEqual(expFos.Int("suiteScore", -1), actFos.SuiteScore);
                    Assert.AreEqual(expFos.Str("grade", ""), actFos.Grade);
                    Assert.AreEqual(expFos.Str("summary", ""), actFos.Summary);
                    Assert.AreEqual(expFos.Str("markdownReport", ""), actFos.MarkdownReport);

                    var expPacks = expFos["packs"].AsArray();
                    Assert.AreEqual(expPacks.Count, actFos.Packs.Count);
                    for (int pi = 0; pi < expPacks.Count; pi++)
                    {
                        var ep = expPacks[pi];
                        var ap = actFos.Packs[pi];
                        Assert.AreEqual(ep.Str("packId", ""), ap.PackId);
                        Assert.AreEqual(ep.Str("role", ""), ap.Role);
                        Assert.AreEqual(ep.Str("subKind", ""), ap.SubKind);
                        Assert.AreEqual(ep.Int("itemCount", -1), ap.ItemCount);
                        Assert.AreEqual(ep.Int("readinessScore", -1), ap.ReadinessScore);
                        Assert.AreEqual(ep.Str("grade", ""), ap.Grade);
                        Assert.AreEqual(ep.Bool("readyForRelease", false), ap.ReadyForRelease);
                        Assert.AreEqual(ep.Int("errorCount", -1), ap.ErrorCount);
                        Assert.AreEqual(ep.Int("warningCount", -1), ap.WarningCount);
                    }

                    var expFinds = expFos["findings"].AsArray();
                    Assert.AreEqual(expFinds.Count, actFos.Findings.Count);
                    for (int fi = 0; fi < expFinds.Count; fi++)
                    {
                        Assert.AreEqual(expFinds[fi].Str("severity", ""), actFos.Findings[fi].Severity);
                        Assert.AreEqual(expFinds[fi].Str("code", ""), actFos.Findings[fi].Code);
                        Assert.AreEqual(expFinds[fi].Str("targetId", ""), actFos.Findings[fi].TargetId);
                        Assert.AreEqual(expFinds[fi].Str("message", ""), actFos.Findings[fi].Message);
                    }
                }

                AssertFosReport(
                    fosSec["expectedShipped"],
                    TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(ParseFosPacks(fosSec["shippedFieldOpsSuite"]), null, null));
                AssertFosReport(
                    fosSec["expectedDegraded"],
                    TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(ParseFosPacks(fosSec["degradedFieldOpsSuite"]), null, null));
                AssertFosReport(
                    fosSec["expectedResourcesOnly"],
                    TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(ParseFosPacks(fosSec["resourcesOnlyHalf"]), null, null));
            }

            // Unified 15-Domain Cross-Pack Executive Catalog Matrix, Release Dossier & Remediation Plan (engines #160/#161)
            {
                var ecmSec = fx["workspaceCatalogExecutiveMatrix"];
                void AppendEcmPackSuites(List<StagedContentFile> dst, HashSet<string> seen, params JsonNode[] suiteArrays)
                {
                    for (int si = 0; si < suiteArrays.Length; si++)
                    {
                        var arr = suiteArrays[si].AsArray();
                        for (int ei = 0; ei < arr.Count; ei++)
                        {
                            var it = arr[ei];
                            string pid = it.Str("packId", "");
                            if (!seen.Add(pid)) continue;
                            dst.Add(new StagedContentFile
                            {
                                Id = pid,
                                RepoPath = "",
                                CurrentDoc = it["doc"],
                            });
                        }
                    }
                }
                void AppendEcmFiles(List<StagedContentFile> dst, HashSet<string> seen, JsonNode arrNode)
                {
                    var arr = arrNode.AsArray();
                    for (int ei = 0; ei < arr.Count; ei++)
                    {
                        var it = arr[ei];
                        string pid = it.Str("id", "");
                        if (!seen.Add(pid)) continue;
                        dst.Add(new StagedContentFile
                        {
                            Id = pid,
                            RepoPath = it.Str("repoPath", ""),
                            CurrentDoc = it["currentDoc"],
                        });
                    }
                }
                void AppendEcmMindBundles(List<StagedContentFile> dst, HashSet<string> seen, JsonNode bundlesNode)
                {
                    var arr = bundlesNode.AsArray();
                    for (int bi = 0; bi < arr.Count; bi++)
                    {
                        var b = arr[bi];
                        string bid = b.Str("id", "");
                        var man = b["manifestDoc"];
                        if (man != null && !man.IsNull && seen.Add(bid + ".manifest"))
                        {
                            dst.Add(new StagedContentFile
                            {
                                Id = bid + ".manifest",
                                RepoPath = "minds/" + bid + ".manifest.json",
                                CurrentDoc = man,
                            });
                        }
                        var env = b["envelopeDoc"];
                        if (env != null && !env.IsNull && seen.Add(bid + ".envelope"))
                        {
                            dst.Add(new StagedContentFile
                            {
                                Id = bid + ".envelope",
                                RepoPath = "minds/" + bid + ".envelope.json",
                                CurrentDoc = env,
                            });
                        }
                        var src = b["scriptSource"];
                        if (src != null && src.Kind == JsonKind.String && seen.Add(bid + ".script"))
                        {
                            var sObj = JsonNode.NewObject();
                            sObj["kind"] = JsonNode.FromString("mind_script");
                            sObj["source"] = JsonNode.FromString(src.AsString(""));
                            dst.Add(new StagedContentFile
                            {
                                Id = bid + ".script",
                                RepoPath = "minds/" + bid + ".rhai",
                                CurrentDoc = sObj,
                            });
                        }
                    }
                }
                void AssertEcmReport(
                    JsonNode expEcm,
                    TacSimWorkspaceQualityRollupModel.StudioWorkspaceCatalogExecutiveMatrixReport actEcm)
                {
                    Assert.AreEqual(expEcm.Int("totalSupportedDomains", -1), actEcm.TotalSupportedDomains);
                    Assert.AreEqual(expEcm.Int("totalStagedFiles", -1), actEcm.TotalStagedFiles);
                    Assert.AreEqual(expEcm.Int("evaluatedDomainCount", -1), actEcm.EvaluatedDomainCount);
                    Assert.AreEqual(expEcm.Int("passingDomainCount", -1), actEcm.PassingDomainCount);
                    Assert.AreEqual(expEcm.Int("warningDomainCount", -1), actEcm.WarningDomainCount);
                    Assert.AreEqual(expEcm.Int("blockedDomainCount", -1), actEcm.BlockedDomainCount);
                    Assert.AreEqual(expEcm.Int("totalErrors", -1), actEcm.TotalErrors);
                    Assert.AreEqual(expEcm.Int("totalWarnings", -1), actEcm.TotalWarnings);
                    Assert.AreEqual(expEcm.Int("averageDomainScore", -1), actEcm.AverageDomainScore);
                    Assert.AreEqual(expEcm.Int("lowestDomainScore", -1), actEcm.LowestDomainScore);
                    Assert.AreEqual(expEcm.Int("executiveScore", -1), actEcm.ExecutiveScore);
                    Assert.AreEqual(expEcm.Str("grade", ""), actEcm.Grade);
                    Assert.AreEqual(expEcm.Str("verdict", ""), actEcm.Verdict);
                    Assert.AreEqual(expEcm.Int("autoHealableActionCount", -1), actEcm.AutoHealableActionCount);
                    Assert.AreEqual(expEcm.Int("manualActionCount", -1), actEcm.ManualActionCount);
                    Assert.AreEqual(expEcm.Str("summary", ""), actEcm.Summary);
                    Assert.AreEqual(expEcm.Str("markdownDossier", ""), actEcm.MarkdownDossier);

                    var expDoms = expEcm["domains"].AsArray();
                    Assert.AreEqual(expDoms.Count, actEcm.Domains.Count);
                    for (int di = 0; di < expDoms.Count; di++)
                    {
                        var ed = expDoms[di];
                        var ad = actEcm.Domains[di];
                        Assert.AreEqual(ed.Str("domainId", ""), ad.DomainId);
                        Assert.AreEqual(ed.Str("label", ""), ad.Label);
                        Assert.AreEqual(ed.Int("packCount", -1), ad.PackCount);
                        Assert.AreEqual(ed.Int("score", -1), ad.Score);
                        Assert.AreEqual(ed.Str("grade", ""), ad.Grade);
                        Assert.AreEqual(ed.Int("errorCount", -1), ad.ErrorCount);
                        Assert.AreEqual(ed.Int("warningCount", -1), ad.WarningCount);
                        Assert.AreEqual(ed.Str("status", ""), ad.Status);
                        Assert.AreEqual(ed.Str("summary", ""), ad.Summary);
                    }

                    var expBlks = expEcm["topBlockers"].AsArray();
                    Assert.AreEqual(expBlks.Count, actEcm.TopBlockers.Count);
                    for (int bi = 0; bi < expBlks.Count; bi++)
                    {
                        var eb = expBlks[bi];
                        var ab = actEcm.TopBlockers[bi];
                        Assert.AreEqual(eb.Str("domainId", ""), ab.DomainId);
                        Assert.AreEqual(eb.Str("domainLabel", ""), ab.DomainLabel);
                        Assert.AreEqual(eb.Str("severity", ""), ab.Severity);
                        Assert.AreEqual(eb.Str("code", ""), ab.Code);
                        Assert.AreEqual(eb.Str("targetId", ""), ab.TargetId);
                        Assert.AreEqual(eb.Str("message", ""), ab.Message);
                    }

                    var expRems = expEcm["remediationPlan"].AsArray();
                    Assert.AreEqual(expRems.Count, actEcm.RemediationPlan.Count);
                    for (int ri = 0; ri < expRems.Count; ri++)
                    {
                        var er = expRems[ri];
                        var ar = actEcm.RemediationPlan[ri];
                        Assert.AreEqual(er.Str("priority", ""), ar.Priority);
                        Assert.AreEqual(er.Str("domainId", ""), ar.DomainId);
                        Assert.AreEqual(er.Str("domainLabel", ""), ar.DomainLabel);
                        Assert.AreEqual(er.Str("targetId", ""), ar.TargetId);
                        Assert.AreEqual(er.Str("code", ""), ar.Code);
                        Assert.AreEqual(er.Bool("autoHealable", false), ar.AutoHealable);
                        Assert.AreEqual(er.Str("recommendedStep", ""), ar.RecommendedStep);
                    }
                }

                var ecmAllFifteen = new List<StagedContentFile>();
                var seen15 = new HashSet<string>(StringComparer.Ordinal);
                AppendEcmPackSuites(ecmAllFifteen, seen15,
                    fx["catalogWeaponArsenalMatrix"]["balancedArsenal"],
                    fx["catalogSensorEwSuiteMatrix"]["shippedTriadPacks"],
                    fx["catalogUnitFleetMatrix"]["representativeSixClassFleet"],
                    fx["catalogSpaceOrdnanceSuiteMatrix"]["shippedSpaceOrdnance"],
                    fx["catalogEconomyNetworkMatrix"]["healthyEconomyNetwork"],
                    fx["catalogStationPortfolioMatrix"]["healthyHubAndOutpost"],
                    fx["catalogBallisticsPowerSuiteMatrix"]["shippedSupportAndWeapons"],
                    fx["catalogRelayHardwareEcosystemMatrix"]["shippedInfrastructure"],
                    fx["catalogCharterPortfolioMatrix"]["shippedPortfolio"],
                    fx["catalogFieldOpsSuiteMatrix"]["shippedFieldOpsSuite"]);
                AppendEcmFiles(ecmAllFifteen, seen15, ecmSec["sampleQuestFiles"]);
                AppendEcmPackSuites(ecmAllFifteen, seen15, fx["catalogRegionAtlasMatrix"]["diverseHealthyPacks"]);
                AppendEcmMindBundles(ecmAllFifteen, seen15, fx["mindDoctrineFleetMatrix"]["healthyBundles"]);
                AppendEcmPackSuites(ecmAllFifteen, seen15,
                    fx["encounterPortfolioMatrix"]["healthyPortfolio"],
                    fx["arenaSuiteBenchmark"]["diverseHealthyPacks"]);

                var ecmReady = new List<StagedContentFile>();
                var seenReady = new HashSet<string>(StringComparer.Ordinal);
                AppendEcmPackSuites(ecmReady, seenReady,
                    fx["catalogSensorEwSuiteMatrix"]["shippedTriadPacks"],
                    fx["catalogUnitFleetMatrix"]["representativeSixClassFleet"],
                    fx["catalogSpaceOrdnanceSuiteMatrix"]["shippedSpaceOrdnance"],
                    fx["arenaSuiteBenchmark"]["diverseHealthyPacks"]);

                var ecmCond = new List<StagedContentFile>();
                var seenCond = new HashSet<string>(StringComparer.Ordinal);
                AppendEcmPackSuites(ecmCond, seenCond,
                    fx["catalogWeaponArsenalMatrix"]["balancedArsenal"],
                    fx["catalogSensorEwSuiteMatrix"]["partialSightOnlyPacks"]);

                var ecmBlocked = new List<StagedContentFile>();
                var seenBlocked = new HashSet<string>(StringComparer.Ordinal);
                AppendEcmPackSuites(ecmBlocked, seenBlocked,
                    fx["catalogWeaponArsenalMatrix"]["degradedArsenal"],
                    fx["catalogFieldOpsSuiteMatrix"]["degradedFieldOpsSuite"]);
                AppendEcmMindBundles(ecmBlocked, seenBlocked, fx["mindDoctrineFleetMatrix"]["driftedBundles"]);

                var ecmEmpty = new List<StagedContentFile>();
                AppendEcmFiles(ecmEmpty, new HashSet<string>(StringComparer.Ordinal), ecmSec["noMatrixFiles"]);

                AssertEcmReport(
                    ecmSec["expectedMultiDomainAllFifteen"],
                    TacSimWorkspaceQualityRollupModel.AuditWorkspaceCatalogExecutiveMatrix(ecmAllFifteen, null));
                AssertEcmReport(
                    ecmSec["expectedCleanReady"],
                    TacSimWorkspaceQualityRollupModel.AuditWorkspaceCatalogExecutiveMatrix(ecmReady, null));
                AssertEcmReport(
                    ecmSec["expectedConditional"],
                    TacSimWorkspaceQualityRollupModel.AuditWorkspaceCatalogExecutiveMatrix(ecmCond, null));
                AssertEcmReport(
                    ecmSec["expectedMixedBlocked"],
                    TacSimWorkspaceQualityRollupModel.AuditWorkspaceCatalogExecutiveMatrix(ecmBlocked, null));
                AssertEcmReport(
                    ecmSec["expectedNoMatrix"],
                    TacSimWorkspaceQualityRollupModel.AuditWorkspaceCatalogExecutiveMatrix(ecmEmpty, null));
            }

            // Baseline-vs-Staged Cross-Domain Executive Matrix Regression Gate (engine #162)
            {
                var emdSec = fx["workspaceExecutiveMatrixDelta"];
                var balWep = fx["catalogWeaponArsenalMatrix"]["balancedArsenal"].AsArray();
                var degWep = fx["catalogWeaponArsenalMatrix"]["degradedArsenal"].AsArray();
                var hSen = fx["catalogSensorEwSuiteMatrix"]["shippedTriadPacks"].AsArray();
                var pSen = fx["catalogSensorEwSuiteMatrix"]["partialSightOnlyPacks"].AsArray();

                void AssertEmdStrList(JsonNode arrNode, List<string> actList)
                {
                    var arr = arrNode.AsArray();
                    Assert.AreEqual(arr.Count, actList.Count);
                    for (int si = 0; si < arr.Count; si++)
                        Assert.AreEqual(arr[si].AsString(""), actList[si]);
                }
                void AssertEmdReport(
                    JsonNode expEmd,
                    TacSimWorkspaceQualityRollupModel.StudioWorkspaceExecutiveMatrixDeltaReport actEmd)
                {
                    Assert.AreEqual(expEmd.Bool("hasBaselineDomains", false), actEmd.HasBaselineDomains);
                    Assert.AreEqual(expEmd.Int("baselineEvaluatedDomains", -1), actEmd.BaselineEvaluatedDomains);
                    Assert.AreEqual(expEmd.Int("currentEvaluatedDomains", -1), actEmd.CurrentEvaluatedDomains);
                    Assert.AreEqual(expEmd.Int("baselineExecutiveScore", -1), actEmd.BaselineExecutiveScore);
                    Assert.AreEqual(expEmd.Int("currentExecutiveScore", -1), actEmd.CurrentExecutiveScore);
                    Assert.AreEqual(expEmd.Int("executiveScoreDelta", -999), actEmd.ExecutiveScoreDelta);
                    Assert.AreEqual(expEmd.Str("baselineVerdict", ""), actEmd.BaselineVerdict);
                    Assert.AreEqual(expEmd.Str("currentVerdict", ""), actEmd.CurrentVerdict);
                    Assert.AreEqual(expEmd.Int("regressedDomainCount", -1), actEmd.RegressedDomainCount);
                    Assert.AreEqual(expEmd.Int("improvedDomainCount", -1), actEmd.ImprovedDomainCount);
                    Assert.AreEqual(expEmd.Int("unchangedDomainCount", -1), actEmd.UnchangedDomainCount);
                    Assert.AreEqual(expEmd.Int("newDomainCount", -1), actEmd.NewDomainCount);
                    Assert.AreEqual(expEmd.Int("removedDomainCount", -1), actEmd.RemovedDomainCount);
                    Assert.AreEqual(expEmd.Int("netErrorDelta", -999), actEmd.NetErrorDelta);
                    Assert.AreEqual(expEmd.Int("netWarningDelta", -999), actEmd.NetWarningDelta);
                    Assert.AreEqual(expEmd.Int("newDomainErrorCount", -1), actEmd.NewDomainErrorCount);
                    Assert.AreEqual(expEmd.Int("newlyIntroducedCodeCount", -1), actEmd.NewlyIntroducedCodeCount);
                    Assert.AreEqual(expEmd.Int("resolvedCodeCount", -1), actEmd.ResolvedCodeCount);
                    Assert.AreEqual(expEmd.Bool("hasRegressions", false), actEmd.HasRegressions);
                    AssertEmdStrList(expEmd["regressedDomainIds"], actEmd.RegressedDomainIds);
                    AssertEmdStrList(expEmd["improvedDomainIds"], actEmd.ImprovedDomainIds);
                    Assert.AreEqual(expEmd.Str("gateVerdict", ""), actEmd.GateVerdict);
                    Assert.AreEqual(expEmd.Str("summary", ""), actEmd.Summary);
                    Assert.AreEqual(expEmd.Str("markdownDeltaReport", ""), actEmd.MarkdownDeltaReport);

                    var expRows = expEmd["rows"].AsArray();
                    Assert.AreEqual(expRows.Count, actEmd.Rows.Count);
                    for (int ri = 0; ri < expRows.Count; ri++)
                    {
                        var er = expRows[ri];
                        var ar = actEmd.Rows[ri];
                        Assert.AreEqual(er.Str("domainId", ""), ar.DomainId);
                        Assert.AreEqual(er.Str("label", ""), ar.Label);
                        Assert.AreEqual(er.Bool("hadBaseline", false), ar.HadBaseline);
                        Assert.AreEqual(er.Int("baselineScore", -1), ar.BaselineScore);
                        Assert.AreEqual(er.Int("currentScore", -1), ar.CurrentScore);
                        Assert.AreEqual(er.Int("scoreDelta", -999), ar.ScoreDelta);
                        Assert.AreEqual(er.Str("baselineGrade", ""), ar.BaselineGrade);
                        Assert.AreEqual(er.Str("currentGrade", ""), ar.CurrentGrade);
                        Assert.AreEqual(er.Int("baselineErrors", -1), ar.BaselineErrors);
                        Assert.AreEqual(er.Int("currentErrors", -1), ar.CurrentErrors);
                        Assert.AreEqual(er.Int("errorDelta", -999), ar.ErrorDelta);
                        Assert.AreEqual(er.Int("baselineWarnings", -1), ar.BaselineWarnings);
                        Assert.AreEqual(er.Int("currentWarnings", -1), ar.CurrentWarnings);
                        Assert.AreEqual(er.Int("warningDelta", -999), ar.WarningDelta);
                        Assert.AreEqual(er.Str("baselineStatus", ""), ar.BaselineStatus);
                        Assert.AreEqual(er.Str("currentStatus", ""), ar.CurrentStatus);
                        Assert.AreEqual(er.Str("trend", ""), ar.Trend);
                        AssertEmdStrList(er["newlyIntroducedCodes"], ar.NewlyIntroducedCodes);
                        AssertEmdStrList(er["resolvedCodes"], ar.ResolvedCodes);
                    }
                }

                var emdReg = new List<StagedContentFile>();
                for (int wi = 0; wi < balWep.Count; wi++)
                    emdReg.Add(new StagedContentFile { Id = balWep[wi].Str("packId", ""), RepoPath = "", BaselinePrettyJson = balWep[wi]["doc"].ToJson(), CurrentDoc = wi == 0 ? degWep[0]["doc"] : balWep[wi]["doc"] });
                for (int si = 0; si < hSen.Count; si++)
                    emdReg.Add(new StagedContentFile { Id = hSen[si].Str("packId", ""), RepoPath = "", BaselinePrettyJson = hSen[si]["doc"].ToJson(), CurrentDoc = hSen[si]["doc"] });

                var emdImp = new List<StagedContentFile>();
                for (int wi = 0; wi < balWep.Count; wi++)
                    emdImp.Add(new StagedContentFile { Id = balWep[wi].Str("packId", ""), RepoPath = "", BaselinePrettyJson = (wi == 0 ? degWep[0]["doc"] : balWep[wi]["doc"]).ToJson(), CurrentDoc = balWep[wi]["doc"] });
                for (int si = 0; si < hSen.Count; si++)
                    emdImp.Add(new StagedContentFile { Id = hSen[si].Str("packId", ""), RepoPath = "", BaselinePrettyJson = hSen[si]["doc"].ToJson(), CurrentDoc = hSen[si]["doc"] });

                var emdWarn = new List<StagedContentFile>();
                for (int wi = 0; wi < balWep.Count; wi++)
                    emdWarn.Add(new StagedContentFile { Id = balWep[wi].Str("packId", ""), RepoPath = "", BaselinePrettyJson = balWep[wi]["doc"].ToJson(), CurrentDoc = balWep[wi]["doc"] });
                for (int si = 0; si < pSen.Count; si++)
                    emdWarn.Add(new StagedContentFile { Id = pSen[si].Str("packId", ""), RepoPath = "", BaselinePrettyJson = null, CurrentDoc = pSen[si]["doc"] });

                var emdNeu = new List<StagedContentFile>();
                for (int wi = 0; wi < balWep.Count; wi++)
                    emdNeu.Add(new StagedContentFile { Id = balWep[wi].Str("packId", ""), RepoPath = "", BaselinePrettyJson = balWep[wi]["doc"].ToJson(), CurrentDoc = balWep[wi]["doc"] });
                for (int si = 0; si < hSen.Count; si++)
                    emdNeu.Add(new StagedContentFile { Id = hSen[si].Str("packId", ""), RepoPath = "", BaselinePrettyJson = hSen[si]["doc"].ToJson(), CurrentDoc = hSen[si]["doc"] });

                var emdNoCmp = new List<StagedContentFile>();
                var ncArr = emdSec["noComparison"].AsArray();
                for (int ni = 0; ni < ncArr.Count; ni++)
                    emdNoCmp.Add(new StagedContentFile { Id = ncArr[ni].Str("id", ""), RepoPath = ncArr[ni].Str("repoPath", ""), BaselinePrettyJson = ncArr[ni]["baselineDoc"].ToJson(), CurrentDoc = ncArr[ni]["currentDoc"] });

                AssertEmdReport(emdSec["expectedRippleRegression"], TacSimWorkspaceQualityRollupModel.AuditWorkspaceExecutiveMatrixDelta(emdReg, null));
                AssertEmdReport(emdSec["expectedHealingImprovement"], TacSimWorkspaceQualityRollupModel.AuditWorkspaceExecutiveMatrixDelta(emdImp, null));
                AssertEmdReport(emdSec["expectedWarnNewFindings"], TacSimWorkspaceQualityRollupModel.AuditWorkspaceExecutiveMatrixDelta(emdWarn, null));
                AssertEmdReport(emdSec["expectedNeutralUnchanged"], TacSimWorkspaceQualityRollupModel.AuditWorkspaceExecutiveMatrixDelta(emdNeu, null));
                AssertEmdReport(emdSec["expectedNoComparison"], TacSimWorkspaceQualityRollupModel.AuditWorkspaceExecutiveMatrixDelta(emdNoCmp, null));
            }
        }
    }
}
