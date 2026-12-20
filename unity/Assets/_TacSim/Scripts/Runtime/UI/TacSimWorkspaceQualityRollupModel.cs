// Pure DOM-free Cross-Workspace Multi-Pack Content Quality Rollup & 1-Click Batch Studio Healer
// for Unity Content Studio (parity with web/src/lib/content/workspace-quality-rollup.ts — Engine #100).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioWorkspaceFileQualityRow
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public string Domain = "unsupported";
        public bool Supported;
        public int ReadinessScore = 100;
        public string Grade = "A";
        public bool ReadyForRelease = true;
        public int ErrorCount;
        public int WarningCount;
        public int AutoFixableCount;
        public string NextAction = string.Empty;
    }

    public sealed class StudioWorkspaceQualityRollupReport
    {
        public int TotalFiles;
        public int AuditedFiles;
        public int UnsupportedFiles;
        public int PassingFiles;
        public int BlockedFiles;
        public int HealableFiles;
        public int TotalErrors;
        public int TotalWarnings;
        public int TotalAutoFixable;
        public int LowestScore = 100;
        public int AverageScore = 100;
        public int OverallScore = 100;
        public string OverallGrade = "A";
        public bool ReadyForRelease = true;
        public string WorstFileId = string.Empty;
        public readonly List<StudioWorkspaceFileQualityRow> Rows = new List<StudioWorkspaceFileQualityRow>();
        public string MarkdownSummary = string.Empty;
    }

    public sealed class StudioWorkspaceBatchHealFileSummary
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public string Domain = "unsupported";
        public int ActionsCount;
        public int ScoreBefore;
        public int ScoreAfter;
        public string GradeBefore = "A";
        public string GradeAfter = "A";
        public JsonNode NextDoc;
    }

    public sealed class StudioWorkspaceBatchHealResult
    {
        public bool Healed;
        public int HealedFilesCount;
        public int TotalActions;
        public int ScoreBefore;
        public int ScoreAfter;
        public string GradeBefore = "A";
        public string GradeAfter = "A";
        public readonly List<StudioWorkspaceBatchHealFileSummary> HealedFiles = new List<StudioWorkspaceBatchHealFileSummary>();
        public StudioWorkspaceQualityRollupReport ReportBefore;
        public StudioWorkspaceQualityRollupReport ReportAfter;
        public string Summary = string.Empty;
    }

    public static class TacSimWorkspaceQualityRollupModel
    {
        private static int RoundAwayFromZero(double v) =>
            (int)Math.Round(v, MidpointRounding.AwayFromZero);

        private static string GradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string NormalizeGrade(string raw, int fallbackScore)
        {
            if (raw == "A" || raw == "B" || raw == "C" || raw == "D" || raw == "F") return raw;
            return GradeForScore(fallbackScore);
        }

        public static string DetectPackDomain(JsonNode doc, string repoPath = "")
        {
            if (doc == null || !doc.IsObject) return "unsupported";
            string pathLower = (repoPath ?? string.Empty).Trim().ToLowerInvariant().Replace('\\', '/');
            if (pathLower.EndsWith(".rhai", StringComparison.Ordinal) ||
                string.Equals(doc.Str("kind", string.Empty), "mind_script", StringComparison.Ordinal))
                return "unsupported";

            var kinds = new HashSet<string>(StringComparer.Ordinal);
            var entriesObj = doc["entries"] != null && doc["entries"].IsObject ? doc["entries"].AsObject() : null;
            if (entriesObj != null)
            {
                foreach (var kv in entriesObj)
                {
                    if (kv.Value != null && kv.Value.IsObject)
                    {
                        string k = kv.Value.Str("kind", string.Empty).Trim();
                        if (!string.IsNullOrEmpty(k)) kinds.Add(k);
                    }
                }
            }

            if (kinds.Contains("room") || kinds.Contains("neighborhood") || pathLower.Contains("neighborhood."))
                return "station";
            if (kinds.Contains("unit") || pathLower.Contains("units/"))
                return "unit";
            if (kinds.Contains("quest") || pathLower.Contains("quests/"))
                return "quest";
            if (kinds.Contains("space_fit") || pathLower.Contains("space/fits"))
                return "space_fit";
            if (kinds.Contains("hardware_catalogue") || kinds.Contains("hardware_recipe") || pathLower.Contains("governed_hardware"))
                return "governed_hardware";
            if (kinds.Contains("arena") || pathLower.Contains("arenas/"))
                return "arena";
            if (kinds.Contains("hull_layup") || pathLower.Contains("industry/hulls"))
                return "hull_layup";
            if (kinds.Contains("recipe") || pathLower.Contains("industry/recipes") || pathLower.Contains("relays/manufacture"))
                return "industry";
            if (kinds.Contains("crew_contract") || kinds.Contains("passenger_contract") ||
                kinds.Contains("crew_offer") || kinds.Contains("passenger") ||
                pathLower.Contains("charters/") || pathLower.Contains("crew/") || pathLower.Contains("passengers/"))
                return "charter";
            if (kinds.Contains("relay_network") || pathLower.Contains("relays/luna"))
                return "relay_network";
            if (kinds.Contains("npc") || kinds.Contains("lore") || pathLower.Contains("cast/"))
                return "cast";
            if (kinds.Contains("port") || kinds.Contains("route") || pathLower.Contains("lane/"))
                return "corridor";
            if (kinds.Contains("weapon"))
                return "ground_weapon";
            if (kinds.Contains("space_mount"))
                return "space_mount";
            if (kinds.Contains("sensor") || kinds.Contains("ecm"))
                return "sensor_ew";
            if (kinds.Contains("ammunition") || kinds.Contains("core") || kinds.Contains("plant") || kinds.Contains("resolution"))
                return "ballistics_power";
            if (kinds.Contains("body") || (doc["bodies"] != null && doc["bodies"].IsArray) || pathLower.Contains("outer_bodies"))
                return "outer_bodies";
            if (kinds.Contains("look") || (doc["doll"] != null && doc["doll"].IsObject) || (doc["sprites"] != null && doc["sprites"].IsObject) || pathLower.Contains("looks/"))
                return "look";

            if ((doc["goods"] != null && doc["goods"].IsArray) || pathLower.Contains("goods/") || pathLower.Contains("market/goods"))
                return "goods";
            if ((doc["resources"] != null && doc["resources"].IsArray) || pathLower.EndsWith("resources.json", StringComparison.Ordinal))
                return "resource_table";
            if ((doc["role"] != null && doc["role"].IsObject && !string.IsNullOrEmpty(doc.Str("id", string.Empty))) || pathLower.Contains("tools/"))
                return "mining_tool";
            if ((doc["raiders"] != null && doc["raiders"].IsArray) || pathLower.Contains("raiders.json"))
                return "raiders_table";
            if ((doc["scenarios"] != null && doc["scenarios"].IsArray) || pathLower.Contains("proving/scenarios"))
                return "proving_scenarios";
            if ((doc["corvette"] != null && doc["corvette"].IsObject && doc["raider"] != null && doc["raider"].IsObject) || pathLower.Contains("picket_cast"))
                return "picket_cast";
            if ((doc["policy"] != null && doc["policy"].IsObject && doc["billing"] != null && doc["billing"].IsObject) ||
                pathLower.Contains("relays/service"))
                return "relay_service";
            if (((doc["cases"] != null && doc["cases"].IsArray) &&
                 ((doc["escort_cases"] != null && doc["escort_cases"].IsArray) ||
                  (doc["transit_cases"] != null && doc["transit_cases"].IsArray) ||
                  !string.IsNullOrEmpty(doc.Str("ground", string.Empty)))) ||
                pathLower.Contains("proving/conduct"))
                return "proving_conduct";
            if ((doc["schema"] != null && doc["schema"].IsObject && doc["schema"]["sections"] != null && doc["schema"]["sections"].IsArray) ||
                pathLower.EndsWith(".envelope.json", StringComparison.Ordinal))
                return "mind_envelope";
            if ((!string.IsNullOrEmpty(doc.Str("rated_class", string.Empty)) && doc["ops_ceiling"] != null && doc["ops_ceiling"].IsNumber) ||
                !string.IsNullOrEmpty(doc.Str("mind_abi", string.Empty)) ||
                (pathLower.Contains("minds/") && pathLower.EndsWith(".json", StringComparison.Ordinal)))
                return "mind_manifest";
            if ((doc["templates"] != null && (doc["templates"].IsObject || doc["templates"].IsArray)) ||
                pathLower.Contains("cab_templates"))
                return "cab_templates";
            if ((doc["tariff"] != null && doc["tariff"].IsObject) || pathLower.Contains("workshop_tariff"))
                return "workshop_tariff";

            return "unsupported";
        }

        private static StudioWorkspaceFileQualityRow EvaluateSingleFile(
            string id,
            string repoPath,
            JsonNode doc,
            ContentStudioCatalog catalog)
        {
            string domain = DetectPackDomain(doc, repoPath);
            IReadOnlyList<StudioGoodEntry> goods = catalog != null ? catalog.Goods : null;
            IReadOnlyList<StudioUnitCatalogEntry> units = catalog != null ? catalog.Units : null;
            IReadOnlyList<StudioPortEntry> ports = catalog != null ? catalog.Ports : null;

            switch (domain)
            {
                case "station":
                {
                    var r = TacSimStationReleaseGateModel.AnalyzeReleaseGate(doc, catalog);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.ErrorCount,
                        WarningCount = r.WarningCount,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "unit":
                {
                    var r = TacSimUnitReleaseGateModel.AnalyzeReleaseGate(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.ErrorCount,
                        WarningCount = r.WarningCount,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "quest":
                {
                    var quests = TacSimContentStudioModel.ExtractQuestModels(doc);
                    var r = TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(quests, catalog, id);
                    int autoFix = r.NeedsHealing ? Math.Max(1, r.Audit.ErrorCount) : 0;
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.CampaignReadinessScore,
                        Grade = NormalizeGrade(r.CampaignReadinessGrade, r.CampaignReadinessScore),
                        ReadyForRelease = r.Audit.ErrorCount == 0 && r.CampaignReadinessScore >= 75,
                        ErrorCount = r.Audit.ErrorCount,
                        WarningCount = r.Audit.WarningCount,
                        AutoFixableCount = autoFix,
                        NextAction = r.NeedsHealing
                            ? "Repair quest prerequisite graph, broken refs, and prose bounds"
                            : "Quest campaign integrity passed",
                    };
                }
                case "look":
                {
                    var models = catalog != null ? catalog.Models : null;
                    var r = TacSimLookSilhouetteAuditModel.AnalyzeVisualReadiness(doc, models);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.Audit != null ? r.Audit.ErrorCount : 0,
                        WarningCount = r.Audit != null ? r.Audit.WarningCount : 0,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "space_fit":
                {
                    var r = TacSimSpaceFitAuditModel.AnalyzePackReadiness(doc, units);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "governed_hardware":
                {
                    var r = TacSimHardwareRelayModel.AnalyzePackReadiness(doc, goods);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.Findings.Count > 0 ? r.Findings[0].Message : "Governed hardware pack readiness passed",
                    };
                }
                case "resource_table":
                {
                    var r = TacSimResourceToolAuditModel.AnalyzeResourceTableReadiness(doc, goods);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "mining_tool":
                {
                    var r = TacSimResourceToolAuditModel.AnalyzeMiningToolReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "raiders_table":
                case "proving_scenarios":
                case "picket_cast":
                {
                    var r = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(doc, domain, catalog);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.Findings.Count > 0 ? r.Findings[0].Message : "Encounter suite readiness passed",
                    };
                }
                case "mind_envelope":
                case "mind_manifest":
                {
                    var r = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(doc, domain);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.Findings.Count > 0 ? r.Findings[0].Message : "Mind suite readiness passed",
                    };
                }
                case "corridor":
                {
                    var r = TacSimCorridorNetworkAuditModel.AnalyzeServiceReadiness(doc);
                    int warnCount =
                        r.OneWayLegs.Count +
                        r.HubsMissingPropellant.Count +
                        r.HubsMissingProvisions.Count +
                        r.ThinCapitalHubs.Count +
                        r.AsymmetricPairCount;
                    int autoFix = r.NeedsHealing ? Math.Max(1, warnCount) : 0;
                    bool ready = r.NetworkErrorCount == 0 && r.ReadinessScore >= 75;
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.ReadinessGrade, r.ReadinessScore),
                        ReadyForRelease = ready,
                        ErrorCount = r.NetworkErrorCount,
                        WarningCount = warnCount,
                        AutoFixableCount = autoFix,
                        NextAction = r.NeedsHealing
                            ? "Heal corridor return legs, supplies, and hub capital"
                            : "Corridor service readiness passed",
                    };
                }
                case "goods":
                {
                    var r = TacSimGoodsAuditModel.AnalyzeCatalogReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.Findings.Count > 0 ? r.Findings[0].Message : "Goods catalog readiness passed",
                    };
                }
                case "industry":
                {
                    var r = TacSimIndustryAuditModel.AnalyzePackReadiness(doc, goods);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "hull_layup":
                {
                    var r = TacSimHullLayupAuditModel.AnalyzeReadiness(doc, units, goods);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.Audit != null ? r.Audit.ErrorCount : 0,
                        WarningCount = (r.Audit != null ? r.Audit.WarningCount : 0) +
                                       r.UncoveredUnitIds.Count + r.OrphanHullEntryIds.Count,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "charter":
                {
                    var r = TacSimCharterContractAuditModel.AnalyzePackReadiness(doc, ports);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "relay_service":
                {
                    var r = TacSimRelayConductModel.AnalyzeSuiteReadiness(doc, "relay_service", catalog);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "proving_conduct":
                {
                    var r = TacSimRelayConductModel.AnalyzeSuiteReadiness(doc, "proving_conduct", catalog);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "arena":
                {
                    var r = TacSimArenaRouteAuditModel.AnalyzeArenaReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.Findings.Count > 0 ? r.Findings[0].Message : "Arena combat readiness passed",
                    };
                }
                case "outer_bodies":
                {
                    var r = TacSimOuterBodiesModel.AnalyzeOuterBodiesReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.ReadinessGrade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrorCount,
                        WarningCount = r.TotalWarningCount,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.Findings.Count > 0 ? r.Findings[0].Message : "Outer bodies readiness passed",
                    };
                }
                case "ground_weapon":
                {
                    var r = TacSimGroundWeaponAuditModel.AnalyzePackReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.WeaponErrorCount,
                        WarningCount = r.WeaponWarningCount + r.UnknownAmmoWeaponIds.Count +
                                       r.MissingAmmoPackRequires.Count + r.OverheatingWeaponIds.Count,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "space_mount":
                {
                    var r = TacSimSpaceMountBallisticsModel.AnalyzePackReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "sensor_ew":
                {
                    var r = TacSimSensorEwMatrixModel.AnalyzePackReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "ballistics_power":
                {
                    var r = TacSimBallisticsPowerModel.AnalyzePackReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.Findings.Count > 0 ? r.Findings[0].Message : "Ballistics & power readiness passed",
                    };
                }
                case "workshop_tariff":
                {
                    var r = TacSimWorkshopCabAuditModel.AnalyzeWorkshopTariffReadiness(doc);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = (r.Audit != null ? r.Audit.ErrorCount : 0) +
                                     (r.VersionValid ? 0 : 1) + r.MissingFieldKeys.Count,
                        WarningCount = r.Audit != null ? r.Audit.WarningCount : 0,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "cab_templates":
                {
                    var r = TacSimWorkshopCabAuditModel.AnalyzeCabTemplatesReadiness(doc, units);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = (r.Audit != null ? r.Audit.ErrorCount : 0) +
                                     (r.VersionValid ? 0 : 1) + r.UnknownTemplateClasses.Count,
                        WarningCount = (r.Audit != null ? r.Audit.WarningCount : 0) +
                                       r.MisclassifiedUnits.Count + r.EmptyRoomTemplates.Count,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "cast":
                {
                    var r = TacSimCastPackAuditModel.AnalyzeReleaseGate(doc, catalog);
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.ErrorCount,
                        WarningCount = r.WarningCount,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.NextPriorityAction,
                    };
                }
                case "relay_network":
                {
                    var netDef = TacSimRelayCoverageAuditModel.ExtractNetworkDef(doc, out _);
                    if (netDef == null)
                    {
                        return new StudioWorkspaceFileQualityRow
                        {
                            Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                            ReadinessScore = 100, Grade = "A", ReadyForRelease = true,
                            ErrorCount = 0, WarningCount = 0, AutoFixableCount = 0,
                            NextAction = "No relay_network entry found in document",
                        };
                    }
                    var stations = catalog != null ? catalog.Stations : null;
                    var r = TacSimRelayCoverageAuditModel.AnalyzeReadiness(netDef, stations);
                    int autoFix = r.NeedsHealing ? Math.Max(1, r.Audit.ErrorCount + r.Audit.WarningCount) : 0;
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.ReadinessGrade, r.ReadinessScore),
                        ReadyForRelease = r.Audit.ErrorCount == 0 && r.ReadinessScore >= 75,
                        ErrorCount = r.Audit.ErrorCount,
                        WarningCount = r.Audit.WarningCount,
                        AutoFixableCount = autoFix,
                        NextAction = r.NeedsHealing
                            ? "Repair relay host anchors, orphan refs, duplicates, and station coverage"
                            : "Relay network station coverage passed",
                    };
                }
                default:
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = "unsupported", Supported = false,
                        ReadinessScore = 100, Grade = "A", ReadyForRelease = true,
                        ErrorCount = 0, WarningCount = 0, AutoFixableCount = 0,
                        NextAction = "Checked via server dry-run & schema validator",
                    };
            }
        }

        private static JsonNode HealSingleFile(
            string id,
            JsonNode doc,
            string domain,
            ContentStudioCatalog catalog,
            out bool healed,
            out int actionsCount)
        {
            healed = false;
            actionsCount = 0;
            IReadOnlyList<StudioGoodEntry> goods = catalog != null ? catalog.Goods : null;
            IReadOnlyList<StudioUnitCatalogEntry> units = catalog != null ? catalog.Units : null;
            IReadOnlyList<StudioPortEntry> ports = catalog != null ? catalog.Ports : null;

            switch (domain)
            {
                case "station":
                {
                    var r = TacSimStationReleaseGateModel.HealStationFull(doc, catalog);
                    healed = r.Healed;
                    actionsCount = r.TotalActions;
                    return r.Doc;
                }
                case "unit":
                {
                    var r = TacSimUnitReleaseGateModel.HealUnitFull(doc);
                    healed = r.Healed;
                    actionsCount = r.TotalActions;
                    return r.Doc;
                }
                case "quest":
                {
                    var next = TacSimQuestIntegrityModel.HealPackIntegrity(doc, catalog, id, out var r);
                    actionsCount = r.TotalFixes;
                    healed = r.Healed && actionsCount > 0;
                    return next;
                }
                case "look":
                {
                    var models = catalog != null ? catalog.Models : null;
                    var r = TacSimLookSilhouetteAuditModel.HealVisualQuality(doc, models);
                    actionsCount = r.TotalFixes;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "space_fit":
                {
                    var r = TacSimSpaceFitAuditModel.HealPack(doc, units);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "governed_hardware":
                {
                    var r = TacSimHardwareRelayModel.HealPack(doc, goods);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "resource_table":
                {
                    var r = TacSimResourceToolAuditModel.HealResourceTable(doc, goods);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "mining_tool":
                {
                    var r = TacSimResourceToolAuditModel.HealMiningTool(doc);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "raiders_table":
                case "proving_scenarios":
                case "picket_cast":
                {
                    var r = TacSimEncounterStudioModel.HealEncounterSuite(doc, domain, catalog);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "mind_envelope":
                case "mind_manifest":
                {
                    var r = TacSimMindEnvelopeModel.HealMindSuite(doc, domain);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "corridor":
                {
                    var next = TacSimCorridorNetworkAuditModel.HealNetworkServices(doc, out var r);
                    actionsCount = r.ReturnRoutesAdded + r.EssentialSuppliesAdded + r.HubsRecapitalized + r.AsymmetricFixed;
                    healed = r.Healed && actionsCount > 0;
                    return next;
                }
                case "goods":
                {
                    var r = TacSimGoodsAuditModel.HealCatalogFull(doc);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "industry":
                {
                    var r = TacSimIndustryAuditModel.HealPackFull(doc, goods);
                    actionsCount = r.TotalFixes;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "hull_layup":
                {
                    var r = TacSimHullLayupAuditModel.HealFleetPack(doc, units, goods);
                    actionsCount = r.TotalFixes;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "charter":
                {
                    var r = TacSimCharterContractAuditModel.HealPackFull(doc, ports);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "relay_service":
                {
                    var r = TacSimRelayConductModel.HealSuite(doc, "relay_service", catalog);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "proving_conduct":
                {
                    var r = TacSimRelayConductModel.HealSuite(doc, "proving_conduct", catalog);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "arena":
                {
                    var r = TacSimArenaRouteAuditModel.HealArenaFull(doc);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "outer_bodies":
                {
                    var next = TacSimOuterBodiesModel.HealOuterBodiesPack(doc, out var r);
                    actionsCount = r.TotalChanges;
                    healed = actionsCount > 0;
                    return next;
                }
                case "ground_weapon":
                {
                    var r = TacSimGroundWeaponAuditModel.HealPack(doc);
                    actionsCount = r.TotalFixes;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "space_mount":
                {
                    var r = TacSimSpaceMountBallisticsModel.HealPack(doc);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "sensor_ew":
                {
                    var r = TacSimSensorEwMatrixModel.HealPack(doc);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "ballistics_power":
                {
                    var r = TacSimBallisticsPowerModel.HealPack(doc);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "workshop_tariff":
                {
                    var r = TacSimWorkshopCabAuditModel.HealWorkshopTariffCompliance(doc);
                    actionsCount = r.TotalFixes;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "cab_templates":
                {
                    var r = TacSimWorkshopCabAuditModel.HealCabTemplatesFull(doc, units);
                    actionsCount = r.TotalFixes;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "cast":
                {
                    var r = TacSimCastPackAuditModel.HealPackFull(doc, catalog);
                    actionsCount = r.TotalActions;
                    healed = r.Changed && actionsCount > 0;
                    return r.Doc;
                }
                case "relay_network":
                {
                    var stations = catalog != null ? catalog.Stations : null;
                    var next = TacSimRelayCoverageAuditModel.HealCoverage(doc, stations, out var r);
                    actionsCount = r.TotalFixes;
                    healed = r.Healed && actionsCount > 0;
                    return next;
                }
                default:
                    return doc;
            }
        }

        private static string BuildRollupMarkdown(StudioWorkspaceQualityRollupReport rep)
        {
            var sb = new StringBuilder();
            sb.AppendLine("## Workspace Content Quality Rollup");
            sb.AppendLine($"- **Overall Grade**: {rep.OverallGrade} ({rep.OverallScore}% — {(rep.ReadyForRelease ? "Ready for PR" : "Blocked")})");
            sb.Append($"- **Audited Packs**: {rep.AuditedFiles} ({rep.PassingFiles} passing, {rep.BlockedFiles} blocked · {rep.TotalErrors} err, {rep.TotalWarnings} warn)");
            if (rep.Rows.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine();
                sb.AppendLine("| Pack | Domain | Grade | Score | Status | Issues |");
                sb.AppendLine("| --- | --- | --- | --- | --- | --- |");
                for (int i = 0; i < rep.Rows.Count; i++)
                {
                    var r = rep.Rows[i];
                    string status = !r.Supported ? "Generic" : (r.ReadyForRelease ? "Ready" : "Blocked");
                    sb.Append($"| `{r.Id}` | {r.Domain} | {r.Grade} | {r.ReadinessScore}% | {status} | {r.ErrorCount}e/{r.WarningCount}w |");
                    if (i + 1 < rep.Rows.Count) sb.AppendLine();
                }
            }
            return sb.ToString();
        }

        public static StudioWorkspaceQualityRollupReport AnalyzeRollup(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null)
        {
            var rep = new StudioWorkspaceQualityRollupReport();
            if (stagedFiles == null || stagedFiles.Count == 0)
            {
                rep.MarkdownSummary = BuildRollupMarkdown(rep);
                return rep;
            }

            var sorted = new List<StagedContentFile>(stagedFiles);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));

            int sumScore = 0;
            int lowestScore = 100;

            for (int i = 0; i < sorted.Count; i++)
            {
                var f = sorted[i];
                var row = EvaluateSingleFile(f.Id ?? string.Empty, f.RepoPath ?? string.Empty, f.CurrentDoc, catalog);
                rep.Rows.Add(row);
                if (!row.Supported)
                {
                    rep.UnsupportedFiles++;
                    continue;
                }
                rep.AuditedFiles++;
                sumScore += row.ReadinessScore;
                if (row.ReadinessScore < lowestScore) lowestScore = row.ReadinessScore;
                if (row.ReadyForRelease) rep.PassingFiles++;
                else rep.BlockedFiles++;
                if (row.AutoFixableCount > 0) rep.HealableFiles++;
                rep.TotalErrors += row.ErrorCount;
                rep.TotalWarnings += row.WarningCount;
                rep.TotalAutoFixable += row.AutoFixableCount;
            }

            rep.Rows.Sort((a, b) =>
            {
                if (a.Supported != b.Supported) return a.Supported ? -1 : 1;
                if (a.ReadyForRelease != b.ReadyForRelease) return a.ReadyForRelease ? 1 : -1;
                if (a.ReadinessScore != b.ReadinessScore) return a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (a.ErrorCount != b.ErrorCount) return b.ErrorCount.CompareTo(a.ErrorCount);
                return string.CompareOrdinal(a.Id, b.Id);
            });

            rep.TotalFiles = sorted.Count;
            rep.AverageScore = rep.AuditedFiles > 0 ? RoundAwayFromZero((double)sumScore / rep.AuditedFiles) : 100;
            rep.LowestScore = rep.AuditedFiles > 0 ? lowestScore : 100;
            int overallScore = rep.AuditedFiles > 0
                ? (rep.AverageScore * 70 + rep.LowestScore * 30 + 50) / 100
                : 100;
            if ((rep.BlockedFiles > 0 || rep.TotalErrors > 0) && overallScore > 89)
                overallScore = 89;
            rep.OverallScore = overallScore;
            rep.OverallGrade = GradeForScore(overallScore);
            rep.ReadyForRelease = rep.BlockedFiles == 0 && rep.TotalErrors == 0;
            rep.WorstFileId = rep.AuditedFiles > 0 && rep.Rows.Count > 0 ? rep.Rows[0].Id : string.Empty;
            rep.MarkdownSummary = BuildRollupMarkdown(rep);
            return rep;
        }

        public static StudioWorkspaceBatchHealResult HealStagedPacks(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null)
        {
            var reportBefore = AnalyzeRollup(stagedFiles, catalog);
            var beforeRowById = new Dictionary<string, StudioWorkspaceFileQualityRow>(StringComparer.Ordinal);
            for (int i = 0; i < reportBefore.Rows.Count; i++)
                beforeRowById[reportBefore.Rows[i].Id] = reportBefore.Rows[i];

            var result = new StudioWorkspaceBatchHealResult
            {
                ReportBefore = reportBefore,
                ScoreBefore = reportBefore.OverallScore,
                GradeBefore = reportBefore.OverallGrade,
            };

            if (stagedFiles == null || stagedFiles.Count == 0)
            {
                result.ReportAfter = reportBefore;
                result.ScoreAfter = reportBefore.OverallScore;
                result.GradeAfter = reportBefore.OverallGrade;
                result.Summary = "All 0 audited workspace pack(s) already pass automated checks (Grade A 100%).";
                return result;
            }

            var sorted = new List<StagedContentFile>(stagedFiles);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));
            var nextFiles = new List<StagedContentFile>(sorted.Count);

            for (int i = 0; i < sorted.Count; i++)
            {
                var f = sorted[i];
                string id = f.Id ?? string.Empty;
                if (!beforeRowById.TryGetValue(id, out var beforeRow) ||
                    !beforeRow.Supported ||
                    (beforeRow.AutoFixableCount == 0 && beforeRow.ReadyForRelease))
                {
                    nextFiles.Add(f);
                    continue;
                }

                var nextDoc = HealSingleFile(id, f.CurrentDoc, beforeRow.Domain, catalog, out bool healed, out int actionsCount);
                if (healed && actionsCount > 0)
                {
                    var afterRow = EvaluateSingleFile(id, f.RepoPath ?? string.Empty, nextDoc, catalog);
                    result.HealedFiles.Add(new StudioWorkspaceBatchHealFileSummary
                    {
                        Id = id,
                        RepoPath = f.RepoPath ?? string.Empty,
                        Domain = beforeRow.Domain,
                        ActionsCount = actionsCount,
                        ScoreBefore = beforeRow.ReadinessScore,
                        ScoreAfter = afterRow.ReadinessScore,
                        GradeBefore = beforeRow.Grade,
                        GradeAfter = afterRow.Grade,
                        NextDoc = nextDoc,
                    });
                    result.TotalActions += actionsCount;
                    nextFiles.Add(new StagedContentFile
                    {
                        Id = f.Id,
                        RepoPath = f.RepoPath,
                        BaselinePrettyJson = f.BaselinePrettyJson,
                        CurrentDoc = nextDoc,
                        LatchedVersion = f.LatchedVersion,
                        PreserveHistorical = f.PreserveHistorical,
                    });
                }
                else
                {
                    nextFiles.Add(f);
                }
            }

            result.Healed = result.HealedFiles.Count > 0;
            result.HealedFilesCount = result.HealedFiles.Count;
            result.ReportAfter = result.Healed ? AnalyzeRollup(nextFiles, catalog) : reportBefore;
            result.ScoreAfter = result.ReportAfter.OverallScore;
            result.GradeAfter = result.ReportAfter.OverallGrade;
            result.Summary = result.Healed
                ? $"Healed {result.HealedFilesCount} workspace pack(s) ({result.TotalActions} total action(s)) — Workspace Grade {result.GradeBefore} ({result.ScoreBefore}%) -> Grade {result.GradeAfter} ({result.ScoreAfter}%)."
                : $"All {reportBefore.AuditedFiles} audited workspace pack(s) already pass automated checks (Grade {reportBefore.OverallGrade} {reportBefore.OverallScore}%).";
            return result;
        }
    }
}
