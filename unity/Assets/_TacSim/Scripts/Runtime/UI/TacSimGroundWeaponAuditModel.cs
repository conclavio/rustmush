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

        // =========================================================================
        // Ground Weapon Pack Arsenal Readiness Scorecard & 1-Click Full Compliance
        // Healer (Engine #82 / Milestone PR 200)
        // =========================================================================

        public sealed class StudioGroundWeaponPackEntrySummary
        {
            public string EntryId = string.Empty;
            public string Label = string.Empty;
            public string Delivery = "direct";
            public string Ammunition = string.Empty;
            public bool AmmoKnown = true;
            public int MaxRangeM;
            public int HeatPerPull;
            public bool ThermalSustainable;
            public int ErrorCount;
            public int WarningCount;
            public int HealthScore = 100;
        }

        public sealed class StudioGroundWeaponPackReadinessReport
        {
            public bool IsWeaponPack;
            public int WeaponCount;
            public int DirectCount;
            public int BeamCount;
            public int SustainableCount;
            public int MaxArsenalRangeM;
            public int WeaponErrorCount;
            public int WeaponWarningCount;
            public readonly List<string> UnknownAmmoWeaponIds = new List<string>();
            public readonly List<string> MissingAmmoPackRequires = new List<string>();
            public readonly List<string> OverheatingWeaponIds = new List<string>();
            public readonly List<StudioGroundWeaponPackEntrySummary> Entries = new List<StudioGroundWeaponPackEntrySummary>();
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease;
            public string NextPriorityAction = "No weapon entries in document";
        }

        public sealed class StudioGroundWeaponPackHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int TotalFixes;
            public int BoundsFixed;
            public int OverheatClamped;
            public int AmmoRefsRepaired;
            public readonly List<string> AmmoRequiresAdded = new List<string>();
            public int BeforeScore;
            public int AfterScore;
            public string Summary = string.Empty;
        }

        private static readonly Dictionary<string, string> CanonicalAmmoPackById = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tacsim.ammunition.he_105"] = "tacsim.pack.he_105",
            ["tacsim.ammunition.ap_30"] = "tacsim.pack.ap_30",
            ["tacsim.ammunition.ball_762"] = "tacsim.pack.ball_762",
            ["tacsim.ammunition.laser_charge"] = "tacsim.pack.laser_charge",
            ["tacsim.ammunition.missile_round"] = "tacsim.pack.missile_round",
        };

        private static string GradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 65) return "C";
            if (score >= 50) return "D";
            return "F";
        }

        private static string InferCanonicalAmmoId(string entryId, string delivery)
        {
            if (string.Equals(delivery, "beam", StringComparison.Ordinal))
                return "tacsim.ammunition.laser_charge";
            string low = (entryId ?? string.Empty).ToLowerInvariant();
            if (low.Contains("missile") || low.Contains("rocket")) return "tacsim.ammunition.missile_round";
            if (low.Contains("autocannon") || low.Contains("30")) return "tacsim.ammunition.ap_30";
            if (low.Contains("mg") || low.Contains("coax") || low.Contains("762")) return "tacsim.ammunition.ball_762";
            return "tacsim.ammunition.he_105";
        }

        public static StudioGroundWeaponPackReadinessReport AnalyzePackReadiness(
            JsonNode doc,
            IReadOnlyList<string> knownAmmoIds = null)
        {
            var rep = new StudioGroundWeaponPackReadinessReport();
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return rep;

            var entriesObj = doc["entries"].AsObject();
            var inlineAmmoIds = new HashSet<string>(StringComparer.Ordinal);
            var weaponIds = new List<string>();
            foreach (var kv in entriesObj)
            {
                if (!kv.Value.IsObject) continue;
                string k = kv.Value.Str("kind", string.Empty);
                if (k == "ammunition") inlineAmmoIds.Add(kv.Key);
                else if (k == "weapon") weaponIds.Add(kv.Key);
            }
            weaponIds.Sort(StringComparer.Ordinal);

            var validAmmo = new HashSet<string>(CanonicalAmmoPackById.Keys, StringComparer.Ordinal);
            foreach (string ia in inlineAmmoIds) validAmmo.Add(ia);
            if (knownAmmoIds != null)
            {
                for (int i = 0; i < knownAmmoIds.Count; i++)
                {
                    string clean = (knownAmmoIds[i] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(clean)) validAmmo.Add(clean);
                }
            }

            bool hasManifest = doc["manifest"].IsObject;
            var declaredReqIds = new HashSet<string>(StringComparer.Ordinal);
            if (hasManifest && doc["manifest"]["requires"].IsArray)
            {
                var reqArr = doc["manifest"]["requires"].AsArray();
                for (int i = 0; i < reqArr.Count; i++)
                {
                    if (!reqArr[i].IsObject) continue;
                    string rid = reqArr[i].Str("id", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(rid)) declaredReqIds.Add(rid);
                }
            }

            var missingReqSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < weaponIds.Count; i++)
            {
                string eid = weaponIds[i];
                var def = entriesObj[eid]["def"];
                var audit = Analyze(def);
                string label = def.IsObject ? def.Str("label", eid) : eid;
                string ammo = def.IsObject ? def.Str("ammunition", string.Empty).Trim() : string.Empty;
                bool ammoKnown = string.IsNullOrEmpty(ammo) || validAmmo.Contains(ammo);

                if (audit.Delivery == "beam") rep.BeamCount++;
                else rep.DirectCount++;
                if (audit.ThermalSustainable) rep.SustainableCount++;
                if (audit.MaxRangeM > rep.MaxArsenalRangeM) rep.MaxArsenalRangeM = audit.MaxRangeM;
                rep.WeaponErrorCount += audit.ErrorCount;
                rep.WeaponWarningCount += audit.WarningCount;

                if (!string.IsNullOrEmpty(ammo) && !ammoKnown)
                {
                    rep.UnknownAmmoWeaponIds.Add(eid);
                }
                else if (hasManifest && !string.IsNullOrEmpty(ammo) && !inlineAmmoIds.Contains(ammo))
                {
                    if (CanonicalAmmoPackById.TryGetValue(ammo, out string reqPack) && !declaredReqIds.Contains(reqPack))
                        missingReqSet.Add(reqPack);
                }
                if (audit.Findings.Exists(f => f.Code == "SINGLE_PULL_OVERHEAT"))
                    rep.OverheatingWeaponIds.Add(eid);

                rep.Entries.Add(new StudioGroundWeaponPackEntrySummary
                {
                    EntryId = eid,
                    Label = label,
                    Delivery = audit.Delivery,
                    Ammunition = ammo,
                    AmmoKnown = ammoKnown,
                    MaxRangeM = audit.MaxRangeM,
                    HeatPerPull = audit.HeatPerPull,
                    ThermalSustainable = audit.ThermalSustainable,
                    ErrorCount = audit.ErrorCount,
                    WarningCount = audit.WarningCount,
                    HealthScore = audit.HealthScore,
                });
            }

            foreach (string mp in missingReqSet) rep.MissingAmmoPackRequires.Add(mp);
            rep.MissingAmmoPackRequires.Sort(StringComparer.Ordinal);

            rep.WeaponCount = weaponIds.Count;
            rep.IsWeaponPack = weaponIds.Count > 0;
            rep.AutoFixableCount = rep.WeaponErrorCount
                + rep.OverheatingWeaponIds.Count
                + rep.UnknownAmmoWeaponIds.Count
                + rep.MissingAmmoPackRequires.Count;

            int rawScore = 100
                - rep.WeaponErrorCount * 15
                - rep.WeaponWarningCount * 6
                - rep.UnknownAmmoWeaponIds.Count * 12
                - rep.MissingAmmoPackRequires.Count * 8;
            rep.ReadinessScore = Math.Max(0, Math.Min(100, rawScore));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = rep.IsWeaponPack
                && rep.WeaponErrorCount == 0
                && rep.UnknownAmmoWeaponIds.Count == 0
                && rep.MissingAmmoPackRequires.Count == 0
                && rep.OverheatingWeaponIds.Count == 0
                && rep.ReadinessScore >= 80;

            if (!rep.IsWeaponPack)
                rep.NextPriorityAction = "No weapon entries in document";
            else if (rep.AutoFixableCount > 0)
                rep.NextPriorityAction = $"Heal {rep.AutoFixableCount} ground weapon arsenal issue(s) in 1 click";
            else
                rep.NextPriorityAction = "Ground weapon arsenal compliance checks passed";

            return rep;
        }

        public static StudioGroundWeaponPackHealResult HealPack(
            JsonNode doc,
            IReadOnlyList<string> knownAmmoIds = null)
        {
            var before = AnalyzePackReadiness(doc, knownAmmoIds);
            int beforeScore = before.ReadinessScore;
            if (!before.IsWeaponPack || doc == null || !doc.IsObject)
            {
                return new StudioGroundWeaponPackHealResult
                {
                    Doc = doc,
                    Changed = false,
                    BeforeScore = beforeScore,
                    AfterScore = beforeScore,
                    Summary = "No ground weapon entries to heal."
                };
            }

            var working = doc.Clone();
            var entriesObj = working["entries"].AsObject();
            var inlineAmmoIds = new HashSet<string>(StringComparer.Ordinal);
            var weaponIds = new List<string>();
            foreach (var kv in entriesObj)
            {
                if (!kv.Value.IsObject) continue;
                string k = kv.Value.Str("kind", string.Empty);
                if (k == "ammunition") inlineAmmoIds.Add(kv.Key);
                else if (k == "weapon") weaponIds.Add(kv.Key);
            }
            weaponIds.Sort(StringComparer.Ordinal);

            var validAmmo = new HashSet<string>(CanonicalAmmoPackById.Keys, StringComparer.Ordinal);
            foreach (string ia in inlineAmmoIds) validAmmo.Add(ia);
            if (knownAmmoIds != null)
            {
                for (int i = 0; i < knownAmmoIds.Count; i++)
                {
                    string clean = (knownAmmoIds[i] ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(clean)) validAmmo.Add(clean);
                }
            }

            int boundsFixed = 0;
            int overheatClamped = 0;
            int ammoRefsRepaired = 0;
            var res = new StudioGroundWeaponPackHealResult { BeforeScore = beforeScore };

            // Stage 1: Normalize Doc 49 loader bounds on every weapon entry
            for (int i = 0; i < weaponIds.Count; i++)
            {
                var norm = NormalizeBounds(working, weaponIds[i], out int fc);
                if (fc > 0)
                {
                    working = norm;
                    boundsFixed += fc;
                }
            }

            var nextEntries = working["entries"].AsObject();

            // Stage 2 & 3: Clamp single-pull overheat & repair unknown ammunition refs
            for (int i = 0; i < weaponIds.Count; i++)
            {
                string eid = weaponIds[i];
                var def = nextEntries[eid]["def"];
                if (!def.IsObject) continue;
                string delivery = def.Str("delivery", string.Empty).Trim() == "beam" ? "beam" : "direct";
                int burst = Math.Max(1, def.Int("burst_rounds", 1));
                int heat = Math.Max(0, def.Int("heat_per_shot", 0));
                if (heat * burst > StandardHeatCeiling)
                {
                    def["heat_per_shot"] = JsonNode.FromLong(StandardHeatCeiling / burst);
                    overheatClamped++;
                }
                string ammo = def.Str("ammunition", string.Empty).Trim();
                if (string.IsNullOrEmpty(ammo) || !validAmmo.Contains(ammo))
                {
                    def["ammunition"] = JsonNode.FromString(InferCanonicalAmmoId(eid, delivery));
                    ammoRefsRepaired++;
                }
            }

            // Stage 4: Sync missing canonical external ammunition packs into manifest.requires
            if (working["manifest"].IsObject)
            {
                var manifest = working["manifest"];
                var reqArr = manifest["requires"].IsArray ? manifest["requires"].AsArray() : null;
                var existingReqIds = new HashSet<string>(StringComparer.Ordinal);
                if (reqArr != null)
                {
                    for (int i = 0; i < reqArr.Count; i++)
                    {
                        if (!reqArr[i].IsObject) continue;
                        string rid = reqArr[i].Str("id", string.Empty).Trim();
                        if (!string.IsNullOrEmpty(rid)) existingReqIds.Add(rid);
                    }
                }
                var neededSet = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < weaponIds.Count; i++)
                {
                    var def = nextEntries[weaponIds[i]]["def"];
                    if (!def.IsObject) continue;
                    string ammo = def.Str("ammunition", string.Empty).Trim();
                    if (string.IsNullOrEmpty(ammo) || inlineAmmoIds.Contains(ammo)) continue;
                    if (CanonicalAmmoPackById.TryGetValue(ammo, out string reqPack) && !existingReqIds.Contains(reqPack))
                        neededSet.Add(reqPack);
                }
                var neededSorted = new List<string>(neededSet);
                neededSorted.Sort(StringComparer.Ordinal);
                if (neededSorted.Count > 0)
                {
                    if (!manifest["requires"].IsArray) manifest["requires"] = JsonNode.NewArray();
                    var targetArr = manifest["requires"].AsArray();
                    for (int i = 0; i < neededSorted.Count; i++)
                    {
                        var pin = JsonNode.NewObject();
                        pin["id"] = JsonNode.FromString(neededSorted[i]);
                        pin["version"] = JsonNode.FromLong(1L);
                        targetArr.Add(pin);
                        res.AmmoRequiresAdded.Add(neededSorted[i]);
                    }
                }
            }

            int totalFixes = boundsFixed + overheatClamped + ammoRefsRepaired + res.AmmoRequiresAdded.Count;
            if (totalFixes == 0)
            {
                res.Doc = doc;
                res.Changed = false;
                res.AfterScore = beforeScore;
                res.Summary = "Ground weapon arsenal is already compliant (0 fixes needed).";
                return res;
            }

            var after = AnalyzePackReadiness(working, knownAmmoIds);
            var summaryParts = new List<string>();
            if (boundsFixed > 0) summaryParts.Add($"normalized {boundsFixed} weapon bound(s)");
            if (overheatClamped > 0) summaryParts.Add($"clamped {overheatClamped} single-pull overheat(s)");
            if (ammoRefsRepaired > 0) summaryParts.Add($"repaired {ammoRefsRepaired} ammo ref(s)");
            if (res.AmmoRequiresAdded.Count > 0) summaryParts.Add($"pinned {res.AmmoRequiresAdded.Count} ammo pack require(s)");

            res.Doc = working;
            res.Changed = true;
            res.TotalFixes = totalFixes;
            res.BoundsFixed = boundsFixed;
            res.OverheatClamped = overheatClamped;
            res.AmmoRefsRepaired = ammoRefsRepaired;
            res.AfterScore = after.ReadinessScore;
            res.Summary = $"Healed ground weapon arsenal ({string.Join(", ", summaryParts)}): {beforeScore}% -> {after.ReadinessScore}% (Grade {after.Grade}).";
            return res;
        }
    }
}
