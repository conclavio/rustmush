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

        // =========================================================================
        // Resource Table & Mining Tool Readiness Scorecards & 4-Stage Healers (PR 205)
        // =========================================================================

        public sealed class StudioResourceTableReadinessReport
        {
            public StudioResourceTableAuditReport Audit;
            public int ResourceCount;
            public int MissingMetadataCount;
            public int InvalidScaleCount;
            public readonly List<string> MissingGoodsFamilies = new List<string>();
            public int GoodsFamilyCoveragePct;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioResourceTableHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int RepairedMetadataRows;
            public int NormalizedScaleRows;
            public int NormalizedCodeRows;
            public int SynthesizedFamilyRows;
            public readonly List<string> SynthesizedFamilies = new List<string>();
            public int TotalActions;
            public int ScoreBefore;
            public int ScoreAfter;
            public string GradeBefore = "F";
            public string GradeAfter = "F";
            public string Summary = string.Empty;
        }

        public sealed class StudioMiningToolReadinessReport
        {
            public StudioToolSortieReport Sortie;
            public StudioMiningToolBenchmarkReport Benchmark;
            public bool MissingMetadata;
            public bool UnknownRole;
            public readonly List<string> RoleParamIssues = new List<string>();
            public bool UnroutableShift;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioMiningToolHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int RepairedMetadata;
            public int SynthesizedRole;
            public int RepairedRoleParams;
            public int NormalizedSortieFields;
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

        private static string HumanizeFamilyLabel(string family)
        {
            if (string.IsNullOrWhiteSpace(family)) return "Resource";
            var sb = new StringBuilder();
            bool startWord = true;
            for (int i = 0; i < family.Length; i++)
            {
                char ch = family[i];
                if (ch == '_' || ch == '-' || char.IsWhiteSpace(ch))
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                    startWord = true;
                }
                else
                {
                    sb.Append(startWord ? char.ToUpperInvariant(ch) : char.ToLowerInvariant(ch));
                    startWord = false;
                }
            }
            string s = sb.ToString().Trim();
            return string.IsNullOrEmpty(s) ? "Resource" : s;
        }

        private static string SanitizeSlug(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "resource";
            var sb = new StringBuilder(raw.Length);
            bool prevUnderscore = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = char.ToLowerInvariant(raw[i]);
                bool ok = (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_';
                if (ok) { sb.Append(ch); prevUnderscore = ch == '_'; }
                else if (!prevUnderscore) { sb.Append('_'); prevUnderscore = true; }
            }
            string s = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(s) ? "resource" : s;
        }

        private static bool IsScaleValid(JsonNode row)
        {
            if (row == null || !row.IsObject || !row.ContainsKey("scale") || row["scale"].IsNull) return true;
            var node = row["scale"];
            if (node.Kind == JsonKind.Int)
            {
                long v = node.AsLong();
                return v >= 0L && v <= 6L;
            }
            if (node.Kind == JsonKind.Float)
            {
                double v = node.AsDouble();
                return !double.IsNaN(v) && !double.IsInfinity(v) && Math.Abs(v - Math.Round(v)) < 1e-9 && v >= 0.0 && v <= 6.0;
            }
            return false;
        }

        public static StudioResourceTableReadinessReport AnalyzeResourceTableReadiness(
            JsonNode doc,
            IReadOnlyList<StudioGoodEntry> goods = null)
        {
            var audit = AuditResourceTable(doc, goods);
            var rep = new StudioResourceTableReadinessReport
            {
                Audit = audit,
                ResourceCount = audit.ResourceCount,
            };

            var presentFamilies = new HashSet<string>(StringComparer.Ordinal);
            var list = doc != null && doc.IsObject ? doc["resources"].AsArray() : null;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var r = list[i];
                    if (!r.IsObject) continue;
                    string id = r.Str("id", string.Empty).Trim();
                    string label = r.Str("label", string.Empty).Trim();
                    string family = r.Str("family", string.Empty).Trim();
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(label) || string.IsNullOrEmpty(family))
                        rep.MissingMetadataCount++;
                    if (!IsScaleValid(r))
                        rep.InvalidScaleCount++;
                    if (!string.IsNullOrEmpty(family))
                        presentFamilies.Add(family);
                }
            }

            var goodsFamiliesSet = new HashSet<string>(StringComparer.Ordinal);
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                {
                    string fam = (goods[i]?.Family ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(fam)) goodsFamiliesSet.Add(fam);
                }
            }
            var goodsFamilies = new List<string>(goodsFamiliesSet);
            goodsFamilies.Sort(StringComparer.Ordinal);

            int coveredGoodsFamilies = 0;
            for (int i = 0; i < goodsFamilies.Count; i++)
            {
                if (presentFamilies.Contains(goodsFamilies[i])) coveredGoodsFamilies++;
                else rep.MissingGoodsFamilies.Add(goodsFamilies[i]);
            }

            int invalidCodeWarnCount = 0;
            for (int i = 0; i < audit.Findings.Count; i++)
                if (audit.Findings[i].Code == "INVALID_RESOURCE_CODE") invalidCodeWarnCount++;

            rep.GoodsFamilyCoveragePct = goodsFamilies.Count == 0
                ? (rep.ResourceCount > 0 ? 100 : 0)
                : (int)Math.Round((coveredGoodsFamilies / (double)goodsFamilies.Count) * 100.0, MidpointRounding.AwayFromZero);

            rep.TotalErrors = audit.ErrorCount + rep.MissingMetadataCount + rep.InvalidScaleCount;
            rep.TotalWarnings = audit.WarningCount + rep.MissingGoodsFamilies.Count;
            rep.AutoFixableCount = rep.TotalErrors + invalidCodeWarnCount + rep.MissingGoodsFamilies.Count;
            rep.ReadinessScore = rep.ResourceCount == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.TotalErrors * 15 - rep.TotalWarnings * 6));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = rep.ResourceCount > 0 && rep.TotalErrors == 0 && rep.AutoFixableCount == 0 && rep.ReadinessScore >= 90;

            if (rep.ResourceCount == 0 && rep.MissingGoodsFamilies.Count > 0)
                rep.NextPriorityAction = $"Synthesize resource rows for {rep.MissingGoodsFamilies.Count} market goods family(s).";
            else if (rep.ResourceCount == 0)
                rep.NextPriorityAction = "Add mineral resource rows or stamp a resource preset.";
            else if (rep.MissingMetadataCount > 0)
                rep.NextPriorityAction = $"Repair missing id/family/label metadata on {rep.MissingMetadataCount} resource row(s).";
            else if (rep.InvalidScaleCount > 0)
                rep.NextPriorityAction = $"Normalize invalid decimal scale on {rep.InvalidScaleCount} resource row(s) to 0..6.";
            else if (audit.ErrorCount > 0)
                rep.NextPriorityAction = $"Deduplicate {audit.ErrorCount} colliding resource ID(s) / ticker code(s).";
            else if (invalidCodeWarnCount > 0)
                rep.NextPriorityAction = $"Format {invalidCodeWarnCount} invalid resource ticker code(s) to 2-4 uppercase alphanumeric chars.";
            else if (rep.MissingGoodsFamilies.Count > 0)
                rep.NextPriorityAction = $"Synthesize {rep.MissingGoodsFamilies.Count} missing resource row(s) for market families: {string.Join(", ", rep.MissingGoodsFamilies)}.";
            else if (audit.OrphanFamilyCount > 0)
                rep.NextPriorityAction = $"All {rep.ResourceCount} resource row(s) valid ({audit.OrphanFamilyCount} reserved family(s) awaiting market goods).";
            else
                rep.NextPriorityAction = $"All {rep.ResourceCount} resource row(s) pass Doc 10 ticker, scale, and market-family checks.";

            return rep;
        }

        public static StudioResourceTableHealResult HealResourceTable(
            JsonNode doc,
            IReadOnlyList<StudioGoodEntry> goods = null)
        {
            var before = AnalyzeResourceTableReadiness(doc, goods);
            if (doc == null || !doc.IsObject)
            {
                return new StudioResourceTableHealResult
                {
                    Doc = doc,
                    Changed = false,
                    ScoreBefore = before.ReadinessScore,
                    ScoreAfter = before.ReadinessScore,
                    GradeBefore = before.Grade,
                    GradeAfter = before.Grade,
                    Summary = "No resource table available to heal.",
                };
            }

            var workingDoc = doc.Clone();
            if (!workingDoc["resources"].IsArray) workingDoc["resources"] = JsonNode.NewArray();
            var list = workingDoc["resources"].AsArray();

            int repairedMetadataRows = 0;
            int normalizedScaleRows = 0;
            int normalizedCodeRows = 0;
            int synthesizedFamilyRows = 0;
            var synthesizedFamilies = new List<string>();

            // Stage 1: Repair missing id/family/label metadata & deduplicate IDs
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                bool rowChanged = false;
                string family = r.Str("family", string.Empty).Trim();
                string id = r.Str("id", string.Empty).Trim();
                string label = r.Str("label", string.Empty).Trim();

                if (string.IsNullOrEmpty(family))
                {
                    string stripped = id.StartsWith("tacsim.", StringComparison.Ordinal) ? id.Substring(7) : id;
                    family = !string.IsNullOrEmpty(id) ? SanitizeSlug(stripped) : $"resource_{i + 1}";
                    r["family"] = JsonNode.FromString(family);
                    rowChanged = true;
                }
                if (string.IsNullOrEmpty(id))
                {
                    id = "tacsim." + SanitizeSlug(family);
                    r["id"] = JsonNode.FromString(id);
                    rowChanged = true;
                }
                if (seenIds.Contains(id))
                {
                    int suffix = 2;
                    string cand = $"{id}_{suffix}";
                    while (seenIds.Contains(cand)) { suffix++; cand = $"{id}_{suffix}"; }
                    id = cand;
                    r["id"] = JsonNode.FromString(id);
                    rowChanged = true;
                }
                seenIds.Add(id);

                if (string.IsNullOrEmpty(label))
                {
                    string stripped = id.StartsWith("tacsim.", StringComparison.Ordinal) ? id.Substring(7) : id;
                    label = HumanizeFamilyLabel(stripped);
                    r["label"] = JsonNode.FromString(label);
                    rowChanged = true;
                }
                if (rowChanged) repairedMetadataRows++;
            }

            // Stage 2: Normalize decimal scale into integer 0..6
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                if (!IsScaleValid(r))
                {
                    var node = r["scale"];
                    long clamped = 0L;
                    if (node.Kind == JsonKind.Int || node.Kind == JsonKind.Float)
                    {
                        double d = node.AsDouble();
                        if (!double.IsNaN(d) && !double.IsInfinity(d))
                            clamped = Math.Max(0L, Math.Min(6L, (long)Math.Round(d, MidpointRounding.AwayFromZero)));
                    }
                    r["scale"] = JsonNode.FromLong(clamped);
                    normalizedScaleRows++;
                }
            }

            // Stage 3: Format and deduplicate ticker codes
            var codeFixed = NormalizeResourceCodes(workingDoc, out int codeFixes);
            if (codeFixes > 0)
            {
                workingDoc = codeFixed;
                normalizedCodeRows = codeFixes;
            }

            // Stage 4: Synthesize missing rows for uncovered goodsCatalog families
            var rowsAfterCode = workingDoc["resources"].AsArray();
            var presentFamilies = new HashSet<string>(StringComparer.Ordinal);
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            var usedCodes = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rowsAfterCode.Count; i++)
            {
                var r = rowsAfterCode[i];
                if (!r.IsObject) continue;
                string fam = r.Str("family", string.Empty).Trim();
                string id = r.Str("id", string.Empty).Trim();
                string code = r.Str("code", string.Empty).Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(fam)) presentFamilies.Add(fam);
                if (!string.IsNullOrEmpty(id)) usedIds.Add(id);
                if (!string.IsNullOrEmpty(code)) usedCodes.Add(code);
            }
            var goodsFamiliesSet = new HashSet<string>(StringComparer.Ordinal);
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                {
                    string fam = (goods[i]?.Family ?? string.Empty).Trim();
                    if (!string.IsNullOrEmpty(fam) && !presentFamilies.Contains(fam))
                        goodsFamiliesSet.Add(fam);
                }
            }
            var missingFams = new List<string>(goodsFamiliesSet);
            missingFams.Sort(StringComparer.Ordinal);

            for (int i = 0; i < missingFams.Count; i++)
            {
                string fam = missingFams[i];
                string baseId = "tacsim." + SanitizeSlug(fam);
                string newId = baseId;
                int idSfx = 2;
                while (usedIds.Contains(newId)) newId = $"{baseId}_{idSfx++}";
                usedIds.Add(newId);

                string alpha = SanitizeAlphaNum(fam.ToUpperInvariant());
                string baseCode = (alpha.Length >= 3 ? alpha.Substring(0, 3) : (alpha.Length > 0 ? alpha : "RES")).PadRight(3, 'X');
                string newCode = baseCode;
                int codeSfx = 2;
                while (usedCodes.Contains(newCode))
                {
                    string sfx = codeSfx.ToString();
                    codeSfx++;
                    int prefLen = Math.Max(1, 4 - sfx.Length);
                    string pref = baseCode.Length > prefLen ? baseCode.Substring(0, prefLen) : baseCode;
                    newCode = pref + sfx;
                }
                usedCodes.Add(newCode);

                var row = JsonNode.NewObject();
                row["id"] = JsonNode.FromString(newId);
                row["family"] = JsonNode.FromString(fam);
                row["code"] = JsonNode.FromString(newCode);
                row["label"] = JsonNode.FromString(HumanizeFamilyLabel(fam));
                row["scale"] = JsonNode.FromLong(0L);
                row["note"] = JsonNode.FromString($"Synthesized resource row for market goods family '{fam}'.");
                rowsAfterCode.Add(row);
                presentFamilies.Add(fam);
                synthesizedFamilies.Add(fam);
                synthesizedFamilyRows++;
            }

            int totalActions = repairedMetadataRows + normalizedScaleRows + normalizedCodeRows + synthesizedFamilyRows;
            bool changed = totalActions > 0;
            var outDoc = changed ? workingDoc : doc;
            var after = AnalyzeResourceTableReadiness(outDoc, goods);
            string summary = changed
                ? $"Healed resource table ({totalActions} action(s): {repairedMetadataRows} metadata row(s), {normalizedScaleRows} scale fix(es), {normalizedCodeRows} ticker code(s), {synthesizedFamilyRows} synthesized family row(s); {before.ReadinessScore}% {before.Grade} -> {after.ReadinessScore}% {after.Grade})."
                : $"Resource table already clean ({after.ReadinessScore}% Grade {after.Grade}).";

            var res = new StudioResourceTableHealResult
            {
                Doc = outDoc,
                Changed = changed,
                RepairedMetadataRows = repairedMetadataRows,
                NormalizedScaleRows = normalizedScaleRows,
                NormalizedCodeRows = normalizedCodeRows,
                SynthesizedFamilyRows = synthesizedFamilyRows,
                TotalActions = totalActions,
                ScoreBefore = before.ReadinessScore,
                ScoreAfter = after.ReadinessScore,
                GradeBefore = before.Grade,
                GradeAfter = after.Grade,
                Summary = summary,
            };
            res.SynthesizedFamilies.AddRange(synthesizedFamilies);
            return res;
        }

        public static StudioMiningToolReadinessReport AnalyzeMiningToolReadiness(
            JsonNode doc,
            int shiftHours = 8)
        {
            var sortie = AnalyzeToolSortie(doc);
            var benchmark = BenchmarkMiningToolMatrix(doc, shiftHours);
            string id = doc != null && doc.IsObject ? doc.Str("id", string.Empty).Trim() : string.Empty;
            string label = doc != null && doc.IsObject ? doc.Str("label", string.Empty).Trim() : string.Empty;

            var rep = new StudioMiningToolReadinessReport
            {
                Sortie = sortie,
                Benchmark = benchmark,
                MissingMetadata = string.IsNullOrEmpty(id) || string.IsNullOrEmpty(label),
                UnknownRole = sortie.RoleKind == "unknown",
            };

            var role = doc != null && doc.IsObject ? doc["role"] : null;
            if (role != null && role.IsObject)
            {
                if (sortie.RoleKind == "drill" && role["drill"].IsObject)
                {
                    var d = role["drill"];
                    if (d.ContainsKey("rock_factor") && d.Double("rock_factor", 0.0) < 1.0)
                        rep.RoleParamIssues.Add("NON_POSITIVE_ROCK_FACTOR");
                }
                else if (sortie.RoleKind == "battery" && role["battery"].IsObject)
                {
                    var b = role["battery"];
                    if (b.Double("capacity_cu", 0.0) <= 0.0) rep.RoleParamIssues.Add("NON_POSITIVE_CAPACITY");
                    if (b.Double("bay_recharge_cu_per_ic_hour", 0.0) <= 0.0) rep.RoleParamIssues.Add("NON_POSITIVE_RECHARGE");
                    if (b.ContainsKey("drive_cu_per_nominal_cell") && b.Double("drive_cu_per_nominal_cell", 0.0) <= 0.0)
                        rep.RoleParamIssues.Add("NON_POSITIVE_DRIVE_DRAW");
                }
                else if (sortie.RoleKind == "scanner" && role["scanner"].IsObject)
                {
                    var s = role["scanner"];
                    if ((s.ContainsKey("scan_s") && s.Double("scan_s", 0.0) <= 0.0) ||
                        (s.ContainsKey("sound_s") && s.Double("sound_s", 0.0) <= 0.0))
                        rep.RoleParamIssues.Add("NON_POSITIVE_SURVEY_TIME");
                    if (s.ContainsKey("mast_cm") && s.Double("mast_cm", 0.0) <= 0.0)
                        rep.RoleParamIssues.Add("NON_POSITIVE_MAST_HEIGHT");
                    if ((s.ContainsKey("scan_cu") && s.Double("scan_cu", 0.0) <= 0.0) ||
                        (s.ContainsKey("sound_cu") && s.Double("sound_cu", 0.0) <= 0.0))
                        rep.RoleParamIssues.Add("NON_POSITIVE_SURVEY_ENERGY");
                }
            }

            rep.UnroutableShift = !rep.UnknownRole && benchmark.ReachableCellCount == 0;
            rep.TotalErrors = sortie.ErrorCount
                + (rep.MissingMetadata ? 1 : 0)
                + (rep.UnknownRole ? 1 : 0)
                + rep.RoleParamIssues.Count
                + (rep.UnroutableShift ? 1 : 0);
            rep.TotalWarnings = sortie.WarningCount;
            rep.AutoFixableCount = rep.TotalErrors + rep.TotalWarnings;
            rep.ReadinessScore = rep.UnknownRole
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.TotalErrors * 18 - rep.TotalWarnings * 8));
            rep.Grade = GradeFromScore(rep.ReadinessScore);
            rep.ReadyForRelease = !rep.UnknownRole && rep.TotalErrors == 0 && rep.TotalWarnings == 0 && rep.ReadinessScore >= 90;

            if (rep.UnknownRole)
                rep.NextPriorityAction = "Assign a Doc 20 mining tool role (drill, battery, or scanner).";
            else if (rep.MissingMetadata)
                rep.NextPriorityAction = "Populate missing tool id and label metadata.";
            else if (rep.TotalErrors > 0)
                rep.NextPriorityAction = $"Repair {rep.TotalErrors} Doc 20 mining tool bound / energy error(s).";
            else if (rep.TotalWarnings > 0)
                rep.NextPriorityAction = $"Resolve {rep.TotalWarnings} mining tool sortie warning(s) (yield order, reserve floor, recharge, or scan radius).";
            else
                rep.NextPriorityAction = $"Mining tool '{sortie.Label}' passes all Doc 20 sortie compliance checks (9-cell benchmark {benchmark.BenchmarkScore}% Grade {benchmark.EfficiencyGrade}).";

            return rep;
        }

        public static StudioMiningToolHealResult HealMiningTool(
            JsonNode doc,
            int shiftHours = 8)
        {
            var before = AnalyzeMiningToolReadiness(doc, shiftHours);
            if (doc == null || !doc.IsObject)
            {
                return new StudioMiningToolHealResult
                {
                    Doc = doc,
                    Changed = false,
                    ScoreBefore = before.ReadinessScore,
                    ScoreAfter = before.ReadinessScore,
                    GradeBefore = before.Grade,
                    GradeAfter = before.Grade,
                    Summary = "No mining tool document available to heal.",
                };
            }

            var workingDoc = doc.Clone();
            int repairedMetadata = 0;
            int synthesizedRole = 0;
            int repairedRoleParams = 0;
            int normalizedSortieFields = 0;

            string resolvedRoleKind = AnalyzeToolSortie(workingDoc).RoleKind;
            if (resolvedRoleKind == "unknown")
            {
                string hay = $"{workingDoc.Str("id", string.Empty)} {workingDoc.Str("label", string.Empty)}".ToLowerInvariant();
                string presetId =
                    (hay.IndexOf("battery", StringComparison.Ordinal) >= 0 || hay.IndexOf("cell", StringComparison.Ordinal) >= 0 || hay.IndexOf("pack", StringComparison.Ordinal) >= 0)
                        ? "battery_mk1_pack"
                        : (hay.IndexOf("scan", StringComparison.Ordinal) >= 0 || hay.IndexOf("mast", StringComparison.Ordinal) >= 0 || hay.IndexOf("probe", StringComparison.Ordinal) >= 0)
                            ? "scanner_mk1_mast"
                            : "drill_mk1_core";
                workingDoc = ApplyMiningToolPreset(workingDoc, presetId);
                resolvedRoleKind = AnalyzeToolSortie(workingDoc).RoleKind;
                synthesizedRole = 1;
            }

            // Stage 1: Repair missing version/id/label metadata
            {
                string id = workingDoc.Str("id", string.Empty).Trim();
                string label = workingDoc.Str("label", string.Empty).Trim();
                if (string.IsNullOrEmpty(id))
                {
                    workingDoc["id"] = JsonNode.FromString("tacsim.tool." + (resolvedRoleKind == "unknown" ? "drill" : resolvedRoleKind));
                    repairedMetadata++;
                }
                if (string.IsNullOrEmpty(label))
                {
                    workingDoc["label"] = JsonNode.FromString(
                        resolvedRoleKind == "battery"
                            ? "Mk1 rig battery"
                            : resolvedRoleKind == "scanner"
                                ? "Mk1 survey mast"
                                : "Mk1 core drill");
                    repairedMetadata++;
                }
                if (!workingDoc.ContainsKey("version") || workingDoc.Int("version", 0) < 1)
                    workingDoc["version"] = JsonNode.FromLong(1L);
            }

            // Stage 3: Repair role-specific physics bounds & unroutable battery capacity
            {
                var role = workingDoc["role"];
                if (role.IsObject)
                {
                    if (resolvedRoleKind == "drill" && role["drill"].IsObject)
                    {
                        var d = role["drill"];
                        if (d.ContainsKey("rock_factor") && d.Double("rock_factor", 0.0) < 1.0)
                        {
                            d["rock_factor"] = JsonNode.FromLong(2L);
                            repairedRoleParams++;
                        }
                    }
                    else if (resolvedRoleKind == "battery" && role["battery"].IsObject)
                    {
                        var b = role["battery"];
                        if (b.ContainsKey("drive_cu_per_nominal_cell") && b.Double("drive_cu_per_nominal_cell", 0.0) <= 0.0)
                        {
                            b["drive_cu_per_nominal_cell"] = JsonNode.FromLong(15L);
                            repairedRoleParams++;
                        }
                        var curBench = BenchmarkMiningToolMatrix(workingDoc, shiftHours);
                        if (curBench.ReachableCellCount == 0 && b.Double("capacity_cu", 0.0) < 100000.0)
                        {
                            b["capacity_cu"] = JsonNode.FromLong(100000L);
                            repairedRoleParams++;
                        }
                    }
                    else if (resolvedRoleKind == "scanner" && role["scanner"].IsObject)
                    {
                        var s = role["scanner"];
                        if (s.ContainsKey("scan_s") && s.Double("scan_s", 0.0) <= 0.0) { s["scan_s"] = JsonNode.FromLong(600L); repairedRoleParams++; }
                        if (s.ContainsKey("sound_s") && s.Double("sound_s", 0.0) <= 0.0) { s["sound_s"] = JsonNode.FromLong(1200L); repairedRoleParams++; }
                        if (s.ContainsKey("mast_cm") && s.Double("mast_cm", 0.0) <= 0.0) { s["mast_cm"] = JsonNode.FromLong(250L); repairedRoleParams++; }
                        if (s.ContainsKey("scan_cu") && s.Double("scan_cu", 0.0) <= 0.0) { s["scan_cu"] = JsonNode.FromLong(1000L); repairedRoleParams++; }
                        if (s.ContainsKey("sound_cu") && s.Double("sound_cu", 0.0) <= 0.0) { s["sound_cu"] = JsonNode.FromLong(2000L); repairedRoleParams++; }
                    }
                }
            }

            // Stage 4: Run NormalizeToolSortieParams
            {
                var normDoc = NormalizeToolSortieParams(workingDoc, out int fixedCount);
                if (fixedCount > 0)
                {
                    workingDoc = normDoc;
                    normalizedSortieFields = fixedCount;
                }
            }

            int totalActions = repairedMetadata + synthesizedRole + repairedRoleParams + normalizedSortieFields;
            bool changed = totalActions > 0;
            var outDoc = changed ? workingDoc : doc;
            var after = AnalyzeMiningToolReadiness(outDoc, shiftHours);
            string summary = changed
                ? $"Healed mining tool ({totalActions} action(s): {repairedMetadata} metadata, {synthesizedRole} role synthesis, {repairedRoleParams} physics param(s), {normalizedSortieFields} sortie bound(s); {before.ReadinessScore}% {before.Grade} -> {after.ReadinessScore}% {after.Grade})."
                : $"Mining tool already clean ({after.ReadinessScore}% Grade {after.Grade}).";

            return new StudioMiningToolHealResult
            {
                Doc = outDoc,
                Changed = changed,
                RepairedMetadata = repairedMetadata,
                SynthesizedRole = synthesizedRole,
                RepairedRoleParams = repairedRoleParams,
                NormalizedSortieFields = normalizedSortieFields,
                TotalActions = totalActions,
                ScoreBefore = before.ReadinessScore,
                ScoreAfter = after.ReadinessScore,
                GradeBefore = before.Grade,
                GradeAfter = after.Grade,
                Summary = summary,
            };
        }

        // =========================================================================
        // Multi-Pack Surface Mining Triad, Resource Table & Workshop/Cab Field-Ops
        // Suite Matrix (PR 277 / Engine #159)
        // =========================================================================

        public sealed class StudioFieldOpsSuitePackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioFieldOpsSuiteFinding
        {
            public string Severity = "warning"; // "error" | "warning"
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioFieldOpsPackSummaryRow
        {
            public string PackId = string.Empty;
            public string Role = string.Empty;
            public string SubKind = string.Empty;
            public int ItemCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public int ErrorCount;
            public int WarningCount;
        }

        public sealed class StudioCatalogFieldOpsSuiteReport
        {
            public int TotalFieldOpsPacks;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int ToolPackCount;
            public int ResourceTableCount;
            public int WorkshopTariffCount;
            public int CabTemplatesCount;
            public readonly List<string> CoveredToolRoles = new List<string>();
            public readonly List<string> MissingToolRoles = new List<string>();
            public int TotalResourcesDefined;
            public int TemplatedGroundUnits;
            public int PairedBatteryUsableCu;
            public int PairedDrillCycles;
            public int PairedRichOrePerSortieT;
            public double PairedSortieHours;
            public int PairedScansPerBattery;
            public int PairedSoundingsPerBattery;
            public int WorkshopMaxRefitCr;
            public bool WorkshopWithinBayCeiling = true;
            public int ErrorCount;
            public int WarningCount;
            public int SuiteScore;
            public string Grade = "F";
            public readonly List<StudioFieldOpsPackSummaryRow> Packs = new List<StudioFieldOpsPackSummaryRow>();
            public readonly List<StudioFieldOpsSuiteFinding> Findings = new List<StudioFieldOpsSuiteFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] CanonicalToolRoles = { "battery", "drill", "scanner" };

        private static double RoundTenthAwayRt(double val)
        {
            double scaled = val * 10.0;
            double rounded = scaled >= 0.0 ? Math.Floor(scaled + 0.5) : -Math.Floor(-scaled + 0.5);
            return rounded / 10.0;
        }

        public static string ClassifyFieldOpsPackRole(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return null;
            if (doc["role"] != null && doc["role"].IsObject && (doc["entries"] == null || doc["entries"].Kind == JsonKind.Null))
                return "mining_tool";
            if (doc["resources"] != null && doc["resources"].IsArray)
                return "resource_table";
            if (doc["tariff"] != null && doc["tariff"].IsObject)
                return "workshop_tariff";
            if (doc["templates"] != null && doc["templates"].IsObject)
                return "cab_templates";
            return null;
        }

        public static bool IsFieldOpsSuitePackDoc(JsonNode doc)
        {
            return ClassifyFieldOpsPackRole(doc) != null;
        }

        public static StudioCatalogFieldOpsSuiteReport AuditCatalogFieldOpsSuite(
            IReadOnlyList<StudioFieldOpsSuitePackInput> inputs,
            IReadOnlyList<StudioGoodEntry> goods = null,
            IReadOnlyList<StudioUnitCatalogEntry> units = null)
        {
            var rep = new StudioCatalogFieldOpsSuiteReport();
            int toolPackCount = 0;
            int resourceTableCount = 0;
            int workshopTariffCount = 0;
            int cabTemplatesCount = 0;
            int totalResourcesDefined = 0;
            int templatedGroundUnits = 0;
            int workshopMaxRefitCr = 0;
            bool workshopWithinBayCeiling = true;

            var toolRoleSeen = new HashSet<string>(StringComparer.Ordinal);
            var toolIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            int bestBatteryUsableCu = 0;
            var drillSpecs = new List<(string packId, string toolId, int energyCu, int cycleS, int richYieldT)>();
            var scannerSpecs = new List<(string packId, string toolId, int scanCu, int soundCu)>();

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var inp = inputs[i];
                    if (inp == null || inp.Doc == null) continue;
                    string role = ClassifyFieldOpsPackRole(inp.Doc);
                    if (role == null) continue;

                    string trimmedPackId = (inp.PackId ?? string.Empty).Trim();
                    string docId = inp.Doc.Str("id", string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(docId) ? docId : $"fieldops_{i + 1}");

                    if (role == "mining_tool")
                    {
                        toolPackCount++;
                        var ready = AnalyzeMiningToolReadiness(inp.Doc, 8);
                        string rk = ready.Sortie.RoleKind;
                        if (rk == "battery" || rk == "drill" || rk == "scanner")
                            toolRoleSeen.Add(rk);
                        if (!string.IsNullOrEmpty(docId))
                        {
                            if (!toolIdOwners.TryGetValue(docId, out var owners))
                            {
                                owners = new List<string>();
                                toolIdOwners[docId] = owners;
                            }
                            owners.Add(packId);
                        }

                        if (!ready.ReadyForRelease)
                        {
                            rep.Findings.Add(new StudioFieldOpsSuiteFinding
                            {
                                Severity = "error",
                                Code = "MINING_TOOL_NOT_READY",
                                TargetId = packId,
                                Message = $"Mining tool pack '{packId}' is not release-ready (Grade {ready.Grade} {ready.ReadinessScore}%, {ready.TotalErrors}e/{ready.TotalWarnings}w).",
                            });
                        }

                        var roleObj = inp.Doc["role"];
                        if (rk == "battery")
                        {
                            int usableCu = (int)ready.Sortie.UsableCapacityCu;
                            if (usableCu > bestBatteryUsableCu)
                                bestBatteryUsableCu = usableCu;
                        }
                        else if (rk == "drill" && roleObj != null && roleObj.IsObject && roleObj["drill"].IsObject)
                        {
                            var dObj = roleObj["drill"];
                            var yObj = dObj["yield_t"];
                            int energyCu = Math.Max(0, dObj.Int("energy_cu", 0));
                            int cycleS = Math.Max(0, dObj.Int("cycle_s", 0));
                            int richYieldT = yObj != null && yObj.IsObject ? Math.Max(0, yObj.Int("rich", 0)) : 0;
                            drillSpecs.Add((packId, !string.IsNullOrEmpty(docId) ? docId : packId, energyCu, cycleS, richYieldT));
                        }
                        else if (rk == "scanner" && roleObj != null && roleObj.IsObject && roleObj["scanner"].IsObject)
                        {
                            var sObj = roleObj["scanner"];
                            int scanCu = Math.Max(0, sObj.Int("scan_cu", 0));
                            int soundCu = Math.Max(0, sObj.Int("sound_cu", 0));
                            scannerSpecs.Add((packId, !string.IsNullOrEmpty(docId) ? docId : packId, scanCu, soundCu));
                        }

                        rep.Packs.Add(new StudioFieldOpsPackSummaryRow
                        {
                            PackId = packId,
                            Role = role,
                            SubKind = rk,
                            ItemCount = 1,
                            ReadinessScore = ready.ReadinessScore,
                            Grade = ready.Grade,
                            ReadyForRelease = ready.ReadyForRelease,
                            ErrorCount = ready.TotalErrors,
                            WarningCount = ready.TotalWarnings,
                        });
                    }
                    else if (role == "resource_table")
                    {
                        resourceTableCount++;
                        var ready = AnalyzeResourceTableReadiness(inp.Doc, goods);
                        totalResourcesDefined += ready.ResourceCount;
                        if (!ready.ReadyForRelease)
                        {
                            rep.Findings.Add(new StudioFieldOpsSuiteFinding
                            {
                                Severity = "error",
                                Code = "RESOURCE_TABLE_NOT_READY",
                                TargetId = packId,
                                Message = $"Resource table '{packId}' is not release-ready (Grade {ready.Grade} {ready.ReadinessScore}%, {ready.TotalErrors}e/{ready.TotalWarnings}w).",
                            });
                        }
                        rep.Packs.Add(new StudioFieldOpsPackSummaryRow
                        {
                            PackId = packId,
                            Role = role,
                            SubKind = "resources",
                            ItemCount = ready.ResourceCount,
                            ReadinessScore = ready.ReadinessScore,
                            Grade = ready.Grade,
                            ReadyForRelease = ready.ReadyForRelease,
                            ErrorCount = ready.TotalErrors,
                            WarningCount = ready.TotalWarnings,
                        });
                    }
                    else if (role == "workshop_tariff")
                    {
                        workshopTariffCount++;
                        var ready = TacSimWorkshopCabAuditModel.AnalyzeWorkshopTariffReadiness(inp.Doc);
                        int maxRefitRounded = (int)Math.Round(ready.Audit.RefitMaxCr, MidpointRounding.AwayFromZero);
                        if (maxRefitRounded > workshopMaxRefitCr) workshopMaxRefitCr = maxRefitRounded;
                        if (ready.Audit.ExceedsBayCeiling) workshopWithinBayCeiling = false;
                        if (!ready.ReadyForRelease)
                        {
                            rep.Findings.Add(new StudioFieldOpsSuiteFinding
                            {
                                Severity = "error",
                                Code = "WORKSHOP_TARIFF_NOT_READY",
                                TargetId = packId,
                                Message = $"Workshop tariff '{packId}' is not release-ready (Grade {ready.Grade} {ready.ReadinessScore}%, {ready.Audit.ErrorCount}e/{ready.Audit.WarningCount}w).",
                            });
                        }
                        rep.Packs.Add(new StudioFieldOpsPackSummaryRow
                        {
                            PackId = packId,
                            Role = role,
                            SubKind = "tariff",
                            ItemCount = 1,
                            ReadinessScore = ready.ReadinessScore,
                            Grade = ready.Grade,
                            ReadyForRelease = ready.ReadyForRelease,
                            ErrorCount = ready.Audit.ErrorCount,
                            WarningCount = ready.Audit.WarningCount,
                        });
                    }
                    else if (role == "cab_templates")
                    {
                        cabTemplatesCount++;
                        var ready = TacSimWorkshopCabAuditModel.AnalyzeCabTemplatesReadiness(inp.Doc, units);
                        templatedGroundUnits += ready.Audit.CoveredUnitCount;
                        if (!ready.ReadyForRelease)
                        {
                            rep.Findings.Add(new StudioFieldOpsSuiteFinding
                            {
                                Severity = "error",
                                Code = "CAB_TEMPLATES_NOT_READY",
                                TargetId = packId,
                                Message = $"Cab templates pack '{packId}' is not release-ready (Grade {ready.Grade} {ready.ReadinessScore}%, {ready.Audit.ErrorCount}e/{ready.Audit.WarningCount}w).",
                            });
                        }
                        rep.Packs.Add(new StudioFieldOpsPackSummaryRow
                        {
                            PackId = packId,
                            Role = role,
                            SubKind = "cabs",
                            ItemCount = ready.Audit.TemplateCount,
                            ReadinessScore = ready.ReadinessScore,
                            Grade = ready.Grade,
                            ReadyForRelease = ready.ReadyForRelease,
                            ErrorCount = ready.Audit.ErrorCount,
                            WarningCount = ready.Audit.WarningCount,
                        });
                    }
                }
            }

            var sortedToolIds = new List<string>(toolIdOwners.Keys);
            sortedToolIds.Sort(StringComparer.Ordinal);
            for (int ti = 0; ti < sortedToolIds.Count; ti++)
            {
                string tid = sortedToolIds[ti];
                var owners = toolIdOwners[tid];
                if (owners.Count > 1)
                {
                    var sortedOwners = new List<string>(owners);
                    sortedOwners.Sort(StringComparer.Ordinal);
                    rep.Findings.Add(new StudioFieldOpsSuiteFinding
                    {
                        Severity = "error",
                        Code = "DUPLICATE_MINING_TOOL_ID",
                        TargetId = tid,
                        Message = $"Duplicate mining tool ID '{tid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                    });
                }
            }

            drillSpecs.Sort((a, b) => string.CompareOrdinal(a.packId, b.packId));
            scannerSpecs.Sort((a, b) => string.CompareOrdinal(a.packId, b.packId));

            int pairedDrillCycles = 0;
            int pairedRichOrePerSortieT = 0;
            double pairedSortieHours = 0.0;
            int pairedScansPerBattery = 0;
            int pairedSoundingsPerBattery = 0;

            if (bestBatteryUsableCu > 0)
            {
                for (int i = 0; i < drillSpecs.Count; i++)
                {
                    var d = drillSpecs[i];
                    if (d.energyCu > bestBatteryUsableCu)
                    {
                        rep.Findings.Add(new StudioFieldOpsSuiteFinding
                        {
                            Severity = "error",
                            Code = "TOOL_BATTERY_ENERGY_INCOMPATIBLE",
                            TargetId = d.packId,
                            Message = $"Drill '{d.toolId}' energy draw ({d.energyCu} cu) exceeds best battery usable capacity ({bestBatteryUsableCu} cu).",
                        });
                    }
                }
                for (int i = 0; i < scannerSpecs.Count; i++)
                {
                    var s = scannerSpecs[i];
                    if (s.scanCu > bestBatteryUsableCu || s.soundCu > bestBatteryUsableCu)
                    {
                        rep.Findings.Add(new StudioFieldOpsSuiteFinding
                        {
                            Severity = "error",
                            Code = "TOOL_BATTERY_ENERGY_INCOMPATIBLE",
                            TargetId = s.packId,
                            Message = $"Scanner '{s.toolId}' survey draw exceeds best battery usable capacity ({bestBatteryUsableCu} cu).",
                        });
                    }
                }
                if (drillSpecs.Count > 0 && drillSpecs[0].energyCu > 0)
                {
                    var pd = drillSpecs[0];
                    pairedDrillCycles = bestBatteryUsableCu / pd.energyCu;
                    pairedRichOrePerSortieT = pairedDrillCycles * pd.richYieldT;
                    pairedSortieHours = RoundTenthAwayRt(((double)(pairedDrillCycles * pd.cycleS)) / 3600.0);
                }
                if (scannerSpecs.Count > 0)
                {
                    var ps = scannerSpecs[0];
                    if (ps.scanCu > 0) pairedScansPerBattery = bestBatteryUsableCu / ps.scanCu;
                    if (ps.soundCu > 0) pairedSoundingsPerBattery = bestBatteryUsableCu / ps.soundCu;
                }
            }

            int totalFieldOpsPacks = rep.Packs.Count;
            int readyPackCount = 0;
            for (int i = 0; i < rep.Packs.Count; i++)
                if (rep.Packs[i].ReadyForRelease) readyPackCount++;
            int blockedPackCount = totalFieldOpsPacks - readyPackCount;

            for (int i = 0; i < CanonicalToolRoles.Length; i++)
            {
                string r = CanonicalToolRoles[i];
                if (toolRoleSeen.Contains(r)) rep.CoveredToolRoles.Add(r);
                else rep.MissingToolRoles.Add(r);
            }

            if (totalFieldOpsPacks == 0)
            {
                rep.Findings.Add(new StudioFieldOpsSuiteFinding
                {
                    Severity = "error",
                    Code = "EMPTY_FIELD_OPS_SUITE",
                    TargetId = "suite",
                    Message = "No valid mining tool, resource table, workshop tariff, or cab template packs were supplied to audit.",
                });
            }
            else
            {
                if (toolPackCount > 0)
                {
                    for (int i = 0; i < rep.MissingToolRoles.Count; i++)
                    {
                        string mr = rep.MissingToolRoles[i];
                        rep.Findings.Add(new StudioFieldOpsSuiteFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_MINING_TOOL_ROLE",
                            TargetId = mr,
                            Message = $"Surface mining tool suite is missing a '{mr}' pack to complete the Doc 20 triad.",
                        });
                    }
                    if (resourceTableCount == 0)
                    {
                        rep.Findings.Add(new StudioFieldOpsSuiteFinding
                        {
                            Severity = "warning",
                            Code = "MISSING_RESOURCE_TABLE_PACK",
                            TargetId = "resources",
                            Message = "Mining tool packs are staged without a mineral resource table pack.",
                        });
                    }
                }
                else if (resourceTableCount > 0)
                {
                    rep.Findings.Add(new StudioFieldOpsSuiteFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_MINING_TOOL_SUITE",
                        TargetId = "tools",
                        Message = "Mineral resource table is staged without any Doc 20 mining tool packs.",
                    });
                }
            }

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

            rep.Findings.Sort((a, b) =>
            {
                int c = (string.Equals(a.Severity, "error", StringComparison.Ordinal) ? 0 : 1)
                    .CompareTo(string.Equals(b.Severity, "error", StringComparison.Ordinal) ? 0 : 1);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Code, b.Code);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.TargetId, b.TargetId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.Message, b.Message);
            });

            int errorCount = 0;
            int warningCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (string.Equals(rep.Findings[i].Severity, "error", StringComparison.Ordinal)) errorCount++;
                else warningCount++;
            }

            int suiteScore = totalFieldOpsPacks == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - errorCount * 16 - warningCount * 5));
            string grade = GradeFromScore(suiteScore);

            rep.TotalFieldOpsPacks = totalFieldOpsPacks;
            rep.ReadyPackCount = readyPackCount;
            rep.BlockedPackCount = blockedPackCount;
            rep.ToolPackCount = toolPackCount;
            rep.ResourceTableCount = resourceTableCount;
            rep.WorkshopTariffCount = workshopTariffCount;
            rep.CabTemplatesCount = cabTemplatesCount;
            rep.TotalResourcesDefined = totalResourcesDefined;
            rep.TemplatedGroundUnits = templatedGroundUnits;
            rep.PairedBatteryUsableCu = bestBatteryUsableCu;
            rep.PairedDrillCycles = pairedDrillCycles;
            rep.PairedRichOrePerSortieT = pairedRichOrePerSortieT;
            rep.PairedSortieHours = pairedSortieHours;
            rep.PairedScansPerBattery = pairedScansPerBattery;
            rep.PairedSoundingsPerBattery = pairedSoundingsPerBattery;
            rep.WorkshopMaxRefitCr = workshopMaxRefitCr;
            rep.WorkshopWithinBayCeiling = workshopWithinBayCeiling;
            rep.ErrorCount = errorCount;
            rep.WarningCount = warningCount;
            rep.SuiteScore = suiteScore;
            rep.Grade = grade;

            string hoursStr = pairedSortieHours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            rep.Summary = $"Field-Ops Suite Matrix Grade {grade} ({suiteScore}%) · {readyPackCount}/{totalFieldOpsPacks} packs · Tools {rep.CoveredToolRoles.Count}/3 · Paired {pairedDrillCycles} cycles / {pairedRichOrePerSortieT}t ({hoursStr}h) · {totalResourcesDefined} resources · {templatedGroundUnits} cabs · {errorCount}e/{warningCount}w";

            string rolesStr = rep.CoveredToolRoles.Count > 0 ? string.Join(", ", rep.CoveredToolRoles) : "none";
            string workshopStatusStr = workshopTariffCount == 0
                ? "no tariff"
                : (workshopWithinBayCeiling ? "within ceiling" : "exceeds ceiling");

            var md = new StringBuilder();
            md.Append("## Multi-Pack Surface Mining Triad, Resource Table & Field-Ops Suite Matrix\n\n");
            md.Append($"- **Score:** Grade {grade} ({suiteScore}%) — {errorCount} error(s), {warningCount} warning(s)\n");
            md.Append($"- **Packs:** {totalFieldOpsPacks} field-ops pack(s) ({readyPackCount}/{totalFieldOpsPacks} release-ready) · {toolPackCount} tool(s) ({rep.CoveredToolRoles.Count}/3 roles: {rolesStr}) / {resourceTableCount} resource table(s) / {workshopTariffCount} workshop tariff(s) / {cabTemplatesCount} cab template pack(s)\n");
            md.Append($"- **Paired Rig Endurance:** Battery {bestBatteryUsableCu} cu usable · {pairedDrillCycles} drill cycles ({pairedRichOrePerSortieT} t rich ore, {hoursStr} h) · {pairedScansPerBattery} scans / {pairedSoundingsPerBattery} soundings\n");
            md.Append($"- **Extraction & Bay Support:** {totalResourcesDefined} resource definition(s) · {templatedGroundUnits} cab-templated unit(s) · Workshop max refit {workshopMaxRefitCr} cr ({workshopStatusStr})");

            if (rep.Packs.Count > 0)
            {
                md.Append("\n\n### Field-Ops Packs (Weakest First)\n\n");
                md.Append("| Pack | Role | Sub-Kind | Items | Readiness | Status |\n");
                md.Append("| :--- | :--- | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var pr = rep.Packs[i];
                    md.Append($"\n| `{pr.PackId}` | {pr.Role} | {pr.SubKind} | {pr.ItemCount} | {pr.Grade} ({pr.ReadinessScore}%) | {(pr.ReadyForRelease ? "ready" : "blocked")} |");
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
