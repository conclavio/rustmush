using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimBatchRebalanceTests
    {
        [Test]
        public void BatchRebalanceModel_PreviewsAndAppliesAllFiveMacrosToWorkspace()
        {
            var ws = new ContentWorkspaceChangeSet();
            var goodsDoc = JsonNode.Parse(@"{""goods"":[{""id"":""iron_ore"",""label"":""Iron Ore"",""class"":""raw"",""reference_major"":100},{""id"":""optics"",""label"":""Optics"",""class"":""manufactured"",""reference_major"":500}]}");
            var unitDoc = JsonNode.Parse(@"{""entries"":{""tacsim.unit.line_tank"":{""kind"":""unit"",""def"":{""label"":""Line Tank"",""class"":""tank"",""sections"":[{""id"":""hull"",""facets"":[{""id"":""front"",""armor"":200,""armor_max"":200}]}]}}}}");
            var weaponDoc = JsonNode.Parse(@"{""entries"":{""tacsim.weapon.cannon"":{""kind"":""weapon"",""def"":{""label"":""Cannon"",""cycle_ms"":4000,""heat_per_shot"":20}}}}");
            var portDoc = JsonNode.Parse(@"{""entries"":{""ceres_port"":{""kind"":""port"",""def"":{""vendors"":[{""asks"":[{""good"":""water"",""price_major"":50}],""bids"":[{""good"":""water"",""price_major"":40}]}]}}}}");
            var recipeDoc = JsonNode.Parse(@"{""entries"":{""refine_alloys"":{""kind"":""recipe"",""def"":{""label"":""Refine Alloys"",""work_units"":20}}}}");

            ws.StageEdit("market.goods", "market/goods.json", goodsDoc, goodsDoc);
            ws.StageEdit("units.tank", "units/tank.json", unitDoc, unitDoc);
            ws.StageEdit("weapons.cannon", "weapons/cannon.json", weaponDoc, weaponDoc);
            ws.StageEdit("lane.corridor", "lane/ceres_phobos.json", portDoc, portDoc);
            ws.StageEdit("industry.recipes", "industry/recipes-v2.json", recipeDoc, recipeDoc);

            int appliedGoods = TacSimBatchRebalanceModel.ApplyBatchToWorkspace(
                ws,
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleGoodsPrices, DeltaPct = 20, FilterText = "raw" },
                out var goodsPrev);
            Assert.AreEqual(1, appliedGoods);
            Assert.AreEqual(1, goodsPrev.TotalFieldsChanged);

            var armorPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleUnitArmor, DeltaPct = -10, FilterText = "tank" });
            Assert.AreEqual(1, armorPrev.TotalFieldsChanged);

            var weaponPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleWeaponCycleHeat, DeltaPct = 25 });
            Assert.AreEqual(2, weaponPrev.TotalFieldsChanged);

            var vendorPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleVendorSpreads, DeltaPct = 10, FilterText = "water" });
            Assert.AreEqual(2, vendorPrev.TotalFieldsChanged);

            var recipePrev = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleRecipeWorkUnits, DeltaPct = 50 });
            Assert.AreEqual(1, recipePrev.TotalFieldsChanged);

            // Doc 49 CC.2 floor clamp + internals + ship payload rail macro
            var ws2 = new ContentWorkspaceChangeSet();
            ws2.StageEdit("weapons.fast", "weapons/fast.json", null, JsonNode.Parse(@"{""entries"":{""tacsim.weapon.fast"":{""kind"":""weapon"",""def"":{""label"":""Fast Gun"",""cycle_ms"":8000,""heat_per_shot"":10}}}}"));
            ws2.StageEdit("units.tank", "units/tank.json", null, JsonNode.Parse(@"{""entries"":{""tacsim.unit.tank"":{""kind"":""unit"",""def"":{""label"":""Tank"",""class"":""armour"",""sections"":[{""id"":""hull"",""internals"":200,""facets"":[{""id"":""front"",""armor"":400}]}]}}}}"));
            ws2.StageEdit("units.hauler", "units/hauler.json", null, TacSimContentWizardModel.BuildNewUnitDraft("test_hauler", "Test Hauler", "bulk_hauler").Primary.Doc);

            var wpnFloor = TacSimBatchRebalanceModel.PreviewBatchMacro(ws2.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleWeaponCycleHeat, DeltaPct = -60, FilterText = "fast" });
            Assert.AreEqual(5000L, wpnFloor.AffectedFiles[0].NextDoc["entries"]["tacsim.weapon.fast"]["def"].Long("cycle_ms", 0));

            var tankInt = TacSimBatchRebalanceModel.PreviewBatchMacro(ws2.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleUnitArmor, DeltaPct = 25, FilterText = "tank" });
            Assert.AreEqual(2, tankInt.TotalFieldsChanged);
            Assert.AreEqual(250L, tankInt.AffectedFiles[0].NextDoc["entries"]["tacsim.unit.tank"]["def"]["sections"][0].Long("internals", 0));

            var shipUp = TacSimBatchRebalanceModel.PreviewBatchMacro(ws2.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleShipPayloadDrive, DeltaPct = 20, FilterText = "hauler" });
            Assert.AreEqual(1, shipUp.AffectedFiles.Count);
            var rail = TacSimShipLogisticsRailAuditModel.Analyze(shipUp.AffectedFiles[0].NextDoc);
            Assert.AreEqual(100, rail.RailHealthScore);
            Assert.GreaterOrEqual(rail.PayloadCeilingKg, rail.PayloadFloorKg);

            // Non-finite DeltaPct is a safe no-op
            var nanPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(ws2.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleGoodsPrices, DeltaPct = double.NaN });
            Assert.AreEqual(0, nanPrev.TotalFieldsChanged);

            // armor_max-only facet + non-'cargo' named ore hold parity
            var ws3 = new ContentWorkspaceChangeSet();
            ws3.StageEdit("units.armor_max_only", "units/armor_max.json", null, JsonNode.Parse(@"{""entries"":{""tacsim.unit.am"":{""kind"":""unit"",""def"":{""label"":""AM"",""class"":""tank"",""sections"":[{""id"":""hull"",""facets"":[{""id"":""front"",""armor_max"":300}]}]}}}}"));
            ws3.StageEdit("units.ore_barge", "units/ore_barge.json", null, JsonNode.Parse(@"{""entries"":{""tacsim.unit.ore_barge"":{""kind"":""unit"",""def"":{""label"":""Ore Barge"",""class"":""hauler"",""logistics"":{""berths"":2,""occupant_allowance_kg"":100,""payload_ceiling_kg"":120000,""stowage"":{""ore_hold"":{""accepts"":[""stow.ore""],""limits"":{""si.mass_kg"":100000,""si.volume_l"":80000}},""propellant"":{""accepts"":[""stow.propellant""],""limits"":{""si.mass_kg"":15000}}}}}}}}"));

            var amPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(ws3.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleUnitArmor, DeltaPct = 10 });
            Assert.AreEqual(1, amPrev.TotalFieldsChanged);
            Assert.AreEqual(330L, amPrev.AffectedFiles[0].NextDoc["entries"]["tacsim.unit.am"]["def"]["sections"][0]["facets"][0].Long("armor_max", 0));

            var orePrev = TacSimBatchRebalanceModel.PreviewBatchMacro(ws3.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleShipPayloadDrive, DeltaPct = 25, FilterText = "ore" });
            Assert.AreEqual(3, orePrev.TotalFieldsChanged);

            // Preserve strict bid < ask vendor spread under aggressive downward scaling + monotonic hardware_recipe work_units
            var ws4 = new ContentWorkspaceChangeSet();
            ws4.StageEdit("lane.tight", "lane/tight.json", null, JsonNode.Parse(@"{""entries"":{""ceres_port"":{""kind"":""port"",""def"":{""vendors"":[{""asks"":[{""good"":""water"",""price_major"":10}],""bids"":[{""good"":""water"",""price_major"":9}]}]}}}}"));
            ws4.StageEdit("hardware.gov", "hardware/governed.json", null, JsonNode.Parse(@"{""entries"":{""core_refit"":{""kind"":""hardware_recipe"",""def"":{""label"":""Core Refit"",""work_units"":[10,8,9]}}}}"));

            var vendDown = TacSimBatchRebalanceModel.PreviewBatchMacro(ws4.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleVendorSpreads, DeltaPct = -95, FilterText = "water" });
            var vendNode = vendDown.AffectedFiles[0].NextDoc["entries"]["ceres_port"]["def"]["vendors"][0];
            Assert.AreEqual(1L, vendNode["bids"][0].Long("price_major", 0));
            Assert.AreEqual(2L, vendNode["asks"][0].Long("price_major", 0));

            var hwScaled = TacSimBatchRebalanceModel.PreviewBatchMacro(ws4.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleRecipeWorkUnits, DeltaPct = 20, FilterText = "core" });
            var wuArr = hwScaled.AffectedFiles[0].NextDoc["entries"]["core_refit"]["def"]["work_units"].AsArray();
            Assert.AreEqual(12L, wuArr[0].AsLong(0));
            Assert.GreaterOrEqual(wuArr[1].AsLong(0), wuArr[0].AsLong(0));
            Assert.GreaterOrEqual(wuArr[2].AsLong(0), wuArr[1].AsLong(0));

            // Null/non-numeric fields must NOT be overwritten with scaled zero
            var wsNull = new ContentWorkspaceChangeSet();
            wsNull.StageEdit("weapons.null_cycle", "weapons/null_cycle.json", null, JsonNode.Parse(@"{""entries"":{""tacsim.weapon.null_cycle"":{""kind"":""weapon"",""def"":{""label"":""Null Gun"",""cycle_ms"":null,""heat_per_shot"":20}}}}"));
            var nullPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(wsNull.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleWeaponCycleHeat, DeltaPct = 25 });
            Assert.AreEqual(1, nullPrev.TotalFieldsChanged);
            var nullDef = nullPrev.AffectedFiles[0].NextDoc["entries"]["tacsim.weapon.null_cycle"]["def"];
            Assert.IsTrue(nullDef["cycle_ms"].IsNull);
            Assert.AreEqual(25L, nullDef.Long("heat_per_shot", 0));

            // Expanded macros: ammunition, sensors, space mounts, port mills + Markdown summary parity
            var wsExp = new ContentWorkspaceChangeSet();
            wsExp.StageEdit("ammo.ap30", "ammunition/ap_30.json", null, JsonNode.Parse(@"{""entries"":{""tacsim.ammunition.ap_30"":{""kind"":""ammunition"",""def"":{""label"":""30 mm AP"",""damage"":20,""penetration_class"":""ap"",""count_per_load"":120}}}}"));
            wsExp.StageEdit("sensors.vis", "sensors/visual_mk1.json", null, JsonNode.Parse(@"{""entries"":{""tacsim.sensor.visual_mk1"":{""kind"":""sensor"",""def"":{""label"":""Visual"",""max_range_cells"":60,""share_range_cells"":50,""classify_after_ms"":3000}}}}"));
            wsExp.StageEdit("space.mounts", "space/mounts.json", null, JsonNode.Parse(@"{""entries"":{""tacsim.space_mount.turret_laser"":{""kind"":""space_mount"",""def"":{""label"":""Turret Laser"",""family"":{""laser"":{""base_damage"":30,""falloff_half_m"":25000,""max_range_m"":150000,""defence_range_m"":45000}}}}}}"));
            wsExp.StageEdit("lane.mills", "lane/ceres_phobos.json", null, JsonNode.Parse(@"{""entries"":{""ceres_port"":{""kind"":""port"",""def"":{""vendors"":[{""org"":""occator"",""mill"":[{""ore"":""ice_ore"",""into"":""volatiles"",""batch_t"":20,""per_ic_day_t"":40}]}]}}}}"));

            var ammoP = TacSimBatchRebalanceModel.PreviewBatchMacro(wsExp.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleAmmoDamageLoad, DeltaPct = 25, FilterText = "ap" });
            Assert.AreEqual(2, ammoP.TotalFieldsChanged);
            Assert.AreEqual(25L, ammoP.AffectedFiles[0].NextDoc["entries"]["tacsim.ammunition.ap_30"]["def"].Long("damage", 0));

            var sensP = TacSimBatchRebalanceModel.PreviewBatchMacro(wsExp.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleSensorRange, DeltaPct = 20, FilterText = "visual" });
            Assert.AreEqual(3, sensP.TotalFieldsChanged);

            var mountP = TacSimBatchRebalanceModel.PreviewBatchMacro(wsExp.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleSpaceMountDamageRange, DeltaPct = 10, FilterText = "laser" });
            Assert.AreEqual(4, mountP.TotalFieldsChanged);
            Assert.That(TacSimBatchRebalanceModel.FormatBatchPreviewSummary(mountP), Does.Contain("space/mounts.json"));

            var millP = TacSimBatchRebalanceModel.PreviewBatchMacro(wsExp.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePortMillThroughput, DeltaPct = 50, FilterText = "ice_ore" });
            Assert.AreEqual(2, millP.TotalFieldsChanged);
            Assert.AreEqual(60L, millP.AffectedFiles[0].NextDoc["entries"]["ceres_port"]["def"]["vendors"][0]["mill"][0].Long("per_ic_day_t", 0));

            // Passenger fares & port org capital macros
            var wsEcon = new ContentWorkspaceChangeSet();
            wsEcon.StageEdit("passengers.ceres", "passengers/ceres.json", null, JsonNode.Parse(@"{""entries"":{""passenger.nadia"":{""kind"":""passenger"",""def"":{""npc"":""npc.nadia"",""origin"":""ceres"",""destination"":""stickney"",""opening_fare_minor"":30000,""max_fare_minor"":50000,""funding_minor"":50000}},""passenger.shortfall"":{""kind"":""passenger"",""def"":{""npc"":""npc.shortfall"",""origin"":""vesta"",""destination"":""ceres"",""opening_fare_minor"":50,""max_fare_minor"":50,""funding_minor"":45}}}}"));
            wsEcon.StageEdit("lane.orgs", "lane/ceres_phobos.json", null, JsonNode.Parse(@"{""entries"":{""ceres_port"":{""kind"":""port"",""def"":{""venue"":""ceres"",""orgs"":[{""id"":""coop"",""name"":""Belt Carriers"",""capital_major"":3100000,""faction"":""freeport""},{""id"":""tycho"",""name"":""Tycho"",""capital_major"":50000,""faction"":""concord""}]}}}}"));

            var fareP = TacSimBatchRebalanceModel.PreviewBatchMacro(wsEcon.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePassengerFares, DeltaPct = 25, FilterText = "stickney" });
            Assert.AreEqual(3, fareP.TotalFieldsChanged);
            var nadiaDef = fareP.AffectedFiles[0].NextDoc["entries"]["passenger.nadia"]["def"];
            Assert.AreEqual(37500L, nadiaDef.Long("opening_fare_minor", 0));
            Assert.AreEqual(62500L, nadiaDef.Long("max_fare_minor", 0));
            Assert.AreEqual(62500L, nadiaDef.Long("funding_minor", 0));

            var healP = TacSimBatchRebalanceModel.PreviewBatchMacro(wsEcon.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePassengerFares, DeltaPct = 10, FilterText = "vesta" });
            Assert.AreEqual(3, healP.TotalFieldsChanged);
            Assert.AreEqual(55L, healP.AffectedFiles[0].NextDoc["entries"]["passenger.shortfall"]["def"].Long("funding_minor", 0));

            var orgP = TacSimBatchRebalanceModel.PreviewBatchMacro(wsEcon.GetAllFiles(), new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScalePortOrgCapital, DeltaPct = -20, FilterText = "freeport" });
            Assert.AreEqual(1, orgP.TotalFieldsChanged);
            Assert.AreEqual(2480000L, orgP.AffectedFiles[0].NextDoc["entries"]["ceres_port"]["def"]["orgs"][0].Long("capital_major", 0));
            Assert.AreEqual(50000L, orgP.AffectedFiles[0].NextDoc["entries"]["ceres_port"]["def"]["orgs"][1].Long("capital_major", 0));
        }

        [Test]
        public void EvaluateBatchSafetyGuard_And_ApplyBatchWithRegressionHeal_CatchesAndHealsInvertedValueChain()
        {
            var goodsDoc = JsonNode.Parse(@"{
                ""version"": 10,
                ""measures"": [
                    { ""id"": ""si.mass_kg"", ""unit"": ""kg"", ""word"": ""mass"" },
                    { ""id"": ""si.volume_l"", ""unit"": ""L"", ""word"": ""packed volume"" }
                ],
                ""goods"": [
                    { ""id"": ""metal_ore"", ""label"": ""Metal Ore"", ""family"": ""metals"", ""class"": ""ore"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.ore"", ""consumable"": null, ""reference_major"": 70, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 } },
                    { ""id"": ""metals"", ""label"": ""Refined Metals"", ""family"": ""metals"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.bulk"", ""consumable"": null, ""reference_major"": 200, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 } },
                    { ""id"": ""propellant"", ""label"": ""reaction mass"", ""family"": ""propellant"", ""class"": ""trade"", ""ledger_unit"": ""t"", ""quote_unit"": ""t"", ""stowage"": ""stow.propellant"", ""consumable"": ""propellant"", ""reference_major"": 40, ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 1000 } },
                    { ""id"": ""provisions"", ""label"": ""voyage provisions"", ""family"": null, ""class"": ""ship_supply"", ""ledger_unit"": ""crew_day"", ""quote_unit"": ""crew_day"", ""stowage"": ""stow.provisions"", ""consumable"": ""provisions"", ""reference_major"": 10, ""measures"": { ""si.mass_kg"": 4, ""si.volume_l"": 10 } }
                ]
            }");

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.market.goods", "market/goods.json", goodsDoc, goodsDoc);

            var preview = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleGoodsPrices, DeltaPct = 300, FilterText = "metal_ore" });
            var guard = TacSimBatchRebalanceModel.EvaluateBatchSafetyGuard(ws.GetAllFiles(), preview.AffectedFiles, null);
            Assert.AreEqual("blocked", guard.SafetyVerdict);
            Assert.AreEqual(1, guard.NewErrorsCount);
            Assert.IsTrue(guard.AutoHealAvailable);

            var healed = TacSimBatchRebalanceModel.ApplyBatchWithRegressionHeal(ws.GetAllFiles(), preview.AffectedFiles, null);
            Assert.AreEqual(1, healed.HealActionsCount);
            Assert.AreEqual(1, healed.ResolvedRegressionsCount);
            Assert.AreEqual("safe", healed.SafetyAfterHeal.SafetyVerdict);
            Assert.AreEqual(100, healed.SafetyAfterHeal.ScoreAfter);
        }
    }
}
