// Unity Content Studio Workshop Tariff Fleet Shock Simulator & Cab Template
// Fleet Coverage Auditor — parity with web/src/lib/content/workshop-cab-audit.ts (PR 47).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioWorkshopAuditFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioFleetTurnaroundEstimate
    {
        public string ArchetypeId = string.Empty;
        public string Label = string.Empty;
        public long BaseBillCr;
        public long MinBillCr;
        public long MaxBillCr;
        public double BaseDurationHours;
    }

    public sealed class StudioWorkshopTariffAuditReport
    {
        public double RefitBaseCr;
        public double RefitMaxCr;
        public double BayCeilingCr = 1000.0;
        public bool ExceedsBayCeiling;
        public long MinMultPermille;
        public long MaxMultPermille;
        public readonly List<StudioFleetTurnaroundEstimate> Estimates = new List<StudioFleetTurnaroundEstimate>();
        public readonly List<StudioWorkshopAuditFinding> Findings = new List<StudioWorkshopAuditFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public sealed class StudioCabAuditFinding
    {
        public string Severity = "error";
        public string Code = string.Empty;
        public string TemplateKey = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioCabTemplateCoverageRow
    {
        public string TemplateKey = string.Empty;
        public int UnitCount;
        public int Berths;
        public int OccupantAllowanceKg;
        public int PayloadCeilingKg;
        public int CargoMarginKg;
        public int RoomCount;
    }

    public sealed class StudioCabTemplatesAuditReport
    {
        public int TemplateCount;
        public int CoveredUnitCount;
        public readonly List<string> UncoveredGroundUnits = new List<string>();
        public readonly List<string> DuplicateUnits = new List<string>();
        public readonly List<StudioCabTemplateCoverageRow> Rows = new List<StudioCabTemplateCoverageRow>();
        public readonly List<StudioCabAuditFinding> Findings = new List<StudioCabAuditFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public static class TacSimWorkshopCabAuditModel
    {
        public const long BayMaxFeeMinor = 100000L; // 1,000 cr bay fee ceiling
        public const long MaxTariffCost = 1000000000L;
        public const long MaxTariffDurationIc = 30L * 86400L; // 2,592,000 s (30 IC days)
        public const long MaxTariffMultiplierPermille = 10000L;
        public const int CabTemplatesVersion = 1;

        private static readonly HashSet<string> KnownCabTemplateKeys = new HashSet<string>(StringComparer.Ordinal)
        {
            "armour_cab", "walker_cab"
        };

        private static readonly string[] ExemptPatterns =
        {
            "drone", "carrier", "target", "relay", "dray",
            "corvette", "halcyon", "tv_", "tycho_"
        };

        public static StudioWorkshopTariffAuditReport AuditWorkshopTariff(JsonNode doc)
        {
            var rep = new StudioWorkshopTariffAuditReport();
            var t = doc != null && doc.IsObject && doc["tariff"].IsObject ? doc["tariff"] : null;
            if (t == null) return rep;

            double costPt = t.Double("cost_per_structural_point_repair", 100.0);
            double durPt = t.Double("duration_ic_per_structural_point_repair", 36.0);
            double costSec = t.Double("base_cost_reconstruct_section", 80000.0);
            double durSec = t.Double("base_duration_ic_reconstruct_section", 28800.0);
            double costRep = t.Double("cost_repair_component", 20000.0);
            double durRep = t.Double("duration_ic_repair_component", 7200.0);
            double costRepl = t.Double("labor_cost_replace_component", 40000.0);
            double durRepl = t.Double("duration_ic_replace_component", 14400.0);
            double costAmmo = t.Double("cost_per_ammo_round", 25.0);
            double durRearm = t.Double("duration_ic_rearm_component", 1800.0);
            long minMult = (long)Math.Round(t.Double("min_multiplier_permille", 500.0), MidpointRounding.AwayFromZero);
            long maxMult = (long)Math.Round(t.Double("max_multiplier_permille", 2000.0), MidpointRounding.AwayFromZero);

            rep.MinMultPermille = minMult;
            rep.MaxMultPermille = maxMult;
            rep.RefitBaseCr = Math.Round(costRepl / 100.0, 2, MidpointRounding.AwayFromZero);

            (string key, double val, double maxVal)[] checks =
            {
                ("cost_per_structural_point_repair", costPt, MaxTariffCost),
                ("base_cost_reconstruct_section", costSec, MaxTariffCost),
                ("cost_repair_component", costRep, MaxTariffCost),
                ("labor_cost_replace_component", costRepl, MaxTariffCost),
                ("cost_per_ammo_round", costAmmo, MaxTariffCost),
                ("duration_ic_per_structural_point_repair", durPt, MaxTariffDurationIc),
                ("base_duration_ic_reconstruct_section", durSec, MaxTariffDurationIc),
                ("duration_ic_repair_component", durRep, MaxTariffDurationIc),
                ("duration_ic_replace_component", durRepl, MaxTariffDurationIc),
                ("duration_ic_rearm_component", durRearm, MaxTariffDurationIc),
            };
            for (int i = 0; i < checks.Length; i++)
            {
                if (double.IsNaN(checks[i].val) || double.IsInfinity(checks[i].val) || checks[i].val <= 0.0)
                    AddWorkshopFinding(rep, "error", "NON_POSITIVE_RATE", $"Tariff field '{checks[i].key}' must be positive.");
                else if (checks[i].val > checks[i].maxVal)
                    AddWorkshopFinding(rep, "error", "RATE_EXCEEDS_LOADER_MAX", $"Tariff field '{checks[i].key}' exceeds loader max {checks[i].maxVal:0}.");
            }

            if (minMult <= 0L || minMult > 1000L || maxMult < 1000L || maxMult > MaxTariffMultiplierPermille || minMult > maxMult)
            {
                AddWorkshopFinding(rep, "error", "INVALID_MULTIPLIER_BAND",
                    $"Operator multiplier band ({minMult}..{maxMult}) must bracket 1000 and not exceed {MaxTariffMultiplierPermille}.");
            }

            // Matches Rust `WorkshopFacilityTariff::with_multiplier_permille`: `cost.saturating_mul(permille).div_ceil(1_000)`.
            long safeRepl = Math.Max(0L, (long)Math.Round(costRepl, MidpointRounding.AwayFromZero));
            long safeMax = Math.Max(0L, maxMult);
            long refitMaxMinor = (safeRepl <= 1000000000000L && safeMax <= 1000000L)
                ? (safeRepl * safeMax + 999L) / 1000L
                : (long)Math.Ceiling((double)safeRepl * safeMax / 1000.0);
            rep.RefitMaxCr = Math.Round(refitMaxMinor / 100.0, 2, MidpointRounding.AwayFromZero);
            rep.ExceedsBayCeiling = refitMaxMinor > BayMaxFeeMinor;
            if (rep.ExceedsBayCeiling)
            {
                AddWorkshopFinding(rep, "error", "EXCEEDS_BAY_CEILING",
                    $"Max refit labor ({rep.RefitMaxCr:0} cr) exceeds the 1,000 cr bay fee ceiling.");
            }

            AddEstimate(rep, "line_tank", "Line Tank (Combat Turnaround)", 120, 1, 1, 0, 40, 1,
                costPt, durPt, costSec, durSec, costRep, durRep, costRepl, durRepl, costAmmo, durRearm, minMult, maxMult);
            AddEstimate(rep, "biped_walker", "Biped Walker (Heavy Refit)", 90, 0, 2, 1, 60, 2,
                costPt, durPt, costSec, durSec, costRep, durRep, costRepl, durRepl, costAmmo, durRearm, minMult, maxMult);
            AddEstimate(rep, "dray_freighter", "Dray Freighter (Yard Overhaul)", 200, 0, 0, 1, 24, 1,
                costPt, durPt, costSec, durSec, costRep, durRep, costRepl, durRepl, costAmmo, durRearm, minMult, maxMult);

            return rep;
        }

        public static JsonNode ClampTariffToBayCeiling(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["tariff"].IsObject) return doc;
            var next = doc.Clone();
            var t = next["tariff"];

            (string key, long fallback, long maxVal)[] defaultRates =
            {
                ("cost_per_structural_point_repair", 100L, MaxTariffCost),
                ("duration_ic_per_structural_point_repair", 36L, MaxTariffDurationIc),
                ("base_cost_reconstruct_section", 80000L, MaxTariffCost),
                ("base_duration_ic_reconstruct_section", 28800L, MaxTariffDurationIc),
                ("cost_repair_component", 20000L, MaxTariffCost),
                ("duration_ic_repair_component", 7200L, MaxTariffDurationIc),
                ("duration_ic_replace_component", 14400L, MaxTariffDurationIc),
                ("cost_per_ammo_round", 25L, MaxTariffCost),
                ("duration_ic_rearm_component", 1800L, MaxTariffDurationIc),
            };
            for (int i = 0; i < defaultRates.Length; i++)
            {
                string key = defaultRates[i].key;
                if (t.ContainsKey(key))
                {
                    double val = t.Double(key, 0.0);
                    if (val <= 0.0)
                    {
                        t[key] = JsonNode.FromLong(defaultRates[i].fallback);
                        fixedCount++;
                    }
                    else if (val > defaultRates[i].maxVal)
                    {
                        t[key] = JsonNode.FromLong(defaultRates[i].maxVal);
                        fixedCount++;
                    }
                }
            }

            long minMult = (long)Math.Round(t.Double("min_multiplier_permille", 500.0), MidpointRounding.AwayFromZero);
            long maxMult = (long)Math.Round(t.Double("max_multiplier_permille", 2000.0), MidpointRounding.AwayFromZero);
            long replCost = (long)Math.Round(t.Double("labor_cost_replace_component", 40000.0), MidpointRounding.AwayFromZero);

            if (minMult <= 0L || minMult > 1000L)
            {
                minMult = 500L;
                t["min_multiplier_permille"] = JsonNode.FromLong(minMult);
                fixedCount++;
            }
            if (replCost <= 0L)
            {
                replCost = 40000L;
                t["labor_cost_replace_component"] = JsonNode.FromLong(replCost);
                fixedCount++;
            }
            if (replCost > BayMaxFeeMinor)
            {
                replCost = BayMaxFeeMinor;
                t["labor_cost_replace_component"] = JsonNode.FromLong(replCost);
                fixedCount++;
            }
            long legalMax = Math.Min(MaxTariffMultiplierPermille, Math.Max(1000L, (BayMaxFeeMinor * 1000L) / replCost));
            if (maxMult < 1000L || maxMult > legalMax)
            {
                t["max_multiplier_permille"] = JsonNode.FromLong(legalMax);
                fixedCount++;
            }
            return fixedCount > 0 ? next : doc;
        }

        public static StudioCabTemplatesAuditReport AuditCabTemplates(JsonNode doc, IReadOnlyList<StudioUnitCatalogEntry> units = null)
        {
            var rep = new StudioCabTemplatesAuditReport();
            if (doc == null || !doc.IsObject || !doc["templates"].IsObject) return rep;

            var templates = doc["templates"].AsObject();
            var ownerByUnit = new Dictionary<string, string>(StringComparer.Ordinal);
            var dupSet = new HashSet<string>(StringComparer.Ordinal);

            if (doc.ContainsKey("version") && doc.Int("version", 0) != CabTemplatesVersion)
            {
                AddCabFinding(rep, "error", "INVALID_TEMPLATE_VERSION", "(table)",
                    $"Cab templates version ({doc.Int("version", 0)}) must be {CabTemplatesVersion}.");
            }

            foreach (var kv in templates)
            {
                string key = kv.Key;
                var tmpl = kv.Value;
                if (!tmpl.IsObject) continue;
                if (!KnownCabTemplateKeys.Contains(key))
                {
                    AddCabFinding(rep, "error", "UNKNOWN_TEMPLATE_CLASS", key,
                        $"Template '{key}' is not a recognized engine class template (armour_cab, walker_cab).");
                }

                var appliesArr = tmpl["applies"].AsArray();
                int unitCount = 0;
                var logi = tmpl["logistics"];
                int berths = logi.IsObject ? logi.Int("berths", 1) : 1;
                int occKg = logi.IsObject ? logi.Int("occupant_allowance_kg", 100) : 100;
                int ceilKg = logi.IsObject ? logi.Int("payload_ceiling_kg", 220) : 220;
                int margin = ceilKg - berths * occKg;

                var interior = tmpl["interior"];
                var rooms = interior.IsObject ? interior["rooms"].AsArray() : null;
                var roomIds = new HashSet<string>(StringComparer.Ordinal);
                if (rooms != null)
                {
                    for (int r = 0; r < rooms.Count; r++)
                    {
                        if (rooms[r].IsObject)
                        {
                            string rid = rooms[r].Str("id", string.Empty).Trim();
                            if (!string.IsNullOrEmpty(rid)) roomIds.Add(rid);
                        }
                    }
                }
                string spaceId = interior.IsObject ? interior.Str("space", string.Empty).Trim() : string.Empty;
                string storeId = interior.IsObject ? interior.Str("store", string.Empty).Trim() : string.Empty;

                if (appliesArr != null)
                {
                    for (int i = 0; i < appliesArr.Count; i++)
                    {
                        string uid = appliesArr[i].Kind == JsonKind.String ? appliesArr[i].AsString().Trim() : string.Empty;
                        if (string.IsNullOrEmpty(uid)) continue;
                        unitCount++;
                        if (ownerByUnit.TryGetValue(uid, out string existing))
                        {
                            if (dupSet.Add(uid)) rep.DuplicateUnits.Add(uid);
                            AddCabFinding(rep, "error", "DUPLICATE_UNIT_ASSIGNMENT", key,
                                $"Unit '{uid}' is assigned in both '{existing}' and '{key}'.");
                        }
                        else
                        {
                            ownerByUnit[uid] = key;
                        }
                    }
                }

                rep.Rows.Add(new StudioCabTemplateCoverageRow
                {
                    TemplateKey = key,
                    UnitCount = unitCount,
                    Berths = berths,
                    OccupantAllowanceKg = occKg,
                    PayloadCeilingKg = ceilKg,
                    CargoMarginKg = margin,
                    RoomCount = rooms != null ? rooms.Count : 0
                });

                if (unitCount == 0)
                    AddCabFinding(rep, "warn", "EMPTY_TEMPLATE_APPLIES", key, $"Template '{key}' applies to zero unit designs.");
                if (margin < 0)
                    AddCabFinding(rep, "error", "PAYLOAD_UNDER_OCCUPANT", key, $"Template '{key}' payload ceiling ({ceilKg} kg) below crew allowance ({berths * occKg} kg).");
                if ((!string.IsNullOrEmpty(spaceId) && !roomIds.Contains(spaceId)) ||
                    (!string.IsNullOrEmpty(storeId) && !roomIds.Contains(storeId)))
                    AddCabFinding(rep, "warn", "MISSING_INTERIOR_ANCHORS", key, $"Template '{key}' interior space/store anchor not found in rooms.");
            }

            if (units != null)
            {
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    if (u == null || string.IsNullOrEmpty(u.UnitId) || u.IsShip || !IsGroundCabEligible(u.UnitId)) continue;
                    if (!ownerByUnit.ContainsKey(u.UnitId))
                    {
                        rep.UncoveredGroundUnits.Add(u.UnitId);
                        AddCabFinding(rep, "warn", "UNCOVERED_GROUND_UNIT", "(unassigned)", $"Ground design '{u.UnitId}' has no cab template.");
                    }
                }
            }

            rep.TemplateCount = rep.Rows.Count;
            rep.CoveredUnitCount = ownerByUnit.Count;
            return rep;
        }

        public static JsonNode RepairCabTemplateConflicts(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["templates"].IsObject) return doc;
            var next = doc.Clone();
            var claimed = new HashSet<string>(StringComparer.Ordinal);

            foreach (var kv in next["templates"].AsObject())
            {
                var tmpl = kv.Value;
                if (!tmpl.IsObject) continue;
                var applies = tmpl["applies"].AsArray();
                if (applies != null)
                {
                    var rebuilt = JsonNode.NewArray();
                    for (int i = 0; i < applies.Count; i++)
                    {
                        string uid = applies[i].Kind == JsonKind.String ? applies[i].AsString().Trim() : string.Empty;
                        if (string.IsNullOrEmpty(uid)) continue;
                        if (!claimed.Add(uid))
                        {
                            fixedCount++;
                            continue;
                        }
                        rebuilt.Add(JsonNode.FromString(uid));
                    }
                    tmpl["applies"] = rebuilt;
                }

                if (tmpl["logistics"].IsObject)
                {
                    var logi = tmpl["logistics"];
                    int berths = Math.Max(1, logi.Int("berths", 1));
                    int occ = Math.Max(50, logi.Int("occupant_allowance_kg", 100));
                    int ceil = logi.Int("payload_ceiling_kg", 0);
                    int minNeeded = berths * occ;
                    if (ceil < minNeeded)
                    {
                        logi["payload_ceiling_kg"] = JsonNode.FromLong(minNeeded + 120L);
                        fixedCount++;
                    }
                }

                if (tmpl["interior"].IsObject)
                {
                    var interior = tmpl["interior"];
                    var rooms = interior["rooms"].AsArray();
                    var roomIdList = new List<string>();
                    var roomIds = new HashSet<string>(StringComparer.Ordinal);
                    if (rooms != null)
                    {
                        for (int r = 0; r < rooms.Count; r++)
                        {
                            if (!rooms[r].IsObject) continue;
                            string rid = rooms[r].Str("id", string.Empty).Trim();
                            if (!string.IsNullOrEmpty(rid) && roomIds.Add(rid))
                                roomIdList.Add(rid);
                        }
                    }
                    if (roomIdList.Count > 0)
                    {
                        string firstRoomId = roomIdList[0];
                        string spaceId = interior.Str("space", string.Empty).Trim();
                        string storeId = interior.Str("store", string.Empty).Trim();
                        if (!string.IsNullOrEmpty(spaceId) && !roomIds.Contains(spaceId))
                        {
                            interior["space"] = JsonNode.FromString(firstRoomId);
                            fixedCount++;
                        }
                        if (!string.IsNullOrEmpty(storeId) && !roomIds.Contains(storeId))
                        {
                            interior["store"] = JsonNode.FromString(firstRoomId);
                            fixedCount++;
                        }
                    }
                }
            }

            return fixedCount > 0 ? next : doc;
        }

        private static bool IsGroundCabEligible(string unitId)
        {
            string lower = unitId.ToLowerInvariant();
            for (int i = 0; i < ExemptPatterns.Length; i++)
            {
                if (lower.Contains(ExemptPatterns[i])) return false;
            }
            return true;
        }

        private static void AddEstimate(
            StudioWorkshopTariffAuditReport rep,
            string id, string label,
            int pts, int rebuilds, int repairs, int replaces, int ammo, int rearmOps,
            double costPt, double durPt, double costSec, double durSec,
            double costRep, double durRep, double costRepl, double durRepl,
            double costAmmo, double durRearm, long minMult, long maxMult)
        {
            double baseMinor =
                pts * Math.Max(0.0, costPt) +
                rebuilds * Math.Max(0.0, costSec) +
                repairs * Math.Max(0.0, costRep) +
                replaces * Math.Max(0.0, costRepl) +
                ammo * Math.Max(0.0, costAmmo);
            double totalSec =
                pts * Math.Max(0.0, durPt) +
                rebuilds * Math.Max(0.0, durSec) +
                repairs * Math.Max(0.0, durRep) +
                replaces * Math.Max(0.0, durRepl) +
                rearmOps * Math.Max(0.0, durRearm);
            rep.Estimates.Add(new StudioFleetTurnaroundEstimate
            {
                ArchetypeId = id,
                Label = label,
                BaseBillCr = (long)Math.Round(baseMinor / 100.0, MidpointRounding.AwayFromZero),
                MinBillCr = (long)Math.Round(baseMinor * Math.Max(0L, minMult) / 100000.0, MidpointRounding.AwayFromZero),
                MaxBillCr = (long)Math.Round(baseMinor * Math.Max(0L, maxMult) / 100000.0, MidpointRounding.AwayFromZero),
                BaseDurationHours = Math.Round(totalSec / 3600.0, 1, MidpointRounding.AwayFromZero)
            });
        }

        private static void AddWorkshopFinding(StudioWorkshopTariffAuditReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioWorkshopAuditFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }

        private static void AddCabFinding(StudioCabTemplatesAuditReport rep, string sev, string code, string tmplKey, string msg)
        {
            rep.Findings.Add(new StudioCabAuditFinding { Severity = sev, Code = code, TemplateKey = tmplKey, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }

        // =========================================================================
        // Workshop Tariff Presets, Fleet Refit Estimator & Cab Auto-Assign (PR 152)
        // =========================================================================

        public sealed class StudioFleetRefitRequest
        {
            public int StructuralPoints;
            public int RebuiltSections;
            public int RepairedComponents;
            public int ReplacedComponents;
            public int AmmoRounds;
            public int RearmOps;
            public int OperatorMultiplierPermille = 1000;
            public int FleetSize = 1;
            public int BerthCount = 1;
        }

        public sealed class StudioFleetRefitBill
        {
            public long BaseUnitBillCr;
            public long ScaledUnitBillCr;
            public int ClampedMultiplierPermille;
            public bool WasClamped;
            public double UnitDurationHours;
            public int FleetSize;
            public int BerthCount;
            public long FleetTotalBillCr;
            public double FleetWallHours;
            public bool WithinBayCeiling;
        }

        public static JsonNode ApplyWorkshopTariffPreset(JsonNode doc, string presetId)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            if (!next.ContainsKey("version")) next["version"] = JsonNode.FromLong(1L);
            var t = JsonNode.NewObject();
            switch (presetId)
            {
                case "coop_subsidized":
                    t["cost_per_structural_point_repair"] = JsonNode.FromLong(75L);
                    t["duration_ic_per_structural_point_repair"] = JsonNode.FromLong(30L);
                    t["base_cost_reconstruct_section"] = JsonNode.FromLong(60000L);
                    t["base_duration_ic_reconstruct_section"] = JsonNode.FromLong(21600L);
                    t["cost_repair_component"] = JsonNode.FromLong(15000L);
                    t["duration_ic_repair_component"] = JsonNode.FromLong(5400L);
                    t["labor_cost_replace_component"] = JsonNode.FromLong(30000L);
                    t["duration_ic_replace_component"] = JsonNode.FromLong(10800L);
                    t["cost_per_ammo_round"] = JsonNode.FromLong(20L);
                    t["duration_ic_rearm_component"] = JsonNode.FromLong(1200L);
                    t["min_multiplier_permille"] = JsonNode.FromLong(500L);
                    t["max_multiplier_permille"] = JsonNode.FromLong(1500L);
                    break;
                case "frontier_emergency":
                    t["cost_per_structural_point_repair"] = JsonNode.FromLong(150L);
                    t["duration_ic_per_structural_point_repair"] = JsonNode.FromLong(48L);
                    t["base_cost_reconstruct_section"] = JsonNode.FromLong(100000L);
                    t["base_duration_ic_reconstruct_section"] = JsonNode.FromLong(36000L);
                    t["cost_repair_component"] = JsonNode.FromLong(30000L);
                    t["duration_ic_repair_component"] = JsonNode.FromLong(10800L);
                    t["labor_cost_replace_component"] = JsonNode.FromLong(50000L);
                    t["duration_ic_replace_component"] = JsonNode.FromLong(18000L);
                    t["cost_per_ammo_round"] = JsonNode.FromLong(40L);
                    t["duration_ic_rearm_component"] = JsonNode.FromLong(2400L);
                    t["min_multiplier_permille"] = JsonNode.FromLong(800L);
                    t["max_multiplier_permille"] = JsonNode.FromLong(2000L);
                    break;
                case "rapid_combat_bay":
                    t["cost_per_structural_point_repair"] = JsonNode.FromLong(125L);
                    t["duration_ic_per_structural_point_repair"] = JsonNode.FromLong(18L);
                    t["base_cost_reconstruct_section"] = JsonNode.FromLong(90000L);
                    t["base_duration_ic_reconstruct_section"] = JsonNode.FromLong(14400L);
                    t["cost_repair_component"] = JsonNode.FromLong(25000L);
                    t["duration_ic_repair_component"] = JsonNode.FromLong(3600L);
                    t["labor_cost_replace_component"] = JsonNode.FromLong(50000L);
                    t["duration_ic_replace_component"] = JsonNode.FromLong(7200L);
                    t["cost_per_ammo_round"] = JsonNode.FromLong(30L);
                    t["duration_ic_rearm_component"] = JsonNode.FromLong(900L);
                    t["min_multiplier_permille"] = JsonNode.FromLong(750L);
                    t["max_multiplier_permille"] = JsonNode.FromLong(1800L);
                    break;
                default:
                    t["cost_per_structural_point_repair"] = JsonNode.FromLong(100L);
                    t["duration_ic_per_structural_point_repair"] = JsonNode.FromLong(36L);
                    t["base_cost_reconstruct_section"] = JsonNode.FromLong(80000L);
                    t["base_duration_ic_reconstruct_section"] = JsonNode.FromLong(28800L);
                    t["cost_repair_component"] = JsonNode.FromLong(20000L);
                    t["duration_ic_repair_component"] = JsonNode.FromLong(7200L);
                    t["labor_cost_replace_component"] = JsonNode.FromLong(40000L);
                    t["duration_ic_replace_component"] = JsonNode.FromLong(14400L);
                    t["cost_per_ammo_round"] = JsonNode.FromLong(25L);
                    t["duration_ic_rearm_component"] = JsonNode.FromLong(1800L);
                    t["min_multiplier_permille"] = JsonNode.FromLong(500L);
                    t["max_multiplier_permille"] = JsonNode.FromLong(2000L);
                    break;
            }
            next["tariff"] = t;
            return next;
        }

        public static StudioFleetRefitBill EstimateFleetRefitBill(JsonNode doc, StudioFleetRefitRequest req)
        {
            var r = req ?? new StudioFleetRefitRequest();
            var t = doc != null && doc.IsObject && doc["tariff"].IsObject ? doc["tariff"] : null;

            double costPt = Math.Max(0.0, t != null ? t.Double("cost_per_structural_point_repair", 100.0) : 100.0);
            double durPt = Math.Max(0.0, t != null ? t.Double("duration_ic_per_structural_point_repair", 36.0) : 36.0);
            double costSec = Math.Max(0.0, t != null ? t.Double("base_cost_reconstruct_section", 80000.0) : 80000.0);
            double durSec = Math.Max(0.0, t != null ? t.Double("base_duration_ic_reconstruct_section", 28800.0) : 28800.0);
            double costRep = Math.Max(0.0, t != null ? t.Double("cost_repair_component", 20000.0) : 20000.0);
            double durRep = Math.Max(0.0, t != null ? t.Double("duration_ic_repair_component", 7200.0) : 7200.0);
            double costRepl = Math.Max(0.0, t != null ? t.Double("labor_cost_replace_component", 40000.0) : 40000.0);
            double durRepl = Math.Max(0.0, t != null ? t.Double("duration_ic_replace_component", 14400.0) : 14400.0);
            double costAmmo = Math.Max(0.0, t != null ? t.Double("cost_per_ammo_round", 25.0) : 25.0);
            double durRearm = Math.Max(0.0, t != null ? t.Double("duration_ic_rearm_component", 1800.0) : 1800.0);
            int minMult = Math.Max(1, (int)Math.Round(t != null ? t.Double("min_multiplier_permille", 500.0) : 500.0, MidpointRounding.AwayFromZero));
            int maxMult = Math.Max(minMult, (int)Math.Round(t != null ? t.Double("max_multiplier_permille", 2000.0) : 2000.0, MidpointRounding.AwayFromZero));

            int pts = Math.Max(0, r.StructuralPoints);
            int rebuilds = Math.Max(0, r.RebuiltSections);
            int repairs = Math.Max(0, r.RepairedComponents);
            int replaces = Math.Max(0, r.ReplacedComponents);
            int ammo = Math.Max(0, r.AmmoRounds);
            int rearm = Math.Max(0, r.RearmOps);
            int fleetSize = Math.Max(1, Math.Min(20, r.FleetSize));
            int berthCount = Math.Max(1, Math.Min(16, r.BerthCount));
            int rawMult = r.OperatorMultiplierPermille;
            int clampedMult = Math.Max(minMult, Math.Min(maxMult, rawMult));

            long baseUnitMinor = (long)Math.Round(
                pts * costPt +
                rebuilds * costSec +
                repairs * costRep +
                replaces * costRepl +
                ammo * costAmmo,
                MidpointRounding.AwayFromZero);
            long scaledUnitMinor = (baseUnitMinor * clampedMult + 999L) / 1000L;
            long baseUnitCr = (long)Math.Round(baseUnitMinor / 100.0, MidpointRounding.AwayFromZero);
            long scaledUnitCr = (long)Math.Round(scaledUnitMinor / 100.0, MidpointRounding.AwayFromZero);

            double unitSec =
                pts * durPt +
                rebuilds * durSec +
                repairs * durRep +
                replaces * durRepl +
                rearm * durRearm;
            double unitHours = Math.Round(unitSec / 3600.0, 1, MidpointRounding.AwayFromZero);
            int batches = (fleetSize + berthCount - 1) / berthCount;
            double fleetHours = Math.Round((unitSec * batches) / 3600.0, 1, MidpointRounding.AwayFromZero);
            long refitSingleMinor = ((long)Math.Round(costRepl, MidpointRounding.AwayFromZero) * clampedMult + 999L) / 1000L;

            return new StudioFleetRefitBill
            {
                BaseUnitBillCr = baseUnitCr,
                ScaledUnitBillCr = scaledUnitCr,
                ClampedMultiplierPermille = clampedMult,
                WasClamped = clampedMult != rawMult,
                UnitDurationHours = unitHours,
                FleetSize = fleetSize,
                BerthCount = berthCount,
                FleetTotalBillCr = scaledUnitCr * fleetSize,
                FleetWallHours = fleetHours,
                WithinBayCeiling = refitSingleMinor <= BayMaxFeeMinor,
            };
        }

        public static JsonNode AutoAssignUncoveredCabUnits(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> units,
            out int assignedCount)
        {
            assignedCount = 0;
            if (doc == null || !doc.IsObject || !doc["templates"].IsObject) return doc;
            var audit = AuditCabTemplates(doc, units);
            if (audit.UncoveredGroundUnits.Count == 0) return doc;

            var next = doc.Clone();
            var templates = next["templates"].AsObject();
            var keys = new List<string>(templates.Keys);
            if (keys.Count == 0) return doc;
            keys.Sort(StringComparer.Ordinal);

            var sortedUncovered = new List<string>(audit.UncoveredGroundUnits);
            sortedUncovered.Sort(StringComparer.Ordinal);

            for (int i = 0; i < sortedUncovered.Count; i++)
            {
                string uid = sortedUncovered[i];
                string lower = uid.ToLowerInvariant();
                bool isWalker = lower.Contains("biped") || lower.Contains("walker");
                string targetKey;
                if (isWalker && templates.ContainsKey("walker_cab")) targetKey = "walker_cab";
                else if (templates.ContainsKey("armour_cab")) targetKey = "armour_cab";
                else targetKey = keys[0];

                var tmpl = templates[targetKey];
                if (!tmpl.IsObject) continue;
                var applies = tmpl["applies"].AsArray();
                if (applies == null)
                {
                    var created = JsonNode.NewArray();
                    tmpl["applies"] = created;
                    applies = created.AsArray();
                }
                applies.Add(JsonNode.FromString(uid));
                assignedCount++;
            }

            return assignedCount > 0 ? next : doc;
        }

        // =========================================================================
        // Workshop Tariff & Cab Fleet Coverage Readiness + 1-Click Full Compliance
        // Healers (Engine #80 / PR 198)
        // =========================================================================

        public sealed class StudioWorkshopTariffReadinessReport
        {
            public StudioWorkshopTariffAuditReport Audit;
            public bool VersionValid;
            public readonly List<string> MissingFieldKeys = new List<string>();
            public double BayCeilingHeadroomCr;
            public int BayCeilingUtilizationPct;
            public int StructuralCrPerHr;
            public int ReconstructCrPerHr;
            public int RepairCrPerHr;
            public int ReplaceCrPerHr;
            public int HourlyRateSpreadPct;
            public double MaxArchetypeDurationHours;
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public string NextPriorityAction = "Workshop tariff compliance checks passed";
        }

        public sealed class StudioWorkshopTariffHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int TotalFixes;
            public bool VersionFixed;
            public int MissingFieldsAdded;
            public int RatesRepaired;
            public bool MultiplierBandFixed;
            public bool BayCeilingClamped;
            public int BeforeScore;
            public int AfterScore;
            public string Summary = string.Empty;
        }

        public sealed class StudioCabTemplatesReadinessReport
        {
            public StudioCabTemplatesAuditReport Audit;
            public bool VersionValid;
            public readonly List<string> UnknownTemplateClasses = new List<string>();
            public int EligibleGroundUnitCount;
            public int FleetCoveragePct = 100;
            public readonly List<string> MisclassifiedUnits = new List<string>();
            public int MinCargoMarginKg;
            public readonly List<string> EmptyRoomTemplates = new List<string>();
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public string NextPriorityAction = "Cab template fleet coverage checks passed";
        }

        public sealed class StudioCabTemplatesHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int TotalFixes;
            public bool VersionFixed;
            public int UnknownClassesRemoved;
            public int MigratedFromUnknown;
            public int TemplatesSynthesized;
            public int DuplicatesRemoved;
            public int MisclassifiedReassigned;
            public int UncoveredAssigned;
            public int PayloadCeilingsRaised;
            public int InteriorsSeeded;
            public int AnchorsRepaired;
            public int BeforeScore;
            public int AfterScore;
            public string Summary = string.Empty;
        }

        private static readonly (string key, long fallback, long maxVal)[] CanonicalTariffFields =
        {
            ("cost_per_structural_point_repair", 100L, MaxTariffCost),
            ("duration_ic_per_structural_point_repair", 36L, MaxTariffDurationIc),
            ("base_cost_reconstruct_section", 80000L, MaxTariffCost),
            ("base_duration_ic_reconstruct_section", 28800L, MaxTariffDurationIc),
            ("cost_repair_component", 20000L, MaxTariffCost),
            ("duration_ic_repair_component", 7200L, MaxTariffDurationIc),
            ("labor_cost_replace_component", 40000L, MaxTariffCost),
            ("duration_ic_replace_component", 14400L, MaxTariffDurationIc),
            ("cost_per_ammo_round", 25L, MaxTariffCost),
            ("duration_ic_rearm_component", 1800L, MaxTariffDurationIc),
            ("min_multiplier_permille", 500L, MaxTariffMultiplierPermille),
            ("max_multiplier_permille", 2000L, MaxTariffMultiplierPermille),
        };

        private static readonly string[] CanonicalCabKeys = { "armour_cab", "walker_cab" };

        private static string GradeFromScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 65) return "C";
            if (score >= 50) return "D";
            return "F";
        }

        private static bool IsWalkerCabUnit(string unitId, Dictionary<string, string> unitClassById)
        {
            if (unitClassById != null && unitClassById.TryGetValue(unitId, out string cls) &&
                string.Equals(cls, "walker", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string low = unitId.ToLowerInvariant();
            return low.Contains("biped") || low.Contains("walker");
        }

        private static JsonNode BuildCanonicalCabTemplate(string templateKey)
        {
            bool isWalker = string.Equals(templateKey, "walker_cab", StringComparison.Ordinal);
            var tmpl = JsonNode.NewObject();
            tmpl["applies"] = JsonNode.NewArray();

            var limits = JsonNode.NewObject();
            limits["si.mass_kg"] = JsonNode.FromLong(120L);
            limits["si.volume_l"] = JsonNode.FromLong(300L);
            var accepts = JsonNode.NewArray();
            accepts.Add(JsonNode.FromString("stow.provisions"));
            var lockerStow = JsonNode.NewObject();
            lockerStow["accepts"] = accepts;
            lockerStow["limits"] = limits;
            var stowage = JsonNode.NewObject();
            stowage["locker"] = lockerStow;

            var logi = JsonNode.NewObject();
            logi["stowage"] = stowage;
            logi["berths"] = JsonNode.FromLong(1L);
            logi["occupant_allowance_kg"] = JsonNode.FromLong(100L);
            logi["payload_ceiling_kg"] = JsonNode.FromLong(220L);
            tmpl["logistics"] = logi;

            var cabRoom = JsonNode.NewObject();
            cabRoom["id"] = JsonNode.FromString("cab");
            cabRoom["name"] = JsonNode.FromString("Cab");
            cabRoom["kind"] = JsonNode.FromString("walkable");
            cabRoom["short_desc"] = JsonNode.FromString(isWalker
                ? "A walker's pilot cab, slung high in the hips, the gait pedals at the feet."
                : "A tank's fighting cab: the drive yokes, the sight and the grips at one seat.");
            cabRoom["desc"] = JsonNode.FromString(isWalker
                ? "The pilot's cab of a yard-built walker, slung high between the hips with harnessed controls and overhead sight."
                : "The fighting cab of a yard-built armored vehicle with drive yokes, hooded sight, and trigger grips.");

            var lockerRoom = JsonNode.NewObject();
            lockerRoom["id"] = JsonNode.FromString("locker");
            lockerRoom["name"] = JsonNode.FromString("Locker");
            lockerRoom["kind"] = JsonNode.FromString("store");
            lockerRoom["desc"] = JsonNode.FromString("A bolted kit locker behind the seat: rations, a first-aid pack and a spare headset.");

            var rooms = JsonNode.NewArray();
            rooms.Add(cabRoom);
            rooms.Add(lockerRoom);

            var berthsSlot = JsonNode.NewObject();
            berthsSlot["id"] = JsonNode.FromString("berths");
            berthsSlot["maximum_items"] = JsonNode.FromLong(1L);

            var gaugeList = JsonNode.NewArray();
            gaugeList.Add(JsonNode.FromString("cab"));
            var gauges = JsonNode.NewObject();
            gauges["locker"] = gaugeList;

            var interior = JsonNode.NewObject();
            interior["space"] = JsonNode.FromString("cab");
            interior["store"] = JsonNode.FromString("locker");
            interior["berths_slot"] = berthsSlot;
            interior["rooms"] = rooms;
            interior["exits"] = JsonNode.NewArray();
            interior["gauges"] = gauges;
            tmpl["interior"] = interior;

            return tmpl;
        }

        public static StudioWorkshopTariffReadinessReport AnalyzeWorkshopTariffReadiness(JsonNode doc)
        {
            var audit = AuditWorkshopTariff(doc);
            var rep = new StudioWorkshopTariffReadinessReport { Audit = audit };
            bool isObj = doc != null && doc.IsObject;
            var t = isObj && doc["tariff"].IsObject ? doc["tariff"] : null;

            rep.VersionValid = isObj && doc.ContainsKey("version") && doc.Int("version", 0) == 1;
            for (int i = 0; i < CanonicalTariffFields.Length; i++)
            {
                string k = CanonicalTariffFields[i].key;
                if (t == null || !t.ContainsKey(k))
                    rep.MissingFieldKeys.Add(k);
            }

            double costPt = t != null ? t.Double("cost_per_structural_point_repair", 100.0) : 100.0;
            double durPt = t != null ? t.Double("duration_ic_per_structural_point_repair", 36.0) : 36.0;
            double costSec = t != null ? t.Double("base_cost_reconstruct_section", 80000.0) : 80000.0;
            double durSec = t != null ? t.Double("base_duration_ic_reconstruct_section", 28800.0) : 28800.0;
            double costRep = t != null ? t.Double("cost_repair_component", 20000.0) : 20000.0;
            double durRep = t != null ? t.Double("duration_ic_repair_component", 7200.0) : 7200.0;
            double costRepl = t != null ? t.Double("labor_cost_replace_component", 40000.0) : 40000.0;
            double durRepl = t != null ? t.Double("duration_ic_replace_component", 14400.0) : 14400.0;

            int Hourly(double cost, double dur)
            {
                if (double.IsNaN(cost) || double.IsInfinity(cost) || double.IsNaN(dur) || double.IsInfinity(dur) || cost <= 0.0 || dur <= 0.0)
                    return 0;
                return (int)Math.Round((cost * 3600.0) / (dur * 100.0), MidpointRounding.AwayFromZero);
            }

            rep.StructuralCrPerHr = Hourly(costPt, durPt);
            rep.ReconstructCrPerHr = Hourly(costSec, durSec);
            rep.RepairCrPerHr = Hourly(costRep, durRep);
            rep.ReplaceCrPerHr = Hourly(costRepl, durRepl);

            int[] allRates = { rep.StructuralCrPerHr, rep.ReconstructCrPerHr, rep.RepairCrPerHr, rep.ReplaceCrPerHr };
            int posCount = 0;
            int minRate = int.MaxValue;
            int maxRate = 0;
            for (int i = 0; i < allRates.Length; i++)
            {
                if (allRates[i] > 0)
                {
                    posCount++;
                    if (allRates[i] < minRate) minRate = allRates[i];
                    if (allRates[i] > maxRate) maxRate = allRates[i];
                }
            }
            rep.HourlyRateSpreadPct = posCount >= 2 && minRate > 0
                ? (int)Math.Round(((maxRate - minRate) * 100.0) / minRate, MidpointRounding.AwayFromZero)
                : 0;

            rep.BayCeilingHeadroomCr = Math.Round(audit.BayCeilingCr - audit.RefitMaxCr, 2, MidpointRounding.AwayFromZero);
            rep.BayCeilingUtilizationPct = audit.BayCeilingCr > 0.0
                ? (int)Math.Round((audit.RefitMaxCr / audit.BayCeilingCr) * 100.0, MidpointRounding.AwayFromZero)
                : 0;
            double maxDur = 0.0;
            for (int i = 0; i < audit.Estimates.Count; i++)
                if (audit.Estimates[i].BaseDurationHours > maxDur) maxDur = audit.Estimates[i].BaseDurationHours;
            rep.MaxArchetypeDurationHours = maxDur;

            rep.AutoFixableCount = audit.ErrorCount + (!rep.VersionValid ? 1 : 0) + rep.MissingFieldKeys.Count;
            int rawScore = 100
                - audit.ErrorCount * 20
                - (!rep.VersionValid ? 15 : 0)
                - rep.MissingFieldKeys.Count * 5
                - (rep.HourlyRateSpreadPct > 100 ? 10 : 0)
                - (rep.MaxArchetypeDurationHours > 24.0 ? 10 : 0);
            rep.ReadinessScore = Math.Max(0, Math.Min(100, rawScore));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = audit.ErrorCount == 0 && rep.VersionValid && rep.MissingFieldKeys.Count == 0 && rep.ReadinessScore >= 80;

            if (rep.AutoFixableCount > 0)
                rep.NextPriorityAction = $"Heal {rep.AutoFixableCount} workshop tariff compliance issue(s)";
            else if (rep.MaxArchetypeDurationHours > 24.0)
                rep.NextPriorityAction = "Tune turnaround durations below 24 IC hr";
            else if (rep.HourlyRateSpreadPct > 100)
                rep.NextPriorityAction = "Review hourly labor rate skew across repair tiers";
            else
                rep.NextPriorityAction = "Workshop tariff compliance checks passed";

            return rep;
        }

        public static StudioWorkshopTariffHealResult HealWorkshopTariffCompliance(JsonNode doc)
        {
            var before = AnalyzeWorkshopTariffReadiness(doc);
            int beforeScore = before.ReadinessScore;
            if (doc == null || !doc.IsObject)
            {
                return new StudioWorkshopTariffHealResult
                {
                    Doc = doc,
                    Changed = false,
                    BeforeScore = beforeScore,
                    AfterScore = beforeScore,
                    Summary = "Workshop tariff is already compliant (0 fixes needed)."
                };
            }

            var next = doc.Clone();
            bool versionFixed = false;
            int missingFieldsAdded = 0;
            int ratesRepaired = 0;
            bool multiplierBandFixed = false;
            bool bayCeilingClamped = false;

            if (!next.ContainsKey("version") || next.Int("version", 0) != 1)
            {
                next["version"] = JsonNode.FromLong(1L);
                versionFixed = true;
            }
            if (!next["tariff"].IsObject) next["tariff"] = JsonNode.NewObject();
            var t = next["tariff"];

            for (int i = 0; i < CanonicalTariffFields.Length; i++)
            {
                string key = CanonicalTariffFields[i].key;
                if (!t.ContainsKey(key))
                {
                    t[key] = JsonNode.FromLong(CanonicalTariffFields[i].fallback);
                    missingFieldsAdded++;
                }
            }

            for (int i = 0; i < CanonicalTariffFields.Length; i++)
            {
                string key = CanonicalTariffFields[i].key;
                if (key == "labor_cost_replace_component" || key == "min_multiplier_permille" || key == "max_multiplier_permille")
                    continue;
                double val = t.Double(key, 0.0);
                if (double.IsNaN(val) || double.IsInfinity(val) || val <= 0.0)
                {
                    t[key] = JsonNode.FromLong(CanonicalTariffFields[i].fallback);
                    ratesRepaired++;
                }
                else if (val > CanonicalTariffFields[i].maxVal)
                {
                    t[key] = JsonNode.FromLong(CanonicalTariffFields[i].maxVal);
                    ratesRepaired++;
                }
            }

            long replCost = (long)Math.Round(t.Double("labor_cost_replace_component", 0.0), MidpointRounding.AwayFromZero);
            if (replCost <= 0L)
            {
                replCost = 40000L;
                t["labor_cost_replace_component"] = JsonNode.FromLong(replCost);
                ratesRepaired++;
            }
            else if (replCost > BayMaxFeeMinor)
            {
                replCost = BayMaxFeeMinor;
                t["labor_cost_replace_component"] = JsonNode.FromLong(replCost);
                bayCeilingClamped = true;
            }

            long minMult = (long)Math.Round(t.Double("min_multiplier_permille", 0.0), MidpointRounding.AwayFromZero);
            if (minMult <= 0L || minMult > 1000L)
            {
                minMult = 500L;
                t["min_multiplier_permille"] = JsonNode.FromLong(minMult);
                multiplierBandFixed = true;
            }

            long maxMult = (long)Math.Round(t.Double("max_multiplier_permille", 0.0), MidpointRounding.AwayFromZero);
            long legalMaxMult = Math.Min(MaxTariffMultiplierPermille, Math.Max(1000L, (BayMaxFeeMinor * 1000L) / replCost));
            if (maxMult < 1000L)
            {
                t["max_multiplier_permille"] = JsonNode.FromLong(legalMaxMult);
                multiplierBandFixed = true;
            }
            else if (maxMult > MaxTariffMultiplierPermille)
            {
                t["max_multiplier_permille"] = JsonNode.FromLong(legalMaxMult);
                multiplierBandFixed = true;
                bayCeilingClamped = true;
            }
            else if (maxMult > legalMaxMult)
            {
                t["max_multiplier_permille"] = JsonNode.FromLong(legalMaxMult);
                bayCeilingClamped = true;
            }

            int totalFixes = (versionFixed ? 1 : 0)
                + missingFieldsAdded
                + ratesRepaired
                + (multiplierBandFixed ? 1 : 0)
                + (bayCeilingClamped ? 1 : 0);

            if (totalFixes == 0)
            {
                return new StudioWorkshopTariffHealResult
                {
                    Doc = doc,
                    Changed = false,
                    BeforeScore = beforeScore,
                    AfterScore = beforeScore,
                    Summary = "Workshop tariff is already compliant (0 fixes needed)."
                };
            }

            var after = AnalyzeWorkshopTariffReadiness(next);
            var summaryParts = new List<string>();
            if (versionFixed) summaryParts.Add("set version=1");
            if (missingFieldsAdded > 0) summaryParts.Add($"filled {missingFieldsAdded} missing field(s)");
            if (ratesRepaired > 0) summaryParts.Add($"repaired {ratesRepaired} rate(s)");
            if (multiplierBandFixed) summaryParts.Add("normalized multiplier band");
            if (bayCeilingClamped) summaryParts.Add("clamped bay fee ceiling");

            return new StudioWorkshopTariffHealResult
            {
                Doc = next,
                Changed = true,
                TotalFixes = totalFixes,
                VersionFixed = versionFixed,
                MissingFieldsAdded = missingFieldsAdded,
                RatesRepaired = ratesRepaired,
                MultiplierBandFixed = multiplierBandFixed,
                BayCeilingClamped = bayCeilingClamped,
                BeforeScore = beforeScore,
                AfterScore = after.ReadinessScore,
                Summary = $"Healed workshop tariff ({string.Join(", ", summaryParts)}): {beforeScore}% -> {after.ReadinessScore}% (Grade {after.Grade})."
            };
        }

        public static StudioCabTemplatesReadinessReport AnalyzeCabTemplatesReadiness(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> units = null)
        {
            var audit = AuditCabTemplates(doc, units);
            var rep = new StudioCabTemplatesReadinessReport { Audit = audit };
            bool isObj = doc != null && doc.IsObject;
            rep.VersionValid = isObj && doc.ContainsKey("version") && doc.Int("version", 0) == CabTemplatesVersion;

            var templates = isObj && doc["templates"].IsObject ? doc["templates"].AsObject() : null;
            if (templates != null)
            {
                foreach (var kv in templates)
                {
                    if (!KnownCabTemplateKeys.Contains(kv.Key))
                        rep.UnknownTemplateClasses.Add(kv.Key);
                }
                rep.UnknownTemplateClasses.Sort(StringComparer.Ordinal);
            }

            var unitClassById = new Dictionary<string, string>(StringComparer.Ordinal);
            int eligibleCount = 0;
            if (units != null)
            {
                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    if (u == null || string.IsNullOrEmpty(u.UnitId)) continue;
                    unitClassById[u.UnitId] = u.UnitClass ?? string.Empty;
                    if (!u.IsShip && IsGroundCabEligible(u.UnitId))
                        eligibleCount++;
                }
            }
            rep.EligibleGroundUnitCount = eligibleCount;
            rep.FleetCoveragePct = eligibleCount > 0
                ? (int)Math.Round(((eligibleCount - audit.UncoveredGroundUnits.Count) * 100.0) / eligibleCount, MidpointRounding.AwayFromZero)
                : 100;

            var misclassifiedSet = new HashSet<string>(StringComparer.Ordinal);
            if (templates != null)
            {
                for (int k = 0; k < CanonicalCabKeys.Length; k++)
                {
                    string key = CanonicalCabKeys[k];
                    if (!templates.TryGetValue(key, out var tmpl) || !tmpl.IsObject || !tmpl["applies"].IsArray) continue;
                    var arr = tmpl["applies"].AsArray();
                    for (int i = 0; i < arr.Count; i++)
                    {
                        string uid = arr[i].Kind == JsonKind.String ? arr[i].AsString().Trim() : string.Empty;
                        if (string.IsNullOrEmpty(uid)) continue;
                        bool walker = IsWalkerCabUnit(uid, unitClassById);
                        if ((key == "armour_cab" && walker) || (key == "walker_cab" && !walker))
                            misclassifiedSet.Add(uid);
                    }
                }
            }
            foreach (string uid in misclassifiedSet) rep.MisclassifiedUnits.Add(uid);
            rep.MisclassifiedUnits.Sort(StringComparer.Ordinal);

            if (audit.Rows.Count > 0)
            {
                int minMargin = audit.Rows[0].CargoMarginKg;
                for (int i = 0; i < audit.Rows.Count; i++)
                {
                    if (audit.Rows[i].CargoMarginKg < minMargin) minMargin = audit.Rows[i].CargoMarginKg;
                    if (audit.Rows[i].RoomCount == 0) rep.EmptyRoomTemplates.Add(audit.Rows[i].TemplateKey);
                }
                rep.MinCargoMarginKg = minMargin;
                rep.EmptyRoomTemplates.Sort(StringComparer.Ordinal);
            }

            int payloadAndAnchorCount = 0;
            for (int i = 0; i < audit.Findings.Count; i++)
            {
                string code = audit.Findings[i].Code;
                if (code == "PAYLOAD_UNDER_OCCUPANT" || code == "MISSING_INTERIOR_ANCHORS")
                    payloadAndAnchorCount++;
            }
            rep.AutoFixableCount = (!rep.VersionValid ? 1 : 0)
                + rep.UnknownTemplateClasses.Count
                + audit.DuplicateUnits.Count
                + rep.MisclassifiedUnits.Count
                + audit.UncoveredGroundUnits.Count
                + payloadAndAnchorCount
                + rep.EmptyRoomTemplates.Count;

            bool missingVersionKey = !isObj || !doc.ContainsKey("version");
            int rawScore = 100
                - audit.ErrorCount * 20
                - audit.WarningCount * 8
                - (missingVersionKey ? 10 : 0)
                - rep.MisclassifiedUnits.Count * 6
                - rep.EmptyRoomTemplates.Count * 8;
            rep.ReadinessScore = Math.Max(0, Math.Min(100, rawScore));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = audit.ErrorCount == 0
                && rep.VersionValid
                && audit.UncoveredGroundUnits.Count == 0
                && rep.MisclassifiedUnits.Count == 0
                && rep.EmptyRoomTemplates.Count == 0
                && rep.ReadinessScore >= 80;

            if (rep.AutoFixableCount > 0)
                rep.NextPriorityAction = $"Heal {rep.AutoFixableCount} cab template compliance issue(s) in 1 click";
            else if (audit.Findings.Exists(f => f.Code == "EMPTY_TEMPLATE_APPLIES"))
                rep.NextPriorityAction = "Assign designs to empty cab template(s) or verify fleet catalog";
            else
                rep.NextPriorityAction = "Cab template fleet coverage checks passed";

            return rep;
        }

        public static StudioCabTemplatesHealResult HealCabTemplatesFull(
            JsonNode doc,
            IReadOnlyList<StudioUnitCatalogEntry> units = null)
        {
            var before = AnalyzeCabTemplatesReadiness(doc, units);
            int beforeScore = before.ReadinessScore;
            if (doc == null || !doc.IsObject)
            {
                return new StudioCabTemplatesHealResult
                {
                    Doc = doc,
                    Changed = false,
                    BeforeScore = beforeScore,
                    AfterScore = beforeScore,
                    Summary = "Cab templates are already compliant (0 fixes needed)."
                };
            }

            var next = doc.Clone();
            bool versionFixed = false;
            int unknownClassesRemoved = 0;
            int migratedFromUnknown = 0;
            int templatesSynthesized = 0;
            int duplicatesRemoved = 0;
            int misclassifiedReassigned = 0;
            int uncoveredAssigned = 0;
            int payloadCeilingsRaised = 0;
            int interiorsSeeded = 0;
            int anchorsRepaired = 0;

            if (!next.ContainsKey("version") || next.Int("version", 0) != CabTemplatesVersion)
            {
                next["version"] = JsonNode.FromLong(CabTemplatesVersion);
                versionFixed = true;
            }
            if (!next["templates"].IsObject) next["templates"] = JsonNode.NewObject();
            var templates = next["templates"].AsObject();

            var unitClassById = new Dictionary<string, string>(StringComparer.Ordinal);
            if (units != null)
            {
                for (int i = 0; i < units.Count; i++)
                {
                    if (units[i] != null && !string.IsNullOrEmpty(units[i].UnitId))
                        unitClassById[units[i].UnitId] = units[i].UnitClass ?? string.Empty;
                }
            }
            Func<string, string> canonicalKeyFor = uid => IsWalkerCabUnit(uid, unitClassById) ? "walker_cab" : "armour_cab";

            // Stage 2: Remove unknown template classes and harvest their units
            var harvestedFromUnknown = new List<string>();
            var unknownKeys = new List<string>();
            foreach (var kv in templates)
            {
                if (!KnownCabTemplateKeys.Contains(kv.Key)) unknownKeys.Add(kv.Key);
            }
            unknownKeys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < unknownKeys.Count; i++)
            {
                string uk = unknownKeys[i];
                var tmpl = templates[uk];
                if (tmpl.IsObject && tmpl["applies"].IsArray)
                {
                    var arr = tmpl["applies"].AsArray();
                    for (int j = 0; j < arr.Count; j++)
                    {
                        string uid = arr[j].Kind == JsonKind.String ? arr[j].AsString().Trim() : string.Empty;
                        if (!string.IsNullOrEmpty(uid)) harvestedFromUnknown.Add(uid);
                    }
                }
                templates.Remove(uk);
                unknownClassesRemoved++;
            }

            // Stage 3: Two-pass canonical deduplication, misclassification re-routing, and uncovered assignment
            var claimed = new HashSet<string>(StringComparer.Ordinal);
            var keptByKey = new Dictionary<string, List<string>>(StringComparer.Ordinal)
            {
                ["armour_cab"] = new List<string>(),
                ["walker_cab"] = new List<string>()
            };
            var wrongByKey = new Dictionary<string, List<string>>(StringComparer.Ordinal)
            {
                ["armour_cab"] = new List<string>(),
                ["walker_cab"] = new List<string>()
            };
            var queuedByKey = new Dictionary<string, List<string>>(StringComparer.Ordinal)
            {
                ["armour_cab"] = new List<string>(),
                ["walker_cab"] = new List<string>()
            };

            // Pass 3a: Claim in-place canonical units
            for (int k = 0; k < CanonicalCabKeys.Length; k++)
            {
                string key = CanonicalCabKeys[k];
                if (!templates.TryGetValue(key, out var tmpl) || !tmpl.IsObject || !tmpl["applies"].IsArray) continue;
                var arr = tmpl["applies"].AsArray();
                for (int i = 0; i < arr.Count; i++)
                {
                    string uid = arr[i].Kind == JsonKind.String ? arr[i].AsString().Trim() : string.Empty;
                    if (string.IsNullOrEmpty(uid)) continue;
                    if (string.Equals(canonicalKeyFor(uid), key, StringComparison.Ordinal))
                    {
                        if (!claimed.Add(uid)) duplicatesRemoved++;
                        else keptByKey[key].Add(uid);
                    }
                    else
                    {
                        wrongByKey[key].Add(uid);
                    }
                }
            }

            // Pass 3b: Resolve wrong-template units
            for (int k = 0; k < CanonicalCabKeys.Length; k++)
            {
                string key = CanonicalCabKeys[k];
                var wrongList = wrongByKey[key];
                for (int i = 0; i < wrongList.Count; i++)
                {
                    string uid = wrongList[i];
                    if (!claimed.Add(uid)) duplicatesRemoved++;
                    else
                    {
                        queuedByKey[canonicalKeyFor(uid)].Add(uid);
                        misclassifiedReassigned++;
                    }
                }
            }

            // Pass 3c: Route units harvested from removed unknown classes
            harvestedFromUnknown.Sort(StringComparer.Ordinal);
            for (int i = 0; i < harvestedFromUnknown.Count; i++)
            {
                string uid = harvestedFromUnknown[i];
                if (!claimed.Add(uid)) duplicatesRemoved++;
                else
                {
                    queuedByKey[canonicalKeyFor(uid)].Add(uid);
                    migratedFromUnknown++;
                }
            }

            // Pass 3d: Route uncovered ground units from catalog
            var sortedUncovered = new List<string>(before.Audit.UncoveredGroundUnits);
            sortedUncovered.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedUncovered.Count; i++)
            {
                string uid = sortedUncovered[i];
                if (!claimed.Add(uid)) continue;
                queuedByKey[canonicalKeyFor(uid)].Add(uid);
                uncoveredAssigned++;
            }

            // Pass 3e: Flush queued units into canonical templates
            for (int k = 0; k < CanonicalCabKeys.Length; k++)
            {
                string key = CanonicalCabKeys[k];
                var queue = queuedByKey[key];
                queue.Sort(StringComparer.Ordinal);
                if (!templates.ContainsKey(key))
                {
                    if (queue.Count == 0) continue;
                    templates[key] = BuildCanonicalCabTemplate(key);
                    templatesSynthesized++;
                }
                var tmpl = templates[key];
                if (!tmpl.IsObject) continue;
                var finalApplies = new List<string>(keptByKey[key].Count + queue.Count);
                finalApplies.AddRange(keptByKey[key]);
                finalApplies.AddRange(queue);

                var origApplies = new List<string>();
                if (tmpl["applies"].IsArray)
                {
                    var oArr = tmpl["applies"].AsArray();
                    for (int i = 0; i < oArr.Count; i++)
                    {
                        string s = oArr[i].Kind == JsonKind.String ? oArr[i].AsString().Trim() : string.Empty;
                        if (!string.IsNullOrEmpty(s)) origApplies.Add(s);
                    }
                }
                bool changedApplies = !tmpl["applies"].IsArray || finalApplies.Count != origApplies.Count;
                if (!changedApplies)
                {
                    for (int i = 0; i < finalApplies.Count; i++)
                    {
                        if (!string.Equals(finalApplies[i], origApplies[i], StringComparison.Ordinal))
                        {
                            changedApplies = true;
                            break;
                        }
                    }
                }
                if (changedApplies)
                {
                    var arrNode = JsonNode.NewArray();
                    for (int i = 0; i < finalApplies.Count; i++) arrNode.Add(JsonNode.FromString(finalApplies[i]));
                    tmpl["applies"] = arrNode;
                }
            }

            // Stages 4 & 5: Payload ceiling floor & interior rooms/anchors
            var remainingKeys = new List<string>(templates.Keys);
            remainingKeys.Sort(StringComparer.Ordinal);
            for (int k = 0; k < remainingKeys.Count; k++)
            {
                string key = remainingKeys[k];
                var tmpl = templates[key];
                if (!tmpl.IsObject) continue;

                if (!tmpl["logistics"].IsObject) tmpl["logistics"] = JsonNode.NewObject();
                var logi = tmpl["logistics"];
                int berths = Math.Max(1, logi.Int("berths", 1));
                int occKg = Math.Max(50, logi.Int("occupant_allowance_kg", 100));
                int ceilKg = logi.Int("payload_ceiling_kg", 220);
                int minNeeded = berths * occKg;
                if (ceilKg < minNeeded)
                {
                    logi["payload_ceiling_kg"] = JsonNode.FromLong(minNeeded + 120L);
                    payloadCeilingsRaised++;
                }

                if (!tmpl["interior"].IsObject) tmpl["interior"] = JsonNode.NewObject();
                var interior = tmpl["interior"];
                var rooms = interior["rooms"].AsArray();
                var roomIdList = new List<string>();
                var roomIds = new HashSet<string>(StringComparer.Ordinal);
                if (rooms != null)
                {
                    for (int r = 0; r < rooms.Count; r++)
                    {
                        if (!rooms[r].IsObject) continue;
                        string rid = rooms[r].Str("id", string.Empty).Trim();
                        if (!string.IsNullOrEmpty(rid) && roomIds.Add(rid))
                            roomIdList.Add(rid);
                    }
                }
                bool seededNow = false;
                if (roomIdList.Count == 0)
                {
                    var canon = BuildCanonicalCabTemplate(key == "walker_cab" ? "walker_cab" : "armour_cab");
                    interior["rooms"] = canon["interior"]["rooms"];
                    if (!interior.ContainsKey("exits")) interior["exits"] = JsonNode.NewArray();
                    if (!interior.ContainsKey("gauges")) interior["gauges"] = canon["interior"]["gauges"];
                    roomIdList.Add("cab");
                    roomIdList.Add("locker");
                    roomIds.Add("cab");
                    roomIds.Add("locker");
                    interiorsSeeded++;
                    seededNow = true;
                }
                string firstRoomId = roomIdList[0];
                string secondRoomId = roomIdList.Count > 1 ? roomIdList[1] : firstRoomId;
                string spaceId = interior.Str("space", string.Empty).Trim();
                string storeId = interior.Str("store", string.Empty).Trim();
                if ((!string.IsNullOrEmpty(spaceId) && !roomIds.Contains(spaceId)) || (seededNow && string.IsNullOrEmpty(spaceId)))
                {
                    interior["space"] = JsonNode.FromString(firstRoomId);
                    anchorsRepaired++;
                }
                if ((!string.IsNullOrEmpty(storeId) && !roomIds.Contains(storeId)) || (seededNow && string.IsNullOrEmpty(storeId)))
                {
                    interior["store"] = JsonNode.FromString(secondRoomId);
                    anchorsRepaired++;
                }
            }

            int totalFixes = (versionFixed ? 1 : 0)
                + unknownClassesRemoved
                + templatesSynthesized
                + duplicatesRemoved
                + misclassifiedReassigned
                + uncoveredAssigned
                + payloadCeilingsRaised
                + interiorsSeeded
                + anchorsRepaired;

            if (totalFixes == 0)
            {
                return new StudioCabTemplatesHealResult
                {
                    Doc = doc,
                    Changed = false,
                    BeforeScore = beforeScore,
                    AfterScore = beforeScore,
                    Summary = "Cab templates are already compliant (0 fixes needed)."
                };
            }

            var after = AnalyzeCabTemplatesReadiness(next, units);
            var summaryParts = new List<string>();
            if (versionFixed) summaryParts.Add("set version=1");
            if (unknownClassesRemoved > 0) summaryParts.Add($"migrated {unknownClassesRemoved} unknown class(es)");
            if (templatesSynthesized > 0) summaryParts.Add($"synthesized {templatesSynthesized} template(s)");
            if (duplicatesRemoved > 0) summaryParts.Add($"deduplicated {duplicatesRemoved} unit(s)");
            if (misclassifiedReassigned > 0) summaryParts.Add($"re-routed {misclassifiedReassigned} misclassified unit(s)");
            if (uncoveredAssigned > 0) summaryParts.Add($"assigned {uncoveredAssigned} uncovered unit(s)");
            if (payloadCeilingsRaised > 0) summaryParts.Add($"raised {payloadCeilingsRaised} payload ceiling(s)");
            if (interiorsSeeded > 0) summaryParts.Add($"seeded {interiorsSeeded} cab interior(s)");
            if (anchorsRepaired > 0) summaryParts.Add($"repaired {anchorsRepaired} anchor(s)");

            return new StudioCabTemplatesHealResult
            {
                Doc = next,
                Changed = true,
                TotalFixes = totalFixes,
                VersionFixed = versionFixed,
                UnknownClassesRemoved = unknownClassesRemoved,
                MigratedFromUnknown = migratedFromUnknown,
                TemplatesSynthesized = templatesSynthesized,
                DuplicatesRemoved = duplicatesRemoved,
                MisclassifiedReassigned = misclassifiedReassigned,
                UncoveredAssigned = uncoveredAssigned,
                PayloadCeilingsRaised = payloadCeilingsRaised,
                InteriorsSeeded = interiorsSeeded,
                AnchorsRepaired = anchorsRepaired,
                BeforeScore = beforeScore,
                AfterScore = after.ReadinessScore,
                Summary = $"Healed cab fleet compliance ({string.Join(", ", summaryParts)}): {beforeScore}% -> {after.ReadinessScore}% (Grade {after.Grade})."
            };
        }
    }
}
