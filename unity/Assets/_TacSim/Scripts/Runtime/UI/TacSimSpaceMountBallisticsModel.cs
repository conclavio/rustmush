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
                if (defM > maxM)
                    AddFinding(rep, "error", "DEFENSE_EXCEEDS_MAX_RANGE", $"Defense range ({defM / 1000.0:0} km) exceeds max range ({maxM / 1000.0:0} km).");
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

        private static bool IsNumeric(JsonNode node)
        {
            return node != null && (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float);
        }

        public static JsonNode NormalizeBounds(JsonNode doc, string entryId, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var next = doc.Clone();
            var entry = next["entries"][entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "space_mount" || !entry["def"].IsObject) return doc;
            var family = entry["def"]["family"];
            if (!family.IsObject) return doc;

            if (family["tubes"].IsObject)
            {
                var t = family["tubes"];
                if ((t.ContainsKey("salvo") && !IsNumeric(t["salvo"])) || t.Int("salvo", 2) < 1) { t["salvo"] = JsonNode.FromLong(1L); fixedCount++; }
                else if (t.Int("salvo", 2) > MaxSalvo) { t["salvo"] = JsonNode.FromLong(MaxSalvo); fixedCount++; }
                if ((t.ContainsKey("reload_ms") && !IsNumeric(t["reload_ms"])) || t.Double("reload_ms", 8000.0) < FiredCycleFloorMs) { t["reload_ms"] = JsonNode.FromLong(FiredCycleFloorMs); fixedCount++; }
                else if (t.Double("reload_ms", 8000.0) > MaxCycleMs) { t["reload_ms"] = JsonNode.FromLong(MaxCycleMs); fixedCount++; }
                if ((t.ContainsKey("accel_mps2") && !IsNumeric(t["accel_mps2"])) || t.Double("accel_mps2", 250.0) < 1.0) { t["accel_mps2"] = JsonNode.FromLong(1L); fixedCount++; }
                else if (t.Double("accel_mps2", 250.0) > MaxTorpedoAccelMps2) { t["accel_mps2"] = JsonNode.FromLong(MaxTorpedoAccelMps2); fixedCount++; }
                if ((t.ContainsKey("dv_mps") && !IsNumeric(t["dv_mps"])) || t.Double("dv_mps", 12000.0) < 4000.0) { t["dv_mps"] = JsonNode.FromLong(4000L); fixedCount++; }
                else if (t.Double("dv_mps", 12000.0) > MaxTorpedoDvMps) { t["dv_mps"] = JsonNode.FromLong(MaxTorpedoDvMps); fixedCount++; }
                if ((t.ContainsKey("warhead_damage") && !IsNumeric(t["warhead_damage"])) || t.Int("warhead_damage", 180) <= 0) { t["warhead_damage"] = JsonNode.FromLong(180L); fixedCount++; }
                else if (t.Int("warhead_damage", 180) > MaxDamage) { t["warhead_damage"] = JsonNode.FromLong(MaxDamage); fixedCount++; }
            }
            else if (family["laser"].IsObject)
            {
                var l = family["laser"];
                if ((l.ContainsKey("base_damage") && !IsNumeric(l["base_damage"])) || l.Double("base_damage", 30.0) < 1.0) { l["base_damage"] = JsonNode.FromLong(1L); fixedCount++; }
                else if (l.Double("base_damage", 30.0) > MaxDamage) { l["base_damage"] = JsonNode.FromLong(MaxDamage); fixedCount++; }
                if ((l.ContainsKey("max_range_m") && !IsNumeric(l["max_range_m"])) || l.Double("max_range_m", 150000.0) < 1.0) { l["max_range_m"] = JsonNode.FromLong(1000L); fixedCount++; }
                else if (l.Double("max_range_m", 150000.0) > MaxRangeM) { l["max_range_m"] = JsonNode.FromLong(MaxRangeM); fixedCount++; }
                long maxM = Math.Min(MaxRangeM, Math.Max(1000L, (long)Math.Round(l.Double("max_range_m", 150000.0), MidpointRounding.AwayFromZero)));
                if ((l.ContainsKey("falloff_half_m") && !IsNumeric(l["falloff_half_m"])) || l.Double("falloff_half_m", 25000.0) < MinLaserFalloffM) { l["falloff_half_m"] = JsonNode.FromLong(MinLaserFalloffM); fixedCount++; }
                else if (l.Double("falloff_half_m", 25000.0) > MaxRangeM) { l["falloff_half_m"] = JsonNode.FromLong(MaxRangeM); fixedCount++; }
                if (l.ContainsKey("defence_range_m") && !IsNumeric(l["defence_range_m"]))
                {
                    l["defence_range_m"] = JsonNode.FromLong(1000L);
                    fixedCount++;
                }
                else
                {
                    double defM = l.Double("defence_range_m", 1000.0);
                    if (defM < 1.0)
                    {
                        l["defence_range_m"] = JsonNode.FromLong(1L);
                        fixedCount++;
                    }
                    else if (defM > maxM)
                    {
                        l["defence_range_m"] = JsonNode.FromLong(maxM);
                        fixedCount++;
                    }
                }
                if ((l.ContainsKey("heat_per_shot_permille") && !IsNumeric(l["heat_per_shot_permille"])) || l.Double("heat_per_shot_permille", 140.0) < 0.0) { l["heat_per_shot_permille"] = JsonNode.FromLong(0L); fixedCount++; }
                else if (l.Double("heat_per_shot_permille", 140.0) > MaxHeatPermille) { l["heat_per_shot_permille"] = JsonNode.FromLong(MaxHeatPermille); fixedCount++; }
                if (!l["modes"].IsObject) l["modes"] = JsonNode.NewObject();
                {
                    var modes = l["modes"];
                    if (modes["offence"].IsObject)
                    {
                        if ((modes["offence"].ContainsKey("cycle_ms") && !IsNumeric(modes["offence"]["cycle_ms"])) || modes["offence"].Double("cycle_ms", 5000.0) < FiredCycleFloorMs)
                        {
                            modes["offence"]["cycle_ms"] = JsonNode.FromLong(FiredCycleFloorMs);
                            fixedCount++;
                        }
                        else if (modes["offence"].Double("cycle_ms", 5000.0) > MaxCycleMs)
                        {
                            modes["offence"]["cycle_ms"] = JsonNode.FromLong(MaxCycleMs);
                            fixedCount++;
                        }
                    }
                    if (modes["defence"].IsObject)
                    {
                        if ((modes["defence"].ContainsKey("cycle_ms") && !IsNumeric(modes["defence"]["cycle_ms"])) || modes["defence"].Double("cycle_ms", 4000.0) < AutoCycleFloorMs)
                        {
                            modes["defence"]["cycle_ms"] = JsonNode.FromLong(AutoCycleFloorMs);
                            fixedCount++;
                        }
                        else if (modes["defence"].Double("cycle_ms", 4000.0) > MaxCycleMs)
                        {
                            modes["defence"]["cycle_ms"] = JsonNode.FromLong(MaxCycleMs);
                            fixedCount++;
                        }
                    }
                    if (!modes["offence"].IsObject && !modes["defence"].IsObject)
                    {
                        var offObj = JsonNode.NewObject();
                        offObj["cycle_ms"] = JsonNode.FromLong(FiredCycleFloorMs);
                        modes["offence"] = offObj;
                        fixedCount++;
                    }
                }
            }
            else if (family["spinal"].IsObject)
            {
                var s = family["spinal"];
                if ((s.ContainsKey("cycle_ms") && !IsNumeric(s["cycle_ms"])) || s.Double("cycle_ms", 6000.0) < FiredCycleFloorMs) { s["cycle_ms"] = JsonNode.FromLong(FiredCycleFloorMs); fixedCount++; }
                else if (s.Double("cycle_ms", 6000.0) > MaxCycleMs) { s["cycle_ms"] = JsonNode.FromLong(MaxCycleMs); fixedCount++; }
                if ((s.ContainsKey("muzzle_mps") && !IsNumeric(s["muzzle_mps"])) || s.Double("muzzle_mps", 20000.0) < 5000.0) { s["muzzle_mps"] = JsonNode.FromLong(5000L); fixedCount++; }
                else if (s.Double("muzzle_mps", 20000.0) > MaxSpinalMuzzleMps) { s["muzzle_mps"] = JsonNode.FromLong(MaxSpinalMuzzleMps); fixedCount++; }
                if ((s.ContainsKey("max_range_m") && !IsNumeric(s["max_range_m"])) || s.Double("max_range_m", 250000.0) < 1.0) { s["max_range_m"] = JsonNode.FromLong(1000L); fixedCount++; }
                else if (s.Double("max_range_m", 250000.0) > MaxRangeM) { s["max_range_m"] = JsonNode.FromLong(MaxRangeM); fixedCount++; }
                if ((s.ContainsKey("round_damage") && !IsNumeric(s["round_damage"])) || s.Double("round_damage", 145.0) <= 0.0) { s["round_damage"] = JsonNode.FromLong(145L); fixedCount++; }
                else if (s.Double("round_damage", 145.0) > MaxDamage) { s["round_damage"] = JsonNode.FromLong(MaxDamage); fixedCount++; }
                if ((s.ContainsKey("heat_per_shot_permille") && !IsNumeric(s["heat_per_shot_permille"])) || s.Double("heat_per_shot_permille", 220.0) < 0.0) { s["heat_per_shot_permille"] = JsonNode.FromLong(0L); fixedCount++; }
                else if (s.Double("heat_per_shot_permille", 220.0) > MaxHeatPermille) { s["heat_per_shot_permille"] = JsonNode.FromLong(MaxHeatPermille); fixedCount++; }
            }
            else if (family["point_defence"].IsObject)
            {
                var pd = family["point_defence"];
                if ((pd.ContainsKey("envelope_m") && !IsNumeric(pd["envelope_m"])) || pd.Double("envelope_m", 0.0) <= 0.0) { pd["envelope_m"] = JsonNode.FromLong(4000L); fixedCount++; }
                else if (pd.Double("envelope_m", 4000.0) > MaxRangeM) { pd["envelope_m"] = JsonNode.FromLong(MaxRangeM); fixedCount++; }
                if ((pd.ContainsKey("damage_per_burst") && !IsNumeric(pd["damage_per_burst"])) || pd.Double("damage_per_burst", 0.0) <= 0.0) { pd["damage_per_burst"] = JsonNode.FromLong(50L); fixedCount++; }
                else if (pd.Double("damage_per_burst", 50.0) > MaxPdBurstDamage) { pd["damage_per_burst"] = JsonNode.FromLong(MaxPdBurstDamage); fixedCount++; }
                if (pd.ContainsKey("cycle_ms") && (!IsNumeric(pd["cycle_ms"]) || pd.Double("cycle_ms", 500.0) < AutoCycleFloorMs)) { pd["cycle_ms"] = JsonNode.FromLong(AutoCycleFloorMs); fixedCount++; }
                else if (pd.ContainsKey("cycle_ms") && pd.Double("cycle_ms", 500.0) > MaxCycleMs) { pd["cycle_ms"] = JsonNode.FromLong(MaxCycleMs); fixedCount++; }
                if (pd.ContainsKey("burst_rounds") && (!IsNumeric(pd["burst_rounds"]) || pd.Int("burst_rounds", 50) < 1)) { pd["burst_rounds"] = JsonNode.FromLong(1L); fixedCount++; }
                else if (pd.ContainsKey("burst_rounds") && pd.Int("burst_rounds", 50) > MaxBurstRounds) { pd["burst_rounds"] = JsonNode.FromLong(MaxBurstRounds); fixedCount++; }
            }
            return fixedCount > 0 ? next : doc;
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
        // Space Mount Ordnance Pack Readiness Scorecard & 4-Stage Pack Healer (PR 202)
        // =========================================================================

        public const int LaserExtremeHeatRateLimit = 2400;

        public static readonly string[] CanonicalSpaceMountFamilies =
        {
            "tubes",
            "laser",
            "spinal",
            "point_defence",
        };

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
            public string Grade = "F";
            public bool ReadyForRelease;
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioSpaceMountPackHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int RepairedUnknownFamilies;
            public int NormalizedBoundFields;
            public int ClampedThermalLasers;
            public int SynthesizedFamilyMounts;
            public readonly List<string> SynthesizedMountIds = new List<string>();
            public int TotalActions;
            public int ScoreBefore;
            public int ScoreAfter;
            public string GradeBefore = "F";
            public string GradeAfter = "F";
            public string Summary = string.Empty;
        }

        private static string GradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        private static string InferPresetForUnknownMount(string entryId, string label)
        {
            string hay = $"{entryId} {label}".ToLowerInvariant();
            if (hay.IndexOf("laser", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("beam", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("turret", StringComparison.Ordinal) >= 0)
                return "turret_laser";
            if (hay.IndexOf("tube", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("torp", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("missile", StringComparison.Ordinal) >= 0)
                return "twin_tubes";
            if (hay.IndexOf("spinal", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("rail", StringComparison.Ordinal) >= 0 ||
                hay.IndexOf("coil", StringComparison.Ordinal) >= 0)
                return "spinal_gun";
            return "rotary_pd";
        }

        private static void CanonicalEntryAndPresetForFamily(string fam, out string baseId, out string presetId)
        {
            if (fam == "tubes") { baseId = "tacsim.space_mount.twin_tubes"; presetId = "twin_tubes"; return; }
            if (fam == "laser") { baseId = "tacsim.space_mount.turret_laser"; presetId = "turret_laser"; return; }
            if (fam == "spinal") { baseId = "tacsim.space_mount.spinal_gun"; presetId = "spinal_gun"; return; }
            baseId = "tacsim.space_mount.rotary_pd";
            presetId = "rotary_pd";
        }

        private static JsonNode BuildPresetDef(string presetId)
        {
            var dummy = JsonNode.NewObject();
            var entries = JsonNode.NewObject();
            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("space_mount");
            entry["def"] = JsonNode.NewObject();
            entries["_tmp"] = entry;
            dummy["entries"] = entries;
            var applied = ApplySpaceMountPreset(dummy, "_tmp", presetId);
            return applied["entries"]["_tmp"]["def"].Clone();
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

            if (rep.TubesCount == 0) rep.MissingFamilies.Add("tubes");
            if (rep.LaserCount == 0) rep.MissingFamilies.Add("laser");
            if (rep.SpinalCount == 0) rep.MissingFamilies.Add("spinal");
            if (rep.PointDefenceCount == 0) rep.MissingFamilies.Add("point_defence");
            rep.TotalWarnings += rep.MissingFamilies.Count;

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
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = rep.MountCount > 0 && rep.TotalErrors == 0 && rep.TotalWarnings == 0 && rep.ReadinessScore >= 90;
            rep.AutoFixableCount = rep.IsSpaceMountPack ? (rep.TotalErrors + rep.TotalWarnings) : 0;

            if (rep.MountCount == 0)
                rep.NextPriorityAction = "Synthesize the 4 canonical Doc 49 space mount families (tubes, laser, spinal, point_defence).";
            else if (rep.UnknownFamilyMountIds.Count > 0)
                rep.NextPriorityAction = $"Repair {rep.UnknownFamilyMountIds.Count} space mount(s) with unrecognized family blocks.";
            else if (rep.TotalErrors > 0)
                rep.NextPriorityAction = $"Normalize {rep.TotalErrors} Doc 49 space mount loader-bound violation(s).";
            else if (rep.OverheatingLaserIds.Count > 0)
                rep.NextPriorityAction = $"Clamp thermal load on {rep.OverheatingLaserIds.Count} overheating laser mount(s) to <= 2,400 permille/min.";
            else if (rep.MissingFamilies.Count > 0)
                rep.NextPriorityAction = $"Synthesize {rep.MissingFamilies.Count} missing ordnance family(s): {string.Join(", ", rep.MissingFamilies)}.";
            else if (rep.TotalWarnings > 0)
                rep.NextPriorityAction = $"Resolve {rep.TotalWarnings} remaining space mount warning(s) (torpedo delta-v or spinal velocity).";
            else
                rep.NextPriorityAction = $"All {rep.MountCount} space mount(s) across 4 families pass Doc 49 ballistics, thermal, and loader checks.";

            return rep;
        }

        public static StudioSpaceMountPackHealResult HealPack(JsonNode doc)
        {
            var before = AnalyzePackReadiness(doc);
            if (doc == null || !doc.IsObject)
            {
                return new StudioSpaceMountPackHealResult
                {
                    Doc = doc,
                    Changed = false,
                    ScoreBefore = before.ReadinessScore,
                    ScoreAfter = before.ReadinessScore,
                    GradeBefore = before.Grade,
                    GradeAfter = before.Grade,
                    Summary = "No space-mount document available to heal.",
                };
            }

            var workingDoc = doc.Clone();
            if (!workingDoc["entries"].IsObject) workingDoc["entries"] = JsonNode.NewObject();
            var entriesObj = workingDoc["entries"].AsObject();

            var existingMountIds = new List<string>();
            foreach (var kv in entriesObj)
            {
                if (kv.Value != null && kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "space_mount")
                    existingMountIds.Add(kv.Key);
            }
            existingMountIds.Sort(StringComparer.Ordinal);

            int repairedUnknownFamilies = 0;
            int normalizedBoundFields = 0;
            int clampedThermalLasers = 0;
            int synthesizedFamilyMounts = 0;
            var synthesizedMountIds = new List<string>();

            // Stage 1: Repair unrecognized/missing family blocks
            for (int i = 0; i < existingMountIds.Count; i++)
            {
                string id = existingMountIds[i];
                var entry = workingDoc["entries"][id];
                var def = entry["def"];
                if (Analyze(def).FamilyKind != "unknown") continue;

                string label = def != null && def.IsObject ? def.Str("label", string.Empty).Trim() : string.Empty;
                string note = def != null && def.IsObject ? def.Str("note", string.Empty) : string.Empty;
                string presetId = InferPresetForUnknownMount(id, label);
                var rebuilt = BuildPresetDef(presetId);
                if (!string.IsNullOrEmpty(label)) rebuilt["label"] = JsonNode.FromString(label);
                if (!string.IsNullOrEmpty(note)) rebuilt["note"] = JsonNode.FromString(note);
                entry["def"] = rebuilt;
                repairedUnknownFamilies++;
            }

            // Stage 2: Normalize Doc 49 loader bounds on every existing space_mount
            for (int i = 0; i < existingMountIds.Count; i++)
            {
                string id = existingMountIds[i];
                workingDoc = NormalizeBounds(workingDoc, id, out int fixedCount);
                normalizedBoundFields += fixedCount;
            }

            // Stage 3: Clamp laser heat_per_shot_permille when EXTREME_HEAT_RATE (> 2,400/min)
            for (int i = 0; i < existingMountIds.Count; i++)
            {
                string id = existingMountIds[i];
                var def = workingDoc["entries"][id]["def"];
                var rep = Analyze(def);
                if (rep.FamilyKind != "laser" || rep.HeatPerMinPermille <= LaserExtremeHeatRateLimit) continue;
                var l = def["family"]["laser"];
                var modes = l["modes"];
                bool hasOff = modes.IsObject && modes["offence"].IsObject;
                bool hasDef = modes.IsObject && modes["defence"].IsObject;
                double offCycle = Math.Max(100.0, hasOff ? modes["offence"].Double("cycle_ms", 5000.0) : 5000.0);
                double defCycle = Math.Max(100.0, hasDef ? modes["defence"].Double("cycle_ms", 4000.0) : 4000.0);
                double fastest = hasOff && hasDef ? Math.Min(offCycle, defCycle) : (hasDef ? defCycle : offCycle);
                long maxSafeHeat = Math.Max(0L, Math.Min((long)MaxHeatPermille, (long)Math.Floor((LaserExtremeHeatRateLimit * fastest) / 60000.0)));
                l["heat_per_shot_permille"] = JsonNode.FromLong(maxSafeHeat);
                clampedThermalLasers++;
            }

            // Stage 4: Synthesize missing canonical ordnance families
            var entriesAfterBounds = workingDoc["entries"].AsObject();
            var presentFamilies = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in entriesAfterBounds)
            {
                if (kv.Value == null || !kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "space_mount") continue;
                string fam = Analyze(kv.Value["def"]).FamilyKind;
                if (fam != "unknown") presentFamilies.Add(fam);
            }
            if (before.IsSpaceMountPack)
            {
                for (int i = 0; i < CanonicalSpaceMountFamilies.Length; i++)
                {
                    string fam = CanonicalSpaceMountFamilies[i];
                    if (presentFamilies.Contains(fam)) continue;
                    CanonicalEntryAndPresetForFamily(fam, out string baseId, out string presetId);
                    string newId = baseId;
                    int suffix = 2;
                    while (entriesAfterBounds.ContainsKey(newId))
                    {
                        newId = $"{baseId}_{suffix}";
                        suffix++;
                    }
                    var newEntry = JsonNode.NewObject();
                    newEntry["kind"] = JsonNode.FromString("space_mount");
                    newEntry["def"] = BuildPresetDef(presetId);
                    workingDoc["entries"][newId] = newEntry;
                    presentFamilies.Add(fam);
                    synthesizedMountIds.Add(newId);
                    synthesizedFamilyMounts++;
                }
            }
            synthesizedMountIds.Sort(StringComparer.Ordinal);

            int totalActions = repairedUnknownFamilies + normalizedBoundFields + clampedThermalLasers + synthesizedFamilyMounts;
            bool changed = totalActions > 0;
            var outDoc = changed ? workingDoc : doc;
            var after = AnalyzePackReadiness(outDoc);
            string summary = changed
                ? $"Healed space mount ordnance pack ({totalActions} action(s): {repairedUnknownFamilies} family repair(s), {normalizedBoundFields} bound fix(es), {clampedThermalLasers} laser thermal clamp(s), {synthesizedFamilyMounts} synthesized family mount(s); {before.ReadinessScore}% {before.Grade} -> {after.ReadinessScore}% {after.Grade})."
                : $"Space mount ordnance pack already clean ({after.ReadinessScore}% Grade {after.Grade}).";

            var res = new StudioSpaceMountPackHealResult
            {
                Doc = outDoc,
                Changed = changed,
                RepairedUnknownFamilies = repairedUnknownFamilies,
                NormalizedBoundFields = normalizedBoundFields,
                ClampedThermalLasers = clampedThermalLasers,
                SynthesizedFamilyMounts = synthesizedFamilyMounts,
                TotalActions = totalActions,
                ScoreBefore = before.ReadinessScore,
                ScoreAfter = after.ReadinessScore,
                GradeBefore = before.Grade,
                GradeAfter = after.Grade,
                Summary = summary,
            };
            res.SynthesizedMountIds.AddRange(synthesizedMountIds);
            return res;
        }
    }
}
