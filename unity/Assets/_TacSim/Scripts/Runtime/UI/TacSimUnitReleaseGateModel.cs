// Pure DOM-free Unified Combat Unit & Ship Design Release Gate Scorecard & 1-Click 4-Stage Full Healer
// for Unity Content Studio (parity with web/src/lib/content/unit-release-gate.ts — Engine #101).
using System;
using System.Collections.Generic;
using System.Text;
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

        /// <summary>The pillar that already reports a unit validator's error. The gate reports the rest itself.</summary>
        private static readonly Dictionary<string, string> PillarOfIssue = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "duplicate_component_id", "loadout" },
            { "dangling_component_section", "loadout" },
            { "missing_heat_sink", "loadout" },
            { "broken_struck_through", "survivability" },
            { "duplicate_facet_band", "survivability" },
            { "bad_hit_weights", "survivability" },
            { "dangling_weight_section", "survivability" },
            { "invalid_logistics", "flight" },
            { "invalid_interior_store", "interior" },
            { "invalid_interior_space", "interior" },
            { "invalid_interior_exit", "interior" },
            { "dangling_interior_exit", "interior" },
        };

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
            if (findings.Count == 0) return "No fault found here. The server's Check decides whether the unit can go live";
            if (HasFinding(findings, "MISSING_UNIT_DEFINITION"))
                return "Add a valid unit entry definition before publishing";
            var schema = findings.Find(f => f.Code == "SCHEMA_ERROR");
            if (schema != null) return schema.Message;
            if (HasFinding(findings, "LOADOUT_ERROR"))
                return "Repair hardpoint component IDs, section refs, power fields, and thermal sink errors";
            if (HasFinding(findings, "SURVIVABILITY_ERROR"))
                return "Repair broken armor/consequence refs and silhouette band integrity";
            if (HasFinding(findings, "FLIGHT_LOGISTICS_ERROR"))
                return "Repair ship dry mass, berths, drive law, or payload rail errors";
            if (HasFinding(findings, "INTERIOR_ERROR"))
                return "Repair ship interior compartment connectivity, berths sync, or payload ceiling";
            if (HasFinding(findings, "LOADOUT_WARNING"))
                return "Check thermal dissipation, primary sight, power plant, and manifest requires";
            if (HasFinding(findings, "SURVIVABILITY_WARNING"))
                return "Check the silhouette bands, kill condition, hit weights, and flank armor";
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
                    AutoFixable = false,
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
                    AutoFixable = false,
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
                        AutoFixable = false,
                        Message = $"{flight.TotalWarnings} flight endurance/envelope warning(s) for {flight.TargetId}.",
                    });
                }
            }

            // 5. What the unit validator refuses and no pillar above reports
            var schemaErrors = TacSimUnitDesignerModel.Validate(model).FindAll(issue =>
                issue.IsError &&
                !(PillarOfIssue.TryGetValue(issue.Code, out string pillar) &&
                  findings.Exists(x => x.Severity == "error" && x.Pillar == pillar)));
            if (schemaErrors.Count > 0)
            {
                findings.Insert(0, new StudioUnitReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "schema",
                    Code = "SCHEMA_ERROR",
                    Count = schemaErrors.Count,
                    AutoFixable = false,
                    Message = $"{schemaErrors.Count} fault(s) that the server refuses. First: {schemaErrors[0].Message}",
                });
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

        /// <summary>Mend what the loader refuses in a unit, and nothing else (Q-53-21).</summary>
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
                    Summary = $"Nothing in unit \"{reportBefore.UnitLabel}\" can be mended here (advice score {reportBefore.ReadinessScore}%).",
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
                Summary = $"Healed unit \"{reportAfter.UnitLabel}\" ({totalActions} action(s): {string.Join(", ", parts)}) — advice score {reportBefore.ReadinessScore}% -> {reportAfter.ReadinessScore}%.",
            };
        }

        // =========================================================================
        // Multi-Pack Ship & Combat Unit Catalog Fleet Release Matrix
        // (PR 269 / Engine #151)
        // =========================================================================

        public sealed class StudioUnitCatalogPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
        }

        public sealed class StudioUnitFleetMatrixFinding
        {
            public string Severity = "warning"; // "error" | "warning"
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioUnitFleetMatrixRow
        {
            public string PackId = string.Empty;
            public string UnitId = string.Empty;
            public string Label = string.Empty;
            public string UnitClass = string.Empty;
            public bool IsShip;
            public bool HasInterior;
            public bool HasLogistics;
            public int TotalArmor;
            public int TotalInternals;
            public int SectionCount;
            public int HardpointCount;
            public int LoadoutScore;
            public int SurvivabilityScore;
            public int InteriorScore;
            public int FlightScore;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public int ErrorCount;
            public int WarningCount;
            public int AutoFixableCount;
        }

        public sealed class StudioCatalogUnitFleetMatrixReport
        {
            public string MissionTargetId = "inner_corridor";
            public int TotalPacks;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int ShipCount;
            public int GroundCount;
            public int InteriorCount;
            public int LogisticsCount;
            public readonly List<string> CoveredClasses = new List<string>();
            public readonly List<string> MissingClasses = new List<string>();
            public int AverageReadinessScore;
            public int MinReadinessScore;
            public int MaxReadinessScore;
            public int TotalArmorPool;
            public int TotalInternalsPool;
            public int TotalHardpoints;
            public int TotalAutoFixableCount;
            public int ErrorCount;
            public int WarningCount;
            public int FleetScore;
            public string Grade = "F";
            public readonly List<StudioUnitFleetMatrixRow> Units = new List<StudioUnitFleetMatrixRow>();
            public readonly List<StudioUnitFleetMatrixFinding> Findings = new List<StudioUnitFleetMatrixFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] CanonicalFleetClasses =
        {
            "armour",
            "capital",
            "drone",
            "hauler",
            "station",
            "vehicle",
        };

        private static int RoundIntAwayUnit(double val)
        {
            return val >= 0.0 ? (int)Math.Floor(val + 0.5) : -(int)Math.Floor(-val + 0.5);
        }

        private static string NormalizeFleetMissionTarget(string targetId)
        {
            if (string.Equals(targetId, "belt_local", StringComparison.Ordinal) ||
                string.Equals(targetId, "deep_roundtrip", StringComparison.Ordinal))
            {
                return targetId;
            }
            return "inner_corridor";
        }

        public static bool IsUnitPackDoc(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            var dict = entries.AsObject();
            if (dict == null) return false;
            foreach (var kv in dict)
            {
                var rec = kv.Value;
                if (rec == null || !rec.IsObject) continue;
                if (string.Equals(rec.Str("kind", string.Empty), "unit", StringComparison.Ordinal) &&
                    rec["def"] != null && rec["def"].IsObject)
                {
                    return true;
                }
            }
            return false;
        }

        public static StudioCatalogUnitFleetMatrixReport AuditCatalogUnitFleetMatrix(
            IReadOnlyList<StudioUnitCatalogPackInput> inputs,
            string missionTargetId = "inner_corridor")
        {
            string effectiveTarget = NormalizeFleetMissionTarget(missionTargetId);
            var rep = new StudioCatalogUnitFleetMatrixReport
            {
                MissionTargetId = effectiveTarget,
            };

            var unitIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var labelOwners = new Dictionary<string, (string display, List<string> ids)>(StringComparer.Ordinal);

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null || !IsUnitPackDoc(input.Doc)) continue;

                    var manifest = input.Doc["manifest"];
                    string manifestId = manifest != null && manifest.IsObject ? manifest.Str("id", string.Empty).Trim() : string.Empty;
                    string trimmedPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId)
                        ? trimmedPackId
                        : (!string.IsNullOrEmpty(manifestId) ? manifestId : $"unit_{i + 1}");

                    var model = TacSimUnitDesignerModel.Parse(input.Doc);
                    var gate = AnalyzeReleaseGate(input.Doc, effectiveTarget);
                    if (model == null || !gate.HasUnit) continue;

                    string unitId = !string.IsNullOrEmpty(gate.UnitId)
                        ? gate.UnitId
                        : (!string.IsNullOrEmpty(model.UnitId) ? model.UnitId : packId);
                    string rawLabel = (!string.IsNullOrEmpty(gate.UnitLabel) ? gate.UnitLabel : model.Label) ?? string.Empty;
                    string label = !string.IsNullOrEmpty(rawLabel.Trim()) ? rawLabel.Trim() : unitId;
                    string rawClass = (!string.IsNullOrEmpty(gate.UnitClass) ? gate.UnitClass : model.UnitClass) ?? string.Empty;
                    string unitClass = !string.IsNullOrEmpty(rawClass.Trim()) ? rawClass.Trim().ToLowerInvariant() : "armour";

                    if (!unitIdOwners.TryGetValue(unitId, out var idBucket))
                    {
                        idBucket = new List<string>();
                        unitIdOwners[unitId] = idBucket;
                    }
                    idBucket.Add(packId);

                    string lowerLabel = label.ToLowerInvariant();
                    if (!labelOwners.TryGetValue(lowerLabel, out var lblBucket))
                    {
                        lblBucket = (label, new List<string>());
                        labelOwners[lowerLabel] = lblBucket;
                    }
                    lblBucket.ids.Add(unitId);

                    rep.Units.Add(new StudioUnitFleetMatrixRow
                    {
                        PackId = packId,
                        UnitId = unitId,
                        Label = label,
                        UnitClass = unitClass,
                        IsShip = gate.IsShip,
                        HasInterior = gate.HasInterior,
                        HasLogistics = gate.HasLogistics,
                        TotalArmor = model.TotalArmor,
                        TotalInternals = model.TotalInternals,
                        SectionCount = model.Sections.Count,
                        HardpointCount = model.Components.Count,
                        LoadoutScore = gate.LoadoutScore,
                        SurvivabilityScore = gate.SurvivabilityScore,
                        InteriorScore = gate.InteriorScore,
                        FlightScore = gate.FlightScore,
                        ReadinessScore = gate.ReadinessScore,
                        Grade = gate.Grade,
                        ReadyForRelease = gate.ReadyForRelease,
                        ErrorCount = gate.ErrorCount,
                        WarningCount = gate.WarningCount,
                        AutoFixableCount = gate.AutoFixableCount,
                    });
                }
            }

            // Sort weakest-first deterministically
            rep.Units.Sort((a, b) =>
            {
                int c = (a.ReadyForRelease ? 1 : 0).CompareTo(b.ReadyForRelease ? 1 : 0);
                if (c != 0) return c;
                c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (c != 0) return c;
                c = b.ErrorCount.CompareTo(a.ErrorCount);
                if (c != 0) return c;
                c = b.WarningCount.CompareTo(a.WarningCount);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.UnitId, b.UnitId);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            int totalPacks = rep.Units.Count;
            int readyPackCount = 0;
            int shipCount = 0;
            int groundCount = 0;
            int interiorCount = 0;
            int logisticsCount = 0;
            int sumReadiness = 0;
            int minReadinessScore = totalPacks > 0 ? 100 : 0;
            int maxReadinessScore = 0;
            int totalArmorPool = 0;
            int totalInternalsPool = 0;
            int totalHardpoints = 0;
            int totalAutoFixableCount = 0;
            var classCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            for (int i = 0; i < rep.Units.Count; i++)
            {
                var r = rep.Units[i];
                if (r.ReadyForRelease) readyPackCount++;
                if (r.IsShip) shipCount++;
                else groundCount++;
                if (r.HasInterior) interiorCount++;
                if (r.HasLogistics) logisticsCount++;
                sumReadiness += r.ReadinessScore;
                if (r.ReadinessScore < minReadinessScore) minReadinessScore = r.ReadinessScore;
                if (r.ReadinessScore > maxReadinessScore) maxReadinessScore = r.ReadinessScore;
                totalArmorPool += r.TotalArmor;
                totalInternalsPool += r.TotalInternals;
                totalHardpoints += r.HardpointCount;
                totalAutoFixableCount += r.AutoFixableCount;
                classCounts[r.UnitClass] = (classCounts.TryGetValue(r.UnitClass, out int cc) ? cc : 0) + 1;
            }

            int blockedPackCount = totalPacks - readyPackCount;
            int averageReadinessScore = totalPacks > 0 ? RoundIntAwayUnit((double)sumReadiness / totalPacks) : 0;

            for (int ci = 0; ci < CanonicalFleetClasses.Length; ci++)
            {
                string cls = CanonicalFleetClasses[ci];
                if (classCounts.TryGetValue(cls, out int cnt) && cnt > 0) rep.CoveredClasses.Add(cls);
                else rep.MissingClasses.Add(cls);
            }

            if (totalPacks == 0)
            {
                rep.Findings.Add(new StudioUnitFleetMatrixFinding
                {
                    Severity = "error",
                    Code = "EMPTY_UNIT_FLEET",
                    TargetId = "fleet",
                    Message = "No valid ship or combat unit packs were supplied to audit.",
                });
            }
            else
            {
                for (int i = 0; i < rep.Units.Count; i++)
                {
                    var r = rep.Units[i];
                    if (!r.ReadyForRelease)
                    {
                        rep.Findings.Add(new StudioUnitFleetMatrixFinding
                        {
                            Severity = "error",
                            Code = "UNIT_PACK_NOT_READY",
                            TargetId = r.PackId,
                            Message = $"Unit pack '{r.PackId}' ({r.UnitId}) is not release-ready (Grade {r.Grade} {r.ReadinessScore}%, {r.ErrorCount}e/{r.WarningCount}w).",
                        });
                    }
                }

                var sortedIds = new List<string>(unitIdOwners.Keys);
                sortedIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedIds.Count; i++)
                {
                    string uid = sortedIds[i];
                    var owners = unitIdOwners[uid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioUnitFleetMatrixFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_UNIT_ID",
                            TargetId = uid,
                            Message = $"Duplicate unit entry '{uid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var sortedLabels = new List<string>(labelOwners.Keys);
                sortedLabels.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedLabels.Count; i++)
                {
                    string lk = sortedLabels[i];
                    var bucket = labelOwners[lk];
                    if (bucket.ids.Count > 1)
                    {
                        var sortedIdsForLbl = new List<string>(bucket.ids);
                        sortedIdsForLbl.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioUnitFleetMatrixFinding
                        {
                            Severity = "warning",
                            Code = "DUPLICATE_UNIT_LABEL",
                            TargetId = sortedIdsForLbl.Count > 0 ? sortedIdsForLbl[0] : lk,
                            Message = $"Duplicate unit label '{bucket.display}' shared by: {string.Join(", ", sortedIdsForLbl)}.",
                        });
                    }
                }

                if (shipCount == 0)
                {
                    rep.Findings.Add(new StudioUnitFleetMatrixFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_FLEET_DOMAIN",
                        TargetId = "ship",
                        Message = "Fleet catalog has zero spacecraft/interior-capable ships; author hauler, vehicle, or capital ship packs.",
                    });
                }
                if (groundCount == 0)
                {
                    rep.Findings.Add(new StudioUnitFleetMatrixFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_FLEET_DOMAIN",
                        TargetId = "ground",
                        Message = "Fleet catalog has zero ground combat or structure units; author combat tank, drone, or station packs.",
                    });
                }

                for (int i = 0; i < rep.MissingClasses.Count; i++)
                {
                    string mc = rep.MissingClasses[i];
                    rep.Findings.Add(new StudioUnitFleetMatrixFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_UNIT_CLASS",
                        TargetId = mc,
                        Message = $"Fleet catalog has zero '{mc}' class units across the 6 canonical TacSim classes.",
                    });
                }

                for (int i = 0; i < rep.Units.Count; i++)
                {
                    var r = rep.Units[i];
                    if (r.IsShip && (!r.HasInterior || !r.HasLogistics))
                    {
                        var missingParts = new List<string>();
                        if (!r.HasInterior) missingParts.Add("interior deck graph");
                        if (!r.HasLogistics) missingParts.Add("flight logistics block");
                        rep.Findings.Add(new StudioUnitFleetMatrixFinding
                        {
                            Severity = "warning",
                            Code = "SHIP_WITHOUT_LOGISTICS_OR_INTERIOR",
                            TargetId = r.UnitId,
                            Message = $"Spacecraft '{r.UnitId}' is missing {string.Join(" and ", missingParts)}.",
                        });
                    }
                }
            }

            int errorCount = 0;
            int warningCount = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (string.Equals(rep.Findings[i].Severity, "error", StringComparison.Ordinal)) errorCount++;
                else warningCount++;
            }

            int fleetScore = totalPacks == 0
                ? 0
                : Math.Max(0, Math.Min(100, averageReadinessScore - errorCount * 15 - warningCount * 5));
            string grade = GradeForScore(fleetScore);

            rep.TotalPacks = totalPacks;
            rep.ReadyPackCount = readyPackCount;
            rep.BlockedPackCount = blockedPackCount;
            rep.ShipCount = shipCount;
            rep.GroundCount = groundCount;
            rep.InteriorCount = interiorCount;
            rep.LogisticsCount = logisticsCount;
            rep.AverageReadinessScore = averageReadinessScore;
            rep.MinReadinessScore = minReadinessScore;
            rep.MaxReadinessScore = maxReadinessScore;
            rep.TotalArmorPool = totalArmorPool;
            rep.TotalInternalsPool = totalInternalsPool;
            rep.TotalHardpoints = totalHardpoints;
            rep.TotalAutoFixableCount = totalAutoFixableCount;
            rep.ErrorCount = errorCount;
            rep.WarningCount = warningCount;
            rep.FleetScore = fleetScore;
            rep.Grade = grade;
            rep.Summary = $"Unit Fleet Matrix Grade {grade} ({fleetScore}%) · {readyPackCount}/{totalPacks} ready ({shipCount} ship / {groundCount} ground) · Classes {rep.CoveredClasses.Count}/6 · Avg {averageReadinessScore}% · {errorCount}e/{warningCount}w";

            var md = new StringBuilder();
            md.Append("## Ship & Combat Unit Catalog Fleet Release Matrix\n\n");
            md.Append($"- **Score:** Grade {grade} ({fleetScore}%) — {errorCount} error(s), {warningCount} warning(s)\n");
            md.Append($"- **Fleet:** {totalPacks} unit(s) ({readyPackCount}/{totalPacks} release-ready · {shipCount} ship / {groundCount} ground · {interiorCount} interior · {logisticsCount} logistics · target `{effectiveTarget}`)\n");
            md.Append($"- **Class Coverage:** {rep.CoveredClasses.Count}/6 ({(rep.CoveredClasses.Count > 0 ? string.Join(", ", rep.CoveredClasses) : "none")}) · missing: {(rep.MissingClasses.Count > 0 ? string.Join(", ", rep.MissingClasses) : "none")}\n");
            md.Append($"- **Readiness & Pool:** avg {averageReadinessScore}% (range {minReadinessScore}%..{maxReadinessScore}%) · {totalArmorPool} armor · {totalInternalsPool} internals · {totalHardpoints} hardpoint(s) · {totalAutoFixableCount} auto-fixable");

            if (rep.Units.Count > 0)
            {
                md.Append("\n\n### Unit Release Roster (Weakest First)\n\n");
                md.Append("| Unit | Class | Domain | Armor / Int | Hardpoints | Loadout | Surv | Readiness | Status |\n");
                md.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Units.Count; i++)
                {
                    var r = rep.Units[i];
                    md.Append($"\n| `{r.UnitId}` ({r.Label}) | {r.UnitClass} | {(r.IsShip ? "ship" : "ground")} | {r.TotalArmor} / {r.TotalInternals} | {r.HardpointCount} | {r.LoadoutScore}% | {r.SurvivabilityScore}% | {r.Grade} ({r.ReadinessScore}%) | {(r.ReadyForRelease ? "ready" : "blocked")} |");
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
