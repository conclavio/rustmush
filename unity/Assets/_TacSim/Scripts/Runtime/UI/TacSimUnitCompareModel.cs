// Pure DOM-free Side-by-Side Unit & Ship Comparison Workbench model for Unity
// Content Studio (1:1 parity with web/src/lib/content/unit-compare.ts).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TacSim.UI
{
    public sealed class StudioUnitComparisonMetricRow
    {
        public string Key = string.Empty;
        public string Label = string.Empty;
        public string Unit = string.Empty;
        public double? LeftValue;
        public double? RightValue;
        public double? Delta;
        public double? DeltaPct;
        public bool HigherIsBetter = true;
        public string Winner = "tie";
    }

    public sealed class StudioUnitComparisonReport
    {
        public string LeftUnitId = string.Empty;
        public string RightUnitId = string.Empty;
        public string LeftLabel = string.Empty;
        public string RightLabel = string.Empty;
        public string LeftClass = string.Empty;
        public string RightClass = string.Empty;
        public bool RightIsExact = true;
        public double RangeM = 1000.0;
        public string Facet = "front";
        public string Verdict = "even";
        public string VerdictSummary = string.Empty;
        public DuelSimulationResult LeftDuel;
        public DuelSimulationResult RightDuel;
        public readonly List<StudioUnitComparisonMetricRow> Metrics = new List<StudioUnitComparisonMetricRow>();
        public readonly List<string> LeftWeapons = new List<string>();
        public readonly List<string> RightWeapons = new List<string>();
        public readonly List<string> LeftSensors = new List<string>();
        public readonly List<string> RightSensors = new List<string>();
    }

    public static class TacSimUnitCompareModel
    {
        private static double Round1(double n) => Math.Round(n, 1, MidpointRounding.AwayFromZero);
        private static double Round2(double n) => Math.Round(n, 2, MidpointRounding.AwayFromZero);

        private static string[] DefaultWeaponsForClass(string unitClass, bool isShip)
        {
            if (isShip || unitClass == "capital")
                return new[] { "tacsim.weapon.laser_mk1", "tacsim.weapon.autocannon_30" };
            if (unitClass == "hauler") return new[] { "tacsim.weapon.laser_mk1" };
            if (unitClass == "drone" || unitClass == "vehicle") return new[] { "tacsim.weapon.autocannon_30" };
            if (unitClass == "walker") return new[] { "tacsim.weapon.autocannon_30", "tacsim.weapon.laser_mk1" };
            return new[] { "tacsim.weapon.cannon_105", "tacsim.weapon.mg_coax" };
        }

        public static UnitShipModel BuildBenchmarkUnit(string presetId)
        {
            string id = string.IsNullOrWhiteSpace(presetId) ? "line_tank" : presetId.Trim();
            string label;
            int aFront, aSide, aRear, internals;
            double frontWidthM, sideWidthM;
            switch (id)
            {
                case "heavy_mk1":
                    label = "Heavy Tank Mk1"; aFront = 700; aSide = 450; aRear = 250; internals = 320; frontWidthM = 4.0; sideWidthM = 7.5; break;
                case "scout_mk1":
                    label = "Scout Recon Mk1"; aFront = 200; aSide = 140; aRear = 100; internals = 120; frontWidthM = 2.4; sideWidthM = 4.8; break;
                case "biped_mk1":
                    label = "Biped Walker Mk1"; aFront = 450; aSide = 300; aRear = 220; internals = 260; frontWidthM = 5.2; sideWidthM = 5.2; break;
                case "dray":
                    label = "Dray Bulk Hauler"; aFront = 120; aSide = 80; aRear = 60; internals = 600; frontWidthM = 18.0; sideWidthM = 60.0; break;
                case "corvette":
                    label = "Customs Corvette"; aFront = 120; aSide = 80; aRear = 60; internals = 600; frontWidthM = 18.0; sideWidthM = 60.0; break;
                default:
                    id = "line_tank";
                    label = "Line Tank"; aFront = 400; aSide = 250; aRear = 150; internals = 200; frontWidthM = 3.5; sideWidthM = 7.0; break;
            }
            bool isShip = id == "dray" || id == "corvette";
            string unitClass = id == "dray"
                ? "hauler"
                : id == "corvette"
                    ? "capital"
                    : id == "biped_mk1"
                        ? "walker"
                        : id == "scout_mk1"
                            ? "vehicle"
                            : "armour";
            string[] weapons = DefaultWeaponsForClass(unitClass, isShip);
            int totalArmor = aFront + aSide * 2 + aRear;
            int frontW = (int)Math.Round(frontWidthM * 100.0, MidpointRounding.AwayFromZero);
            int sideW = (int)Math.Round(sideWidthM * 100.0, MidpointRounding.AwayFromZero);
            int heightCm = Math.Max(120, (int)Math.Round(frontW * 0.65, MidpointRounding.AwayFromZero));

            var model = new UnitShipModel
            {
                PackId = "preset." + id,
                UnitId = "preset." + id,
                Label = label,
                UnitClass = unitClass,
                IsShip = isShip,
                SensorHeightCm = isShip ? 600 : 210,
                HeatMax = isShip ? 220 : 120,
                HeatDissipationPerS = isShip ? 28 : 16,
                Note = "Built-in comparison archetype.",
                TotalArmor = totalArmor,
                TotalInternals = internals,
                MaxSectionArmor = totalArmor,
                MobilityKind = isShip ? "none" : (unitClass == "walker" ? "legged" : "tracked"),
                MaxSpeedCms = isShip ? 0 : (id == "scout_mk1" ? 1900 : (id == "heavy_mk1" ? 950 : 1300)),
                AccelCms2 = isShip ? 0 : 280,
                BrakeCms2 = isShip ? 0 : 420,
                TurnRateMdegS = isShip ? 0 : 35000,
                ReverseFactorPct = 50,
                HasLogistics = isShip,
                DryMassT = id == "corvette" ? 1800.0 : (id == "dray" ? 420.0 : 0.0),
                Berths = isShip ? 6 : 0,
                OccupantAllowanceKg = 100.0,
                PayloadCeilingKg = id == "dray" ? 280000.0 : (id == "corvette" ? 90000.0 : 0.0),
                HasDrive = isShip,
                DriveClass = isShip ? "fusion_torch" : string.Empty,
                AccelMg = id == "corvette" ? 350.0 : (id == "dray" ? 120.0 : 0.0),
                ExhaustKms = isShip ? 120.0 : 0.0,
                LandingAccelMg = isShip ? 250.0 : 0.0,
            };

            var hull = new UnitSectionInfo { Id = "hull", Internals = internals, TotalArmor = totalArmor };
            hull.Facets.Add(new UnitFacetArmor { Id = "front", Armor = aFront });
            hull.Facets.Add(new UnitFacetArmor { Id = "left", Armor = aSide });
            hull.Facets.Add(new UnitFacetArmor { Id = "right", Armor = aSide });
            hull.Facets.Add(new UnitFacetArmor { Id = "rear", Armor = aRear });
            model.Sections.Add(hull);

            for (int i = 0; i < weapons.Length; i++)
            {
                model.Components.Add(new UnitComponentInfo
                {
                    Index = i,
                    Id = "mount_" + (i + 1).ToString(CultureInfo.InvariantCulture),
                    Section = "hull",
                    RoleKind = "weapon",
                    RefId = weapons[i],
                });
            }
            model.Silhouettes.Add(new UnitSilhouetteBand { Band = "front", WidthCm = frontW, HeightCm = heightCm });
            model.Silhouettes.Add(new UnitSilhouetteBand { Band = "left", WidthCm = sideW, HeightCm = heightCm });
            model.Silhouettes.Add(new UnitSilhouetteBand { Band = "right", WidthCm = sideW, HeightCm = heightCm });
            model.Silhouettes.Add(new UnitSilhouetteBand { Band = "rear", WidthCm = frontW, HeightCm = heightCm });
            return model;
        }

        public static UnitShipModel BuildUnitFromCatalogEntry(StudioUnitCatalogEntry entry)
        {
            if (entry == null) return BuildBenchmarkUnit("line_tank");
            var model = TacSimCombatDuelModel.BuildDuelTargetFromCatalogEntry(entry);
            string[] weapons = DefaultWeaponsForClass(model.UnitClass, model.IsShip);
            model.SensorHeightCm = model.IsShip ? 600 : 210;
            model.HeatMax = model.IsShip ? 220 : 120;
            model.HeatDissipationPerS = model.IsShip ? 28 : 16;
            model.Note = "Estimated from catalog summary.";
            model.MobilityKind = model.IsShip ? "none" : "tracked";
            model.MaxSpeedCms = model.IsShip ? 0 : 1200;
            model.AccelCms2 = model.IsShip ? 0 : 260;
            model.BrakeCms2 = model.IsShip ? 0 : 400;
            model.TurnRateMdegS = model.IsShip ? 0 : 32000;
            model.DryMassT = model.IsShip ? (entry.DryMassT > 0 ? entry.DryMassT : 600.0) : 0.0;
            model.Berths = model.IsShip ? 4 : 0;
            model.PayloadCeilingKg = model.IsShip ? 120000.0 : 0.0;
            model.DriveClass = model.IsShip ? "torch" : string.Empty;
            model.AccelMg = model.IsShip ? 180.0 : 0.0;
            model.ExhaustKms = model.IsShip ? 110.0 : 0.0;
            model.LandingAccelMg = model.IsShip ? 200.0 : 0.0;
            model.MaxSectionArmor = model.TotalArmor;
            for (int i = 0; i < weapons.Length; i++)
            {
                model.Components.Add(new UnitComponentInfo
                {
                    Index = i,
                    Id = "est_mount_" + (i + 1).ToString(CultureInfo.InvariantCulture),
                    Section = "hull",
                    RoleKind = "weapon",
                    RefId = weapons[i],
                });
            }
            return model;
        }

        public static UnitShipModel ResolveOpponent(
            string targetId,
            IReadOnlyList<StudioUnitCatalogEntry> catalogUnits,
            UnitShipModel loadedTarget,
            out bool isExact)
        {
            isExact = false;
            if (!string.IsNullOrEmpty(targetId) &&
                targetId.StartsWith(TacSimCombatDuelModel.CatalogTargetPrefix, StringComparison.Ordinal))
            {
                string uid = targetId.Substring(TacSimCombatDuelModel.CatalogTargetPrefix.Length);
                if (loadedTarget != null &&
                    (string.Equals(loadedTarget.UnitId, uid, StringComparison.Ordinal) ||
                     string.Equals(loadedTarget.PackId, uid, StringComparison.Ordinal)))
                {
                    isExact = true;
                    return loadedTarget;
                }
                if (catalogUnits != null)
                {
                    for (int i = 0; i < catalogUnits.Count; i++)
                    {
                        if (string.Equals(catalogUnits[i].UnitId, uid, StringComparison.Ordinal))
                            return BuildUnitFromCatalogEntry(catalogUnits[i]);
                    }
                }
            }
            return BuildBenchmarkUnit(targetId);
        }

        private static int SumFrontArmor(UnitShipModel unit)
        {
            int total = 0;
            if (unit == null) return 0;
            for (int i = 0; i < unit.Sections.Count; i++)
            {
                var facets = unit.Sections[i].Facets;
                for (int j = 0; j < facets.Count; j++)
                {
                    if (string.Equals(facets[j].Id, "front", StringComparison.Ordinal))
                        total += facets[j].Armor;
                }
            }
            return total;
        }

        private static StudioUnitComparisonMetricRow MakeMetricRow(
            string key,
            string label,
            string unit,
            double? leftValue,
            double? rightValue,
            bool higherIsBetter)
        {
            double? l = leftValue.HasValue && !double.IsNaN(leftValue.Value) && !double.IsInfinity(leftValue.Value)
                ? (double?)Round2(leftValue.Value)
                : null;
            double? r = rightValue.HasValue && !double.IsNaN(rightValue.Value) && !double.IsInfinity(rightValue.Value)
                ? (double?)Round2(rightValue.Value)
                : null;
            double? delta = null;
            double? deltaPct = null;
            string winner = "tie";

            if (l.HasValue && r.HasValue)
            {
                delta = Round2(l.Value - r.Value);
                if (Math.Abs(r.Value) > 0.0001)
                    deltaPct = Round1(((l.Value - r.Value) / Math.Abs(r.Value)) * 100.0);
                if (Math.Abs(delta.Value) > 0.005)
                    winner = higherIsBetter ? (l.Value > r.Value ? "left" : "right") : (l.Value < r.Value ? "left" : "right");
            }
            else if (l.HasValue && !r.HasValue)
            {
                winner = "left";
            }
            else if (!l.HasValue && r.HasValue)
            {
                winner = "right";
            }

            return new StudioUnitComparisonMetricRow
            {
                Key = key,
                Label = label,
                Unit = unit,
                LeftValue = l,
                RightValue = r,
                Delta = delta,
                DeltaPct = deltaPct,
                HigherIsBetter = higherIsBetter,
                Winner = winner,
            };
        }

        public static StudioUnitComparisonReport Compare(
            UnitShipModel left,
            UnitShipModel right,
            double rangeM = 1000.0,
            string facet = "front",
            bool rightIsExact = true)
        {
            if (left == null || right == null) return null;
            double clampedRange = Math.Max(50.0, Math.Min(4000.0, Math.Round(rangeM, MidpointRounding.AwayFromZero)));
            string cleanFacet = facet == "side" || facet == "rear" ? facet : "front";

            var leftDuel = TacSimCombatDuelModel.SimulateUnitDuel(left, right.UnitId, clampedRange, cleanFacet, null, right);
            var rightDuel = TacSimCombatDuelModel.SimulateUnitDuel(right, left.UnitId, clampedRange, cleanFacet, null, left);

            var report = new StudioUnitComparisonReport
            {
                LeftUnitId = left.UnitId,
                RightUnitId = right.UnitId,
                LeftLabel = left.Label,
                RightLabel = right.Label,
                LeftClass = left.UnitClass,
                RightClass = right.UnitClass,
                RightIsExact = rightIsExact,
                RangeM = clampedRange,
                Facet = cleanFacet,
                LeftDuel = leftDuel,
                RightDuel = rightDuel,
            };

            for (int i = 0; i < left.Components.Count; i++)
            {
                var c = left.Components[i];
                if (c.RoleKind == "weapon") report.LeftWeapons.Add(c.RefId);
                else if (c.RoleKind == "sensor" || c.RoleKind == "ecm" || c.RoleKind == "eccm") report.LeftSensors.Add(c.RefId);
            }
            for (int i = 0; i < right.Components.Count; i++)
            {
                var c = right.Components[i];
                if (c.RoleKind == "weapon") report.RightWeapons.Add(c.RefId);
                else if (c.RoleKind == "sensor" || c.RoleKind == "ecm" || c.RoleKind == "eccm") report.RightSensors.Add(c.RefId);
            }

            report.Metrics.Add(MakeMetricRow("total_armor", "Total Armor", "pts", left.TotalArmor, right.TotalArmor, true));
            report.Metrics.Add(MakeMetricRow("front_armor", "Front Armor", "pts", SumFrontArmor(left), SumFrontArmor(right), true));
            report.Metrics.Add(MakeMetricRow("total_internals", "Total Internals", "pts", left.TotalInternals, right.TotalInternals, true));
            report.Metrics.Add(MakeMetricRow("weapon_count", "Weapon Mounts", "", report.LeftWeapons.Count, report.RightWeapons.Count, true));
            report.Metrics.Add(MakeMetricRow("breach_dps", "Armor Breach DPS", "dps", leftDuel.TotalArmorEffectiveDps, rightDuel.TotalArmorEffectiveDps, true));
            report.Metrics.Add(MakeMetricRow("effective_dps", "Hull Effective DPS", "dps", leftDuel.TotalEffectiveDps, rightDuel.TotalEffectiveDps, true));
            report.Metrics.Add(MakeMetricRow("ttk_s", "Head-to-Head TTK", "s", leftDuel.TimeToKillS, rightDuel.TimeToKillS, false));
            report.Metrics.Add(MakeMetricRow("heat_max", "Thermal Capacity", "heat", left.HeatMax ?? 0, right.HeatMax ?? 0, true));
            report.Metrics.Add(MakeMetricRow("heat_dissipation", "Heat Dissipation", "/s", left.HeatDissipationPerS ?? 0, right.HeatDissipationPerS ?? 0, true));

            if (left.MaxSpeedCms > 0 || right.MaxSpeedCms > 0)
            {
                report.Metrics.Add(MakeMetricRow(
                    "top_speed_kmh",
                    "Top Speed",
                    "km/h",
                    Round1(left.MaxSpeedCms * 0.036),
                    Round1(right.MaxSpeedCms * 0.036),
                    true));
            }
            if (left.HasDrive || right.HasDrive || left.HasLogistics || right.HasLogistics)
            {
                var lp = TacSimUnitDesignerModel.ComputeShipPerformance(left);
                var rp = TacSimUnitDesignerModel.ComputeShipPerformance(right);
                report.Metrics.Add(MakeMetricRow("delta_v_kms", "Loaded Delta-V", "km/s", lp.LoadedDeltaVKms, rp.LoadedDeltaVKms, true));
                report.Metrics.Add(MakeMetricRow("effective_accel_g", "Loaded Accel", "g", lp.EffectiveAccelG, rp.EffectiveAccelG, true));
                report.Metrics.Add(MakeMetricRow("payload_t", "Payload Ceiling", "t", Round1(left.PayloadCeilingKg / 1000.0), Round1(right.PayloadCeilingKg / 1000.0), true));
            }

            double? lTtk = leftDuel.TimeToKillS;
            double? rTtk = rightDuel.TimeToKillS;
            string rStr = ((int)clampedRange).ToString(CultureInfo.InvariantCulture);
            if (!lTtk.HasValue && !rTtk.HasValue)
            {
                report.Verdict = "mutual_stalemate";
                report.VerdictSummary = $"Mutual stalemate at {rStr} m ({cleanFacet}) — neither hull kills within range.";
            }
            else if (lTtk.HasValue && !rTtk.HasValue)
            {
                report.Verdict = "left_advantage";
                report.VerdictSummary = $"{left.Label} wins duel at {rStr} m ({lTtk.Value.ToString("0.0", CultureInfo.InvariantCulture)}s vs no kill).";
            }
            else if (!lTtk.HasValue && rTtk.HasValue)
            {
                report.Verdict = "right_advantage";
                report.VerdictSummary = $"{right.Label} wins duel at {rStr} m ({rTtk.Value.ToString("0.0", CultureInfo.InvariantCulture)}s vs no kill).";
            }
            else
            {
                double margin = Math.Max(0.5, Math.Min(lTtk.Value, rTtk.Value) * 0.05);
                if (Math.Abs(lTtk.Value - rTtk.Value) <= margin)
                {
                    report.Verdict = "even";
                    report.VerdictSummary = $"Even duel at {rStr} m ({lTtk.Value.ToString("0.0", CultureInfo.InvariantCulture)}s vs {rTtk.Value.ToString("0.0", CultureInfo.InvariantCulture)}s).";
                }
                else if (lTtk.Value < rTtk.Value)
                {
                    report.Verdict = "left_advantage";
                    report.VerdictSummary = $"{left.Label} wins duel at {rStr} m ({lTtk.Value.ToString("0.0", CultureInfo.InvariantCulture)}s vs {rTtk.Value.ToString("0.0", CultureInfo.InvariantCulture)}s).";
                }
                else
                {
                    report.Verdict = "right_advantage";
                    report.VerdictSummary = $"{right.Label} wins duel at {rStr} m ({rTtk.Value.ToString("0.0", CultureInfo.InvariantCulture)}s vs {lTtk.Value.ToString("0.0", CultureInfo.InvariantCulture)}s).";
                }
            }

            return report;
        }

        public static string FormatMarkdown(StudioUnitComparisonReport report)
        {
            if (report == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine($"### Unit Comparison: {report.LeftLabel} vs {report.RightLabel} ({(int)report.RangeM} m, {report.Facet})");
            sb.AppendLine();
            sb.AppendLine($"**Verdict:** {report.VerdictSummary}{(report.RightIsExact ? string.Empty : " *(opponent estimated)*")}");
            sb.AppendLine();
            sb.AppendLine($"| Metric | {report.LeftLabel} | {report.RightLabel} | Delta |");
            sb.AppendLine("| --- | ---: | ---: | ---: |");
            for (int i = 0; i < report.Metrics.Count; i++)
            {
                var row = report.Metrics[i];
                string suffix = string.IsNullOrEmpty(row.Unit) ? string.Empty : " " + row.Unit;
                string lv = row.LeftValue.HasValue ? row.LeftValue.Value.ToString("0.##", CultureInfo.InvariantCulture) + suffix : "n/a";
                string rv = row.RightValue.HasValue ? row.RightValue.Value.ToString("0.##", CultureInfo.InvariantCulture) + suffix : "n/a";
                string dv = "n/a";
                if (row.Delta.HasValue)
                {
                    string sign = row.Delta.Value > 0 ? "+" : string.Empty;
                    string pct = row.DeltaPct.HasValue
                        ? $" ({(row.DeltaPct.Value > 0 ? "+" : string.Empty)}{row.DeltaPct.Value.ToString("0.#", CultureInfo.InvariantCulture)}%)"
                        : string.Empty;
                    dv = $"{sign}{row.Delta.Value.ToString("0.##", CultureInfo.InvariantCulture)}{suffix}{pct}";
                }
                sb.AppendLine($"| {row.Label} | {lv} | {rv} | {dv} |");
            }
            return sb.ToString().TrimEnd();
        }
    }
}
