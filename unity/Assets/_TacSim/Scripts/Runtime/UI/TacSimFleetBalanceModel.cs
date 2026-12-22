using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;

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
        public double PlotX;
        public double PlotY;
    }

    public sealed class StudioFleetBalanceReport
    {
        public readonly List<StudioFleetBalanceRow> Rows = new List<StudioFleetBalanceRow>();
        public StudioFleetBalanceRow ActiveRow;
        public int ClassMedianArmor;
        public int ActiveArmorPercentile;
        public int ActiveVsClassMedianPct;
        public string XLabel = "Internals";
        public string YLabel = "Total Armor";
        public double MaxX = 1.0;
        public double MaxY = 1.0;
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
            UnitShipModel activeModel,
            string axisPreset = "armor_vs_internals")
        {
            var byId = new Dictionary<string, StudioFleetBalanceRow>(StringComparer.Ordinal);

            if (catalogUnits != null)
            {
                for (int i = 0; i < catalogUnits.Count; i++)
                {
                    var u = catalogUnits[i];
                    double ratio = u.TotalInternals > 0 ? Math.Round((double)u.TotalArmor / u.TotalInternals, 2, MidpointRounding.AwayFromZero) : 0.0;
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
                double ratio = activeModel.TotalInternals > 0 ? Math.Round((double)activeModel.TotalArmor / activeModel.TotalInternals, 2, MidpointRounding.AwayFromZero) : 0.0;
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

            string preset = string.IsNullOrEmpty(axisPreset) ? "armor_vs_internals" : axisPreset;
            report.XLabel = preset == "armor_vs_mass"
                ? "Dry Mass (t)"
                : (preset == "weapons_vs_armor" ? "Weapon Hardpoints" : "Internals");
            report.YLabel = "Total Armor";

            double maxX = 1.0;
            double maxY = 1.0;
            for (int i = 0; i < report.Rows.Count; i++)
            {
                double xv = AxisX(report.Rows[i], preset);
                if (xv > maxX) maxX = xv;
                if (report.Rows[i].TotalArmor > maxY) maxY = report.Rows[i].TotalArmor;
            }
            report.MaxX = maxX;
            report.MaxY = maxY;

            // Plot viewport parity with Web fleet-balance.ts: X in [36, 304], Y in [156 (bottom), 16 (top)]
            for (int i = 0; i < report.Rows.Count; i++)
            {
                var r = report.Rows[i];
                double med = classMedians.TryGetValue(r.UnitClass, out double m) ? m : 0.0;
                if (med > 0.0 && r.TotalArmor > med * 2.2)
                    r.Anomalies.Add(string.Format(CultureInfo.InvariantCulture, "Armor {0:0.0}x class median", r.TotalArmor / med));
                if (!r.IsShip && r.WeaponCount == 0 && !IsUnarmedByDesign(r))
                    r.Anomalies.Add("Combat unit has 0 mounted weapons");
                if (r.IsShip && r.InteriorRoomCount == 0 && !r.UnitId.ToLowerInvariant().Contains("relay"))
                    r.Anomalies.Add("Spacecraft has no authored interior rooms");

                double px = 36.0 + (AxisX(r, preset) / maxX) * 268.0;
                double py = 156.0 - (r.TotalArmor / maxY) * 140.0;
                r.PlotX = Math.Round(px, 1, MidpointRounding.AwayFromZero);
                r.PlotY = Math.Round(py, 1, MidpointRounding.AwayFromZero);

                report.AnomalyCount += r.Anomalies.Count;
                if (r.IsActiveDraft) report.ActiveRow = r;
            }

            report.Rows.Sort((a, b) =>
            {
                int cmp = b.TotalEhp.CompareTo(a.TotalEhp);
                if (cmp != 0) return cmp;
                cmp = string.CompareOrdinal(a.Label, b.Label);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.UnitId, b.UnitId);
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
                report.ClassMedianArmor = (int)Math.Round(Median(peerArmors), MidpointRounding.AwayFromZero);
                report.ActiveArmorPercentile = peerArmors.Count > 0 ? (int)Math.Round((belowOrEq / (double)peerArmors.Count) * 100.0, MidpointRounding.AwayFromZero) : 100;
                report.ActiveVsClassMedianPct = report.ClassMedianArmor > 0
                    ? (int)Math.Round(((report.ActiveRow.TotalArmor - report.ClassMedianArmor) / (double)report.ClassMedianArmor) * 100.0, MidpointRounding.AwayFromZero)
                    : 0;
            }

            return report;
        }

        private static double AxisX(StudioFleetBalanceRow row, string preset)
        {
            if (preset == "armor_vs_mass") return row.DryMassT;
            if (preset == "weapons_vs_armor") return row.WeaponCount;
            return row.TotalInternals;
        }

        private static string EscapeMarkdownCell(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text
                .Replace("\\", "\\\\")
                .Replace("|", "\\|")
                .Replace("\r\n", " ")
                .Replace("\r", " ")
                .Replace("\n", " ")
                .Trim();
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
                string safeLabel = EscapeMarkdownCell(r.Label);
                string safeClass = EscapeMarkdownCell(r.UnitClass);
                string notes = EscapeMarkdownCell(r.Anomalies.Count > 0 ? string.Join("; ", r.Anomalies) : "OK");
                sb.AppendLine(
                    $"| {safeLabel}{marker} | {safeClass} | {role} | {r.TotalArmor} | {r.TotalInternals} | {r.TotalEhp} | {r.WeaponCount} | {r.DryMassT.ToString("0.#", CultureInfo.InvariantCulture)} | {notes} |");
            }
            return sb.ToString().TrimEnd();
        }

        private static bool IsUtilityGroundId(string unitId) =>
            ContainsAnyIgnoreCase(unitId, "target", "tender", "prospector", "wrecker", "crawler", "conduct");

        /// <summary>Stations, drones and the utility and proving rigs carry no guns.</summary>
        private static bool IsUnarmedByDesign(StudioFleetBalanceRow r)
        {
            string unitClass = (r.UnitClass ?? string.Empty).ToLowerInvariant();
            return unitClass == "station" || unitClass == "drone" || IsUtilityGroundId(r.UnitId);
        }

        private static double Median(List<int> values)
        {
            if (values == null || values.Count == 0) return 0.0;
            var sorted = new List<int>(values);
            sorted.Sort();
            int mid = sorted.Count / 2;
            return (sorted.Count % 2 == 1) ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) * 0.5;
        }

        private static int RoundIntAway(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

        public static StudioFleetClassTierAuditReport AuditClassTiers(StudioFleetBalanceReport report)
        {
            var res = new StudioFleetClassTierAuditReport();
            if (report == null) return res;

            var byClass = new Dictionary<string, List<StudioFleetBalanceRow>>(StringComparer.Ordinal);
            for (int i = 0; i < report.Rows.Count; i++)
            {
                var r = report.Rows[i];
                if (!byClass.TryGetValue(r.UnitClass, out var list))
                {
                    list = new List<StudioFleetBalanceRow>();
                    byClass[r.UnitClass] = list;
                }
                list.Add(r);
            }

            var classNames = new List<string>(byClass.Keys);
            classNames.Sort(StringComparer.Ordinal);

            for (int ci = 0; ci < classNames.Count; ci++)
            {
                string cls = classNames[ci];
                var members = byClass[cls];
                var armors = new List<int>(members.Count);
                var internals = new List<int>(members.Count);
                var ehps = new List<int>(members.Count);
                int minEhp = int.MaxValue;
                int maxEhp = int.MinValue;
                for (int i = 0; i < members.Count; i++)
                {
                    armors.Add(members[i].TotalArmor);
                    internals.Add(members[i].TotalInternals);
                    ehps.Add(members[i].TotalEhp);
                    if (members[i].TotalEhp < minEhp) minEhp = members[i].TotalEhp;
                    if (members[i].TotalEhp > maxEhp) maxEhp = members[i].TotalEhp;
                }
                int medArm = RoundIntAway(Median(armors));
                int medInt = RoundIntAway(Median(internals));
                int medEhp = RoundIntAway(Median(ehps));
                double spread = minEhp > 0 ? Math.Round(maxEhp / (double)minEhp, 2, MidpointRounding.AwayFromZero) : 0.0;

                int overThresh = RoundIntAway(medEhp * 1.40);
                int underThresh = RoundIntAway(medEhp * 0.65);
                var summary = new StudioFleetClassTierSummary
                {
                    UnitClass = cls,
                    UnitCount = members.Count,
                    MedianArmor = medArm,
                    MedianInternals = medInt,
                    MedianEhp = medEhp,
                    MinEhp = minEhp,
                    MaxEhp = maxEhp,
                    SpreadRatio = spread,
                };
                for (int i = 0; i < members.Count; i++)
                {
                    if (members[i].TotalEhp > overThresh) summary.OvertunedIds.Add(members[i].UnitId);
                    if (members[i].TotalEhp < underThresh) summary.UndertunedIds.Add(members[i].UnitId);
                }
                summary.OvertunedIds.Sort(StringComparer.Ordinal);
                summary.UndertunedIds.Sort(StringComparer.Ordinal);
                res.TotalOvertuned += summary.OvertunedIds.Count;
                res.TotalUndertuned += summary.UndertunedIds.Count;

                int outliers = summary.OvertunedIds.Count + summary.UndertunedIds.Count;
                summary.BalanceGrade = members.Count <= 1
                    ? "A"
                    : (outliers == 0 && spread <= 1.8
                        ? "A"
                        : (outliers <= 1 && spread <= 2.4
                            ? "B"
                            : (spread <= 3.2 ? "C" : "D")));
                res.Classes.Add(summary);
            }

            var active = report.ActiveRow;
            if (active != null)
            {
                res.ActiveClass = active.UnitClass;
                res.ActiveEhp = active.TotalEhp;
                var peerArmors = new List<int>();
                var peerInternals = new List<int>();
                for (int i = 0; i < report.Rows.Count; i++)
                {
                    var r = report.Rows[i];
                    if (string.Equals(r.UnitClass, active.UnitClass, StringComparison.Ordinal) && !r.IsActiveDraft)
                    {
                        peerArmors.Add(r.TotalArmor);
                        peerInternals.Add(r.TotalInternals);
                    }
                }
                if (peerArmors.Count == 0)
                {
                    res.PeerMedianArmor = active.TotalArmor;
                    res.PeerMedianInternals = active.TotalInternals;
                    res.PeerMedianEhp = active.TotalEhp;
                    res.ActiveVerdict = "unique_in_class";
                }
                else
                {
                    res.PeerMedianArmor = RoundIntAway(Median(peerArmors));
                    res.PeerMedianInternals = RoundIntAway(Median(peerInternals));
                    res.PeerMedianEhp = res.PeerMedianArmor + res.PeerMedianInternals;
                    res.ActiveEhpDeltaPct = res.PeerMedianEhp > 0
                        ? RoundIntAway(((res.ActiveEhp - res.PeerMedianEhp) / (double)res.PeerMedianEhp) * 100.0)
                        : 0;
                    res.ActiveVerdict = res.ActiveEhpDeltaPct > 40
                        ? "overtuned"
                        : (res.ActiveEhpDeltaPct < -35 ? "undertuned" : "within_band");
                    res.RecommendedArmorScalePct = active.TotalArmor > 0 && res.PeerMedianArmor > 0
                        ? RoundIntAway(((res.PeerMedianArmor - active.TotalArmor) / (double)active.TotalArmor) * 100.0)
                        : 0;
                    res.RecommendedInternalsScalePct = active.TotalInternals > 0 && res.PeerMedianInternals > 0
                        ? RoundIntAway(((res.PeerMedianInternals - active.TotalInternals) / (double)active.TotalInternals) * 100.0)
                        : 0;
                }
            }

            res.FleetBalanceScore = Math.Max(0, Math.Min(100, 100 - res.TotalOvertuned * 14 - res.TotalUndertuned * 10 - report.AnomalyCount * 6));
            return res;
        }

        private sealed class AllocItem
        {
            public int Index;
            public int BaseVal;
            public double Rem;
        }

        private static int[] AllocateProportionally(List<int> weights, int targetTotal)
        {
            int n = weights.Count;
            if (n == 0) return Array.Empty<int>();
            int safeTarget = Math.Max(n, targetTotal);
            double sumW = 0.0;
            for (int i = 0; i < n; i++) sumW += Math.Max(1, weights[i]);
            var items = new List<AllocItem>(n);
            int sumBase = 0;
            for (int i = 0; i < n; i++)
            {
                double exact = (Math.Max(1, weights[i]) * (double)safeTarget) / sumW;
                int b = Math.Max(1, (int)Math.Floor(exact));
                items.Add(new AllocItem { Index = i, BaseVal = b, Rem = exact - Math.Floor(exact) });
                sumBase += b;
            }
            if (sumBase < safeTarget)
            {
                var order = new List<AllocItem>(items);
                order.Sort((a, b) =>
                {
                    int cmp = b.Rem.CompareTo(a.Rem);
                    return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
                });
                int diff = safeTarget - sumBase;
                for (int i = 0; i < diff; i++) order[i % order.Count].BaseVal++;
            }
            else if (sumBase > safeTarget)
            {
                var order = new List<AllocItem>(items);
                order.Sort((a, b) =>
                {
                    int cmp = a.Rem.CompareTo(b.Rem);
                    return cmp != 0 ? cmp : b.Index.CompareTo(a.Index);
                });
                int diff = sumBase - safeTarget;
                for (int i = 0; i < order.Count && diff > 0; i++)
                {
                    int drop = Math.Min(diff, order[i].BaseVal - 1);
                    if (drop > 0) { order[i].BaseVal -= drop; diff -= drop; }
                }
            }
            var result = new int[n];
            for (int i = 0; i < n; i++) result[i] = items[i].BaseVal;
            return result;
        }

        public static JsonNode NormalizeUnitToClassBudget(
            JsonNode doc,
            int targetTotalArmor,
            int targetTotalInternals,
            out int changedFields,
            out int newTotalArmor,
            out int newTotalInternals)
        {
            changedFields = 0;
            newTotalArmor = 0;
            newTotalInternals = 0;
            if (doc == null || !doc.IsObject) return doc;
            var clone = doc.Clone();
            if (!clone["entries"].IsObject) return doc;

            JsonNode unitDef = null;
            foreach (var kv in clone["entries"].AsObject())
            {
                if (kv.Value != null && kv.Value.IsObject &&
                    string.Equals(kv.Value.Str("kind", string.Empty), "unit", StringComparison.Ordinal) &&
                    kv.Value["def"].IsObject)
                {
                    unitDef = kv.Value["def"];
                    break;
                }
            }
            if (unitDef == null) return doc;
            var secArr = unitDef["sections"].AsArray();
            if (secArr == null || secArr.Count == 0) return doc;

            var sections = new List<JsonNode>();
            for (int i = 0; i < secArr.Count; i++)
                if (secArr[i] != null && secArr[i].IsObject) sections.Add(secArr[i]);
            if (sections.Count == 0) return doc;

            if (targetTotalInternals > 0)
            {
                var intWeights = new List<int>(sections.Count);
                for (int i = 0; i < sections.Count; i++)
                    intWeights.Add(Math.Max(1, sections[i].Int("internals", 1)));
                var allocInt = AllocateProportionally(intWeights, targetTotalInternals);
                for (int i = 0; i < sections.Count; i++)
                {
                    int nextInt = allocInt[i];
                    newTotalInternals += nextInt;
                    if (sections[i].Int("internals", -1) != nextInt)
                    {
                        sections[i]["internals"] = JsonNode.FromLong(nextInt);
                        changedFields++;
                    }
                }
            }

            var allFacets = new List<JsonNode>();
            var facWeights = new List<int>();
            for (int si = 0; si < sections.Count; si++)
            {
                var farr = sections[si]["facets"].AsArray();
                if (farr == null) continue;
                for (int fi = 0; fi < farr.Count; fi++)
                {
                    var f = farr[fi];
                    if (f == null || !f.IsObject) continue;
                    bool hasArm = f.ContainsKey("armor") && (f["armor"].Kind == JsonKind.Int || f["armor"].Kind == JsonKind.Float);
                    bool hasMax = f.ContainsKey("armor_max") && (f["armor_max"].Kind == JsonKind.Int || f["armor_max"].Kind == JsonKind.Float);
                    int w = hasArm ? Math.Max(1, f.Int("armor", 1)) : (hasMax ? Math.Max(1, f.Int("armor_max", 1)) : 1);
                    allFacets.Add(f);
                    facWeights.Add(w);
                }
            }

            if (allFacets.Count > 0 && targetTotalArmor > 0)
            {
                var allocArm = AllocateProportionally(facWeights, targetTotalArmor);
                for (int i = 0; i < allFacets.Count; i++)
                {
                    var fac = allFacets[i];
                    int nextArm = allocArm[i];
                    newTotalArmor += nextArm;
                    bool hasArm = fac.ContainsKey("armor") && (fac["armor"].Kind == JsonKind.Int || fac["armor"].Kind == JsonKind.Float);
                    bool hasMax = fac.ContainsKey("armor_max") && (fac["armor_max"].Kind == JsonKind.Int || fac["armor_max"].Kind == JsonKind.Float);
                    int prev = hasArm ? fac.Int("armor", -1) : fac.Int("armor_max", -1);
                    if (prev != nextArm)
                    {
                        if (hasArm || !hasMax) fac["armor"] = JsonNode.FromLong(nextArm);
                        if (hasMax) fac["armor_max"] = JsonNode.FromLong(nextArm);
                        changedFields++;
                    }
                }
            }

            return changedFields > 0 ? clone : doc;
        }

        private static readonly (string roleId, string label, string wizardArchetype, Func<StudioFleetBalanceRow, bool> matcher)[] CanonicalFleetRoles =
        {
            ("bulk_freight", "Bulk Freighter", "bulk_hauler", r => r.IsShip && string.Equals(r.UnitClass, "hauler", StringComparison.OrdinalIgnoreCase)),
            ("orbital_escort", "Orbital Escort", "corvette", r => r.IsShip && (string.Equals(r.UnitClass, "capital", StringComparison.OrdinalIgnoreCase) || (!string.Equals(r.UnitClass, "hauler", StringComparison.OrdinalIgnoreCase) && r.WeaponCount >= 2))),
            ("heavy_armour", "Heavy Armour", "line_tank", r => !r.IsShip && string.Equals(r.UnitClass, "armour", StringComparison.OrdinalIgnoreCase) && r.TotalArmor >= 200),
            ("light_recon", "Light Recon", "scout_recon", r => !r.IsShip && (string.Equals(r.UnitClass, "armour", StringComparison.OrdinalIgnoreCase) || string.Equals(r.UnitClass, "vehicle", StringComparison.OrdinalIgnoreCase)) && r.TotalArmor < 200 && r.WeaponCount >= 1),
            ("assault_walker", "Assault Walker", "assault_biped", r => !r.IsShip && string.Equals(r.UnitClass, "walker", StringComparison.OrdinalIgnoreCase)),
            ("autonomous_drone", "Autonomous Drone", "drone", r => !r.IsShip && string.Equals(r.UnitClass, "drone", StringComparison.OrdinalIgnoreCase)),
        };

        private static double Round1Away(double v) =>
            v >= 0 ? Math.Floor(v * 10.0 + 0.5) / 10.0 : -Math.Floor(-v * 10.0 + 0.5) / 10.0;

        private static string GradeFromCoverageScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        private static bool ContainsAnyIgnoreCase(string text, params string[] tokens)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < tokens.Length; i++)
                if (text.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static StudioFleetRosterCoverageReport AuditRosterCoverage(StudioFleetBalanceReport report)
        {
            var res = new StudioFleetRosterCoverageReport();
            var rows = report != null ? new List<StudioFleetBalanceRow>(report.Rows) : new List<StudioFleetBalanceRow>();
            rows.Sort((a, b) => string.CompareOrdinal(a.UnitId, b.UnitId));

            for (int ri = 0; ri < CanonicalFleetRoles.Length; ri++)
            {
                var roleDef = CanonicalFleetRoles[ri];
                var matched = new List<StudioFleetBalanceRow>();
                for (int i = 0; i < rows.Count; i++)
                    if (roleDef.matcher(rows[i])) matched.Add(rows[i]);

                int ehpSum = 0;
                double massSum = 0;
                var rowOut = new StudioFleetRoleCoverageRow
                {
                    RoleId = roleDef.roleId,
                    Label = roleDef.label,
                    RecommendedWizardArchetype = roleDef.wizardArchetype,
                    Covered = matched.Count > 0,
                    UnitCount = matched.Count,
                };
                for (int i = 0; i < matched.Count; i++)
                {
                    rowOut.UnitIds.Add(matched[i].UnitId);
                    ehpSum += matched[i].TotalEhp;
                    massSum += matched[i].DryMassT;
                }
                rowOut.UnitIds.Sort(StringComparer.Ordinal);
                rowOut.AvgEhp = matched.Count > 0 ? RoundIntAway((double)ehpSum / matched.Count) : 0;
                rowOut.AvgMassT = matched.Count > 0 ? Round1Away(massSum / matched.Count) : 0;
                res.Roles.Add(rowOut);

                if (!rowOut.Covered)
                {
                    res.MissingWizardArchetypes.Add(roleDef.wizardArchetype);
                    res.Findings.Add(new StudioFleetRosterCoverageFinding
                    {
                        Code = "MISSING_FLEET_ROLE",
                        Severity = "warn",
                        UnitId = string.Empty,
                        RoleId = roleDef.roleId,
                        RecommendedArchetype = roleDef.wizardArchetype,
                        Message = $"Fleet roster lacks a {roleDef.label} design (scaffold via '{roleDef.wizardArchetype}' wizard preset).",
                    });
                }
            }

            int shipCount = 0;
            double shipMassSum = 0;
            int groundCount = 0;
            int groundEhpSum = 0;
            int totalEhp = 0;

            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                totalEhp += r.TotalEhp;
                if (r.IsShip)
                {
                    shipCount++;
                    shipMassSum += r.DryMassT;
                }
                else
                {
                    groundCount++;
                    groundEhpSum += r.TotalEhp;
                }

                bool isUtility = IsUtilityGroundId(r.UnitId);
                bool isRelay = ContainsAnyIgnoreCase(r.UnitId, "relay");

                // The mass is part of the logistics block, which only ships and vehicles must have
                // (UnitSpec::check in crates/tacsim/src/definitions/unit.rs). The server sends 0 for the rest.
                if (r.DryMassT <= 0 && (r.IsShip || string.Equals(r.UnitClass, "vehicle", StringComparison.OrdinalIgnoreCase)))
                {
                    res.Findings.Add(new StudioFleetRosterCoverageFinding
                    {
                        Code = "ZERO_MASS_UNIT",
                        Severity = "error",
                        UnitId = r.UnitId,
                        Message = $"Unit '{r.UnitId}' has non-positive dry mass ({r.DryMassT.ToString(System.Globalization.CultureInfo.InvariantCulture)} t).",
                    });
                }
                if (!r.IsShip && r.WeaponCount == 0 && !IsUnarmedByDesign(r))
                {
                    res.Findings.Add(new StudioFleetRosterCoverageFinding
                    {
                        Code = "UNARMED_COMBAT_UNIT",
                        Severity = "error",
                        UnitId = r.UnitId,
                        Message = $"Combat unit '{r.UnitId}' has 0 mounted weapons.",
                    });
                }
                if (r.IsShip && r.InteriorRoomCount == 0 && !isRelay)
                {
                    res.Findings.Add(new StudioFleetRosterCoverageFinding
                    {
                        Code = "SHIP_MISSING_INTERIOR",
                        Severity = "error",
                        UnitId = r.UnitId,
                        Message = $"Spacecraft '{r.UnitId}' has 0 authored interior rooms.",
                    });
                }
                if (!isUtility && r.TotalInternals > 0 && (r.ArmorInternalsRatio > 4.0 || r.ArmorInternalsRatio < 0.15))
                {
                    res.Findings.Add(new StudioFleetRosterCoverageFinding
                    {
                        Code = "EXTREME_ARMOR_RATIO",
                        Severity = "warn",
                        UnitId = r.UnitId,
                        Message = $"Unit '{r.UnitId}' has extreme armor-to-internals ratio ({r.ArmorInternalsRatio.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}).",
                    });
                }
            }

            int coveredRoles = 0;
            for (int i = 0; i < res.Roles.Count; i++)
                if (res.Roles[i].Covered) coveredRoles++;

            int errCount = 0;
            int warnCount = 0;
            for (int i = 0; i < res.Findings.Count; i++)
            {
                if (res.Findings[i].Severity == "error") errCount++;
                else warnCount++;
            }

            res.TotalUnitCount = rows.Count;
            res.ShipCount = shipCount;
            res.GroundUnitCount = groundCount;
            res.TotalFleetEhp = totalEhp;
            res.AvgShipDryMassT = shipCount > 0 ? Round1Away(shipMassSum / shipCount) : 0;
            res.AvgGroundEhp = groundCount > 0 ? RoundIntAway((double)groundEhpSum / groundCount) : 0;
            res.CoveredRoleCount = coveredRoles;
            res.TotalRoleCount = res.Roles.Count;
            res.RoleCoveragePct = RoundIntAway(((double)coveredRoles / res.Roles.Count) * 100.0);
            res.ErrorCount = errCount;
            res.WarnCount = warnCount;
            res.Score = Math.Max(0, Math.Min(100, 100 - errCount * 15 - warnCount * 8));
            res.Grade = GradeFromCoverageScore(res.Score);
            res.ReadyForCampaign = errCount == 0 && coveredRoles == res.Roles.Count;
            res.Summary = $"Fleet Coverage {res.Grade} ({res.Score}%) \u00b7 {res.CoveredRoleCount}/{res.TotalRoleCount} roles ({res.RoleCoveragePct}%) \u00b7 {res.ShipCount} ships / {res.GroundUnitCount} ground \u00b7 {res.ErrorCount}e/{res.WarnCount}w";
            return res;
        }
    }

    public sealed class StudioFleetClassTierSummary
    {
        public string UnitClass = string.Empty;
        public int UnitCount;
        public int MedianArmor;
        public int MedianInternals;
        public int MedianEhp;
        public int MinEhp;
        public int MaxEhp;
        public double SpreadRatio;
        public readonly List<string> OvertunedIds = new List<string>();
        public readonly List<string> UndertunedIds = new List<string>();
        public string BalanceGrade = "A";
    }

    public sealed class StudioFleetClassTierAuditReport
    {
        public readonly List<StudioFleetClassTierSummary> Classes = new List<StudioFleetClassTierSummary>();
        public string ActiveClass = string.Empty;
        public int ActiveEhp;
        public int PeerMedianArmor;
        public int PeerMedianInternals;
        public int PeerMedianEhp;
        public int ActiveEhpDeltaPct;
        public string ActiveVerdict = "unique_in_class";
        public int RecommendedArmorScalePct;
        public int RecommendedInternalsScalePct;
        public int TotalOvertuned;
        public int TotalUndertuned;
        public int FleetBalanceScore = 100;
    }

    public sealed class StudioFleetRoleCoverageRow
    {
        public string RoleId = string.Empty;
        public string Label = string.Empty;
        public string RecommendedWizardArchetype = string.Empty;
        public bool Covered;
        public int UnitCount;
        public readonly List<string> UnitIds = new List<string>();
        public int AvgEhp;
        public double AvgMassT;
    }

    public sealed class StudioFleetRosterCoverageFinding
    {
        public string Code = string.Empty;
        public string Severity = "warn";
        public string UnitId = string.Empty;
        public string RoleId = string.Empty;
        public string RecommendedArchetype = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioFleetRosterCoverageReport
    {
        public int TotalUnitCount;
        public int ShipCount;
        public int GroundUnitCount;
        public int TotalFleetEhp;
        public double AvgShipDryMassT;
        public int AvgGroundEhp;
        public int CoveredRoleCount;
        public int TotalRoleCount = 6;
        public int RoleCoveragePct;
        public readonly List<string> MissingWizardArchetypes = new List<string>();
        public readonly List<StudioFleetRoleCoverageRow> Roles = new List<StudioFleetRoleCoverageRow>();
        public readonly List<StudioFleetRosterCoverageFinding> Findings = new List<StudioFleetRosterCoverageFinding>();
        public int ErrorCount;
        public int WarnCount;
        public int Score = 100;
        public string Grade = "A";
        public bool ReadyForCampaign;
        public string Summary = string.Empty;
    }
}
