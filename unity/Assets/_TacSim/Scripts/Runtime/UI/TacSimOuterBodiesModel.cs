// Pure DOM-free Outer Bodies Orbital Ephemeris Analyzer, Brachistochrone
// Flip-Burn Transit Calculator, and Cluster Metadata Editor for the Unity
// Content Studio (parity with web outer-bodies-studio.ts, Content Studio PR 30).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioEphemerisBody
    {
        public string Id = string.Empty;
        public string OuterKind = "planet";
        public string Parent = string.Empty;
        public double OrbitAu;
        public double HeliocentricAu;
        public double PeriodDays;
        public double PhaseDegAtEpoch;
        public double RadiusKm;
        public double SurfaceMg;
        public string Zone = string.Empty;
        public int ElementCount;
        public double MaxEccentricity;
        public double MaxInclinationDeg;
        public bool IsStaticElement;
        public readonly List<string> OreFamilies = new List<string>();
    }

    public sealed class StudioOuterBodiesReport
    {
        public int PlanetCount;
        public int MoonCount;
        public int ClusterCount;
        public int FrontierClusterCount;
        public readonly List<StudioEphemerisBody> Bodies = new List<StudioEphemerisBody>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioTransitEstimate
    {
        public string FromId = string.Empty;
        public string ToId = string.Empty;
        public double DistanceAu;
        public double DurationDays;
        public double PeakVelocityKms;
        public double TotalDeltaVKms;
        public double? SynodicPeriodDays;
    }

    public static class TacSimOuterBodiesModel
    {
        public const double AuMeters = 149597870700.0;
        public const double StandardG = 9.80665;

        private static readonly Dictionary<string, double> ParentOrbitAu = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["mars"] = 1.524,
            ["ceres"] = 2.767,
            ["jupiter"] = 5.204,
            ["saturn"] = 9.582,
            ["uranus"] = 19.201,
            ["neptune"] = 30.047,
        };

        public static StudioOuterBodiesReport Analyze(JsonNode doc)
        {
            var report = new StudioOuterBodiesReport();
            if (doc == null || !doc.IsObject) return report;
            var entries = doc["entries"].AsObject();
            if (entries == null) return report;

            foreach (var kv in entries)
            {
                var entry = kv.Value;
                if (!entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "body", StringComparison.Ordinal))
                    continue;
                var def = entry["def"];
                if (!def.IsObject) continue;

                string parent = def.Str("parent", string.Empty);
                string outerKind = def.Str("outer_kind", string.IsNullOrEmpty(parent) ? "planet" : "moon");
                double orbitAu = Math.Max(0.0, def.Double("orbit_au", 0.0));
                double periodDays = Math.Max(0.0, def.Double("period_days", 0.0));
                double phase = def.Double("phase_deg_at_epoch", 0.0);
                double radiusKm = Math.Max(0.0, def.Double("radius_km", 0.0));
                double surfaceMg = Math.Max(0.0, def.Double("surface_mg", 0.0));
                string zone = def.Str("zone", string.Empty);

                double parentAu = !string.IsNullOrEmpty(parent) && ParentOrbitAu.TryGetValue(parent, out double pAu) ? pAu : 0.0;
                double helioAu = Math.Round(!string.IsNullOrEmpty(parent) ? parentAu + orbitAu : orbitAu, 4);

                var body = new StudioEphemerisBody
                {
                    Id = kv.Key,
                    OuterKind = outerKind,
                    Parent = parent,
                    OrbitAu = orbitAu,
                    HeliocentricAu = helioAu,
                    PeriodDays = periodDays,
                    PhaseDegAtEpoch = phase,
                    RadiusKm = radiusKm,
                    SurfaceMg = surfaceMg,
                    Zone = zone,
                };

                var ores = def["ore_families"].AsArray();
                if (ores != null)
                {
                    for (int i = 0; i < ores.Count; i++)
                    {
                        string o = ores[i].AsString(string.Empty);
                        if (!string.IsNullOrEmpty(o)) body.OreFamilies.Add(o);
                    }
                }

                var els = def["elements"].AsArray();
                if (els != null)
                {
                    body.ElementCount = els.Count;
                    double maxEcc = 0.0, maxInc = 0.0;
                    for (int i = 0; i < els.Count; i++)
                    {
                        var row = els[i].AsArray();
                        if (row != null && row.Count >= 4)
                        {
                            maxEcc = Math.Max(maxEcc, row[2].AsDouble(0.0));
                            maxInc = Math.Max(maxInc, row[3].AsDouble(0.0));
                        }
                    }
                    body.MaxEccentricity = Math.Round(maxEcc, 4);
                    body.MaxInclinationDeg = Math.Round(maxInc, 2);
                }
                body.IsStaticElement = body.ElementCount <= 1;

                if (periodDays <= 0.0)
                    report.Warnings.Add($"Body '{kv.Key}' has non-positive orbital period.");
                if (outerKind == "asteroid_cluster" && body.OreFamilies.Count == 0)
                    report.Warnings.Add($"Asteroid cluster '{kv.Key}' has no ore_families authored.");

                if (outerKind == "planet") report.PlanetCount++;
                else if (outerKind == "moon") report.MoonCount++;
                else if (outerKind == "asteroid_cluster")
                {
                    report.ClusterCount++;
                    if (zone == "frontier") report.FrontierClusterCount++;
                }

                report.Bodies.Add(body);
            }

            report.Bodies.Sort((a, b) =>
            {
                int cmp = a.HeliocentricAu.CompareTo(b.HeliocentricAu);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.Id, b.Id);
            });
            return report;
        }

        public static StudioTransitEstimate ComputeFlipBurnTransit(
            StudioEphemerisBody from,
            StudioEphemerisBody to,
            double dayOffset,
            double accelMg)
        {
            double ang1 = ((from.PhaseDegAtEpoch + (from.PeriodDays > 0 ? 360.0 / from.PeriodDays * dayOffset : 0.0)) % 360.0 + 360.0) % 360.0;
            double ang2 = ((to.PhaseDegAtEpoch + (to.PeriodDays > 0 ? 360.0 / to.PeriodDays * dayOffset : 0.0)) % 360.0 + 360.0) % 360.0;
            double r1 = ang1 * Math.PI / 180.0;
            double r2 = ang2 * Math.PI / 180.0;
            double dx = to.HeliocentricAu * Math.Cos(r2) - from.HeliocentricAu * Math.Cos(r1);
            double dy = to.HeliocentricAu * Math.Sin(r2) - from.HeliocentricAu * Math.Sin(r1);
            double distAu = Math.Max(0.0001, Math.Sqrt(dx * dx + dy * dy));

            double distM = distAu * AuMeters;
            double accelMs2 = (Math.Max(1.0, accelMg) / 1000.0) * StandardG;
            double durS = 2.0 * Math.Sqrt(distM / accelMs2);
            double vPeakKms = (accelMs2 * (durS / 2.0)) / 1000.0;

            double? synodic = null;
            if (string.IsNullOrEmpty(from.Parent) && string.IsNullOrEmpty(to.Parent) &&
                from.PeriodDays > 0 && to.PeriodDays > 0 &&
                Math.Abs(from.PeriodDays - to.PeriodDays) > 0.01)
            {
                synodic = Math.Round(Math.Abs(1.0 / (1.0 / from.PeriodDays - 1.0 / to.PeriodDays)), 1);
            }

            return new StudioTransitEstimate
            {
                FromId = from.Id,
                ToId = to.Id,
                DistanceAu = Math.Round(distAu, 3),
                DurationDays = Math.Round(durS / 86400.0, 2),
                PeakVelocityKms = Math.Round(vPeakKms, 1),
                TotalDeltaVKms = Math.Round(vPeakKms * 2.0, 1),
                SynodicPeriodDays = synodic,
            };
        }
    }
}
