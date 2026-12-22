// The gun catalog, and the gun, mount, fit and resolution tools that read it, against the REAL
// shipped packs under `crates/tacsim/content`.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimGunCatalogTests
    {
        private const string CannonId = "tacsim.weapon.cannon_105";
        private const string LaserId = "tacsim.weapon.laser_mk1";
        private const string CorvetteFitId = "tacsim.space_fit.corvette";

        private static string ContentRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string content = Path.Combine(dir, "crates", "tacsim", "content");
                if (Directory.Exists(content)) return content;
                dir = Directory.GetParent(dir)?.FullName;
            }
            Assert.Fail("Could not locate crates/tacsim/content.");
            return string.Empty;
        }

        private static JsonNode Read(string path) =>
            JsonNode.Parse(File.ReadAllText(Path.Combine(ContentRoot(), path)));

        private static IEnumerable<string> FilesIn(string dir) =>
            Directory.GetFiles(Path.Combine(ContentRoot(), dir), "*.json")
                .Select(file => dir + "/" + Path.GetFileName(file))
                .OrderBy(file => file, StringComparer.Ordinal);

        private static bool MountsGun(JsonNode pack)
        {
            foreach (var kv in pack["entries"].AsObject())
            {
                var components = kv.Value["def"]["components"];
                for (int i = 0; components.IsArray && i < components.Count; i++)
                    if (components[i]["role"].Str("kind", string.Empty) == "weapon") return true;
            }
            return false;
        }

        private static JsonNode DefOf(JsonNode doc, string id) => doc["entries"][id]["def"];

        private static JsonNode Pack(string entries) =>
            JsonNode.Parse(@"{ ""manifest"": { ""id"": ""tacsim.pack.probe"", ""version"": 1, ""kind"": ""rules_definition"" }, ""entries"": {" + entries + "} }");

        [Test]
        public void EmbeddedPacks_MatchTheShippedFiles()
        {
            const string rerun = "Run `node scripts/unity-gun-packs.mjs`.";
            var embedded = TacSimShippedGunPacks.All.ToDictionary(p => p.Path, p => p.Json);
            foreach (var kv in embedded)
                Assert.AreEqual(Read(kv.Key).ToJson(), JsonNode.Parse(kv.Value).ToJson(), $"{kv.Key} is out of date. {rerun}");

            var wanted = FilesIn("ammunition").Concat(FilesIn("weapons")).Append("space/mounts.json")
                .Concat(FilesIn("units").Where(file => MountsGun(Read(file))));
            foreach (string file in wanted)
                Assert.IsTrue(embedded.ContainsKey(file), $"{file} is missing. {rerun}");
        }

        [Test]
        public void ShippedFiles_GetNoErrorAndNoChange()
        {
            foreach (string file in FilesIn("weapons"))
            {
                var doc = Read(file);
                var report = TacSimGroundWeaponAuditModel.AnalyzePackReadiness(doc);
                Assert.AreEqual((0, 0, 0), (report.WeaponErrorCount, report.WeaponWarningCount, report.AutoFixableCount), file);
                AssertUnchanged(file, doc, TacSimGroundWeaponAuditModel.HealPack(doc).Changed);
            }
            foreach (string file in FilesIn("ammunition").Concat(FilesIn("cores")).Concat(FilesIn("plants")).Append("resolution.json"))
            {
                var doc = Read(file);
                var report = TacSimBallisticsPowerModel.AnalyzePackReadiness(doc);
                Assert.IsTrue(report.IsBallisticsPowerPack, file);
                Assert.AreEqual((0, 0), (report.Findings.Count, report.AutoFixableCount), file);
                AssertUnchanged(file, doc, TacSimBallisticsPowerModel.HealPack(doc).Changed);
                foreach (var kv in doc["entries"].AsObject())
                {
                    if (kv.Value.Str("kind") == "resolution")
                        Assert.AreEqual(doc.ToJson(), TacSimBallisticsPowerModel.NormalizeResolutionCurve(doc, kv.Key, out _).ToJson(), file);
                    if (kv.Value.Str("kind") == "plant")
                        Assert.AreEqual(doc.ToJson(), TacSimBallisticsPowerModel.NormalizePowerPlant(doc, kv.Key, out _).ToJson(), file);
                }
            }

            var mounts = Read("space/mounts.json");
            var mountReport = TacSimSpaceMountBallisticsModel.AnalyzePackReadiness(mounts);
            Assert.AreEqual((0, 0), (mountReport.TotalErrors, mountReport.AutoFixableCount));
            AssertUnchanged("space/mounts.json", mounts, TacSimSpaceMountBallisticsModel.HealPack(mounts).Changed);

            var fits = Read("space/fits.json");
            var fitReport = TacSimSpaceFitAuditModel.AnalyzePackReadiness(fits, new List<StudioUnitCatalogEntry>());
            Assert.AreEqual((0, 0), (fitReport.TotalErrors, fitReport.AutoFixableCount));
            AssertUnchanged("space/fits.json", fits, TacSimSpaceFitAuditModel.HealPack(fits, new List<StudioUnitCatalogEntry>()).Changed);
            foreach (var kv in fits["entries"].AsObject())
            {
                Assert.AreEqual(fits.ToJson(), TacSimSpaceFitAuditModel.RepairSpaceFit(fits, kv.Key, out int count).ToJson(), kv.Key);
                Assert.AreEqual(0, count, kv.Key);
            }

            void AssertUnchanged(string file, JsonNode doc, bool changed)
            {
                Assert.IsFalse(changed, $"The healer changed {file}.");
                Assert.AreEqual(Read(file).ToJson(), doc.ToJson(), file);
            }
        }

        [Test]
        public void Benchmarks_AreTheShippedGunsAndUnits()
        {
            var shipped = FilesIn("weapons").SelectMany(file => Read(file)["entries"].AsObject()).ToList();
            CollectionAssert.AreEquivalent(shipped.Select(kv => kv.Key), TacSimWeaponCompareModel.ShippedBenchmarks.Select(b => b.Id));
            foreach (var kv in shipped)
            {
                var report = TacSimWeaponCompareModel.CompareWeaponDefs(kv.Value["def"], "x", kv.Key);
                Assert.AreEqual(
                    (report.LeftMaxRangeM, report.LeftRpm, report.LeftHeatPerMin),
                    (report.RightMaxRangeM, report.RightRpm, report.RightHeatPerMin), kv.Key);
            }
            foreach (string id in TacSimCombatDuelModel.BenchmarkIds)
            {
                var want = TacSimUnitDesignerModel.Parse(Read($"units/{id}.json"));
                var got = TacSimCombatDuelModel.BuildBenchmarkOpponentModel(id);
                Assert.AreEqual((want.UnitId, want.Label, want.TotalArmor, want.TotalInternals), (got.UnitId, got.Label, got.TotalArmor, got.TotalInternals), id);
            }
        }

        [Test]
        public void Duel_ScoresAGunFromItsOwnPack()
        {
            var tank = TacSimCombatDuelModel.BuildBenchmarkOpponentModel("line_tank");
            var cannon = Read("weapons/cannon_105.json");
            DefOf(cannon, CannonId)["cycle_ms"] = JsonNode.FromLong(7500);
            var shipped = TacSimCombatDuelModel.SimulateUnitDuel(tank, "heavy_mk1", 1000.0, "front");
            var edited = TacSimCombatDuelModel.SimulateUnitDuel(tank, "heavy_mk1", 1000.0, "front", TacSimGunCatalogModel.Lay(new[] { cannon }));
            Assert.AreEqual(8.0, shipped.Weapons[0].RawDps, 0.01);
            Assert.AreEqual(16.0, edited.Weapons[0].RawDps, 0.01);

            // A gun whose ammunition no pack holds has no damage figure, so it is not simulated.
            DefOf(cannon, CannonId)["ammunition"] = JsonNode.FromString("tacsim.ammunition.not_here");
            var noAmmo = TacSimCombatDuelModel.SimulateUnitDuel(tank, "heavy_mk1", 1000.0, "front", TacSimGunCatalogModel.Lay(new[] { cannon }));
            Assert.IsFalse(noAmmo.Weapons[0].Simulated);
            CollectionAssert.AreEqual(new[] { CannonId }, TacSimCombatDuelModel.GunsNotSimulated(noAmmo));
        }

        [Test]
        public void HeatBudget_FollowsTheUnitThatMountsTheGun()
        {
            var laser = DefOf(Read("weapons/laser_mk1.json"), LaserId);
            var envelope = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(laser, 3.5, LaserId);
            Assert.AreEqual((60.0, 3.0), (envelope.HeatCeiling, envelope.HeatDissipationPerS));

            // One pull heats once, whatever the burst: `arena/heat.rs`.
            var burst = laser.Clone();
            burst["burst_rounds"] = JsonNode.FromLong(10);
            Assert.AreEqual(laser.Int("heat_per_shot", 0), TacSimWeaponCompareModel.AnalyzeThermalEnvelope(burst).HeatPerPull);
            Assert.AreEqual(0, TacSimGroundWeaponAuditModel.Analyze(burst, LaserId).Findings.Count);

            var guns = TacSimGunCatalogModel.Lay(new[] { UnitWithGun(100, "tacsim.weapon.laser_exp") });
            var mounted = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(laser, 3.5, "tacsim.weapon.laser_exp", guns);
            Assert.AreEqual(("tacsim.unit.probe", 100.0, 4.0), (mounted.HeatBudgetUnitId, mounted.HeatCeiling, mounted.HeatDissipationPerS));
        }

        [Test]
        public void HotGun_OnAUnitWithoutAHeatCeilingIsAWarning()
        {
            var hot = DefOf(Read("weapons/cannon_105.json"), CannonId);
            Assert.AreEqual(0, TacSimGroundWeaponAuditModel.Analyze(hot, CannonId).Findings.Count);
            hot["heat_per_shot"] = JsonNode.FromLong(14);
            var report = TacSimGroundWeaponAuditModel.Analyze(hot, CannonId);
            CollectionAssert.AreEqual(new[] { "UNIT_WITHOUT_HEAT_MAX" }, report.Findings.Select(f => f.Code));
            StringAssert.Contains("tacsim.unit.line_tank,", report.Findings[0].Message);

            const string gunId = "tacsim.weapon.new_gun";
            Assert.AreEqual(1, TacSimGroundWeaponAuditModel.Analyze(hot, gunId, TacSimGunCatalogModel.Lay(new[] { UnitWithGun(0, gunId) })).Findings.Count);
            Assert.AreEqual(0, TacSimGroundWeaponAuditModel.Analyze(hot, gunId, TacSimGunCatalogModel.Lay(new[] { UnitWithGun(60, gunId) })).Findings.Count);
        }

        private static JsonNode UnitWithGun(int heatMax, string gunId) =>
            Pack(@"""tacsim.unit.probe"": { ""kind"": ""unit"", ""def"": { ""heat_max"": " + heatMax + @", ""heat_dissipation_per_s"": 4, ""components"": [
                { ""id"": ""g"", ""role"": { ""kind"": ""weapon"", ""weapon"": """ + gunId + @""" } }] } }");

        [Test]
        public void GunPresets_AddNoHeatToAShellAndSwapTheChargeWithTheDelivery()
        {
            foreach (var preset in TacSimWeaponCompareModel.RolePresets.Where(p => p.Delivery == "direct"))
            {
                var cannon = DefOf(TacSimWeaponCompareModel.ApplyWeaponRolePreset(Read("weapons/cannon_105.json"), CannonId, preset.Id), CannonId);
                Assert.AreEqual(0, cannon.Int("heat_per_shot", -1), preset.Id);
                Assert.AreEqual("tacsim.ammunition.he_105", cannon.Str("ammunition"), preset.Id);
                var laser = DefOf(TacSimWeaponCompareModel.ApplyWeaponRolePreset(Read("weapons/laser_mk1.json"), LaserId, preset.Id), LaserId);
                Assert.AreEqual(preset.Ammunition, laser.Str("ammunition"), preset.Id);
                Assert.AreNotEqual("tacsim.ammunition.laser_charge", laser.Str("ammunition"), preset.Id);
            }
        }

        [Test]
        public void SupportPacks_LeaveEveryValueTheLoaderTakes()
        {
            var doc = Pack(@"
                ""mod.resolution.odd"": { ""kind"": ""resolution"", ""def"": { ""label"": ""Odd table"", ""hit_curve"": [[0, 0], [1000, 500]],
                    ""error_terms"": { ""shooter_speed"": 10000, ""target_lateral_speed"": 9000, ""gunnery"": 0, ""sensor_condition"": 7000, ""beam_attenuation"": 2500 },
                    ""p_min"": 500, ""p_max"": 500 } },
                ""mod.ammunition.odd"": { ""kind"": ""ammunition"", ""def"": { ""label"": ""Odd round"", ""damage"": 3, ""penetration_class"": ""tandem"", ""count_per_load"": 1 } },
                ""mod.ammunition.weak_beam"": { ""kind"": ""ammunition"", ""def"": { ""label"": ""Weak charge"", ""damage"": 3, ""penetration_class"": ""beam"", ""count_per_load"": 1 } },
                ""mod.core.probe"": { ""kind"": ""core"", ""def"": { ""label"": ""Probe core"", ""class"": ""II"" } },
                ""mod.plant.small"": { ""kind"": ""plant"", ""def"": { ""label"": ""Small plant"", ""mass_kg"": 20, ""states"": [""online""] } }");
            var report = TacSimBallisticsPowerModel.AnalyzePackReadiness(doc);
            Assert.AreEqual((0, 0), (report.TotalErrors, report.AutoFixableCount));
            var heal = TacSimBallisticsPowerModel.HealPack(doc);
            Assert.IsFalse(heal.Changed);
            Assert.AreEqual(doc.ToJson(), heal.Doc.ToJson());
            Assert.AreEqual(doc.ToJson(), TacSimBallisticsPowerModel.NormalizeResolutionCurve(doc, "mod.resolution.odd", out _).ToJson());
            Assert.AreEqual(doc.ToJson(), TacSimBallisticsPowerModel.NormalizePowerPlant(doc, "mod.plant.small", out _).ToJson());
        }

        [Test]
        public void ResolutionTools_KeepBeamAttenuationAndUseTheLoadersLimit()
        {
            const string id = "mod.resolution.beam";
            var doc = Pack(@"""mod.resolution.beam"": { ""kind"": ""resolution"", ""def"": { ""label"": ""Beam table"", ""hit_curve"": [[0, 0], [1000, 500]],
                ""error_terms"": { ""shooter_speed"": 12000, ""target_lateral_speed"": 9000, ""gunnery"": 1000, ""sensor_condition"": 500, ""beam_attenuation"": 2500 },
                ""p_min"": 10, ""p_max"": 950 } }");
            var mended = DefOf(TacSimBallisticsPowerModel.NormalizeResolutionCurve(doc, id, out int fixes), id)["error_terms"];
            Assert.AreEqual(1, fixes);
            Assert.AreEqual((10000, 9000, 2500), (mended.Int("shooter_speed", -1), mended.Int("target_lateral_speed", -1), mended.Int("beam_attenuation", -1)));
            foreach (string preset in new[] { "stock_direct_fire", "precision_optics", "suppression_heavy" })
                Assert.AreEqual(2500, DefOf(TacSimBallisticsPowerModel.ApplyResolutionCurvePreset(doc, id, preset), id)["error_terms"].Int("beam_attenuation", -1), preset);
        }

        [Test]
        public void SpaceFit_RefusesTheLaserSlotsTheLoaderRefuses()
        {
            CollectionAssert.IsEmpty(Codes(Corvette(_ => { })));
            var bare = Corvette(slot =>
            {
                slot.RemoveKey("modes");
                slot.RemoveKey("mode");
                slot["magazine"] = JsonNode.FromLong(5);
            });
            CollectionAssert.AreEqual(new[] { "INVALID_LASER_MODE", "LASER_HAS_MAGAZINE" }, Codes(bare));
            Assert.Less(TacSimSpaceFitAuditModel.Analyze(DefOf(bare, CorvetteFitId)).ReadinessScore, 100);
            CollectionAssert.AreEqual(new[] { "INVALID_LASER_MODE" }, Codes(Corvette(slot => slot.RemoveKey("mode"))));
            CollectionAssert.AreEqual(new[] { "INVALID_LASER_MODE" }, Codes(Corvette(slot => slot["modes"] = JsonNode.NewArray())));
            CollectionAssert.AreEqual(new[] { "LASER_HAS_MAGAZINE" }, Codes(Corvette(slot => slot["magazine"] = JsonNode.FromLong(5))));
            CollectionAssert.IsEmpty(Codes(TacSimSpaceFitAuditModel.RepairSpaceFit(bare, CorvetteFitId, out _)));

            // The healer that swaps an unknown mount for a laser takes the old magazine off.
            var swapped = TacSimSpaceFitAuditModel.HealPack(Corvette(slot =>
            {
                slot["mount"] = JsonNode.FromString("tacsim.space_mount.laser_mk9");
                slot["magazine"] = JsonNode.FromLong(5);
            }), new List<StudioUnitCatalogEntry>());
            Assert.IsTrue(swapped.Changed);
            CollectionAssert.IsEmpty(Codes(swapped.Doc));

            static JsonNode Corvette(Action<JsonNode> change)
            {
                var doc = Read("space/fits.json");
                var mounts = DefOf(doc, CorvetteFitId)["mounts"];
                for (int i = 0; i < mounts.Count; i++)
                    if (mounts[i].Str("mount").Contains("laser")) change(mounts[i]);
                return doc;
            }

            static List<string> Codes(JsonNode doc) =>
                TacSimSpaceFitAuditModel.Analyze(DefOf(doc, CorvetteFitId)).Findings.Select(f => f.Code).Distinct().ToList();
        }

        // A shipped entry under a new id, in a pack of its own.
        private static JsonNode Renamed(string file, string entry, string packId, string id, params string[] requires)
        {
            var was = Read(file);
            var doc = Pack(string.Empty);
            doc["manifest"]["id"] = JsonNode.FromString(packId);
            doc["manifest"]["requires"] = JsonNode.NewArray();
            foreach (string pack in requires)
                doc["manifest"]["requires"].Add(JsonNode.Parse(@"{ ""id"": """ + pack + @""", ""version"": 1 }"));
            doc["entries"][id] = was["entries"][entry].Clone();
            return doc;
        }

        private const string HeavyBeamId = "tacsim.space_mount.heavy_beam";
        private const string GunboatFitId = "tacsim.space_fit.gunboat";

        private static JsonNode HeavyBeamPack() =>
            Renamed("space/mounts.json", "tacsim.space_mount.turret_laser", "tacsim.pack.heavy_beam", HeavyBeamId);

        private static JsonNode GunboatPack() =>
            Renamed("units/corvette.json", "tacsim.unit.corvette", "tacsim.pack.gunboat", "tacsim.unit.gunboat", "tacsim.pack.plants");

        // The corvette's fit on a new hull, with a new laser whose id does not say so.
        private static JsonNode GunboatFitPack()
        {
            var doc = Renamed("space/fits.json", CorvetteFitId, "tacsim.pack.gunboat_fit", GunboatFitId, "tacsim.pack.space_mounts");
            var def = DefOf(doc, GunboatFitId);
            def["unit"] = JsonNode.FromString("tacsim.unit.gunboat");
            def["mounts"].AsArray()[0] = JsonNode.Parse(@"{ ""id"": ""beam"", ""mount"": """ + HeavyBeamId + @""", ""modes"": [""defence""], ""mode"": ""defence"" }");
            return doc;
        }

        private static JsonNode NewShellPack() =>
            Renamed("ammunition/he_105.json", "tacsim.ammunition.he_105", "tacsim.pack.he_120", "tacsim.ammunition.he_120");

        private static JsonNode NewGunPack(params string[] requires)
        {
            var doc = Renamed("weapons/cannon_105.json", CannonId, "tacsim.pack.cannon_120", "tacsim.weapon.cannon_120", requires);
            DefOf(doc, "tacsim.weapon.cannon_120")["ammunition"] = JsonNode.FromString("tacsim.ammunition.he_120");
            return doc;
        }

        private static ContentStudioCatalog ServerUnits()
        {
            var catalog = new ContentStudioCatalog();
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", IsShip = true });
            return catalog;
        }

        [Test]
        public void SpaceFit_ReadsASlotsFamilyFromItsRow()
        {
            var guns = TacSimGunCatalogModel.Lay(new[] { HeavyBeamPack() });
            var doc = GunboatFitPack();
            var slot = DefOf(doc, GunboatFitId)["mounts"][0];
            Assert.AreEqual(1, TacSimSpaceFitAuditModel.Analyze(DefOf(doc, GunboatFitId), guns).DefenseLasers
                - TacSimSpaceFitAuditModel.Analyze(DefOf(doc, GunboatFitId)).DefenseLasers);
            Assert.AreEqual(doc.ToJson(), TacSimSpaceFitAuditModel.RepairSpaceFit(doc, GunboatFitId, out int kept, guns).ToJson());
            Assert.AreEqual(0, kept);

            // A row that no known pack declares: nothing is said of the slot, and it stays as it is.
            slot.RemoveKey("mode");
            slot["magazine"] = JsonNode.FromLong(5);
            Assert.AreEqual(doc.ToJson(), TacSimSpaceFitAuditModel.RepairSpaceFit(doc, GunboatFitId, out _).ToJson());
            CollectionAssert.IsEmpty(Codes(null));
            CollectionAssert.AreEqual(new[] { "INVALID_LASER_MODE", "LASER_HAS_MAGAZINE" }, Codes(guns));
            var mended = DefOf(TacSimSpaceFitAuditModel.RepairSpaceFit(doc, GunboatFitId, out _, guns), GunboatFitId)["mounts"][0];
            Assert.AreEqual((false, "defence"), (mended.ContainsKey("magazine"), mended.Str("mode")));

            // The loader takes only the modes that the row works in.
            var defenceOnly = HeavyBeamPack();
            DefOf(defenceOnly, HeavyBeamId)["family"]["laser"]["modes"].RemoveKey("offence");
            var narrow = TacSimGunCatalogModel.Lay(new[] { defenceOnly });
            slot.RemoveKey("magazine");
            slot["modes"] = JsonNode.Parse(@"[""offence""]");
            slot["mode"] = JsonNode.FromString("offence");
            CollectionAssert.IsEmpty(Codes(guns));
            CollectionAssert.AreEqual(new[] { "INVALID_LASER_MODE" }, Codes(narrow));
            Assert.AreEqual("defence", DefOf(TacSimSpaceFitAuditModel.RepairSpaceFit(doc, GunboatFitId, out _, narrow), GunboatFitId)["mounts"][0].Str("mode"));

            List<string> Codes(GunCatalog catalog) =>
                TacSimSpaceFitAuditModel.Analyze(DefOf(doc, GunboatFitId), catalog).Findings
                    .Where(f => f.Severity == "error").Select(f => f.Code).ToList();
        }

        [Test]
        public void Presets_KnowANewBeamChargeFromThePackThatDeclaresIt()
        {
            var doc = Read("weapons/laser_mk1.json");
            DefOf(doc, LaserId)["ammunition"] = JsonNode.FromString("tacsim.ammunition.cell_mk2");
            DefOf(doc, LaserId)["delivery"] = JsonNode.FromString("direct");
            var guns = TacSimGunCatalogModel.Lay(new[]
            {
                Renamed("ammunition/laser_charge.json", "tacsim.ammunition.laser_charge", "tacsim.pack.cell_mk2", "tacsim.ammunition.cell_mk2"),
            });
            var beam = TacSimWeaponCompareModel.RolePresets.First(p => p.Delivery == "beam");
            var shell = TacSimWeaponCompareModel.RolePresets.First(p => p.Delivery == "direct");
            Assert.AreEqual("tacsim.ammunition.cell_mk2", AmmunitionAfter(beam, guns));
            Assert.AreEqual(shell.Ammunition, AmmunitionAfter(shell, guns));

            // Of ammunition that no known pack declares, the gun's own delivery tells.
            DefOf(doc, LaserId)["delivery"] = JsonNode.FromString("beam");
            Assert.AreEqual("tacsim.ammunition.cell_mk2", AmmunitionAfter(beam, null));
            Assert.AreEqual(shell.Ammunition, AmmunitionAfter(shell, null));

            string AmmunitionAfter(StudioWeaponRolePreset preset, GunCatalog catalog) =>
                DefOf(TacSimWeaponCompareModel.ApplyWeaponRolePreset(doc, LaserId, preset.Id, catalog), LaserId).Str("ammunition");
        }

        [Test]
        public void Workspace_ChangesNoReferenceToAnEntryThatAnotherPackHolds()
        {
            var gun = NewGunPack("tacsim.pack.he_120");
            var others = new[] { NewShellPack(), HeavyBeamPack(), GunboatPack() };
            var own = new List<StagedContentFile> { Staged("fit", "space/gunboat_fit.json", GunboatFitPack()), Staged("gun", "weapons/cannon_120.json", gun) };
            var all = new List<StagedContentFile>(own)
            {
                Staged("mount", "space/heavy_beam.json", others[1]),
                Staged("shell", "ammunition/he_120.json", others[0]),
                Staged("unit", "units/gunboat.json", others[2]),
            };
            var onServer = ServerUnits();
            onServer.GunPacks.AddRange(others);
            foreach (var (files, catalog) in new[] { (all, ServerUnits()), (own, onServer) })
            {
                Assert.IsFalse(TacSimWorkspaceQualityRollupModel.HealStagedPacks(files, catalog).Healed);
                foreach (var row in TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(files, catalog).Rows.Where(r => r.Id == "fit" || r.Id == "gun"))
                    Assert.AreEqual((0, 0, true), (row.BaselineErrors, row.CurrentErrors, row.CurrentReady), row.Id);
                // A fit with a fault of its own gets that fault mended, and keeps its mount and its hull.
                var faulty = GunboatFitPack();
                DefOf(faulty, GunboatFitId)["mounts"][0].RemoveKey("mode");
                var mended = TacSimWorkspaceQualityRollupModel.HealStagedPacks(
                    files.Select(f => f.Id == "fit" ? Staged("fit", f.RepoPath, faulty) : f).ToList(), catalog).HealedFiles;
                Assert.AreEqual("fit", mended.Single().Id);
                Assert.AreEqual(GunboatFitPack().ToJson(), mended.Single().NextDoc.ToJson());
            }

            // A gun that lacks the pin of its staged ammunition gets that pin and keeps its shell.
            all[1] = Staged("gun", "weapons/cannon_120.json", NewGunPack());
            var rows = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(all, ServerUnits()).Rows;
            var alone = TacSimGroundWeaponAuditModel.AnalyzePackReadiness(NewGunPack(), null, TacSimGunCatalogModel.Lay(others));
            Assert.AreEqual(alone.ReadinessScore, rows.Single(r => r.Id == "gun").ReadinessScore);
            var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(all, ServerUnits()).HealedFiles;
            Assert.AreEqual("gun", healed.Single().Id);
            Assert.AreEqual(gun.ToJson(), healed.Single().NextDoc.ToJson());

            // While a server pack is unread, nobody can say that a reference leads nowhere.
            var unread = ServerUnits();
            unread.GunPacksUnread = true;
            own[1] = all[1];
            Assert.IsFalse(TacSimWorkspaceQualityRollupModel.HealStagedPacks(own, unread).Healed);
            Assert.AreEqual(2, TacSimWorkspaceQualityRollupModel.HealStagedPacks(own, ServerUnits()).HealedFiles.Count);

        }

        private static StagedContentFile Staged(string id, string path, JsonNode doc) =>
            new StagedContentFile { Id = id, RepoPath = path, CurrentDoc = doc, BaselinePrettyJson = doc.ToPrettyJson() };

        [Test]
        public void CloneAndBatch_KeepTheReferencesThatLeadToOtherStagedPacks()
        {
            var fit = GunboatFitPack();
            var files = new List<StagedContentFile>
            {
                Staged("fit", "space/gunboat_fit.json", fit),
                Staged("gun", "weapons/cannon_120.json", NewGunPack()),
                Staged("mount", "space/heavy_beam.json", HeavyBeamPack()),
                Staged("shell", "ammunition/he_120.json", NewShellPack()),
                Staged("unit", "units/gunboat.json", GunboatPack()),
            };

            var clone = TacSimPackClonerModel.CloneAndHealDocumentWithNewSlug(
                fit, "tacsim.pack.gunboat_fit", "space/gunboat_fit.json", "patrol_fit", "", ServerUnits(), files);
            var family = TacSimPackClonerModel.CloneVariantFamilyBatch(
                fit, "tacsim.pack.gunboat_fit", "space/gunboat_fit.json",
                TacSimPackClonerModel.ParseVariantFamilySpecs("patrol_fit, raider_fit"), ServerUnits(), files);
            Assert.AreEqual((0, 0), (clone.BeforeVerification.QualityErrorCount, clone.DomainHealActions));
            Assert.AreEqual(2, family.ReadyCount);
            var variants = family.CombinedWizardResult;
            foreach (var made in new[] { clone.Result.Primary, variants.Primary }.Concat(variants.Companions))
            {
                var def = made.Doc["entries"].AsObject().Single().Value["def"];
                Assert.AreEqual("tacsim.unit.gunboat", def.Str("unit"));
                Assert.AreEqual(DefOf(fit, GunboatFitId)["mounts"].ToJson(), def["mounts"].ToJson());
            }

            // The gun lacks the pin of its ammunition's pack: the heal adds it and changes no shell.
            var affected = TacSimBatchRebalanceModel.PreviewBatchMacro(
                files, new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleWeaponCycleHeat, DeltaPct = 10 }).AffectedFiles;
            Assert.AreEqual("gun", affected.Single().Id);
            var guard = TacSimBatchRebalanceModel.EvaluateBatchSafetyGuard(files, affected, ServerUnits()).Rows.Single();
            var row = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(files, ServerUnits()).Rows.Single(r => r.Id == "gun");
            Assert.AreEqual((row.ErrorCount, row.ReadinessScore), (guard.ErrorsBefore, guard.ScoreBefore));
            var wanted = affected[0].NextDoc.Clone();
            wanted["manifest"]["requires"] = NewGunPack("tacsim.pack.he_120")["manifest"]["requires"];
            var healed = TacSimBatchRebalanceModel.ApplyBatchWithRegressionHeal(files, affected, ServerUnits());
            Assert.AreEqual(wanted.ToJson(), healed.FinalUpdates.Single().NextDoc.ToJson());
        }

        [Test]
        public void Workspace_JudgesTheArsenalByItsStagedUnits()
        {
            // A new laser on a new tank that cools it well.
            var gun = new StagedContentFile { Id = "gun", RepoPath = "weapons/laser_mk9.json", CurrentDoc = NewLaser("weapons/laser_mk1.json") };
            var unit = new StagedContentFile { Id = "unit", RepoPath = "units/tank.json", CurrentDoc = NewLaser("units/line_tank_laser.json") };
            CollectionAssert.Contains(Codes(gun), "NO_THERMALLY_SUSTAINABLE_WEAPON");
            CollectionAssert.DoesNotContain(Codes(gun, unit), "NO_THERMALLY_SUSTAINABLE_WEAPON");

            static JsonNode NewLaser(string file)
            {
                var doc = JsonNode.Parse(Read(file).ToJson().Replace("laser_mk1", "laser_mk9"));
                foreach (var kv in doc["entries"].AsObject())
                    if (kv.Value.Str("kind") == "unit") kv.Value["def"]["heat_dissipation_per_s"] = JsonNode.FromLong(1000);
                return doc;
            }

            static List<string> Codes(params StagedContentFile[] files) =>
                TacSimWorkspaceQualityRollupModel.AuditWorkspaceCatalogExecutiveMatrix(files).TopBlockers.Select(b => b.Code).ToList();
        }

        private const string TankPack = "tacsim.pack.line_tank";
        private const string CannonPack = "tacsim.pack.cannon_105";

        private static JsonNode Server(string packId, string repoPath, JsonNode content)
        {
            var res = JsonNode.Parse(@"{ ""status"": ""document"", ""latched_version"": 1, ""retired"": false }");
            res["id"] = JsonNode.FromString(packId);
            res["repo_path"] = JsonNode.FromString(repoPath);
            res["content"] = content;
            return res;
        }

        // Answer every request in the queue, and those that the answers bring, from the packs of a server.
        private static void Answer(MushWsClient ws, Dictionary<string, JsonNode> server)
        {
            while (ws.TryDequeueOutbound(out string wire))
            {
                var data = JsonNode.Parse(wire)["d"];
                var request = data["request"]["request"];
                JsonNode result;
                if (request.Str("op") == "catalog")
                {
                    result = JsonNode.Parse(@"{ ""status"": ""catalog"", ""catalog"": { ""packs"": [
                        { ""id"": """ + TankPack + @""", ""repo_path"": ""units/line_tank.json"", ""version"": 1 },
                        { ""id"": """ + CannonPack + @""", ""repo_path"": ""weapons/cannon_105.json"", ""version"": 1 }] } }");
                }
                else if (!server.TryGetValue(request.Str("id"), out result))
                {
                    result = JsonNode.Parse(@"{ ""status"": ""error"", ""code"": ""internal"", ""message"": ""no"" }");
                }
                var reply = JsonNode.Parse(@"{ ""result"": { ""service"": ""content_studio"" } }");
                reply["id"] = data["id"];
                reply["result"]["result"] = result.Clone();
                ws.InjectSyntheticEnvelope(new MushEnvelope { Seq = 1, EventType = "invoke_result", Data = reply });
                ws.PumpMainThread();
            }
        }

        private static void WithStudio(Action<TacSimContentStudioModal, MushWsClient> body)
        {
            var go = new GameObject("GunCatalogStudioHost");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    body(modal, ws);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static JsonNode Cannon(long cycleMs)
        {
            var doc = Read("weapons/cannon_105.json");
            DefOf(doc, CannonId)["cycle_ms"] = JsonNode.FromLong(cycleMs);
            return doc;
        }

        [Test]
        public void UnitDesigner_ScoresWithTheServersGunsAndThenTheStagedOnes()
        {
            WithStudio((modal, ws) =>
            {
                var server = new Dictionary<string, JsonNode> { [TankPack] = Server(TankPack, "units/line_tank.json", Read("units/line_tank.json")) };
                modal.SelectTab(ContentStudioTab.Units);
                modal.RequestCatalog();
                Answer(ws, server);
                var view = modal.UnitDesignerView;
                view.SetDuelParameters("heavy_mk1");
                Assert.AreEqual(8.0, view.LastDuelResult.Weapons[0].RawDps, 0.01);
                StringAssert.Contains("could not all be read", modal.BannerText);
                Assert.IsTrue(modal.Catalog.GunPacksUnread);

                server[CannonPack] = Server(CannonPack, "weapons/cannon_105.json", Cannon(30000));
                modal.RequestCatalog();
                Answer(ws, server);
                Assert.IsFalse(modal.Catalog.GunPacksUnread);
                StringAssert.DoesNotContain("could not all be read", modal.BannerText);
                Assert.AreEqual(4.0, view.LastDuelResult.Weapons[0].RawDps, 0.01);
                Assert.AreEqual(TankPack, modal.SelectedDocumentId);

                modal.Workspace.StageEdit(CannonPack, "weapons/cannon_105.json", Cannon(30000), Cannon(7500));
                modal.SelectTab(ContentStudioTab.Units);
                view.SetCompareTarget("heavy_mk1");
                Assert.AreEqual(16.0, view.LastDuelResult.Weapons[0].RawDps, 0.01);

                var tank = TacSimUnitDesignerModel.Parse(Read("units/line_tank.json"));
                var heavy = TacSimCombatDuelModel.BuildBenchmarkOpponentModel("heavy_mk1");
                var staged = Figures(TacSimGunCatalogModel.Lay(new[] { Cannon(7500) }));
                var shipped = Figures(null);
                var shown = new[]
                {
                    Sweep(view.LastRangeSweep), Bench(view.LastBenchmarkMatrix), view.LastCounterPickMatrix.Markdown,
                    TacSimUnitCompareModel.FormatMarkdown(view.LastComparisonReport), Parity(view.LastMatchupParity),
                    Parity(view.RunMatchupParityAudit()), Parity(view.TriggerAutoTuneForMatchup().BeforeReport),
                };
                for (int i = 0; i < shown.Length; i++)
                {
                    Assert.AreEqual(staged[i], shown[i], $"figure {i}");
                    Assert.AreNotEqual(shipped[i], shown[i], $"figure {i}");
                }

                string[] Figures(GunCatalog guns)
                {
                    var options = new TacSimUnitCompareModel.StudioUnitMatchupParityOptions { Guns = guns };
                    string parity = Parity(TacSimUnitCompareModel.AnalyzeMatchupParity(tank, heavy, options));
                    return new[]
                    {
                        Sweep(TacSimCombatDuelModel.SweepDuelAcrossRanges(tank, "heavy_mk1", "front", guns)),
                        Bench(TacSimCombatDuelModel.EvaluateUnitAgainstBenchmarks(tank, 1000.0, "front", guns)),
                        TacSimCombatDuelModel.BuildUnitCounterPickMatrix(tank, "front", guns).Markdown,
                        TacSimUnitCompareModel.FormatMarkdown(TacSimUnitCompareModel.Compare(tank, heavy, 1000.0, "front", true, guns)),
                        parity, parity, parity,
                    };
                }
            });

            static string Sweep(TacSimCombatDuelModel.StudioDuelRangeSweepReport r) => string.Join(" ", r.Rows.Select(x => x.TotalEffectiveDps));
            static string Bench(TacSimCombatDuelModel.StudioUnitBenchmarkMatrixReport r) => string.Join(" ", r.Rows.Select(x => x.AttackerTtkS));
            static string Parity(TacSimUnitCompareModel.StudioUnitMatchupParityReport r) => r.LeftTtkS + " " + r.RightTtkS;
        }

        [Test]
        public void GunPackReads_KeepTheTextThatTheAuthorTyped()
        {
            WithStudio((modal, ws) =>
            {
                var server = new Dictionary<string, JsonNode>
                {
                    [TankPack] = Server(TankPack, "units/line_tank.json", Read("units/line_tank.json")),
                    [CannonPack] = Server(CannonPack, "weapons/cannon_105.json", Cannon(30000)),
                };
                modal.SelectTab(ContentStudioTab.Units);
                modal.RequestCatalog();
                Answer(ws, server);
                modal.SetRawJsonVisible(true);
                var raw = typeof(TacSimContentStudioModal)
                    .GetField("_rawJsonInput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .GetValue(modal) as UnityEngine.UI.InputField;
                raw.text = "typed, not applied";

                modal.RequestCatalog();
                Answer(ws, server);
                Assert.IsFalse(modal.Catalog.GunPacksUnread);
                Assert.AreEqual("typed, not applied", raw.text);

                server.Remove(CannonPack);
                modal.RequestCatalog();
                Answer(ws, server);
                Assert.IsTrue(modal.Catalog.GunPacksUnread);
                Assert.AreEqual("typed, not applied", raw.text);
            });
        }

        [Test]
        public void ComponentView_KnowsTheStagedPacksBesideTheOpenOne()
        {
            var catalog = ServerUnits();
            var opened = new (string Entry, JsonNode Doc)[]
            {
                (GunboatFitId, GunboatFitPack()),
                ("tacsim.weapon.cannon_120", NewGunPack()),
            };
            var go = new GameObject("ComponentStagedHost");
            try
            {
                foreach (var (entry, doc) in opened)
                {
                    JsonNode committed = null;
                    var view = new TacSimComponentStudioView(go.transform, null, (next, _) => committed = next, _ => { });
                    var guns = TacSimGunCatalogModel.ForStudio(catalog, new[] { NewShellPack(), HeavyBeamPack(), GunboatPack(), doc });
                    view.Refresh(doc, entry, catalog, guns);
                    if (entry == GunboatFitId)
                    {
                        Assert.AreEqual(0, view.LastSpaceFitPackReadiness.TotalErrors);
                        Assert.IsFalse(view.TriggerHealSpaceFitPack().Changed);
                        Assert.AreEqual(0, view.TriggerRepairSpaceFit());
                        Assert.IsNull(committed);

                        var faulty = doc.Clone();
                        DefOf(faulty, GunboatFitId)["mounts"][0].RemoveKey("mode");
                        view.Refresh(faulty, entry, catalog, guns);
                        Assert.AreEqual(1, view.TriggerRepairSpaceFit());
                        Assert.AreEqual(doc.ToJson(), committed.ToJson());
                    }
                    else
                    {
                        CollectionAssert.IsEmpty(view.LastGroundWeaponPackReadiness.UnknownAmmoWeaponIds);
                        // The heal adds the pin that the gun lacks, and keeps the gun's shell.
                        view.TriggerHealGroundWeaponArsenal();
                        Assert.AreEqual(NewGunPack("tacsim.pack.he_120").ToJson(), committed.ToJson());
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
