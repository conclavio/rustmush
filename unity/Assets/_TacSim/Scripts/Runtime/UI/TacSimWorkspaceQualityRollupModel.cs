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
            if (kinds.Contains("region") || kinds.Contains("locality") || pathLower.Contains("atlas/region."))
                return "region";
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
            ContentStudioCatalog catalog,
            GunCatalog guns,
            IReadOnlyList<StudioUnitCatalogEntry> hullUnits,
            IReadOnlyDictionary<string, string> doctrineSources)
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
                    var r = TacSimSpaceFitAuditModel.AnalyzePackReadiness(doc, units, guns);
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
                    var r = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(doc, domain, catalog, doctrineSources);
                    var cast = domain == "picket_cast" ? TacSimEncounterStudioModel.AnalyzePicketCast(doc, doctrineSources) : null;
                    bool pinUnchecked = cast != null
                        && (cast.DroneDigestState == "unchecked" || cast.Actors.Exists(a => a.DigestState == "unchecked"));
                    return new StudioWorkspaceFileQualityRow
                    {
                        Id = id, RepoPath = repoPath, Domain = domain, Supported = true,
                        ReadinessScore = r.ReadinessScore,
                        Grade = NormalizeGrade(r.Grade, r.ReadinessScore),
                        ReadyForRelease = r.ReadyForRelease,
                        ErrorCount = r.TotalErrors,
                        WarningCount = r.TotalWarnings,
                        AutoFixableCount = r.AutoFixableCount,
                        NextAction = r.Findings.Count > 0 ? r.Findings[0].Message
                            : pinUnchecked ? "Doctrine digest not checked: its script is not staged" : "Encounter suite readiness passed",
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
                    var r = TacSimHullLayupAuditModel.AnalyzeReadiness(doc, hullUnits, goods);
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
                    var r = TacSimGroundWeaponAuditModel.AnalyzePackReadiness(doc, null, guns);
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
                case "region":
                {
                    var r = TacSimRegionBiomeAuditModel.AnalyzeReadiness(doc);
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
            GunCatalog guns,
            IReadOnlyList<StudioUnitCatalogEntry> hullUnits,
            IReadOnlyDictionary<string, string> doctrineSources,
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
                    var r = TacSimSpaceFitAuditModel.HealPack(doc, units, guns);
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
                    var r = TacSimEncounterStudioModel.HealEncounterSuite(doc, domain, catalog, doctrineSources);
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
                    var r = TacSimHullLayupAuditModel.HealFleetPack(doc, hullUnits, goods);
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
                    var r = TacSimGroundWeaponAuditModel.HealPack(doc, null, guns);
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
                case "region":
                {
                    var r = TacSimRegionBiomeAuditModel.HealPack(doc);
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

        /// <summary>The doctrine texts that the staged packs hold.</summary>
        private static IReadOnlyDictionary<string, string> DoctrineSourcesFor(
            IEnumerable<JsonNode> otherStagedDocs, List<StagedContentFile> files)
        {
            var docs = new List<JsonNode>(otherStagedDocs ?? Array.Empty<JsonNode>());
            for (int i = 0; i < files.Count; i++) docs.Add(files[i].CurrentDoc);
            return TacSimEncounterStudioModel.DoctrineSourcesOf(docs);
        }

        private static GunCatalog GunsFor(
            ContentStudioCatalog catalog, IEnumerable<JsonNode> otherStagedDocs, List<StagedContentFile> files)
        {
            var docs = new List<JsonNode>(otherStagedDocs ?? Array.Empty<JsonNode>());
            for (int i = 0; i < files.Count; i++) docs.Add(files[i].CurrentDoc);
            return TacSimGunCatalogModel.ForStudio(catalog, docs);
        }

        /// <summary>The hull audit's units, with the staged packs laid over the server's.</summary>
        private static IReadOnlyList<StudioUnitCatalogEntry> HullUnitsFor(
            ContentStudioCatalog catalog, IEnumerable<JsonNode> otherStagedDocs, List<StagedContentFile> files)
        {
            var staged = new List<StagedContentFile>();
            foreach (var doc in otherStagedDocs ?? Array.Empty<JsonNode>()) staged.Add(new StagedContentFile { CurrentDoc = doc });
            staged.AddRange(files);
            return TacSimStagedCatalogOverlayModel.HullUnits(staged, catalog);
        }

        /// <summary>
        /// Score the staged files. <paramref name="otherStagedDocs"/> are the staged packs beside them:
        /// a reference may lead to them, but they get no score.
        /// </summary>
        public static StudioWorkspaceQualityRollupReport AnalyzeRollup(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null,
            IReadOnlyList<JsonNode> otherStagedDocs = null)
        {
            var rep = new StudioWorkspaceQualityRollupReport();
            if (stagedFiles == null || stagedFiles.Count == 0)
            {
                rep.MarkdownSummary = BuildRollupMarkdown(rep);
                return rep;
            }

            var sorted = new List<StagedContentFile>(stagedFiles);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));
            var guns = GunsFor(catalog, otherStagedDocs, sorted);
            var hullUnits = HullUnitsFor(catalog, otherStagedDocs, sorted);

            int sumScore = 0;
            int lowestScore = 100;
            var doctrineSources = DoctrineSourcesFor(otherStagedDocs, sorted);

            for (int i = 0; i < sorted.Count; i++)
            {
                var f = sorted[i];
                var row = EvaluateSingleFile(f.Id ?? string.Empty, f.RepoPath ?? string.Empty, f.CurrentDoc, catalog, guns, hullUnits, doctrineSources);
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

        /// <summary>
        /// Heal the staged files. <paramref name="otherStagedDocs"/> are the staged packs beside them:
        /// a reference may lead to them, but they are not healed.
        /// </summary>
        public static StudioWorkspaceBatchHealResult HealStagedPacks(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null,
            IReadOnlyList<JsonNode> otherStagedDocs = null)
        {
            var reportBefore = AnalyzeRollup(stagedFiles, catalog, otherStagedDocs);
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
            var guns = GunsFor(catalog, otherStagedDocs, sorted);
            var hullUnits = HullUnitsFor(catalog, otherStagedDocs, sorted);
            var nextFiles = new List<StagedContentFile>(sorted.Count);
            var doctrineSources = DoctrineSourcesFor(otherStagedDocs, sorted);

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

                var nextDoc = HealSingleFile(id, f.CurrentDoc, beforeRow.Domain, catalog, guns, hullUnits, doctrineSources, out bool healed, out int actionsCount);
                if (healed && actionsCount > 0)
                {
                    var afterRow = EvaluateSingleFile(id, f.RepoPath ?? string.Empty, nextDoc, catalog, guns, hullUnits, doctrineSources);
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
            result.ReportAfter = result.Healed ? AnalyzeRollup(nextFiles, catalog, otherStagedDocs) : reportBefore;
            result.ScoreAfter = result.ReportAfter.OverallScore;
            result.GradeAfter = result.ReportAfter.OverallGrade;
            result.Summary = result.Healed
                ? $"Healed {result.HealedFilesCount} workspace pack(s) ({result.TotalActions} total action(s)) — Workspace Grade {result.GradeBefore} ({result.ScoreBefore}%) -> Grade {result.GradeAfter} ({result.ScoreAfter}%)."
                : $"All {reportBefore.AuditedFiles} audited workspace pack(s) already pass automated checks (Grade {reportBefore.OverallGrade} {reportBefore.OverallScore}%).";
            return result;
        }

        // -------------------------------------------------------------------
        // Baseline-vs-Staged Quality Delta Diff & Unified 1-Click PR Pipeline
        // (Content Studio PR 222 — Engine #104)
        // -------------------------------------------------------------------

        public sealed class StudioWorkspaceFileQualityDeltaRow
        {
            public string Id = string.Empty;
            public string RepoPath = string.Empty;
            public string Domain = "unsupported";
            public bool Supported;
            public bool HasBaseline;
            public int BaselineScore = 100;
            public int CurrentScore = 100;
            public int ScoreDelta;
            public string BaselineGrade = "A";
            public string CurrentGrade = "A";
            public int BaselineErrors;
            public int CurrentErrors;
            public int ErrorDelta;
            public int BaselineWarnings;
            public int CurrentWarnings;
            public int WarningDelta;
            public bool BaselineReady = true;
            public bool CurrentReady = true;
            public string Trend = "generic";
        }

        public sealed class StudioWorkspaceQualityDeltaReport
        {
            public int TotalFiles;
            public int ComparedFiles;
            public int NewFiles;
            public int ImprovedCount;
            public int RegressedCount;
            public int UnchangedCount;
            public int NetScoreDelta;
            public int NetErrorDelta;
            public int NetWarningDelta;
            public bool HasRegressions;
            public readonly List<string> RegressedFileIds = new List<string>();
            public readonly List<StudioWorkspaceFileQualityDeltaRow> Rows = new List<StudioWorkspaceFileQualityDeltaRow>();
            public string MarkdownTable = string.Empty;
        }

        public sealed class StudioWorkspaceReleasePipelineResult
        {
            public bool Changed;
            public int QualityActionsCount;
            public int PrepActionsCount;
            public int TotalActions;
            public readonly List<StagedContentFile> Files = new List<StagedContentFile>();
            public readonly List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> UpdatedDocs = new List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate>();
            public readonly List<string> HealedFileIds = new List<string>();
            public readonly List<string> PrunedIds = new List<string>();
            public readonly List<string> SnapshotsEnabledIds = new List<string>();
            public int BumpedVersionCount;
            public int PinsSyncedCount;
            public int QualityScoreBefore;
            public int QualityScoreAfter;
            public string QualityGradeBefore = "A";
            public string QualityGradeAfter = "A";
            public int PrepScoreBefore;
            public int PrepScoreAfter;
            public int RegressionsBefore;
            public int RegressionsAfter;
            public bool ReadyForPr;
            public string SuggestedTitle = string.Empty;
            public string SuggestedBranchSlug = string.Empty;
            public string QualityMarkdown = string.Empty;
            public string ComposedPrBody = string.Empty;
            public StudioWorkspaceQualityRollupReport RollupBefore;
            public StudioWorkspaceQualityRollupReport RollupAfter;
            public StudioWorkspaceQualityDeltaReport DeltaBefore;
            public StudioWorkspaceQualityDeltaReport DeltaAfter;
            public TacSimPrReadinessModel.StudioWorkspaceReleasePrepReport PrepBefore;
            public TacSimPrReadinessModel.StudioWorkspaceReleasePrepReport PrepAfter;
            public StudioPrReleaseImpactReport ImpactAfter;
            public string Summary = string.Empty;
        }

        private static int TrendSortRank(string trend)
        {
            switch (trend)
            {
                case "regressed": return 0;
                case "new": return 1;
                case "improved": return 2;
                case "unchanged": return 3;
                default: return 4;
            }
        }

        private static string FormatSignedInt(int n) => n > 0 ? $"+{n}" : n.ToString();

        private static string TrendLabel(string trend)
        {
            switch (trend)
            {
                case "regressed": return "Regressed";
                case "new": return "New";
                case "improved": return "Improved";
                case "unchanged": return "Unchanged";
                default: return "Generic";
            }
        }

        private static JsonNode TryParseBaselineDoc(string baselinePrettyJson)
        {
            if (string.IsNullOrWhiteSpace(baselinePrettyJson)) return null;
            try { return JsonNode.Parse(baselinePrettyJson); }
            catch { return null; }
        }

        private static string BuildQualityDeltaMarkdownTable(List<StudioWorkspaceFileQualityDeltaRow> rows)
        {
            if (rows == null || rows.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("| Pack | Domain | Baseline -> Staged | Delta | Issues | Trend |");
            sb.AppendLine("| --- | --- | --- | --- | --- | --- |");
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (!r.Supported)
                    sb.Append($"| `{r.Id}` | {r.Domain} | Generic | 0 | 0e/0w | Generic |");
                else if (!r.HasBaseline)
                    sb.Append($"| `{r.Id}` | {r.Domain} | New -> {r.CurrentGrade} ({r.CurrentScore}%) | {FormatSignedInt(r.ScoreDelta)} | {r.CurrentErrors}e/{r.CurrentWarnings}w | New |");
                else
                    sb.Append($"| `{r.Id}` | {r.Domain} | {r.BaselineGrade} ({r.BaselineScore}%) -> {r.CurrentGrade} ({r.CurrentScore}%) | {FormatSignedInt(r.ScoreDelta)} | {r.CurrentErrors}e/{r.CurrentWarnings}w | {TrendLabel(r.Trend)} |");
                if (i + 1 < rows.Count) sb.AppendLine();
            }
            return sb.ToString();
        }

        public static StudioWorkspaceQualityDeltaReport AnalyzeQualityDelta(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null)
        {
            var rep = new StudioWorkspaceQualityDeltaReport();
            if (stagedFiles == null || stagedFiles.Count == 0) return rep;

            rep.TotalFiles = stagedFiles.Count;
            var sorted = new List<StagedContentFile>(stagedFiles);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Id ?? string.Empty, b.Id ?? string.Empty));
            var baseDocs = sorted.ConvertAll(f => TryParseBaselineDoc(f.BaselinePrettyJson));
            var currentSources = DoctrineSourcesFor(null, sorted);
            var baselineSources = TacSimEncounterStudioModel.DoctrineSourcesOf(baseDocs);
            var guns = TacSimGunCatalogModel.ForStudio(catalog, sorted.ConvertAll(f => f.CurrentDoc));
            var baselineGuns = TacSimGunCatalogModel.ForStudio(catalog, baseDocs);
            var hullUnits = HullUnitsFor(catalog, null, sorted);
            var baselineHullUnits = HullUnitsFor(catalog, null, sorted.ConvertAll(f =>
                new StagedContentFile { Id = f.Id, RepoPath = f.RepoPath, CurrentDoc = TryParseBaselineDoc(f.BaselinePrettyJson) }));

            for (int i = 0; i < sorted.Count; i++)
            {
                var f = sorted[i];
                string id = f.Id ?? string.Empty;
                string repoPath = f.RepoPath ?? string.Empty;
                var cur = EvaluateSingleFile(id, repoPath, f.CurrentDoc, catalog, guns, hullUnits, currentSources);
                var baseDoc = baseDocs[i];

                if (!cur.Supported)
                {
                    rep.Rows.Add(new StudioWorkspaceFileQualityDeltaRow
                    {
                        Id = id, RepoPath = repoPath, Domain = cur.Domain,
                        Supported = false, HasBaseline = baseDoc != null,
                        BaselineScore = 100, CurrentScore = 100, ScoreDelta = 0,
                        BaselineGrade = "A", CurrentGrade = "A",
                        BaselineReady = true, CurrentReady = true, Trend = "generic",
                    });
                    continue;
                }

                if (baseDoc == null)
                {
                    rep.NewFiles++;
                    rep.Rows.Add(new StudioWorkspaceFileQualityDeltaRow
                    {
                        Id = id, RepoPath = repoPath, Domain = cur.Domain,
                        Supported = true, HasBaseline = false,
                        BaselineScore = 0, CurrentScore = cur.ReadinessScore, ScoreDelta = cur.ReadinessScore,
                        BaselineGrade = "F", CurrentGrade = cur.Grade,
                        BaselineErrors = 0, CurrentErrors = cur.ErrorCount, ErrorDelta = cur.ErrorCount,
                        BaselineWarnings = 0, CurrentWarnings = cur.WarningCount, WarningDelta = cur.WarningCount,
                        BaselineReady = false, CurrentReady = cur.ReadyForRelease, Trend = "new",
                    });
                    continue;
                }

                rep.ComparedFiles++;
                var baseRow = EvaluateSingleFile(id, repoPath, baseDoc, catalog, baselineGuns, baselineHullUnits, baselineSources);
                int scoreDelta = cur.ReadinessScore - baseRow.ReadinessScore;
                int errorDelta = cur.ErrorCount - baseRow.ErrorCount;
                int warningDelta = cur.WarningCount - baseRow.WarningCount;
                bool regressed = scoreDelta < 0 || errorDelta > 0 || (baseRow.ReadyForRelease && !cur.ReadyForRelease);
                bool improved = !regressed && (scoreDelta > 0 || errorDelta < 0 || warningDelta < 0 || (!baseRow.ReadyForRelease && cur.ReadyForRelease));
                string trend = regressed ? "regressed" : (improved ? "improved" : "unchanged");

                if (trend == "regressed")
                {
                    rep.RegressedCount++;
                    rep.RegressedFileIds.Add(id);
                }
                else if (trend == "improved") rep.ImprovedCount++;
                else rep.UnchangedCount++;

                rep.NetScoreDelta += scoreDelta;
                rep.NetErrorDelta += errorDelta;
                rep.NetWarningDelta += warningDelta;

                rep.Rows.Add(new StudioWorkspaceFileQualityDeltaRow
                {
                    Id = id, RepoPath = repoPath, Domain = cur.Domain,
                    Supported = true, HasBaseline = true,
                    BaselineScore = baseRow.ReadinessScore, CurrentScore = cur.ReadinessScore, ScoreDelta = scoreDelta,
                    BaselineGrade = baseRow.Grade, CurrentGrade = cur.Grade,
                    BaselineErrors = baseRow.ErrorCount, CurrentErrors = cur.ErrorCount, ErrorDelta = errorDelta,
                    BaselineWarnings = baseRow.WarningCount, CurrentWarnings = cur.WarningCount, WarningDelta = warningDelta,
                    BaselineReady = baseRow.ReadyForRelease, CurrentReady = cur.ReadyForRelease, Trend = trend,
                });
            }

            rep.HasRegressions = rep.RegressedCount > 0;
            rep.RegressedFileIds.Sort(StringComparer.Ordinal);
            rep.Rows.Sort((a, b) =>
            {
                int tr = TrendSortRank(a.Trend).CompareTo(TrendSortRank(b.Trend));
                if (tr != 0) return tr;
                int sd = a.ScoreDelta.CompareTo(b.ScoreDelta);
                if (sd != 0) return sd;
                return string.CompareOrdinal(a.Id, b.Id);
            });
            rep.MarkdownTable = BuildQualityDeltaMarkdownTable(rep.Rows);
            return rep;
        }

        public static string BuildPrQualitySectionMarkdown(
            StudioWorkspaceQualityRollupReport rollup,
            StudioWorkspaceQualityDeltaReport delta = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("### Content Studio Quality Gate (30 Domains)");
            sb.AppendLine();
            sb.AppendLine($"- **Overall Grade:** {rollup.OverallGrade} ({rollup.OverallScore}% — {(rollup.ReadyForRelease ? "Ready for PR" : "Blocked")})");
            sb.Append($"- **Audited Packs:** {rollup.AuditedFiles} ({rollup.PassingFiles} passing, {rollup.BlockedFiles} blocked · {rollup.TotalErrors} err, {rollup.TotalWarnings} warn)");
            if (delta != null && (delta.ComparedFiles > 0 || delta.NewFiles > 0))
            {
                sb.AppendLine();
                sb.Append($"- **Quality Delta vs. Baseline:** {delta.ImprovedCount} improved, {delta.RegressedCount} regressed, {delta.NewFiles} new (net score {FormatSignedInt(delta.NetScoreDelta)}, net errors {FormatSignedInt(delta.NetErrorDelta)})");
            }
            if (delta != null && !string.IsNullOrEmpty(delta.MarkdownTable))
            {
                sb.AppendLine();
                sb.AppendLine();
                sb.Append(delta.MarkdownTable);
            }
            else if (rollup.Rows.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine();
                sb.AppendLine("| Pack | Domain | Grade | Score | Status | Issues |");
                sb.AppendLine("| --- | --- | --- | --- | --- | --- |");
                for (int i = 0; i < rollup.Rows.Count; i++)
                {
                    var r = rollup.Rows[i];
                    string status = !r.Supported ? "Generic" : (r.ReadyForRelease ? "Ready" : "Blocked");
                    sb.Append($"| `{r.Id}` | {r.Domain} | {r.Grade} | {r.ReadinessScore}% | {status} | {r.ErrorCount}e/{r.WarningCount}w |");
                    if (i + 1 < rollup.Rows.Count) sb.AppendLine();
                }
            }
            return sb.ToString();
        }

        public static StudioWorkspaceReleasePipelineResult RunWorkspaceReleasePipeline(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null,
            IReadOnlyList<StudioPackSummary> catalogPacks = null,
            IReadOnlyList<string> codeBoundIds = null,
            ContentPrPreflightResponse preflight = null)
        {
            var inputFiles = stagedFiles ?? Array.Empty<StagedContentFile>();
            var rollupBefore = AnalyzeRollup(inputFiles, catalog);
            var deltaBefore = AnalyzeQualityDelta(inputFiles, catalog);
            var prepBefore = TacSimPrReadinessModel.AnalyzeReleasePrep(inputFiles, catalogPacks);

            // Stage 1: 30-domain content quality heal
            var healResult = HealStagedPacks(inputFiles, catalog);
            var healedDocById = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            var healedIds = new List<string>(healResult.HealedFiles.Count);
            for (int i = 0; i < healResult.HealedFiles.Count; i++)
            {
                healedDocById[healResult.HealedFiles[i].Id] = healResult.HealedFiles[i].NextDoc;
                healedIds.Add(healResult.HealedFiles[i].Id);
            }
            healedIds.Sort(StringComparer.Ordinal);

            var afterHealFiles = new List<StagedContentFile>(inputFiles.Count);
            for (int i = 0; i < inputFiles.Count; i++)
            {
                var f = inputFiles[i];
                bool wasHealed = healedDocById.TryGetValue(f.Id ?? string.Empty, out var healedDoc);
                var copy = new StagedContentFile
                {
                    Id = f.Id,
                    RepoPath = f.RepoPath,
                    BaselinePrettyJson = f.BaselinePrettyJson,
                    CurrentDoc = wasHealed ? healedDoc : f.CurrentDoc,
                    SignedDoc = wasHealed ? null : f.SignedDoc,
                    Digest = wasHealed ? string.Empty : f.Digest,
                    IsChecked = !wasHealed && f.IsChecked,
                    IsPublished = !wasHealed && f.IsPublished,
                    IsCascade = f.IsCascade,
                    LatchedVersion = f.LatchedVersion,
                    PreserveHistorical = f.PreserveHistorical,
                };
                if (!wasHealed && f.Refusals != null) copy.Refusals.AddRange(f.Refusals);
                afterHealFiles.Add(copy);
            }

            // Stage 2: Source-tree PR release prep
            var prepResult = TacSimPrReadinessModel.PrepareWorkspaceForPr(afterHealFiles, catalogPacks);
            var finalFiles = prepResult.Files;

            var mutatedIds = new HashSet<string>(healedIds, StringComparer.Ordinal);
            for (int i = 0; i < prepResult.UpdatedDocs.Count; i++)
                mutatedIds.Add(prepResult.UpdatedDocs[i].Id);
            var finalById = new Dictionary<string, StagedContentFile>(StringComparer.Ordinal);
            for (int i = 0; i < finalFiles.Count; i++)
                finalById[finalFiles[i].Id ?? string.Empty] = finalFiles[i];

            var mutatedList = new List<string>(mutatedIds);
            mutatedList.Sort(StringComparer.Ordinal);

            // Stage 3: Final verification & structured PR composition
            var rollupAfter = AnalyzeRollup(finalFiles, catalog);
            var deltaAfter = AnalyzeQualityDelta(finalFiles, catalog);
            var prepAfter = TacSimPrReadinessModel.AnalyzeReleasePrep(finalFiles, catalogPacks);
            var impactAfter = TacSimPrReadinessModel.AnalyzeReleaseImpact(finalFiles, catalogPacks, codeBoundIds, preflight);
            var suggested = TacSimPrReadinessModel.SuggestPrMetadata(finalFiles);
            string qualityMd = BuildPrQualitySectionMarkdown(rollupAfter, deltaAfter);
            string composedBody = TacSimPrReadinessModel.ComposeStructuredPrBody(finalFiles, impactAfter.Readiness, impactAfter, qualityMd);

            int qualityActions = healResult.TotalActions;
            int prepActions = prepResult.TotalActions;
            int totalActions = qualityActions + prepActions;
            bool changed = totalActions > 0;
            bool readyForPr = finalFiles.Count > 0 && rollupAfter.ReadyForRelease && !prepAfter.NeedsAutoPrep && !deltaAfter.HasRegressions;

            var res = new StudioWorkspaceReleasePipelineResult
            {
                Changed = changed,
                QualityActionsCount = qualityActions,
                PrepActionsCount = prepActions,
                TotalActions = totalActions,
                BumpedVersionCount = prepResult.BumpedVersions.Count,
                PinsSyncedCount = prepResult.PinsSyncedCount,
                QualityScoreBefore = rollupBefore.OverallScore,
                QualityScoreAfter = rollupAfter.OverallScore,
                QualityGradeBefore = rollupBefore.OverallGrade,
                QualityGradeAfter = rollupAfter.OverallGrade,
                PrepScoreBefore = prepBefore.PrepScore,
                PrepScoreAfter = prepAfter.PrepScore,
                RegressionsBefore = deltaBefore.RegressedCount,
                RegressionsAfter = deltaAfter.RegressedCount,
                ReadyForPr = readyForPr,
                SuggestedTitle = suggested.Title,
                SuggestedBranchSlug = suggested.BranchSlug,
                QualityMarkdown = qualityMd,
                ComposedPrBody = composedBody,
                RollupBefore = rollupBefore,
                RollupAfter = rollupAfter,
                DeltaBefore = deltaBefore,
                DeltaAfter = deltaAfter,
                PrepBefore = prepBefore,
                PrepAfter = prepAfter,
                ImpactAfter = impactAfter,
                Summary = changed
                    ? $"Release pipeline completed ({totalActions} action(s): {qualityActions} quality, {prepActions} PR prep) — Quality {rollupBefore.OverallGrade} ({rollupBefore.OverallScore}%) -> {rollupAfter.OverallGrade} ({rollupAfter.OverallScore}%), Prep {prepBefore.PrepScore}% -> {prepAfter.PrepScore}%."
                    : $"Workspace is already healed and PR-prepared (Quality {rollupAfter.OverallGrade} {rollupAfter.OverallScore}%, Prep {prepAfter.PrepScore}%).",
            };
            res.Files.AddRange(finalFiles);
            res.HealedFileIds.AddRange(healedIds);
            res.PrunedIds.AddRange(prepResult.PrunedIds);
            res.SnapshotsEnabledIds.AddRange(prepResult.SnapshotsEnabledIds);
            for (int i = 0; i < mutatedList.Count; i++)
            {
                if (finalById.TryGetValue(mutatedList[i], out var surv))
                {
                    res.UpdatedDocs.Add(new TacSimPrReadinessModel.StudioWorkspaceDocUpdate
                    {
                        Id = mutatedList[i],
                        NextDoc = surv.CurrentDoc,
                    });
                }
            }
            return res;
        }

        // -------------------------------------------------------------------
        // Unified 15-Domain Cross-Pack Executive Catalog Matrix, Release Dossier &
        // Prioritized Cross-Domain Remediation Plan (Engines #160 / #161)
        // -------------------------------------------------------------------

        public const int ExecutiveMatrixTotalDomains = 15;

        public sealed class StudioExecutiveDomainScoreRow
        {
            public string DomainId = string.Empty;
            public string Label = string.Empty;
            public int PackCount;
            public int Score;
            public string Grade = "F";
            public int ErrorCount;
            public int WarningCount;
            public string Status = "ready";
            public string Summary = string.Empty;
        }

        public sealed class StudioExecutiveBlockerRow
        {
            public string DomainId = string.Empty;
            public string DomainLabel = string.Empty;
            public string Severity = "warning";
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioExecutiveRemediationAction
        {
            public string Priority = "medium";
            public string DomainId = string.Empty;
            public string DomainLabel = string.Empty;
            public string TargetId = string.Empty;
            public string Code = string.Empty;
            public bool AutoHealable;
            public string RecommendedStep = string.Empty;
        }

        public sealed class StudioWorkspaceCatalogExecutiveMatrixReport
        {
            public int TotalSupportedDomains = ExecutiveMatrixTotalDomains;
            public int TotalStagedFiles;
            public int EvaluatedDomainCount;
            public int PassingDomainCount;
            public int WarningDomainCount;
            public int BlockedDomainCount;
            public int TotalErrors;
            public int TotalWarnings;
            public int AverageDomainScore;
            public int LowestDomainScore;
            public int ExecutiveScore;
            public string Grade = "F";
            public string Verdict = "NO_MATRIX_DOMAINS";
            public readonly List<StudioExecutiveDomainScoreRow> Domains = new List<StudioExecutiveDomainScoreRow>();
            public readonly List<StudioExecutiveBlockerRow> TopBlockers = new List<StudioExecutiveBlockerRow>();
            public readonly List<StudioExecutiveRemediationAction> RemediationPlan = new List<StudioExecutiveRemediationAction>();
            public int AutoHealableActionCount;
            public int ManualActionCount;
            public string Summary = string.Empty;
            public string MarkdownDossier = string.Empty;
        }

        private static bool IsArenaPackDocForMatrix(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return false;
            var entries = doc["entries"];
            if (entries == null || !entries.IsObject) return false;
            foreach (var kv in entries.AsObject())
            {
                var v = kv.Value;
                if (v != null && v.IsObject && v.Str("kind", string.Empty) == "arena" && v["def"] != null && v["def"].IsObject)
                    return true;
            }
            return false;
        }

        private static string ClassifyMindFileRoleForMatrix(JsonNode doc, string repoPath)
        {
            string pathLower = (repoPath ?? string.Empty).Trim().ToLowerInvariant().Replace('\\', '/');
            if (pathLower.EndsWith(".rhai", StringComparison.Ordinal) ||
                (doc != null && doc.IsObject && doc.Str("kind", string.Empty) == "mind_script"))
                return "script";
            string dom = DetectPackDomain(doc, repoPath);
            if (dom == "mind_envelope") return "envelope";
            if (dom == "mind_manifest") return "manifest";
            return null;
        }

        private static string NormalizeMindBundleStemForMatrix(string raw)
        {
            string norm = (raw ?? string.Empty).Trim().Replace('\\', '/');
            int lastSlash = norm.LastIndexOf('/');
            string b = lastSlash >= 0 ? norm.Substring(lastSlash + 1) : norm;
            string lower = b.ToLowerInvariant();
            if (lower.EndsWith(".manifest.json", StringComparison.Ordinal)) b = b.Substring(0, b.Length - ".manifest.json".Length);
            else if (lower.EndsWith(".envelope.json", StringComparison.Ordinal)) b = b.Substring(0, b.Length - ".envelope.json".Length);
            else if (lower.EndsWith(".rhai", StringComparison.Ordinal)) b = b.Substring(0, b.Length - ".rhai".Length);
            else if (lower.EndsWith(".json", StringComparison.Ordinal)) b = b.Substring(0, b.Length - ".json".Length);
            b = b.Trim();
            return string.IsNullOrEmpty(b) ? "doctrine" : b;
        }

        private static bool IsExecutiveFindingAutoHealable(string code)
        {
            string c = (code ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(c)) return false;
            if (c.EndsWith("_NOT_READY", StringComparison.Ordinal)) return true;
            return c == "ABI_DRIFT"
                || c == "MIND_ABI_DRIFT"
                || c == "THEME_VIOLATION"
                || c == "PROSE_THEME_VIOLATION"
                || c == "MISSING_FALLBACK";
        }

        private static string BuildRecommendedRemediationStep(
            string domainLabel,
            string code,
            string targetId,
            bool autoHealable,
            string message)
        {
            if (autoHealable)
                return $"Run 1-click Workspace Heal on '{targetId}' ({domainLabel}) to auto-repair {code}.";
            if (code.StartsWith("DUPLICATE_", StringComparison.Ordinal))
                return $"Deduplicate conflicting ID '{targetId}' across staged {domainLabel} packs ({code}).";
            if (code.StartsWith("MISSING_", StringComparison.Ordinal) ||
                code.StartsWith("UNCOVERED_", StringComparison.Ordinal) ||
                code.StartsWith("NARROW_", StringComparison.Ordinal))
                return $"Author or stage missing {domainLabel} coverage for '{targetId}' ({code}).";
            return $"Resolve cross-pack {domainLabel} finding {code} on '{targetId}': {message}";
        }

        private static string ExecutiveStatusFor(int score, int errorCount, int warningCount)
        {
            if (errorCount > 0 || score < 60) return "blocked";
            if (warningCount > 0 || score < 85) return "warn";
            return "ready";
        }

        private static int ExecutiveStatusRank(string status)
        {
            if (status == "blocked") return 0;
            if (status == "warn") return 1;
            return 2;
        }

        private static string ExecutiveStatusLabel(string status)
        {
            if (status == "blocked") return "Blocked";
            if (status == "warn") return "Warn";
            return "Ready";
        }

        private static string ExecutiveVerdictLabel(string verdict)
        {
            if (verdict == "RELEASE_READY") return "Release Ready";
            if (verdict == "CONDITIONAL") return "Conditional";
            if (verdict == "BLOCKED") return "Blocked";
            return "No Matrix Domains";
        }

        private static List<StudioGoodEntry> CollectEffectiveGoodsForMatrix(
            IReadOnlyList<StagedContentFile> validFiles,
            ContentStudioCatalog catalog)
        {
            var byId = new Dictionary<string, StudioGoodEntry>(StringComparer.Ordinal);
            if (catalog != null && catalog.Goods != null)
            {
                for (int i = 0; i < catalog.Goods.Count; i++)
                {
                    var g = catalog.Goods[i];
                    if (g != null && !string.IsNullOrEmpty(g.Id))
                        byId[g.Id] = g;
                }
            }
            for (int i = 0; i < validFiles.Count; i++)
            {
                var doc = validFiles[i].CurrentDoc;
                if (!TacSimSupplyChainModel.IsGoodsTableDoc(doc)) continue;
                var goodsArr = doc["goods"] != null && doc["goods"].IsArray ? doc["goods"].AsArray() : null;
                if (goodsArr == null) continue;
                for (int j = 0; j < goodsArr.Count; j++)
                {
                    var raw = goodsArr[j];
                    if (raw == null || !raw.IsObject) continue;
                    string id = raw.Str("id", string.Empty).Trim();
                    if (string.IsNullOrEmpty(id)) continue;
                    string rawLabel = raw.Str("label", string.Empty).Trim();
                    string rawFamily = raw.Str("family", string.Empty).Trim();
                    string rawStow = raw.Str("stowage", string.Empty).Trim();
                    double refMajor = raw["reference_major"] != null && raw["reference_major"].IsNumber
                        ? raw.Double("reference_major", 0.0)
                        : 0.0;
                    byId[id] = new StudioGoodEntry
                    {
                        Id = id,
                        Label = string.IsNullOrEmpty(rawLabel) ? id : rawLabel,
                        Family = rawFamily,
                        GoodClass = raw.Str("class", string.Empty).Trim(),
                        LedgerUnit = raw.Str("ledger_unit", string.Empty).Trim(),
                        QuoteUnit = raw.Str("quote_unit", string.Empty).Trim(),
                        Stowage = string.IsNullOrEmpty(rawStow) ? "stow.bulk" : rawStow,
                        ReferenceMajor = refMajor,
                    };
                }
            }
            var keys = new List<string>(byId.Keys);
            keys.Sort(StringComparer.Ordinal);
            var list = new List<StudioGoodEntry>(keys.Count);
            for (int i = 0; i < keys.Count; i++) list.Add(byId[keys[i]]);
            return list;
        }

        private static StudioWorkspaceCatalogExecutiveMatrixReport EvaluateExecutiveMatrixInternal(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog,
            out Dictionary<string, HashSet<string>> codesByDomain)
        {
            codesByDomain = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var validFiles = new List<StagedContentFile>();
            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var f = stagedFiles[i];
                    if (f != null && f.CurrentDoc != null) validFiles.Add(f);
                }
            }

            var guns = TacSimGunCatalogModel.ForStudio(catalog, validFiles.ConvertAll(f => f.CurrentDoc));
            var effectiveGoods = CollectEffectiveGoodsForMatrix(validFiles, catalog);
            var effectiveUnitsById = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            if (catalog != null && catalog.Units != null)
            {
                for (int i = 0; i < catalog.Units.Count; i++)
                {
                    var u = catalog.Units[i];
                    if (u != null && !string.IsNullOrEmpty(u.UnitId))
                        effectiveUnitsById[u.UnitId] = u;
                }
            }

            var domains = new List<StudioExecutiveDomainScoreRow>();
            var allBlockers = new List<StudioExecutiveBlockerRow>();
            var localCodesByDomain = codesByDomain;

            Action<string, string, int, int, string, int, int, string> addDomain =
                (domainId, label, packCount, score, rawGrade, errorCount, warningCount, summary) =>
                {
                    int clamped = Math.Max(0, Math.Min(100, score));
                    string grade = NormalizeGrade(rawGrade, clamped);
                    string status = ExecutiveStatusFor(clamped, errorCount, warningCount);
                    domains.Add(new StudioExecutiveDomainScoreRow
                    {
                        DomainId = domainId,
                        Label = label,
                        PackCount = packCount,
                        Score = clamped,
                        Grade = grade,
                        ErrorCount = errorCount,
                        WarningCount = warningCount,
                        Status = status,
                        Summary = summary ?? string.Empty,
                    });
                    if (!localCodesByDomain.ContainsKey(domainId))
                        localCodesByDomain[domainId] = new HashSet<string>(StringComparer.Ordinal);
                };

            Action<string, string, string, string, string, string> addBlocker =
                (domainId, domainLabel, severity, code, targetId, message) =>
                {
                    string safeCode = code ?? string.Empty;
                    if (!string.IsNullOrEmpty(safeCode))
                    {
                        if (!localCodesByDomain.TryGetValue(domainId, out var cset))
                        {
                            cset = new HashSet<string>(StringComparer.Ordinal);
                            localCodesByDomain[domainId] = cset;
                        }
                        cset.Add(safeCode);
                    }
                    allBlockers.Add(new StudioExecutiveBlockerRow
                    {
                        DomainId = domainId,
                        DomainLabel = domainLabel,
                        Severity = severity == "error" ? "error" : "warning",
                        Code = safeCode,
                        TargetId = targetId ?? string.Empty,
                        Message = message ?? string.Empty,
                    });
                };

            // 1. Ground Weapons Arsenal
            bool hasGroundWeapons = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimGroundWeaponAuditModel.IsGroundWeaponPackDoc(validFiles[i].CurrentDoc)) { hasGroundWeapons = true; break; }
            if (hasGroundWeapons)
            {
                var inputs = new List<TacSimGroundWeaponAuditModel.StudioGroundWeaponCatalogPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimGroundWeaponAuditModel.StudioGroundWeaponCatalogPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimGroundWeaponAuditModel.AuditCatalogWeaponArsenal(inputs, null, guns);
                addDomain("ground_weapons", "Ground Weapons Arsenal", rep.TotalPacks, rep.ArsenalScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("ground_weapons", "Ground Weapons Arsenal", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 2. Sensor & EW Suite
            bool hasSensorEw = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimSensorEwMatrixModel.IsSensorEwPackDoc(validFiles[i].CurrentDoc)) { hasSensorEw = true; break; }
            if (hasSensorEw)
            {
                var inputs = new List<TacSimSensorEwMatrixModel.StudioSensorEwCatalogPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimSensorEwMatrixModel.StudioSensorEwCatalogPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimSensorEwMatrixModel.AuditCatalogSensorEwSuite(inputs);
                addDomain("sensor_ew", "Sensor & EW Suite", rep.TotalPacks, rep.SuiteScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("sensor_ew", "Sensor & EW Suite", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 3. Unit Fleet Matrix
            bool hasUnitFleet = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimUnitReleaseGateModel.IsUnitPackDoc(validFiles[i].CurrentDoc)) { hasUnitFleet = true; break; }
            if (hasUnitFleet)
            {
                var inputs = new List<TacSimUnitReleaseGateModel.StudioUnitCatalogPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimUnitReleaseGateModel.StudioUnitCatalogPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimUnitReleaseGateModel.AuditCatalogUnitFleetMatrix(inputs, "inner_corridor");
                addDomain("unit_fleet", "Unit Fleet Matrix", rep.TotalPacks, rep.FleetScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("unit_fleet", "Unit Fleet Matrix", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
                for (int i = 0; i < rep.Units.Count; i++)
                {
                    var u = rep.Units[i];
                    if (string.IsNullOrEmpty(u.UnitId)) continue;
                    effectiveUnitsById[u.UnitId] = new StudioUnitCatalogEntry
                    {
                        PackId = u.PackId ?? string.Empty,
                        RepoPath = string.Empty,
                        UnitId = u.UnitId,
                        Label = string.IsNullOrEmpty(u.Label) ? u.UnitId : u.Label,
                        UnitClass = u.UnitClass ?? string.Empty,
                        IsShip = u.IsShip,
                        TotalArmor = u.TotalArmor,
                        TotalInternals = u.TotalInternals,
                        SectionCount = 0,
                        WeaponCount = u.HardpointCount,
                        InteriorRoomCount = 0,
                    };
                }
            }

            // 4. Space Ordnance & Fits
            bool hasSpaceOrdnance = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimSpaceFitAuditModel.IsSpaceFitPackDoc(validFiles[i].CurrentDoc) ||
                    TacSimSpaceFitAuditModel.IsSpaceMountPackDoc(validFiles[i].CurrentDoc))
                { hasSpaceOrdnance = true; break; }
            if (hasSpaceOrdnance)
            {
                var inputs = new List<TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimSpaceFitAuditModel.AuditCatalogSpaceOrdnanceSuite(inputs, guns);
                addDomain("space_ordnance", "Space Ordnance & Fits", rep.TotalPacks, rep.SuiteScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("space_ordnance", "Space Ordnance & Fits", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 5. Economy & Supply Network
            bool hasEconomy = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimSupplyChainModel.IsGoodsTableDoc(validFiles[i].CurrentDoc) ||
                    TacSimSupplyChainModel.IsRecipePackDoc(validFiles[i].CurrentDoc))
                { hasEconomy = true; break; }
            if (hasEconomy)
            {
                var inputs = new List<TacSimSupplyChainModel.StudioEconomyNetworkPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimSupplyChainModel.StudioEconomyNetworkPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimSupplyChainModel.AuditCatalogEconomyNetwork(inputs, catalog != null ? catalog.Goods : null);
                addDomain("economy_supply", "Economy & Supply Network", rep.TotalPacks, rep.NetworkScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("economy_supply", "Economy & Supply Network", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 6. Stations & Cast Portfolio
            bool hasStationsCasts = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimStationReleaseGateModel.IsStationPackDoc(validFiles[i].CurrentDoc) ||
                    TacSimStationReleaseGateModel.IsCastPackDoc(validFiles[i].CurrentDoc))
                { hasStationsCasts = true; break; }
            if (hasStationsCasts)
            {
                var inputs = new List<TacSimStationReleaseGateModel.StudioStationPortfolioPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimStationReleaseGateModel.StudioStationPortfolioPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimStationReleaseGateModel.AuditCatalogStationPortfolioMatrix(inputs, catalog);
                addDomain("stations_casts", "Stations & Cast Portfolio", rep.TotalPacks, rep.PortfolioScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("stations_casts", "Stations & Cast Portfolio", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 7. Ground Support & Power Suite
            bool hasGroundSupport = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimBallisticsPowerModel.IsBallisticsPowerPackDoc(validFiles[i].CurrentDoc)) { hasGroundSupport = true; break; }
            if (hasGroundSupport)
            {
                var inputs = new List<TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(inputs);
                addDomain("ground_support", "Ground Support & Power Suite", rep.TotalSupportPacks, rep.SuiteScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("ground_support", "Ground Support & Power Suite", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 8. Relay & Hardware Ecosystem
            bool hasRelayHardware = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimHardwareRelayModel.IsRelayHardwareEcosystemPackDoc(validFiles[i].CurrentDoc)) { hasRelayHardware = true; break; }
            if (hasRelayHardware)
            {
                var inputs = new List<TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimHardwareRelayModel.AuditCatalogRelayHardwareEcosystem(inputs, effectiveGoods);
                addDomain("relay_hardware", "Relay & Hardware Ecosystem", rep.TotalEcosystemPacks, rep.EcosystemScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("relay_hardware", "Relay & Hardware Ecosystem", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 9. Charter & Corridor Portfolio
            bool hasCharters = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimCharterContractAuditModel.IsCharterPortfolioPackDoc(validFiles[i].CurrentDoc)) { hasCharters = true; break; }
            if (hasCharters)
            {
                var inputs = new List<TacSimCharterContractAuditModel.StudioCharterPortfolioPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimCharterContractAuditModel.StudioCharterPortfolioPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimCharterContractAuditModel.AuditCatalogCharterPortfolio(inputs, catalog != null ? catalog.Ports : null);
                addDomain("charter_corridor", "Charter & Corridor Portfolio", rep.TotalCharterPacks, rep.PortfolioScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("charter_corridor", "Charter & Corridor Portfolio", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 10. Surface Mining & Field-Ops Suite
            bool hasFieldOps = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimResourceToolAuditModel.IsFieldOpsSuitePackDoc(validFiles[i].CurrentDoc)) { hasFieldOps = true; break; }
            if (hasFieldOps)
            {
                var unitKeys = new List<string>(effectiveUnitsById.Keys);
                unitKeys.Sort(StringComparer.Ordinal);
                var effectiveUnits = new List<StudioUnitCatalogEntry>(unitKeys.Count);
                for (int i = 0; i < unitKeys.Count; i++) effectiveUnits.Add(effectiveUnitsById[unitKeys[i]]);

                var inputs = new List<TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(inputs, effectiveGoods, effectiveUnits);
                addDomain("field_ops", "Surface Mining & Field-Ops Suite", rep.TotalFieldOpsPacks, rep.SuiteScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("field_ops", "Surface Mining & Field-Ops Suite", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 11. Quest Campaign & Port Coverage
            var questPacks = new List<TacSimQuestIntegrityModel.StudioQuestSuitePackInput>();
            for (int i = 0; i < validFiles.Count; i++)
            {
                var qs = TacSimContentStudioModel.ExtractQuestModels(validFiles[i].CurrentDoc);
                if (qs != null && qs.Count > 0)
                {
                    var qp = new TacSimQuestIntegrityModel.StudioQuestSuitePackInput { PackId = validFiles[i].Id ?? string.Empty };
                    qp.Quests.AddRange(qs);
                    questPacks.Add(qp);
                }
            }
            if (questPacks.Count > 0)
            {
                var rep = TacSimQuestIntegrityModel.AuditCatalogQuestCoverage(questPacks, catalog);
                addDomain("quest_campaign", "Quest Campaign & Port Coverage", rep.PackCount, rep.Score, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("quest_campaign", "Quest Campaign & Port Coverage", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 12. Region & Biome Atlas
            bool hasRegions = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimRegionBiomeAuditModel.IsRegionBiomePackDoc(validFiles[i].CurrentDoc)) { hasRegions = true; break; }
            if (hasRegions)
            {
                var inputs = new List<TacSimRegionBiomeAuditModel.StudioRegionAtlasPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimRegionBiomeAuditModel.StudioRegionAtlasPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimRegionBiomeAuditModel.AuditCatalogRegionAtlas(inputs);
                addDomain("region_atlas", "Region & Biome Atlas", rep.TotalPacks, rep.AtlasScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("region_atlas", "Region & Biome Atlas", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 13. Mind Doctrines & ABI Fleet
            var mindByStem = new Dictionary<string, TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput>(StringComparer.Ordinal);
            for (int i = 0; i < validFiles.Count; i++)
            {
                var f = validFiles[i];
                string role = ClassifyMindFileRoleForMatrix(f.CurrentDoc, f.RepoPath);
                if (role == null) continue;
                string stem = NormalizeMindBundleStemForMatrix(!string.IsNullOrEmpty(f.RepoPath) ? f.RepoPath : f.Id);
                if (!mindByStem.TryGetValue(stem, out var existing))
                {
                    existing = new TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput { Id = stem };
                    mindByStem[stem] = existing;
                }
                if (role == "manifest" && existing.ManifestDoc == null)
                    existing.ManifestDoc = f.CurrentDoc;
                else if (role == "envelope" && existing.EnvelopeDoc == null)
                    existing.EnvelopeDoc = f.CurrentDoc;
                else if (role == "script" && existing.ScriptSource == null)
                {
                    var srcNode = f.CurrentDoc != null && f.CurrentDoc.IsObject ? f.CurrentDoc["source"] : null;
                    if (srcNode != null && srcNode.Kind == JsonKind.String) existing.ScriptSource = srcNode.AsString(string.Empty);
                }
            }
            if (mindByStem.Count > 0)
            {
                var stems = new List<string>(mindByStem.Keys);
                stems.Sort(StringComparer.Ordinal);
                var bundles = new List<TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput>(stems.Count);
                for (int i = 0; i < stems.Count; i++) bundles.Add(mindByStem[stems[i]]);
                var rep = TacSimMindEnvelopeModel.AuditMindDoctrineFleetMatrix(bundles);
                addDomain("mind_doctrines", "Mind Doctrines & ABI Fleet", rep.TotalDoctrines, rep.FleetScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("mind_doctrines", "Mind Doctrines & ABI Fleet", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].DoctrineId, rep.Findings[i].Message);
            }

            // 14. Encounters & Proving Suite
            bool hasEncounters = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (TacSimEncounterStudioModel.DetectEncounterSuiteKind(validFiles[i].CurrentDoc) != "unknown") { hasEncounters = true; break; }
            if (hasEncounters)
            {
                var inputs = new List<TacSimEncounterStudioModel.StudioEncounterCatalogPackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimEncounterStudioModel.StudioEncounterCatalogPackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimEncounterStudioModel.AuditEncounterCatalogMatrix(inputs, catalog, DoctrineSourcesFor(null, validFiles));
                addDomain("encounters_proving", "Encounters & Proving Suite", rep.TotalPacks, rep.PortfolioScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("encounters_proving", "Encounters & Proving Suite", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].TargetId, rep.Findings[i].Message);
            }

            // 15. Tactical Arena Playlist
            bool hasArenas = false;
            for (int i = 0; i < validFiles.Count; i++)
                if (IsArenaPackDocForMatrix(validFiles[i].CurrentDoc)) { hasArenas = true; break; }
            if (hasArenas)
            {
                var inputs = new List<TacSimArenaRouteAuditModel.StudioArenaSuitePackInput>(validFiles.Count);
                for (int i = 0; i < validFiles.Count; i++)
                    inputs.Add(new TacSimArenaRouteAuditModel.StudioArenaSuitePackInput { PackId = validFiles[i].Id ?? string.Empty, Doc = validFiles[i].CurrentDoc });
                var rep = TacSimArenaRouteAuditModel.BenchmarkArenaSuite(inputs);
                addDomain("arena_playlist", "Tactical Arena Playlist", rep.TotalMaps, rep.PlaylistScore, rep.Grade, rep.ErrorCount, rep.WarningCount, rep.Summary);
                for (int i = 0; i < rep.Findings.Count; i++)
                    addBlocker("arena_playlist", "Tactical Arena Playlist", rep.Findings[i].Severity, rep.Findings[i].Code, rep.Findings[i].ArenaId, rep.Findings[i].Message);
            }

            domains.Sort((a, b) =>
            {
                int sr = ExecutiveStatusRank(a.Status).CompareTo(ExecutiveStatusRank(b.Status));
                if (sr != 0) return sr;
                int sc = a.Score.CompareTo(b.Score);
                if (sc != 0) return sc;
                int ec = b.ErrorCount.CompareTo(a.ErrorCount);
                if (ec != 0) return ec;
                int wc = b.WarningCount.CompareTo(a.WarningCount);
                if (wc != 0) return wc;
                return string.CompareOrdinal(a.DomainId, b.DomainId);
            });

            allBlockers.Sort((a, b) =>
            {
                int sv = (a.Severity == "error" ? 0 : 1).CompareTo(b.Severity == "error" ? 0 : 1);
                if (sv != 0) return sv;
                int dm = string.CompareOrdinal(a.DomainId, b.DomainId);
                if (dm != 0) return dm;
                int cd = string.CompareOrdinal(a.Code, b.Code);
                if (cd != 0) return cd;
                int tg = string.CompareOrdinal(a.TargetId, b.TargetId);
                if (tg != 0) return tg;
                return string.CompareOrdinal(a.Message, b.Message);
            });

            var domainStatusById = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < domains.Count; i++) domainStatusById[domains[i].DomainId] = domains[i].Status;

            var remediationPlan = new List<StudioExecutiveRemediationAction>();
            var seenRemKeys = new HashSet<string>(StringComparer.Ordinal);
            int autoHealableCount = 0;
            int manualCount = 0;
            for (int i = 0; i < allBlockers.Count && remediationPlan.Count < 15; i++)
            {
                var b = allBlockers[i];
                string dedupKey = b.DomainId + "|" + b.TargetId + "|" + b.Code;
                if (!seenRemKeys.Add(dedupKey)) continue;
                string domStatus = domainStatusById.TryGetValue(b.DomainId, out var ds) ? ds : "warn";
                string priority = b.Severity == "error" ? "critical" : (domStatus == "blocked" ? "high" : "medium");
                bool autoHeal = IsExecutiveFindingAutoHealable(b.Code);
                if (autoHeal) autoHealableCount++;
                else manualCount++;
                remediationPlan.Add(new StudioExecutiveRemediationAction
                {
                    Priority = priority,
                    DomainId = b.DomainId,
                    DomainLabel = b.DomainLabel,
                    TargetId = b.TargetId,
                    Code = b.Code,
                    AutoHealable = autoHeal,
                    RecommendedStep = BuildRecommendedRemediationStep(b.DomainLabel, b.Code, b.TargetId, autoHeal, b.Message),
                });
            }

            int evaluatedDomainCount = domains.Count;
            int passingDomainCount = 0;
            int warningDomainCount = 0;
            int blockedDomainCount = 0;
            int totalErrors = 0;
            int totalWarnings = 0;
            int scoreSum = 0;
            int lowestDomainScore = evaluatedDomainCount > 0 ? 100 : 0;

            for (int i = 0; i < domains.Count; i++)
            {
                var d = domains[i];
                if (d.Status == "ready") passingDomainCount++;
                else if (d.Status == "warn") warningDomainCount++;
                else blockedDomainCount++;
                totalErrors += d.ErrorCount;
                totalWarnings += d.WarningCount;
                scoreSum += d.Score;
                if (d.Score < lowestDomainScore) lowestDomainScore = d.Score;
            }

            int averageDomainScore = evaluatedDomainCount > 0
                ? RoundAwayFromZero((double)scoreSum / evaluatedDomainCount)
                : 0;
            int executiveScore = 0;
            if (evaluatedDomainCount > 0)
            {
                int raw = RoundAwayFromZero(averageDomainScore * 0.7 + lowestDomainScore * 0.3);
                int capped = (totalErrors > 0 || blockedDomainCount > 0) ? Math.Min(raw, 89) : raw;
                executiveScore = Math.Max(0, Math.Min(100, capped));
            }
            string grade = GradeForScore(executiveScore);
            string verdict = evaluatedDomainCount == 0
                ? "NO_MATRIX_DOMAINS"
                : (totalErrors > 0 || blockedDomainCount > 0)
                    ? "BLOCKED"
                    : totalWarnings > 0
                        ? "CONDITIONAL"
                        : "RELEASE_READY";

            string vLabel = ExecutiveVerdictLabel(verdict);
            string summary = evaluatedDomainCount == 0
                ? $"Executive Catalog Matrix: 0/{ExecutiveMatrixTotalDomains} domain matrices matched across {validFiles.Count} staged pack(s)."
                : $"Executive Catalog Matrix: Grade {grade} ({executiveScore}% · {vLabel}) — {evaluatedDomainCount}/{ExecutiveMatrixTotalDomains} domains ({passingDomainCount} ready, {warningDomainCount} warn, {blockedDomainCount} blocked · {totalErrors}e/{totalWarnings}w).";

            var result = new StudioWorkspaceCatalogExecutiveMatrixReport
            {
                TotalSupportedDomains = ExecutiveMatrixTotalDomains,
                TotalStagedFiles = validFiles.Count,
                EvaluatedDomainCount = evaluatedDomainCount,
                PassingDomainCount = passingDomainCount,
                WarningDomainCount = warningDomainCount,
                BlockedDomainCount = blockedDomainCount,
                TotalErrors = totalErrors,
                TotalWarnings = totalWarnings,
                AverageDomainScore = averageDomainScore,
                LowestDomainScore = lowestDomainScore,
                ExecutiveScore = executiveScore,
                Grade = grade,
                Verdict = verdict,
                AutoHealableActionCount = autoHealableCount,
                ManualActionCount = manualCount,
                Summary = summary,
            };
            result.Domains.AddRange(domains);
            int topCount = Math.Min(12, allBlockers.Count);
            for (int i = 0; i < topCount; i++) result.TopBlockers.Add(allBlockers[i]);
            result.RemediationPlan.AddRange(remediationPlan);

            var md = new StringBuilder();
            md.Append("## Content Studio Executive Catalog Matrix Dossier\n\n");
            md.Append($"- **Verdict:** {vLabel} (Grade {grade} · {executiveScore}%)\n");
            md.Append($"- **Domains Evaluated:** {evaluatedDomainCount}/{ExecutiveMatrixTotalDomains} ({passingDomainCount} ready, {warningDomainCount} warn, {blockedDomainCount} blocked) across {validFiles.Count} staged pack(s)\n");
            md.Append($"- **Cross-Pack Findings:** {totalErrors} error(s), {totalWarnings} warning(s)\n");
            md.Append($"- **Score Profile:** average {averageDomainScore}%, lowest {lowestDomainScore}%");

            if (domains.Count > 0)
            {
                md.Append("\n\n### Domain Matrix Scorecard\n\n");
                md.Append("| Domain | Packs | Score | Grade | Status | Issues | Summary |\n");
                md.Append("| --- | --- | --- | --- | --- | --- | --- |");
                for (int i = 0; i < domains.Count; i++)
                {
                    var d = domains[i];
                    string safeSummary = (d.Summary ?? string.Empty).Replace("|", "\\|");
                    md.Append($"\n| {d.Label} | {d.PackCount} | {d.Score}% | {d.Grade} | {ExecutiveStatusLabel(d.Status)} | {d.ErrorCount}e/{d.WarningCount}w | {safeSummary} |");
                }
            }

            if (result.TopBlockers.Count > 0)
            {
                md.Append($"\n\n### Priority Cross-Pack Findings (Top {result.TopBlockers.Count})\n");
                for (int i = 0; i < result.TopBlockers.Count; i++)
                {
                    var b = result.TopBlockers[i];
                    md.Append($"\n- **[{b.Severity}] `{b.DomainId}` / `{b.Code}` (`{b.TargetId}`):** {b.Message}");
                }
            }

            if (result.RemediationPlan.Count > 0)
            {
                md.Append($"\n\n### Prioritized Remediation Plan ({result.RemediationPlan.Count} action(s): {result.AutoHealableActionCount} auto-healable, {result.ManualActionCount} manual)\n");
                for (int i = 0; i < result.RemediationPlan.Count; i++)
                {
                    var a = result.RemediationPlan[i];
                    md.Append($"\n- **[{a.Priority} · {(a.AutoHealable ? "auto-heal" : "manual")}] `{a.DomainId}` (`{a.TargetId}`):** {a.RecommendedStep}");
                }
            }

            result.MarkdownDossier = md.ToString();
            return result;
        }

        public static StudioWorkspaceCatalogExecutiveMatrixReport AuditWorkspaceCatalogExecutiveMatrix(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null)
        {
            return EvaluateExecutiveMatrixInternal(stagedFiles, catalog, out _);
        }

        // -------------------------------------------------------------------
        // Baseline-vs-Staged Cross-Domain Executive Matrix Regression Gate
        // (Engine #162 — parity with workspace-quality-rollup.ts)
        // -------------------------------------------------------------------

        public sealed class StudioExecutiveMatrixDomainDeltaRow
        {
            public string DomainId = string.Empty;
            public string Label = string.Empty;
            public bool HadBaseline;
            public int BaselineScore;
            public int CurrentScore;
            public int ScoreDelta;
            public string BaselineGrade = "F";
            public string CurrentGrade = "F";
            public int BaselineErrors;
            public int CurrentErrors;
            public int ErrorDelta;
            public int BaselineWarnings;
            public int CurrentWarnings;
            public int WarningDelta;
            public string BaselineStatus = "none";
            public string CurrentStatus = "none";
            public string Trend = "unchanged";
            public readonly List<string> NewlyIntroducedCodes = new List<string>();
            public readonly List<string> ResolvedCodes = new List<string>();
        }

        public sealed class StudioWorkspaceExecutiveMatrixDeltaReport
        {
            public bool HasBaselineDomains;
            public int BaselineEvaluatedDomains;
            public int CurrentEvaluatedDomains;
            public int BaselineExecutiveScore;
            public int CurrentExecutiveScore;
            public int ExecutiveScoreDelta;
            public string BaselineVerdict = "NO_MATRIX_DOMAINS";
            public string CurrentVerdict = "NO_MATRIX_DOMAINS";
            public int RegressedDomainCount;
            public int ImprovedDomainCount;
            public int UnchangedDomainCount;
            public int NewDomainCount;
            public int RemovedDomainCount;
            public int NetErrorDelta;
            public int NetWarningDelta;
            public int NewDomainErrorCount;
            public int NewlyIntroducedCodeCount;
            public int ResolvedCodeCount;
            public bool HasRegressions;
            public readonly List<string> RegressedDomainIds = new List<string>();
            public readonly List<string> ImprovedDomainIds = new List<string>();
            public string GateVerdict = "NO_COMPARISON";
            public readonly List<StudioExecutiveMatrixDomainDeltaRow> Rows = new List<StudioExecutiveMatrixDomainDeltaRow>();
            public string Summary = string.Empty;
            public string MarkdownDeltaReport = string.Empty;
        }

        private static int ExecutiveDeltaTrendRank(string trend)
        {
            if (trend == "regressed") return 0;
            if (trend == "new") return 1;
            if (trend == "removed") return 2;
            if (trend == "improved") return 3;
            return 4;
        }

        private static string ExecutiveDeltaTrendLabel(string trend)
        {
            if (trend == "regressed") return "Regressed";
            if (trend == "improved") return "Improved";
            if (trend == "new") return "New";
            if (trend == "removed") return "Removed";
            return "Unchanged";
        }

        private static string ExecutiveGateVerdictLabel(string verdict)
        {
            if (verdict == "PASS_IMPROVED") return "Pass (Improved)";
            if (verdict == "PASS_NEUTRAL") return "Pass (Neutral)";
            if (verdict == "WARN_NEW_FINDINGS") return "Warn (New Findings)";
            if (verdict == "FAIL_REGRESSION") return "Fail (Regression)";
            return "No Comparison";
        }

        public static StudioWorkspaceExecutiveMatrixDeltaReport AuditWorkspaceExecutiveMatrixDelta(
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentStudioCatalog catalog = null)
        {
            var baselineInputs = new List<StagedContentFile>();
            var currentInputs = new List<StagedContentFile>();

            if (stagedFiles != null)
            {
                for (int i = 0; i < stagedFiles.Count; i++)
                {
                    var f = stagedFiles[i];
                    if (f == null) continue;
                    var baseDoc = TryParseBaselineDoc(f.BaselinePrettyJson);
                    if (baseDoc != null)
                    {
                        baselineInputs.Add(new StagedContentFile
                        {
                            Id = f.Id,
                            RepoPath = f.RepoPath,
                            CurrentDoc = baseDoc,
                        });
                    }
                    if (f.CurrentDoc != null)
                    {
                        currentInputs.Add(new StagedContentFile
                        {
                            Id = f.Id,
                            RepoPath = f.RepoPath,
                            CurrentDoc = f.CurrentDoc,
                        });
                    }
                }
            }

            var baseRep = EvaluateExecutiveMatrixInternal(baselineInputs, catalog, out var baseCodesByDomain);
            var curRep = EvaluateExecutiveMatrixInternal(currentInputs, catalog, out var curCodesByDomain);

            var baseDomainById = new Dictionary<string, StudioExecutiveDomainScoreRow>(StringComparer.Ordinal);
            for (int i = 0; i < baseRep.Domains.Count; i++) baseDomainById[baseRep.Domains[i].DomainId] = baseRep.Domains[i];
            var curDomainById = new Dictionary<string, StudioExecutiveDomainScoreRow>(StringComparer.Ordinal);
            for (int i = 0; i < curRep.Domains.Count; i++) curDomainById[curRep.Domains[i].DomainId] = curRep.Domains[i];

            var allDomainIds = new HashSet<string>(baseDomainById.Keys, StringComparer.Ordinal);
            foreach (var k in curDomainById.Keys) allDomainIds.Add(k);
            var sortedDomainIds = new List<string>(allDomainIds);
            sortedDomainIds.Sort(StringComparer.Ordinal);

            var rep = new StudioWorkspaceExecutiveMatrixDeltaReport();
            for (int i = 0; i < sortedDomainIds.Count; i++)
            {
                string domainId = sortedDomainIds[i];
                baseDomainById.TryGetValue(domainId, out var bRow);
                curDomainById.TryGetValue(domainId, out var cRow);
                baseCodesByDomain.TryGetValue(domainId, out var bCodes);
                curCodesByDomain.TryGetValue(domainId, out var cCodes);

                var newly = new List<string>();
                if (cCodes != null)
                {
                    foreach (var c in cCodes)
                        if (bCodes == null || !bCodes.Contains(c)) newly.Add(c);
                    newly.Sort(StringComparer.Ordinal);
                }
                var resolved = new List<string>();
                if (bCodes != null)
                {
                    foreach (var c in bCodes)
                        if (cCodes == null || !cCodes.Contains(c)) resolved.Add(c);
                    resolved.Sort(StringComparer.Ordinal);
                }

                if (bRow == null && cRow != null)
                {
                    rep.NewDomainCount++;
                    rep.NewDomainErrorCount += cRow.ErrorCount;
                    rep.NewlyIntroducedCodeCount += newly.Count;
                    var row = new StudioExecutiveMatrixDomainDeltaRow
                    {
                        DomainId = domainId,
                        Label = cRow.Label,
                        HadBaseline = false,
                        BaselineScore = 0,
                        CurrentScore = cRow.Score,
                        ScoreDelta = 0,
                        BaselineGrade = "F",
                        CurrentGrade = cRow.Grade,
                        BaselineErrors = 0,
                        CurrentErrors = cRow.ErrorCount,
                        ErrorDelta = cRow.ErrorCount,
                        BaselineWarnings = 0,
                        CurrentWarnings = cRow.WarningCount,
                        WarningDelta = cRow.WarningCount,
                        BaselineStatus = "none",
                        CurrentStatus = cRow.Status,
                        Trend = "new",
                    };
                    row.NewlyIntroducedCodes.AddRange(newly);
                    rep.Rows.Add(row);
                    continue;
                }

                if (bRow != null && cRow == null)
                {
                    rep.RemovedDomainCount++;
                    var row = new StudioExecutiveMatrixDomainDeltaRow
                    {
                        DomainId = domainId,
                        Label = bRow.Label,
                        HadBaseline = true,
                        BaselineScore = bRow.Score,
                        CurrentScore = 0,
                        ScoreDelta = -bRow.Score,
                        BaselineGrade = bRow.Grade,
                        CurrentGrade = "F",
                        BaselineErrors = bRow.ErrorCount,
                        CurrentErrors = 0,
                        ErrorDelta = -bRow.ErrorCount,
                        BaselineWarnings = bRow.WarningCount,
                        CurrentWarnings = 0,
                        WarningDelta = -bRow.WarningCount,
                        BaselineStatus = bRow.Status,
                        CurrentStatus = "none",
                        Trend = "removed",
                    };
                    row.ResolvedCodes.AddRange(resolved);
                    rep.Rows.Add(row);
                    continue;
                }

                if (bRow != null && cRow != null)
                {
                    int scoreDelta = cRow.Score - bRow.Score;
                    int errorDelta = cRow.ErrorCount - bRow.ErrorCount;
                    int warningDelta = cRow.WarningCount - bRow.WarningCount;
                    bool statusWorse = ExecutiveStatusRank(cRow.Status) < ExecutiveStatusRank(bRow.Status);
                    bool statusBetter = ExecutiveStatusRank(cRow.Status) > ExecutiveStatusRank(bRow.Status);

                    bool regressed = scoreDelta < 0 || errorDelta > 0 || statusWorse;
                    bool improved = !regressed && (scoreDelta > 0 || errorDelta < 0 || warningDelta < 0 || statusBetter);
                    string trend = regressed ? "regressed" : (improved ? "improved" : "unchanged");

                    if (trend == "regressed")
                    {
                        rep.RegressedDomainCount++;
                        rep.RegressedDomainIds.Add(domainId);
                    }
                    else if (trend == "improved")
                    {
                        rep.ImprovedDomainCount++;
                        rep.ImprovedDomainIds.Add(domainId);
                    }
                    else
                    {
                        rep.UnchangedDomainCount++;
                    }

                    rep.NetErrorDelta += errorDelta;
                    rep.NetWarningDelta += warningDelta;
                    rep.NewlyIntroducedCodeCount += newly.Count;
                    rep.ResolvedCodeCount += resolved.Count;

                    var row = new StudioExecutiveMatrixDomainDeltaRow
                    {
                        DomainId = domainId,
                        Label = cRow.Label,
                        HadBaseline = true,
                        BaselineScore = bRow.Score,
                        CurrentScore = cRow.Score,
                        ScoreDelta = scoreDelta,
                        BaselineGrade = bRow.Grade,
                        CurrentGrade = cRow.Grade,
                        BaselineErrors = bRow.ErrorCount,
                        CurrentErrors = cRow.ErrorCount,
                        ErrorDelta = errorDelta,
                        BaselineWarnings = bRow.WarningCount,
                        CurrentWarnings = cRow.WarningCount,
                        WarningDelta = warningDelta,
                        BaselineStatus = bRow.Status,
                        CurrentStatus = cRow.Status,
                        Trend = trend,
                    };
                    row.NewlyIntroducedCodes.AddRange(newly);
                    row.ResolvedCodes.AddRange(resolved);
                    rep.Rows.Add(row);
                }
            }

            rep.RegressedDomainIds.Sort(StringComparer.Ordinal);
            rep.ImprovedDomainIds.Sort(StringComparer.Ordinal);
            rep.Rows.Sort((a, b) =>
            {
                int tr = ExecutiveDeltaTrendRank(a.Trend).CompareTo(ExecutiveDeltaTrendRank(b.Trend));
                if (tr != 0) return tr;
                int sd = a.ScoreDelta.CompareTo(b.ScoreDelta);
                if (sd != 0) return sd;
                int ed = b.ErrorDelta.CompareTo(a.ErrorDelta);
                if (ed != 0) return ed;
                return string.CompareOrdinal(a.DomainId, b.DomainId);
            });

            rep.HasBaselineDomains = baseRep.EvaluatedDomainCount > 0;
            rep.BaselineEvaluatedDomains = baseRep.EvaluatedDomainCount;
            rep.CurrentEvaluatedDomains = curRep.EvaluatedDomainCount;
            rep.BaselineExecutiveScore = baseRep.ExecutiveScore;
            rep.CurrentExecutiveScore = curRep.ExecutiveScore;
            rep.ExecutiveScoreDelta = (rep.HasBaselineDomains && rep.CurrentEvaluatedDomains > 0)
                ? curRep.ExecutiveScore - baseRep.ExecutiveScore
                : 0;
            rep.BaselineVerdict = baseRep.Verdict;
            rep.CurrentVerdict = curRep.Verdict;

            rep.HasRegressions = rep.RegressedDomainCount > 0 || rep.NetErrorDelta > 0;

            rep.GateVerdict = (!rep.HasBaselineDomains && rep.CurrentEvaluatedDomains == 0)
                ? "NO_COMPARISON"
                : (rep.HasRegressions || rep.NewDomainErrorCount > 0)
                    ? "FAIL_REGRESSION"
                    : (rep.NewlyIntroducedCodeCount > 0 || rep.NetWarningDelta > 0)
                        ? "WARN_NEW_FINDINGS"
                        : (rep.ImprovedDomainCount > 0 || rep.ExecutiveScoreDelta > 0 || rep.ResolvedCodeCount > 0)
                            ? "PASS_IMPROVED"
                            : "PASS_NEUTRAL";

            string gLabel = ExecutiveGateVerdictLabel(rep.GateVerdict);
            rep.Summary = rep.GateVerdict == "NO_COMPARISON"
                ? "Cross-Domain Matrix Gate: No matrix domains to compare across baseline and staged workspace."
                : $"Cross-Domain Matrix Gate [{gLabel}]: {baseRep.Grade} ({baseRep.ExecutiveScore}%) -> {curRep.Grade} ({curRep.ExecutiveScore}%, {FormatSignedInt(rep.ExecutiveScoreDelta)}) · {rep.RegressedDomainCount} regressed, {rep.ImprovedDomainCount} improved, {rep.NewDomainCount} new · net {FormatSignedInt(rep.NetErrorDelta)}e/{FormatSignedInt(rep.NetWarningDelta)}w.";

            var md = new StringBuilder();
            md.Append("## Cross-Domain Executive Matrix Regression Gate\n\n");
            md.Append($"- **Gate Verdict:** {gLabel}\n");
            md.Append($"- **Executive Score:** Grade {baseRep.Grade} ({baseRep.ExecutiveScore}%) -> Grade {curRep.Grade} ({curRep.ExecutiveScore}%, {FormatSignedInt(rep.ExecutiveScoreDelta)}) across {rep.CurrentEvaluatedDomains}/{ExecutiveMatrixTotalDomains} domain(s)\n");
            md.Append($"- **Domain Trends:** {rep.RegressedDomainCount} regressed, {rep.ImprovedDomainCount} improved, {rep.UnchangedDomainCount} unchanged, {rep.NewDomainCount} new, {rep.RemovedDomainCount} removed\n");
            md.Append($"- **Net Cross-Pack Delta:** {FormatSignedInt(rep.NetErrorDelta)} error(s), {FormatSignedInt(rep.NetWarningDelta)} warning(s) · {rep.NewlyIntroducedCodeCount} newly introduced code(s), {rep.ResolvedCodeCount} resolved");

            if (rep.Rows.Count > 0)
            {
                md.Append("\n\n| Domain | Baseline -> Staged | Score Delta | Issues Delta | Trend | Findings Shift |\n");
                md.Append("| --- | --- | --- | --- | --- | --- |");
                for (int i = 0; i < rep.Rows.Count; i++)
                {
                    var r = rep.Rows[i];
                    string transition = !r.HadBaseline
                        ? $"New -> {r.CurrentGrade} ({r.CurrentScore}%)"
                        : r.CurrentStatus == "none"
                            ? $"{r.BaselineGrade} ({r.BaselineScore}%) -> Removed"
                            : $"{r.BaselineGrade} ({r.BaselineScore}%) -> {r.CurrentGrade} ({r.CurrentScore}%)";
                    var shifts = new List<string>(r.NewlyIntroducedCodes.Count + r.ResolvedCodes.Count);
                    for (int si = 0; si < r.NewlyIntroducedCodes.Count; si++) shifts.Add("+" + r.NewlyIntroducedCodes[si]);
                    for (int si = 0; si < r.ResolvedCodes.Count; si++) shifts.Add("-" + r.ResolvedCodes[si]);
                    string shiftCell = shifts.Count > 0 ? string.Join(", ", shifts) : "None";
                    md.Append($"\n| {r.Label} | {transition} | {FormatSignedInt(r.ScoreDelta)} | {FormatSignedInt(r.ErrorDelta)}e/{FormatSignedInt(r.WarningDelta)}w | {ExecutiveDeltaTrendLabel(r.Trend)} | {shiftCell} |");
                }
            }

            rep.MarkdownDeltaReport = md.ToString();
            return rep;
        }
    }
}
