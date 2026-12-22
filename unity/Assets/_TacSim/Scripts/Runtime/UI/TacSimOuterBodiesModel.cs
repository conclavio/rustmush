// Pure DOM-free Outer Bodies Orbital Ephemeris Analyzer, Parent-Relative Moon/Ring
// Positioner, Brachistochrone Flip-Burn & Tsiolkovsky Propellant Calculator,
// Optimal Launch Window Finder, Canonical Schema Audit, and 1-Click Metadata Repair
// for the Unity Content Studio (parity with web outer-bodies-studio.ts).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public readonly struct StudioParentOrbitSpec
    {
        public readonly double Au;
        public readonly double PeriodDays;
        public readonly double PhaseDegAtEpoch;

        public StudioParentOrbitSpec(double au, double periodDays, double phaseDegAtEpoch)
        {
            Au = au;
            PeriodDays = periodDays;
            PhaseDegAtEpoch = phaseDegAtEpoch;
        }
    }

    public readonly struct StudioBodyPositionAu
    {
        public readonly double XAu;
        public readonly double YAu;
        public readonly double AngleDeg;
        public readonly double? ParentXAu;
        public readonly double? ParentYAu;
        public readonly double? ParentAngleDeg;
        public readonly double? LocalAngleDeg;

        public StudioBodyPositionAu(
            double xAu,
            double yAu,
            double angleDeg,
            double? parentAngleDeg,
            double? localAngleDeg,
            double? parentXAu = null,
            double? parentYAu = null)
        {
            XAu = xAu;
            YAu = yAu;
            AngleDeg = angleDeg;
            ParentXAu = parentXAu;
            ParentYAu = parentYAu;
            ParentAngleDeg = parentAngleDeg;
            LocalAngleDeg = localAngleDeg;
        }
    }

    public sealed class StudioEphemerisBody
    {
        public string Id = string.Empty;
        public string OuterKind = "planet";
        public string Parent = string.Empty;
        public double OrbitAu;
        public double HeliocentricAu;
        public double PeriodDays;
        public double PhaseDegAtEpoch;
        public long? EpochIc;
        public double RadiusKm;
        public double SurfaceMg;
        public string Zone = string.Empty;
        public int ElementCount;
        public double MaxEccentricity;
        public double MaxInclinationDeg;
        public bool IsStaticElement;
        public readonly List<string> OreFamilies = new List<string>();
        public readonly List<string> SpectralClasses = new List<string>();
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
        public double DistanceMkm;
        public double AccelMg;
        public double DurationDays;
        public double PeakVelocityKms;
        public double TotalDeltaVKms;
        public double? SynodicPeriodDays;
        public double ExhaustKms;
        public double PropellantMassFractionPct;
        public double DrayPropellantNeedT;
        public bool ExceedsDrayTankage;
        public bool SameParentSystem;
    }

    public sealed class StudioOptimalTransitWindow
    {
        public string FromId = string.Empty;
        public string ToId = string.Empty;
        public double BestDayOffset;
        public double MinDistanceAu;
        public double MinDurationDays;
        public double WorstDistanceAu;
        public double WorstDurationDays;
        public double SavingsDays;
        public double SearchedHorizonDays;
    }

    public sealed class StudioOuterBodyAuditFinding
    {
        public string Code = string.Empty;
        public string Severity = "warning";
        public string BodyId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioOuterBodiesAuditReport
    {
        public int BodyCount;
        public int ErrorCount;
        public int WarningCount;
        public int HealthScore = 100;
        public readonly List<StudioOuterBodyAuditFinding> Findings = new List<StudioOuterBodyAuditFinding>();
    }

    public sealed class StudioOuterTransferMatrixRow
    {
        public string ToId = string.Empty;
        public string OuterKind = string.Empty;
        public string Zone = string.Empty;
        public double DistanceAu;
        public double DurationDays;
        public double TotalDeltaVKms;
        public double DrayPropellantNeedT;
        public bool ExceedsDrayTankage;
        public bool SameParentSystem;
    }

    public sealed class StudioOuterTransferMatrixReport
    {
        public string OriginId = string.Empty;
        public double DayOffset;
        public double AccelMg;
        public int TotalDestinations;
        public int WithinDrayTankCount;
        public int ExceedsDrayTankCount;
        public string NearestBodyId = string.Empty;
        public double NearestDurationDays;
        public string FarthestBodyId = string.Empty;
        public double FarthestDurationDays;
        public readonly List<StudioOuterTransferMatrixRow> Rows = new List<StudioOuterTransferMatrixRow>();
    }

    public static class TacSimOuterBodiesModel
    {
        public const double AuMeters = 149597870700.0;
        public const double StandardG = 9.80665;
        public const double MaxOuterRadiusKm = 100000.0;
        public const double MaxSurfaceMg = 10000.0;

        public const double DrayLoadedFinalMassT = 340.0;
        public const double DrayTankageT = 80.0;
        public const double DrayExhaustKms = 26833.0;
        public const double CorvetteExhaustKms = 29394.0;

        private static readonly HashSet<string> KnownOuterKinds = new HashSet<string>(StringComparer.Ordinal)
        {
            "planet", "moon", "asteroid_cluster"
        };

        private static readonly HashSet<string> KnownClusterZones = new HashSet<string>(StringComparer.Ordinal)
        {
            "core", "frontier"
        };

        private static readonly HashSet<string> KnownOreFamilies = new HashSet<string>(StringComparer.Ordinal)
        {
            "ice_ore", "carbon_ore", "metal_ore", "strategic_ore"
        };

        private static readonly HashSet<string> KnownSpectralClasses = new HashSet<string>(StringComparer.Ordinal)
        {
            "c_type", "s_type", "m_type"
        };

        private static readonly Dictionary<string, StudioParentOrbitSpec> ParentOrbitSpecs =
            new Dictionary<string, StudioParentOrbitSpec>(StringComparer.Ordinal)
            {
                ["mercury"] = new StudioParentOrbitSpec(0.387, 87.97, 208.271),
                ["venus"] = new StudioParentOrbitSpec(0.723, 224.707, 226.585),
                ["earth"] = new StudioParentOrbitSpec(1.0, 364.783, 226.77),
                ["mars"] = new StudioParentOrbitSpec(1.524, 687.034, 276.24),
                ["ceres"] = new StudioParentOrbitSpec(2.767, 1681.861, 281.654),
                ["jupiter"] = new StudioParentOrbitSpec(5.204, 4332.406, 252.562),
                ["saturn"] = new StudioParentOrbitSpec(9.582, 10751.362, 18.512),
                ["uranus"] = new StudioParentOrbitSpec(19.201, 30705.915, 16.584),
                ["neptune"] = new StudioParentOrbitSpec(30.047, 60418.865, 351.512),
            };

        /// <summary>The parents that a body may name without a body of that name in the pack (pack.rs).</summary>
        private static readonly string[] ParentsOutsideThePack = { "jupiter", "saturn" };

        private const double AuKm = 149597871.0;
        private const double SlowestMotionNdegDay = 985626.0;
        private static readonly int[] MonthLengths = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };

        private static bool IsNumericNode(JsonNode n)
        {
            return n != null && (n.Kind == JsonKind.Int || n.Kind == JsonKind.Float);
        }

        private static double NormalizeAngleDeg(double deg)
        {
            return ((deg % 360.0) + 360.0) % 360.0;
        }

        public static Dictionary<string, StudioEphemerisBody> IndexBodiesById(IReadOnlyList<StudioEphemerisBody> bodies)
        {
            var map = new Dictionary<string, StudioEphemerisBody>(StringComparer.Ordinal);
            if (bodies == null) return map;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (bodies[i] != null && !string.IsNullOrEmpty(bodies[i].Id))
                    map[bodies[i].Id] = bodies[i];
            }
            return map;
        }

        public static bool TryResolveParentOrbitSpec(
            string parentId,
            IReadOnlyDictionary<string, StudioEphemerisBody> bodiesById,
            out StudioParentOrbitSpec spec)
        {
            if (!string.IsNullOrEmpty(parentId) &&
                bodiesById != null &&
                bodiesById.TryGetValue(parentId, out var fromDoc) &&
                fromDoc != null &&
                string.IsNullOrEmpty(fromDoc.Parent) &&
                fromDoc.OrbitAu > 0.0)
            {
                spec = new StudioParentOrbitSpec(fromDoc.OrbitAu, fromDoc.PeriodDays, fromDoc.PhaseDegAtEpoch);
                return true;
            }
            if (!string.IsNullOrEmpty(parentId) && ParentOrbitSpecs.TryGetValue(parentId, out spec))
            {
                return true;
            }
            spec = default;
            return false;
        }

        public static StudioOuterBodiesReport Analyze(JsonNode doc)
        {
            var report = new StudioOuterBodiesReport();
            if (doc == null || !doc.IsObject) return report;
            var entries = doc["entries"].AsObject();
            if (entries == null) return report;

            var docParentAu = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var kv in entries)
            {
                var entry = kv.Value;
                if (!entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "body", StringComparison.Ordinal))
                    continue;
                var def = entry["def"];
                if (!def.IsObject) continue;
                if (string.IsNullOrEmpty(def.Str("parent", string.Empty)))
                {
                    double oa = Math.Max(0.0, def.Double("orbit_au", 0.0));
                    if (oa > 0.0) docParentAu[kv.Key] = oa;
                }
            }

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

                long? epochIc = null;
                var epochNode = def["epoch_ic"];
                if (IsNumericNode(epochNode))
                    epochIc = (long)Math.Truncate(epochNode.AsDouble(0.0));

                double parentAu = 0.0;
                if (!string.IsNullOrEmpty(parent))
                {
                    if (docParentAu.TryGetValue(parent, out double dAu)) parentAu = dAu;
                    else if (ParentOrbitSpecs.TryGetValue(parent, out var pSpec)) parentAu = pSpec.Au;
                }
                double helioAu = Math.Round(!string.IsNullOrEmpty(parent) ? parentAu + orbitAu : orbitAu, 4, MidpointRounding.AwayFromZero);

                var body = new StudioEphemerisBody
                {
                    Id = kv.Key,
                    OuterKind = outerKind,
                    Parent = parent,
                    OrbitAu = orbitAu,
                    HeliocentricAu = helioAu,
                    PeriodDays = periodDays,
                    PhaseDegAtEpoch = phase,
                    EpochIc = epochIc,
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

                var spectrals = def["spectral_classes"].AsArray();
                if (spectrals != null)
                {
                    for (int i = 0; i < spectrals.Count; i++)
                    {
                        string s = spectrals[i].AsString(string.Empty);
                        if (!string.IsNullOrEmpty(s)) body.SpectralClasses.Add(s);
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
                    body.MaxEccentricity = Math.Round(maxEcc, 4, MidpointRounding.AwayFromZero);
                    body.MaxInclinationDeg = Math.Round(maxInc, 2, MidpointRounding.AwayFromZero);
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

        public static StudioBodyPositionAu BodyPositionAuAtDay(
            StudioEphemerisBody body,
            double dayOffset,
            IReadOnlyDictionary<string, StudioEphemerisBody> bodiesById = null)
        {
            if (body == null) return new StudioBodyPositionAu(0.0, 0.0, 0.0, null, null);

            if (!string.IsNullOrEmpty(body.Parent))
            {
                bool hasParent = TryResolveParentOrbitSpec(body.Parent, bodiesById, out var pSpec);
                double parentAu = hasParent ? pSpec.Au : Math.Max(0.0, body.HeliocentricAu - body.OrbitAu);
                double parentMotion = hasParent && pSpec.PeriodDays > 0.0 ? 360.0 / pSpec.PeriodDays : 0.0;
                double parentPhase = hasParent ? pSpec.PhaseDegAtEpoch : 0.0;
                double parentAng = NormalizeAngleDeg(parentPhase + parentMotion * dayOffset);
                double pRad = parentAng * Math.PI / 180.0;
                double px = parentAu * Math.Cos(pRad);
                double py = parentAu * Math.Sin(pRad);

                double localMotion = body.PeriodDays > 0.0 ? 360.0 / body.PeriodDays : 0.0;
                double localAng = NormalizeAngleDeg(body.PhaseDegAtEpoch + localMotion * dayOffset);
                double mRad = localAng * Math.PI / 180.0;
                double xAu = px + body.OrbitAu * Math.Cos(mRad);
                double yAu = py + body.OrbitAu * Math.Sin(mRad);
                double helioAng = NormalizeAngleDeg(Math.Atan2(yAu, xAu) * 180.0 / Math.PI);

                return new StudioBodyPositionAu(
                    xAu,
                    yAu,
                    Math.Round(helioAng, 1, MidpointRounding.AwayFromZero),
                    Math.Round(parentAng, 1, MidpointRounding.AwayFromZero),
                    Math.Round(localAng, 1, MidpointRounding.AwayFromZero),
                    px,
                    py);
            }

            double ang = NormalizeAngleDeg(body.PhaseDegAtEpoch + (body.PeriodDays > 0.0 ? 360.0 / body.PeriodDays * dayOffset : 0.0));
            double rad = ang * Math.PI / 180.0;
            double radiusAu = body.OrbitAu > 0.0 ? body.OrbitAu : body.HeliocentricAu;
            return new StudioBodyPositionAu(
                radiusAu * Math.Cos(rad),
                radiusAu * Math.Sin(rad),
                Math.Round(ang, 1, MidpointRounding.AwayFromZero),
                null,
                null);
        }

        public static StudioTransitEstimate ComputeFlipBurnTransit(
            StudioEphemerisBody from,
            StudioEphemerisBody to,
            double dayOffset,
            double accelMg,
            IReadOnlyDictionary<string, StudioEphemerisBody> bodiesById = null)
        {
            var p1 = BodyPositionAuAtDay(from, dayOffset, bodiesById);
            var p2 = BodyPositionAuAtDay(to, dayOffset, bodiesById);
            double dx = p2.XAu - p1.XAu;
            double dy = p2.YAu - p1.YAu;
            double distAu = Math.Max(0.0001, Math.Sqrt(dx * dx + dy * dy));

            double distM = distAu * AuMeters;
            double safeAccelMg = Math.Max(1.0, accelMg);
            double accelMs2 = (safeAccelMg / 1000.0) * StandardG;
            double durS = 2.0 * Math.Sqrt(distM / accelMs2);
            double vPeakKms = (accelMs2 * (durS / 2.0)) / 1000.0;
            double totalDvKms = vPeakKms * 2.0;

            double exhaustKms = safeAccelMg >= 2000.0 ? CorvetteExhaustKms : DrayExhaustKms;
            double massRatio = Math.Exp(totalDvKms / exhaustKms);
            double propFracPct = ((massRatio - 1.0) / massRatio) * 100.0;
            double drayPropNeedT = DrayLoadedFinalMassT * (massRatio - 1.0);

            bool sameParentSystem =
                (!string.IsNullOrEmpty(from.Parent) && string.Equals(from.Parent, to.Parent, StringComparison.Ordinal)) ||
                string.Equals(from.Parent, to.Id, StringComparison.Ordinal) ||
                string.Equals(to.Parent, from.Id, StringComparison.Ordinal);

            double? synodic = null;
            if (string.Equals(from.Parent, to.Id, StringComparison.Ordinal) ||
                string.Equals(to.Parent, from.Id, StringComparison.Ordinal))
            {
                synodic = null;
            }
            else if (!string.IsNullOrEmpty(from.Parent) && string.Equals(from.Parent, to.Parent, StringComparison.Ordinal))
            {
                if (from.PeriodDays > 0.0 && to.PeriodDays > 0.0 && Math.Abs(from.PeriodDays - to.PeriodDays) > 0.01)
                {
                    synodic = Math.Round(Math.Abs(1.0 / (1.0 / from.PeriodDays - 1.0 / to.PeriodDays)), 1, MidpointRounding.AwayFromZero);
                }
            }
            else
            {
                double t1 = string.IsNullOrEmpty(from.Parent)
                    ? from.PeriodDays
                    : (TryResolveParentOrbitSpec(from.Parent, bodiesById, out var s1) ? s1.PeriodDays : 0.0);
                double t2 = string.IsNullOrEmpty(to.Parent)
                    ? to.PeriodDays
                    : (TryResolveParentOrbitSpec(to.Parent, bodiesById, out var s2) ? s2.PeriodDays : 0.0);
                if (t1 > 0.0 && t2 > 0.0 && Math.Abs(t1 - t2) > 0.01)
                {
                    synodic = Math.Round(Math.Abs(1.0 / (1.0 / t1 - 1.0 / t2)), 1, MidpointRounding.AwayFromZero);
                }
            }

            return new StudioTransitEstimate
            {
                FromId = from.Id,
                ToId = to.Id,
                DistanceAu = Math.Round(distAu, 3, MidpointRounding.AwayFromZero),
                DistanceMkm = Math.Round(distM / 1e9, 1, MidpointRounding.AwayFromZero),
                AccelMg = safeAccelMg,
                DurationDays = Math.Round(durS / 86400.0, 2, MidpointRounding.AwayFromZero),
                PeakVelocityKms = Math.Round(vPeakKms, 1, MidpointRounding.AwayFromZero),
                TotalDeltaVKms = Math.Round(totalDvKms, 1, MidpointRounding.AwayFromZero),
                SynodicPeriodDays = synodic,
                ExhaustKms = exhaustKms,
                PropellantMassFractionPct = Math.Round(propFracPct, 1, MidpointRounding.AwayFromZero),
                DrayPropellantNeedT = Math.Round(drayPropNeedT, 1, MidpointRounding.AwayFromZero),
                ExceedsDrayTankage = drayPropNeedT > DrayTankageT,
                SameParentSystem = sameParentSystem,
            };
        }

        public static StudioOptimalTransitWindow FindOptimalTransitWindow(
            StudioEphemerisBody from,
            StudioEphemerisBody to,
            double startDay,
            double horizonDays,
            double accelMg,
            IReadOnlyDictionary<string, StudioEphemerisBody> bodiesById = null)
        {
            var baseEst = ComputeFlipBurnTransit(from, to, startDay, accelMg, bodiesById);
            double effectiveHorizon = horizonDays > 0.0
                ? horizonDays
                : baseEst.SynodicPeriodDays.HasValue
                    ? Math.Min(3650.0, Math.Max(7.0, Math.Ceiling(baseEst.SynodicPeriodDays.Value)))
                    : 365.0;

            const int samples = 120;
            double step = effectiveHorizon / samples;
            double bestDay = startDay;
            var bestEst = baseEst;
            var worstEst = baseEst;

            for (int i = 0; i <= samples; i++)
            {
                double day = startDay + step * i;
                var est = ComputeFlipBurnTransit(from, to, day, accelMg, bodiesById);
                if (est.DistanceAu < bestEst.DistanceAu)
                {
                    bestEst = est;
                    bestDay = day;
                }
                if (est.DistanceAu > worstEst.DistanceAu)
                {
                    worstEst = est;
                }
            }

            double lo = Math.Max(startDay, bestDay - step);
            double hi = Math.Min(startDay + effectiveHorizon, bestDay + step);
            const int fineSteps = 12;
            for (int i = 0; i <= fineSteps; i++)
            {
                double day = lo + (hi - lo) * i / fineSteps;
                var est = ComputeFlipBurnTransit(from, to, day, accelMg, bodiesById);
                if (est.DistanceAu < bestEst.DistanceAu)
                {
                    bestEst = est;
                    bestDay = day;
                }
            }

            return new StudioOptimalTransitWindow
            {
                FromId = from.Id,
                ToId = to.Id,
                BestDayOffset = Math.Round(bestDay, 1, MidpointRounding.AwayFromZero),
                MinDistanceAu = bestEst.DistanceAu,
                MinDurationDays = bestEst.DurationDays,
                WorstDistanceAu = worstEst.DistanceAu,
                WorstDurationDays = worstEst.DurationDays,
                SavingsDays = Math.Max(0.0, Math.Round(baseEst.DurationDays - bestEst.DurationDays, 2, MidpointRounding.AwayFromZero)),
                SearchedHorizonDays = Math.Round(effectiveHorizon, 1, MidpointRounding.AwayFromZero),
            };
        }

        private static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        /// <summary>The Julian Day of an instant's label on the 365-day game calendar (kepler.rs julian_day).</summary>
        private static double JulianDay(long ic)
        {
            long totalDays = FloorDiv(ic, 86400L);
            long y = FloorDiv(totalDays, 365L);
            long d = totalDays - y * 365L;
            int m = 0;
            while (d >= MonthLengths[m]) d -= MonthLengths[m++];
            long a = m < 2 ? 1 : 0;
            long yy = y + 4800L - a;
            long mm = m + 12L * a - 2L;
            long jdn = d + 1L + (153L * mm + 2L) / 5L + 365L * yy
                + FloorDiv(yy, 4L) - FloorDiv(yy, 100L) + FloorDiv(yy, 400L) - 32045L;
            return jdn - 0.5 + (ic - totalDays * 86400L) / 86400.0;
        }

        /// <summary>One row's two-body position in AU (kepler.rs propagate).</summary>
        private static double[] PropagateRow(double[] row, double jd)
        {
            const double rad = Math.PI / 180.0;
            double a = row[1], e = row[2], i = row[3] * rad, node = row[4] * rad, peri = row[5] * rad;
            double m = NormalizeAngleDeg(row[6] + row[7] * (jd - JulianDay((long)row[0]))) * rad;
            double bigE = e < 0.8 ? m : Math.PI;
            for (int step = 0; step < 16; step++)
                bigE -= (bigE - e * Math.Sin(bigE) - m) / (1.0 - e * Math.Cos(bigE));
            double xp = a * (Math.Cos(bigE) - e);
            double yp = a * Math.Sqrt(1.0 - e * e) * Math.Sin(bigE);
            double cw = Math.Cos(peri), sw = Math.Sin(peri);
            double co = Math.Cos(node), so = Math.Sin(node);
            double ci = Math.Cos(i), si = Math.Sin(i);
            return new[]
            {
                (co * cw - so * sw * ci) * xp + (-co * sw - so * cw * ci) * yp,
                (so * cw + co * sw * ci) * xp + (-so * sw + co * cw * ci) * yp,
                sw * si * xp + cw * si * yp,
            };
        }

        /// <summary>The row as numbers, or null when the server refuses it (ElementRow::from_authored).</summary>
        private static double[] ReadElementRow(JsonNode raw)
        {
            var arr = raw.AsArray();
            if (arr == null || arr.Count != 8) return null;
            var row = new double[8];
            for (int i = 0; i < 8; i++)
            {
                if (!IsNumericNode(arr[i])) return null;
                row[i] = arr[i].AsDouble(double.NaN);
                if (double.IsNaN(row[i]) || double.IsInfinity(row[i])) return null;
            }
            bool ok = row[0] == Math.Floor(row[0]) && Math.Abs(row[0]) <= 1e12
                && Math.Round(row[1] * 1e9) >= 1.0 && row[1] <= 1000.0
                && row[2] >= 0.0 && row[2] <= 0.99
                && row[3] >= 0.0 && row[3] <= 180.0
                && Math.Round(row[7] * 1e9) >= SlowestMotionNdegDay;
            return ok ? row : null;
        }

        /// <summary>
        /// The summary fields that the server refuses, because the elements table says something else
        /// (pack.rs with_elements), each with the table's number. Empty when the table is not readable.
        /// </summary>
        private static List<KeyValuePair<string, double>> OrbitDisagreements(JsonNode def)
        {
            var found = new List<KeyValuePair<string, double>>();
            var elements = def["elements"].AsArray();
            if (!IsNumericNode(def["epoch_ic"]) || elements == null || elements.Count == 0 || elements.Count > 512) return found;
            var rows = new List<double[]>();
            for (int i = 0; i < elements.Count; i++)
            {
                var row = ReadElementRow(elements[i]);
                if (row == null || (i > 0 && row[0] <= rows[i - 1][0])) return found;
                rows.Add(row);
            }

            long epoch = (long)def["epoch_ic"].AsDouble(0.0);
            double jd = JulianDay(epoch);
            int at = rows.FindLastIndex(row => JulianDay((long)row[0]) <= jd);
            var lower = rows[Math.Max(at, 0)];
            var p = PropagateRow(lower, jd);
            if (at >= 0 && at + 1 < rows.Count)
            {
                double from = JulianDay((long)lower[0]);
                double u = (jd - from) / (JulianDay((long)rows[at + 1][0]) - from);
                var q = PropagateRow(rows[at + 1], jd);
                for (int k = 0; k < 3; k++) p[k] = (1.0 - u) * p[k] + u * q[k];
            }
            var nearest = rows[0];
            foreach (var row in rows)
                if (Math.Abs(row[0] - epoch) < Math.Abs(nearest[0] - epoch)) nearest = row;

            double tableAu = Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]);
            double tablePhase = NormalizeAngleDeg(Math.Atan2(p[1], p[0]) * 180.0 / Math.PI);
            double tablePeriod = 360.0 / nearest[7];
            double orbitAu = def.Double("orbit_au", 0.0);
            double periodDays = def.Double("period_days", 0.0);
            if (Math.Abs(tableAu - orbitAu) * AuKm > Math.Max(orbitAu * AuKm * 0.005, 150.0))
                found.Add(new KeyValuePair<string, double>("orbit_au", Math.Round(tableAu, 6, MidpointRounding.AwayFromZero)));
            double gap = NormalizeAngleDeg(tablePhase - def.Double("phase_deg_at_epoch", 0.0));
            if (Math.Min(gap, 360.0 - gap) > 0.5)
                found.Add(new KeyValuePair<string, double>("phase_deg_at_epoch", Round3Away(tablePhase)));
            if (Math.Abs(tablePeriod - periodDays) > periodDays * 0.01)
                found.Add(new KeyValuePair<string, double>("period_days", Round3Away(tablePeriod)));
            return found;
        }

        /// <summary>Makes the elements table one circular orbit that says what the summary says.</summary>
        private static void SetCircularOrbit(JsonNode def)
        {
            if (!IsNumericNode(def["epoch_ic"])) def["epoch_ic"] = JsonNode.FromLong(DefaultEpochIc);
            var row = JsonNode.NewArray();
            row.Add(def["epoch_ic"].Clone());
            row.Add(def["orbit_au"].Clone());
            for (int i = 0; i < 4; i++) row.Add(JsonNode.FromLong(0));
            row.Add(IsNumericNode(def["phase_deg_at_epoch"]) ? def["phase_deg_at_epoch"].Clone() : JsonNode.FromLong(0));
            row.Add(JsonNode.FromDouble(Math.Round(360.0 / def.Double("period_days", 0.0), 9, MidpointRounding.AwayFromZero)));
            var elements = JsonNode.NewArray();
            elements.Add(row);
            def["elements"] = elements;
        }

        public static StudioOuterBodiesAuditReport AuditOuterBodies(JsonNode doc)
        {
            var report = new StudioOuterBodiesAuditReport();
            if (doc == null || !doc.IsObject) return report;
            var entries = doc["entries"].AsObject();
            if (entries == null) return report;

            var entryParents = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject || !string.Equals(kv.Value.Str("kind", string.Empty), "body", StringComparison.Ordinal))
                    continue;
                var def = kv.Value["def"];
                if (!def.IsObject) continue;
                entryParents[kv.Key] = def.Str("parent", string.Empty);
            }

            foreach (var kv in entries)
            {
                if (!kv.Value.IsObject || !string.Equals(kv.Value.Str("kind", string.Empty), "body", StringComparison.Ordinal))
                    continue;
                var def = kv.Value["def"];
                if (!def.IsObject) continue;
                report.BodyCount++;

                string id = kv.Key;
                string outerKind = def.Str("outer_kind", string.Empty);
                string parent = def.Str("parent", string.Empty);
                double orbitAu = def.Double("orbit_au", 0.0);
                double periodDays = def.Double("period_days", 0.0);
                double radiusKm = def.Double("radius_km", 0.0);
                double surfaceMg = def.Double("surface_mg", 0.0);
                string zone = def.Str("zone", string.Empty);
                var elements = def["elements"].AsArray();

                if (!KnownOuterKinds.Contains(outerKind))
                {
                    AddFinding(report, "INVALID_OUTER_KIND", "error", id,
                        $"Body '{id}' has invalid outer_kind '{(string.IsNullOrEmpty(outerKind) ? "(missing)" : outerKind)}'.");
                }
                if (orbitAu <= 0.0 || orbitAu > 100000.0)
                {
                    AddFinding(report, "NON_POSITIVE_ORBIT", "error", id,
                        $"Body '{id}' has out-of-range orbit_au ({orbitAu}).");
                }
                if (periodDays <= 0.0 || periodDays > 1000000000.0)
                {
                    AddFinding(report, "NON_POSITIVE_PERIOD", "error", id,
                        $"Body '{id}' has out-of-range period_days ({periodDays}).");
                }

                if (!string.IsNullOrEmpty(parent))
                {
                    bool inDoc = entryParents.TryGetValue(parent, out string parentOfParent);
                    if (parent == id || (!inDoc && Array.IndexOf(ParentsOutsideThePack, parent) < 0))
                    {
                        AddFinding(report, "UNKNOWN_PARENT", "error", id,
                            $"Body '{id}' references unknown parent body '{parent}'.");
                    }
                    else if (inDoc && !string.IsNullOrEmpty(parentOfParent))
                    {
                        AddFinding(report, "NESTED_MOON_PARENT", "error", id,
                            $"Body '{id}' orbits '{parent}', which is itself a moon.");
                    }
                }
                else if (string.Equals(outerKind, "moon", StringComparison.Ordinal))
                {
                    AddFinding(report, "MOON_MISSING_PARENT", "warning", id,
                        $"Moon '{id}' has no parent planet specified.");
                }

                if (radiusKm < 1.0 || radiusKm > MaxOuterRadiusKm)
                {
                    AddFinding(report, "RADIUS_OUT_OF_BOUNDS", "error", id,
                        $"Body '{id}' radius_km ({radiusKm}) must be 1..{MaxOuterRadiusKm:0}.");
                }
                if (surfaceMg < 1.0 || surfaceMg > MaxSurfaceMg)
                {
                    AddFinding(report, "GRAVITY_OUT_OF_BOUNDS", "error", id,
                        $"Body '{id}' surface_mg ({surfaceMg}) must be 1..{MaxSurfaceMg:0}.");
                }

                if (elements == null || elements.Count == 0)
                {
                    AddFinding(report, "EMPTY_ELEMENTS_TABLE", "error", id,
                        $"Body '{id}' has an empty Keplerian elements table.");
                }
                else
                {
                    if (!IsNumericNode(def["epoch_ic"]))
                    {
                        AddFinding(report, "MISSING_EPOCH_IC", "error", id,
                            $"Body '{id}' carries {elements.Count} element row(s) without epoch_ic.");
                    }
                    double prevEpoch = double.NegativeInfinity;
                    for (int i = 0; i < elements.Count; i++)
                    {
                        var row = elements[i].AsArray();
                        double ep = (row != null && row.Count > 0 && IsNumericNode(row[0])) ? row[0].AsDouble(double.NaN) : double.NaN;
                        if (double.IsNaN(ep) || ep <= prevEpoch)
                        {
                            AddFinding(report, "NON_MONOTONIC_ELEMENTS", "error", id,
                                $"Body '{id}' elements table is not strictly ascending at row {i}.");
                            break;
                        }
                        prevEpoch = ep;
                    }
                    int badRow = -1;
                    for (int i = 0; i < elements.Count && badRow < 0; i++)
                        if (ReadElementRow(elements[i]) == null) badRow = i;
                    if (badRow >= 0)
                    {
                        AddFinding(report, "INVALID_ELEMENT_ROW", "error", id,
                            $"Body '{id}' has an element at row {badRow} that is not eight numbers in range.");
                    }
                    foreach (var d in OrbitDisagreements(def))
                    {
                        AddFinding(report, "ELEMENTS_DISAGREE", "error", id,
                            $"Body '{id}' has {d.Key} {def.Double(d.Key, 0.0)}, but its elements table gives {d.Value}.");
                    }
                }

                var ores = def["ore_families"].AsArray();
                int validOreCount = 0;
                if (ores != null)
                {
                    for (int i = 0; i < ores.Count; i++)
                    {
                        string o = ores[i].AsString(string.Empty);
                        if (string.IsNullOrEmpty(o)) continue;
                        if (KnownOreFamilies.Contains(o)) validOreCount++;
                        else AddFinding(report, "UNKNOWN_ORE_FAMILY", "warning", id, $"Body '{id}' uses unknown ore family '{o}'.");
                    }
                }

                var spectrals = def["spectral_classes"].AsArray();
                int validSpectralCount = 0;
                if (spectrals != null)
                {
                    for (int i = 0; i < spectrals.Count; i++)
                    {
                        string s = spectrals[i].AsString(string.Empty);
                        if (string.IsNullOrEmpty(s)) continue;
                        if (KnownSpectralClasses.Contains(s)) validSpectralCount++;
                        else AddFinding(report, "UNKNOWN_SPECTRAL_CLASS", "warning", id, $"Body '{id}' uses unknown spectral class '{s}'.");
                    }
                }

                if (string.Equals(outerKind, "asteroid_cluster", StringComparison.Ordinal))
                {
                    if (!KnownClusterZones.Contains(zone))
                    {
                        AddFinding(report, "INVALID_CLUSTER_ZONE", "warning", id,
                            $"Asteroid cluster '{id}' has invalid zone '{(string.IsNullOrEmpty(zone) ? "(unset)" : zone)}'.");
                    }
                    if (validOreCount == 0)
                    {
                        AddFinding(report, "EMPTY_CLUSTER_ORES", "warning", id,
                            $"Asteroid cluster '{id}' has no valid ore_families authored.");
                    }
                    if (validSpectralCount == 0)
                    {
                        AddFinding(report, "EMPTY_CLUSTER_SPECTRAL", "warning", id,
                            $"Asteroid cluster '{id}' has no valid spectral_classes authored.");
                    }
                }
            }

            report.HealthScore = Math.Max(0, 100 - report.ErrorCount * 20 - report.WarningCount * 7);
            return report;
        }

        private const long DefaultEpochIc = 74152540800L;

        public static string NextUniqueOuterBodyId(JsonNode doc, string preferredRaw)
        {
            string baseId = TacSimContentWizardModel.SanitizeSlug(preferredRaw, "custom_body");
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return baseId;
            var entries = doc["entries"];
            if (!entries.ContainsKey(baseId)) return baseId;
            int suffix = 2;
            while (entries.ContainsKey(baseId + "_" + suffix)) suffix++;
            return baseId + "_" + suffix;
        }

        public static JsonNode AddOuterBody(
            JsonNode doc,
            out string createdBodyId,
            string preferredId = "",
            string outerKind = "asteroid_cluster",
            string parent = null,
            double orbitAu = 0.0,
            double periodDays = 0.0,
            double phaseDegAtEpoch = 45.0,
            double radiusKm = 0.0,
            double surfaceMg = 0.0,
            string zone = null)
        {
            createdBodyId = string.Empty;
            if (doc == null || !doc.IsObject) return doc;
            var next = JsonNode.Parse(doc.ToJson());
            if (!next["entries"].IsObject) next["entries"] = JsonNode.NewObject();
            var entries = next["entries"];

            string kind = (outerKind == "planet" || outerKind == "moon" || outerKind == "asteroid_cluster")
                ? outerKind
                : "asteroid_cluster";
            string resolvedParent = parent != null
                ? parent.Trim()
                : (kind == "moon" ? "jupiter" : string.Empty);
            double defaultOrbit = kind == "moon" ? 0.008 : (kind == "planet" ? 14.0 : 3.2);
            double oa = orbitAu > 0.0 && !double.IsNaN(orbitAu) && !double.IsInfinity(orbitAu)
                ? Math.Round(orbitAu, 5, MidpointRounding.AwayFromZero)
                : defaultOrbit;
            double pd = periodDays > 0.0 && !double.IsNaN(periodDays) && !double.IsInfinity(periodDays)
                ? Math.Round(periodDays, 3, MidpointRounding.AwayFromZero)
                : (!string.IsNullOrEmpty(resolvedParent)
                    ? 7.2
                    : Math.Round(365.256 * Math.Pow(oa, 1.5), 3, MidpointRounding.AwayFromZero));
            double phase = Math.Round(((phaseDegAtEpoch % 360.0) + 360.0) % 360.0, 3, MidpointRounding.AwayFromZero);
            long rad = (long)Math.Max(1.0, Math.Min(MaxOuterRadiusKm, Math.Round(
                radiusKm > 0.0 ? radiusKm : (kind == "planet" ? 22000.0 : (kind == "moon" ? 1400.0 : 500.0)),
                MidpointRounding.AwayFromZero)));
            long grav = (long)Math.Max(1.0, Math.Min(MaxSurfaceMg, Math.Round(
                surfaceMg > 0.0 ? surfaceMg : (kind == "planet" ? 850.0 : (kind == "moon" ? 120.0 : 1.0)),
                MidpointRounding.AwayFromZero)));

            string fallbackStem = kind == "planet" ? "outer_planet" : (kind == "moon" ? "outer_moon" : "belt_cluster");
            createdBodyId = NextUniqueOuterBodyId(next, string.IsNullOrWhiteSpace(preferredId) ? fallbackStem : preferredId);

            var def = JsonNode.NewObject();
            def["outer_kind"] = JsonNode.FromString(kind);
            def["orbit_au"] = JsonNode.FromDouble(oa);
            def["period_days"] = JsonNode.FromDouble(pd);
            def["phase_deg_at_epoch"] = JsonNode.FromDouble(phase);
            def["epoch_ic"] = JsonNode.FromLong(DefaultEpochIc);
            def["radius_km"] = JsonNode.FromLong(rad);
            def["surface_mg"] = JsonNode.FromLong(grav);
            SetCircularOrbit(def);

            if (!string.IsNullOrEmpty(resolvedParent))
                def["parent"] = JsonNode.FromString(resolvedParent);
            if (kind == "asteroid_cluster")
            {
                double parentAu = !string.IsNullOrEmpty(resolvedParent) && ParentOrbitSpecs.TryGetValue(resolvedParent, out var ps) ? ps.Au : 0.0;
                double helioAu = !string.IsNullOrEmpty(resolvedParent) ? parentAu + oa : oa;
                string z = (zone == "core" || zone == "frontier") ? zone : (helioAu < 3.0 ? "core" : "frontier");
                def["zone"] = JsonNode.FromString(z);
                var ores = JsonNode.NewArray();
                ores.Add(JsonNode.FromString("ice_ore"));
                ores.Add(JsonNode.FromString("metal_ore"));
                def["ore_families"] = ores;
                var specs = JsonNode.NewArray();
                specs.Add(JsonNode.FromString("c_type"));
                specs.Add(JsonNode.FromString("s_type"));
                def["spectral_classes"] = specs;
            }

            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString("body");
            entry["def"] = def;
            entries[createdBodyId] = entry;
            return next;
        }

        /// <summary>Copies a body 15 degrees on. The copy gets one circular orbit, because the table is the first body's own.</summary>
        public static JsonNode DuplicateOuterBody(JsonNode doc, string sourceId, out string createdBodyId)
        {
            createdBodyId = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(sourceId)) return doc;
            var next = JsonNode.Parse(doc.ToJson());
            var entries = next["entries"];
            if (!entries.IsObject || !entries.ContainsKey(sourceId)) return doc;
            var src = entries[sourceId];
            if (!src.IsObject || src.Str("kind", string.Empty) != "body") return doc;

            createdBodyId = NextUniqueOuterBodyId(next, sourceId + "_copy");
            var cloned = src.Clone();
            if (cloned["def"].IsObject)
            {
                double curPhase = cloned["def"].Double("phase_deg_at_epoch", 0.0);
                double nextPhase = Math.Round((((curPhase + 15.0) % 360.0) + 360.0) % 360.0, 3, MidpointRounding.AwayFromZero);
                cloned["def"]["phase_deg_at_epoch"] = JsonNode.FromDouble(nextPhase);
                SetCircularOrbit(cloned["def"]);
            }
            entries[createdBodyId] = cloned;
            return next;
        }

        public static JsonNode RemoveOuterBody(JsonNode doc, string bodyId, out string error)
        {
            error = string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(bodyId) || !doc["entries"].IsObject || !doc["entries"].ContainsKey(bodyId))
            {
                error = $"Body \"{bodyId}\" was not found.";
                return doc;
            }
            int bodyCount = 0;
            var dependents = new List<string>();
            foreach (var kv in doc["entries"].AsObject())
            {
                if (!kv.Value.IsObject || kv.Value.Str("kind", string.Empty) != "body") continue;
                bodyCount++;
                if (!string.Equals(kv.Key, bodyId, StringComparison.Ordinal) &&
                    kv.Value["def"].IsObject &&
                    string.Equals(kv.Value["def"].Str("parent", string.Empty), bodyId, StringComparison.Ordinal))
                {
                    dependents.Add(kv.Key);
                }
            }
            if (bodyCount <= 1)
            {
                error = "At least one outer body must remain in the pack.";
                return doc;
            }
            if (dependents.Count > 0)
            {
                error = $"Cannot remove \"{bodyId}\" while {string.Join(", ", dependents)} orbit(s) it as parent.";
                return doc;
            }
            var next = JsonNode.Parse(doc.ToJson());
            next["entries"].RemoveKey(bodyId);
            return next;
        }

        public static JsonNode UpdateOuterBodyMetadata(
            JsonNode doc,
            string bodyId,
            string zone = null,
            IReadOnlyList<string> oreFamilies = null,
            IReadOnlyList<string> spectralClasses = null,
            string outerKind = null,
            string parent = null,
            double? orbitAu = null,
            double? periodDays = null,
            double? phaseDegAtEpoch = null,
            double? radiusKm = null,
            double? surfaceMg = null,
            bool recalcKeplerPeriod = false)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(bodyId)) return doc;
            var next = JsonNode.Parse(doc.ToJson());
            var entries = next["entries"].AsObject();
            if (entries == null || !entries.TryGetValue(bodyId, out var entry) || !entry.IsObject) return next;
            var defNode = entry["def"];
            var def = defNode.AsObject();
            if (def == null) return next;

            if (!string.IsNullOrWhiteSpace(outerKind))
            {
                string trimmedKind = outerKind.Trim();
                def["outer_kind"] = JsonNode.FromString(trimmedKind);
                if (trimmedKind == "asteroid_cluster")
                {
                    if (string.IsNullOrEmpty(defNode.Str("zone", string.Empty)))
                        def["zone"] = JsonNode.FromString(defNode.Double("orbit_au", 3.2) < 3.0 ? "core" : "frontier");
                    if (!defNode["ore_families"].IsArray || defNode["ore_families"].AsArray().Count == 0)
                    {
                        var o = JsonNode.NewArray();
                        o.Add(JsonNode.FromString("ice_ore"));
                        o.Add(JsonNode.FromString("metal_ore"));
                        def["ore_families"] = o;
                    }
                    if (!defNode["spectral_classes"].IsArray || defNode["spectral_classes"].AsArray().Count == 0)
                    {
                        var s = JsonNode.NewArray();
                        s.Add(JsonNode.FromString("c_type"));
                        s.Add(JsonNode.FromString("s_type"));
                        def["spectral_classes"] = s;
                    }
                }
            }
            if (parent != null)
            {
                string p = parent.Trim();
                if (!string.IsNullOrEmpty(p) && !string.Equals(p, bodyId, StringComparison.Ordinal))
                    def["parent"] = JsonNode.FromString(p);
                else
                    defNode.RemoveKey("parent");
            }
            // The orbit of a body with many rows is what its table says, so these fields only follow it.
            var rows = defNode["elements"].AsArray();
            if (rows == null || rows.Count <= 1)
            {
                string before = defNode["orbit_au"].ToJson() + "|" + defNode["period_days"].ToJson() + "|" + defNode["phase_deg_at_epoch"].ToJson();
                if (orbitAu.HasValue && orbitAu.Value > 0.0 && !double.IsNaN(orbitAu.Value) && !double.IsInfinity(orbitAu.Value))
                    def["orbit_au"] = JsonNode.FromDouble(Math.Round(orbitAu.Value, 5, MidpointRounding.AwayFromZero));
                if (recalcKeplerPeriod && string.IsNullOrEmpty(defNode.Str("parent", string.Empty)))
                {
                    double oa = defNode.Double("orbit_au", 0.0);
                    if (oa > 0.0)
                        def["period_days"] = JsonNode.FromDouble(Math.Round(365.256 * Math.Pow(oa, 1.5), 3, MidpointRounding.AwayFromZero));
                }
                if (periodDays.HasValue && periodDays.Value > 0.0 && !double.IsNaN(periodDays.Value) && !double.IsInfinity(periodDays.Value))
                    def["period_days"] = JsonNode.FromDouble(Math.Round(periodDays.Value, 3, MidpointRounding.AwayFromZero));
                if (phaseDegAtEpoch.HasValue && !double.IsNaN(phaseDegAtEpoch.Value) && !double.IsInfinity(phaseDegAtEpoch.Value))
                {
                    double p = Math.Round(((phaseDegAtEpoch.Value % 360.0) + 360.0) % 360.0, 3, MidpointRounding.AwayFromZero);
                    def["phase_deg_at_epoch"] = JsonNode.FromDouble(p);
                }
                if (before != defNode["orbit_au"].ToJson() + "|" + defNode["period_days"].ToJson() + "|" + defNode["phase_deg_at_epoch"].ToJson())
                    SetCircularOrbit(defNode);
            }
            if (radiusKm.HasValue && !double.IsNaN(radiusKm.Value) && !double.IsInfinity(radiusKm.Value))
                def["radius_km"] = JsonNode.FromLong((long)Math.Max(1.0, Math.Min(MaxOuterRadiusKm, Math.Round(radiusKm.Value, MidpointRounding.AwayFromZero))));
            if (surfaceMg.HasValue && !double.IsNaN(surfaceMg.Value) && !double.IsInfinity(surfaceMg.Value))
                def["surface_mg"] = JsonNode.FromLong((long)Math.Max(1.0, Math.Min(MaxSurfaceMg, Math.Round(surfaceMg.Value, MidpointRounding.AwayFromZero))));

            if (zone != null)
                def["zone"] = JsonNode.FromString(zone);
            if (oreFamilies != null)
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < oreFamilies.Count; i++)
                    arr.AsArray().Add(JsonNode.FromString(oreFamilies[i]));
                def["ore_families"] = arr;
            }
            if (spectralClasses != null)
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < spectralClasses.Count; i++)
                    arr.AsArray().Add(JsonNode.FromString(spectralClasses[i]));
                def["spectral_classes"] = arr;
            }
            return next;
        }

        private static void AddFinding(StudioOuterBodiesAuditReport report, string code, string severity, string bodyId, string message)
        {
            report.Findings.Add(new StudioOuterBodyAuditFinding
            {
                Code = code,
                Severity = severity,
                BodyId = bodyId,
                Message = message,
            });
            if (severity == "error") report.ErrorCount++;
            else report.WarningCount++;
        }

        public static JsonNode StampOuterBodyPreset(JsonNode doc, string presetId, out string createdBodyId)
        {
            string norm = string.IsNullOrWhiteSpace(presetId) ? "main_belt_metallic" : presetId.Trim().ToLowerInvariant();
            string id = "main_belt_metallic";
            string outerKind = "asteroid_cluster";
            string parent = string.Empty;
            double orbitAu = 2.65;
            double periodDays = 0.0;
            double phaseDeg = 35.0;
            double radiusKm = 320.0;
            double surfaceMg = 1.0;
            string zone = "core";
            string[] ores = null;
            string[] spectrals = null;

            if (norm == "trojan_ice_cluster")
            {
                id = "trojan_ice_cluster";
                outerKind = "asteroid_cluster";
                orbitAu = 5.204;
                periodDays = 4332.406;
                phaseDeg = 312.562;
                radiusKm = 600.0;
                surfaceMg = 1.0;
                zone = "frontier";
                ores = new[] { "ice_ore", "carbon_ore" };
                spectrals = new[] { "c_type" };
            }
            else if (norm == "jovian_ice_moon")
            {
                id = "jovian_ice_moon";
                outerKind = "moon";
                parent = "jupiter";
                orbitAu = 0.00449;
                periodDays = 3.551;
                phaseDeg = 110.0;
                radiusKm = 1561.0;
                surfaceMg = 134.0;
                zone = null;
            }
            else if (norm == "kuiper_dwarf_world")
            {
                id = "kuiper_dwarf_world";
                outerKind = "planet";
                orbitAu = 39.48;
                periodDays = 0.0;
                phaseDeg = 240.0;
                radiusKm = 1188.0;
                surfaceMg = 63.0;
                zone = null;
            }
            else
            {
                ores = new[] { "metal_ore", "strategic_ore" };
                spectrals = new[] { "m_type", "s_type" };
            }

            var next = AddOuterBody(doc, out createdBodyId, id, outerKind, parent, orbitAu, periodDays, phaseDeg, radiusKm, surfaceMg, zone);
            if (!string.IsNullOrEmpty(createdBodyId) && (ores != null || spectrals != null))
            {
                next = UpdateOuterBodyMetadata(next, createdBodyId, oreFamilies: ores, spectralClasses: spectrals);
            }
            return next;
        }

        public static StudioOuterTransferMatrixReport ComputeOuterTransferMatrix(
            JsonNode doc,
            string originId,
            double dayOffset,
            double accelMg)
        {
            var rep = new StudioOuterTransferMatrixReport
            {
                OriginId = originId ?? string.Empty,
                DayOffset = dayOffset,
                AccelMg = accelMg,
            };
            var outer = Analyze(doc);
            if (outer.Bodies.Count == 0) return rep;
            var byId = IndexBodiesById(outer.Bodies);
            if (!byId.TryGetValue(rep.OriginId, out var origin))
                origin = outer.Bodies[0];
            rep.OriginId = origin.Id;

            for (int i = 0; i < outer.Bodies.Count; i++)
            {
                var dest = outer.Bodies[i];
                if (string.Equals(dest.Id, origin.Id, StringComparison.Ordinal)) continue;
                var est = ComputeFlipBurnTransit(origin, dest, dayOffset, accelMg, byId);
                rep.Rows.Add(new StudioOuterTransferMatrixRow
                {
                    ToId = dest.Id,
                    OuterKind = dest.OuterKind,
                    Zone = dest.Zone,
                    DistanceAu = est.DistanceAu,
                    DurationDays = est.DurationDays,
                    TotalDeltaVKms = est.TotalDeltaVKms,
                    DrayPropellantNeedT = est.DrayPropellantNeedT,
                    ExceedsDrayTankage = est.ExceedsDrayTankage,
                    SameParentSystem = est.SameParentSystem,
                });
            }

            rep.Rows.Sort((a, b) =>
            {
                int cmp = a.DurationDays.CompareTo(b.DurationDays);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.ToId, b.ToId);
            });
            rep.TotalDestinations = rep.Rows.Count;
            for (int i = 0; i < rep.Rows.Count; i++)
            {
                if (rep.Rows[i].ExceedsDrayTankage) rep.ExceedsDrayTankCount++;
                else rep.WithinDrayTankCount++;
            }
            if (rep.Rows.Count > 0)
            {
                rep.NearestBodyId = rep.Rows[0].ToId;
                rep.NearestDurationDays = rep.Rows[0].DurationDays;
                rep.FarthestBodyId = rep.Rows[rep.Rows.Count - 1].ToId;
                rep.FarthestDurationDays = rep.Rows[rep.Rows.Count - 1].DurationDays;
            }
            return rep;
        }

        private static double Round1Away(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);
        private static double Round2Away(double v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

        private static bool CanBodyRefuelExpedition(StudioEphemerisBody body, bool isOriginDepot)
        {
            if (isOriginDepot) return true;
            if (string.Equals(body.OuterKind, "planet", StringComparison.Ordinal)) return true;
            for (int i = 0; i < body.OreFamilies.Count; i++)
                if (string.Equals(body.OreFamilies[i], "ice_ore", StringComparison.Ordinal)) return true;
            return false;
        }

        public static StudioOuterExpeditionPlan PlanOuterExpedition(
            JsonNode doc,
            IReadOnlyList<string> waypoints,
            double startDayOffset = 0.0,
            double accelMg = 500.0,
            double dwellDaysPerStop = 1.0,
            double tankageT = DrayTankageT)
        {
            double safeTank = Math.Max(1.0, tankageT);
            double safeDwell = Math.Max(0.0, dwellDaysPerStop);
            var plan = new StudioOuterExpeditionPlan
            {
                StartDayOffset = startDayOffset,
                AccelMg = accelMg,
                DwellDaysPerStop = safeDwell,
                TankageT = safeTank,
            };

            var report = Analyze(doc);
            var byId = IndexBodiesById(report.Bodies);
            if (waypoints != null)
            {
                for (int i = 0; i < waypoints.Count; i++)
                {
                    string id = (waypoints[i] ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(id) || !byId.ContainsKey(id)) continue;
                    if (plan.Waypoints.Count > 0 && string.Equals(plan.Waypoints[plan.Waypoints.Count - 1], id, StringComparison.Ordinal))
                        continue;
                    plan.Waypoints.Add(id);
                }
            }

            var oreSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < plan.Waypoints.Count; i++)
            {
                var body = byId[plan.Waypoints[i]];
                for (int oi = 0; oi < body.OreFamilies.Count; oi++) oreSet.Add(body.OreFamilies[oi]);
            }
            plan.OresSampled.AddRange(oreSet);
            plan.OresSampled.Sort(StringComparer.Ordinal);

            if (plan.Waypoints.Count < 2)
            {
                plan.FeasibilityVerdict = "single_tank";
                plan.ExpeditionScore = 100;
                return plan;
            }

            double currentDay = startDayOffset;
            double fuelRemainingT = safeTank;
            double totalDist = 0.0;
            double totalFlight = 0.0;
            double totalDv = 0.0;
            double totalProp = 0.0;

            for (int i = 0; i < plan.Waypoints.Count - 1; i++)
            {
                var fromBody = byId[plan.Waypoints[i]];
                var toBody = byId[plan.Waypoints[i + 1]];
                var est = ComputeFlipBurnTransit(fromBody, toBody, currentDay, accelMg, byId);
                double needT = est.DrayPropellantNeedT;
                bool exceedsSingle = needT > safeTank;
                bool refueled = false;
                double refuelMass = 0.0;
                bool stranded = false;

                if (exceedsSingle)
                {
                    plan.ExceedsTankLegCount++;
                    fuelRemainingT = 0.0;
                }
                else if (fuelRemainingT + 1e-9 < needT)
                {
                    if (CanBodyRefuelExpedition(fromBody, i == 0))
                    {
                        refueled = true;
                        refuelMass = Round1Away(safeTank - fuelRemainingT);
                        fuelRemainingT = Round1Away(Math.Max(0.0, safeTank - needT));
                        plan.RefuelStopCount++;
                        plan.RefuelStopIds.Add(fromBody.Id);
                    }
                    else
                    {
                        stranded = true;
                        plan.StrandedLegCount++;
                        fuelRemainingT = 0.0;
                    }
                }
                else
                {
                    fuelRemainingT = Round1Away(Math.Max(0.0, fuelRemainingT - needT));
                }

                plan.Legs.Add(new StudioOuterExpeditionLeg
                {
                    LegIndex = i,
                    FromId = fromBody.Id,
                    ToId = toBody.Id,
                    DepartDay = Round1Away(currentDay),
                    ArrivalDay = Round1Away(currentDay + est.DurationDays),
                    DistanceAu = est.DistanceAu,
                    DurationDays = est.DurationDays,
                    TotalDeltaVKms = est.TotalDeltaVKms,
                    PropellantNeedT = needT,
                    RefueledAtDeparture = refueled,
                    RefueledMassT = refuelMass,
                    FuelRemainingAfterT = fuelRemainingT,
                    ExceedsSingleTank = exceedsSingle,
                    StrandedBeforeRefuel = stranded,
                });

                totalDist += est.DistanceAu;
                totalFlight += est.DurationDays;
                totalDv += est.TotalDeltaVKms;
                totalProp += needT;
                currentDay += est.DurationDays + (i < plan.Waypoints.Count - 2 ? safeDwell : 0.0);
            }

            plan.TotalDistanceAu = Round2Away(totalDist);
            plan.TotalFlightDays = Round1Away(totalFlight);
            plan.TotalDwellDays = Round1Away(Math.Max(0, plan.Waypoints.Count - 2) * safeDwell);
            plan.TotalMissionDays = Round1Away(plan.TotalFlightDays + plan.TotalDwellDays);
            plan.TotalDeltaVKms = Round1Away(totalDv);
            plan.TotalPropellantT = Round1Away(totalProp);
            plan.FeasibilityVerdict = (plan.ExceedsTankLegCount > 0 || plan.StrandedLegCount > 0)
                ? "infeasible"
                : (plan.RefuelStopCount > 0 ? "refuel_viable" : "single_tank");
            plan.ExpeditionScore = Math.Max(0, Math.Min(100,
                100 - plan.ExceedsTankLegCount * 40 - plan.StrandedLegCount * 35 - plan.RefuelStopCount * 8 - (plan.TotalMissionDays > 120.0 ? 10 : 0)));
            return plan;
        }

        public static StudioOuterExpeditionPlan PlanFrontierMiningCircuit(
            JsonNode doc,
            string originId,
            double startDayOffset = 0.0,
            double accelMg = 500.0,
            int maxStops = 3,
            double dwellDaysPerStop = 1.0,
            double tankageT = DrayTankageT)
        {
            var report = Analyze(doc);
            var byId = IndexBodiesById(report.Bodies);
            if (report.Bodies.Count == 0)
                return PlanOuterExpedition(doc, Array.Empty<string>(), startDayOffset, accelMg, dwellDaysPerStop, tankageT);
            if (string.IsNullOrEmpty(originId) || !byId.TryGetValue(originId, out var origin))
                origin = report.Bodies[0];

            var candidates = new List<StudioEphemerisBody>();
            for (int i = 0; i < report.Bodies.Count; i++)
            {
                var b = report.Bodies[i];
                if (!string.Equals(b.Id, origin.Id, StringComparison.Ordinal) && b.OreFamilies.Count > 0)
                    candidates.Add(b);
            }

            var visited = new HashSet<string>(StringComparer.Ordinal) { origin.Id };
            var route = new List<string> { origin.Id };
            int stopLimit = Math.Max(1, maxStops);
            var cur = origin;
            double curDay = startDayOffset;

            while (route.Count - 1 < stopLimit)
            {
                StudioEphemerisBody bestCand = null;
                double bestDur = double.PositiveInfinity;
                for (int i = 0; i < candidates.Count; i++)
                {
                    var cand = candidates[i];
                    if (visited.Contains(cand.Id)) continue;
                    var est = ComputeFlipBurnTransit(cur, cand, curDay, accelMg, byId);
                    if (est.DurationDays < bestDur - 1e-9 ||
                        (Math.Abs(est.DurationDays - bestDur) <= 1e-9 && bestCand != null && string.CompareOrdinal(cand.Id, bestCand.Id) < 0))
                    {
                        bestDur = est.DurationDays;
                        bestCand = cand;
                    }
                }
                if (bestCand == null) break;
                route.Add(bestCand.Id);
                visited.Add(bestCand.Id);
                curDay += bestDur + Math.Max(0.0, dwellDaysPerStop);
                cur = bestCand;
            }

            if (route.Count > 1) route.Add(origin.Id);
            return PlanOuterExpedition(doc, route, startDayOffset, accelMg, dwellDaysPerStop, tankageT);
        }

        private static readonly string[] CanonicalOreOrder = { "ice_ore", "carbon_ore", "metal_ore", "strategic_ore" };
        private static readonly string[] CanonicalSpectralOrder = { "c_type", "s_type", "m_type" };

        private static double Round3Away(double v) => Math.Round(v, 3, MidpointRounding.AwayFromZero);

        private static string ComputeReadinessGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        /// <summary>
        /// Advice on an outer bodies pack: what the server's loader refuses, belt ore and spectral class
        /// coverage, and what a Dray can reach. Only the server says that a pack is ready.
        /// </summary>
        public static StudioOuterBodiesReadinessReport AnalyzeOuterBodiesReadiness(JsonNode doc)
        {
            var report = Analyze(doc);
            var audit = AuditOuterBodies(doc);

            int coreClusterCount = 0;
            int frontierClusterCount = 0;
            var oreSeen = new HashSet<string>(StringComparer.Ordinal);
            var specSeen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < report.Bodies.Count; i++)
            {
                var b = report.Bodies[i];
                if (!string.Equals(b.OuterKind, "asteroid_cluster", StringComparison.Ordinal)) continue;
                if (string.Equals(b.Zone, "core", StringComparison.Ordinal)) coreClusterCount++;
                else if (string.Equals(b.Zone, "frontier", StringComparison.Ordinal)) frontierClusterCount++;
                for (int oi = 0; oi < b.OreFamilies.Count; oi++)
                {
                    if (KnownOreFamilies.Contains(b.OreFamilies[oi])) oreSeen.Add(b.OreFamilies[oi]);
                }
                for (int si = 0; si < b.SpectralClasses.Count; si++)
                {
                    if (KnownSpectralClasses.Contains(b.SpectralClasses[si])) specSeen.Add(b.SpectralClasses[si]);
                }
            }

            var res = new StudioOuterBodiesReadinessReport
            {
                BodyCount = report.Bodies.Count,
                PlanetCount = report.PlanetCount,
                MoonCount = report.MoonCount,
                ClusterCount = report.ClusterCount,
                CoreClusterCount = coreClusterCount,
                FrontierClusterCount = frontierClusterCount,
                SchemaErrorCount = audit.ErrorCount,
                SchemaWarningCount = audit.WarningCount,
            };

            for (int i = 0; i < CanonicalOreOrder.Length; i++)
            {
                string ore = CanonicalOreOrder[i];
                if (oreSeen.Contains(ore)) res.CoveredOreFamilies.Add(ore);
                else res.MissingOreFamilies.Add(ore);
            }
            for (int i = 0; i < CanonicalSpectralOrder.Length; i++)
            {
                string sp = CanonicalSpectralOrder[i];
                if (specSeen.Contains(sp)) res.CoveredSpectralClasses.Add(sp);
                else res.MissingSpectralClasses.Add(sp);
            }

            for (int i = 0; i < audit.Findings.Count; i++)
            {
                res.Findings.Add(audit.Findings[i]);
            }

            int penalty = audit.ErrorCount * 18 + audit.WarningCount * 7;
            int coverageGapCount = 0;

            if (report.Bodies.Count == 0)
            {
                res.Findings.Add(new StudioOuterBodyAuditFinding
                {
                    Code = "EMPTY_OUTER_BODIES_PACK",
                    Severity = "error",
                    BodyId = "(pack)",
                    Message = "Outer bodies pack has no authored bodies.",
                });
                penalty += 60;
                coverageGapCount++;
            }
            else
            {
                if (report.PlanetCount == 0)
                {
                    res.Findings.Add(new StudioOuterBodyAuditFinding
                    {
                        Code = "MISSING_PLANET_ANCHOR",
                        Severity = "warning",
                        BodyId = "(pack)",
                        Message = "Pack has no outer planet anchor authored.",
                    });
                    penalty += 8;
                    coverageGapCount++;
                }
                if (report.MoonCount == 0)
                {
                    res.Findings.Add(new StudioOuterBodyAuditFinding
                    {
                        Code = "MISSING_MOON_ANCHOR",
                        Severity = "warning",
                        BodyId = "(pack)",
                        Message = "Pack has no outer moon authored.",
                    });
                    penalty += 8;
                    coverageGapCount++;
                }
                if (coreClusterCount == 0)
                {
                    res.Findings.Add(new StudioOuterBodyAuditFinding
                    {
                        Code = "MISSING_CORE_CLUSTER",
                        Severity = "warning",
                        BodyId = "(pack)",
                        Message = "Pack has no core-zone asteroid cluster authored.",
                    });
                    penalty += 10;
                    coverageGapCount++;
                }
                if (frontierClusterCount == 0)
                {
                    res.Findings.Add(new StudioOuterBodyAuditFinding
                    {
                        Code = "MISSING_FRONTIER_CLUSTER",
                        Severity = "warning",
                        BodyId = "(pack)",
                        Message = "Pack has no frontier-zone asteroid cluster authored.",
                    });
                    penalty += 10;
                    coverageGapCount++;
                }
                for (int i = 0; i < res.MissingOreFamilies.Count; i++)
                {
                    string ore = res.MissingOreFamilies[i];
                    res.Findings.Add(new StudioOuterBodyAuditFinding
                    {
                        Code = "MISSING_ORE_FAMILY_COVERAGE",
                        Severity = "warning",
                        BodyId = "(pack)",
                        Message = $"No asteroid cluster in the pack yields canonical ore family '{ore}'.",
                    });
                    penalty += 7;
                    coverageGapCount++;
                }
                for (int i = 0; i < res.MissingSpectralClasses.Count; i++)
                {
                    string sp = res.MissingSpectralClasses[i];
                    res.Findings.Add(new StudioOuterBodyAuditFinding
                    {
                        Code = "MISSING_SPECTRAL_CLASS_COVERAGE",
                        Severity = "warning",
                        BodyId = "(pack)",
                        Message = $"No asteroid cluster in the pack carries spectral class '{sp}'.",
                    });
                    penalty += 5;
                    coverageGapCount++;
                }
            }

            int totalErr = 0;
            int totalWarn = 0;
            for (int i = 0; i < res.Findings.Count; i++)
            {
                if (string.Equals(res.Findings[i].Severity, "error", StringComparison.Ordinal)) totalErr++;
                else totalWarn++;
            }

            res.CoverageGapCount = coverageGapCount;
            res.TotalErrorCount = totalErr;
            res.TotalWarningCount = totalWarn;
            var defs = BodyDefs(doc);
            res.AutoFixableCount = audit.Findings.FindAll(f => Array.IndexOf(HealedCodes, f.Code) >= 0 &&
                defs.TryGetValue(f.BodyId, out var body) && HasKnownKind(body) &&
                (f.Code != "NESTED_MOON_PARENT" || PlanetAbove(defs, f.BodyId).Length > 0)).Count;
            res.ReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            res.ReadinessGrade = ComputeReadinessGrade(res.ReadinessScore);
            res.ReadyForRelease = totalErr == 0 && res.ReadinessScore >= 85;

            StudioEphemerisBody anchorBody = null;
            for (int i = 0; i < report.Bodies.Count; i++)
            {
                var b = report.Bodies[i];
                if (string.Equals(b.OuterKind, "asteroid_cluster", StringComparison.Ordinal) &&
                    string.Equals(b.Zone, "core", StringComparison.Ordinal))
                {
                    anchorBody = b;
                    break;
                }
            }
            if (anchorBody == null)
            {
                for (int i = 0; i < report.Bodies.Count; i++)
                {
                    if (string.Equals(report.Bodies[i].OuterKind, "asteroid_cluster", StringComparison.Ordinal))
                    {
                        anchorBody = report.Bodies[i];
                        break;
                    }
                }
            }
            if (anchorBody == null && report.Bodies.Count > 0) anchorBody = report.Bodies[0];

            res.AnchorBodyId = anchorBody != null ? anchorBody.Id : string.Empty;
            res.MiningCircuitFeasibility = "single_tank";
            res.MiningCircuitScore = 100;

            if (anchorBody != null && report.Bodies.Count >= 2)
            {
                var matrix = ComputeOuterTransferMatrix(doc, anchorBody.Id, 0.0, 100.0);
                res.ReachableEconomyCount = matrix.WithinDrayTankCount;
                res.TotalTransferDestinations = matrix.TotalDestinations;
                var circuit = PlanFrontierMiningCircuit(doc, anchorBody.Id, 0.0, 100.0, 3);
                res.MiningCircuitFeasibility = circuit.FeasibilityVerdict;
                res.MiningCircuitScore = circuit.ExpeditionScore;
            }

            return res;
        }

        /// <summary>
        /// The findings that the heal mends, on a body whose kind is known. A row out of range has no value to
        /// put in its place, and nor has an unknown parent.
        /// </summary>
        private static readonly string[] HealedCodes =
        {
            "NON_POSITIVE_ORBIT", "NON_POSITIVE_PERIOD",
            "NESTED_MOON_PARENT", "RADIUS_OUT_OF_BOUNDS", "GRAVITY_OUT_OF_BOUNDS", "EMPTY_ELEMENTS_TABLE",
            "MISSING_EPOCH_IC", "NON_MONOTONIC_ELEMENTS", "ELEMENTS_DISAGREE",
        };

        private static SortedDictionary<string, JsonNode> BodyDefs(JsonNode doc)
        {
            var defs = new SortedDictionary<string, JsonNode>(StringComparer.Ordinal);
            var entries = doc != null ? doc["entries"].AsObject() : null;
            if (entries == null) return defs;
            foreach (var kv in entries)
                if (kv.Value.Str("kind", string.Empty) == "body" && kv.Value["def"].IsObject) defs[kv.Key] = kv.Value["def"];
            return defs;
        }

        private static bool HasKnownKind(JsonNode def) => KnownOuterKinds.Contains(def.Str("outer_kind", string.Empty));

        /// <summary>The known planet that a moon's moon goes round in the end, or an empty name when there is none.</summary>
        private static string PlanetAbove(SortedDictionary<string, JsonNode> defs, string id)
        {
            string ParentOf(string of) => defs.TryGetValue(of, out var def) ? def.Str("parent", string.Empty) : string.Empty;
            string top = ParentOf(ParentOf(id));
            bool known = defs.ContainsKey(top) ? ParentOf(top).Length == 0 : Array.IndexOf(ParentsOutsideThePack, top) >= 0;
            return known && top != id ? top : string.Empty;
        }

        /// <summary>
        /// Changes only what the server's loader refuses (Q-53-21). A summary that disagrees with its
        /// elements table takes the table's numbers, and an empty table becomes one circular orbit. A moon of a
        /// moon goes to that moon's own planet. A parent that nobody knows stays as the author wrote it. So does a
        /// whole body of an unknown kind, because the figures that fit it depend on the kind.
        /// </summary>
        public static JsonNode HealOuterBodiesPack(JsonNode doc, out StudioOuterBodiesHealResult result)
        {
            result = new StudioOuterBodiesHealResult { BeforeReadiness = AnalyzeOuterBodiesReadiness(doc) };
            var next = doc != null ? doc.Clone() : JsonNode.NewObject();
            var defs = BodyDefs(next);

            foreach (var kv in defs)
            {
                var def = kv.Value;
                if (!HasKnownKind(def)) continue;
                string planet = PlanetAbove(defs, kv.Key);
                if (planet.Length > 0)
                {
                    def["parent"] = JsonNode.FromString(planet);
                    result.RepairedParents++;
                }
            }

            foreach (var def in defs.Values)
            {
                if (!HasKnownKind(def)) continue;
                string kind = def.Str("outer_kind", string.Empty);
                double radiusKm = def.Double("radius_km", 0.0);
                if (radiusKm < 1.0 || radiusKm > MaxOuterRadiusKm)
                {
                    def["radius_km"] = JsonNode.FromLong(
                        radiusKm >= 1.0 ? (long)MaxOuterRadiusKm : kind == "asteroid_cluster" ? 500 : kind == "moon" ? 1500 : 20000);
                    result.RepairedMetadata++;
                }
                double surfaceMg = def.Double("surface_mg", 0.0);
                if (surfaceMg < 1.0 || surfaceMg > MaxSurfaceMg)
                {
                    def["surface_mg"] = JsonNode.FromLong(
                        surfaceMg >= 1.0 ? (long)MaxSurfaceMg : kind == "asteroid_cluster" ? 1 : kind == "moon" ? 100 : 900);
                    result.RepairedMetadata++;
                }

                var ascending = new SortedDictionary<double, JsonNode>();
                var elements = def["elements"].AsArray();
                for (int i = 0; elements != null && i < elements.Count; i++)
                {
                    var row = elements[i].AsArray();
                    if (row == null || row.Count == 0 || !IsNumericNode(row[0])) continue;
                    double epoch = row[0].AsDouble(0.0);
                    if (!ascending.ContainsKey(epoch)) ascending[epoch] = elements[i];
                }
                var sorted = JsonNode.NewArray();
                foreach (var row in ascending.Values) sorted.Add(row.Clone());
                if (elements == null || sorted.ToJson() != def["elements"].ToJson())
                {
                    def["elements"] = sorted;
                    if (elements != null) result.RepairedElements++;
                }
                if (!IsNumericNode(def["epoch_ic"]))
                {
                    def["epoch_ic"] = ascending.Count > 0 ? sorted[0][0].Clone() : JsonNode.FromLong(DefaultEpochIc);
                    result.RepairedElements++;
                }

                foreach (var d in OrbitDisagreements(def))
                {
                    def[d.Key] = JsonNode.FromDouble(d.Value);
                    result.RepairedOrbitsAndPeriods++;
                }
                double orbitAu = def.Double("orbit_au", 0.0);
                if (orbitAu <= 0.0 || orbitAu > 100000.0)
                {
                    def["orbit_au"] = JsonNode.FromDouble(orbitAu > 0.0 ? 40.0 : kind == "moon" ? 0.008 : kind == "planet" ? 14.0 : 3.2);
                    result.RepairedOrbitsAndPeriods++;
                }
                double periodDays = def.Double("period_days", 0.0);
                if (periodDays <= 0.0 || periodDays > 1000000000.0)
                {
                    def["period_days"] = JsonNode.FromDouble(def.Str("parent", string.Empty).Length > 0
                        ? 7.2
                        : Round3Away(365.256 * Math.Pow(def.Double("orbit_au", 0.0), 1.5)));
                    result.RepairedOrbitsAndPeriods++;
                }
                if (ascending.Count == 0)
                {
                    SetCircularOrbit(def);
                    result.RepairedElements++;
                }
            }

            result.TotalChanges = result.RepairedParents + result.RepairedOrbitsAndPeriods + result.RepairedElements + result.RepairedMetadata;
            result.AfterReadiness = AnalyzeOuterBodiesReadiness(next);
            return next;
        }
    }

    public sealed class StudioOuterBodiesReadinessReport
    {
        public int BodyCount;
        public int PlanetCount;
        public int MoonCount;
        public int ClusterCount;
        public int CoreClusterCount;
        public int FrontierClusterCount;
        public readonly List<string> CoveredOreFamilies = new List<string>();
        public readonly List<string> MissingOreFamilies = new List<string>();
        public readonly List<string> CoveredSpectralClasses = new List<string>();
        public readonly List<string> MissingSpectralClasses = new List<string>();
        public int SchemaErrorCount;
        public int SchemaWarningCount;
        public int CoverageGapCount;
        public int TotalErrorCount;
        public int TotalWarningCount;
        public int AutoFixableCount;
        public string AnchorBodyId = string.Empty;
        public int ReachableEconomyCount;
        public int TotalTransferDestinations;
        public string MiningCircuitFeasibility = "single_tank";
        public int MiningCircuitScore = 100;
        public int ReadinessScore = 100;
        public string ReadinessGrade = "A";
        public bool ReadyForRelease = true;
        public readonly List<StudioOuterBodyAuditFinding> Findings = new List<StudioOuterBodyAuditFinding>();
    }

    public sealed class StudioOuterBodiesHealResult
    {
        public int RepairedParents;
        public int RepairedOrbitsAndPeriods;
        public int RepairedElements;
        public int RepairedMetadata;
        public int TotalChanges;
        public StudioOuterBodiesReadinessReport BeforeReadiness;
        public StudioOuterBodiesReadinessReport AfterReadiness;
    }

    public sealed class StudioOuterExpeditionLeg
    {
        public int LegIndex;
        public string FromId = string.Empty;
        public string ToId = string.Empty;
        public double DepartDay;
        public double ArrivalDay;
        public double DistanceAu;
        public double DurationDays;
        public double TotalDeltaVKms;
        public double PropellantNeedT;
        public bool RefueledAtDeparture;
        public double RefueledMassT;
        public double FuelRemainingAfterT;
        public bool ExceedsSingleTank;
        public bool StrandedBeforeRefuel;
    }

    public sealed class StudioOuterExpeditionPlan
    {
        public readonly List<string> Waypoints = new List<string>();
        public double StartDayOffset;
        public double AccelMg = 500.0;
        public double DwellDaysPerStop = 1.0;
        public double TankageT = TacSimOuterBodiesModel.DrayTankageT;
        public readonly List<StudioOuterExpeditionLeg> Legs = new List<StudioOuterExpeditionLeg>();
        public double TotalDistanceAu;
        public double TotalFlightDays;
        public double TotalDwellDays;
        public double TotalMissionDays;
        public double TotalDeltaVKms;
        public double TotalPropellantT;
        public int RefuelStopCount;
        public readonly List<string> RefuelStopIds = new List<string>();
        public int StrandedLegCount;
        public int ExceedsTankLegCount;
        public readonly List<string> OresSampled = new List<string>();
        public string FeasibilityVerdict = "single_tank";
        public int ExpeditionScore = 100;
    }
}
