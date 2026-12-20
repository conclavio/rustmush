// Unity Content Studio Mineral Resource Table Cross-Reference Auditor &
// Doc 20 Mining Tool Sortie Endurance Calculator — parity with
// web/src/lib/content/resource-tool-audit.ts (PR 48).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioResourceAuditFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string ResourceId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioResourceCrossRefRow
    {
        public string Id = string.Empty;
        public string Code = string.Empty;
        public string Label = string.Empty;
        public string Family = string.Empty;
        public int Scale;
        public int? AvgRefPriceCr;
        public readonly List<string> LinkedGoods = new List<string>();
    }

    public sealed class StudioResourceTableAuditReport
    {
        public int ResourceCount;
        public int CoveredFamilyCount;
        public int OrphanFamilyCount;
        public readonly List<StudioResourceCrossRefRow> Rows = new List<StudioResourceCrossRefRow>();
        public readonly List<StudioResourceAuditFinding> Findings = new List<StudioResourceAuditFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public sealed class StudioToolSortieFinding
    {
        public string Severity = "warn";
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioToolSortieReport
    {
        public string ToolId = string.Empty;
        public string Label = string.Empty;
        public string RoleKind = "unknown";
        public int MaxCyclesOnRefBattery;
        public double SortieHoursOnRefBattery;
        public double RichYieldTonnesPerHour;
        public int RichYieldPerSortieT;
        public long UsableCapacityCu;
        public long ReserveFloorCu;
        public double FullRechargeHours;
        public double RegolithRangeKm;
        public double OutAndBackRadiusKm;
        public int DrillCyclesBeforeReserve;
        public int ScanSideM;
        public double ScanAreaKm2;
        public int SoundSideM;
        public double SoundAreaKm2;
        public int QuietSideM;
        public int ScansPerRefBattery;
        public int SoundingsPerRefBattery;
        public readonly List<StudioToolSortieFinding> Findings = new List<StudioToolSortieFinding>();
        public int ErrorCount;
        public int WarningCount;
    }

    public static class TacSimResourceToolAuditModel
    {
        private const double RefUsableBatteryCu = 95000.0;
        private const double RefDrillCycleCu = 2000.0;

        public static StudioResourceTableAuditReport AuditResourceTable(JsonNode doc, IReadOnlyList<StudioGoodEntry> goods = null)
        {
            var rep = new StudioResourceTableAuditReport();
            var list = doc != null && doc.IsObject ? doc["resources"].AsArray() : null;
            if (list == null) return rep;

            var goodsByFamily = new Dictionary<string, List<StudioGoodEntry>>(StringComparer.Ordinal);
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                {
                    var g = goods[i];
                    if (g == null || string.IsNullOrEmpty(g.Family)) continue;
                    if (!goodsByFamily.TryGetValue(g.Family, out var famList))
                    {
                        famList = new List<StudioGoodEntry>();
                        goodsByFamily[g.Family] = famList;
                    }
                    famList.Add(g);
                }
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenCodes = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                string id = r.Str("id", string.Empty).Trim();
                string code = r.Str("code", string.Empty).Trim();
                string label = r.Str("label", id).Trim();
                string family = r.Str("family", string.Empty).Trim();
                int scale = r.Int("scale", 0);
                string findingRid = !string.IsNullOrEmpty(id) ? id : code;

                if (!string.IsNullOrEmpty(id) && !seenIds.Add(id))
                    AddResFinding(rep, "error", "DUPLICATE_RESOURCE_ID", id, $"Duplicate resource id '{id}'.");

                if (!IsValidCode(code))
                    AddResFinding(rep, "warn", "INVALID_RESOURCE_CODE", findingRid, $"Resource '{label}' code '{code}' must be 2-4 uppercase alphanumeric characters.");

                string upper = code.ToUpperInvariant();
                if (!string.IsNullOrEmpty(upper) && !seenCodes.Add(upper))
                    AddResFinding(rep, "error", "DUPLICATE_RESOURCE_CODE", findingRid, $"Duplicate resource ticker code '{upper}'.");

                var row = new StudioResourceCrossRefRow { Id = id, Code = code, Label = label, Family = family, Scale = scale };
                if (goodsByFamily.TryGetValue(family, out var matched) && matched.Count > 0)
                {
                    rep.CoveredFamilyCount++;
                    double sum = 0.0;
                    for (int j = 0; j < matched.Count; j++)
                    {
                        row.LinkedGoods.Add(matched[j].Id);
                        sum += matched[j].ReferenceMajor;
                    }
                    row.AvgRefPriceCr = (int)Math.Round(sum / matched.Count, MidpointRounding.AwayFromZero);
                }
                else if (goods != null && goods.Count > 0)
                {
                    rep.OrphanFamilyCount++;
                    AddResFinding(rep, "warn", "ORPHAN_RESOURCE_FAMILY", id, $"Resource family '{family}' has no linked goods.");
                }
                rep.Rows.Add(row);
            }

            rep.ResourceCount = rep.Rows.Count;
            return rep;
        }

        public static JsonNode NormalizeResourceCodes(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var list = next["resources"].AsArray();
            if (list == null) return next;

            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                string orig = r.Str("code", string.Empty);
                string clean = SanitizeAlphaNum(orig.ToUpperInvariant());
                if (clean.Length < 2)
                {
                    string seed = SanitizeAlphaNum(r.Str("family", r.Str("id", "RES")).ToUpperInvariant());
                    clean = (seed.Length >= 3 ? seed.Substring(0, 3) : seed).PadRight(3, 'X');
                }
                else if (clean.Length > 4)
                {
                    clean = clean.Substring(0, 4);
                }
                string candidate = clean;
                int suffix = 2;
                while (used.Contains(candidate))
                {
                    string sfx = suffix.ToString();
                    suffix++;
                    int prefixLen = Math.Max(1, 4 - sfx.Length);
                    string prefix = clean.Length > prefixLen ? clean.Substring(0, prefixLen) : clean;
                    candidate = prefix + sfx;
                }
                used.Add(candidate);
                if (!string.Equals(candidate, orig, StringComparison.Ordinal))
                {
                    r["code"] = JsonNode.FromString(candidate);
                    fixedCount++;
                }
            }
            return fixedCount > 0 ? next : doc;
        }

        public static StudioToolSortieReport AnalyzeToolSortie(JsonNode doc)
        {
            var rep = new StudioToolSortieReport();
            if (doc == null || !doc.IsObject) return rep;
            rep.ToolId = doc.Str("id", "tool");
            rep.Label = doc.Str("label", rep.ToolId);
            var role = doc["role"];
            if (!role.IsObject) return rep;

            if (role["drill"].IsObject)
            {
                rep.RoleKind = "drill";
                var d = role["drill"];
                double cycleS = d.Double("cycle_s", 0.0);
                double energyCu = d.Double("energy_cu", 0.0);
                var y = d["yield_t"];
                int lean = y.IsObject ? y.Int("lean", 1) : 1;
                int fair = y.IsObject ? y.Int("fair", 2) : 2;
                int rich = y.IsObject ? y.Int("rich", 3) : 3;

                if (cycleS <= 0.0 || energyCu <= 0.0)
                    AddToolFinding(rep, "error", "NON_POSITIVE_DRILL_PARAM", "Drill cycle_s and energy_cu must be positive.");
                if (lean > fair || fair > rich)
                    AddToolFinding(rep, "warn", "NON_MONOTONIC_YIELD", $"Drill yields ({lean}/{fair}/{rich}) should increase monotonically.");

                double safeEnergy = Math.Max(1.0, energyCu);
                double safeCycle = Math.Max(1.0, cycleS);
                rep.MaxCyclesOnRefBattery = (int)Math.Floor(RefUsableBatteryCu / safeEnergy);
                rep.SortieHoursOnRefBattery = Math.Round((rep.MaxCyclesOnRefBattery * safeCycle) / 3600.0, 1, MidpointRounding.AwayFromZero);
                rep.RichYieldTonnesPerHour = Math.Round(rich / (safeCycle / 3600.0), 1, MidpointRounding.AwayFromZero);
                rep.RichYieldPerSortieT = rep.MaxCyclesOnRefBattery * Math.Max(0, rich);
            }
            else if (role["battery"].IsObject)
            {
                rep.RoleKind = "battery";
                var b = role["battery"];
                double cap = b.Double("capacity_cu", 0.0);
                double recharge = b.Double("bay_recharge_cu_per_ic_hour", 0.0);
                double driveCu = b.Double("drive_cu_per_nominal_cell", 15.0);
                int reservePm = b.Int("reserve_permille", 50);

                if (reservePm <= 0)
                    AddToolFinding(rep, "warn", "RESERVE_ZERO", "Reserve floor is 0 permille.");
                else if (reservePm > 300)
                    AddToolFinding(rep, "warn", "RESERVE_TOO_HIGH", $"Reserve floor ({reservePm} permille) exceeds 30%.");

                rep.ReserveFloorCu = (long)Math.Round(Math.Max(0.0, cap) * Math.Max(0, reservePm) / 1000.0, MidpointRounding.AwayFromZero);
                rep.UsableCapacityCu = Math.Max(0L, (long)Math.Round(cap, MidpointRounding.AwayFromZero) - rep.ReserveFloorCu);
                rep.FullRechargeHours = Math.Round(Math.Max(0.0, cap) / Math.Max(1.0, recharge), 2, MidpointRounding.AwayFromZero);
                if (rep.FullRechargeHours > 8.0)
                    AddToolFinding(rep, "warn", "SLOW_BAY_RECHARGE", $"Full recharge takes {rep.FullRechargeHours:0.#} hr.");

                double regolithCu = Math.Max(0.1, driveCu * 1.5);
                rep.RegolithRangeKm = Math.Round((rep.UsableCapacityCu / regolithCu) * 0.01, 1, MidpointRounding.AwayFromZero);
                rep.OutAndBackRadiusKm = Math.Round(rep.RegolithRangeKm / 2.0, 1, MidpointRounding.AwayFromZero);
                rep.DrillCyclesBeforeReserve = (int)Math.Floor(rep.UsableCapacityCu / RefDrillCycleCu);
            }
            else if (role["scanner"].IsObject)
            {
                rep.RoleKind = "scanner";
                var s = role["scanner"];
                int scanR = s.Int("scan_radius_cells", 0);
                int soundR = s.Int("sound_radius_cells", 0);
                int quietR = s.Int("quiet_radius_cells", 0);
                double scanCu = s.Double("scan_cu", 1000.0);
                double soundCu = s.Double("sound_cu", 2000.0);

                if (quietR > soundR)
                    AddToolFinding(rep, "error", "QUIET_EXCEEDS_SOUND_RADIUS", $"Quiet radius ({quietR}) exceeds sounding radius ({soundR}).");
                if (soundR > scanR)
                    AddToolFinding(rep, "warn", "SOUND_EXCEEDS_SCAN_RADIUS", $"Sounding radius ({soundR}) exceeds scan radius ({scanR}).");

                rep.ScanSideM = (2 * Math.Max(0, scanR) + 1) * 10;
                double scanKm = rep.ScanSideM / 1000.0;
                rep.ScanAreaKm2 = Math.Round(scanKm * scanKm, 2, MidpointRounding.AwayFromZero);
                rep.SoundSideM = (2 * Math.Max(0, soundR) + 1) * 10;
                double soundKm = rep.SoundSideM / 1000.0;
                rep.SoundAreaKm2 = Math.Round(soundKm * soundKm, 3, MidpointRounding.AwayFromZero);
                rep.QuietSideM = (2 * Math.Max(0, quietR) + 1) * 10;
                rep.ScansPerRefBattery = (int)Math.Floor(RefUsableBatteryCu / Math.Max(1.0, scanCu));
                rep.SoundingsPerRefBattery = (int)Math.Floor(RefUsableBatteryCu / Math.Max(1.0, soundCu));
            }

            return rep;
        }

        public static JsonNode NormalizeToolSortieParams(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["role"].IsObject) return doc;
            var next = doc.Clone();
            var role = next["role"];

            if (role["drill"].IsObject)
            {
                var d = role["drill"];
                if (d.Double("cycle_s", 0.0) <= 0.0) { d["cycle_s"] = JsonNode.FromLong(1800L); fixedCount++; }
                if (d.Double("energy_cu", 0.0) <= 0.0) { d["energy_cu"] = JsonNode.FromLong(2000L); fixedCount++; }
                if (d["yield_t"].IsObject)
                {
                    var y = d["yield_t"];
                    int rawLean = y.Int("lean", 1);
                    int rawFair = y.Int("fair", 2);
                    int rawRich = y.Int("rich", 3);
                    int[] sorted = { Math.Max(1, rawLean), Math.Max(1, rawFair), Math.Max(1, rawRich) };
                    Array.Sort(sorted);
                    if (rawLean != sorted[0] || rawFair != sorted[1] || rawRich != sorted[2])
                    {
                        y["lean"] = JsonNode.FromLong(sorted[0]);
                        y["fair"] = JsonNode.FromLong(sorted[1]);
                        y["rich"] = JsonNode.FromLong(sorted[2]);
                        fixedCount++;
                    }
                }
            }
            else if (role["battery"].IsObject)
            {
                var b = role["battery"];
                double rawCap = b.Double("capacity_cu", 0.0);
                double cap = rawCap > 0.0 ? rawCap : 100000.0;
                if (rawCap <= 0.0)
                {
                    b["capacity_cu"] = JsonNode.FromLong((long)cap);
                    fixedCount++;
                }
                double rawRecharge = b.Double("bay_recharge_cu_per_ic_hour", 0.0);
                if (rawRecharge <= 0.0 || cap / rawRecharge > 8.0)
                {
                    b["bay_recharge_cu_per_ic_hour"] = JsonNode.FromLong((long)Math.Ceiling(cap / 8.0));
                    fixedCount++;
                }
                int pm = b.Int("reserve_permille", 50);
                if (pm < 50 || pm > 250)
                {
                    b["reserve_permille"] = JsonNode.FromLong(Math.Max(50, Math.Min(250, pm == 0 ? 50 : pm)));
                    fixedCount++;
                }
            }
            else if (role["scanner"].IsObject)
            {
                var s = role["scanner"];
                int rawScanR = s.Int("scan_radius_cells", 48);
                int rawSoundR = s.Int("sound_radius_cells", 16);
                int rawQuietR = s.Int("quiet_radius_cells", 8);
                int scanR = Math.Max(4, rawScanR);
                if (scanR != rawScanR)
                {
                    s["scan_radius_cells"] = JsonNode.FromLong(scanR);
                    fixedCount++;
                }
                int soundR = Math.Max(2, rawSoundR);
                if (soundR > scanR)
                {
                    soundR = scanR;
                }
                if (soundR != rawSoundR)
                {
                    s["sound_radius_cells"] = JsonNode.FromLong(soundR);
                    fixedCount++;
                }
                int quietR = Math.Max(1, rawQuietR);
                if (quietR > soundR)
                {
                    quietR = Math.Max(1, soundR / 2);
                }
                if (quietR != rawQuietR)
                {
                    s["quiet_radius_cells"] = JsonNode.FromLong(quietR);
                    fixedCount++;
                }
            }
            return fixedCount > 0 ? next : doc;
        }

        private static bool IsValidCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length < 2 || code.Length > 4) return false;
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
            }
            return true;
        }

        private static string SanitizeAlphaNum(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) sb.Append(c);
            }
            return sb.ToString();
        }

        private static void AddResFinding(StudioResourceTableAuditReport rep, string sev, string code, string rid, string msg)
        {
            rep.Findings.Add(new StudioResourceAuditFinding { Severity = sev, Code = code, ResourceId = rid, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }

        private static void AddToolFinding(StudioToolSortieReport rep, string sev, string code, string msg)
        {
            rep.Findings.Add(new StudioToolSortieFinding { Severity = sev, Code = code, Message = msg });
            if (sev == "error") rep.ErrorCount++; else rep.WarningCount++;
        }

        public sealed class StudioMiningShiftReport
        {
            public int ShiftHours;
            public double SiteDistanceKm;
            public string Richness = "fair";
            public int HopperCapT;
            public int OrePriceCrPerT;
            public bool Reachable;
            public int TransitCu;
            public int UsableCu;
            public int CyclesPerSortie;
            public int TonnesPerSortie;
            public int EnergyPerSortieCu;
            public double BayTurnaroundMin;
            public double SortieCycleMin;
            public int SortiesPerShift;
            public int TotalTonnes;
            public double TonnesPerHour;
            public int GrossRevenueCr;
            public string LimitingFactor = "hopper";
        }

        public static JsonNode ApplyMiningToolPreset(JsonNode doc, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;
            var roleObj = JsonNode.NewObject();
            switch (presetId.Trim())
            {
                case "drill_mk1_core":
                {
                    var d = JsonNode.NewObject();
                    d["cycle_s"] = JsonNode.FromLong(1800);
                    d["rock_factor"] = JsonNode.FromLong(2);
                    d["energy_cu"] = JsonNode.FromLong(2000);
                    var y = JsonNode.NewObject();
                    y["lean"] = JsonNode.FromLong(1); y["fair"] = JsonNode.FromLong(2); y["rich"] = JsonNode.FromLong(3);
                    d["yield_t"] = y;
                    roleObj["drill"] = d;
                    break;
                }
                case "drill_fast_auger":
                {
                    var d = JsonNode.NewObject();
                    d["cycle_s"] = JsonNode.FromLong(1200);
                    d["rock_factor"] = JsonNode.FromLong(1);
                    d["energy_cu"] = JsonNode.FromLong(1600);
                    var y = JsonNode.NewObject();
                    y["lean"] = JsonNode.FromLong(1); y["fair"] = JsonNode.FromLong(2); y["rich"] = JsonNode.FromLong(4);
                    d["yield_t"] = y;
                    roleObj["drill"] = d;
                    break;
                }
                case "drill_deep_bore":
                {
                    var d = JsonNode.NewObject();
                    d["cycle_s"] = JsonNode.FromLong(2400);
                    d["rock_factor"] = JsonNode.FromLong(3);
                    d["energy_cu"] = JsonNode.FromLong(3200);
                    var y = JsonNode.NewObject();
                    y["lean"] = JsonNode.FromLong(2); y["fair"] = JsonNode.FromLong(4); y["rich"] = JsonNode.FromLong(6);
                    d["yield_t"] = y;
                    roleObj["drill"] = d;
                    break;
                }
                case "battery_mk1_pack":
                {
                    var b = JsonNode.NewObject();
                    b["capacity_cu"] = JsonNode.FromLong(100000);
                    b["bay_recharge_cu_per_ic_hour"] = JsonNode.FromLong(50000);
                    b["drive_cu_per_nominal_cell"] = JsonNode.FromLong(15);
                    b["reserve_permille"] = JsonNode.FromLong(50);
                    roleObj["battery"] = b;
                    break;
                }
                case "battery_rapid_bay":
                {
                    var b = JsonNode.NewObject();
                    b["capacity_cu"] = JsonNode.FromLong(80000);
                    b["bay_recharge_cu_per_ic_hour"] = JsonNode.FromLong(60000);
                    b["drive_cu_per_nominal_cell"] = JsonNode.FromLong(14);
                    b["reserve_permille"] = JsonNode.FromLong(80);
                    roleObj["battery"] = b;
                    break;
                }
                case "battery_long_haul":
                {
                    var b = JsonNode.NewObject();
                    b["capacity_cu"] = JsonNode.FromLong(160000);
                    b["bay_recharge_cu_per_ic_hour"] = JsonNode.FromLong(40000);
                    b["drive_cu_per_nominal_cell"] = JsonNode.FromLong(12);
                    b["reserve_permille"] = JsonNode.FromLong(100);
                    roleObj["battery"] = b;
                    break;
                }
                case "scanner_mk1_mast":
                {
                    var s = JsonNode.NewObject();
                    s["scan_s"] = JsonNode.FromLong(600);
                    s["scan_radius_cells"] = JsonNode.FromLong(48);
                    s["mast_cm"] = JsonNode.FromLong(250);
                    s["scan_cu"] = JsonNode.FromLong(1000);
                    s["sound_s"] = JsonNode.FromLong(1200);
                    s["sound_radius_cells"] = JsonNode.FromLong(16);
                    s["quiet_radius_cells"] = JsonNode.FromLong(8);
                    s["sound_cu"] = JsonNode.FromLong(2000);
                    roleObj["scanner"] = s;
                    break;
                }
                case "scanner_wide_sweep":
                {
                    var s = JsonNode.NewObject();
                    s["scan_s"] = JsonNode.FromLong(900);
                    s["scan_radius_cells"] = JsonNode.FromLong(64);
                    s["mast_cm"] = JsonNode.FromLong(350);
                    s["scan_cu"] = JsonNode.FromLong(1500);
                    s["sound_s"] = JsonNode.FromLong(1200);
                    s["sound_radius_cells"] = JsonNode.FromLong(20);
                    s["quiet_radius_cells"] = JsonNode.FromLong(10);
                    s["sound_cu"] = JsonNode.FromLong(2400);
                    roleObj["scanner"] = s;
                    break;
                }
                case "scanner_quiet_probe":
                {
                    var s = JsonNode.NewObject();
                    s["scan_s"] = JsonNode.FromLong(450);
                    s["scan_radius_cells"] = JsonNode.FromLong(32);
                    s["mast_cm"] = JsonNode.FromLong(180);
                    s["scan_cu"] = JsonNode.FromLong(750);
                    s["sound_s"] = JsonNode.FromLong(900);
                    s["sound_radius_cells"] = JsonNode.FromLong(12);
                    s["quiet_radius_cells"] = JsonNode.FromLong(10);
                    s["sound_cu"] = JsonNode.FromLong(1400);
                    roleObj["scanner"] = s;
                    break;
                }
                default:
                    return doc;
            }

            var next = doc.Clone();
            next["role"] = roleObj;
            return next;
        }

        public static StudioMiningShiftReport SimulateMiningShift(
            JsonNode doc,
            int shiftHours = 8,
            double siteDistanceKm = 2.0,
            string richness = "fair",
            int hopperCapT = 12,
            int orePriceCrPerT = 70)
        {
            int clampedShift = Math.Max(1, Math.Min(24, shiftHours));
            double clampedDist = Math.Max(0.5, Math.Min(25.0, Math.Round(siteDistanceKm, 1, MidpointRounding.AwayFromZero)));
            string cleanRich = richness == "lean" || richness == "rich" ? richness : "fair";
            int clampedHopper = Math.Max(2, Math.Min(100, hopperCapT));
            int clampedPrice = Math.Max(1, Math.Min(10000, orePriceCrPerT));

            double drillCycleS = 1800.0;
            double drillEnergyCu = 2000.0;
            int yieldLean = 1, yieldFair = 2, yieldRich = 3;

            double capacityCu = 100000.0;
            double bayRechargeCuPerHr = 50000.0;
            double driveCuPerCell = 15.0;
            int reservePm = 50;

            int scanS = 600, scanCu = 1000, soundS = 1200, soundCu = 2000;

            var role = doc != null && doc.IsObject ? doc["role"] : null;
            if (role != null && role.IsObject)
            {
                if (role["drill"].IsObject)
                {
                    var d = role["drill"];
                    double cs = d.Double("cycle_s", drillCycleS);
                    double ec = d.Double("energy_cu", drillEnergyCu);
                    drillCycleS = cs > 0.0 ? cs : drillCycleS;
                    drillEnergyCu = ec > 0.0 ? ec : drillEnergyCu;
                    var y = d["yield_t"];
                    if (y.IsObject)
                    {
                        int yl = y.Int("lean", yieldLean);
                        int yf = y.Int("fair", yieldFair);
                        int yr = y.Int("rich", yieldRich);
                        yieldLean = yl > 0 ? yl : yieldLean;
                        yieldFair = yf > 0 ? yf : yieldFair;
                        yieldRich = yr > 0 ? yr : yieldRich;
                    }
                }
                else if (role["battery"].IsObject)
                {
                    var b = role["battery"];
                    double cap = b.Double("capacity_cu", capacityCu);
                    double rech = b.Double("bay_recharge_cu_per_ic_hour", bayRechargeCuPerHr);
                    double drv = b.Double("drive_cu_per_nominal_cell", driveCuPerCell);
                    capacityCu = cap > 0.0 ? cap : capacityCu;
                    bayRechargeCuPerHr = rech > 0.0 ? rech : bayRechargeCuPerHr;
                    driveCuPerCell = drv > 0.0 ? drv : driveCuPerCell;
                    reservePm = Math.Max(0, Math.Min(900, b.Int("reserve_permille", reservePm)));
                }
                else if (role["scanner"].IsObject)
                {
                    var s = role["scanner"];
                    scanS = Math.Max(0, s.Int("scan_s", scanS));
                    scanCu = Math.Max(0, s.Int("scan_cu", scanCu));
                    soundS = Math.Max(0, s.Int("sound_s", soundS));
                    soundCu = Math.Max(0, s.Int("sound_cu", soundCu));
                }
            }

            double roundTripKm = Math.Round(clampedDist * 2.0, 1, MidpointRounding.AwayFromZero);
            double regolithCuPerKm = driveCuPerCell * 1.5 * 100.0;
            int transitCu = (int)Math.Round(roundTripKm * regolithCuPerKm, MidpointRounding.AwayFromZero);
            int reserveFloorCu = (int)Math.Round((capacityCu * reservePm) / 1000.0, MidpointRounding.AwayFromZero);
            int usableCu = Math.Max(0, (int)Math.Round(capacityCu, MidpointRounding.AwayFromZero) - reserveFloorCu);
            int surveyCu = scanCu + soundCu;
            bool reachable = usableCu > transitCu;

            int drillingBudgetCu = Math.Max(0, usableCu - transitCu - surveyCu);
            int maxCyclesByBattery = (int)Math.Floor(drillingBudgetCu / drillEnergyCu);
            int yieldPerCycle = cleanRich == "lean" ? yieldLean : cleanRich == "rich" ? yieldRich : yieldFair;
            int maxCyclesByHopper = (clampedHopper + yieldPerCycle - 1) / yieldPerCycle;
            int cyclesPerSortie = reachable ? Math.Min(maxCyclesByBattery, maxCyclesByHopper) : 0;
            int tonnesPerSortie = Math.Min(clampedHopper, cyclesPerSortie * yieldPerCycle);

            int transitTimeS = (int)Math.Round((roundTripKm * 1000.0) / 4.0, MidpointRounding.AwayFromZero);
            int workTimeS = scanS + soundS + cyclesPerSortie * (int)Math.Round(drillCycleS, MidpointRounding.AwayFromZero);
            int energyPerSortieCu = reachable ? transitCu + surveyCu + cyclesPerSortie * (int)Math.Round(drillEnergyCu, MidpointRounding.AwayFromZero) : 0;
            int rechargeTimeS = (int)Math.Round((energyPerSortieCu / bayRechargeCuPerHr) * 3600.0, MidpointRounding.AwayFromZero);
            int bayTurnaroundS = Math.Max(600, rechargeTimeS);
            int sortieCycleS = transitTimeS + workTimeS + bayTurnaroundS;

            double bayTurnaroundMin = Math.Round(bayTurnaroundS / 60.0, 1, MidpointRounding.AwayFromZero);
            double sortieCycleMin = Math.Round(sortieCycleS / 60.0, 1, MidpointRounding.AwayFromZero);
            int shiftSeconds = clampedShift * 3600;
            int sortiesPerShift = (reachable && cyclesPerSortie > 0 && sortieCycleS > 0) ? (shiftSeconds / sortieCycleS) : 0;
            int totalTonnes = sortiesPerShift * tonnesPerSortie;
            double tonnesPerHour = Math.Round(totalTonnes / (double)clampedShift, 1, MidpointRounding.AwayFromZero);
            int grossRevenueCr = totalTonnes * clampedPrice;
            string limit = !reachable ? "range" : maxCyclesByBattery < maxCyclesByHopper ? "battery" : "hopper";

            return new StudioMiningShiftReport
            {
                ShiftHours = clampedShift,
                SiteDistanceKm = clampedDist,
                Richness = cleanRich,
                HopperCapT = clampedHopper,
                OrePriceCrPerT = clampedPrice,
                Reachable = reachable,
                TransitCu = transitCu,
                UsableCu = usableCu,
                CyclesPerSortie = cyclesPerSortie,
                TonnesPerSortie = tonnesPerSortie,
                EnergyPerSortieCu = energyPerSortieCu,
                BayTurnaroundMin = bayTurnaroundMin,
                SortieCycleMin = sortieCycleMin,
                SortiesPerShift = sortiesPerShift,
                TotalTonnes = totalTonnes,
                TonnesPerHour = tonnesPerHour,
                GrossRevenueCr = grossRevenueCr,
                LimitingFactor = limit,
            };
        }

        public static JsonNode StampResourcePreset(
            JsonNode doc,
            string presetId,
            out string createdId,
            out string createdCode)
        {
            createdId = string.Empty;
            createdCode = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;

            string baseId, family, baseCode, label, note;
            switch (presetId.Trim())
            {
                case "raw_ore":
                    baseId = "tacsim.raw_ore"; family = "metals"; baseCode = "ORE";
                    label = "Raw metallic ore"; note = "Run-of-mine metallic ore linked to the metals family.";
                    break;
                case "refined_alloy":
                    baseId = "tacsim.alloy_billet"; family = "structural_alloys"; baseCode = "BIL";
                    label = "Refined alloy billet"; note = "Smelted structural alloy billet stock for yard layup.";
                    break;
                case "operational_spares":
                    baseId = "tacsim.field_spares"; family = "industrial_parts"; baseCode = "SPR";
                    label = "Field maintenance spares"; note = "Operational replacement parts linked to industrial_parts.";
                    break;
                default:
                    return doc;
            }

            var next = doc.Clone();
            if (!next["resources"].IsArray) next["resources"] = JsonNode.NewArray();
            var list = next["resources"].AsArray();
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            var usedCodes = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                if (!list[i].IsObject) continue;
                string id = list[i].Str("id", string.Empty).Trim();
                string code = list[i].Str("code", string.Empty).Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(id)) usedIds.Add(id);
                if (!string.IsNullOrEmpty(code)) usedCodes.Add(code);
            }

            createdId = baseId;
            int idSuffix = 2;
            while (usedIds.Contains(createdId)) createdId = $"{baseId}_{idSuffix++}";

            createdCode = baseCode;
            int codeSuffix = 2;
            while (usedCodes.Contains(createdCode))
            {
                string sfx = codeSuffix.ToString();
                codeSuffix++;
                int prefixLen = Math.Max(1, 4 - sfx.Length);
                string pref = baseCode.Length > prefixLen ? baseCode.Substring(0, prefixLen) : baseCode;
                createdCode = pref + sfx;
            }

            var row = JsonNode.NewObject();
            row["id"] = JsonNode.FromString(createdId);
            row["family"] = JsonNode.FromString(family);
            row["code"] = JsonNode.FromString(createdCode);
            row["label"] = JsonNode.FromString(label);
            row["scale"] = JsonNode.FromLong(0);
            row["note"] = JsonNode.FromString(note);
            list.Add(row);
            return next;
        }

        public static readonly double[] MiningBenchmarkDistancesKm = { 1.0, 2.5, 5.0 };
        public static readonly string[] MiningBenchmarkRichness = { "lean", "fair", "rich" };

        public sealed class StudioMiningBenchmarkCell
        {
            public double SiteDistanceKm;
            public string Richness = "fair";
            public bool Reachable;
            public int SortiesPerShift;
            public int TotalTonnes;
            public double TonnesPerHour;
            public int GrossRevenueCr;
            public string LimitingFactor = "hopper";
        }

        public sealed class StudioMiningPresetBenchmarkRow
        {
            public string PresetId = string.Empty;
            public string Label = string.Empty;
            public int ReachableCellCount;
            public double AvgTonnesPerHour;
            public int AvgShiftRevenueCr;
            public int PeakShiftRevenueCr;
        }

        public sealed class StudioMiningToolBenchmarkReport
        {
            public string RoleKind = "unknown";
            public int ShiftHours = 8;
            public int HopperCapT = 12;
            public int OrePriceCrPerT = 70;
            public readonly List<StudioMiningBenchmarkCell> Cells = new List<StudioMiningBenchmarkCell>();
            public int ReachableCellCount;
            public double AvgTonnesPerHour;
            public int AvgShiftRevenueCr;
            public int PeakShiftRevenueCr;
            public string BestCellLabel = string.Empty;
            public int RangeLimitedCount;
            public int BatteryLimitedCount;
            public int HopperLimitedCount;
            public string DominantBottleneck = "hopper";
            public readonly List<StudioMiningPresetBenchmarkRow> PresetBenchmarks = new List<StudioMiningPresetBenchmarkRow>();
            public string BestPresetId = string.Empty;
            public int BestPresetAvgRevenueCr;
            public int RevenueDeltaVsBestPresetCr;
            public int CurrentRank = 1;
            public int BenchmarkScore = 100;
            public string EfficiencyGrade = "A";
        }

        private static readonly (string id, string roleKind, string label)[] ToolPresetRegistry =
        {
            ("drill_mk1_core", "drill", "Mk1 Core Drill"),
            ("drill_fast_auger", "drill", "Fast Regolith Auger"),
            ("drill_deep_bore", "drill", "Deep-Rock Bore"),
            ("battery_mk1_pack", "battery", "Mk1 Rig Pack (100k)"),
            ("battery_rapid_bay", "battery", "Rapid-Charge Pack (80k)"),
            ("battery_long_haul", "battery", "Deep-Range Pack (160k)"),
            ("scanner_mk1_mast", "scanner", "Mk1 Survey Mast"),
            ("scanner_wide_sweep", "scanner", "Wide-Sweep Mast"),
            ("scanner_quiet_probe", "scanner", "Stealth Core Probe"),
        };

        private static void EvaluateNineCellEnvelope(
            JsonNode doc,
            int shiftHours,
            int hopperCapT,
            int orePriceCrPerT,
            List<StudioMiningBenchmarkCell> cells,
            out int reachableCount,
            out double avgTph,
            out int avgRevCr,
            out int peakRevCr,
            out string bestLabel,
            out int rangeLim,
            out int batLim,
            out int hopLim,
            out string dominant)
        {
            reachableCount = 0;
            int totalTonnesSum = 0;
            int totalRevSum = 0;
            peakRevCr = 0;
            bestLabel = string.Empty;
            rangeLim = 0;
            batLim = 0;
            hopLim = 0;

            for (int d = 0; d < MiningBenchmarkDistancesKm.Length; d++)
            {
                double dist = MiningBenchmarkDistancesKm[d];
                for (int r = 0; r < MiningBenchmarkRichness.Length; r++)
                {
                    string rich = MiningBenchmarkRichness[r];
                    var sim = SimulateMiningShift(doc, shiftHours, dist, rich, hopperCapT, orePriceCrPerT);
                    if (sim.Reachable) reachableCount++;
                    totalTonnesSum += sim.TotalTonnes;
                    totalRevSum += sim.GrossRevenueCr;
                    if (sim.GrossRevenueCr > peakRevCr)
                    {
                        peakRevCr = sim.GrossRevenueCr;
                        bestLabel = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.#}km {1}", dist, rich);
                    }
                    if (sim.LimitingFactor == "range") rangeLim++;
                    else if (sim.LimitingFactor == "battery") batLim++;
                    else hopLim++;

                    cells?.Add(new StudioMiningBenchmarkCell
                    {
                        SiteDistanceKm = dist,
                        Richness = rich,
                        Reachable = sim.Reachable,
                        SortiesPerShift = sim.SortiesPerShift,
                        TotalTonnes = sim.TotalTonnes,
                        TonnesPerHour = sim.TonnesPerHour,
                        GrossRevenueCr = sim.GrossRevenueCr,
                        LimitingFactor = sim.LimitingFactor,
                    });
                }
            }

            const int cellCount = 9;
            avgTph = Math.Round(totalTonnesSum / (double)(cellCount * shiftHours), 1, MidpointRounding.AwayFromZero);
            avgRevCr = (int)Math.Round(totalRevSum / (double)cellCount, MidpointRounding.AwayFromZero);
            dominant = (rangeLim >= batLim && rangeLim >= hopLim)
                ? "range"
                : batLim >= hopLim ? "battery" : "hopper";
        }

        public static StudioMiningToolBenchmarkReport BenchmarkMiningToolMatrix(
            JsonNode doc,
            int shiftHours = 8,
            int hopperCapT = 12,
            int orePriceCrPerT = 70)
        {
            int clampedShift = Math.Max(1, Math.Min(24, shiftHours));
            int clampedHopper = Math.Max(2, Math.Min(100, hopperCapT));
            int clampedPrice = Math.Max(1, Math.Min(10000, orePriceCrPerT));
            string roleKind = AnalyzeToolSortie(doc).RoleKind;

            var rep = new StudioMiningToolBenchmarkReport
            {
                RoleKind = roleKind,
                ShiftHours = clampedShift,
                HopperCapT = clampedHopper,
                OrePriceCrPerT = clampedPrice,
            };

            EvaluateNineCellEnvelope(
                doc, clampedShift, clampedHopper, clampedPrice, rep.Cells,
                out rep.ReachableCellCount, out rep.AvgTonnesPerHour, out rep.AvgShiftRevenueCr,
                out rep.PeakShiftRevenueCr, out rep.BestCellLabel,
                out rep.RangeLimitedCount, out rep.BatteryLimitedCount, out rep.HopperLimitedCount,
                out rep.DominantBottleneck);

            var seed = JsonNode.NewObject();
            seed["version"] = JsonNode.FromLong(1);
            seed["id"] = JsonNode.FromString("preset");
            seed["label"] = JsonNode.FromString("Preset");
            seed["role"] = JsonNode.NewObject();

            for (int i = 0; i < ToolPresetRegistry.Length; i++)
            {
                var p = ToolPresetRegistry[i];
                if (!string.Equals(p.roleKind, roleKind, StringComparison.Ordinal)) continue;
                var presetDoc = ApplyMiningToolPreset(seed, p.id);
                EvaluateNineCellEnvelope(
                    presetDoc, clampedShift, clampedHopper, clampedPrice, null,
                    out int pReach, out double pTph, out int pAvgRev, out int pPeakRev, out _,
                    out _, out _, out _, out _);
                rep.PresetBenchmarks.Add(new StudioMiningPresetBenchmarkRow
                {
                    PresetId = p.id,
                    Label = p.label,
                    ReachableCellCount = pReach,
                    AvgTonnesPerHour = pTph,
                    AvgShiftRevenueCr = pAvgRev,
                    PeakShiftRevenueCr = pPeakRev,
                });
            }

            rep.PresetBenchmarks.Sort((a, b) =>
            {
                int cmp = b.AvgShiftRevenueCr.CompareTo(a.AvgShiftRevenueCr);
                if (cmp != 0) return cmp;
                cmp = b.ReachableCellCount.CompareTo(a.ReachableCellCount);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.PresetId, b.PresetId);
            });

            if (rep.PresetBenchmarks.Count > 0)
            {
                rep.BestPresetId = rep.PresetBenchmarks[0].PresetId;
                rep.BestPresetAvgRevenueCr = rep.PresetBenchmarks[0].AvgShiftRevenueCr;
            }
            rep.RevenueDeltaVsBestPresetCr = rep.AvgShiftRevenueCr - rep.BestPresetAvgRevenueCr;

            int rank = 1;
            for (int i = 0; i < rep.PresetBenchmarks.Count; i++)
            {
                if (rep.PresetBenchmarks[i].AvgShiftRevenueCr > rep.AvgShiftRevenueCr) rank++;
            }
            rep.CurrentRank = rank;

            if (rep.BestPresetAvgRevenueCr <= 0)
            {
                rep.BenchmarkScore = rep.ReachableCellCount > 0 ? 100 : 0;
            }
            else
            {
                int revPct = Math.Min(100, (int)Math.Round(rep.AvgShiftRevenueCr * 100.0 / rep.BestPresetAvgRevenueCr, MidpointRounding.AwayFromZero));
                int reachPct = (int)Math.Round(rep.ReachableCellCount * 100.0 / rep.Cells.Count, MidpointRounding.AwayFromZero);
                rep.BenchmarkScore = Math.Max(0, Math.Min(100, (int)Math.Round(revPct * 0.7 + reachPct * 0.3, MidpointRounding.AwayFromZero)));
            }

            rep.EfficiencyGrade = rep.BenchmarkScore >= 90
                ? "A"
                : rep.BenchmarkScore >= 75
                    ? "B"
                    : rep.BenchmarkScore >= 55
                        ? "C"
                        : "D";
            return rep;
        }

        public static JsonNode ApplyOptimalMiningPreset(
            JsonNode doc,
            out string appliedPresetId,
            out int expectedGainCr,
            int shiftHours = 8,
            int hopperCapT = 12,
            int orePriceCrPerT = 70)
        {
            appliedPresetId = string.Empty;
            expectedGainCr = 0;
            if (doc == null || !doc.IsObject) return doc;
            var rep = BenchmarkMiningToolMatrix(doc, shiftHours, hopperCapT, orePriceCrPerT);
            if (string.IsNullOrEmpty(rep.BestPresetId) || rep.RevenueDeltaVsBestPresetCr >= 0) return doc;
            appliedPresetId = rep.BestPresetId;
            expectedGainCr = -rep.RevenueDeltaVsBestPresetCr;
            return ApplyMiningToolPreset(doc, rep.BestPresetId);
        }
    }
}
