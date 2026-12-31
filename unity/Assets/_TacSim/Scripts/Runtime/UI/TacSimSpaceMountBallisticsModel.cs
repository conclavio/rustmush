// Unity Content Studio Doc 49 CC.8 Space Mount Ballistics & Engagement Envelope
// Analyzer — parity with web/src/lib/content/space-mount-ballistics.ts (PR 52).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioSpaceMountFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioRangeEnvelopePoint
    {
        public double RangeKm;
        public string Label = string.Empty;
        public string MetricValue = string.Empty;
        public double NumericValue;
    }

    public sealed class StudioSpaceMountBallisticsReport
    {
        public string Label = string.Empty;
        public string FamilyKind = "unknown";
        public int SustainedDpm;
        public int HeatPerMinPermille;
        public double MaxRangeKm;
        public double AccelG;
        public double BurnDurationS;
        public int SalvoDamage;
        public int BurstsToKillTorpedo;
        public double KillTimeS;
        public int MaxInterceptSpeedMps;
        public readonly List<StudioRangeEnvelopePoint> Envelope = new List<StudioRangeEnvelopePoint>();
        public readonly List<StudioSpaceMountFinding> Findings = new List<StudioSpaceMountFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public static class TacSimSpaceMountBallisticsModel
    {
        public const int FiredCycleFloorMs = 5000;
        public const int AutoCycleFloorMs = 250;
        public const int MaxCycleMs = 3600000;
        public const int MaxDamage = 100000;
        public const long MaxRangeM = 2000000L;
        public const long MinLaserFalloffM = 1000L;
        public const int MaxSalvo = 8;
        public const long MaxTorpedoAccelMps2 = 10000L;
        public const long MaxTorpedoDvMps = 100000L;
        public const long MinSpinalMuzzleMps = 1000L;
        public const long MaxSpinalMuzzleMps = 1000000L;
        public const int MaxBurstRounds = 10000;
        public const int MaxPdBurstDamage = 1000;
        public const int MaxHeatPermille = 1000;

        public static StudioSpaceMountBallisticsReport Analyze(JsonNode def)
        {
            var rep = new StudioSpaceMountBallisticsReport();
            if (def == null || !def.IsObject) return rep;
            rep.Label = def.Str("label", "Space mount");
            var family = def["family"];
            if (!family.IsObject) return rep;

            if (family["tubes"].IsObject)
            {
                rep.FamilyKind = "tubes";
                var t = family["tubes"];
                int rawSalvo = t.Int("salvo", 2);
                double rawReloadMs = t.Double("reload_ms", 8000.0);
                double rawAccel = t.Double("accel_mps2", 250.0);
                double rawDv = t.Double("dv_mps", 12000.0);
                int rawDmg = t.Int("warhead_damage", 180);
                int salvo = Math.Max(1, rawSalvo);
                double reloadMs = Math.Max(100.0, rawReloadMs);
                double accel = Math.Max(1.0, rawAccel);
                double dv = Math.Max(100.0, rawDv);
                int dmg = Math.Max(0, rawDmg);

                rep.AccelG = Math.Round(accel / 9.81, 1, MidpointRounding.AwayFromZero);
                rep.BurnDurationS = Math.Round(dv / accel, 1, MidpointRounding.AwayFromZero);
                rep.SalvoDamage = salvo * dmg;
                rep.SustainedDpm = (int)Math.Round(rep.SalvoDamage * (60000.0 / reloadMs), MidpointRounding.AwayFromZero);
                rep.MaxRangeKm = 250.0;

                int[] probes = { 50, 100, 200 };
                for (int i = 0; i < probes.Length; i++)
                {
                    double tof = Math.Round(TorpedoTimeS(probes[i] * 1000.0, accel, dv), 1, MidpointRounding.AwayFromZero);
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = probes[i],
                        Label = $"{probes[i]} km",
                        MetricValue = $"{tof:0.#}s flight",
                        NumericValue = tof
                    });
                }
                if (rawReloadMs < FiredCycleFloorMs || rawReloadMs > MaxCycleMs)
                    AddFinding(rep, "error", "FAST_RELOAD_FLOOR", $"Tube reload ({rawReloadMs:0} ms) violates loader bounds ({FiredCycleFloorMs}..{MaxCycleMs} ms).");
                if (rawSalvo < 1 || rawSalvo > MaxSalvo)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Tube salvo ({rawSalvo}) must lie in 1..{MaxSalvo}.");
                if (rawAccel < 1.0 || rawAccel > MaxTorpedoAccelMps2)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Torpedo accel ({rawAccel:0} m/s^2) must lie in 1..{MaxTorpedoAccelMps2}.");
                if (rawDv < 1.0 || rawDv > MaxTorpedoDvMps)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Torpedo delta-v ({rawDv:0} m/s) must lie in 1..{MaxTorpedoDvMps}.");
                else if (rawDv < 4000.0)
                    AddFinding(rep, "warn", "LOW_TORPEDO_DV", $"Torpedo delta-v ({rawDv:0} m/s) below 4,000 m/s threshold.");
                if (rawDmg < 1 || rawDmg > MaxDamage)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Warhead damage ({rawDmg}) must lie in 1..{MaxDamage}.");
            }
            else if (family["laser"].IsObject)
            {
                rep.FamilyKind = "laser";
                var l = family["laser"];
                double rawBaseDmg = l.Double("base_damage", 30.0);
                double rawHalfM = l.Double("falloff_half_m", 25000.0);
                double rawMaxM = l.Double("max_range_m", 150000.0);
                double rawDefM = l.Double("defence_range_m", 45000.0);
                double rawHeat = l.Double("heat_per_shot_permille", 140.0);
                double baseDmg = Math.Max(0.0, rawBaseDmg);
                double halfM = Math.Max(1000.0, rawHalfM);
                double maxM = Math.Max(1000.0, rawMaxM);
                double defM = Math.Max(0.0, rawDefM);
                double heat = Math.Max(0.0, rawHeat);
                var modes = l["modes"];
                bool hasOff = modes.IsObject && modes["offence"].IsObject;
                bool hasDef = modes.IsObject && modes["defence"].IsObject;
                double rawOffCycle = hasOff ? modes["offence"].Double("cycle_ms", 5000.0) : 5000.0;
                double rawDefCycle = hasDef ? modes["defence"].Double("cycle_ms", 4000.0) : 4000.0;
                double offCycle = Math.Max(100.0, rawOffCycle);
                double defCycle = Math.Max(100.0, rawDefCycle);

                rep.MaxRangeKm = Math.Round(maxM / 1000.0, 1, MidpointRounding.AwayFromZero);
                rep.SustainedDpm = (int)Math.Round(baseDmg * (60000.0 / offCycle), MidpointRounding.AwayFromZero);
                double fastest = hasOff && hasDef ? Math.Min(offCycle, defCycle) : (hasDef ? defCycle : offCycle);
                rep.HeatPerMinPermille = (int)Math.Round(heat * (60000.0 / fastest), MidpointRounding.AwayFromZero);

                // Exact `crates/tacsim/src/definitions/space_mount.rs:165` Lorentzian falloff in whole km:
                // `base_damage * R0^2 / (R0^2 + R^2)`.
                long r0Km = Math.Max(1L, (long)Math.Floor(halfM / 1000.0));
                long r0Sq = r0Km * r0Km;
                int[] probes = { 0, (int)Math.Round(halfM / 1000.0, MidpointRounding.AwayFromZero), (int)Math.Round(defM / 1000.0, MidpointRounding.AwayFromZero), (int)Math.Round(maxM / 1000.0, MidpointRounding.AwayFromZero) };
                Array.Sort(probes);
                int prev = -1;
                for (int i = 0; i < probes.Length; i++)
                {
                    if (probes[i] == prev) continue;
                    prev = probes[i];
                    long rKm = probes[i];
                    long atten = (long)Math.Floor((baseDmg * r0Sq) / (double)(r0Sq + rKm * rKm));
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = probes[i],
                        Label = $"{probes[i]} km",
                        MetricValue = $"{atten} dmg",
                        NumericValue = atten
                    });
                }

                if (rawBaseDmg < 1.0 || rawBaseDmg > MaxDamage)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Laser base_damage ({rawBaseDmg:0}) must lie in 1..{MaxDamage}.");
                if (rawHalfM < MinLaserFalloffM || rawHalfM > MaxRangeM)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Laser falloff_half_m ({rawHalfM:0} m) must lie in {MinLaserFalloffM}..{MaxRangeM}.");
                if (rawMaxM < 1.0 || rawMaxM > MaxRangeM || rawDefM < 1.0 || rawDefM > MaxRangeM)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Laser range fields must lie in 1..{MaxRangeM} m.");
                if (rawHeat < 0.0 || rawHeat > MaxHeatPermille)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Laser heat_per_shot_permille ({rawHeat:0}) must lie in 0..{MaxHeatPermille}.");
                if (defM > maxM) // SpaceMountDef::check bounds each reach on its own.
                    AddFinding(rep, "warn", "DEFENSE_EXCEEDS_MAX_RANGE", $"Defense range ({defM / 1000.0:0} km) exceeds max range ({maxM / 1000.0:0} km).");
                if (!hasOff && !hasDef)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", "Laser must declare at least one mode (offence or defence).");
                if ((hasOff && (rawOffCycle < FiredCycleFloorMs || rawOffCycle > MaxCycleMs)) ||
                    (hasDef && (rawDefCycle < AutoCycleFloorMs || rawDefCycle > MaxCycleMs)))
                    AddFinding(rep, "error", "LASER_CYCLE_UNDER_FLOOR", $"Laser cycle ({rawOffCycle:0} ms offense / {rawDefCycle:0} ms defense) violates loader floor (5,000 ms / 250 ms).");
                if (rep.HeatPerMinPermille > 2400)
                    AddFinding(rep, "warn", "EXTREME_HEAT_RATE", $"Peak laser thermal load ({rep.HeatPerMinPermille} permille/min) saturates radiators.");
            }
            else if (family["spinal"].IsObject)
            {
                rep.FamilyKind = "spinal";
                var s = family["spinal"];
                double rawMuzzle = s.Double("muzzle_mps", 20000.0);
                double rawMaxM = s.Double("max_range_m", 250000.0);
                double rawDmg = s.Double("round_damage", 145.0);
                double rawHeat = s.Double("heat_per_shot_permille", 220.0);
                double rawCycle = s.Double("cycle_ms", 6000.0);
                double muzzle = Math.Max(100.0, rawMuzzle);
                double maxM = Math.Max(1000.0, rawMaxM);
                double dmg = Math.Max(0.0, rawDmg);
                double heat = Math.Max(0.0, rawHeat);
                double cycle = Math.Max(100.0, rawCycle);

                rep.MaxRangeKm = Math.Round(maxM / 1000.0, 1, MidpointRounding.AwayFromZero);
                rep.SustainedDpm = (int)Math.Round(dmg * (60000.0 / cycle), MidpointRounding.AwayFromZero);
                rep.HeatPerMinPermille = (int)Math.Round(heat * (60000.0 / cycle), MidpointRounding.AwayFromZero);

                int[] probes = { 50, 100, (int)Math.Round(maxM / 1000.0, MidpointRounding.AwayFromZero) };
                Array.Sort(probes);
                int prevSpinal = -1;
                for (int i = 0; i < probes.Length; i++)
                {
                    if (probes[i] == prevSpinal) continue;
                    prevSpinal = probes[i];
                    double tof = Math.Round((probes[i] * 1000.0) / muzzle, 1, MidpointRounding.AwayFromZero);
                    int dodgeM = (int)Math.Round(0.5 * 20.0 * tof * tof, MidpointRounding.AwayFromZero);
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = probes[i],
                        Label = $"{probes[i]} km",
                        MetricValue = $"{tof:0.#}s ({dodgeM}m 2g dodge)",
                        NumericValue = tof
                    });
                }
                if (rawCycle < FiredCycleFloorMs || rawCycle > MaxCycleMs)
                    AddFinding(rep, "error", "SPINAL_CYCLE_UNDER_FLOOR", $"Spinal cycle ({rawCycle:0} ms) violates loader bounds ({FiredCycleFloorMs}..{MaxCycleMs} ms).");
                if (rawMuzzle < MinSpinalMuzzleMps || rawMuzzle > MaxSpinalMuzzleMps)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Spinal muzzle velocity ({rawMuzzle:0} m/s) must lie in {MinSpinalMuzzleMps}..{MaxSpinalMuzzleMps}.");
                else if (rawMuzzle < 5000.0)
                    AddFinding(rep, "warn", "LOW_MUZZLE_VELOCITY", $"Spinal velocity ({rawMuzzle:0} m/s) too slow past 50 km.");
                if (rawMaxM < 1.0 || rawMaxM > MaxRangeM)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Spinal max_range_m ({rawMaxM:0} m) must lie in 1..{MaxRangeM}.");
                if (rawDmg < 1.0 || rawDmg > MaxDamage)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Spinal round_damage ({rawDmg:0}) must lie in 1..{MaxDamage}.");
                if (rawHeat < 0.0 || rawHeat > MaxHeatPermille)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Spinal heat_per_shot_permille ({rawHeat:0}) must lie in 0..{MaxHeatPermille}.");
            }
            else if (family["point_defence"].IsObject)
            {
                rep.FamilyKind = "point_defence";
                var pd = family["point_defence"];
                double envM = pd.Double("envelope_m", 4000.0);
                double rawCycle = pd.Double("cycle_ms", 500.0);
                double cycle = Math.Max(100.0, rawCycle);
                double burstDmg = pd.Double("damage_per_burst", 50.0);
                int rawBurstRounds = pd.Int("burst_rounds", 50);

                rep.MaxRangeKm = Math.Round(Math.Max(0.0, envM) / 1000.0, 1, MidpointRounding.AwayFromZero);
                rep.SustainedDpm = (int)Math.Round(Math.Max(0.0, burstDmg) * (60000.0 / cycle), MidpointRounding.AwayFromZero);
                if (rawCycle < AutoCycleFloorMs || rawCycle > MaxCycleMs)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Point-defense cycle_ms ({rawCycle:0} ms) must lie in {AutoCycleFloorMs}..{MaxCycleMs}.");
                if (rawBurstRounds < 1 || rawBurstRounds > MaxBurstRounds)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Point-defense burst_rounds ({rawBurstRounds}) must lie in 1..{MaxBurstRounds}.");
                if (envM > MaxRangeM)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Point-defense envelope_m ({envM:0} m) exceeds max {MaxRangeM} m.");
                if (burstDmg > MaxPdBurstDamage)
                    AddFinding(rep, "error", "OUT_OF_LOADER_BOUNDS", $"Point-defense damage_per_burst ({burstDmg:0}) exceeds max {MaxPdBurstDamage}.");
                if (burstDmg <= 0.0 || envM <= 0.0)
                {
                    AddFinding(rep, "error", "ZERO_BURST_DAMAGE", "Point-defense envelope and burst damage must be positive.");
                }
                else
                {
                    rep.BurstsToKillTorpedo = (int)Math.Ceiling(100.0 / burstDmg);
                    rep.KillTimeS = Math.Round(rep.BurstsToKillTorpedo * cycle / 1000.0, 2, MidpointRounding.AwayFromZero);
                    rep.MaxInterceptSpeedMps = (int)Math.Round(envM / Math.Max(0.1, rep.KillTimeS), MidpointRounding.AwayFromZero);
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = rep.MaxRangeKm,
                        Label = "Intercept Window",
                        MetricValue = $"{rep.BurstsToKillTorpedo} bursts ({rep.KillTimeS:0.##}s)",
                        NumericValue = rep.KillTimeS
                    });
                    rep.Envelope.Add(new StudioRangeEnvelopePoint
                    {
                        RangeKm = rep.MaxRangeKm,
                        Label = "Max Target Speed",
                        MetricValue = $"{rep.MaxInterceptSpeedMps / 1000.0:0.#} km/s solo",
                        NumericValue = rep.MaxInterceptSpeedMps
                    });
                }
            }

            return rep;
        }

        private static double TorpedoTimeS(double distM, double accel, double dv)
        {
            double burnS = dv / accel;
            double burnDist = 0.5 * accel * burnS * burnS;
            if (distM <= burnDist) return Math.Sqrt(2.0 * distM / accel);
            return burnS + (distM - burnDist) / dv;
        }

        private static void AddFinding(StudioSpaceMountBallisticsReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioSpaceMountFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }

        // =========================================================================
        // Space Mount Archetype Presets (PR 154)
        // =========================================================================

        public static JsonNode ApplySpaceMountPreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var entry = doc["entries"][entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "space_mount") return doc;

            var next = doc.Clone();
            var oldDef = next["entries"][entryId]["def"];
            string note = oldDef.IsObject ? oldDef.Str("note", string.Empty) : string.Empty;
            var def = JsonNode.NewObject();
            var family = JsonNode.NewObject();

            if (string.Equals(presetId, "turret_laser", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Dual-mode turret laser");
                var l = JsonNode.NewObject();
                l["base_damage"] = JsonNode.FromLong(30L);
                l["falloff_half_m"] = JsonNode.FromLong(25000L);
                l["max_range_m"] = JsonNode.FromLong(150000L);
                l["defence_range_m"] = JsonNode.FromLong(45000L);
                l["heat_per_shot_permille"] = JsonNode.FromLong(140L);
                var modes = JsonNode.NewObject();
                var off = JsonNode.NewObject();
                off["cycle_ms"] = JsonNode.FromLong(5000L);
                var df = JsonNode.NewObject();
                df["cycle_ms"] = JsonNode.FromLong(4000L);
                modes["offence"] = off;
                modes["defence"] = df;
                l["modes"] = modes;
                family["laser"] = l;
            }
            else if (string.Equals(presetId, "spinal_gun", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Spinal gun");
                var s = JsonNode.NewObject();
                s["muzzle_mps"] = JsonNode.FromLong(20000L);
                s["max_range_m"] = JsonNode.FromLong(250000L);
                s["round_damage"] = JsonNode.FromLong(145L);
                s["heat_per_shot_permille"] = JsonNode.FromLong(220L);
                s["cycle_ms"] = JsonNode.FromLong(6000L);
                family["spinal"] = s;
            }
            else if (string.Equals(presetId, "rotary_pd", StringComparison.Ordinal))
            {
                def["label"] = JsonNode.FromString("Point-defense rotary");
                var pd = JsonNode.NewObject();
                pd["envelope_m"] = JsonNode.FromLong(4000L);
                pd["burst_rounds"] = JsonNode.FromLong(50L);
                pd["cycle_ms"] = JsonNode.FromLong(500L);
                pd["damage_per_burst"] = JsonNode.FromLong(50L);
                family["point_defence"] = pd;
            }
            else
            {
                def["label"] = JsonNode.FromString("Twin torpedo tubes");
                var t = JsonNode.NewObject();
                t["salvo"] = JsonNode.FromLong(2L);
                t["reload_ms"] = JsonNode.FromLong(8000L);
                t["accel_mps2"] = JsonNode.FromLong(250L);
                t["dv_mps"] = JsonNode.FromLong(12000L);
                t["warhead_damage"] = JsonNode.FromLong(180L);
                family["tubes"] = t;
            }

            def["family"] = family;
            if (!string.IsNullOrEmpty(note)) def["note"] = JsonNode.FromString(note);
            next["entries"][entryId]["def"] = def;
            return next;
        }

        // =========================================================================
        // Space Mount Ordnance Pack Readiness Scorecard & Pack Healer (PR 202)
        // =========================================================================

        public sealed class StudioSpaceMountPackReadinessReport
        {
            public bool IsSpaceMountPack;
            public int MountCount;
            public int TubesCount;
            public int LaserCount;
            public int SpinalCount;
            public int PointDefenceCount;
            public readonly List<string> UnknownFamilyMountIds = new List<string>();
            public readonly List<string> MissingFamilies = new List<string>();
            public int FamilyCoveragePct;
            public double MaxReachKm;
            public int PeakSustainedDpm;
            public readonly List<string> OverheatingLaserIds = new List<string>();
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore;
            public bool ReadyForRelease;
            public string NextPriorityAction = string.Empty;
        }

        public static StudioSpaceMountPackReadinessReport AnalyzePackReadiness(JsonNode doc)
        {
            var rep = new StudioSpaceMountPackReadinessReport();
            string manifestId = doc != null && doc.IsObject && doc["manifest"].IsObject
                ? doc["manifest"].Str("id", string.Empty)
                : string.Empty;

            var mountIds = new List<string>();
            var entriesObj = doc != null && doc.IsObject && doc["entries"].IsObject ? doc["entries"].AsObject() : null;
            if (entriesObj != null)
            {
                foreach (var kv in entriesObj)
                {
                    if (kv.Value != null && kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "space_mount")
                        mountIds.Add(kv.Key);
                }
            }
            mountIds.Sort(StringComparer.Ordinal);

            double maxReach = 0.0;
            for (int i = 0; i < mountIds.Count; i++)
            {
                string id = mountIds[i];
                var mRep = Analyze(entriesObj[id]["def"]);
                if (mRep.FamilyKind == "tubes") rep.TubesCount++;
                else if (mRep.FamilyKind == "laser") rep.LaserCount++;
                else if (mRep.FamilyKind == "spinal") rep.SpinalCount++;
                else if (mRep.FamilyKind == "point_defence") rep.PointDefenceCount++;
                else
                {
                    rep.UnknownFamilyMountIds.Add(id);
                    rep.TotalErrors++;
                }

                if (mRep.MaxRangeKm > maxReach) maxReach = mRep.MaxRangeKm;
                if (mRep.SustainedDpm > rep.PeakSustainedDpm) rep.PeakSustainedDpm = mRep.SustainedDpm;
                rep.TotalErrors += mRep.ErrorCount;
                rep.TotalWarnings += mRep.WarningCount;
                if (mRep.Findings.Exists(f => f.Code == "EXTREME_HEAT_RATE"))
                    rep.OverheatingLaserIds.Add(id);
            }

            // Shown, not scored: one pack cannot see the families that other packs hold.
            if (rep.TubesCount == 0) rep.MissingFamilies.Add("tubes");
            if (rep.LaserCount == 0) rep.MissingFamilies.Add("laser");
            if (rep.SpinalCount == 0) rep.MissingFamilies.Add("spinal");
            if (rep.PointDefenceCount == 0) rep.MissingFamilies.Add("point_defence");

            rep.MountCount = mountIds.Count;
            rep.IsSpaceMountPack = rep.MountCount > 0 || manifestId.IndexOf("space_mount", StringComparison.Ordinal) >= 0;
            int covered = 4 - rep.MissingFamilies.Count;
            rep.FamilyCoveragePct = rep.MountCount == 0
                ? 0
                : (int)Math.Round((covered / 4.0) * 100.0, MidpointRounding.AwayFromZero);
            rep.MaxReachKm = Math.Round(maxReach, 1, MidpointRounding.AwayFromZero);
            rep.ReadinessScore = rep.MountCount == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.TotalErrors * 15 - rep.TotalWarnings * 6));
            rep.ReadyForRelease = rep.MountCount > 0 && rep.TotalErrors == 0 && rep.TotalWarnings == 0 && rep.ReadinessScore >= 90;
            rep.AutoFixableCount = rep.TotalErrors;

            if (rep.MountCount == 0)
                rep.NextPriorityAction = "Add a space_mount entry.";
            else if (rep.UnknownFamilyMountIds.Count > 0)
                rep.NextPriorityAction = $"Repair {rep.UnknownFamilyMountIds.Count} space mount(s) with unrecognized family blocks.";
            else if (rep.TotalErrors > 0)
                rep.NextPriorityAction = $"Normalize {rep.TotalErrors} Doc 49 space mount loader-bound violation(s).";
            else if (rep.OverheatingLaserIds.Count > 0)
                rep.NextPriorityAction = $"Review thermal load on {rep.OverheatingLaserIds.Count} laser mount(s) over 2,400 permille/min.";
            else if (rep.TotalWarnings > 0)
                rep.NextPriorityAction = $"Resolve {rep.TotalWarnings} remaining space mount warning(s) (torpedo delta-v, spinal velocity or defense reach).";
            else
                rep.NextPriorityAction = $"All {rep.MountCount} space mount(s) pass Doc 49 ballistics, thermal, and loader checks.";

            return rep;
        }
    }
}
