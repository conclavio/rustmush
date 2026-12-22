using System;
using System.Collections.Generic;
using System.Text;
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
        public int ErrorShooterSpeed = 1000;
        public int ErrorTargetLateralSpeed = 800;
        public int ErrorGunnery = 1000;
        public int ErrorSensorCondition = 500;
        public int ErrorBeamAttenuation = 1000;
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

    public sealed class StudioAmmoKillShotRow
    {
        public string TargetLabel = string.Empty;
        public int ArmorPoints;
        public int InternalsPoints;
        public int RoundsToBreach;
        public int RoundsToKill;
        public int KillLoadPct;
        public int KillsPerLoad;
        public bool CannotBreach;
    }

    public sealed class StudioAmmunitionAnalysis
    {
        public string Label = string.Empty;
        public int Damage;
        public string PenetrationClass = "he";
        public bool IsBeam;
        public int EffectiveArmorDamage;
        public int CountPerLoad;
        public int TotalLoadDamage;
        public readonly List<StudioArmorBreachBenchmark> Benchmarks = new List<StudioArmorBreachBenchmark>();
        public readonly List<StudioAmmoKillShotRow> KillMatrix = new List<StudioAmmoKillShotRow>();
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

    public sealed class StudioPowerPlantHullFitRow
    {
        public string HullLabel = string.Empty;
        public double HullMassKg;
        public double MassPct;
        public bool Fits;
    }

    public sealed class StudioPowerPlantAnalysis
    {
        public string Label = string.Empty;
        public double MassKg;
        public double MassTons;
        public string SizeTier = string.Empty;
        public int FittingHullCount;
        public readonly List<string> States = new List<string>();
        public readonly List<StudioPowerPlantHullFitRow> HullFits = new List<StudioPowerPlantHullFitRow>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioReferenceEngagementRow
    {
        public string Label = string.Empty;
        public double TargetWidthCm;
        public double RangeM;
        public double ErrorConeMrad;
        public double AngularSizeMrad;
        public int XRatio;
        public double HitChancePct;
    }

    /// <summary>
    /// Pure C# parity analyzer for Direct-Fire Resolution (`resolution.json`), Ammunition
    /// (`ammunition/*.json`), Compute Cores (`cores/cores.json`), and Power Plants
    /// (`plants/plants.json`) — mirrors `web/src/lib/content/ballistics-power-studio.ts`.
    /// </summary>
    public static class TacSimBallisticsPowerModel
    {
        public const int BeamArmorPermille = 200;

        /// <summary>The heaviest error weight the loader takes: MAX_ERROR_WEIGHT in
        /// crates/tacsim/src/definitions/resolution.rs.</summary>
        public const int MaxErrorWeight = 10000;

        /// <summary>error_terms keys with the figure each editor shows when a table does not name one.</summary>
        private static readonly (string key, long fallback)[] ErrorTermDefaults =
        {
            ("shooter_speed", 1000L),
            ("target_lateral_speed", 800L),
            ("gunnery", 1000L),
            ("sensor_condition", 500L),
        };

        private static readonly (string label, int armor)[] Benchmarks =
        {
            ("Light Plate", 100),
            ("Tank Rear", 150),
            ("Tank Side", 250),
            ("Tank Front", 400),
            ("Heavy Glacis", 600),
        };

        private static readonly (string label, int armor, int internals)[] KillShotBenchmarks =
        {
            ("Drone Front", 60, 60),
            ("Tank Rear", 150, 200),
            ("Tank Side", 250, 200),
            ("Tank Front", 400, 200),
            ("Heavy Front", 700, 320),
        };

        private static readonly (string label, double hullMassKg)[] HullMassBenchmarks =
        {
            ("Recon Drone", 1500.0),
            ("Scout Buggy", 6000.0),
            ("Biped Walker", 18000.0),
            ("Line Tank", 28000.0),
            ("Dray Hauler", 160000.0),
            ("Corvette Hull", 420000.0),
        };

        public static StudioResolutionAnalysis AnalyzeResolution(JsonNode def)
        {
            var res = new StudioResolutionAnalysis();
            if (def == null || !def.IsObject) return res;
            res.Label = def.Str("label", "Direct-fire resolution");
            int rawPMin = def.Int("p_min", 10);
            int rawPMax = def.Int("p_max", 950);
            res.PMin = Math.Max(0, Math.Min(1000, rawPMin));
            res.PMax = Math.Max(0, Math.Min(1000, rawPMax));

            var et = def["error_terms"];
            if (et.IsObject)
            {
                res.ErrorShooterSpeed = et.Int("shooter_speed", 1000);
                res.ErrorTargetLateralSpeed = et.Int("target_lateral_speed", 800);
                res.ErrorGunnery = et.Int("gunnery", 1000);
                res.ErrorSensorCondition = et.Int("sensor_condition", 500);
                res.ErrorBeamAttenuation = et.Int("beam_attenuation", 1000);
            }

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

            if (rawPMin < 0 || rawPMin > 1000) res.Warnings.Add($"p_min ({rawPMin}) must be within 0..1000.");
            if (rawPMax < 0 || rawPMax > 1000) res.Warnings.Add($"p_max ({rawPMax}) must be within 0..1000.");
            if (res.PMin > res.PMax) res.Warnings.Add($"p_min ({res.PMin}) must not be above p_max ({res.PMax}).");
            if (res.Knots.Count < 2) res.Warnings.Add("hit_curve requires at least two knots.");
            for (int i = 0; i < res.Knots.Count; i++)
            {
                if (res.Knots[i].X < 0 || res.Knots[i].PPermille < 0 || res.Knots[i].PPermille > 1000)
                {
                    res.Warnings.Add($"hit_curve knot #{i} ({res.Knots[i].X}, {res.Knots[i].PPermille}) is out of valid range.");
                    break;
                }
            }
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
            (string key, int value)[] weights =
            {
                ("shooter_speed", res.ErrorShooterSpeed),
                ("target_lateral_speed", res.ErrorTargetLateralSpeed),
                ("gunnery", res.ErrorGunnery),
                ("sensor_condition", res.ErrorSensorCondition),
                ("beam_attenuation", res.ErrorBeamAttenuation),
            };
            foreach (var (key, value) in weights)
                if (value < 0 || value > MaxErrorWeight)
                    res.Warnings.Add($"error_terms.{key} ({value}) must be within 0..{MaxErrorWeight}.");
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
            int clamped = (int)Math.Round(Math.Max(pMin, Math.Min(pMax, raw)), MidpointRounding.AwayFromZero);
            return new StudioShotProbeResult
            {
                AngularSizeMrad = Math.Round(ang, 2, MidpointRounding.AwayFromZero),
                XRatio = (int)Math.Round(x, MidpointRounding.AwayFromZero),
                RawPermille = (int)Math.Round(raw, MidpointRounding.AwayFromZero),
                ClampedPermille = clamped,
                HitChancePct = clamped / 10.0,
            };
        }

        public static List<StudioAmmoKillShotRow> EvaluateAmmoKillShotMatrix(
            int damage,
            string penetrationClass,
            int countPerLoad)
        {
            int safeDamage = Math.Max(0, damage);
            int safeLoad = Math.Max(0, countPerLoad);
            bool isBeam = string.Equals(penetrationClass, "beam", StringComparison.Ordinal);
            const int maxShots = 1000;
            var rows = new List<StudioAmmoKillShotRow>(KillShotBenchmarks.Length);

            for (int i = 0; i < KillShotBenchmarks.Length; i++)
            {
                var target = KillShotBenchmarks[i];
                int armor = target.armor;
                int internals = target.internals;
                int roundsToBreach = 0;
                int roundsToKill = 0;
                bool cannotBreach = safeDamage <= 0;

                if (!cannotBreach && isBeam)
                {
                    int against = (safeDamage * BeamArmorPermille) / 1000;
                    if (against <= 0 && armor > 0) cannotBreach = true;
                }

                if (!cannotBreach)
                {
                    for (int shot = 1; shot <= maxShots; shot++)
                    {
                        int spent;
                        int overflow;
                        if (isBeam)
                        {
                            int against = (safeDamage * BeamArmorPermille) / 1000;
                            if (against < armor)
                            {
                                spent = against;
                                overflow = 0;
                            }
                            else
                            {
                                int used = (armor * 1000 + BeamArmorPermille - 1) / BeamArmorPermille;
                                spent = armor;
                                overflow = Math.Max(0, safeDamage - used);
                            }
                        }
                        else
                        {
                            spent = Math.Min(safeDamage, armor);
                            overflow = Math.Max(0, safeDamage - spent);
                        }

                        armor = Math.Max(0, armor - spent);
                        internals = Math.Max(0, internals - Math.Min(overflow, internals));

                        if (armor <= 0 && roundsToBreach == 0) roundsToBreach = shot;
                        if (internals <= 0)
                        {
                            roundsToKill = shot;
                            break;
                        }
                    }
                    if (roundsToKill == 0) cannotBreach = true;
                }

                int killLoadPct = !cannotBreach && safeLoad > 0 && roundsToKill > 0
                    ? Math.Min(999, (int)Math.Round((double)roundsToKill / safeLoad * 100.0, MidpointRounding.AwayFromZero))
                    : 0;
                int killsPerLoad = !cannotBreach && safeLoad > 0 && roundsToKill > 0
                    ? safeLoad / roundsToKill
                    : 0;

                rows.Add(new StudioAmmoKillShotRow
                {
                    TargetLabel = target.label,
                    ArmorPoints = target.armor,
                    InternalsPoints = target.internals,
                    RoundsToBreach = cannotBreach ? 0 : roundsToBreach,
                    RoundsToKill = cannotBreach ? 0 : roundsToKill,
                    KillLoadPct = killLoadPct,
                    KillsPerLoad = killsPerLoad,
                    CannotBreach = cannotBreach,
                });
            }
            return rows;
        }

        public static StudioAmmunitionAnalysis AnalyzeAmmunition(JsonNode def)
        {
            var res = new StudioAmmunitionAnalysis();
            if (def == null || !def.IsObject) return res;
            res.Label = def.Str("label", "Ammunition");
            res.Damage = Math.Max(0, def.Int("damage", 0));
            res.PenetrationClass = def.Str("penetration_class", "he");
            res.IsBeam = string.Equals(res.PenetrationClass, "beam", StringComparison.Ordinal);
            res.EffectiveArmorDamage = res.IsBeam ? (res.Damage * BeamArmorPermille) / 1000 : res.Damage;
            res.CountPerLoad = Math.Max(0, def.Int("count_per_load", 0));
            res.TotalLoadDamage = res.Damage * res.CountPerLoad;
            if (res.Damage <= 0) res.Warnings.Add("Ammunition damage is zero.");
            if (res.CountPerLoad <= 0) res.Warnings.Add("count_per_load is zero.");
            if (res.IsBeam && res.Damage > 0 && res.EffectiveArmorDamage <= 0)
                res.Warnings.Add("Beam damage under 5 deals 0 armor damage under the 1/5th beam armor rule.");

            for (int i = 0; i < Benchmarks.Length; i++)
            {
                int rounds = res.EffectiveArmorDamage > 0
                    ? (int)Math.Ceiling((double)Benchmarks[i].armor / res.EffectiveArmorDamage)
                    : 0;
                int pct = res.CountPerLoad > 0 && rounds > 0
                    ? Math.Min(100, (int)Math.Round((double)rounds / res.CountPerLoad * 100.0, MidpointRounding.AwayFromZero))
                    : 0;
                res.Benchmarks.Add(new StudioArmorBreachBenchmark
                {
                    PlateLabel = Benchmarks[i].label,
                    ArmorPoints = Benchmarks[i].armor,
                    RoundsToBreach = rounds,
                    LoadPctUsed = pct,
                });
            }
            res.KillMatrix.AddRange(EvaluateAmmoKillShotMatrix(res.Damage, res.PenetrationClass, res.CountPerLoad));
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

        public static List<StudioPowerPlantHullFitRow> EvaluatePowerPlantHullFit(double massKg)
        {
            double safeMass = !double.IsNaN(massKg) && !double.IsInfinity(massKg) && massKg > 0.0 ? massKg : 0.0;
            var rows = new List<StudioPowerPlantHullFitRow>(HullMassBenchmarks.Length);
            for (int i = 0; i < HullMassBenchmarks.Length; i++)
            {
                var h = HullMassBenchmarks[i];
                double pct = Math.Round((safeMass / h.hullMassKg) * 100.0, 1, MidpointRounding.AwayFromZero);
                rows.Add(new StudioPowerPlantHullFitRow
                {
                    HullLabel = h.label,
                    HullMassKg = h.hullMassKg,
                    MassPct = pct,
                    Fits = safeMass > 0.0 && pct <= 25.0,
                });
            }
            return rows;
        }

        public static StudioPowerPlantAnalysis AnalyzePowerPlant(JsonNode def)
        {
            var res = new StudioPowerPlantAnalysis();
            if (def == null || !def.IsObject) return res;
            res.Label = def.Str("label", "Power Plant");
            res.MassKg = Math.Max(0.0, def.Double("mass_kg", 0.0));
            res.MassTons = Math.Round(res.MassKg / 1000.0, 2, MidpointRounding.AwayFromZero);
            ContentStudioCatalog.ReadStringList(def["states"], res.States);
            if (res.MassKg <= 0.0) res.Warnings.Add("Power plant mass_kg must be positive.");
            var seenStates = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < res.States.Count; i++)
            {
                if (!seenStates.Add(res.States[i]))
                {
                    res.Warnings.Add("Power plant states list contains duplicate entries.");
                    break;
                }
            }
            string[] req = { "off", "starting", "online" };
            for (int i = 0; i < req.Length; i++)
                if (!res.States.Contains(req[i])) res.Warnings.Add($"Missing lifecycle state \"{req[i]}\".");

            res.SizeTier = res.MassKg <= 500 ? "Light / Drone"
                : res.MassKg <= 2200 ? "Armored Vehicle"
                : res.MassKg <= 4000 ? "Biped / Walker"
                : res.MassKg <= 15000 ? "Station / Aux"
                : res.MassKg <= 40000 ? "Orbital Hauler"
                : "Capital Ship";
            res.HullFits.AddRange(EvaluatePowerPlantHullFit(res.MassKg));
            for (int i = 0; i < res.HullFits.Count; i++)
                if (res.HullFits[i].Fits) res.FittingHullCount++;
            return res;
        }

        private static readonly (string label, double widthCm, double rangeM, double errMrad)[] ReferenceEngagements =
        {
            ("Line Tank Front @ 500m", 350.0, 500.0, 3.0),
            ("Line Tank Front @ 1.0km", 350.0, 1000.0, 3.0),
            ("Line Tank Front @ 2.0km", 350.0, 2000.0, 6.0),
            ("Scout Buggy @ 1.0km", 220.0, 1000.0, 3.0),
            ("Heavy Walker @ 1.5km", 420.0, 1500.0, 4.0),
            ("Recon Drone @ 500m", 100.0, 500.0, 3.0),
        };

        public static List<StudioReferenceEngagementRow> EvaluateReferenceEngagements(StudioResolutionAnalysis analysis)
        {
            var rows = new List<StudioReferenceEngagementRow>(ReferenceEngagements.Length);
            for (int i = 0; i < ReferenceEngagements.Length; i++)
            {
                var r = ReferenceEngagements[i];
                var shot = EvaluateShot(analysis, r.widthCm, r.rangeM, r.errMrad);
                rows.Add(new StudioReferenceEngagementRow
                {
                    Label = r.label,
                    TargetWidthCm = r.widthCm,
                    RangeM = r.rangeM,
                    ErrorConeMrad = r.errMrad,
                    AngularSizeMrad = shot.AngularSizeMrad,
                    XRatio = shot.XRatio,
                    HitChancePct = shot.HitChancePct,
                });
            }
            return rows;
        }

        /// <summary>Bring a resolution table within ResolutionDef::check: p_min/p_max, hit_curve knots and
        /// error_terms.</summary>
        public static JsonNode NormalizeResolutionCurve(JsonNode doc, string entryId, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var next = doc.Clone();
            var entry = next["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;
            var def = entry["def"];
            int fixes = 0;

            int origMin = def.Int("p_min", 10);
            int origMax = def.Int("p_max", 950);
            int pMin = origMin >= 0 && origMin <= 1000 ? origMin : Math.Max(0, Math.Min(990, origMin));
            int pMax = origMax;
            if (pMax < pMin || pMax > 1000)
            {
                pMax = Math.Min(1000, Math.Max(pMin + 10, pMax != 0 ? pMax : 950));
                if (pMax <= pMin) pMin = Math.Max(0, pMax - 10);
            }
            if (pMin != origMin) { def["p_min"] = JsonNode.FromLong(pMin); fixes++; }
            if (pMax != origMax) { def["p_max"] = JsonNode.FromLong(pMax); fixes++; }

            var rawCurve = def["hit_curve"].AsArray();
            var parsed = new List<(long x, long p)>();
            if (rawCurve != null)
            {
                for (int i = 0; i < rawCurve.Count; i++)
                {
                    var pt = rawCurve[i].AsArray();
                    if (pt != null && pt.Count >= 2)
                    {
                        long x = Math.Max(0L, pt[0].AsLong(0L));
                        long p = Math.Max(0L, Math.Min(1000L, pt[1].AsLong(0L)));
                        parsed.Add((x, p));
                    }
                }
            }

            var normalized = new List<(long x, long p)>();
            if (parsed.Count < 2)
            {
                normalized.Add((0L, 0L));
                normalized.Add((1000L, 350L));
                normalized.Add((16000L, 980L));
                fixes++;
            }
            else
            {
                parsed.Sort((a, b) => a.x.CompareTo(b.x));
                for (int i = 0; i < parsed.Count; i++)
                {
                    long x = parsed[i].x;
                    long p = parsed[i].p;
                    if (i > 0)
                    {
                        var prev = normalized[i - 1];
                        if (x <= prev.x) x = prev.x + 1;
                        if (p < prev.p) p = prev.p;
                    }
                    normalized.Add((x, p));
                }
                bool changed = rawCurve == null || normalized.Count != rawCurve.Count;
                if (!changed)
                {
                    for (int i = 0; i < normalized.Count; i++)
                    {
                        var origPt = rawCurve[i].AsArray();
                        if (origPt == null || origPt.Count < 2 || origPt[0].AsLong(-1) != normalized[i].x || origPt[1].AsLong(-1) != normalized[i].p)
                        {
                            changed = true;
                            break;
                        }
                    }
                }
                if (changed) fixes++;
            }

            var curveNode = JsonNode.NewArray();
            for (int i = 0; i < normalized.Count; i++)
            {
                var ptNode = JsonNode.NewArray();
                ptNode.Add(JsonNode.FromLong(normalized[i].x));
                ptNode.Add(JsonNode.FromLong(normalized[i].p));
                curveNode.Add(ptNode);
            }
            def["hit_curve"] = curveNode;

            if (!def["error_terms"].IsObject) def["error_terms"] = JsonNode.NewObject();
            var et = def["error_terms"];
            foreach (var (key, fallback) in ErrorTermDefaults) MendWeight(key, fallback);
            if (et.ContainsKey("beam_attenuation")) MendWeight("beam_attenuation", 1000L);

            void MendWeight(string key, long fallback)
            {
                long raw = et.Long(key, fallback);
                long clamped = Math.Max(0L, Math.Min(MaxErrorWeight, raw));
                if (et.ContainsKey(key) && et[key].IsNumber && raw == clamped) return;
                et[key] = JsonNode.FromLong(clamped);
                fixes++;
            }

            fixedCount = fixes;
            return next;
        }

        /// <summary>Bring a power plant within PlantDef::check in crates/tacsim/src/definitions/plant.rs: a mass
        /// of 1 to 1,000,000 kg, and at least one state, none named twice.</summary>
        public static JsonNode NormalizePowerPlant(JsonNode doc, string entryId, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var next = doc.Clone();
            var entry = next["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;
            var def = entry["def"];
            int fixes = 0;

            double origMass = def.Double("mass_kg", 0.0);
            long massKg = !double.IsNaN(origMass) && !double.IsInfinity(origMass) && origMass >= 1.0
                ? (long)Math.Min(1_000_000.0, Math.Round(origMass, MidpointRounding.AwayFromZero))
                : 300L;
            if (Math.Abs(massKg - origMass) > 1e-9 || !def.ContainsKey("mass_kg"))
            {
                def["mass_kg"] = JsonNode.FromLong(massKg);
                fixes++;
            }

            var rawStates = new List<string>();
            ContentStudioCatalog.ReadStringList(def["states"], rawStates);
            var uniqueStates = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawStates.Count; i++)
            {
                string s = rawStates[i].Trim();
                if (!string.IsNullOrEmpty(s) && seen.Add(s)) uniqueStates.Add(s);
            }
            if (uniqueStates.Count != rawStates.Count) fixes++;
            if (uniqueStates.Count == 0)
            {
                uniqueStates.AddRange(new[] { "off", "starting", "online" });
                fixes++;
            }
            var statesNode = JsonNode.NewArray();
            for (int i = 0; i < uniqueStates.Count; i++) statesNode.Add(JsonNode.FromString(uniqueStates[i]));
            def["states"] = statesNode;

            fixedCount = fixes;
            return next;
        }

        // =========================================================================
        // Ammunition, Compute Core, & Power Plant Archetype Presets (PR 150)
        // =========================================================================

        public static JsonNode ApplyAmmunitionPreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entry = doc["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;
            var next = doc.Clone();
            var def = next["entries"][entryId]["def"];
            switch (presetId)
            {
                case "ap_30":
                    def["label"] = JsonNode.FromString("30 mm AP");
                    def["damage"] = JsonNode.FromLong(20L);
                    def["penetration_class"] = JsonNode.FromString("ap");
                    def["count_per_load"] = JsonNode.FromLong(120L);
                    break;
                case "he_105":
                    def["label"] = JsonNode.FromString("105 mm HE");
                    def["damage"] = JsonNode.FromLong(120L);
                    def["penetration_class"] = JsonNode.FromString("he");
                    def["count_per_load"] = JsonNode.FromLong(24L);
                    break;
                case "laser_charge":
                    def["label"] = JsonNode.FromString("laser charge");
                    def["damage"] = JsonNode.FromLong(120L);
                    def["penetration_class"] = JsonNode.FromString("beam");
                    def["count_per_load"] = JsonNode.FromLong(500L);
                    break;
                case "missile_round":
                    def["label"] = JsonNode.FromString("anti-armor missile");
                    def["damage"] = JsonNode.FromLong(350L);
                    def["penetration_class"] = JsonNode.FromString("shaped");
                    def["count_per_load"] = JsonNode.FromLong(4L);
                    break;
                default:
                    def["label"] = JsonNode.FromString("7.62 mm ball");
                    def["damage"] = JsonNode.FromLong(3L);
                    def["penetration_class"] = JsonNode.FromString("ball");
                    def["count_per_load"] = JsonNode.FromLong(600L);
                    break;
            }
            return next;
        }

        public static JsonNode ApplyComputeCorePreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entry = doc["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;
            var next = doc.Clone();
            var def = next["entries"][entryId]["def"];
            switch (presetId)
            {
                case "line":
                    def["label"] = JsonNode.FromString("line core");
                    def["class"] = JsonNode.FromString("II");
                    def["governed"] = JsonNode.FromBool(true);
                    break;
                case "command":
                    def["label"] = JsonNode.FromString("command core");
                    def["class"] = JsonNode.FromString("III");
                    def["governed"] = JsonNode.FromBool(true);
                    break;
                case "command_ungoverned":
                    def["label"] = JsonNode.FromString("command core");
                    def["class"] = JsonNode.FromString("III");
                    def["governed"] = JsonNode.FromBool(false);
                    break;
                default:
                    def["label"] = JsonNode.FromString("doctrine core");
                    def["class"] = JsonNode.FromString("I");
                    def["governed"] = JsonNode.FromBool(true);
                    break;
            }
            return next;
        }

        public static JsonNode ApplyPowerPlantPreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entry = doc["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;
            var next = doc.Clone();
            var def = next["entries"][entryId]["def"];
            string label = "light power plant";
            long massKg = 300L;
            switch (presetId)
            {
                case "vehicle_mk1":
                    label = "vehicle power plant";
                    massKg = 1800L;
                    break;
                case "walker_mk1":
                    label = "walker power plant";
                    massKg = 2500L;
                    break;
                case "station_mk1":
                    label = "station power plant";
                    massKg = 8000L;
                    break;
                case "hauler_mk1":
                    label = "hauler power plant";
                    massKg = 30000L;
                    break;
                case "capital_mk1":
                    label = "capital power plant";
                    massKg = 60000L;
                    break;
            }
            def["label"] = JsonNode.FromString(label);
            def["mass_kg"] = JsonNode.FromLong(massKg);
            var states = JsonNode.NewArray();
            states.Add(JsonNode.FromString("off"));
            states.Add(JsonNode.FromString("starting"));
            states.Add(JsonNode.FromString("online"));
            def["states"] = states;
            return next;
        }

        public static JsonNode ApplyResolutionCurvePreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entry = doc["entries"][entryId];
            if (!entry.IsObject || !entry["def"].IsObject) return doc;

            string label;
            long pMin, pMax, eShoot, eLat, eGun, eSens;
            long[,] knots;
            switch (presetId)
            {
                case "precision_optics":
                    label = "Stabilized precision optics resolution";
                    pMin = 15; pMax = 970; eShoot = 600; eLat = 650; eGun = 1200; eSens = 750;
                    knots = new long[,] { { 0, 0 }, { 250, 80 }, { 500, 220 }, { 1000, 480 }, { 2000, 740 }, { 4000, 900 }, { 8000, 960 }, { 16000, 985 } };
                    break;
                case "suppression_heavy":
                    label = "Unstabilized suppression-cone resolution";
                    pMin = 5; pMax = 900; eShoot = 1400; eLat = 1100; eGun = 850; eSens = 400;
                    knots = new long[,] { { 0, 0 }, { 250, 30 }, { 500, 90 }, { 1000, 240 }, { 2000, 480 }, { 4000, 720 }, { 8000, 860 }, { 16000, 920 } };
                    break;
                default:
                    label = "Stock direct-fire resolution";
                    pMin = 10; pMax = 950; eShoot = 1000; eLat = 800; eGun = 1000; eSens = 500;
                    knots = new long[,] { { 0, 0 }, { 250, 50 }, { 500, 150 }, { 1000, 350 }, { 2000, 600 }, { 4000, 820 }, { 8000, 940 }, { 16000, 980 } };
                    break;
            }

            var next = doc.Clone();
            var def = next["entries"][entryId]["def"];
            def["label"] = JsonNode.FromString(label);
            def["p_min"] = JsonNode.FromLong(pMin);
            def["p_max"] = JsonNode.FromLong(pMax);

            var curve = JsonNode.NewArray();
            for (int i = 0; i < knots.GetLength(0); i++)
            {
                var pt = JsonNode.NewArray();
                pt.Add(JsonNode.FromLong(knots[i, 0]));
                pt.Add(JsonNode.FromLong(knots[i, 1]));
                curve.Add(pt);
            }
            def["hit_curve"] = curve;

            // Laid over the table's own terms, so a weight the preset does not name (beam_attenuation) stays.
            if (!def["error_terms"].IsObject) def["error_terms"] = JsonNode.NewObject();
            var et = def["error_terms"];
            et["shooter_speed"] = JsonNode.FromLong(eShoot);
            et["target_lateral_speed"] = JsonNode.FromLong(eLat);
            et["gunnery"] = JsonNode.FromLong(eGun);
            et["sensor_condition"] = JsonNode.FromLong(eSens);
            return next;
        }

        // =========================================================================
        // Unified Ballistics, Ammunition, Compute Core & Power Plant Pack Readiness
        // Scorecard & Pack Healer (PR 208 / Engine #90)
        // =========================================================================

        private static readonly HashSet<string> KnownPenetrationClasses = new HashSet<string>(StringComparer.Ordinal)
        {
            "ball", "ap", "he", "shaped", "beam", "ke", "missile"
        };

        private static readonly string[] CanonicalCoreClasses = { "I", "II", "III" };

        private static readonly string[] CanonicalPlantTiers =
        {
            "Light / Drone",
            "Armored Vehicle",
            "Biped / Walker",
            "Station / Aux",
            "Orbital Hauler",
            "Capital Ship",
        };

        private static string ComputeBpReadinessGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static bool ResolutionHasErrorTermIssue(JsonNode def)
        {
            var et = def["error_terms"];
            if (!et.IsObject) return true;
            foreach (var (key, _) in ErrorTermDefaults)
                if (Refused(et[key])) return true;
            return et.ContainsKey("beam_attenuation") && Refused(et["beam_attenuation"]);

            static bool Refused(JsonNode node)
            {
                double v = node.AsDouble(-1.0);
                return !node.IsNumber || !(v >= 0.0 && v <= MaxErrorWeight);
            }
        }

        private static bool ResolutionHasCurveIssue(StudioResolutionAnalysis analysis)
        {
            if (analysis.Knots.Count < 2) return true;
            for (int i = 0; i < analysis.Knots.Count; i++)
            {
                var k = analysis.Knots[i];
                if (k.X < 0.0 || k.PPermille < 0.0 || k.PPermille > 1000.0) return true;
                if (i > 0)
                {
                    var prev = analysis.Knots[i - 1];
                    if (k.X <= prev.X || k.PPermille < prev.PPermille) return true;
                }
            }
            return false;
        }

        /// <summary>Findings on what the loader refuses, which are the only ones a healer may mend (Q-53-21).</summary>
        private static readonly HashSet<string> HealableFindings = new HashSet<string>(StringComparer.Ordinal)
        {
            "RESOLUTION_MISSING_LABEL",
            "RESOLUTION_BOUNDS_INVALID",
            "RESOLUTION_CURVE_INVALID",
            "RESOLUTION_ERROR_TERM_INVALID",
            "AMMO_MISSING_LABEL",
            "AMMO_MISSING_PENETRATION_CLASS",
            "AMMO_NON_POSITIVE_DAMAGE",
            "AMMO_NON_POSITIVE_LOAD",
            "CORE_MISSING_LABEL",
            "CORE_INVALID_CLASS",
            "CORE_INVALID_GOVERNED_FLAG",
            "PLANT_MISSING_LABEL",
            "PLANT_NON_POSITIVE_MASS",
            "PLANT_NO_STATES",
            "PLANT_DUPLICATE_STATES",
        };

        public sealed class StudioBallisticsPowerReadinessFinding
        {
            public string Code = string.Empty;
            public string Severity = "warning";
            public string Kind = string.Empty;
            public string EntryId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioBallisticsPowerPackReadinessReport
        {
            public bool IsBallisticsPowerPack;
            public int ResolutionCount;
            public int AmmunitionCount;
            public int CoreCount;
            public int PlantCount;
            public int TotalEntries;
            public readonly List<string> CoveredCoreClasses = new List<string>();
            public readonly List<string> MissingCoreClasses = new List<string>();
            public bool HasGovernedCore;
            public bool HasUngovernedCore;
            public readonly List<string> CoveredPlantTiers = new List<string>();
            public readonly List<string> MissingPlantTiers = new List<string>();
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioBallisticsPowerReadinessFinding> Findings = new List<StudioBallisticsPowerReadinessFinding>();
        }

        public sealed class StudioBallisticsPowerPackHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int RepairedResolutions;
            public int RepairedAmmunition;
            public int RepairedCores;
            public int RepairedPlants;
            public int TotalActions;
            public StudioBallisticsPowerPackReadinessReport BeforeReadiness;
            public StudioBallisticsPowerPackReadinessReport AfterReadiness;
        }

        /// <summary>
        /// Audit the resolution, ammunition, core and plant entries of one pack. The core classes and plant tiers
        /// it holds are shown and not scored, because one pack cannot see what other packs hold:
        /// <see cref="AuditCatalogBallisticsPowerSuite"/> judges coverage.
        /// </summary>
        public static StudioBallisticsPowerPackReadinessReport AnalyzePackReadiness(JsonNode doc)
        {
            var res = new StudioBallisticsPowerPackReadinessReport();
            var entriesObj = doc != null && doc.IsObject ? doc["entries"].AsObject() : null;
            var entryIds = new List<string>();
            if (entriesObj != null)
            {
                foreach (var kv in entriesObj) entryIds.Add(kv.Key);
                entryIds.Sort(StringComparer.Ordinal);
            }

            var coreClassSeen = new HashSet<string>(StringComparer.Ordinal);
            var plantTierSeen = new HashSet<string>(StringComparer.Ordinal);
            int penalty = 0;

            for (int i = 0; i < entryIds.Count; i++)
            {
                string id = entryIds[i];
                var raw = entriesObj[id];
                if (!raw.IsObject || !raw["def"].IsObject) continue;
                string kind = raw.Str("kind", string.Empty);
                var def = raw["def"];

                if (kind == "resolution")
                {
                    res.ResolutionCount++;
                    if (string.IsNullOrWhiteSpace(def.Str("label", string.Empty)))
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "RESOLUTION_MISSING_LABEL",
                            Severity = "warning",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Resolution \"{id}\" has no display label.",
                        });
                        penalty += 5;
                    }
                    var analysis = AnalyzeResolution(def);
                    int rawPMin = def.Int("p_min", 10);
                    int rawPMax = def.Int("p_max", 950);
                    if (rawPMin < 0 || rawPMin > 1000 || rawPMax < 0 || rawPMax > 1000 || analysis.PMin > analysis.PMax)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "RESOLUTION_BOUNDS_INVALID",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Resolution \"{id}\" p_min/p_max bounds are invalid or inverted.",
                        });
                        penalty += 15;
                    }
                    if (ResolutionHasCurveIssue(analysis))
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "RESOLUTION_CURVE_INVALID",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Resolution \"{id}\" hit_curve must have >= 2 strictly increasing monotonic knots.",
                        });
                        penalty += 16;
                    }
                    if (ResolutionHasErrorTermIssue(def))
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "RESOLUTION_ERROR_TERM_INVALID",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Resolution \"{id}\" error_terms must define its weights in 0..{MaxErrorWeight}.",
                        });
                        penalty += 12;
                    }
                }
                else if (kind == "ammunition")
                {
                    res.AmmunitionCount++;
                    if (string.IsNullOrWhiteSpace(def.Str("label", string.Empty)))
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "AMMO_MISSING_LABEL",
                            Severity = "warning",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Ammunition \"{id}\" has no display label.",
                        });
                        penalty += 5;
                    }
                    string pen = def.Str("penetration_class", string.Empty).Trim();
                    if (pen.Length == 0)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "AMMO_MISSING_PENETRATION_CLASS",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Ammunition \"{id}\" has no penetration_class.",
                        });
                        penalty += 14;
                    }
                    else if (!KnownPenetrationClasses.Contains(pen))
                    {
                        // The loader carries any class: AmmunitionDef in definitions/ammunition.rs.
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "AMMO_UNKNOWN_PENETRATION_CLASS",
                            Severity = "warning",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Ammunition \"{id}\" uses a penetration_class no shipped round has: \"{pen}\".",
                        });
                        penalty += 5;
                    }
                    int rawDmg = def.Int("damage", 0);
                    if (rawDmg <= 0)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "AMMO_NON_POSITIVE_DAMAGE",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Ammunition \"{id}\" damage must be positive.",
                        });
                        penalty += 16;
                    }
                    else if (string.Equals(pen, "beam", StringComparison.Ordinal) && ((rawDmg * BeamArmorPermille) / 1000) <= 0)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "AMMO_BEAM_ZERO_ARMOR_DAMAGE",
                            Severity = "warning",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Beam ammunition \"{id}\" damage ({rawDmg}) deals 0 armor damage under the 1/5th rule (needs >= 5).",
                        });
                        penalty += 14;
                    }
                    int rawLoad = def.Int("count_per_load", 0);
                    if (rawLoad <= 0)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "AMMO_NON_POSITIVE_LOAD",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Ammunition \"{id}\" count_per_load must be positive.",
                        });
                        penalty += 14;
                    }
                }
                else if (kind == "core")
                {
                    res.CoreCount++;
                    if (string.IsNullOrWhiteSpace(def.Str("label", string.Empty)))
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "CORE_MISSING_LABEL",
                            Severity = "warning",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Compute core \"{id}\" has no display label.",
                        });
                        penalty += 5;
                    }
                    string rawCls = def.Str("class", string.Empty).Trim();
                    if (rawCls != "I" && rawCls != "II" && rawCls != "III")
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "CORE_INVALID_CLASS",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Compute core \"{id}\" has invalid class \"{(string.IsNullOrEmpty(rawCls) ? "(missing)" : rawCls)}\" (expected I, II, or III).",
                        });
                        penalty += 14;
                    }
                    else
                    {
                        coreClassSeen.Add(rawCls);
                    }
                    var govNode = def["governed"];
                    if (def.ContainsKey("governed") && govNode.Kind != JsonKind.Bool)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "CORE_INVALID_GOVERNED_FLAG",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Compute core \"{id}\" governed flag must be true or false.",
                        });
                        penalty += 14;
                    }
                    else if (govNode.AsBool(true)) // An absent flag means governed: CoreDef in definitions/core.rs.
                    {
                        res.HasGovernedCore = true;
                    }
                    else
                    {
                        res.HasUngovernedCore = true;
                    }
                }
                else if (kind == "plant")
                {
                    res.PlantCount++;
                    if (string.IsNullOrWhiteSpace(def.Str("label", string.Empty)))
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "PLANT_MISSING_LABEL",
                            Severity = "warning",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Power plant \"{id}\" has no display label.",
                        });
                        penalty += 5;
                    }
                    var pl = AnalyzePowerPlant(def);
                    if (pl.MassKg <= 0.0)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "PLANT_NON_POSITIVE_MASS",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Power plant \"{id}\" mass_kg must be positive.",
                        });
                        penalty += 15;
                    }
                    else
                    {
                        plantTierSeen.Add(pl.SizeTier);
                    }
                    var uniqueStates = new HashSet<string>(pl.States, StringComparer.Ordinal);
                    if (uniqueStates.Count != pl.States.Count)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "PLANT_DUPLICATE_STATES",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Power plant \"{id}\" states list contains duplicate entries.",
                        });
                        penalty += 6;
                    }
                    if (pl.States.Count == 0)
                    {
                        res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                        {
                            Code = "PLANT_NO_STATES",
                            Severity = "error",
                            Kind = kind,
                            EntryId = id,
                            Message = $"Power plant \"{id}\" names no states.",
                        });
                        penalty += 12;
                        continue;
                    }
                    string[] reqStates = { "off", "starting", "online" };
                    for (int si = 0; si < reqStates.Length; si++)
                    {
                        if (!uniqueStates.Contains(reqStates[si]))
                        {
                            res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                            {
                                Code = "PLANT_MISSING_LIFECYCLE_STATE",
                                Severity = "warning",
                                Kind = kind,
                                EntryId = id,
                                Message = $"Power plant \"{id}\" is missing lifecycle state \"{reqStates[si]}\".",
                            });
                            penalty += 5;
                        }
                    }
                }
            }

            res.TotalEntries = res.ResolutionCount + res.AmmunitionCount + res.CoreCount + res.PlantCount;
            res.IsBallisticsPowerPack = res.TotalEntries > 0;

            for (int i = 0; i < CanonicalCoreClasses.Length; i++)
            {
                string c = CanonicalCoreClasses[i];
                if (coreClassSeen.Contains(c)) res.CoveredCoreClasses.Add(c);
                else if (res.CoreCount > 0) res.MissingCoreClasses.Add(c);
            }
            for (int i = 0; i < CanonicalPlantTiers.Length; i++)
            {
                string t = CanonicalPlantTiers[i];
                if (plantTierSeen.Contains(t)) res.CoveredPlantTiers.Add(t);
                else if (res.PlantCount > 0) res.MissingPlantTiers.Add(t);
            }

            if (res.TotalEntries == 0)
            {
                res.Findings.Add(new StudioBallisticsPowerReadinessFinding
                {
                    Code = "EMPTY_BALLISTICS_POWER_PACK",
                    Severity = "error",
                    Kind = "pack",
                    EntryId = "(pack)",
                    Message = "Pack has no resolution, ammunition, compute core, or power plant entries.",
                });
                penalty += 50;
            }

            int errs = 0;
            int warns = 0;
            for (int i = 0; i < res.Findings.Count; i++)
            {
                if (string.Equals(res.Findings[i].Severity, "error", StringComparison.Ordinal)) errs++;
                else warns++;
            }

            res.TotalErrors = errs;
            res.TotalWarnings = warns;
            res.AutoFixableCount = res.Findings.FindAll(f => HealableFindings.Contains(f.Code)).Count;
            res.ReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            res.Grade = ComputeBpReadinessGrade(res.ReadinessScore);
            res.ReadyForRelease = errs == 0 && res.ReadinessScore >= 85;
            return res;
        }

        /// <summary>
        /// Mend what the loader refuses in a pack of resolution, ammunition, core and plant entries, and nothing
        /// else (Q-53-21). It adds no entry: a stock id belongs to the shipped pack that declares it, and the
        /// server refuses one id in two packs.
        /// </summary>
        public static StudioBallisticsPowerPackHealResult HealPack(JsonNode doc)
        {
            var before = AnalyzePackReadiness(doc);
            if (before.AutoFixableCount == 0)
            {
                return new StudioBallisticsPowerPackHealResult
                {
                    Doc = doc != null ? doc.Clone() : JsonNode.NewObject(),
                    Changed = false,
                    BeforeReadiness = before,
                    AfterReadiness = before,
                };
            }

            var workingDoc = doc.Clone();
            int repairedResolutions = 0;
            int repairedAmmunition = 0;
            int repairedCores = 0;
            int repairedPlants = 0;

            var entryIds = new List<string>(workingDoc["entries"].AsObject().Keys);
            entryIds.Sort(StringComparer.Ordinal);

            for (int i = 0; i < entryIds.Count; i++)
            {
                string id = entryIds[i];
                var raw = workingDoc["entries"][id];
                if (!raw.IsObject || !raw["def"].IsObject) continue;
                string kind = raw.Str("kind", string.Empty);
                var def = raw["def"];

                if (kind == "resolution")
                {
                    if (string.IsNullOrWhiteSpace(def.Str("label", string.Empty)))
                    {
                        def["label"] = JsonNode.FromString("Direct-fire resolution");
                        repairedResolutions++;
                    }
                    var analysis = AnalyzeResolution(def);
                    bool needsNorm = analysis.Warnings.Count > 0 || ResolutionHasErrorTermIssue(def) || ResolutionHasCurveIssue(analysis);
                    if (needsNorm)
                    {
                        workingDoc = NormalizeResolutionCurve(workingDoc, id, out int fixes);
                        if (fixes > 0) repairedResolutions += fixes;
                    }
                }
                else if (kind == "ammunition")
                {
                    if (string.IsNullOrWhiteSpace(def.Str("label", string.Empty)))
                    {
                        def["label"] = JsonNode.FromString("Standard ordnance");
                        repairedAmmunition++;
                    }
                    string pen = def.Str("penetration_class", string.Empty).Trim();
                    if (pen.Length == 0)
                    {
                        def["penetration_class"] = JsonNode.FromString("he");
                        pen = "he";
                        repairedAmmunition++;
                    }
                    int rawDmg = def.Int("damage", 0);
                    if (rawDmg <= 0)
                    {
                        def["damage"] = JsonNode.FromLong(pen == "beam" ? 25L : 20L);
                        repairedAmmunition++;
                    }
                    int rawLoad = def.Int("count_per_load", 0);
                    if (rawLoad <= 0)
                    {
                        def["count_per_load"] = JsonNode.FromLong(pen == "beam" ? 100L : 24L);
                        repairedAmmunition++;
                    }
                }
                else if (kind == "core")
                {
                    string cls = def.Str("class", string.Empty).Trim();
                    if (cls != "I" && cls != "II" && cls != "III")
                    {
                        def["class"] = JsonNode.FromString("I");
                        cls = "I";
                        repairedCores++;
                    }
                    if (def.ContainsKey("governed") && def["governed"].Kind != JsonKind.Bool)
                    {
                        def["governed"] = JsonNode.FromBool(true);
                        repairedCores++;
                    }
                    if (string.IsNullOrWhiteSpace(def.Str("label", string.Empty)))
                    {
                        string lbl = cls == "III" ? "command core" : (cls == "II" ? "line core" : "doctrine core");
                        def["label"] = JsonNode.FromString(lbl);
                        repairedCores++;
                    }
                }
                else if (kind == "plant")
                {
                    if (string.IsNullOrWhiteSpace(def.Str("label", string.Empty)))
                    {
                        def["label"] = JsonNode.FromString("power plant");
                        repairedPlants++;
                    }
                    var pl = AnalyzePowerPlant(def);
                    if (pl.Warnings.Count > 0)
                    {
                        workingDoc = NormalizePowerPlant(workingDoc, id, out int fixes);
                        if (fixes > 0) repairedPlants += fixes;
                    }
                }
            }

            var after = AnalyzePackReadiness(workingDoc);
            int totalActions = repairedResolutions + repairedAmmunition + repairedCores + repairedPlants;
            return new StudioBallisticsPowerPackHealResult
            {
                Doc = workingDoc,
                Changed = totalActions > 0,
                RepairedResolutions = repairedResolutions,
                RepairedAmmunition = repairedAmmunition,
                RepairedCores = repairedCores,
                RepairedPlants = repairedPlants,
                TotalActions = totalActions,
                BeforeReadiness = before,
                AfterReadiness = after,
            };
        }

        // =========================================================================
        // Multi-Pack Ground Ballistics, Ammunition, Compute Core & Power Plant
        // Support Suite Matrix (PR 274 / Engine #156)
        // =========================================================================

        public sealed class StudioBallisticsPowerCatalogPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioBallisticsPowerSuiteFinding
        {
            public string Severity = "warning"; // "error" | "warning"
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioSupportPackSummaryRow
        {
            public string PackId = string.Empty;
            public int ResolutionCount;
            public int AmmunitionCount;
            public int CoreCount;
            public int PlantCount;
            public int EntryCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public int ErrorCount;
            public int WarningCount;
        }

        public sealed class StudioCatalogBallisticsPowerSuiteReport
        {
            public int TotalSupportPacks;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int ResolutionCount;
            public int AmmunitionCount;
            public int CoreCount;
            public int PlantCount;
            public int TotalSupportEntries;
            public readonly List<string> CoveredPenetrationClasses = new List<string>();
            public readonly List<string> MissingPenetrationClasses = new List<string>();
            public readonly List<string> CoveredCoreClasses = new List<string>();
            public readonly List<string> MissingCoreClasses = new List<string>();
            public bool HasGovernedCore;
            public bool HasUngovernedCore;
            public readonly List<string> CoveredPlantTiers = new List<string>();
            public readonly List<string> MissingPlantTiers = new List<string>();
            public int TotalWeaponsChecked;
            public int LinkedWeaponAmmoCount;
            public int UnresolvedWeaponAmmoCount;
            public readonly List<string> UnusedAmmoIds = new List<string>();
            public int ErrorCount;
            public int WarningCount;
            public int SuiteScore;
            public string Grade = "F";
            public readonly List<StudioSupportPackSummaryRow> Packs = new List<StudioSupportPackSummaryRow>();
            public readonly List<StudioBallisticsPowerSuiteFinding> Findings = new List<StudioBallisticsPowerSuiteFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] CanonicalAmmoPenClasses =
        {
            "ap",
            "ball",
            "beam",
            "he",
            "shaped",
        };

        private static readonly string[] CanonicalCoreClassLabels =
        {
            "I",
            "II",
            "III",
        };

        private static readonly string[] CanonicalPlantTierLabels =
        {
            "Light / Drone",
            "Armored Vehicle",
            "Biped / Walker",
            "Station / Aux",
            "Orbital Hauler",
            "Capital Ship",
        };

        private static string SupportSuiteGradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        public static bool IsBallisticsPowerPackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            var dict = entries.AsObject();
            if (dict == null) return false;
            foreach (var kv in dict)
            {
                var rec = kv.Value;
                if (rec == null || !rec.IsObject || rec["def"] == null || !rec["def"].IsObject) continue;
                string k = rec.Str("kind", string.Empty);
                if (k == "resolution" || k == "ammunition" || k == "core" || k == "plant")
                    return true;
            }
            return false;
        }

        private static bool HasWeaponEntriesBp(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            var dict = entries.AsObject();
            if (dict == null) return false;
            foreach (var kv in dict)
            {
                var rec = kv.Value;
                if (rec != null && rec.IsObject &&
                    string.Equals(rec.Str("kind", string.Empty), "weapon", StringComparison.Ordinal) &&
                    rec["def"] != null && rec["def"].IsObject)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Audit the support packs and the guns handed in. A gun's ammunition is looked up in them, then in
        /// <paramref name="guns"/>, by default the shipped catalog.
        /// </summary>
        public static StudioCatalogBallisticsPowerSuiteReport AuditCatalogBallisticsPowerSuite(
            IReadOnlyList<StudioBallisticsPowerCatalogPackInput> inputs,
            GunCatalog guns = null)
        {
            var rep = new StudioCatalogBallisticsPowerSuiteReport();
            var entryIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var suppliedAmmoIds = new HashSet<string>(StringComparer.Ordinal);
            var docs = new List<JsonNode>();
            var penSeen = new HashSet<string>(StringComparer.Ordinal);
            var coreSeen = new HashSet<string>(StringComparer.Ordinal);
            var plantTierSeen = new HashSet<string>(StringComparer.Ordinal);
            var weaponPacks = new List<(string packId, JsonNode doc)>();

            int resolutionCount = 0;
            int ammunitionCount = 0;
            int coreCount = 0;
            int plantCount = 0;
            bool hasGovernedCore = false;
            bool hasUngovernedCore = false;

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null || input.Doc == null) continue;
                    bool isSupport = IsBallisticsPowerPackDoc(input.Doc);
                    bool isWeapon = HasWeaponEntriesBp(input.Doc);
                    if (!isSupport && !isWeapon) continue;
                    docs.Add(input.Doc);

                    var manifest = input.Doc["manifest"];
                    string manifestId = manifest != null && manifest.IsObject ? manifest.Str("id", string.Empty).Trim() : string.Empty;
                    string trimmedPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(manifestId) ? manifestId : $"support_{i + 1}");

                    if (isWeapon) weaponPacks.Add((packId, input.Doc));
                    if (!isSupport) continue;

                    var ready = AnalyzePackReadiness(input.Doc);
                    var entriesDict = input.Doc["entries"].AsObject();
                    var eIds = new List<string>();
                    if (entriesDict != null)
                    {
                        foreach (var kv in entriesDict) eIds.Add(kv.Key);
                        eIds.Sort(StringComparer.Ordinal);
                    }

                    for (int ei = 0; ei < eIds.Count; ei++)
                    {
                        string eid = eIds[ei];
                        var raw = entriesDict[eid];
                        if (raw == null || !raw.IsObject || raw["def"] == null || !raw["def"].IsObject) continue;
                        string k = raw.Str("kind", string.Empty);
                        if (k != "resolution" && k != "ammunition" && k != "core" && k != "plant") continue;

                        if (!entryIdOwners.TryGetValue(eid, out var owners))
                        {
                            owners = new List<string>();
                            entryIdOwners[eid] = owners;
                        }
                        owners.Add(packId);

                        var def = raw["def"];
                        if (k == "resolution")
                        {
                            resolutionCount++;
                        }
                        else if (k == "ammunition")
                        {
                            ammunitionCount++;
                            string pen = def.Str("penetration_class", string.Empty).Trim();
                            if (!string.IsNullOrEmpty(pen)) penSeen.Add(pen);
                            suppliedAmmoIds.Add(eid);
                        }
                        else if (k == "core")
                        {
                            coreCount++;
                            string cls = def.Str("class", string.Empty).Trim();
                            if (!string.IsNullOrEmpty(cls)) coreSeen.Add(cls);
                            var govNode = def["governed"];
                            if (govNode != null && govNode.Kind == JsonKind.Bool && !govNode.AsBool(true))
                                hasUngovernedCore = true;
                            else
                                hasGovernedCore = true;
                        }
                        else if (k == "plant")
                        {
                            plantCount++;
                            var pa = AnalyzePowerPlant(def);
                            if (!string.IsNullOrEmpty(pa.SizeTier)) plantTierSeen.Add(pa.SizeTier);
                        }
                    }

                    rep.Packs.Add(new StudioSupportPackSummaryRow
                    {
                        PackId = packId,
                        ResolutionCount = ready.ResolutionCount,
                        AmmunitionCount = ready.AmmunitionCount,
                        CoreCount = ready.CoreCount,
                        PlantCount = ready.PlantCount,
                        EntryCount = ready.TotalEntries,
                        ReadinessScore = ready.ReadinessScore,
                        Grade = ready.Grade,
                        ReadyForRelease = ready.ReadyForRelease,
                        ErrorCount = ready.TotalErrors,
                        WarningCount = ready.TotalWarnings,
                    });
                }
            }

            // Sort weakest-first deterministically
            rep.Packs.Sort((a, b) =>
            {
                int c = (a.ReadyForRelease ? 1 : 0).CompareTo(b.ReadyForRelease ? 1 : 0);
                if (c != 0) return c;
                c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (c != 0) return c;
                c = b.ErrorCount.CompareTo(a.ErrorCount);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            // Cross-pack weapon -> ammunition linkage
            guns = TacSimGunCatalogModel.Lay(docs, guns);
            int totalWeaponsChecked = 0;
            int linkedWeaponAmmoCount = 0;
            int unresolvedWeaponAmmoCount = 0;
            var weaponCrossFindings = new List<StudioBallisticsPowerSuiteFinding>();

            for (int wi = 0; wi < weaponPacks.Count; wi++)
            {
                var wp = weaponPacks[wi];
                bool mayMiss = TacSimGunCatalogModel.MayMissReferences(wp.doc, guns);
                var entriesDict = wp.doc["entries"].AsObject();
                var wIds = new List<string>();
                if (entriesDict != null)
                {
                    foreach (var kv in entriesDict)
                    {
                        if (kv.Value != null && kv.Value.IsObject &&
                            string.Equals(kv.Value.Str("kind", string.Empty), "weapon", StringComparison.Ordinal) &&
                            kv.Value["def"] != null && kv.Value["def"].IsObject)
                        {
                            wIds.Add(kv.Key);
                        }
                    }
                }
                wIds.Sort(StringComparer.Ordinal);

                for (int i = 0; i < wIds.Count; i++)
                {
                    string wid = wIds[i];
                    var def = entriesDict[wid]["def"];
                    totalWeaponsChecked++;
                    string rawDel = def.Str("delivery", "direct").Trim();
                    string delivery = !string.IsNullOrEmpty(rawDel) ? rawDel : "direct";
                    string ammoRef = def.Str("ammunition", string.Empty).Trim();
                    if (string.IsNullOrEmpty(ammoRef) || string.Equals(ammoRef, "none", StringComparison.Ordinal)) continue;

                    if (!guns.Ammunition.TryGetValue(ammoRef, out var ammo))
                    {
                        // A pack that nobody here has read may hold it, so it is not checked.
                        if (mayMiss) continue;
                        unresolvedWeaponAmmoCount++;
                        weaponCrossFindings.Add(new StudioBallisticsPowerSuiteFinding
                        {
                            Severity = "error",
                            Code = "UNKNOWN_WEAPON_AMMO_REF",
                            TargetId = wid,
                            Message = $"Weapon '{wid}' ({wp.packId}) references unknown ammunition '{ammoRef}'.",
                        });
                    }
                    else
                    {
                        linkedWeaponAmmoCount++;
                        string penetrationClass = ammo.Def.Str("penetration_class", string.Empty).Trim();
                        bool weaponIsBeam = string.Equals(delivery, "beam", StringComparison.Ordinal);
                        bool ammoIsBeam = string.Equals(penetrationClass, "beam", StringComparison.Ordinal);
                        if (weaponIsBeam != ammoIsBeam)
                        {
                            weaponCrossFindings.Add(new StudioBallisticsPowerSuiteFinding
                            {
                                Severity = "error",
                                Code = "WEAPON_AMMO_DELIVERY_MISMATCH",
                                TargetId = wid,
                                Message = $"Weapon '{wid}' ({delivery} delivery) is paired with incompatible '{penetrationClass}' ammunition '{ammoRef}'.",
                            });
                        }
                    }
                }
            }

            for (int i = 0; i < CanonicalAmmoPenClasses.Length; i++)
            {
                string p = CanonicalAmmoPenClasses[i];
                if (penSeen.Contains(p)) rep.CoveredPenetrationClasses.Add(p);
                else rep.MissingPenetrationClasses.Add(p);
            }
            for (int i = 0; i < CanonicalCoreClassLabels.Length; i++)
            {
                string c = CanonicalCoreClassLabels[i];
                if (coreSeen.Contains(c)) rep.CoveredCoreClasses.Add(c);
                else rep.MissingCoreClasses.Add(c);
            }
            for (int i = 0; i < CanonicalPlantTierLabels.Length; i++)
            {
                string t = CanonicalPlantTierLabels[i];
                if (plantTierSeen.Contains(t)) rep.CoveredPlantTiers.Add(t);
                else rep.MissingPlantTiers.Add(t);
            }

            if (ammunitionCount > 0 && totalWeaponsChecked > 0)
            {
                var usedAmmoIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var gun in guns.Guns.Values) usedAmmoIds.Add(gun.Def.Str("ammunition", string.Empty).Trim());
                var sortedAmmoIds = new List<string>(suppliedAmmoIds);
                sortedAmmoIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedAmmoIds.Count; i++)
                {
                    string aid = sortedAmmoIds[i];
                    if (!usedAmmoIds.Contains(aid))
                        rep.UnusedAmmoIds.Add(aid);
                }
            }

            int totalSupportPacks = rep.Packs.Count;
            int readyPackCount = 0;
            for (int i = 0; i < rep.Packs.Count; i++)
                if (rep.Packs[i].ReadyForRelease) readyPackCount++;
            int blockedPackCount = totalSupportPacks - readyPackCount;
            int totalSupportEntries = resolutionCount + ammunitionCount + coreCount + plantCount;

            if (totalSupportPacks == 0)
            {
                rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                {
                    Severity = "error",
                    Code = "EMPTY_SUPPORT_SUITE",
                    TargetId = "suite",
                    Message = "No valid resolution, ammunition, compute core, or power plant packs were supplied to audit.",
                });
            }
            else
            {
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var pr = rep.Packs[i];
                    if (!pr.ReadyForRelease)
                    {
                        rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                        {
                            Severity = "error",
                            Code = "SUPPORT_PACK_NOT_READY",
                            TargetId = pr.PackId,
                            Message = $"Support pack '{pr.PackId}' is not release-ready (Grade {pr.Grade} {pr.ReadinessScore}%, {pr.ErrorCount}e/{pr.WarningCount}w).",
                        });
                    }
                }

                var sortedEntryIds = new List<string>(entryIdOwners.Keys);
                sortedEntryIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedEntryIds.Count; i++)
                {
                    string eid = sortedEntryIds[i];
                    var owners = entryIdOwners[eid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_SUPPORT_ENTRY_ID",
                            TargetId = eid,
                            Message = $"Duplicate support entry '{eid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                weaponCrossFindings.Sort((a, b) =>
                {
                    int c = string.CompareOrdinal(a.Code, b.Code);
                    if (c != 0) return c;
                    c = string.CompareOrdinal(a.TargetId, b.TargetId);
                    if (c != 0) return c;
                    return string.CompareOrdinal(a.Message, b.Message);
                });
                rep.Findings.AddRange(weaponCrossFindings);

                if (ammunitionCount > 0)
                {
                    for (int i = 0; i < rep.MissingPenetrationClasses.Count; i++)
                    {
                        string mp = rep.MissingPenetrationClasses[i];
                        rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_PENETRATION_CLASS",
                            TargetId = mp,
                            Message = $"Ammunition suite has zero '{mp}' penetration-class entries across the 5 canonical classes.",
                        });
                    }
                }

                if (coreCount > 0)
                {
                    for (int i = 0; i < rep.MissingCoreClasses.Count; i++)
                    {
                        string mc = rep.MissingCoreClasses[i];
                        rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_CORE_CLASS",
                            TargetId = mc,
                            Message = $"Compute core suite is missing Class {mc} hardware.",
                        });
                    }
                    if (!hasGovernedCore)
                    {
                        rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_CORE_GOVERNANCE_PAIR",
                            TargetId = "governed",
                            Message = "Compute core suite has zero governed core variants.",
                        });
                    }
                    if (!hasUngovernedCore)
                    {
                        rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_CORE_GOVERNANCE_PAIR",
                            TargetId = "ungoverned",
                            Message = "Compute core suite has zero ungoverned core variants.",
                        });
                    }
                }

                if (plantCount > 0)
                {
                    for (int i = 0; i < rep.MissingPlantTiers.Count; i++)
                    {
                        string mt = rep.MissingPlantTiers[i];
                        rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_PLANT_TIER",
                            TargetId = mt,
                            Message = $"Power plant suite has zero '{mt}' mass-tier plants.",
                        });
                    }
                }

                for (int i = 0; i < rep.UnusedAmmoIds.Count; i++)
                {
                    string uaid = rep.UnusedAmmoIds[i];
                    rep.Findings.Add(new StudioBallisticsPowerSuiteFinding
                    {
                        Severity = "warning",
                        Code = "UNUSED_AMMUNITION_ENTRY",
                        TargetId = uaid,
                        Message = $"Ammunition '{uaid}' is not named by any known weapon.",
                    });
                }
            }

            int errorCount = 0;
            int warningCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (string.Equals(rep.Findings[i].Severity, "error", StringComparison.Ordinal)) errorCount++;
                else warningCount++;
            }

            int suiteScore = totalSupportPacks == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - errorCount * 16 - warningCount * 5));
            string grade = SupportSuiteGradeForScore(suiteScore);

            rep.TotalSupportPacks = totalSupportPacks;
            rep.ReadyPackCount = readyPackCount;
            rep.BlockedPackCount = blockedPackCount;
            rep.ResolutionCount = resolutionCount;
            rep.AmmunitionCount = ammunitionCount;
            rep.CoreCount = coreCount;
            rep.PlantCount = plantCount;
            rep.TotalSupportEntries = totalSupportEntries;
            rep.HasGovernedCore = hasGovernedCore;
            rep.HasUngovernedCore = hasUngovernedCore;
            rep.TotalWeaponsChecked = totalWeaponsChecked;
            rep.LinkedWeaponAmmoCount = linkedWeaponAmmoCount;
            rep.UnresolvedWeaponAmmoCount = unresolvedWeaponAmmoCount;
            rep.ErrorCount = errorCount;
            rep.WarningCount = warningCount;
            rep.SuiteScore = suiteScore;
            rep.Grade = grade;
            rep.Summary = $"Ground Support Matrix Grade {grade} ({suiteScore}%) · {readyPackCount}/{totalSupportPacks} packs · {ammunitionCount} ammo ({rep.CoveredPenetrationClasses.Count}/5 pen) · {coreCount} core ({rep.CoveredCoreClasses.Count}/3 cls) · {plantCount} plant ({rep.CoveredPlantTiers.Count}/6 tier) · {linkedWeaponAmmoCount}/{totalWeaponsChecked} weapons linked · {errorCount}e/{warningCount}w";

            var md = new StringBuilder();
            md.Append("## Multi-Pack Ground Ballistics, Ammunition, Core & Plant Support Matrix\n\n");
            md.Append($"- **Score:** Grade {grade} ({suiteScore}%) — {errorCount} error(s), {warningCount} warning(s)\n");
            md.Append($"- **Packs:** {totalSupportPacks} support pack(s) ({readyPackCount}/{totalSupportPacks} release-ready) · {totalSupportEntries} total entries ({resolutionCount} resolution / {ammunitionCount} ammo / {coreCount} core / {plantCount} plant)\n");
            string penStr = rep.CoveredPenetrationClasses.Count > 0 ? string.Join(", ", rep.CoveredPenetrationClasses) : "none";
            md.Append($"- **Coverage:** Penetration {rep.CoveredPenetrationClasses.Count}/5 ({penStr}) · Cores {rep.CoveredCoreClasses.Count}/3 (governed={(hasGovernedCore ? "yes" : "no")}, ungoverned={(hasUngovernedCore ? "yes" : "no")}) · Plants {rep.CoveredPlantTiers.Count}/6\n");
            md.Append($"- **Weapon Cross-Links:** {linkedWeaponAmmoCount}/{totalWeaponsChecked} weapon(s) matched ({unresolvedWeaponAmmoCount} unresolved, {rep.UnusedAmmoIds.Count} unused ammo)");

            if (rep.Packs.Count > 0)
            {
                md.Append("\n\n### Support Packs (Weakest First)\n\n");
                md.Append("| Pack | Res | Ammo | Core | Plant | Readiness | Status |\n");
                md.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var pr = rep.Packs[i];
                    md.Append($"\n| `{pr.PackId}` | {pr.ResolutionCount} | {pr.AmmunitionCount} | {pr.CoreCount} | {pr.PlantCount} | {pr.Grade} ({pr.ReadinessScore}%) | {(pr.ReadyForRelease ? "ready" : "blocked")} |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                md.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    md.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = md.ToString();
            return rep;
        }
    }
}
