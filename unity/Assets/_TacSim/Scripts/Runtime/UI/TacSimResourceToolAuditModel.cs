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
    }
}
