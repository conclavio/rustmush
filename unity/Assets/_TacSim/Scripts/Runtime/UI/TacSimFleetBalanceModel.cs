using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TacSim.UI
{
    public sealed class StudioFleetBalanceRow
    {
        public string UnitId = string.Empty;
        public string Label = string.Empty;
        public string UnitClass = string.Empty;
        public bool IsShip;
        public int TotalArmor;
        public int TotalInternals;
        public int TotalEhp;
        public int WeaponCount;
        public int SectionCount;
        public int InteriorRoomCount;
        public double DryMassT;
        public double ArmorInternalsRatio;
        public bool IsActiveDraft;
        public readonly List<string> Anomalies = new List<string>();
    }

    public sealed class StudioFleetBalanceReport
    {
        public readonly List<StudioFleetBalanceRow> Rows = new List<StudioFleetBalanceRow>();
        public StudioFleetBalanceRow ActiveRow;
        public int ClassMedianArmor;
        public int ActiveArmorPercentile;
        public int ActiveVsClassMedianPct;
        public int AnomalyCount;
    }

    /// <summary>
    /// Pure C# parity Fleet &amp; Unit Balance Comparison Matrix, Class Percentile Analytics,
    /// Anomaly Detector, and Markdown exporter (mirrors `web/src/lib/content/fleet-balance.ts`).
    /// </summary>
    public static class TacSimFleetBalanceModel
    {
        public static StudioFleetBalanceReport BuildReport(
            IReadOnlyList<StudioUnitCatalogEntry> catalogUnits,
            UnitShipModel activeModel)
        {
            var byId = new Dictionary<string, StudioFleetBalanceRow>(StringComparer.Ordinal);

            if (catalogUnits != null)
            {
                for (int i = 0; i < catalogUnits.Count; i++)
                {
                    var u = catalogUnits[i];
                    double ratio = u.TotalInternals > 0 ? Math.Round((double)u.TotalArmor / u.TotalInternals, 2) : 0.0;
                    byId[u.UnitId] = new StudioFleetBalanceRow
                    {
                        UnitId = u.UnitId,
                        Label = u.Label,
                        UnitClass = u.UnitClass,
                        IsShip = u.IsShip,
                        TotalArmor = u.TotalArmor,
                        TotalInternals = u.TotalInternals,
                        TotalEhp = u.TotalArmor + u.TotalInternals,
                        WeaponCount = u.WeaponCount,
                        SectionCount = u.SectionCount,
                        InteriorRoomCount = u.InteriorRoomCount,
                        DryMassT = u.DryMassT,
                        ArmorInternalsRatio = ratio,
                        IsActiveDraft = false,
                    };
                }
            }

            if (activeModel != null)
            {
                int wpnCount = 0;
                for (int i = 0; i < activeModel.Components.Count; i++)
                {
                    if (string.Equals(activeModel.Components[i].RoleKind, "weapon", StringComparison.Ordinal))
                        wpnCount++;
                }
                double ratio = activeModel.TotalInternals > 0 ? Math.Round((double)activeModel.TotalArmor / activeModel.TotalInternals, 2) : 0.0;
                byId[activeModel.UnitId] = new StudioFleetBalanceRow
                {
                    UnitId = activeModel.UnitId,
                    Label = activeModel.Label,
                    UnitClass = activeModel.UnitClass,
                    IsShip = activeModel.IsShip,
                    TotalArmor = activeModel.TotalArmor,
                    TotalInternals = activeModel.TotalInternals,
                    TotalEhp = activeModel.TotalArmor + activeModel.TotalInternals,
                    WeaponCount = wpnCount,
                    SectionCount = activeModel.Sections.Count,
                    InteriorRoomCount = activeModel.InteriorRooms.Count,
                    DryMassT = activeModel.DryMassT,
                    ArmorInternalsRatio = ratio,
                    IsActiveDraft = true,
                };
            }

            var report = new StudioFleetBalanceReport();
            var classArmors = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var r in byId.Values)
            {
                if (!classArmors.TryGetValue(r.UnitClass, out var list))
                {
                    list = new List<int>();
                    classArmors[r.UnitClass] = list;
                }
                list.Add(r.TotalArmor);
                report.Rows.Add(r);
            }

            var classMedians = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kv in classArmors)
                classMedians[kv.Key] = Median(kv.Value);

            for (int i = 0; i < report.Rows.Count; i++)
            {
                var r = report.Rows[i];
                double med = classMedians.TryGetValue(r.UnitClass, out double m) ? m : 0.0;
                if (med > 0.0 && r.TotalArmor > med * 2.2)
                    r.Anomalies.Add($"Armor {(r.TotalArmor / med):0.0}x class median");
                if (!r.IsShip && r.WeaponCount == 0 && !IsNonCombatGroundId(r.UnitId))
                    r.Anomalies.Add("Combat unit has 0 mounted weapons");
                if (r.IsShip && r.InteriorRoomCount == 0 && !r.UnitId.ToLowerInvariant().Contains("relay"))
                    r.Anomalies.Add("Spacecraft has no authored interior rooms");

                report.AnomalyCount += r.Anomalies.Count;
                if (r.IsActiveDraft) report.ActiveRow = r;
            }

            report.Rows.Sort((a, b) =>
            {
                int cmp = b.TotalEhp.CompareTo(a.TotalEhp);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Label, b.Label);
            });

            if (report.ActiveRow != null)
            {
                var peerArmors = new List<int>();
                int belowOrEq = 0;
                for (int i = 0; i < report.Rows.Count; i++)
                {
                    if (string.Equals(report.Rows[i].UnitClass, report.ActiveRow.UnitClass, StringComparison.Ordinal))
                    {
                        peerArmors.Add(report.Rows[i].TotalArmor);
                        if (report.Rows[i].TotalArmor <= report.ActiveRow.TotalArmor)
                            belowOrEq++;
                    }
                }
                report.ClassMedianArmor = (int)Math.Round(Median(peerArmors));
                report.ActiveArmorPercentile = peerArmors.Count > 0 ? (int)Math.Round((belowOrEq / (double)peerArmors.Count) * 100.0) : 100;
                report.ActiveVsClassMedianPct = report.ClassMedianArmor > 0
                    ? (int)Math.Round(((report.ActiveRow.TotalArmor - report.ClassMedianArmor) / (double)report.ClassMedianArmor) * 100.0)
                    : 0;
            }

            return report;
        }

        public static string ExportMarkdownTable(StudioFleetBalanceReport report)
        {
            var sb = new StringBuilder();
            sb.AppendLine("| Unit | Class | Role | Armor | Internals | EHP | Weapons | Dry Mass (t) | Notes |");
            sb.AppendLine("| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | --- |");
            if (report == null) return sb.ToString().TrimEnd();
            for (int i = 0; i < report.Rows.Count; i++)
            {
                var r = report.Rows[i];
                string marker = r.IsActiveDraft ? " (Draft)" : string.Empty;
                string role = r.IsShip ? "Ship" : "Unit";
                string notes = r.Anomalies.Count > 0 ? string.Join("; ", r.Anomalies) : "OK";
                sb.AppendLine(
                    $"| {r.Label}{marker} | {r.UnitClass} | {role} | {r.TotalArmor} | {r.TotalInternals} | {r.TotalEhp} | {r.WeaponCount} | {r.DryMassT.ToString("0.#", CultureInfo.InvariantCulture)} | {notes} |");
            }
            return sb.ToString().TrimEnd();
        }

        private static bool IsNonCombatGroundId(string unitId)
        {
            string lower = (unitId ?? string.Empty).ToLowerInvariant();
            return lower.Contains("target") || lower.Contains("tender") || lower.Contains("prospector") || lower.Contains("wrecker") || lower.Contains("crawler");
        }

        private static double Median(List<int> values)
        {
            if (values == null || values.Count == 0) return 0.0;
            var sorted = new List<int>(values);
            sorted.Sort();
            int mid = sorted.Count / 2;
            return (sorted.Count % 2 == 1) ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) * 0.5;
        }
    }
}
