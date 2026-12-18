using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioResolutionKnot
    {
        public double X;
        public double PPermille;
    }

    public sealed class StudioResolutionAnalysis
    {
        public string Label = string.Empty;
        public int PMin = 10;
        public int PMax = 950;
        public readonly List<StudioResolutionKnot> Knots = new List<StudioResolutionKnot>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioShotProbeResult
    {
        public double AngularSizeMrad;
        public int XRatio;
        public int RawPermille;
        public int ClampedPermille;
        public double HitChancePct;
    }

    public sealed class StudioArmorBreachBenchmark
    {
        public string PlateLabel = string.Empty;
        public int ArmorPoints;
        public int RoundsToBreach;
        public int LoadPctUsed;
    }

    public sealed class StudioAmmunitionAnalysis
    {
        public string Label = string.Empty;
        public int Damage;
        public string PenetrationClass = "he";
        public int CountPerLoad;
        public int TotalLoadDamage;
        public readonly List<StudioArmorBreachBenchmark> Benchmarks = new List<StudioArmorBreachBenchmark>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioComputeCoreAnalysis
    {
        public string Label = string.Empty;
        public string CoreClass = "I";
        public bool Governed = true;
        public double ThinkIntervalS = 1.0;
        public int OpsPerThink = 1500;
        public int ContactRows = 12;
        public int OddsRows = 2;
        public int ConditionSlots = 2;
        public int MemoryKeys = 32;
    }

    public sealed class StudioPowerPlantAnalysis
    {
        public string Label = string.Empty;
        public double MassKg;
        public double MassTons;
        public string SizeTier = string.Empty;
        public readonly List<string> States = new List<string>();
        public readonly List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Pure C# parity analyzer for Direct-Fire Resolution (`resolution.json`), Ammunition
    /// (`ammunition/*.json`), Compute Cores (`cores/cores.json`), and Power Plants
    /// (`plants/plants.json`) — mirrors `web/src/lib/content/ballistics-power-studio.ts`.
    /// </summary>
    public static class TacSimBallisticsPowerModel
    {
        private static readonly (string label, int armor)[] Benchmarks =
        {
            ("Light Plate", 100),
            ("Tank Rear", 150),
            ("Tank Side", 250),
            ("Tank Front", 400),
            ("Heavy Glacis", 600),
        };

        public static StudioResolutionAnalysis AnalyzeResolution(JsonNode def)
        {
            var res = new StudioResolutionAnalysis();
            if (def == null || !def.IsObject) return res;
            res.Label = def.Str("label", "Direct-fire resolution");
            res.PMin = Math.Max(0, Math.Min(1000, def.Int("p_min", 10)));
            res.PMax = Math.Max(0, Math.Min(1000, def.Int("p_max", 950)));

            var curve = def["hit_curve"].AsArray();
            if (curve != null)
            {
                for (int i = 0; i < curve.Count; i++)
                {
                    var pt = curve[i].AsArray();
                    if (pt != null && pt.Count >= 2)
                        res.Knots.Add(new StudioResolutionKnot { X = pt[0].AsDouble(0), PPermille = pt[1].AsDouble(0) });
                }
            }

            if (res.PMin >= res.PMax) res.Warnings.Add($"p_min ({res.PMin}) must be < p_max ({res.PMax}).");
            if (res.Knots.Count < 2) res.Warnings.Add("hit_curve requires at least two knots.");
            for (int i = 1; i < res.Knots.Count; i++)
            {
                if (res.Knots[i].X <= res.Knots[i - 1].X)
                {
                    res.Warnings.Add($"hit_curve x-values must strictly increase at knot #{i}.");
                    break;
                }
                if (res.Knots[i].PPermille < res.Knots[i - 1].PPermille)
                {
                    res.Warnings.Add($"hit_curve probability drops at knot #{i}.");
                    break;
                }
            }
            return res;
        }

        public static StudioShotProbeResult EvaluateShot(
            StudioResolutionAnalysis res,
            double targetWidthCm,
            double rangeM,
            double errorConeMrad)
        {
            double safeRange = Math.Max(1.0, rangeM);
            double safeErr = Math.Max(0.05, errorConeMrad);
            double ang = (Math.Max(1.0, targetWidthCm) * 10.0) / safeRange;
            double x = (ang * 1000.0) / safeErr;

            double raw = res != null ? res.PMin : 10.0;
            if (res != null && res.Knots.Count > 0)
            {
                if (x <= res.Knots[0].X) raw = res.Knots[0].PPermille;
                else if (x >= res.Knots[res.Knots.Count - 1].X) raw = res.Knots[res.Knots.Count - 1].PPermille;
                else
                {
                    for (int i = 1; i < res.Knots.Count; i++)
                    {
                        var a = res.Knots[i - 1];
                        var b = res.Knots[i];
                        if (x <= b.X)
                        {
                            double t = (x - a.X) / Math.Max(1e-6, b.X - a.X);
                            raw = a.PPermille + (b.PPermille - a.PPermille) * t;
                            break;
                        }
                    }
                }
            }

            int pMin = res != null ? res.PMin : 10;
            int pMax = res != null ? res.PMax : 950;
            int clamped = (int)Math.Round(Math.Max(pMin, Math.Min(pMax, raw)));
            return new StudioShotProbeResult
            {
                AngularSizeMrad = Math.Round(ang, 2),
                XRatio = (int)Math.Round(x),
                RawPermille = (int)Math.Round(raw),
                ClampedPermille = clamped,
                HitChancePct = clamped / 10.0,
            };
        }

        public static StudioAmmunitionAnalysis AnalyzeAmmunition(JsonNode def)
        {
            var res = new StudioAmmunitionAnalysis();
            if (def == null || !def.IsObject) return res;
            res.Label = def.Str("label", "Ammunition");
            res.Damage = Math.Max(0, def.Int("damage", 0));
            res.PenetrationClass = def.Str("penetration_class", "he");
            res.CountPerLoad = Math.Max(0, def.Int("count_per_load", 0));
            res.TotalLoadDamage = res.Damage * res.CountPerLoad;
            if (res.Damage <= 0) res.Warnings.Add("Ammunition damage is zero.");
            if (res.CountPerLoad <= 0) res.Warnings.Add("count_per_load is zero.");

            for (int i = 0; i < Benchmarks.Length; i++)
            {
                int rounds = res.Damage > 0 ? (int)Math.Ceiling((double)Benchmarks[i].armor / res.Damage) : 0;
                int pct = res.CountPerLoad > 0 && rounds > 0
                    ? Math.Min(100, (int)Math.Round((double)rounds / res.CountPerLoad * 100.0))
                    : 0;
                res.Benchmarks.Add(new StudioArmorBreachBenchmark
                {
                    PlateLabel = Benchmarks[i].label,
                    ArmorPoints = Benchmarks[i].armor,
                    RoundsToBreach = rounds,
                    LoadPctUsed = pct,
                });
            }
            return res;
        }

        public static StudioComputeCoreAnalysis AnalyzeComputeCore(JsonNode def)
        {
            var res = new StudioComputeCoreAnalysis();
            if (def == null || !def.IsObject) return res;
            res.Label = def.Str("label", "Compute Core");
            res.Governed = def.Bool("governed", true);
            string cls = def.Str("class", "I");
            if (cls == "III")
            {
                res.CoreClass = "III";
                res.ThinkIntervalS = 0.25;
                res.OpsPerThink = 4500;
                res.ContactRows = 24;
                res.OddsRows = 8;
                res.ConditionSlots = 6;
                res.MemoryKeys = 128;
            }
            else if (cls == "II")
            {
                res.CoreClass = "II";
                res.ThinkIntervalS = 0.5;
                res.OpsPerThink = 3000;
                res.ContactRows = 16;
                res.OddsRows = 4;
                res.ConditionSlots = 4;
                res.MemoryKeys = 64;
            }
            return res;
        }

        public static StudioPowerPlantAnalysis AnalyzePowerPlant(JsonNode def)
        {
            var res = new StudioPowerPlantAnalysis();
            if (def == null || !def.IsObject) return res;
            res.Label = def.Str("label", "Power Plant");
            res.MassKg = Math.Max(0.0, def.Double("mass_kg", 0.0));
            res.MassTons = Math.Round(res.MassKg / 1000.0, 2);
            ContentStudioCatalog.ReadStringList(def["states"], res.States);
            if (res.MassKg <= 0.0) res.Warnings.Add("Power plant mass_kg must be positive.");
            string[] req = { "off", "starting", "online" };
            for (int i = 0; i < req.Length; i++)
                if (!res.States.Contains(req[i])) res.Warnings.Add($"Missing lifecycle state \"{req[i]}\".");

            res.SizeTier = res.MassKg <= 500 ? "Light / Drone"
                : res.MassKg <= 2200 ? "Armored Vehicle"
                : res.MassKg <= 4000 ? "Biped / Walker"
                : res.MassKg <= 15000 ? "Station / Aux"
                : res.MassKg <= 40000 ? "Orbital Hauler"
                : "Capital Ship";
            return res;
        }
    }
}
