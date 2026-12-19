// Pure DOM-free Weapon Role Presets & Side-by-Side Hit-Probability Curve Comparison
// engine for Unity Content Studio (1:1 parity with web/src/lib/content/weapon-compare.ts).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioWeaponRolePreset
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Delivery = "direct";
        public long CycleMs = 10000L;
        public long BurstRounds = 1L;
        public long MuzzleSpeedCms = 140000L;
        public long HeatPerShot = 14L;
        public (int MaxRangeM, int DispersionMrad)[] Bands = Array.Empty<(int, int)>();
    }

    public sealed class StudioWeaponCurveSample
    {
        public int RangeM;
        public int LeftHitPct;
        public int RightHitPct;
        public bool LeftInRange;
        public bool RightInRange;
    }

    public sealed class StudioWeaponComparisonReport
    {
        public string LeftLabel = string.Empty;
        public string RightLabel = string.Empty;
        public double TargetWidthM = 3.5;
        public int MaxChartRangeM;
        public int LeftMaxRangeM;
        public int RightMaxRangeM;
        public double LeftRpm;
        public double RightRpm;
        public double LeftHeatPerMin;
        public double RightHeatPerMin;
        public int LeftHit500;
        public int RightHit500;
        public int LeftHit1000;
        public int RightHit1000;
        public int LeftHit1500;
        public int RightHit1500;
        public int LeftAvgHitPct;
        public int RightAvgHitPct;
        public readonly List<StudioWeaponCurveSample> Samples = new List<StudioWeaponCurveSample>();
    }

    public static class TacSimWeaponCompareModel
    {
        public static readonly StudioWeaponRolePreset[] RolePresets =
        {
            new StudioWeaponRolePreset
            {
                Id = "tank_cannon", Label = "Main Tank Cannon", Delivery = "direct",
                CycleMs = 10000, BurstRounds = 1, MuzzleSpeedCms = 140000, HeatPerShot = 14,
                Bands = new[] { (400, 2), (1400, 5), (2200, 9) },
            },
            new StudioWeaponRolePreset
            {
                Id = "autocannon", Label = "Rapid Autocannon", Delivery = "direct",
                CycleMs = 5000, BurstRounds = 4, MuzzleSpeedCms = 110000, HeatPerShot = 8,
                Bands = new[] { (500, 4), (1200, 8), (1800, 14) },
            },
            new StudioWeaponRolePreset
            {
                Id = "beam_laser", Label = "Tactical Pulse Laser", Delivery = "beam",
                CycleMs = 5000, BurstRounds = 1, MuzzleSpeedCms = 0, HeatPerShot = 22,
                Bands = new[] { (600, 1), (1500, 3), (2500, 6) },
            },
            new StudioWeaponRolePreset
            {
                Id = "sniper_rail", Label = "Long-Range Railgun", Delivery = "direct",
                CycleMs = 15000, BurstRounds = 1, MuzzleSpeedCms = 240000, HeatPerShot = 28,
                Bands = new[] { (1000, 1), (2200, 2), (3200, 4) },
            },
            new StudioWeaponRolePreset
            {
                Id = "coax_mg", Label = "Coaxial MG", Delivery = "direct",
                CycleMs = 5000, BurstRounds = 6, MuzzleSpeedCms = 85000, HeatPerShot = 3,
                Bands = new[] { (300, 6), (800, 12) },
            },
        };

        public static readonly StudioWeaponRolePreset[] ShippedBenchmarks =
        {
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.cannon_105", Label = "105 mm Cannon (Doc 49)", Delivery = "direct",
                CycleMs = 10000, BurstRounds = 1, MuzzleSpeedCms = 140000, HeatPerShot = 14,
                Bands = new[] { (1000, 2), (2000, 6) },
            },
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.autocannon_30", Label = "30 mm Autocannon (Doc 49)", Delivery = "direct",
                CycleMs = 5000, BurstRounds = 3, MuzzleSpeedCms = 110000, HeatPerShot = 6,
                Bands = new[] { (800, 5), (1500, 10) },
            },
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.laser_mk1", Label = "Pulse Laser Mk1 (Doc 49)", Delivery = "beam",
                CycleMs = 5000, BurstRounds = 1, MuzzleSpeedCms = 0, HeatPerShot = 20,
                Bands = new[] { (1200, 2), (2400, 4) },
            },
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.mg_coax", Label = "Coaxial MG (Doc 49)", Delivery = "direct",
                CycleMs = 5000, BurstRounds = 6, MuzzleSpeedCms = 85000, HeatPerShot = 2,
                Bands = new[] { (400, 8), (800, 16) },
            },
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.missile_lr", Label = "Long-Range Missile (Doc 49)", Delivery = "direct",
                CycleMs = 30000, BurstRounds = 1, MuzzleSpeedCms = 60000, HeatPerShot = 0,
                Bands = new[] { (600, 12), (3000, 2) },
            },
        };

        private static JsonNode BuildBandsNode((int MaxRangeM, int DispersionMrad)[] bands)
        {
            var arr = JsonNode.NewArray();
            for (int i = 0; i < bands.Length; i++)
            {
                var row = JsonNode.NewObject();
                row["max_range_cm"] = JsonNode.FromLong(bands[i].MaxRangeM * 100L);
                row["dispersion_mrad"] = JsonNode.FromLong(bands[i].DispersionMrad);
                arr.Add(row);
            }
            return arr;
        }

        private static JsonNode PresetToDef(StudioWeaponRolePreset preset)
        {
            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(preset.Label);
            def["delivery"] = JsonNode.FromString(preset.Delivery);
            def["cycle_ms"] = JsonNode.FromLong(preset.CycleMs);
            def["burst_rounds"] = JsonNode.FromLong(preset.BurstRounds);
            def["muzzle_speed_cms"] = JsonNode.FromLong(preset.MuzzleSpeedCms);
            def["heat_per_shot"] = JsonNode.FromLong(preset.HeatPerShot);
            def["bands"] = BuildBandsNode(preset.Bands);
            return def;
        }

        public static JsonNode ApplyWeaponRolePreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(entryId) || string.IsNullOrWhiteSpace(presetId))
                return doc;
            StudioWeaponRolePreset preset = null;
            for (int i = 0; i < RolePresets.Length; i++)
            {
                if (string.Equals(RolePresets[i].Id, presetId, StringComparison.Ordinal))
                {
                    preset = RolePresets[i];
                    break;
                }
            }
            if (preset == null) return doc;
            var entries = doc["entries"];
            if (!entries.IsObject || !entries.ContainsKey(entryId)) return doc;
            var entry = entries[entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "weapon" || !entry["def"].IsObject)
                return doc;

            var nextDef = entry["def"].Clone();
            nextDef["delivery"] = JsonNode.FromString(preset.Delivery);
            nextDef["cycle_ms"] = JsonNode.FromLong(preset.CycleMs);
            nextDef["burst_rounds"] = JsonNode.FromLong(preset.BurstRounds);
            nextDef["muzzle_speed_cms"] = JsonNode.FromLong(preset.MuzzleSpeedCms);
            nextDef["heat_per_shot"] = JsonNode.FromLong(preset.HeatPerShot);
            nextDef["bands"] = BuildBandsNode(preset.Bands);
            return TacSimContentStudioModel.UpdateRulesPackEntryDef(doc, entryId, nextDef);
        }

        public static (bool inRange, int hitPct) EvaluateWeaponHitAtRange(JsonNode def, double rangeM, double targetWidthM = 3.5)
        {
            var b = TacSimContentStudioModel.ComputeWeaponBallistics(def);
            if (b.Bands.Count == 0 || rangeM > b.MaxRangeM)
                return (false, 0);
            double disp = b.Bands[b.Bands.Count - 1].DispersionMrad;
            for (int i = 0; i < b.Bands.Count; i++)
            {
                if (rangeM <= b.Bands[i].MaxRangeM)
                {
                    disp = b.Bands[i].DispersionMrad;
                    break;
                }
            }
            return (true, TacSimComponentStudioModel.ComputeEngineHitProbPct(rangeM, disp, targetWidthM));
        }

        public static StudioWeaponComparisonReport CompareWeaponDefs(
            JsonNode leftDef,
            string leftLabel,
            string compareTargetId,
            JsonNode packDoc = null,
            double targetWidthM = 3.5)
        {
            JsonNode rightDef = null;
            string rightLabel = compareTargetId ?? string.Empty;

            if (packDoc != null && packDoc.IsObject && packDoc["entries"].IsObject && !string.IsNullOrEmpty(compareTargetId) && packDoc["entries"].ContainsKey(compareTargetId))
            {
                var sibling = packDoc["entries"][compareTargetId];
                if (sibling.IsObject && sibling.Str("kind", string.Empty) == "weapon" && sibling["def"].IsObject)
                {
                    rightDef = sibling["def"];
                    rightLabel = rightDef.Str("label", compareTargetId);
                }
            }
            if (rightDef == null)
            {
                StudioWeaponRolePreset bench = ShippedBenchmarks[0];
                for (int i = 0; i < ShippedBenchmarks.Length; i++)
                {
                    if (string.Equals(ShippedBenchmarks[i].Id, compareTargetId, StringComparison.Ordinal))
                    {
                        bench = ShippedBenchmarks[i];
                        break;
                    }
                }
                rightDef = PresetToDef(bench);
                rightLabel = bench.Label;
            }

            var leftB = TacSimContentStudioModel.ComputeWeaponBallistics(leftDef);
            var rightB = TacSimContentStudioModel.ComputeWeaponBallistics(rightDef);
            double leftHeatMin = TacSimComponentStudioModel.ComputeWeaponHeatPerMinute(leftDef);
            double rightHeatMin = TacSimComponentStudioModel.ComputeWeaponHeatPerMinute(rightDef);
            int maxChartRangeM = Math.Max(500, Math.Max((int)Math.Round(leftB.MaxRangeM, MidpointRounding.AwayFromZero), (int)Math.Round(rightB.MaxRangeM, MidpointRounding.AwayFromZero)));

            var report = new StudioWeaponComparisonReport
            {
                LeftLabel = string.IsNullOrWhiteSpace(leftLabel) ? "Active Weapon" : leftLabel,
                RightLabel = rightLabel,
                TargetWidthM = targetWidthM,
                MaxChartRangeM = maxChartRangeM,
                LeftMaxRangeM = (int)Math.Round(leftB.MaxRangeM, MidpointRounding.AwayFromZero),
                RightMaxRangeM = (int)Math.Round(rightB.MaxRangeM, MidpointRounding.AwayFromZero),
                LeftRpm = leftB.RoundsPerMinute,
                RightRpm = rightB.RoundsPerMinute,
                LeftHeatPerMin = leftHeatMin,
                RightHeatPerMin = rightHeatMin,
                LeftHit500 = EvaluateWeaponHitAtRange(leftDef, 500.0, targetWidthM).hitPct,
                RightHit500 = EvaluateWeaponHitAtRange(rightDef, 500.0, targetWidthM).hitPct,
                LeftHit1000 = EvaluateWeaponHitAtRange(leftDef, 1000.0, targetWidthM).hitPct,
                RightHit1000 = EvaluateWeaponHitAtRange(rightDef, 1000.0, targetWidthM).hitPct,
                LeftHit1500 = EvaluateWeaponHitAtRange(leftDef, 1500.0, targetWidthM).hitPct,
                RightHit1500 = EvaluateWeaponHitAtRange(rightDef, 1500.0, targetWidthM).hitPct,
            };

            const int sampleCount = 8;
            int leftSum = 0, leftIn = 0, rightSum = 0, rightIn = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                int rangeM = (int)Math.Round(100.0 + ((maxChartRangeM - 100.0) * i) / (sampleCount - 1), MidpointRounding.AwayFromZero);
                var l = EvaluateWeaponHitAtRange(leftDef, rangeM, targetWidthM);
                var r = EvaluateWeaponHitAtRange(rightDef, rangeM, targetWidthM);
                if (l.inRange) { leftSum += l.hitPct; leftIn++; }
                if (r.inRange) { rightSum += r.hitPct; rightIn++; }
                report.Samples.Add(new StudioWeaponCurveSample
                {
                    RangeM = rangeM,
                    LeftHitPct = l.hitPct,
                    RightHitPct = r.hitPct,
                    LeftInRange = l.inRange,
                    RightInRange = r.inRange,
                });
            }
            report.LeftAvgHitPct = leftIn > 0 ? (int)Math.Round(leftSum / (double)leftIn, MidpointRounding.AwayFromZero) : 0;
            report.RightAvgHitPct = rightIn > 0 ? (int)Math.Round(rightSum / (double)rightIn, MidpointRounding.AwayFromZero) : 0;
            return report;
        }
    }
}
