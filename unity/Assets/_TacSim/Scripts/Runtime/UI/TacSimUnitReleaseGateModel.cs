// Pure DOM-free Unified Combat Unit & Ship Design Release Gate Scorecard & 1-Click 4-Stage Full Healer
// for Unity Content Studio (parity with web/src/lib/content/unit-release-gate.ts — Engine #101).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioUnitReleaseGateFinding
    {
        public string Severity = "warning"; // "error" | "warning"
        public string Pillar = "loadout";   // "schema" | "loadout" | "survivability" | "interior" | "flight"
        public string Code = string.Empty;
        public int Count;
        public bool AutoFixable;
        public string Message = string.Empty;
    }

    public sealed class StudioUnitReleaseGateReport
    {
        public bool HasUnit;
        public string UnitId = string.Empty;
        public string UnitLabel = "Unknown Unit";
        public string UnitClass = string.Empty;
        public bool IsShip;
        public bool HasInterior;
        public bool HasLogistics;
        public string MissionTargetId = "inner_corridor";
        public int LoadoutScore;
        public int SurvivabilityScore;
        public int InteriorScore;
        public int FlightScore;
        public int ErrorCount;
        public int WarningCount;
        public int AutoFixableCount;
        public int ReadinessScore;
        public string Grade = "F";
        public bool ReadyForRelease;
        public string NextPriorityAction = string.Empty;
        public readonly List<StudioUnitReleaseGateFinding> Findings = new List<StudioUnitReleaseGateFinding>();
        public TacSimUnitHardpointAuditModel.StudioUnitLoadoutReadinessReport Loadout;
        public TacSimUnitVulnerabilityModel.UnitSurvivabilityProfile Survivability;
        public TacSimShipInteriorAuditModel.StudioShipInteriorResilienceReport Interior;
        public TacSimShipLogisticsRailAuditModel.StudioShipFlightReadinessReport Flight;
    }

    public sealed class StudioUnitReleaseGateHealResult
    {
        public JsonNode Doc;
        public bool Healed;
        public int LoadoutFixes;
        public int SurvivabilityFixes;
        public int FlightFixes;
        public int InteriorFixes;
        public int TotalActions;
        public int ScoreBefore;
        public int ScoreAfter;
        public string GradeBefore = "F";
        public string GradeAfter = "F";
        public StudioUnitReleaseGateReport ReportBefore;
        public StudioUnitReleaseGateReport ReportAfter;
        public string Summary = string.Empty;
    }

    public static class TacSimUnitReleaseGateModel
    {
        private static string GradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static bool HasFinding(List<StudioUnitReleaseGateFinding> findings, string code)
        {
            for (int i = 0; i < findings.Count; i++)
            {
                if (string.Equals(findings[i].Code, code, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static string ResolveNextPriorityAction(List<StudioUnitReleaseGateFinding> findings)
        {
            if (findings.Count == 0) return "Unit design passes release gate — ready for PR";
            if (HasFinding(findings, "MISSING_UNIT_DEFINITION"))
                return "Add a valid unit entry definition before publishing";
            if (HasFinding(findings, "LOADOUT_ERROR"))
                return "Repair hardpoint component IDs, section refs, and thermal sink errors";
            if (HasFinding(findings, "SURVIVABILITY_ERROR"))
                return "Repair broken armor/consequence refs and silhouette band integrity";
            if (HasFinding(findings, "FLIGHT_LOGISTICS_ERROR"))
                return "Repair ship dry mass, drive law, landing thrust, or payload rail errors";
            if (HasFinding(findings, "INTERIOR_ERROR"))
                return "Repair ship interior compartment connectivity, berths sync, or payload ceiling";
            if (HasFinding(findings, "LOADOUT_WARNING"))
                return "Tune thermal dissipation, primary sight, power plant, and manifest requires";
            if (HasFinding(findings, "SURVIVABILITY_WARNING"))
                return "Add missing silhouette bands, kill condition, and normalize hit weights";
            if (HasFinding(findings, "FLIGHT_LOGISTICS_WARNING"))
                return "Size ship fuel and provisions for target corridor mission envelope";
            return "Polish ship interior hatches, store rooms, and compartment aliases";
        }

        public static StudioUnitReleaseGateReport AnalyzeReleaseGate(
            JsonNode doc,
            string missionTargetId = "inner_corridor")
        {
            var model = doc != null ? TacSimUnitDesignerModel.Parse(doc) : null;
            var loadout = TacSimUnitHardpointAuditModel.AnalyzeLoadoutReadiness(doc);
            var survivability = doc != null ? TacSimUnitVulnerabilityModel.AnalyzeSurvivabilityProfile(doc) : null;
            var interior = TacSimShipInteriorAuditModel.AnalyzeResilience(doc ?? JsonNode.NewObject());
            var flight = TacSimShipLogisticsRailAuditModel.AnalyzeFlightReadiness(doc, missionTargetId);

            if (model == null || survivability == null)
            {
                var emptyRep = new StudioUnitReleaseGateReport
                {
                    HasUnit = false,
                    UnitId = string.Empty,
                    UnitLabel = "Unknown Unit",
                    UnitClass = string.Empty,
                    IsShip = false,
                    HasInterior = false,
                    HasLogistics = false,
                    MissionTargetId = flight.TargetId,
                    LoadoutScore = 0,
                    SurvivabilityScore = 0,
                    InteriorScore = 0,
                    FlightScore = 0,
                    ErrorCount = 1,
                    WarningCount = 0,
                    AutoFixableCount = 0,
                    ReadinessScore = 0,
                    Grade = "F",
                    ReadyForRelease = false,
                    Loadout = loadout,
                    Survivability = survivability,
                    Interior = interior,
                    Flight = flight,
                };
                emptyRep.Findings.Add(new StudioUnitReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "schema",
                    Code = "MISSING_UNIT_DEFINITION",
                    Count = 1,
                    AutoFixable = false,
                    Message = "Document does not contain a valid combat unit or spacecraft definition.",
                });
                emptyRep.NextPriorityAction = ResolveNextPriorityAction(emptyRep.Findings);
                return emptyRep;
            }

            var findings = new List<StudioUnitReleaseGateFinding>();

            // 1. Loadout & Hardpoints
            if (loadout.Audit.ErrorCount > 0)
            {
                findings.Add(new StudioUnitReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "loadout",
                    Code = "LOADOUT_ERROR",
                    Count = loadout.Audit.ErrorCount,
                    AutoFixable = true,
                    Message = $"{loadout.Audit.ErrorCount} hardpoint/thermal loadout error(s) (score {loadout.LoadoutReadinessScore}%).",
                });
            }
            if (loadout.Audit.WarningCount > 0)
            {
                findings.Add(new StudioUnitReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "loadout",
                    Code = "LOADOUT_WARNING",
                    Count = loadout.Audit.WarningCount,
                    AutoFixable = loadout.NeedsHealing,
                    Message = $"{loadout.Audit.WarningCount} hardpoint/requires loadout warning(s).",
                });
            }

            // 2. Armor & Vulnerability Survivability
            if (survivability.IntegrityErrorCount > 0)
            {
                findings.Add(new StudioUnitReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "survivability",
                    Code = "SURVIVABILITY_ERROR",
                    Count = survivability.IntegrityErrorCount,
                    AutoFixable = survivability.NeedsHealing,
                    Message = $"{survivability.IntegrityErrorCount} armor/consequence integrity error(s) (score {survivability.SurvivabilityScore}%).",
                });
            }
            int survHealWarnCount =
                survivability.MissingStandardBands.Count +
                survivability.UnnormalizedBandCount +
                (survivability.HasKillCondition ? 0 : 1);
            int survTotalWarnCount = Math.Max(survivability.IntegrityWarningCount, survHealWarnCount);
            if (survTotalWarnCount > 0 || survivability.BilateralAsymmetric || survivability.ZeroArmorExposureCount > 0)
            {
                int warnCount =
                    survTotalWarnCount +
                    (survivability.BilateralAsymmetric ? 1 : 0) +
                    survivability.ZeroArmorExposureCount;
                findings.Add(new StudioUnitReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "survivability",
                    Code = "SURVIVABILITY_WARNING",
                    Count = warnCount,
                    AutoFixable = survHealWarnCount > 0,
                    Message = $"{warnCount} survivability/silhouette warning(s) across {survivability.PresentStandardBandCount}/5 standard bands.",
                });
            }

            // 3. Ship Interior Resilience
            bool hasInterior = interior.HasInterior;
            int interiorErrCount = hasInterior
                ? interior.Audit.ErrorCount + (interior.PayloadOverCeiling ? 1 : 0)
                : (interior.PayloadOverCeiling ? 1 : 0);
            if (interiorErrCount > 0)
            {
                findings.Add(new StudioUnitReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "interior",
                    Code = "INTERIOR_ERROR",
                    Count = interiorErrCount,
                    AutoFixable = interior.NeedsHealing,
                    Message = $"{interiorErrCount} ship interior/payload ceiling error(s) (resilience {interior.ResilienceScore}%).",
                });
            }
            if (hasInterior && interior.Audit.WarningCount > 0)
            {
                findings.Add(new StudioUnitReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "interior",
                    Code = "INTERIOR_WARNING",
                    Count = interior.Audit.WarningCount,
                    AutoFixable = interior.NeedsHealing,
                    Message = $"{interior.Audit.WarningCount} ship interior hatch/store/bay warning(s).",
                });
            }

            // 4. Ship Flight Logistics & Mission Envelope
            bool hasLogistics = flight.HasLogistics;
            if (hasLogistics)
            {
                if (flight.TotalErrors > 0)
                {
                    findings.Add(new StudioUnitReleaseGateFinding
                    {
                        Severity = "error",
                        Pillar = "flight",
                        Code = "FLIGHT_LOGISTICS_ERROR",
                        Count = flight.TotalErrors,
                        AutoFixable = flight.AutoFixableCount > 0,
                        Message = $"{flight.TotalErrors} flight logistics/rail error(s) for {flight.TargetId} (score {flight.ReadinessScore}%).",
                    });
                }
                if (flight.TotalWarnings > 0)
                {
                    findings.Add(new StudioUnitReleaseGateFinding
                    {
                        Severity = "warning",
                        Pillar = "flight",
                        Code = "FLIGHT_LOGISTICS_WARNING",
                        Count = flight.TotalWarnings,
                        AutoFixable = flight.AutoFixableCount > 0,
                        Message = $"{flight.TotalWarnings} flight endurance/envelope warning(s) for {flight.TargetId}.",
                    });
                }
            }

            int loadoutScore = loadout.LoadoutReadinessScore;
            int survivabilityScore = survivability.SurvivabilityScore;
            int interiorScore = (hasInterior || interior.PayloadOverCeiling) ? interior.ResilienceScore : 100;
            int flightScore = hasLogistics ? flight.ReadinessScore : 100;

            int rawWeighted;
            if (hasInterior && hasLogistics)
            {
                rawWeighted = loadoutScore * 25 + survivabilityScore * 25 + interiorScore * 25 + flightScore * 25;
            }
            else if (hasLogistics)
            {
                rawWeighted = loadoutScore * 35 + survivabilityScore * 35 + flightScore * 30;
            }
            else if (hasInterior)
            {
                rawWeighted = loadoutScore * 35 + survivabilityScore * 35 + interiorScore * 30;
            }
            else
            {
                rawWeighted = loadoutScore * 50 + survivabilityScore * 50;
            }

            int errorCount = 0;
            int autoFixableCount = 0;
            for (int i = 0; i < findings.Count; i++)
            {
                if (string.Equals(findings[i].Severity, "error", StringComparison.Ordinal)) errorCount++;
                if (findings[i].AutoFixable) autoFixableCount++;
            }
            int warningCount = findings.Count - errorCount;

            int readinessScore = (rawWeighted + 50) / 100;
            if (errorCount > 0 && readinessScore > 89)
                readinessScore = 89;
            string grade = GradeForScore(readinessScore);
            bool readyForRelease = errorCount == 0 && readinessScore >= 75;

            var rep = new StudioUnitReleaseGateReport
            {
                HasUnit = true,
                UnitId = model.UnitId,
                UnitLabel = model.Label,
                UnitClass = model.UnitClass,
                IsShip = model.IsShip || loadout.IsShip || hasLogistics,
                HasInterior = hasInterior,
                HasLogistics = hasLogistics,
                MissionTargetId = flight.TargetId,
                LoadoutScore = loadoutScore,
                SurvivabilityScore = survivabilityScore,
                InteriorScore = interiorScore,
                FlightScore = flightScore,
                ErrorCount = errorCount,
                WarningCount = warningCount,
                AutoFixableCount = autoFixableCount,
                ReadinessScore = readinessScore,
                Grade = grade,
                ReadyForRelease = readyForRelease,
                NextPriorityAction = ResolveNextPriorityAction(findings),
                Loadout = loadout,
                Survivability = survivability,
                Interior = interior,
                Flight = flight,
            };
            rep.Findings.AddRange(findings);
            return rep;
        }

        public static StudioUnitReleaseGateHealResult HealUnitFull(
            JsonNode doc,
            string missionTargetId = "inner_corridor")
        {
            var reportBefore = AnalyzeReleaseGate(doc, missionTargetId);
            if (!reportBefore.HasUnit)
            {
                return new StudioUnitReleaseGateHealResult
                {
                    Doc = doc,
                    Healed = false,
                    ScoreBefore = reportBefore.ReadinessScore,
                    ScoreAfter = reportBefore.ReadinessScore,
                    GradeBefore = reportBefore.Grade,
                    GradeAfter = reportBefore.Grade,
                    ReportBefore = reportBefore,
                    ReportAfter = reportBefore,
                    Summary = "No valid combat unit or spacecraft definition found to heal.",
                };
            }

            var curDoc = doc;
            int loadoutFixes = 0;
            int survivabilityFixes = 0;
            int flightFixes = 0;
            int interiorFixes = 0;

            // Stage 1: Hardpoint & thermal loadout
            var nextLoad = TacSimUnitHardpointAuditModel.HealLoadout(curDoc, out var loadRes);
            if (loadRes != null && loadRes.Healed && loadRes.TotalFixes > 0)
            {
                curDoc = nextLoad;
                loadoutFixes = loadRes.TotalFixes;
            }

            // Stage 2: Armor & vulnerability integrity
            var nextSurv = TacSimUnitVulnerabilityModel.HealVulnerabilityIntegrity(curDoc, out var survRes);
            if (survRes != null && survRes.Healed && survRes.TotalFixes > 0)
            {
                curDoc = nextSurv;
                survivabilityFixes = survRes.TotalFixes;
            }

            // Stage 3: Ship flight logistics
            var midFlight = TacSimShipLogisticsRailAuditModel.AnalyzeFlightReadiness(curDoc, missionTargetId);
            if (midFlight.HasLogistics && midFlight.AutoFixableCount > 0)
            {
                var flightRes = TacSimShipLogisticsRailAuditModel.HealFlightLogistics(curDoc, missionTargetId);
                if (flightRes != null && flightRes.Changed && flightRes.TotalActions > 0)
                {
                    curDoc = flightRes.Doc;
                    flightFixes = flightRes.TotalActions;
                }
            }

            // Stage 4: Ship interior resilience & payload ceiling sync
            var midInterior = TacSimShipInteriorAuditModel.AnalyzeResilience(curDoc);
            if (midInterior.NeedsHealing)
            {
                var nextInt = TacSimShipInteriorAuditModel.HealInteriorFull(curDoc, out var intRes);
                if (intRes != null && intRes.Healed && intRes.TotalFixes > 0)
                {
                    curDoc = nextInt;
                    interiorFixes = intRes.TotalFixes;
                }
            }

            int totalActions = loadoutFixes + survivabilityFixes + flightFixes + interiorFixes;
            var reportAfter = totalActions > 0 ? AnalyzeReleaseGate(curDoc, missionTargetId) : reportBefore;

            if (totalActions == 0)
            {
                return new StudioUnitReleaseGateHealResult
                {
                    Doc = doc,
                    Healed = false,
                    ScoreBefore = reportBefore.ReadinessScore,
                    ScoreAfter = reportBefore.ReadinessScore,
                    GradeBefore = reportBefore.Grade,
                    GradeAfter = reportBefore.Grade,
                    ReportBefore = reportBefore,
                    ReportAfter = reportAfter,
                    Summary = $"Unit \"{reportBefore.UnitLabel}\" already passes all automated release-gate checks (Grade {reportBefore.Grade} {reportBefore.ReadinessScore}%).",
                };
            }

            var parts = new List<string>();
            if (loadoutFixes > 0) parts.Add($"{loadoutFixes} loadout fix(es)");
            if (survivabilityFixes > 0) parts.Add($"{survivabilityFixes} survivability fix(es)");
            if (flightFixes > 0) parts.Add($"{flightFixes} flight logistics fix(es)");
            if (interiorFixes > 0) parts.Add($"{interiorFixes} interior fix(es)");

            return new StudioUnitReleaseGateHealResult
            {
                Doc = curDoc,
                Healed = true,
                LoadoutFixes = loadoutFixes,
                SurvivabilityFixes = survivabilityFixes,
                FlightFixes = flightFixes,
                InteriorFixes = interiorFixes,
                TotalActions = totalActions,
                ScoreBefore = reportBefore.ReadinessScore,
                ScoreAfter = reportAfter.ReadinessScore,
                GradeBefore = reportBefore.Grade,
                GradeAfter = reportAfter.Grade,
                ReportBefore = reportBefore,
                ReportAfter = reportAfter,
                Summary = $"Healed unit \"{reportAfter.UnitLabel}\" ({totalActions} action(s): {string.Join(", ", parts)}) — Grade {reportBefore.Grade} ({reportBefore.ReadinessScore}%) -> Grade {reportAfter.Grade} ({reportAfter.ReadinessScore}%).",
            };
        }
    }
}
