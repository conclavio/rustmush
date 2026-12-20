// Pure DOM-free Unified Station Release Gate Scorecard & 1-Click 5-Stage Full Station Healer
// for Unity Content Studio (parity with web/src/lib/content/station-release-gate.ts — Engine #99).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioStationReleaseGateFinding
    {
        public string Severity = "warning"; // "error" | "warning"
        public string Pillar = "layout";    // "layout" | "topology" | "prose" | "details" | "port" | "resilience"
        public string Code = string.Empty;
        public string FocusId = string.Empty;
        public int Count;
        public bool AutoFixable;
        public string Message = string.Empty;
    }

    public sealed class StudioStationReleaseGateReport
    {
        public string PackId = string.Empty;
        public string StationName = "Station";
        public string Category = "station";
        public int RoomCount;
        public int DeckCount;
        public int ExitCount;
        public int ItemCount;
        public string MatchedPortId = string.Empty;
        public int LayoutScore;
        public int WalkabilityScore;
        public int EvacuationScore;
        public int TopologyScore;
        public int ProseScore;
        public int DetailScore;
        public int PortAccessScore;
        public int ResilienceScore;
        public string ResilienceGrade = "A";
        public int LayoutErrorCount;
        public int ErrorCount;
        public int WarningCount;
        public int AutoFixableCount;
        public int ReadinessScore;
        public string Grade = "A";
        public bool ReadyForRelease = true;
        public string NextPriorityAction = string.Empty;
        public readonly List<StudioStationReleaseGateFinding> Findings = new List<StudioStationReleaseGateFinding>();
        public StudioStationWalkabilityReport Walkability;
        public TacSimStationWalkabilityModel.StudioStationEvacuationReport Evacuation;
        public TacSimStationWalkabilityModel.StudioStationStructuralResilienceReport Resilience;
        public StudioStationProseLintReport ProseLint;
        public TacSimStationDetailAuditModel.StudioStationDetailReadinessReport DetailReadiness;
        public TacSimStationPortBindingAuditModel.StudioStationPortAccessReadinessReport PortAccess;
    }

    public sealed class StudioStationReleaseGateHealResult
    {
        public JsonNode Doc;
        public bool Healed;
        public bool BootstrappedEmptyStation;
        public int LayoutSchemaFixes;
        public int PortAccessFixes;
        public int WalkabilityFixes;
        public int EmergencyHatchesAdded;
        public int ProseFixes;
        public int DetailFixes;
        public int TotalActions;
        public int ScoreBefore;
        public int ScoreAfter;
        public string GradeBefore = "A";
        public string GradeAfter = "A";
        public StudioStationReleaseGateReport ReportBefore;
        public StudioStationReleaseGateReport ReportAfter;
        public string Summary = string.Empty;
    }

    public static class TacSimStationReleaseGateModel
    {
        private static bool IsValidRoomKind(string kind) =>
            string.Equals(kind, "indoor", StringComparison.Ordinal) ||
            string.Equals(kind, "outdoor", StringComparison.Ordinal) ||
            string.Equals(kind, "circulation", StringComparison.Ordinal);

        private static bool IsValidRoomAccess(string access) =>
            string.IsNullOrEmpty(access) ||
            string.Equals(access, "public", StringComparison.Ordinal) ||
            string.Equals(access, "restricted", StringComparison.Ordinal);

        private static int RoundAwayFromZero(double v) =>
            (int)Math.Round(v, MidpointRounding.AwayFromZero);

        private static double Round1(double v) =>
            Math.Round(v * 10.0, MidpointRounding.AwayFromZero) / 10.0;

        private static int Utf8ByteCount(string text) =>
            string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);

        private static string TruncateUtf8(string text, int maxBytes)
        {
            if (string.IsNullOrEmpty(text) || Encoding.UTF8.GetByteCount(text) <= maxBytes)
                return text ?? string.Empty;
            var sb = new StringBuilder();
            int used = 0;
            for (int i = 0; i < text.Length; i++)
            {
                int charLen = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                string chunk = text.Substring(i, charLen);
                int b = Encoding.UTF8.GetByteCount(chunk);
                if (used + b > maxBytes) break;
                sb.Append(chunk);
                used += b;
                if (charLen == 2) i++;
            }
            return sb.ToString();
        }

        private static string GradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static List<StationValidationIssue> FilterOwnedLayoutErrors(List<StationValidationIssue> issues)
        {
            var list = new List<StationValidationIssue>();
            for (int i = 0; i < issues.Count; i++)
            {
                var it = issues[i];
                if (!it.IsError) continue;
                if (string.Equals(it.Code, "desc_too_long", StringComparison.Ordinal) ||
                    string.Equals(it.Code, "short_desc_too_long", StringComparison.Ordinal))
                    continue;
                list.Add(it);
            }
            list.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.FocusId ?? string.Empty, b.FocusId ?? string.Empty);
                return c != 0 ? c : string.CompareOrdinal(a.Code ?? string.Empty, b.Code ?? string.Empty);
            });
            return list;
        }

        private static bool HasFinding(List<StudioStationReleaseGateFinding> findings, string code)
        {
            for (int i = 0; i < findings.Count; i++)
            {
                if (string.Equals(findings[i].Code, code, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static string ResolveNextPriorityAction(List<StudioStationReleaseGateFinding> findings)
        {
            if (findings.Count == 0) return "Station passes release gate — ready for PR";
            if (HasFinding(findings, "EMPTY_STATION_LAYOUT"))
                return "Bootstrap starter berth room and dock layout";
            if (HasFinding(findings, "LAYOUT_SCHEMA_ERROR"))
                return "Repair station layout schema and portal geometry errors";
            if (HasFinding(findings, "PORT_BINDING_ERROR"))
                return "Restore missing berth gallery, dock markers, or port role bindings";
            if (HasFinding(findings, "UNREACHABLE_ROOMS"))
                return "Bridge unreachable rooms back into the walkable station graph";
            if (HasFinding(findings, "TRAPPED_EVACUATION_ROOMS"))
                return "Install emergency bulkhead escape hatches for trapped public rooms";
            if (HasFinding(findings, "PROSE_LINT_ERROR"))
                return "Sanitize banned theme terms, empty descriptions, or byte-limit overflows";
            if (HasFinding(findings, "DETAIL_READINESS_ERROR"))
                return "Repair missing room prose, blank detail keywords, or detail byte overflows";
            if (HasFinding(findings, "ASYMMETRIC_ONE_WAY_EXITS") || HasFinding(findings, "OVERLAPPING_ROOMS"))
                return "Add missing return exits and separate overlapping room footprints";
            if (HasFinding(findings, "PORT_ACCESS_WARNING"))
                return "Normalize port dock markers and cross-deck vertical portals";
            if (HasFinding(findings, "PROSE_LINT_WARNING"))
                return "Expand under-length room description stubs";
            if (HasFinding(findings, "DETAIL_READINESS_WARNING"))
                return "Seed missing examine details and differentiate duplicate detail prose";
            if (HasFinding(findings, "SLOW_EVACUATION_ROUTE"))
                return "Shorten longest evacuation route below 90s target";
            return "Review structural chokepoints and add redundant bypass corridors if needed";
        }

        public static StudioStationReleaseGateReport AnalyzeReleaseGate(
            JsonNode doc,
            ContentStudioCatalog catalog = null)
        {
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var walkability = TacSimStationWalkabilityModel.Analyze(bp);
            var evacuation = TacSimStationWalkabilityModel.AnalyzeEvacuation(bp);
            var resilience = TacSimStationWalkabilityModel.AnalyzeStructuralResilience(bp);
            var proseLint = TacSimStationProseLinterModel.LintStationProse(bp);
            var detailReadiness = TacSimStationDetailAuditModel.AnalyzeReadiness(bp);
            var portAccess = TacSimStationPortBindingAuditModel.AnalyzeAccessReadiness(bp, catalog);

            if (bp == null || bp.Rooms.Count == 0)
            {
                var emptyReport = new StudioStationReleaseGateReport
                {
                    PackId = bp != null ? bp.PackId : string.Empty,
                    StationName = bp != null && !string.IsNullOrEmpty(bp.Name) ? bp.Name : "Station",
                    Category = bp != null && !string.IsNullOrEmpty(bp.Category) ? bp.Category : "station",
                    RoomCount = 0,
                    DeckCount = bp != null ? bp.Decks.Count : 0,
                    ExitCount = bp != null ? bp.Exits.Count : 0,
                    ItemCount = bp != null ? bp.Items.Count : 0,
                    MatchedPortId = portAccess != null && portAccess.Audit != null ? portAccess.Audit.MatchedPortId : string.Empty,
                    LayoutScore = 0,
                    WalkabilityScore = 0,
                    EvacuationScore = 0,
                    TopologyScore = 0,
                    ProseScore = 0,
                    DetailScore = 0,
                    PortAccessScore = portAccess != null && portAccess.MatchedPort ? portAccess.ReadinessScore : 0,
                    ResilienceScore = 0,
                    ResilienceGrade = "F",
                    LayoutErrorCount = 1,
                    ErrorCount = 1,
                    WarningCount = 0,
                    AutoFixableCount = 1,
                    ReadinessScore = 0,
                    Grade = "F",
                    ReadyForRelease = false,
                    Walkability = walkability,
                    Evacuation = evacuation,
                    Resilience = resilience,
                    ProseLint = proseLint,
                    DetailReadiness = detailReadiness,
                    PortAccess = portAccess,
                };
                emptyReport.Findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "layout",
                    Code = "EMPTY_STATION_LAYOUT",
                    FocusId = string.Empty,
                    Count = 1,
                    AutoFixable = true,
                    Message = "Station pack defines zero rooms; bootstrap a starter berth layout before shipping.",
                });
                emptyReport.NextPriorityAction = ResolveNextPriorityAction(emptyReport.Findings);
                return emptyReport;
            }

            var findings = new List<StudioStationReleaseGateFinding>();

            // 1. Layout Schema Errors
            var layoutIssues = TacSimStationLayoutModel.Validate(bp);
            var layoutSchemaErrors = FilterOwnedLayoutErrors(layoutIssues);
            if (layoutSchemaErrors.Count > 0)
            {
                var first = layoutSchemaErrors[0];
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "layout",
                    Code = "LAYOUT_SCHEMA_ERROR",
                    FocusId = first.FocusId ?? string.Empty,
                    Count = layoutSchemaErrors.Count,
                    AutoFixable = true,
                    Message = $"{layoutSchemaErrors.Count} layout schema/portal error(s) detected (first: {first.Code}).",
                });
            }

            // 2. Topology (Walkability + Evacuation)
            if (walkability.UnreachableRoomIds.Count > 0)
            {
                var sortedUnreachable = new List<string>(walkability.UnreachableRoomIds);
                sortedUnreachable.Sort(StringComparer.Ordinal);
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "topology",
                    Code = "UNREACHABLE_ROOMS",
                    FocusId = sortedUnreachable[0],
                    Count = sortedUnreachable.Count,
                    AutoFixable = true,
                    Message = $"{sortedUnreachable.Count} room(s) cannot be reached from \"{walkability.StartRoomId}\".",
                });
            }
            if (evacuation.TrappedRoomIds.Count > 0)
            {
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "topology",
                    Code = "TRAPPED_EVACUATION_ROOMS",
                    FocusId = evacuation.TrappedRoomIds[0],
                    Count = evacuation.TrappedRoomIds.Count,
                    AutoFixable = true,
                    Message = $"{evacuation.TrappedRoomIds.Count} public room(s) have no unlocked egress path.",
                });
            }
            if (walkability.AsymmetricExits.Count > 0)
            {
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "topology",
                    Code = "ASYMMETRIC_ONE_WAY_EXITS",
                    FocusId = walkability.AsymmetricExits[0].ExitId,
                    Count = walkability.AsymmetricExits.Count,
                    AutoFixable = true,
                    Message = $"{walkability.AsymmetricExits.Count} one-way exit(s) lack a matching return passage.",
                });
            }
            if (walkability.OverlappingPairs.Count > 0)
            {
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "topology",
                    Code = "OVERLAPPING_ROOMS",
                    FocusId = walkability.OverlappingPairs[0].RoomAId,
                    Count = walkability.OverlappingPairs.Count,
                    AutoFixable = true,
                    Message = $"{walkability.OverlappingPairs.Count} same-deck room pair(s) have overlapping footprints.",
                });
            }
            if (evacuation.MaxEvacuationS > 90.0)
            {
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "topology",
                    Code = "SLOW_EVACUATION_ROUTE",
                    FocusId = evacuation.WorstEvacuableRoomId,
                    Count = 1,
                    AutoFixable = false,
                    Message = $"Slowest evacuation route takes {evacuation.MaxEvacuationS.ToString("0.#", CultureInfo.InvariantCulture)}s (> 90s target) from \"{evacuation.WorstEvacuableRoomId}\".",
                });
            }

            // 3. Prose Linter
            int proseErrCount = 0;
            string firstProseErrRoom = string.Empty;
            int proseWarnCount = 0;
            string firstProseWarnRoom = string.Empty;
            for (int i = 0; i < proseLint.Findings.Count; i++)
            {
                var f = proseLint.Findings[i];
                if (f.IsError)
                {
                    if (proseErrCount == 0) firstProseErrRoom = f.RoomId;
                    proseErrCount++;
                }
                else
                {
                    if (proseWarnCount == 0) firstProseWarnRoom = f.RoomId;
                    proseWarnCount++;
                }
            }
            if (proseErrCount > 0)
            {
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "prose",
                    Code = "PROSE_LINT_ERROR",
                    FocusId = firstProseErrRoom,
                    Count = proseErrCount,
                    AutoFixable = true,
                    Message = $"{proseErrCount} blocking theme prose error(s) (banned terms, empty desc, or byte overflow).",
                });
            }
            if (proseWarnCount > 0)
            {
                int shortStubCount = 0;
                for (int i = 0; i < bp.Rooms.Count; i++)
                {
                    string d = (bp.Rooms[i].Desc ?? string.Empty).Trim();
                    if (d.Length > 0 && d.Length < 24) shortStubCount++;
                }
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "prose",
                    Code = "PROSE_LINT_WARNING",
                    FocusId = firstProseWarnRoom,
                    Count = proseWarnCount,
                    AutoFixable = shortStubCount > 0,
                    Message = $"{proseWarnCount} theme prose style warning(s) across station rooms.",
                });
            }

            // 4. Examine Details Readiness
            int detailErrorCount =
                detailReadiness.MissingRoomProseCount +
                detailReadiness.EmptyKeywordCount +
                detailReadiness.OverflowDetailCount;
            if (detailErrorCount > 0)
            {
                string firstErrRoom = string.Empty;
                for (int i = 0; i < detailReadiness.Audit.Findings.Count; i++)
                {
                    if (string.Equals(detailReadiness.Audit.Findings[i].Severity, "error", StringComparison.Ordinal))
                    {
                        firstErrRoom = detailReadiness.Audit.Findings[i].RoomId;
                        break;
                    }
                }
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "error",
                    Pillar = "details",
                    Code = "DETAIL_READINESS_ERROR",
                    FocusId = firstErrRoom,
                    Count = detailErrorCount,
                    AutoFixable = true,
                    Message = $"{detailErrorCount} room prose/detail error(s) (missing prose, blank keywords, or byte overflow).",
                });
            }
            int detailWarningCount =
                detailReadiness.EmptyRoomCount +
                detailReadiness.ShortProseCount +
                detailReadiness.IntraRoomDuplicateCount +
                detailReadiness.CrossRoomDuplicateCount +
                detailReadiness.StorefrontDetailGapCount;
            if (detailWarningCount > 0)
            {
                string firstWarnRoom = string.Empty;
                for (int i = 0; i < detailReadiness.Audit.Findings.Count; i++)
                {
                    if (!string.Equals(detailReadiness.Audit.Findings[i].Severity, "error", StringComparison.Ordinal))
                    {
                        firstWarnRoom = detailReadiness.Audit.Findings[i].RoomId;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(firstWarnRoom) && detailReadiness.CrossRoomDuplicateRoomIds.Count > 0)
                    firstWarnRoom = detailReadiness.CrossRoomDuplicateRoomIds[0];
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "details",
                    Code = "DETAIL_READINESS_WARNING",
                    FocusId = firstWarnRoom,
                    Count = detailWarningCount,
                    AutoFixable = true,
                    Message = $"{detailWarningCount} examine detail coverage/uniqueness warning(s) across station rooms.",
                });
            }

            // 5. Port Binding & Access Readiness
            if (portAccess.MatchedPort)
            {
                int portErrorCount = portAccess.Audit.ErrorCount + (portAccess.GalleryReachableFromArrivals ? 0 : 1);
                if (portErrorCount > 0)
                {
                    string focusId = portAccess.Audit.GalleryRoomId;
                    for (int i = 0; i < portAccess.Audit.Findings.Count; i++)
                    {
                        if (string.Equals(portAccess.Audit.Findings[i].Severity, "error", StringComparison.Ordinal))
                        {
                            focusId = portAccess.Audit.Findings[i].RoomId;
                            break;
                        }
                    }
                    findings.Add(new StudioStationReleaseGateFinding
                    {
                        Severity = "error",
                        Pillar = "port",
                        Code = "PORT_BINDING_ERROR",
                        FocusId = focusId,
                        Count = portErrorCount,
                        AutoFixable = true,
                        Message = $"{portErrorCount} port binding/berth access error(s) for \"{portAccess.Audit.MatchedPortId}\".",
                    });
                }
                int portWarningCount =
                    portAccess.Audit.WarningCount +
                    portAccess.ExtraDockMarkerRoomIds.Count +
                    portAccess.CrossDeckDoorExitIds.Count;
                if (portWarningCount > 0)
                {
                    string focusId = string.Empty;
                    for (int i = 0; i < portAccess.Audit.Findings.Count; i++)
                    {
                        if (!string.Equals(portAccess.Audit.Findings[i].Severity, "error", StringComparison.Ordinal))
                        {
                            focusId = portAccess.Audit.Findings[i].RoomId;
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(focusId) && portAccess.ExtraDockMarkerRoomIds.Count > 0)
                        focusId = portAccess.ExtraDockMarkerRoomIds[0];
                    if (string.IsNullOrEmpty(focusId) && portAccess.CrossDeckDoorExitIds.Count > 0)
                        focusId = portAccess.CrossDeckDoorExitIds[0];
                    findings.Add(new StudioStationReleaseGateFinding
                    {
                        Severity = "warning",
                        Pillar = "port",
                        Code = "PORT_ACCESS_WARNING",
                        FocusId = focusId,
                        Count = portWarningCount,
                        AutoFixable = true,
                        Message = $"{portWarningCount} port access warning(s) (stray dock markers, unreachable role, or horizontal cross-deck portal).",
                    });
                }
            }

            // 6. Structural Resilience Advisory (non-blocking)
            if (resilience.ArticulationPoints.Count > 0 && resilience.ResilienceScore < 60)
            {
                findings.Add(new StudioStationReleaseGateFinding
                {
                    Severity = "warning",
                    Pillar = "resilience",
                    Code = "STRUCTURAL_CHOKE_ADVISORY",
                    FocusId = resilience.ArticulationPoints[0].RoomId,
                    Count = resilience.ArticulationPoints.Count,
                    AutoFixable = false,
                    Message = $"{resilience.ArticulationPoints.Count} bulkhead choke room(s) reduce structural resilience to {resilience.ResilienceScore}%.",
                });
            }

            int layoutScore = Math.Max(0, 100 - layoutSchemaErrors.Count * 20);
            int walkabilityScore = walkability.WalkabilityScore;
            int evacuationScore = evacuation.SafetyScore;
            int topologyScore = (walkabilityScore + evacuationScore + 1) / 2;
            int proseScore = proseLint.ProseScore;
            int detailScore = detailReadiness.ReadinessScore;
            int portAccessScore = portAccess.MatchedPort ? portAccess.ReadinessScore : 100;

            int errorCount = 0;
            int autoFixableCount = 0;
            for (int i = 0; i < findings.Count; i++)
            {
                if (string.Equals(findings[i].Severity, "error", StringComparison.Ordinal)) errorCount++;
                if (findings[i].AutoFixable) autoFixableCount++;
            }
            int warningCount = findings.Count - errorCount;

            int rawWeighted =
                layoutScore * 25 +
                topologyScore * 25 +
                proseScore * 15 +
                detailScore * 15 +
                portAccessScore * 20;
            int readinessScore = (rawWeighted + 50) / 100;
            if (errorCount > 0 && readinessScore > 89)
                readinessScore = 89;
            string grade = GradeForScore(readinessScore);
            bool readyForRelease = errorCount == 0 && readinessScore >= 75;

            var report = new StudioStationReleaseGateReport
            {
                PackId = bp.PackId,
                StationName = bp.Name,
                Category = bp.Category,
                RoomCount = bp.Rooms.Count,
                DeckCount = bp.Decks.Count,
                ExitCount = bp.Exits.Count,
                ItemCount = bp.Items.Count,
                MatchedPortId = portAccess.Audit.MatchedPortId,
                LayoutScore = layoutScore,
                WalkabilityScore = walkabilityScore,
                EvacuationScore = evacuationScore,
                TopologyScore = topologyScore,
                ProseScore = proseScore,
                DetailScore = detailScore,
                PortAccessScore = portAccessScore,
                ResilienceScore = resilience.ResilienceScore,
                ResilienceGrade = resilience.ResilienceGrade,
                LayoutErrorCount = layoutSchemaErrors.Count,
                ErrorCount = errorCount,
                WarningCount = warningCount,
                AutoFixableCount = autoFixableCount,
                ReadinessScore = readinessScore,
                Grade = grade,
                ReadyForRelease = readyForRelease,
                NextPriorityAction = ResolveNextPriorityAction(findings),
                Walkability = walkability,
                Evacuation = evacuation,
                Resilience = resilience,
                ProseLint = proseLint,
                DetailReadiness = detailReadiness,
                PortAccess = portAccess,
            };
            report.Findings.AddRange(findings);
            return report;
        }

        private static JsonNode BootstrapStarterStationRoom(JsonNode doc, out bool bootstrapped)
        {
            bootstrapped = false;
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (bp == null || bp.Rooms.Count > 0) return doc;

            var cloned = doc != null && doc.IsObject ? JsonNode.Parse(doc.ToJson()) : JsonNode.NewObject();
            var clonedObj = cloned.AsObject();
            var entries = clonedObj.TryGetValue("entries", out var entNode) && entNode != null && entNode.IsObject
                ? entNode
                : JsonNode.NewObject();
            clonedObj["entries"] = entries;

            string stationLabel = !string.IsNullOrWhiteSpace(bp.Name) ? bp.Name.Trim() : "Station";
            var def = JsonNode.NewObject();
            var defObj = def.AsObject();
            defObj["name"] = JsonNode.FromString("Berth Concourse");
            defObj["short_desc"] = JsonNode.FromString($"Pressurized arrival berth concourse serving {stationLabel}.");
            defObj["desc"] = JsonNode.FromString($"Bolted deck plates and cargo guide rails span the {stationLabel} berth concourse beside the main docking seal and customs desk.");
            defObj["kind"] = JsonNode.FromString(!string.IsNullOrEmpty(bp.PrimaryStructureId) ? "indoor" : "outdoor");
            defObj["access"] = JsonNode.FromString("public");
            if (!string.IsNullOrEmpty(bp.PrimaryStructureId))
            {
                var surf = JsonNode.NewObject();
                var floorArr = JsonNode.NewArray();
                floorArr.AsArray().Add(JsonNode.FromString(bp.PrimaryStructureId));
                floorArr.AsArray().Add(JsonNode.FromLong(0));
                surf.AsObject()["floor"] = floorArr;
                defObj["surface"] = surf;
            }
            else
            {
                defObj["surface"] = JsonNode.FromString("ground");
            }
            var rectArr = JsonNode.NewArray();
            var p0 = JsonNode.NewArray(); p0.AsArray().Add(JsonNode.FromLong(100)); p0.AsArray().Add(JsonNode.FromLong(100));
            var p1 = JsonNode.NewArray(); p1.AsArray().Add(JsonNode.FromLong(130)); p1.AsArray().Add(JsonNode.FromLong(125));
            rectArr.AsArray().Add(p0); rectArr.AsArray().Add(p1);
            var fp = JsonNode.NewObject();
            fp.AsObject()["rect"] = rectArr;
            defObj["footprint"] = fp;

            var markers = JsonNode.NewArray();
            markers.AsArray().Add(JsonNode.FromString("port.dock"));
            defObj["markers"] = markers;

            var details = JsonNode.NewObject();
            details.AsObject()["berth manifest"] = JsonNode.FromString($"Stamped cargo chits and arrival timestamps pinned beside the {stationLabel} docking pressure seal.");
            defObj["details"] = details;

            if (!string.IsNullOrEmpty(bp.PrimarySiteId))
                defObj["site"] = JsonNode.FromString(bp.PrimarySiteId);

            var entry = JsonNode.NewObject();
            entry.AsObject()["kind"] = JsonNode.FromString("room");
            entry.AsObject()["def"] = def;
            entries.AsObject()["room.berth_concourse"] = entry;

            bootstrapped = true;
            return cloned;
        }

        private static JsonNode RepairStationLayoutSchema(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            var bp0 = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (bp0 == null || doc == null || !doc.IsObject) return doc;

            var cloned = JsonNode.Parse(doc.ToJson());
            var entries = cloned["entries"];
            if (entries == null || !entries.IsObject) return doc;
            var entriesObj = entries.AsObject();

            // A. Room schema repairs (deterministic ordinal room ID order)
            var roomsSorted = new List<StationRoomInfo>(bp0.Rooms);
            roomsSorted.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            for (int i = 0; i < roomsSorted.Count; i++)
            {
                var r = roomsSorted[i];
                var rawEntry = entries[r.Id];
                var def = rawEntry != null && rawEntry.IsObject ? rawEntry["def"] : null;
                if (def == null || !def.IsObject) continue;
                var defObj = def.AsObject();

                if (r.X1 <= r.X0 || r.Y1 <= r.Y0)
                {
                    float x0 = Math.Min(r.X0, r.X1);
                    float y0 = Math.Min(r.Y0, r.Y1);
                    float hiX = Math.Max(r.X0, r.X1);
                    float hiY = Math.Max(r.Y0, r.Y1);
                    float x1 = hiX > x0 ? hiX : x0 + 20f;
                    float y1 = hiY > y0 ? hiY : y0 + 20f;
                    var fp = def["footprint"];
                    if (fp == null || !fp.IsObject)
                    {
                        fp = JsonNode.NewObject();
                        defObj["footprint"] = fp;
                    }
                    var rectArr = JsonNode.NewArray();
                    var p0 = JsonNode.NewArray(); p0.AsArray().Add(JsonNode.FromDouble(x0)); p0.AsArray().Add(JsonNode.FromDouble(y0));
                    var p1 = JsonNode.NewArray(); p1.AsArray().Add(JsonNode.FromDouble(x1)); p1.AsArray().Add(JsonNode.FromDouble(y1));
                    rectArr.AsArray().Add(p0); rectArr.AsArray().Add(p1);
                    fp.AsObject()["rect"] = rectArr;
                    fixedCount++;
                }

                if (!IsValidRoomKind(r.Kind))
                {
                    defObj["kind"] = JsonNode.FromString(!string.IsNullOrEmpty(bp0.PrimaryStructureId) ? "indoor" : "outdoor");
                    fixedCount++;
                }

                if (!string.IsNullOrEmpty(r.Access) && !IsValidRoomAccess(r.Access))
                {
                    string norm = string.Equals(r.Access.Trim(), "staff", StringComparison.OrdinalIgnoreCase)
                        ? "restricted"
                        : "public";
                    defObj["access"] = JsonNode.FromString(norm);
                    fixedCount++;
                }

                if (!r.HasSurface)
                {
                    if (!string.IsNullOrEmpty(bp0.PrimaryStructureId))
                    {
                        var surf = JsonNode.NewObject();
                        var floorArr = JsonNode.NewArray();
                        floorArr.AsArray().Add(JsonNode.FromString(bp0.PrimaryStructureId));
                        floorArr.AsArray().Add(JsonNode.FromLong(r.FloorIndex));
                        surf.AsObject()["floor"] = floorArr;
                        defObj["surface"] = surf;
                    }
                    else
                    {
                        defObj["surface"] = JsonNode.FromString("ground");
                    }
                    fixedCount++;
                }

                if (Utf8ByteCount(r.Name) > TacSimStationLayoutModel.MaxAtlasNameBytes)
                {
                    defObj["name"] = JsonNode.FromString(TruncateUtf8(r.Name, TacSimStationLayoutModel.MaxAtlasNameBytes));
                    fixedCount++;
                }

                if (r.Markers.Count > 0)
                {
                    var cleaned = new List<string>();
                    bool markerDirty = false;
                    for (int m = 0; m < r.Markers.Count; m++)
                    {
                        string mk = r.Markers[m];
                        if (!string.Equals(mk, "port.dock", StringComparison.Ordinal))
                        {
                            markerDirty = true;
                            continue;
                        }
                        if (cleaned.Contains(mk))
                        {
                            markerDirty = true;
                            continue;
                        }
                        cleaned.Add(mk);
                    }
                    if (markerDirty)
                    {
                        if (cleaned.Count == 0)
                        {
                            defObj.Remove("markers");
                        }
                        else
                        {
                            var mArr = JsonNode.NewArray();
                            for (int m = 0; m < cleaned.Count; m++) mArr.AsArray().Add(JsonNode.FromString(cleaned[m]));
                            defObj["markers"] = mArr;
                        }
                        fixedCount++;
                    }
                }
            }

            // Re-parse after room repairs
            var bp1 = TacSimStationLayoutModel.ParseBlueprint(cloned);
            if (bp1 == null) return fixedCount > 0 ? cloned : doc;

            var roomById = new Dictionary<string, StationRoomInfo>(StringComparer.Ordinal);
            for (int i = 0; i < bp1.Rooms.Count; i++) roomById[bp1.Rooms[i].Id] = bp1.Rooms[i];
            var deckZByIndex = new Dictionary<int, double>();
            for (int i = 0; i < bp1.Decks.Count; i++) deckZByIndex[bp1.Decks[i].Index] = bp1.Decks[i].ZOffsetM;

            // B. Exit schema & portal geometry repairs
            var exitsSorted = new List<StationExitInfo>(bp1.Exits);
            exitsSorted.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            for (int i = 0; i < exitsSorted.Count; i++)
            {
                var ex = exitsSorted[i];
                var rawEntry = entries[ex.Id];
                var def = rawEntry != null && rawEntry.IsObject ? rawEntry["def"] : null;
                if (def == null || !def.IsObject) continue;
                var defObj = def.AsObject();

                if (string.Equals(ex.From, ex.To, StringComparison.Ordinal))
                {
                    entriesObj.Remove(ex.Id);
                    fixedCount++;
                    continue;
                }

                var validNames = new List<string>();
                for (int ni = 0; ni < ex.Names.Count; ni++)
                {
                    string trimmed = (ex.Names[ni] ?? string.Empty).Trim();
                    if (trimmed.Length > 0) validNames.Add(trimmed);
                }

                if (string.Equals(ex.From, "limbo", StringComparison.Ordinal))
                {
                    if (!roomById.ContainsKey(ex.To))
                    {
                        entriesObj.Remove(ex.Id);
                        fixedCount++;
                        continue;
                    }
                    if (validNames.Count == 0 || ex.Names.Count > 2)
                    {
                        var nArr = JsonNode.NewArray();
                        if (validNames.Count == 0) { nArr.AsArray().Add(JsonNode.FromString("enter")); nArr.AsArray().Add(JsonNode.FromString("out")); }
                        else { for (int k = 0; k < Math.Min(2, validNames.Count); k++) nArr.AsArray().Add(JsonNode.FromString(validNames[k])); }
                        defObj["names"] = nArr;
                        fixedCount++;
                    }
                    continue;
                }

                bool hasFrom = roomById.ContainsKey(ex.From);
                bool hasTo = roomById.ContainsKey(ex.To);
                bool fromCross = !hasFrom && TacSimStationLayoutModel.IsCrossPackRoomRef(ex.From, bp1.PackId);
                bool toCross = !hasTo && TacSimStationLayoutModel.IsCrossPackRoomRef(ex.To, bp1.PackId);
                if ((fromCross && hasTo) || (toCross && hasFrom))
                {
                    if (validNames.Count == 0 || ex.Names.Count > 2)
                    {
                        var nArr = JsonNode.NewArray();
                        if (validNames.Count == 0) { nArr.AsArray().Add(JsonNode.FromString("passage")); nArr.AsArray().Add(JsonNode.FromString("back")); }
                        else { for (int k = 0; k < Math.Min(2, validNames.Count); k++) nArr.AsArray().Add(JsonNode.FromString(validNames[k])); }
                        defObj["names"] = nArr;
                        fixedCount++;
                    }
                    continue;
                }

                if (!hasFrom || !hasTo)
                {
                    entriesObj.Remove(ex.Id);
                    fixedCount++;
                    continue;
                }

                if (validNames.Count == 0 || ex.Names.Count > 2)
                {
                    var nArr = JsonNode.NewArray();
                    if (validNames.Count == 0) { nArr.AsArray().Add(JsonNode.FromString("passage")); nArr.AsArray().Add(JsonNode.FromString("back")); }
                    else { for (int k = 0; k < Math.Min(2, validNames.Count); k++) nArr.AsArray().Add(JsonNode.FromString(validNames[k])); }
                    defObj["names"] = nArr;
                    fixedCount++;
                }

                var rA = roomById[ex.From];
                var rB = roomById[ex.To];
                bool sameSurface = string.Equals(rA.StructureId, rB.StructureId, StringComparison.Ordinal) &&
                    rA.FloorIndex == rB.FloorIndex;
                if (!ex.HasPortalAt)
                {
                    if (!sameSurface)
                    {
                        var portal = def["portal"];
                        if (portal == null || !portal.IsObject)
                        {
                            portal = JsonNode.NewObject();
                            defObj["portal"] = portal;
                        }
                        var portalObj = portal.AsObject();
                        double ox0 = Math.Max(rA.X0, rB.X0);
                        double ox1 = Math.Min(rA.X1, rB.X1);
                        double oy0 = Math.Max(rA.Y0, rB.Y0);
                        double oy1 = Math.Min(rA.Y1, rB.Y1);
                        double px = ox1 > ox0
                            ? (ox0 + ox1) / 2.0
                            : (rA.X0 + rA.X1 + rB.X0 + rB.X1) / 4.0;
                        double py = oy1 > oy0
                            ? (oy0 + oy1) / 2.0
                            : (rA.Y0 + rA.Y1 + rB.Y0 + rB.Y1) / 4.0;
                        double zFrom = deckZByIndex.TryGetValue(rA.FloorIndex, out double zf) ? zf : 0.0;
                        double zTo = deckZByIndex.TryGetValue(rB.FloorIndex, out double zt) ? zt : 0.0;
                        var atArr = JsonNode.NewArray();
                        var pt0 = JsonNode.NewArray(); pt0.AsArray().Add(JsonNode.FromDouble(Round1(px))); pt0.AsArray().Add(JsonNode.FromDouble(Round1(py))); pt0.AsArray().Add(JsonNode.FromDouble(Round1(zFrom)));
                        var pt1 = JsonNode.NewArray(); pt1.AsArray().Add(JsonNode.FromDouble(Round1(px))); pt1.AsArray().Add(JsonNode.FromDouble(Round1(py))); pt1.AsArray().Add(JsonNode.FromDouble(Round1(zTo)));
                        atArr.AsArray().Add(pt0); atArr.AsArray().Add(pt1);
                        portalObj["at"] = atArr;
                        if (portal["mode"] == null || string.IsNullOrWhiteSpace(portal["mode"].AsString()))
                            portalObj["mode"] = JsonNode.FromString("stair");
                        fixedCount++;
                    }
                    else if (rA.HasRect && rB.HasRect &&
                        !TacSimStationLayoutModel.RectsShareEdge(rA.X0, rA.Y0, rA.X1, rA.Y1, rB.X0, rB.Y0, rB.X1, rB.Y1) &&
                        !ex.DistanceM.HasValue)
                    {
                        var portal = def["portal"];
                        if (portal == null || !portal.IsObject)
                        {
                            portal = JsonNode.NewObject();
                            defObj["portal"] = portal;
                        }
                        var portalObj = portal.AsObject();
                        int distM = Math.Max(1, RoundAwayFromZero(
                            TacSimStationLayoutModel.RectEdgeDistanceM(rA.X0, rA.Y0, rA.X1, rA.Y1, rB.X0, rB.Y0, rB.X1, rB.Y1)));
                        portalObj["distance_m"] = JsonNode.FromLong(distM);
                        if (portal["mode"] == null || string.IsNullOrWhiteSpace(portal["mode"].AsString()))
                            portalObj["mode"] = JsonNode.FromString("door");
                        fixedCount++;
                    }
                }
            }

            // C. Storefront item dangling room rebinding
            string fallbackRoom = string.Empty;
            for (int i = 0; i < roomsSorted.Count; i++)
            {
                if (roomsSorted[i].Markers.Contains("port.dock"))
                {
                    fallbackRoom = roomsSorted[i].Id;
                    break;
                }
            }
            if (string.IsNullOrEmpty(fallbackRoom) && roomsSorted.Count > 0)
                fallbackRoom = roomsSorted[0].Id;

            if (!string.IsNullOrEmpty(fallbackRoom))
            {
                var itemsSorted = new List<StationItemInfo>(bp1.Items);
                itemsSorted.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                for (int i = 0; i < itemsSorted.Count; i++)
                {
                    var it = itemsSorted[i];
                    if (roomById.ContainsKey(it.Room)) continue;
                    var rawEntry = entries[it.Id];
                    var def = rawEntry != null && rawEntry.IsObject ? rawEntry["def"] : null;
                    if (def == null || !def.IsObject) continue;
                    def.AsObject()["room"] = JsonNode.FromString(fallbackRoom);
                    fixedCount++;
                }
            }

            return fixedCount > 0 ? cloned : doc;
        }

        public static StudioStationReleaseGateHealResult HealStationFull(
            JsonNode doc,
            ContentStudioCatalog catalog = null)
        {
            var reportBefore = AnalyzeReleaseGate(doc, catalog);
            var curDoc = doc;
            bool bootstrappedEmptyStation = false;
            int layoutSchemaFixes = 0;
            int portAccessFixes = 0;
            int walkabilityFixes = 0;
            int emergencyHatchesAdded = 0;
            int proseFixes = 0;
            int detailFixes = 0;

            // Stage 1: Bootstrap empty station + layout schema pre-repair
            curDoc = BootstrapStarterStationRoom(curDoc, out bool boot);
            if (boot) bootstrappedEmptyStation = true;

            curDoc = RepairStationLayoutSchema(curDoc, out int preSchemaFixes);
            layoutSchemaFixes += preSchemaFixes;

            // Stage 2: Port binding & berth access optimization
            var bpStage2 = TacSimStationLayoutModel.ParseBlueprint(curDoc);
            if (bpStage2 != null && catalog != null)
            {
                var nextPortDoc = TacSimStationPortBindingAuditModel.OptimizePortAccess(
                    curDoc, bpStage2, catalog, out var portRes);
                if (portRes != null && portRes.TotalFixes > 0)
                {
                    curDoc = nextPortDoc;
                    portAccessFixes += portRes.TotalFixes;
                }
            }

            // Stage 3: Walkability repair + emergency hatches for remaining trapped public rooms
            curDoc = TacSimStationWalkabilityModel.RepairAllWalkabilityIssues(curDoc, out int walkFixed);
            walkabilityFixes += walkFixed;

            var bpEvac = TacSimStationLayoutModel.ParseBlueprint(curDoc);
            if (bpEvac != null)
            {
                int initialTrapped = TacSimStationWalkabilityModel.AnalyzeEvacuation(bpEvac).TrappedRoomIds.Count;
                for (int iter = 0; iter < initialTrapped; iter++)
                {
                    var curBp = TacSimStationLayoutModel.ParseBlueprint(curDoc);
                    var curEvac = TacSimStationWalkabilityModel.AnalyzeEvacuation(curBp);
                    if (curEvac.TrappedRoomIds.Count == 0) break;
                    var nextHatchDoc = TacSimStationWalkabilityModel.AddEmergencyBulkheadEscape(
                        curDoc, out string hatchId, out _, out _, curEvac.TrappedRoomIds[0]);
                    if (string.IsNullOrEmpty(hatchId)) break;
                    curDoc = nextHatchDoc;
                    emergencyHatchesAdded++;
                }
            }

            // Stage 4: Post-topology schema & portal geometry polish
            curDoc = RepairStationLayoutSchema(curDoc, out int postSchemaFixes);
            layoutSchemaFixes += postSchemaFixes;

            var bpPortPost = TacSimStationLayoutModel.ParseBlueprint(curDoc);
            if (bpPortPost != null && catalog != null)
            {
                var nextPostPort = TacSimStationPortBindingAuditModel.OptimizePortAccess(
                    curDoc, bpPortPost, catalog, out var postPortRes);
                if (postPortRes != null && postPortRes.TotalFixes > 0)
                {
                    curDoc = nextPostPort;
                    portAccessFixes += postPortRes.TotalFixes;
                }
            }

            // Stage 5: Theme prose sanitization + examine details polish
            var nextProseDoc = TacSimStationProseLinterModel.AutoSanitizeStationProse(curDoc, out var proseRes);
            if (proseRes != null && proseRes.TotalFixes > 0)
            {
                curDoc = nextProseDoc;
                proseFixes += proseRes.TotalFixes;
            }
            var bpDetails = TacSimStationLayoutModel.ParseBlueprint(curDoc);
            if (bpDetails != null)
            {
                var nextDetDoc = TacSimStationDetailAuditModel.HealDetails(curDoc, bpDetails, out var detRes);
                if (detRes != null && detRes.TotalFixes > 0)
                {
                    curDoc = nextDetDoc;
                    detailFixes += detRes.TotalFixes;
                }
            }

            int totalActions =
                (bootstrappedEmptyStation ? 1 : 0) +
                layoutSchemaFixes +
                portAccessFixes +
                walkabilityFixes +
                emergencyHatchesAdded +
                proseFixes +
                detailFixes;

            var reportAfter = totalActions > 0 ? AnalyzeReleaseGate(curDoc, catalog) : reportBefore;

            if (totalActions == 0)
            {
                return new StudioStationReleaseGateHealResult
                {
                    Doc = doc,
                    Healed = false,
                    ScoreBefore = reportBefore.ReadinessScore,
                    ScoreAfter = reportBefore.ReadinessScore,
                    GradeBefore = reportBefore.Grade,
                    GradeAfter = reportBefore.Grade,
                    ReportBefore = reportBefore,
                    ReportAfter = reportAfter,
                    Summary = $"Station \"{reportBefore.StationName}\" already passes all automated release-gate checks (Grade {reportBefore.Grade} {reportBefore.ReadinessScore}%).",
                };
            }

            var parts = new List<string>();
            if (bootstrappedEmptyStation) parts.Add("bootstrapped starter berth");
            if (layoutSchemaFixes > 0) parts.Add($"{layoutSchemaFixes} layout/portal fix(es)");
            if (portAccessFixes > 0) parts.Add($"{portAccessFixes} port access fix(es)");
            if (walkabilityFixes > 0) parts.Add($"{walkabilityFixes} walkability fix(es)");
            if (emergencyHatchesAdded > 0) parts.Add($"{emergencyHatchesAdded} escape hatch(es)");
            if (proseFixes > 0) parts.Add($"{proseFixes} prose fix(es)");
            if (detailFixes > 0) parts.Add($"{detailFixes} detail fix(es)");

            return new StudioStationReleaseGateHealResult
            {
                Doc = curDoc,
                Healed = true,
                BootstrappedEmptyStation = bootstrappedEmptyStation,
                LayoutSchemaFixes = layoutSchemaFixes,
                PortAccessFixes = portAccessFixes,
                WalkabilityFixes = walkabilityFixes,
                EmergencyHatchesAdded = emergencyHatchesAdded,
                ProseFixes = proseFixes,
                DetailFixes = detailFixes,
                TotalActions = totalActions,
                ScoreBefore = reportBefore.ReadinessScore,
                ScoreAfter = reportAfter.ReadinessScore,
                GradeBefore = reportBefore.Grade,
                GradeAfter = reportAfter.Grade,
                ReportBefore = reportBefore,
                ReportAfter = reportAfter,
                Summary = $"Healed station \"{reportAfter.StationName}\" ({totalActions} action(s): {string.Join(", ", parts)}) — Grade {reportBefore.Grade} ({reportBefore.ReadinessScore}%) -> Grade {reportAfter.Grade} ({reportAfter.ReadinessScore}%).",
            };
        }
    }
}
