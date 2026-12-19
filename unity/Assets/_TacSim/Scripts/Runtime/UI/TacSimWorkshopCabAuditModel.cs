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
    }
}
