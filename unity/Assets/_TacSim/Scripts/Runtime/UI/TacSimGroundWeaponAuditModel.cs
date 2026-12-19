// Ground Weapon Ballistics, Thermal Cadence & Loader-Bound Auditor (doc 16 s3.5, doc 49 CC.2/CC.3, doc 48e G13).
// Mirrors crates/tacsim/src/definitions/weapon.rs loader checks and Web ground-weapon-audit.ts.
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioGroundWeaponFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioGroundWeaponAuditReport
    {
        public string Delivery = "direct";
        public long CycleMs;
        public double EngagedPulsesPerCycle;
        public int BurstRounds;
        public double PullsPerMinute;
        public double RoundsPerMinute;
        public double MuzzleSpeedMps;
        public int MaxRangeM;
        public int ArenaDiagonalPct;
        public double? FlightTime600mS;
        public double? FlightTimeMaxS;
        public int HeatPerShot;
        public int HeatPerPull;
        public int HeatPerMinute;
        public int? ShotsToLockout;
        public bool ThermalSustainable;
        public int? StandardLoadRounds;
        public double? SustainedFireMin;
        public int ErrorCount;
        public int WarningCount;
        public int HealthScore = 100;
        public readonly List<StudioGroundWeaponFinding> Findings = new List<StudioGroundWeaponFinding>();
    }

    public static class TacSimGroundWeaponAuditModel
    {
        public const long CycleFloorMs = 5_000L;
        public const long MaxCycleMs = 3_600_000L;
        public const long MaxRangeCm = 10_000_000L;
        public const int MaxBands = 8;
        public const int MaxDispersionMrad = 10_000;
        public const int MaxBurstRounds = 1_000;
        public const long MaxMuzzleSpeedCms = 3_000_000_000L;
        public const int MaxHeatPerShot = 100_000;
        public const int StandardHeatCeiling = 60;
        public const int StandardDissipationPerMin = 120;
        public const double ProvingGroundDiagonalM = 2_560.0;

        private static readonly Dictionary<string, int> StandardAmmoLoads = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["tacsim.ammunition.he_105"] = 24,
            ["tacsim.ammunition.ap_30"] = 120,
            ["tacsim.ammunition.ball_762"] = 600,
            ["tacsim.ammunition.laser_charge"] = 500,
            ["tacsim.ammunition.missile_round"] = 4,
        };

        private static bool IsNumeric(JsonNode node)
        {
            return node != null && (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float);
        }

        public static StudioGroundWeaponAuditReport Analyze(JsonNode def)
        {
            var rep = new StudioGroundWeaponAuditReport();
            if (def == null || !def.IsObject) return rep;

            bool hasExplicitDelivery = def.ContainsKey("delivery");
            string rawDelivery = def["delivery"].Kind == JsonKind.String ? def["delivery"].AsString().Trim() : string.Empty;
            string delivery = rawDelivery == "beam" ? "beam" : "direct";
            long cycleMs = def.Long("cycle_ms", 0L);
            int burstRounds = def.Int("burst_rounds", 0);
            long muzzleCms = def.Long("muzzle_speed_cms", 0L);
            int heatPerShot = def.Int("heat_per_shot", 0);
            string ammo = def.Str("ammunition", string.Empty).Trim();
            bool autoDef = def["automatic_defence"].Kind == JsonKind.Bool && def["automatic_defence"].AsBool();
            var rawBands = def["bands"].AsArray();

            rep.Delivery = delivery;
            rep.CycleMs = cycleMs;

            if (hasExplicitDelivery && rawDelivery != "direct" && rawDelivery != "beam")
                AddFinding(rep, "error", "INVALID_DELIVERY_KIND", $"delivery ({def.Str("delivery", string.Empty)}) must be \"direct\" or \"beam\".");

            if (cycleMs < CycleFloorMs || cycleMs > MaxCycleMs)
                AddFinding(rep, "error", "CYCLE_BELOW_CC2_FLOOR", $"cycle_ms ({cycleMs} ms) must be within {CycleFloorMs}..{MaxCycleMs} ms.");
            if (autoDef)
                AddFinding(rep, "error", "AUTOMATIC_DEFENCE_REFUSED", "automatic_defence is refused on ground mounts (Doc 48e G13).");
            if (delivery == "beam" && ((def.ContainsKey("muzzle_speed_cms") && !IsNumeric(def["muzzle_speed_cms"])) || muzzleCms != 0L))
                AddFinding(rep, "error", "BEAM_NONZERO_MUZZLE", $"beam weapons require muzzle_speed_cms = 0 (found {muzzleCms}).");
            if (delivery == "direct" && (muzzleCms <= 0L || muzzleCms > MaxMuzzleSpeedCms))
                AddFinding(rep, "error", "DIRECT_INVALID_MUZZLE", $"direct weapons require muzzle_speed_cms in 1..{MaxMuzzleSpeedCms}.");
            if (burstRounds < 1 || burstRounds > MaxBurstRounds)
                AddFinding(rep, "error", "INVALID_BURST_ROUNDS", $"burst_rounds ({burstRounds}) must be in 1..{MaxBurstRounds}.");
            if ((def.ContainsKey("heat_per_shot") && !IsNumeric(def["heat_per_shot"])) || heatPerShot < 0 || heatPerShot > MaxHeatPerShot)
                AddFinding(rep, "error", "EXCESSIVE_HEAT_PER_SHOT", $"heat_per_shot ({heatPerShot}) must be in 0..{MaxHeatPerShot}.");
            if (string.IsNullOrEmpty(ammo))
                AddFinding(rep, "error", "MISSING_AMMUNITION_ID", "Weapon definition must reference an ammunition entry id.");

            long maxRangeCm = 0L;
            if (rawBands == null || rawBands.Count == 0 || rawBands.Count > MaxBands)
            {
                AddFinding(rep, "error", "INVALID_BAND_COUNT", $"Weapon must declare 1..{MaxBands} range bands.");
            }
            else
            {
                long prevCm = 0L;
                bool ascendingBroken = false;
                bool dispersionBroken = false;
                for (int i = 0; i < rawBands.Count; i++)
                {
                    var b = rawBands[i];
                    long rCm = b.Long("max_range_cm", 0L);
                    int disp = b.Int("dispersion_mrad", 0);
                    if (rCm > maxRangeCm) maxRangeCm = rCm;
                    if (rCm <= prevCm || rCm > MaxRangeCm) ascendingBroken = true;
                    if (disp < 1 || disp > MaxDispersionMrad) dispersionBroken = true;
                    prevCm = rCm;
                }
                if (ascendingBroken)
                    AddFinding(rep, "error", "BANDS_NOT_ASCENDING", $"Range bands must strictly ascend and stay <= {MaxRangeCm} cm.");
                if (dispersionBroken)
                    AddFinding(rep, "error", "INVALID_BAND_DISPERSION", $"Range band dispersion_mrad must be in 1..{MaxDispersionMrad}.");
            }

            long safeCycle = cycleMs > 0L ? cycleMs : CycleFloorMs;
            int safeBurst = burstRounds > 0 ? burstRounds : 1;
            int safeHeat = Math.Max(0, heatPerShot);

            rep.EngagedPulsesPerCycle = Math.Round(safeCycle / 500.0, 1, MidpointRounding.AwayFromZero);
            rep.BurstRounds = safeBurst;
            rep.PullsPerMinute = Math.Round(60_000.0 / safeCycle, 1, MidpointRounding.AwayFromZero);
            rep.RoundsPerMinute = Math.Round(rep.PullsPerMinute * safeBurst, 1, MidpointRounding.AwayFromZero);
            rep.MuzzleSpeedMps = Math.Round(Math.Max(0L, muzzleCms) / 100.0, 1, MidpointRounding.AwayFromZero);
            rep.MaxRangeM = (int)Math.Round(maxRangeCm / 100.0, MidpointRounding.AwayFromZero);
            rep.ArenaDiagonalPct = Math.Min(999, (int)Math.Round(rep.MaxRangeM * 100.0 / ProvingGroundDiagonalM, MidpointRounding.AwayFromZero));
            rep.FlightTime600mS = delivery == "beam"
                ? (double?)0.0
                : (muzzleCms > 0L ? (double?)Math.Round(60_000.0 / muzzleCms, 2, MidpointRounding.AwayFromZero) : null);
            rep.FlightTimeMaxS = delivery == "beam"
                ? (double?)0.0
                : (muzzleCms > 0L && maxRangeCm > 0L ? (double?)Math.Round((double)maxRangeCm / muzzleCms, 2, MidpointRounding.AwayFromZero) : null);

            rep.HeatPerShot = safeHeat;
            rep.HeatPerPull = safeHeat * safeBurst;
            rep.HeatPerMinute = (int)Math.Round(rep.HeatPerPull * (60_000.0 / safeCycle), MidpointRounding.AwayFromZero);
            rep.ShotsToLockout = rep.HeatPerPull > 0 ? (int?)(StandardHeatCeiling / rep.HeatPerPull) : null;
            rep.ThermalSustainable = rep.HeatPerMinute <= StandardDissipationPerMin;

            if (rep.HeatPerPull > StandardHeatCeiling)
                AddFinding(rep, "warning", "SINGLE_PULL_OVERHEAT", $"Single pull adds {rep.HeatPerPull} heat, exceeding the {StandardHeatCeiling} ceiling.");

            if (StandardAmmoLoads.TryGetValue(ammo, out int stdLoad))
            {
                rep.StandardLoadRounds = stdLoad;
                rep.SustainedFireMin = Math.Round(((double)stdLoad / safeBurst) * (safeCycle / 60_000.0), 1, MidpointRounding.AwayFromZero);
            }

            rep.HealthScore = Math.Max(0, 100 - rep.ErrorCount * 18 - rep.WarningCount * 8);
            return rep;
        }

        public static JsonNode NormalizeBounds(JsonNode doc, string entryId, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject || string.IsNullOrEmpty(entryId)) return doc;
            var cloned = doc.Clone();
            var entry = cloned["entries"][entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "weapon" || !entry["def"].IsObject) return doc;
            var def = entry["def"];
            var defObj = def.AsObject();
            if (defObj == null) return doc;

            bool hasExplicitDelivery = def.ContainsKey("delivery");
            string rawDelivery = def["delivery"].Kind == JsonKind.String ? def["delivery"].AsString().Trim() : string.Empty;
            if (hasExplicitDelivery && rawDelivery != "direct" && rawDelivery != "beam")
            {
                defObj["delivery"] = JsonNode.FromString("direct");
                fixedCount++;
            }
            string delivery = rawDelivery == "beam" ? "beam" : "direct";

            if (string.IsNullOrWhiteSpace(def.Str("ammunition", string.Empty)))
            {
                defObj["ammunition"] = JsonNode.FromString(
                    delivery == "beam" ? "tacsim.ammunition.laser_charge" : "tacsim.ammunition.he_105");
                fixedCount++;
            }

            long cycleMs = def.Long("cycle_ms", 0L);
            if (cycleMs < CycleFloorMs || cycleMs > MaxCycleMs)
            {
                long clamped = Math.Min(MaxCycleMs, Math.Max(CycleFloorMs, cycleMs));
                defObj["cycle_ms"] = JsonNode.FromLong(clamped);
                fixedCount++;
            }

            if (def["automatic_defence"].Kind == JsonKind.Bool && def["automatic_defence"].AsBool())
            {
                defObj.Remove("automatic_defence");
                fixedCount++;
            }

            long muzzle = def.Long("muzzle_speed_cms", 0L);
            if (delivery == "beam" && ((def.ContainsKey("muzzle_speed_cms") && !IsNumeric(def["muzzle_speed_cms"])) || muzzle != 0L))
            {
                defObj["muzzle_speed_cms"] = JsonNode.FromLong(0L);
                fixedCount++;
            }
            else if (delivery == "direct" && (muzzle <= 0L || muzzle > MaxMuzzleSpeedCms))
            {
                long nextMuzzle = muzzle > MaxMuzzleSpeedCms ? MaxMuzzleSpeedCms : 100_000L;
                defObj["muzzle_speed_cms"] = JsonNode.FromLong(nextMuzzle);
                fixedCount++;
            }

            int burst = def.Int("burst_rounds", 0);
            if (burst < 1 || burst > MaxBurstRounds)
            {
                defObj["burst_rounds"] = JsonNode.FromLong(Math.Min(MaxBurstRounds, Math.Max(1, burst)));
                fixedCount++;
            }

            int heat = def.Int("heat_per_shot", 0);
            if ((def.ContainsKey("heat_per_shot") && !IsNumeric(def["heat_per_shot"])) || heat < 0 || heat > MaxHeatPerShot)
            {
                defObj["heat_per_shot"] = JsonNode.FromLong(Math.Min(MaxHeatPerShot, Math.Max(0, heat)));
                fixedCount++;
            }

            var rawBands = def["bands"].AsArray();
            if (rawBands == null || rawBands.Count == 0)
            {
                var arr = JsonNode.NewArray();
                var b = JsonNode.NewObject();
                b.AsObject()["max_range_cm"] = JsonNode.FromLong(100_000L);
                b.AsObject()["dispersion_mrad"] = JsonNode.FromLong(4L);
                arr.AsArray().Add(b);
                defObj["bands"] = arr;
                fixedCount++;
            }
            else
            {
                int count = Math.Min(MaxBands, rawBands.Count);
                var parsed = new List<(long rangeCm, int disp)>(count);
                for (int i = 0; i < count; i++)
                {
                    var b = rawBands[i];
                    long r = Math.Max(1_000L, Math.Min(MaxRangeCm, b.Long("max_range_cm", 100_000L)));
                    int d = Math.Max(1, Math.Min(MaxDispersionMrad, b.Int("dispersion_mrad", 4)));
                    parsed.Add((r, d));
                }
                parsed.Sort((a, b) => a.rangeCm.CompareTo(b.rangeCm));
                long prev = 0L;
                for (int i = 0; i < parsed.Count; i++)
                {
                    var item = parsed[i];
                    if (item.rangeCm <= prev)
                        item.rangeCm = prev + 10_000L;
                    prev = item.rangeCm;
                    parsed[i] = item;
                }
                if (parsed.Count > 0 && parsed[parsed.Count - 1].rangeCm > MaxRangeCm)
                {
                    var last = parsed[parsed.Count - 1];
                    last.rangeCm = MaxRangeCm;
                    parsed[parsed.Count - 1] = last;
                    for (int i = parsed.Count - 2; i >= 0; i--)
                    {
                        long nextRange = parsed[i + 1].rangeCm;
                        var item = parsed[i];
                        if (item.rangeCm >= nextRange)
                        {
                            long stepped = Math.Max(100L + i, nextRange - 10_000L);
                            item.rangeCm = stepped < nextRange ? stepped : Math.Max(1L, nextRange - 1L);
                            parsed[i] = item;
                        }
                    }
                }
                bool changed = rawBands.Count > MaxBands;
                if (!changed)
                {
                    for (int i = 0; i < parsed.Count; i++)
                    {
                        if (rawBands[i].Long("max_range_cm", -1L) != parsed[i].rangeCm ||
                            rawBands[i].Int("dispersion_mrad", -1) != parsed[i].disp)
                        {
                            changed = true;
                            break;
                        }
                    }
                }
                if (changed)
                {
                    var arr = JsonNode.NewArray();
                    for (int i = 0; i < parsed.Count; i++)
                    {
                        var b = JsonNode.NewObject();
                        b.AsObject()["max_range_cm"] = JsonNode.FromLong(parsed[i].rangeCm);
                        b.AsObject()["dispersion_mrad"] = JsonNode.FromLong(parsed[i].disp);
                        arr.AsArray().Add(b);
                    }
                    defObj["bands"] = arr;
                    fixedCount++;
                }
            }

            return fixedCount > 0 ? cloned : doc;
        }

        private static void AddFinding(StudioGroundWeaponAuditReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioGroundWeaponFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }
    }
}
