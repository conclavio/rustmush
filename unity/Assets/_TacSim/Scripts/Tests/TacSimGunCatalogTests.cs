// The gun catalog, and the gun, mount, fit and resolution tools that read it, against the REAL
// shipped packs under `crates/tacsim/content`.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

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

            var wanted = FilesIn("ammunition").Concat(FilesIn("weapons"))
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
    }
}
