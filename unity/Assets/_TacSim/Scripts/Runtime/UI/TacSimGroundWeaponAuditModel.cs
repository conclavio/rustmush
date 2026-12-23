// Ground Weapon Ballistics, Thermal Cadence & Loader-Bound Auditor (doc 16 s3.5, doc 49 CC.2/CC.3, doc 48e G13).
// Mirrors crates/tacsim/src/definitions/weapon.rs loader checks and Web ground-weapon-audit.ts.
using System;
using System.Collections.Generic;
using System.Text;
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
        /// <summary>The ceiling the heat is judged against: that of the units that mount the gun.</summary>
        public double HeatCeiling;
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
        public const double ProvingGroundDiagonalM = 2_560.0;

        private static bool IsNumeric(JsonNode node)
        {
            return node != null && (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float);
        }

        /// <summary>Audit one gun. <paramref name="gunId"/> finds the units that mount it, for their heat
        /// ceiling and cooling.</summary>
        public static StudioGroundWeaponAuditReport Analyze(JsonNode def, string gunId = "", GunCatalog guns = null)
        {
            var rep = new StudioGroundWeaponAuditReport();
            // An entry with no definition fails every check, as on the web.
            if (def == null || !def.IsObject) def = JsonNode.NewObject();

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
            // One trigger pull adds heat_per_shot once, whatever the burst: arena/heat.rs.
            rep.HeatPerPull = safeHeat;
            rep.HeatPerMinute = (int)Math.Round(rep.HeatPerPull * (60_000.0 / safeCycle), MidpointRounding.AwayFromZero);
            var budget = TacSimGunCatalogModel.HeatBudget(gunId, guns);
            rep.HeatCeiling = budget.HeatMax;
            rep.ShotsToLockout = rep.HeatPerPull > 0 ? (int?)Math.Floor(budget.HeatMax / rep.HeatPerPull) : null;
            rep.ThermalSustainable = rep.HeatPerMinute <= budget.DissipationPerS * 60.0;

            if (rep.HeatPerPull > budget.HeatMax)
                AddFinding(rep, "warning", "SINGLE_PULL_OVERHEAT", $"Single pull adds {rep.HeatPerPull} heat, above the {budget.HeatMax}-heat ceiling of {(budget.UnitId.Length > 0 ? budget.UnitId : "any unit")}.");
            if (rep.HeatPerPull > 0)
            {
                var unitsWithoutCeiling = TacSimGunCatalogModel.UnitsWithoutHeatCeiling(gunId, guns);
                if (unitsWithoutCeiling.Count > 0)
                    AddFinding(rep, "warning", "UNIT_WITHOUT_HEAT_MAX", $"The gun makes heat, but these units mount it and have no heat_max, so the loader refuses them: {string.Join(", ", unitsWithoutCeiling)}.");
            }

            int stdLoad = (guns ?? TacSimGunCatalogModel.Shipped).Ammunition.TryGetValue(ammo, out var ammoEntry)
                ? ammoEntry.Def.Int("count_per_load", 0)
                : 0;
            if (stdLoad > 0)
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
            public int AmmoRefsRepaired;
            public readonly List<string> AmmoRequiresAdded = new List<string>();
            public int BeforeScore;
            public int AfterScore;
            public string Summary = string.Empty;
        }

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
            IReadOnlyList<string> knownAmmoIds = null,
            GunCatalog guns = null)
        {
            guns = guns ?? TacSimGunCatalogModel.Shipped;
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

            bool mayMiss = TacSimGunCatalogModel.MayMissReferences(doc, guns);
            var validAmmo = new HashSet<string>(guns.Ammunition.Keys, StringComparer.Ordinal);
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
                var audit = Analyze(def, eid, guns);
                string label = def.IsObject ? def.Str("label", eid) : eid;
                string ammo = def.IsObject ? def.Str("ammunition", string.Empty).Trim() : string.Empty;
                bool ammoKnown = string.IsNullOrEmpty(ammo) || mayMiss || validAmmo.Contains(ammo);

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
                    if (guns.Ammunition.TryGetValue(ammo, out var ammoEntry) && ammoEntry.PackId.Length > 0 && !declaredReqIds.Contains(ammoEntry.PackId))
                        missingReqSet.Add(ammoEntry.PackId);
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
                && rep.ReadinessScore >= 80;

            if (!rep.IsWeaponPack)
                rep.NextPriorityAction = "No weapon entries in document";
            else if (rep.AutoFixableCount > 0)
                rep.NextPriorityAction = $"Heal {rep.AutoFixableCount} ground weapon arsenal issue(s) in 1 click";
            else
                rep.NextPriorityAction = "Ground weapon arsenal compliance checks passed";

            return rep;
        }

        /// <summary>
        /// Mend what the loader refuses in a pack of guns, and nothing else (Q-53-21): bounds, ammunition
        /// references that lead nowhere, and missing ammunition pack pins in manifest.requires.
        /// </summary>
        public static StudioGroundWeaponPackHealResult HealPack(
            JsonNode doc,
            IReadOnlyList<string> knownAmmoIds = null,
            GunCatalog guns = null)
        {
            guns = guns ?? TacSimGunCatalogModel.Shipped;
            var before = AnalyzePackReadiness(doc, knownAmmoIds, guns);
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

            bool mayMiss = TacSimGunCatalogModel.MayMissReferences(doc, guns);
            var validAmmo = new HashSet<string>(guns.Ammunition.Keys, StringComparer.Ordinal);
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

            // Stage 2: Repair unknown ammunition refs
            for (int i = 0; i < weaponIds.Count; i++)
            {
                string eid = weaponIds[i];
                var def = nextEntries[eid]["def"];
                if (!def.IsObject) continue;
                string delivery = def.Str("delivery", string.Empty).Trim() == "beam" ? "beam" : "direct";
                string ammo = def.Str("ammunition", string.Empty).Trim();
                if (string.IsNullOrEmpty(ammo) || (!mayMiss && !validAmmo.Contains(ammo)))
                {
                    def["ammunition"] = JsonNode.FromString(InferCanonicalAmmoId(eid, delivery));
                    ammoRefsRepaired++;
                }
            }

            // Stage 3: Sync missing canonical external ammunition packs into manifest.requires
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
                var needed = new SortedDictionary<string, long>(StringComparer.Ordinal);
                for (int i = 0; i < weaponIds.Count; i++)
                {
                    var def = nextEntries[weaponIds[i]]["def"];
                    if (!def.IsObject) continue;
                    string ammo = def.Str("ammunition", string.Empty).Trim();
                    if (string.IsNullOrEmpty(ammo) || inlineAmmoIds.Contains(ammo)) continue;
                    if (guns.Ammunition.TryGetValue(ammo, out var ammoEntry) && ammoEntry.PackId.Length > 0 && !existingReqIds.Contains(ammoEntry.PackId))
                        needed[ammoEntry.PackId] = ammoEntry.PackVersion;
                }
                if (needed.Count > 0)
                {
                    if (!manifest["requires"].IsArray) manifest["requires"] = JsonNode.NewArray();
                    var targetArr = manifest["requires"].AsArray();
                    foreach (var kv in needed)
                    {
                        var pin = JsonNode.NewObject();
                        pin["id"] = JsonNode.FromString(kv.Key);
                        pin["version"] = JsonNode.FromLong(kv.Value);
                        targetArr.Add(pin);
                        res.AmmoRequiresAdded.Add(kv.Key);
                    }
                }
            }

            int totalFixes = boundsFixed + ammoRefsRepaired + res.AmmoRequiresAdded.Count;
            if (totalFixes == 0)
            {
                res.Doc = doc;
                res.Changed = false;
                res.AfterScore = beforeScore;
                res.Summary = "Ground weapon arsenal is already compliant (0 fixes needed).";
                return res;
            }

            var after = AnalyzePackReadiness(working, knownAmmoIds, guns);
            var summaryParts = new List<string>();
            if (boundsFixed > 0) summaryParts.Add($"normalized {boundsFixed} weapon bound(s)");
            if (ammoRefsRepaired > 0) summaryParts.Add($"repaired {ammoRefsRepaired} ammo ref(s)");
            if (res.AmmoRequiresAdded.Count > 0) summaryParts.Add($"pinned {res.AmmoRequiresAdded.Count} ammo pack require(s)");

            res.Doc = working;
            res.Changed = true;
            res.TotalFixes = totalFixes;
            res.BoundsFixed = boundsFixed;
            res.AmmoRefsRepaired = ammoRefsRepaired;
            res.AfterScore = after.ReadinessScore;
            res.Summary = $"Healed ground weapon arsenal ({string.Join(", ", summaryParts)}): {beforeScore}% -> {after.ReadinessScore}% (Grade {after.Grade}).";
            return res;
        }

        // =========================================================================
        // Multi-Pack Ground Weapon Arsenal Balance, Thermal Envelope & Range-Band
        // Coverage Matrix (PR 267 / Engine #149)
        // =========================================================================

        public sealed class StudioGroundWeaponCatalogPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioGroundWeaponArsenalFinding
        {
            public string Severity = "error";
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioGroundWeaponArsenalRow
        {
            public string PackId = string.Empty;
            public string EntryId = string.Empty;
            public string Label = string.Empty;
            public string Delivery = "direct";
            public string RangeBracket = "close";
            public int MaxRangeM;
            public long CycleMs;
            public double RoundsPerMinute;
            public double HeatPerMinute;
            public bool ThermalSustainable;
            public string Ammunition = string.Empty;
            public int HealthScore;
            public int PackReadinessScore;
            public bool PackReady;
            public int ErrorCount;
            public int WarningCount;
        }

        public sealed class StudioCatalogWeaponArsenalReport
        {
            public int TotalPacks;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int TotalWeapons;
            public int DirectCount;
            public int BeamCount;
            public int ThermalSustainableCount;
            public int ThermalLimitedCount;
            public int CloseRangeCount;
            public int MediumRangeCount;
            public int LongRangeCount;
            public readonly List<string> CoveredRangeBrackets = new List<string>();
            public readonly List<string> MissingRangeBrackets = new List<string>();
            public readonly List<string> DistinctAmmunitionIds = new List<string>();
            public int MinArsenalRangeM;
            public int MaxArsenalRangeM;
            public int AverageHealthScore;
            public int ErrorCount;
            public int WarningCount;
            public int ArsenalScore;
            public string Grade = "F";
            public readonly List<StudioGroundWeaponArsenalRow> Weapons = new List<StudioGroundWeaponArsenalRow>();
            public readonly List<StudioGroundWeaponArsenalFinding> Findings = new List<StudioGroundWeaponArsenalFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] AllRangeBrackets = { "close", "medium", "long" };

        private static string ClassifyWeaponRangeBracket(int maxRangeM)
        {
            if (maxRangeM <= 1500) return "close";
            if (maxRangeM <= 2500) return "medium";
            return "long";
        }

        private static int RoundIntAwayArsenal(double v)
        {
            return v >= 0.0 ? (int)Math.Floor(v + 0.5) : -(int)Math.Floor(-v + 0.5);
        }

        private static string ComputeArsenalGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        public static bool IsGroundWeaponPackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            foreach (var kv in entries.AsObject())
            {
                if (kv.Value != null && kv.Value.IsObject &&
                    kv.Value.Str("kind", string.Empty) == "weapon" &&
                    kv.Value["def"].IsObject)
                    return true;
            }
            return false;
        }

        private sealed class WeaponPackMeta
        {
            public string PackId = string.Empty;
            public int ReadinessScore;
            public string Grade = "F";
            public bool Ready;
            public int ErrorCount;
            public int WarningCount;
        }

        public static StudioCatalogWeaponArsenalReport AuditCatalogWeaponArsenal(
            IReadOnlyList<StudioGroundWeaponCatalogPackInput> inputs,
            IReadOnlyList<string> knownAmmoIds = null,
            GunCatalog guns = null)
        {
            var rep = new StudioCatalogWeaponArsenalReport();
            var allAmmo = new HashSet<string>(StringComparer.Ordinal);
            var weaponIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var labelOwners = new Dictionary<string, (string display, List<string> ids)>(StringComparer.Ordinal);
            var packMetas = new List<WeaponPackMeta>();

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null || !IsGroundWeaponPackDoc(input.Doc)) continue;

                    var entriesObj = input.Doc["entries"].AsObject();
                    var manifest = input.Doc["manifest"];
                    string manifestId = manifest != null && manifest.IsObject ? manifest.Str("id", string.Empty).Trim() : string.Empty;
                    string trimmedPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(manifestId) ? manifestId : $"weapons_{i + 1}");

                    var packReadiness = AnalyzePackReadiness(input.Doc, knownAmmoIds, guns);
                    packMetas.Add(new WeaponPackMeta
                    {
                        PackId = packId,
                        ReadinessScore = packReadiness.ReadinessScore,
                        Grade = packReadiness.Grade,
                        Ready = packReadiness.ReadyForRelease,
                        ErrorCount = packReadiness.WeaponErrorCount,
                        WarningCount = packReadiness.WeaponWarningCount,
                    });

                    var weaponIds = new List<string>();
                    foreach (var kv in entriesObj)
                    {
                        if (kv.Value != null && kv.Value.IsObject &&
                            kv.Value.Str("kind", string.Empty) == "weapon" &&
                            kv.Value["def"].IsObject)
                            weaponIds.Add(kv.Key);
                    }
                    weaponIds.Sort(StringComparer.Ordinal);

                    for (int wi = 0; wi < weaponIds.Count; wi++)
                    {
                        string eid = weaponIds[wi];
                        var def = entriesObj[eid]["def"];
                        var audit = Analyze(def, eid, guns);
                        string rawLabel = def.Str("label", string.Empty).Trim();
                        string label = string.IsNullOrEmpty(rawLabel) ? eid : rawLabel;
                        string ammo = def.Str("ammunition", string.Empty).Trim();
                        string bracket = ClassifyWeaponRangeBracket(audit.MaxRangeM);

                        if (bracket == "close") rep.CloseRangeCount++;
                        else if (bracket == "medium") rep.MediumRangeCount++;
                        else rep.LongRangeCount++;

                        if (!string.IsNullOrEmpty(ammo)) allAmmo.Add(ammo);

                        if (!weaponIdOwners.TryGetValue(eid, out var idBucket))
                        {
                            idBucket = new List<string>();
                            weaponIdOwners[eid] = idBucket;
                        }
                        idBucket.Add(packId);

                        string lowerLabel = label.ToLowerInvariant();
                        if (!labelOwners.TryGetValue(lowerLabel, out var lblBucket))
                        {
                            lblBucket = (label, new List<string>());
                            labelOwners[lowerLabel] = lblBucket;
                        }
                        lblBucket.ids.Add(eid);

                        rep.Weapons.Add(new StudioGroundWeaponArsenalRow
                        {
                            PackId = packId,
                            EntryId = eid,
                            Label = label,
                            Delivery = audit.Delivery,
                            RangeBracket = bracket,
                            MaxRangeM = audit.MaxRangeM,
                            CycleMs = audit.CycleMs,
                            RoundsPerMinute = audit.RoundsPerMinute,
                            HeatPerMinute = audit.HeatPerMinute,
                            ThermalSustainable = audit.ThermalSustainable,
                            Ammunition = ammo,
                            HealthScore = audit.HealthScore,
                            PackReadinessScore = packReadiness.ReadinessScore,
                            PackReady = packReadiness.ReadyForRelease,
                            ErrorCount = audit.ErrorCount,
                            WarningCount = audit.WarningCount,
                        });
                    }
                }
            }

            // Sort weakest-first deterministically
            rep.Weapons.Sort((a, b) =>
            {
                int c = a.HealthScore.CompareTo(b.HealthScore);
                if (c != 0) return c;
                c = a.PackReadinessScore.CompareTo(b.PackReadinessScore);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.EntryId, b.EntryId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            packMetas.Sort((a, b) =>
            {
                int c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            int minRange = int.MaxValue;
            int maxRange = 0;
            int sumHealth = 0;
            for (int i = 0; i < rep.Weapons.Count; i++)
            {
                var w = rep.Weapons[i];
                if (w.Delivery == "beam") rep.BeamCount++;
                else rep.DirectCount++;
                if (w.ThermalSustainable) rep.ThermalSustainableCount++;
                else rep.ThermalLimitedCount++;
                if (w.MaxRangeM < minRange) minRange = w.MaxRangeM;
                if (w.MaxRangeM > maxRange) maxRange = w.MaxRangeM;
                sumHealth += w.HealthScore;
            }

            rep.TotalPacks = packMetas.Count;
            for (int i = 0; i < packMetas.Count; i++)
                if (packMetas[i].Ready) rep.ReadyPackCount++;
            rep.BlockedPackCount = rep.TotalPacks - rep.ReadyPackCount;
            rep.TotalWeapons = rep.Weapons.Count;
            rep.MinArsenalRangeM = rep.TotalWeapons == 0 ? 0 : minRange;
            rep.MaxArsenalRangeM = rep.TotalWeapons == 0 ? 0 : maxRange;
            rep.AverageHealthScore = rep.TotalWeapons == 0 ? 0 : RoundIntAwayArsenal(sumHealth / (double)rep.TotalWeapons);

            int BracketCount(string b) => b == "close" ? rep.CloseRangeCount : b == "medium" ? rep.MediumRangeCount : rep.LongRangeCount;
            for (int i = 0; i < AllRangeBrackets.Length; i++)
            {
                string b = AllRangeBrackets[i];
                if (BracketCount(b) > 0) rep.CoveredRangeBrackets.Add(b);
                else rep.MissingRangeBrackets.Add(b);
            }

            rep.DistinctAmmunitionIds.AddRange(allAmmo);
            rep.DistinctAmmunitionIds.Sort(StringComparer.Ordinal);

            if (rep.TotalWeapons == 0)
            {
                rep.Findings.Add(new StudioGroundWeaponArsenalFinding
                {
                    Severity = "error",
                    Code = "EMPTY_WEAPON_ARSENAL",
                    TargetId = "arsenal",
                    Message = "No valid ground weapon packs were supplied to audit.",
                });
            }
            else
            {
                for (int i = 0; i < packMetas.Count; i++)
                {
                    var pm = packMetas[i];
                    if (!pm.Ready)
                    {
                        rep.Findings.Add(new StudioGroundWeaponArsenalFinding
                        {
                            Severity = "error",
                            Code = "WEAPON_PACK_NOT_READY",
                            TargetId = pm.PackId,
                            Message = $"Weapon pack '{pm.PackId}' is not release-ready (Grade {pm.Grade} {pm.ReadinessScore}%, {pm.ErrorCount}e/{pm.WarningCount}w).",
                        });
                    }
                }

                var sortedWids = new List<string>(weaponIdOwners.Keys);
                sortedWids.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedWids.Count; i++)
                {
                    string wid = sortedWids[i];
                    var owners = weaponIdOwners[wid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioGroundWeaponArsenalFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_WEAPON_ID",
                            TargetId = wid,
                            Message = $"Duplicate weapon entry '{wid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var sortedLbls = new List<string>(labelOwners.Keys);
                sortedLbls.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedLbls.Count; i++)
                {
                    string lk = sortedLbls[i];
                    var bucket = labelOwners[lk];
                    if (bucket.ids.Count > 1)
                    {
                        var sortedIds = new List<string>(bucket.ids);
                        sortedIds.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioGroundWeaponArsenalFinding
                        {
                            Severity = "warning",
                            Code = "DUPLICATE_WEAPON_LABEL",
                            TargetId = sortedIds.Count > 0 ? sortedIds[0] : lk,
                            Message = $"Duplicate weapon label '{bucket.display}' shared by: {string.Join(", ", sortedIds)}.",
                        });
                    }
                }

                if (rep.TotalWeapons >= 2)
                {
                    for (int i = 0; i < rep.MissingRangeBrackets.Count; i++)
                    {
                        string mb = rep.MissingRangeBrackets[i];
                        rep.Findings.Add(new StudioGroundWeaponArsenalFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_RANGE_BRACKET",
                            TargetId = mb,
                            Message = $"Ground weapon arsenal has zero '{mb}' range-bracket weapons.",
                        });
                    }

                    if (rep.DirectCount == 0 || rep.BeamCount == 0)
                    {
                        string present = rep.DirectCount > 0 ? "direct" : "beam";
                        string absent = rep.DirectCount > 0 ? "beam" : "direct";
                        rep.Findings.Add(new StudioGroundWeaponArsenalFinding
                        {
                            Severity = "warning",
                            Code = "SINGLE_DELIVERY_ARSENAL",
                            TargetId = "arsenal",
                            Message = $"Ground weapon arsenal fields only '{present}' delivery mounts; add a '{absent}' weapon for tactical diversity.",
                        });
                    }
                }

                if (rep.ThermalSustainableCount == 0)
                {
                    rep.Findings.Add(new StudioGroundWeaponArsenalFinding
                    {
                        Severity = "warning",
                        Code = "NO_THERMALLY_SUSTAINABLE_WEAPON",
                        TargetId = "arsenal",
                        Message = "Every ground weapon in the arsenal is heat-limited; include at least one thermally sustainable mount.",
                    });
                }
            }

            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") rep.ErrorCount++;
                else rep.WarningCount++;
            }

            rep.ArsenalScore = rep.TotalWeapons == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 18 - rep.WarningCount * 6));
            rep.Grade = ComputeArsenalGrade(rep.ArsenalScore);

            rep.Summary = $"Weapon Arsenal Grade {rep.Grade} ({rep.ArsenalScore}%) · {rep.TotalWeapons} weapon(s) in {rep.TotalPacks} pack(s) · {rep.DirectCount} direct / {rep.BeamCount} beam · {rep.CoveredRangeBrackets.Count}/3 ranges · {rep.DistinctAmmunitionIds.Count} ammo · {rep.ErrorCount}e/{rep.WarningCount}w";

            var sb = new StringBuilder();
            sb.Append("## Ground Weapon Arsenal Balance & Range-Band Matrix\n\n");
            sb.Append($"- **Score:** Grade {rep.Grade} ({rep.ArsenalScore}%) — {rep.ErrorCount} error(s), {rep.WarningCount} warning(s)\n");
            sb.Append($"- **Arsenal:** {rep.TotalWeapons} weapon(s) across {rep.TotalPacks} pack(s) ({rep.ReadyPackCount}/{rep.TotalPacks} release-ready) · avg health {rep.AverageHealthScore}%\n");
            sb.Append($"- **Delivery & Thermal:** {rep.DirectCount} direct / {rep.BeamCount} beam · {rep.ThermalSustainableCount} thermally sustained / {rep.ThermalLimitedCount} heat-limited\n");
            sb.Append($"- **Range Coverage:** {rep.CoveredRangeBrackets.Count}/3 ({(rep.CoveredRangeBrackets.Count > 0 ? string.Join(", ", rep.CoveredRangeBrackets) : "none")}) · span {rep.MinArsenalRangeM}–{rep.MaxArsenalRangeM} m\n");
            sb.Append($"- **Ammunition Lines:** {rep.DistinctAmmunitionIds.Count} ({(rep.DistinctAmmunitionIds.Count > 0 ? string.Join(", ", rep.DistinctAmmunitionIds) : "none")})");

            if (rep.Weapons.Count > 0)
            {
                sb.Append("\n\n### Weapon Matrix (Weakest First)\n\n");
                sb.Append("| Weapon | Delivery | Bracket | Max Range | Cycle | Thermal | Ammo | Health |\n");
                sb.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :--- | :---: |");
                for (int i = 0; i < rep.Weapons.Count; i++)
                {
                    var w = rep.Weapons[i];
                    string ammoCol = string.IsNullOrEmpty(w.Ammunition) ? "none" : w.Ammunition;
                    sb.Append($"\n| `{w.EntryId}` ({w.Label}) | {w.Delivery} | {w.RangeBracket} | {w.MaxRangeM} m | {w.CycleMs} ms | {(w.ThermalSustainable ? "Sustained" : "Heat-limited")} | {ammoCol} | {w.HealthScore}% |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                sb.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    sb.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = sb.ToString();
            return rep;
        }
    }
}
