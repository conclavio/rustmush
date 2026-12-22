// Unity Content Studio Executive Health Dashboard aggregating live scores
// across Stations, Cast & Quests, Fleet Units & Looks, Components & Economy,
// Solar Corridor, and Workspace PR Readiness — parity with
// web/src/lib/content/studio-health-dashboard.ts (PR 50).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioHealthPillarCard
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public int Score = 100;
        public string Grade = "healthy";
        public string HeadlineMetric = string.Empty;
        public int ErrorCount;
        public int WarningCount;
        public string FocusPackId = string.Empty;
        public string TopIssue = string.Empty;
    }

    public sealed class StudioExecutiveDashboardReport
    {
        public int OverallScore = 100;
        public string OverallGrade = "healthy";
        public int TotalPacks;
        public int TotalStations;
        public int StationHubCount;
        public int RelayCompoundCount;
        public int SurfaceSiteCount;
        public int TotalNpcs;
        public int TotalUnits;
        public int GroundUnitCount;
        public int ShipCount;
        public int TotalLooks;
        public int TotalPorts;
        public int TotalGoods;
        public int EmptyDetailRoomCount;
        public string TopPriorityPackId = string.Empty;
        public string TopPriorityReason = string.Empty;
        public readonly List<string> UncoveredLookUnits = new List<string>();
        public readonly List<StudioHealthPillarCard> Pillars = new List<StudioHealthPillarCard>();

        public string FormatCompactDashboard()
        {
            var sb = new StringBuilder();
            sb.Append($"Executive Health: {OverallScore}% ({OverallGrade})");
            if (!string.IsNullOrEmpty(TopPriorityPackId))
                sb.Append($" | Top Priority: {TopPriorityPackId}");
            for (int i = 0; i < Pillars.Count; i++)
            {
                var p = Pillars[i];
                sb.Append($"\n  - {p.Label}: {p.Score}% ({p.HeadlineMetric})");
                if (!string.IsNullOrEmpty(p.TopIssue)) sb.Append($" [{p.TopIssue}]");
            }
            return sb.ToString();
        }
    }

    public static class TacSimStudioHealthDashboardModel
    {
        public static StudioExecutiveDashboardReport Build(
            ContentStudioCatalog catalog,
            ContentWorkspaceChangeSet workspace)
        {
            var rep = new StudioExecutiveDashboardReport();
            var audit = TacSimIntegrityAuditModel.EvaluateProjectAudit(catalog, workspace);

            var stations = catalog != null ? catalog.Stations : null;
            var npcs = catalog != null ? catalog.Npcs : null;
            var lorePools = catalog != null ? catalog.LorePools : null;
            var units = catalog != null ? catalog.Units : null;
            var looks = catalog != null ? catalog.Looks : null;
            var ports = catalog != null ? catalog.Ports : null;
            var goods = catalog != null ? catalog.Goods : null;
            var packs = catalog != null ? catalog.Packs : null;

            rep.TotalPacks = packs != null ? packs.Count : 0;
            rep.TotalStations = stations != null ? stations.Count : 0;
            rep.TotalNpcs = npcs != null ? npcs.Count : 0;
            rep.TotalUnits = units != null ? units.Count : 0;
            rep.TotalLooks = looks != null ? looks.Count : 0;
            rep.TotalPorts = ports != null ? ports.Count : 0;
            rep.TotalGoods = goods != null ? goods.Count : 0;

            // Partition findings by pillar
            var stF = FilterFindings(audit.Findings, "station");
            var castF = FilterFindings(audit.Findings, "npc", "quest", "cast");
            var unitF = FilterFindings(audit.Findings, "unit", "look", "arena", "encounter", "doctrine", "mind");
            var econF = FilterFindings(audit.Findings, "industry", "component", "goods", "economy");
            var corrF = FilterFindings(audit.Findings, "corridor", "port", "relay");
            var wsF = FilterFindings(audit.Findings, "workspace");

            // 1. Stations & Decks
            int totalRooms = 0;
            string worstEmptyStPack = string.Empty;
            int worstStEmpty = 0;
            if (stations != null)
            {
                for (int i = 0; i < stations.Count; i++)
                {
                    var st = stations[i];
                    if (string.Equals(st.Category, "relay_compound", StringComparison.Ordinal))
                        rep.RelayCompoundCount++;
                    else if (string.Equals(st.Category, "surface_site", StringComparison.Ordinal))
                        rep.SurfaceSiteCount++;
                    else
                        rep.StationHubCount++;
                    int stEmpty = 0;
                    for (int r = 0; r < st.Rooms.Count; r++)
                    {
                        totalRooms++;
                        if (st.Rooms[r].Details.Count == 0) { rep.EmptyDetailRoomCount++; stEmpty++; }
                    }
                    if (stEmpty > worstStEmpty)
                    {
                        worstStEmpty = stEmpty;
                        worstEmptyStPack = st.PackId;
                    }
                }
            }
            string worstStPack = stF.Count > 0
                ? stF[0].PackId
                : (!string.IsNullOrEmpty(worstEmptyStPack)
                    ? worstEmptyStPack
                    : (stations != null && stations.Count > 0 ? stations[0].PackId : string.Empty));
            int stErr = CountErrors(stF);
            int stWarn = (stF.Count - stErr) + (rep.EmptyDetailRoomCount > 0 ? 1 : 0);
            int stScore = ClampScore(100 - stErr * 18 - stWarn * 6);
            string stHeadline = (rep.RelayCompoundCount > 0 || rep.SurfaceSiteCount > 0)
                ? $"{rep.StationHubCount} hubs · {rep.RelayCompoundCount} relays · {rep.SurfaceSiteCount} sites · {totalRooms} rooms"
                : $"{rep.TotalStations} stations · {totalRooms} rooms";
            rep.Pillars.Add(new StudioHealthPillarCard
            {
                Id = "stations",
                Label = "Stations & Decks",
                Score = stScore,
                Grade = Grade(stScore),
                HeadlineMetric = stHeadline,
                ErrorCount = stErr,
                WarningCount = stWarn,
                FocusPackId = worstStPack,
                TopIssue = stF.Count > 0 ? stF[0].Message : (rep.EmptyDetailRoomCount > 0 ? $"{rep.EmptyDetailRoomCount} room(s) lack examine details." : string.Empty)
            });

            // 2. Cast & Quests
            int castErr = CountErrors(castF);
            int castWarn = castF.Count - castErr;
            int castScore = ClampScore(100 - castErr * 18 - castWarn * 6);
            rep.Pillars.Add(new StudioHealthPillarCard
            {
                Id = "cast",
                Label = "Cast & Quests",
                Score = castScore,
                Grade = Grade(castScore),
                HeadlineMetric = $"{rep.TotalNpcs} cast · {(lorePools != null ? lorePools.Count : 0)} lore pools",
                ErrorCount = castErr,
                WarningCount = castWarn,
                FocusPackId = castF.Count > 0 ? castF[0].PackId : (npcs != null && npcs.Count > 0 ? npcs[0].PackId : string.Empty),
                TopIssue = castF.Count > 0 ? castF[0].Message : string.Empty
            });

            // 3. Fleet Units & Looks (ships use space_fit.pixel_model, not ground unit looks — matches Rust audit_unit_looks)
            var coveredUnits = new HashSet<string>(StringComparer.Ordinal);
            if (looks != null)
            {
                for (int i = 0; i < looks.Count; i++)
                {
                    for (int j = 0; j < looks[i].Units.Count; j++) coveredUnits.Add(looks[i].Units[j]);
                }
            }
            var serverReportedLookUnits = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < unitF.Count; i++)
            {
                if (string.Equals(unitF[i].Category, "look", StringComparison.Ordinal) &&
                    !string.Equals(unitF[i].Severity, "error", StringComparison.OrdinalIgnoreCase))
                {
                    serverReportedLookUnits.Add(unitF[i].EntryId);
                }
            }
            string firstUncoveredPack = string.Empty;
            if (units != null)
            {
                for (int i = 0; i < units.Count; i++)
                {
                    if (units[i].IsShip)
                    {
                        rep.ShipCount++;
                        continue;
                    }
                    rep.GroundUnitCount++;
                    if (looks != null && looks.Count > 0 && !coveredUnits.Contains(units[i].UnitId))
                    {
                        rep.UncoveredLookUnits.Add(units[i].UnitId);
                        if (string.IsNullOrEmpty(firstUncoveredPack)) firstUncoveredPack = units[i].PackId;
                    }
                }
            }
            int extraUncovered = 0;
            for (int i = 0; i < rep.UncoveredLookUnits.Count; i++)
            {
                if (!serverReportedLookUnits.Contains(rep.UncoveredLookUnits[i])) extraUncovered++;
            }
            int unitErr = CountErrors(unitF);
            int unitWarn = (unitF.Count - unitErr) + extraUncovered;
            int unitScore = ClampScore(100 - unitErr * 18 - unitWarn * 5);
            string unitHeadline = rep.ShipCount > 0
                ? $"{rep.GroundUnitCount} ground · {rep.ShipCount} ships · {rep.TotalLooks} looks"
                : $"{rep.TotalUnits} units · {rep.TotalLooks} looks";
            rep.Pillars.Add(new StudioHealthPillarCard
            {
                Id = "units",
                Label = "Fleet Units & Looks",
                Score = unitScore,
                Grade = Grade(unitScore),
                HeadlineMetric = unitHeadline,
                ErrorCount = unitErr,
                WarningCount = unitWarn,
                FocusPackId = unitF.Count > 0 ? unitF[0].PackId : (!string.IsNullOrEmpty(firstUncoveredPack) ? firstUncoveredPack : (units != null && units.Count > 0 ? units[0].PackId : string.Empty)),
                TopIssue = unitF.Count > 0 ? unitF[0].Message : (rep.UncoveredLookUnits.Count > 0 ? $"{rep.UncoveredLookUnits.Count} ground unit(s) missing look binding." : string.Empty)
            });

            // 4. Components & Economy
            int badPrices = 0;
            if (goods != null)
            {
                for (int i = 0; i < goods.Count; i++)
                    if (goods[i].ReferenceMajor <= 0.0) badPrices++;
            }
            int compPacks = 0;
            string firstCompPack = string.Empty;
            if (packs != null)
            {
                for (int i = 0; i < packs.Count; i++)
                {
                    if (string.Equals(packs[i].Family, "component", StringComparison.Ordinal) ||
                        string.Equals(packs[i].Family, "components", StringComparison.Ordinal))
                    {
                        compPacks++;
                        if (string.IsNullOrEmpty(firstCompPack)) firstCompPack = packs[i].Id;
                    }
                }
            }
            int econErr = CountErrors(econF) + badPrices;
            int econWarn = econF.Count - CountErrors(econF);
            int econScore = ClampScore(100 - econErr * 18 - econWarn * 6);
            rep.Pillars.Add(new StudioHealthPillarCard
            {
                Id = "economy",
                Label = "Components & Economy",
                Score = econScore,
                Grade = Grade(econScore),
                HeadlineMetric = $"{rep.TotalGoods} goods · {compPacks} packs",
                ErrorCount = econErr,
                WarningCount = econWarn,
                FocusPackId = econF.Count > 0 ? econF[0].PackId : (badPrices > 0 ? "market/goods.json" : firstCompPack),
                TopIssue = econF.Count > 0 ? econF[0].Message : (badPrices > 0 ? $"{badPrices} market good(s) have non-positive price." : string.Empty)
            });

            // 5. Solar Corridor
            int totalVendors = 0;
            if (ports != null)
            {
                for (int i = 0; i < ports.Count; i++) totalVendors += ports[i].Vendors.Count;
            }
            int corrErr = CountErrors(corrF);
            int corrWarn = corrF.Count - corrErr;
            int corrScore = ClampScore(100 - corrErr * 18 - corrWarn * 6);
            rep.Pillars.Add(new StudioHealthPillarCard
            {
                Id = "corridor",
                Label = "Solar Corridor",
                Score = corrScore,
                Grade = Grade(corrScore),
                HeadlineMetric = $"{rep.TotalPorts} ports · {totalVendors} vendors",
                ErrorCount = corrErr,
                WarningCount = corrWarn,
                FocusPackId = corrF.Count > 0 ? corrF[0].PackId : (rep.TotalPorts > 0 ? "tacsim.lane.ceres_phobos" : string.Empty),
                TopIssue = corrF.Count > 0 ? corrF[0].Message : string.Empty
            });

            // 6. Workspace & Live Drift
            var staged = workspace != null ? workspace.GetAllFiles() : new List<StagedContentFile>();
            int verifiedStaged = 0;
            string firstBadStaged = string.Empty;
            for (int i = 0; i < staged.Count; i++)
            {
                if (staged[i].IsChecked && staged[i].Refusals.Count == 0) verifiedStaged++;
                else if (string.IsNullOrEmpty(firstBadStaged)) firstBadStaged = staged[i].Id;
            }
            int wsErr = CountErrors(wsF);
            int wsWarn = (wsF.Count - wsErr) + audit.DriftCount;
            int wsScore = ClampScore(100 - wsErr * 20 - wsWarn * 6);
            rep.Pillars.Add(new StudioHealthPillarCard
            {
                Id = "workspace",
                Label = "Workspace & Drift",
                Score = wsScore,
                Grade = Grade(wsScore),
                HeadlineMetric = staged.Count > 0
                    ? $"{verifiedStaged}/{staged.Count} staged signed · {audit.DriftCount} drift"
                    : $"{audit.DriftCount} live drift · Clean workspace",
                ErrorCount = wsErr,
                WarningCount = wsWarn,
                FocusPackId = !string.IsNullOrEmpty(firstBadStaged) ? firstBadStaged : (audit.Drift.Count > 0 ? audit.Drift[0].PackId : string.Empty),
                TopIssue = wsF.Count > 0 ? wsF[0].Message : (audit.Drift.Count > 0 ? $"{audit.Drift[0].PackId}: {audit.Drift[0].Detail}" : string.Empty)
            });

            int sum = 0;
            StudioHealthPillarCard topUrgent = null;
            for (int i = 0; i < rep.Pillars.Count; i++)
            {
                var p = rep.Pillars[i];
                sum += p.Score;
                if (p.Score < 100 && !string.IsNullOrEmpty(p.FocusPackId))
                {
                    if (topUrgent == null ||
                        p.ErrorCount > topUrgent.ErrorCount ||
                        (p.ErrorCount == topUrgent.ErrorCount && p.Score < topUrgent.Score) ||
                        (p.ErrorCount == topUrgent.ErrorCount && p.Score == topUrgent.Score && p.WarningCount > topUrgent.WarningCount))
                    {
                        topUrgent = p;
                    }
                }
            }

            rep.OverallScore = ClampScore((int)Math.Round(sum / (double)Math.Max(1, rep.Pillars.Count), MidpointRounding.AwayFromZero));
            rep.OverallGrade = Grade(rep.OverallScore);
            if (topUrgent != null)
            {
                rep.TopPriorityPackId = topUrgent.FocusPackId;
                rep.TopPriorityReason = $"{topUrgent.Label}: {(string.IsNullOrEmpty(topUrgent.TopIssue) ? topUrgent.Score + "% health" : topUrgent.TopIssue)}";
            }

            return rep;
        }

        private static List<StudioAuditFinding> FilterFindings(List<StudioAuditFinding> all, params string[] cats)
        {
            var list = new List<StudioAuditFinding>();
            for (int i = 0; i < all.Count; i++)
            {
                string c = all[i].Category;
                for (int j = 0; j < cats.Length; j++)
                {
                    if (string.Equals(c, cats[j], StringComparison.Ordinal))
                    {
                        list.Add(all[i]);
                        break;
                    }
                }
            }
            return list;
        }

        private static int CountErrors(List<StudioAuditFinding> list)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i].Severity, "error", StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }

        private static int ClampScore(int v) => Math.Max(0, Math.Min(100, v));

        private static string Grade(int score)
        {
            if (score >= 90) return "healthy";
            if (score >= 70) return "watch";
            return "critical";
        }

        private static string CategoryToPillar(string cat)
        {
            switch (cat)
            {
                case "station": return "stations";
                case "npc":
                case "quest":
                case "cast": return "cast";
                case "unit":
                case "look":
                case "arena":
                case "encounter":
                case "doctrine":
                case "mind": return "units";
                case "industry":
                case "component":
                case "goods":
                case "economy": return "economy";
                case "corridor":
                case "port":
                case "relay": return "corridor";
                default: return "workspace";
            }
        }

        private sealed class TriageBucket
        {
            public string PackId = string.Empty;
            public string PillarId = "workspace";
            public int ErrorCount;
            public int WarningCount;
            public int DriftCount;
            public string TopMessage = string.Empty;
            public bool TopIsError;
        }

        public static StudioReleaseScorecard BuildTriageQueue(
            ContentStudioCatalog catalog,
            ContentWorkspaceChangeSet workspace)
        {
            var audit = TacSimIntegrityAuditModel.EvaluateProjectAudit(catalog, workspace);
            var dashboard = Build(catalog, workspace);
            var scorecard = new StudioReleaseScorecard { Dashboard = dashboard };

            var buckets = new Dictionary<string, TriageBucket>(StringComparer.Ordinal);
            void Touch(string packId, string pillar, string kind, string message)
            {
                string id = !string.IsNullOrWhiteSpace(packId) ? packId.Trim() : "workspace";
                if (!buckets.TryGetValue(id, out var b))
                {
                    b = new TriageBucket { PackId = id, PillarId = pillar };
                    buckets[id] = b;
                }
                if (kind == "error")
                {
                    b.ErrorCount++;
                    if (!b.TopIsError)
                    {
                        b.TopIsError = true;
                        b.TopMessage = message;
                        b.PillarId = pillar;
                    }
                }
                else if (kind == "warning")
                {
                    b.WarningCount++;
                    if (string.IsNullOrEmpty(b.TopMessage)) b.TopMessage = message;
                }
                else
                {
                    b.DriftCount++;
                    if (string.IsNullOrEmpty(b.TopMessage)) b.TopMessage = message;
                }
            }

            var serverLookReported = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < audit.Findings.Count; i++)
            {
                var f = audit.Findings[i];
                string pillar = CategoryToPillar(f.Category);
                bool isErr = string.Equals(f.Severity, "error", StringComparison.OrdinalIgnoreCase);
                if (string.Equals(f.Category, "look", StringComparison.Ordinal) && !isErr)
                    serverLookReported.Add(f.EntryId);
                Touch(f.PackId, pillar, isErr ? "error" : "warning", f.Message);
            }

            for (int i = 0; i < audit.Drift.Count; i++)
            {
                var d = audit.Drift[i];
                string id = !string.IsNullOrEmpty(d.PackId) ? d.PackId : d.RepoPath;
                Touch(id, "workspace", "drift", d.Detail);
            }

            if (catalog != null)
            {
                for (int i = 0; i < catalog.Stations.Count; i++)
                {
                    var st = catalog.Stations[i];
                    int emptyRooms = 0;
                    for (int r = 0; r < st.Rooms.Count; r++)
                        if (st.Rooms[r].Details.Count == 0) emptyRooms++;
                    if (emptyRooms > 0)
                        Touch(st.PackId, "stations", "warning", $"{emptyRooms} room(s) have no examine details authored.");
                }

                if (catalog.Looks.Count > 0)
                {
                    var covered = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < catalog.Looks.Count; i++)
                        for (int j = 0; j < catalog.Looks[i].Units.Count; j++)
                            covered.Add(catalog.Looks[i].Units[j]);
                    for (int i = 0; i < catalog.Units.Count; i++)
                    {
                        var u = catalog.Units[i];
                        if (u.IsShip) continue;
                        if (!covered.Contains(u.UnitId) && !serverLookReported.Contains(u.UnitId))
                            Touch(u.PackId, "units", "warning", $"Ground unit '{u.UnitId}' is missing a look binding.");
                    }
                }

                for (int i = 0; i < catalog.Goods.Count; i++)
                {
                    var g = catalog.Goods[i];
                    if (g.ReferenceMajor <= 0.0)
                        Touch("market/goods.json", "economy", "error", $"Good '{g.Id}' has non-positive reference price.");
                }
            }

            int totalErr = 0, totalWarn = 0, totalDrift = 0;
            foreach (var b in buckets.Values)
            {
                int issueCnt = b.ErrorCount + b.WarningCount + b.DriftCount;
                int urgency = b.ErrorCount * 30 + b.WarningCount * 10 + b.DriftCount * 15;
                string tier = b.ErrorCount > 0 ? "blocker"
                    : (b.DriftCount > 0 || urgency >= 30 ? "high"
                    : (urgency >= 15 ? "medium" : "low"));
                if (tier == "blocker") scorecard.BlockerPackCount++;
                scorecard.TotalTrackedIssues += issueCnt;
                totalErr += b.ErrorCount;
                totalWarn += b.WarningCount;
                totalDrift += b.DriftCount;

                scorecard.Hotspots.Add(new StudioPackTriageItem
                {
                    PackId = b.PackId,
                    PillarId = b.PillarId,
                    ErrorCount = b.ErrorCount,
                    WarningCount = b.WarningCount,
                    DriftCount = b.DriftCount,
                    IssueCount = issueCnt,
                    UrgencyScore = urgency,
                    SeverityTier = tier,
                    TopMessage = b.TopMessage,
                });
            }

            scorecard.Hotspots.Sort((a, b) =>
            {
                int cmp = b.UrgencyScore.CompareTo(a.UrgencyScore);
                if (cmp != 0) return cmp;
                cmp = b.ErrorCount.CompareTo(a.ErrorCount);
                if (cmp != 0) return cmp;
                cmp = b.WarningCount.CompareTo(a.WarningCount);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            scorecard.ReleaseGateStatus = scorecard.BlockerPackCount > 0
                ? "blocked"
                : (scorecard.Hotspots.Count > 0 ? "needs_triage" : "ship_ready");
            scorecard.EstimatedTriageMinutes = (int)Math.Round(
                totalErr * 4.0 + totalWarn * 1.5 + totalDrift * 3.0,
                MidpointRounding.AwayFromZero);

            string gateLabel = scorecard.ReleaseGateStatus == "ship_ready"
                ? "Ship Ready"
                : (scorecard.ReleaseGateStatus == "blocked" ? "Blocked" : "Needs Triage");
            var sb = new StringBuilder();
            sb.AppendLine("## Content Studio Release Triage Scorecard");
            sb.AppendLine();
            sb.AppendLine($"- **Release Gate:** {gateLabel}");
            sb.AppendLine($"- **Executive Health:** {dashboard.OverallScore}% ({dashboard.OverallGrade})");
            sb.AppendLine($"- **Hotspot Packs:** {scorecard.Hotspots.Count} ({scorecard.BlockerPackCount} blocker)");
            sb.AppendLine($"- **Tracked Issues:** {scorecard.TotalTrackedIssues} (~{scorecard.EstimatedTriageMinutes} min triage estimate)");
            if (scorecard.Hotspots.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("| Pack | Pillar | Tier | E / W / D | Top Issue |");
                sb.AppendLine("| :--- | :--- | :---: | :---: | :--- |");
                for (int i = 0; i < scorecard.Hotspots.Count; i++)
                {
                    var h = scorecard.Hotspots[i];
                    sb.AppendLine($"| `{h.PackId}` | {h.PillarId} | {h.SeverityTier} | {h.ErrorCount} / {h.WarningCount} / {h.DriftCount} | {(h.TopMessage ?? string.Empty).Replace("|", "/")} |");
                }
            }
            scorecard.MarkdownSummary = sb.ToString().TrimEnd();
            return scorecard;
        }

        private static string QualityGradeForScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        private static string DomainToPillar(string domain)
        {
            switch (domain)
            {
                case "station":
                case "region":
                    return "stations";
                case "cast":
                case "quest":
                case "charter":
                    return "cast";
                case "unit":
                case "look":
                case "arena":
                case "encounter":
                case "mind":
                case "ship_interior":
                case "ship_logistics":
                case "shipyard":
                case "space_fit":
                case "space_mount":
                case "weapon":
                case "sensor":
                case "ballistics":
                case "proving":
                case "workshop":
                    return "units";
                case "goods":
                case "industry":
                case "storefront":
                case "resource":
                case "tool":
                case "hardware":
                case "recipe":
                    return "economy";
                case "corridor":
                case "relay":
                case "relay_network":
                case "outer_body":
                    return "corridor";
                default:
                    return "workspace";
            }
        }

        private sealed class LiveHotspotBucket
        {
            public string PackId = string.Empty;
            public string Domain = "catalog";
            public string PillarId = "workspace";
            public int CatalogErrorCount;
            public int CatalogWarningCount;
            public int DriftCount;
            public int StagedErrorCount;
            public int StagedWarningCount;
            public int StagedScore = 100;
            public bool Regressed;
            public int ScoreDelta;
            public int CrossPackBreakCount;
            public int CrossPackAutoSyncCount;
            public int StagedAutoFixCount;
            public string CrossPackMessage = string.Empty;
            public string StagedErrorMessage = string.Empty;
            public string CatalogMessage = string.Empty;
            public string StagedWarnMessage = string.Empty;
        }

        private static ContentWorkspaceChangeSet ToChangeSet(IReadOnlyList<StagedContentFile> files)
        {
            var ws = new ContentWorkspaceChangeSet();
            if (files == null) return ws;
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                if (f == null || string.IsNullOrEmpty(f.Id)) continue;
                JsonNode baseline = null;
                if (!string.IsNullOrWhiteSpace(f.BaselinePrettyJson))
                {
                    try { baseline = JsonNode.Parse(f.BaselinePrettyJson); } catch { baseline = null; }
                }
                ws.StageEdit(f.Id, f.RepoPath, baseline, f.CurrentDoc, f.LatchedVersion);
                var staged = ws.Get(f.Id);
                if (staged != null)
                {
                    staged.IsChecked = f.IsChecked;
                    staged.Digest = f.Digest;
                    staged.IsCascade = f.IsCascade;
                    staged.PreserveHistorical = f.PreserveHistorical;
                    staged.Refusals.Clear();
                    if (f.Refusals != null) staged.Refusals.AddRange(f.Refusals);
                }
            }
            return ws;
        }

        public static StudioLiveCommandCenterReport BuildLiveCommandCenter(
            ContentStudioCatalog catalog,
            ContentWorkspaceChangeSet workspace)
        {
            var staged = workspace != null ? workspace.GetAllFiles() : new List<StagedContentFile>();
            return BuildLiveCommandCenter(catalog, staged, workspace);
        }

        public static StudioLiveCommandCenterReport BuildLiveCommandCenter(
            ContentStudioCatalog catalog,
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentWorkspaceChangeSet existingWorkspace = null)
        {
            var list = stagedFiles ?? new List<StagedContentFile>();
            var ws = existingWorkspace ?? ToChangeSet(list);
            var scorecard = BuildTriageQueue(catalog, ws);
            var workspaceRollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(list, catalog);
            var workspaceDelta = TacSimWorkspaceQualityRollupModel.AnalyzeQualityDelta(list, catalog);
            var crossPackAudit = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(list, catalog);

            var buckets = new Dictionary<string, LiveHotspotBucket>(StringComparer.Ordinal);
            LiveHotspotBucket Ensure(string packId, string pillar, string domain)
            {
                string id = !string.IsNullOrWhiteSpace(packId) ? packId.Trim() : "workspace";
                if (!buckets.TryGetValue(id, out var b))
                {
                    b = new LiveHotspotBucket { PackId = id, PillarId = pillar, Domain = domain };
                    buckets[id] = b;
                }
                return b;
            }

            for (int i = 0; i < scorecard.Hotspots.Count; i++)
            {
                var h = scorecard.Hotspots[i];
                var b = Ensure(h.PackId, h.PillarId, "catalog");
                b.CatalogErrorCount += h.ErrorCount;
                b.CatalogWarningCount += h.WarningCount;
                b.DriftCount += h.DriftCount;
                if (string.IsNullOrEmpty(b.CatalogMessage)) b.CatalogMessage = h.TopMessage ?? string.Empty;
            }

            var deltaById = new Dictionary<string, TacSimWorkspaceQualityRollupModel.StudioWorkspaceFileQualityDeltaRow>(StringComparer.Ordinal);
            for (int i = 0; i < workspaceDelta.Rows.Count; i++)
                deltaById[workspaceDelta.Rows[i].Id] = workspaceDelta.Rows[i];

            for (int i = 0; i < workspaceRollup.Rows.Count; i++)
            {
                var row = workspaceRollup.Rows[i];
                deltaById.TryGetValue(row.Id, out var delta);
                bool isRegressed = delta != null && string.Equals(delta.Trend, "regressed", StringComparison.Ordinal);
                bool hasIssue = row.ErrorCount > 0 || row.WarningCount > 0 || row.AutoFixableCount > 0 || isRegressed;
                if (!hasIssue && !buckets.ContainsKey(row.Id)) continue;

                string pillar = DomainToPillar(row.Domain);
                var b = Ensure(row.Id, pillar, row.Domain);
                b.Domain = row.Domain;
                b.PillarId = pillar;
                b.StagedErrorCount = row.ErrorCount;
                b.StagedWarningCount = row.WarningCount;
                b.StagedScore = row.ReadinessScore;
                b.StagedAutoFixCount = row.AutoFixableCount;
                if (delta != null)
                {
                    b.Regressed = isRegressed;
                    b.ScoreDelta = delta.ScoreDelta;
                }
                if (row.ErrorCount > 0 && !string.IsNullOrEmpty(row.NextAction)) b.StagedErrorMessage = row.NextAction;
                else if (row.WarningCount > 0 && !string.IsNullOrEmpty(row.NextAction)) b.StagedWarnMessage = row.NextAction;
            }

            for (int i = 0; i < crossPackAudit.Findings.Count; i++)
            {
                var f = crossPackAudit.Findings[i];
                buckets.TryGetValue(f.SourceFileId, out var existing);
                var b = Ensure(
                    f.SourceFileId,
                    existing != null ? existing.PillarId : "workspace",
                    existing != null ? existing.Domain : "catalog");
                b.CrossPackBreakCount++;
                if (f.AutoSyncable) b.CrossPackAutoSyncCount++;
                if (string.IsNullOrEmpty(b.CrossPackMessage)) b.CrossPackMessage = f.Message ?? string.Empty;
            }

            var rep = new StudioLiveCommandCenterReport
            {
                Scorecard = scorecard,
                WorkspaceRollup = workspaceRollup,
                WorkspaceDelta = workspaceDelta,
                CrossPackAudit = crossPackAudit,
                StagedPackCount = list.Count,
                AuditedStagedCount = workspaceRollup.AuditedFiles,
                RegressedPackCount = workspaceDelta.RegressedCount,
                ImprovedPackCount = workspaceDelta.ImprovedCount,
                CrossPackBrokenCount = crossPackAudit.BrokenLinksCount,
                AutoFixableTotal = workspaceRollup.TotalAutoFixable + crossPackAudit.AutoSyncableCount,
            };

            foreach (var b in buckets.Values)
            {
                int totalErrs = b.CatalogErrorCount + b.StagedErrorCount + b.CrossPackBreakCount;
                int totalWarns = b.CatalogWarningCount + b.StagedWarningCount;
                int autoFixable = b.StagedAutoFixCount + b.CrossPackAutoSyncCount;
                if (totalErrs == 0 && totalWarns == 0 && b.DriftCount == 0 && !b.Regressed) continue;

                int urgency = totalErrs * 30 + totalWarns * 10 + b.DriftCount * 15 + (b.Regressed ? 25 : 0);
                string tier = totalErrs > 0
                    ? "blocker"
                    : (b.Regressed || b.DriftCount > 0 || urgency >= 30
                        ? "high"
                        : (urgency >= 15 ? "medium" : "low"));
                if (tier == "blocker") rep.BlockerCount++;

                string recAction = b.StagedAutoFixCount > 0
                    ? "heal_pack"
                    : (b.CrossPackAutoSyncCount > 0 ? "sync_cross_pack" : "inspect_pack");

                string topMsg = !string.IsNullOrEmpty(b.CrossPackMessage)
                    ? b.CrossPackMessage
                    : (!string.IsNullOrEmpty(b.StagedErrorMessage)
                        ? b.StagedErrorMessage
                        : (!string.IsNullOrEmpty(b.CatalogMessage)
                            ? b.CatalogMessage
                            : (!string.IsNullOrEmpty(b.StagedWarnMessage) ? b.StagedWarnMessage : $"{b.PackId} requires review.")));

                rep.LiveHotspots.Add(new StudioLiveHotspot
                {
                    PackId = b.PackId,
                    Domain = b.Domain,
                    PillarId = b.PillarId,
                    CatalogErrorCount = b.CatalogErrorCount,
                    CatalogWarningCount = b.CatalogWarningCount,
                    DriftCount = b.DriftCount,
                    StagedErrorCount = b.StagedErrorCount,
                    StagedWarningCount = b.StagedWarningCount,
                    StagedScore = b.StagedScore,
                    Regressed = b.Regressed,
                    ScoreDelta = b.ScoreDelta,
                    CrossPackBreakCount = b.CrossPackBreakCount,
                    AutoFixableCount = autoFixable,
                    RecommendedAction = recAction,
                    UrgencyScore = urgency,
                    SeverityTier = tier,
                    TopMessage = topMsg,
                });
            }

            rep.LiveHotspots.Sort((a, b) =>
            {
                int cmp = b.UrgencyScore.CompareTo(a.UrgencyScore);
                if (cmp != 0) return cmp;
                int errsB = b.CatalogErrorCount + b.StagedErrorCount + b.CrossPackBreakCount;
                int errsA = a.CatalogErrorCount + a.StagedErrorCount + a.CrossPackBreakCount;
                cmp = errsB.CompareTo(errsA);
                if (cmp != 0) return cmp;
                cmp = b.CrossPackBreakCount.CompareTo(a.CrossPackBreakCount);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            if (rep.StagedPackCount == 0)
            {
                rep.LiveReadinessScore = scorecard.Dashboard.OverallScore;
            }
            else
            {
                int weighted = (int)Math.Round(
                    scorecard.Dashboard.OverallScore * 0.4 +
                    workspaceRollup.OverallScore * 0.4 +
                    crossPackAudit.ConsistencyScore * 0.2,
                    MidpointRounding.AwayFromZero);
                int penalized = ClampScore(weighted - rep.RegressedPackCount * 5);
                bool hasHardBlocker = workspaceRollup.TotalErrors > 0 || rep.CrossPackBrokenCount > 0 || scorecard.BlockerPackCount > 0;
                rep.LiveReadinessScore = hasHardBlocker ? Math.Min(penalized, 74) : penalized;
            }

            rep.LiveGrade = QualityGradeForScore(rep.LiveReadinessScore);
            rep.ReleaseVerdict = (rep.LiveHotspots.Count == 0 && workspaceRollup.TotalErrors == 0 && rep.CrossPackBrokenCount == 0)
                ? "ship_ready"
                : ((workspaceRollup.TotalErrors > 0 || rep.CrossPackBrokenCount > 0 || rep.RegressedPackCount > 0) && rep.AutoFixableTotal > 0 && scorecard.BlockerPackCount == 0
                    ? "auto_healable"
                    : (rep.BlockerCount > 0 ? "blocked" : "needs_triage"));
            rep.OneClickFixAvailable = rep.AutoFixableTotal > 0;
            rep.OneClickFixSummary = rep.OneClickFixAvailable
                ? $"Fix {rep.AutoFixableTotal} auto-healable issue(s) ({workspaceRollup.TotalAutoFixable} domain heal + {crossPackAudit.AutoSyncableCount} cross-pack sync)"
                : "No automated workspace fixes pending.";

            string verdictLabel = rep.ReleaseVerdict == "ship_ready"
                ? "Ship Ready"
                : (rep.ReleaseVerdict == "auto_healable"
                    ? "Auto-Healable"
                    : (rep.ReleaseVerdict == "blocked" ? "Blocked" : "Needs Triage"));
            var sb = new StringBuilder();
            sb.AppendLine("## Live Content Studio Command Center");
            sb.AppendLine();
            sb.AppendLine($"- **Live Readiness:** Grade {rep.LiveGrade} ({rep.LiveReadinessScore}%) · **Verdict:** {verdictLabel}");
            sb.AppendLine($"- **Workspace 31-Domain Gate:** Grade {workspaceRollup.OverallGrade} ({workspaceRollup.OverallScore}% across {rep.AuditedStagedCount}/{rep.StagedPackCount} staged)");
            sb.AppendLine($"- **Quality Delta:** {rep.ImprovedPackCount} improved · {rep.RegressedPackCount} regressed");
            sb.AppendLine($"- **Cross-Pack Consistency:** Grade {crossPackAudit.Grade} ({crossPackAudit.ConsistencyScore}% · {rep.CrossPackBrokenCount} broken link(s))");
            sb.Append($"- **1-Click Remediation:** {rep.OneClickFixSummary}");
            rep.MarkdownReport = sb.ToString();
            return rep;
        }

        public static StudioLiveOneClickFixResult ExecuteLiveOneClickFix(
            ContentStudioCatalog catalog,
            ContentWorkspaceChangeSet workspace)
        {
            var staged = workspace != null ? workspace.GetAllFiles() : new List<StagedContentFile>();
            return ExecuteLiveOneClickFix(catalog, staged);
        }

        public static StudioLiveOneClickFixResult ExecuteLiveOneClickFix(
            ContentStudioCatalog catalog,
            IReadOnlyList<StagedContentFile> stagedFiles)
        {
            var list = stagedFiles ?? new List<StagedContentFile>();
            var beforeReport = BuildLiveCommandCenter(catalog, list);
            if (list.Count == 0 || !beforeReport.OneClickFixAvailable)
            {
                return new StudioLiveOneClickFixResult
                {
                    Applied = false,
                    BeforeScore = beforeReport.LiveReadinessScore,
                    AfterScore = beforeReport.LiveReadinessScore,
                    BeforeGrade = beforeReport.LiveGrade,
                    AfterGrade = beforeReport.LiveGrade,
                    BeforeVerdict = beforeReport.ReleaseVerdict,
                    AfterVerdict = beforeReport.ReleaseVerdict,
                    BeforeReport = beforeReport,
                    AfterReport = beforeReport,
                    Summary = "No automated workspace fixes needed.",
                };
            }

            var updatedMap = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            var healRes = TacSimWorkspaceQualityRollupModel.HealStagedPacks(list, catalog);
            for (int i = 0; i < healRes.HealedFiles.Count; i++)
                updatedMap[healRes.HealedFiles[i].Id] = healRes.HealedFiles[i].NextDoc;

            var afterHeal = new List<StagedContentFile>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                var f = list[i];
                var nextDoc = updatedMap.TryGetValue(f.Id, out var nd) ? nd : f.CurrentDoc;
                var clone = new StagedContentFile
                {
                    Id = f.Id,
                    RepoPath = f.RepoPath,
                    BaselinePrettyJson = f.BaselinePrettyJson,
                    CurrentDoc = nextDoc,
                    IsChecked = f.IsChecked,
                    Digest = f.Digest,
                    IsCascade = f.IsCascade,
                    LatchedVersion = f.LatchedVersion,
                    PreserveHistorical = f.PreserveHistorical,
                };
                if (f.Refusals != null) clone.Refusals.AddRange(f.Refusals);
                afterHeal.Add(clone);
            }

            var syncRes = TacSimStagedCatalogOverlayModel.SyncCrossPackRefs(afterHeal, catalog);
            for (int i = 0; i < syncRes.UpdatedDocs.Count; i++)
                updatedMap[syncRes.UpdatedDocs[i].Id] = syncRes.UpdatedDocs[i].NextDoc;

            var afterSync = new List<StagedContentFile>(afterHeal.Count);
            for (int i = 0; i < afterHeal.Count; i++)
            {
                var f = afterHeal[i];
                var nextDoc = updatedMap.TryGetValue(f.Id, out var nd) ? nd : f.CurrentDoc;
                var clone = new StagedContentFile
                {
                    Id = f.Id,
                    RepoPath = f.RepoPath,
                    BaselinePrettyJson = f.BaselinePrettyJson,
                    CurrentDoc = nextDoc,
                    IsChecked = f.IsChecked,
                    Digest = f.Digest,
                    IsCascade = f.IsCascade,
                    LatchedVersion = f.LatchedVersion,
                    PreserveHistorical = f.PreserveHistorical,
                };
                if (f.Refusals != null) clone.Refusals.AddRange(f.Refusals);
                afterSync.Add(clone);
            }

            var sortedIds = new List<string>(updatedMap.Keys);
            sortedIds.Sort(StringComparer.Ordinal);
            var updatedDocs = new List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate>(sortedIds.Count);
            for (int i = 0; i < sortedIds.Count; i++)
            {
                updatedDocs.Add(new TacSimPrReadinessModel.StudioWorkspaceDocUpdate
                {
                    Id = sortedIds[i],
                    NextDoc = updatedMap[sortedIds[i]],
                });
            }

            bool applied = updatedDocs.Count > 0;
            var afterReport = applied ? BuildLiveCommandCenter(catalog, afterSync) : beforeReport;
            var res = new StudioLiveOneClickFixResult
            {
                Applied = applied,
                HealedDomainFilesCount = healRes.HealedFilesCount,
                HealedDomainActions = healRes.TotalActions,
                SyncedCrossPackFilesCount = syncRes.SyncedFilesCount,
                SyncedCrossPackLinks = syncRes.LinksRepaired,
                BeforeScore = beforeReport.LiveReadinessScore,
                AfterScore = afterReport.LiveReadinessScore,
                BeforeGrade = beforeReport.LiveGrade,
                AfterGrade = afterReport.LiveGrade,
                BeforeVerdict = beforeReport.ReleaseVerdict,
                AfterVerdict = afterReport.ReleaseVerdict,
                BeforeReport = beforeReport,
                AfterReport = afterReport,
                Summary = applied
                    ? $"Command Center fixed {updatedDocs.Count} file(s) ({healRes.TotalActions} domain heal + {syncRes.LinksRepaired} cross-pack sync): Grade {beforeReport.LiveGrade} {beforeReport.LiveReadinessScore}% -> Grade {afterReport.LiveGrade} {afterReport.LiveReadinessScore}%."
                    : "No automated workspace fixes needed.",
            };
            res.UpdatedDocs.AddRange(updatedDocs);
            return res;
        }

        private static int BacklogPriorityRank(string p)
        {
            if (p == "critical") return 0;
            if (p == "high") return 1;
            if (p == "medium") return 2;
            return 3;
        }

        public static StudioAuthoringBacklogPlan BuildAuthoringBacklogPlan(
            ContentStudioCatalog catalog,
            ContentWorkspaceChangeSet workspace)
        {
            var staged = workspace != null ? workspace.GetAllFiles() : new List<StagedContentFile>();
            return BuildAuthoringBacklogPlan(catalog, staged, workspace);
        }

        public static StudioAuthoringBacklogPlan BuildAuthoringBacklogPlan(
            ContentStudioCatalog catalog,
            IReadOnlyList<StagedContentFile> stagedFiles,
            ContentWorkspaceChangeSet existingWorkspace = null)
        {
            var commandCenter = BuildLiveCommandCenter(catalog, stagedFiles, existingWorkspace);
            var items = new List<StudioAuthoringBacklogItem>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);

            void PushItem(StudioAuthoringBacklogItem item)
            {
                if (item == null || string.IsNullOrEmpty(item.Id) || !seenIds.Add(item.Id)) return;
                items.Add(item);
            }

            // 1. 1-Click Automated Workspace Remediation
            if (commandCenter.OneClickFixAvailable)
            {
                PushItem(new StudioAuthoringBacklogItem
                {
                    Id = "heal:workspace",
                    Priority = commandCenter.BlockerCount > 0 ? "critical" : "high",
                    ImpactScore = Math.Min(100, 70 + commandCenter.AutoFixableTotal * 5),
                    PillarId = "workspace",
                    ActionKind = "auto_heal",
                    WizardDomain = string.Empty,
                    TargetPackId = string.Empty,
                    TargetEntityId = string.Empty,
                    EstimatedMinutes = 1,
                    Title = "Run 1-Click Workspace Healer",
                    Rationale = commandCenter.OneClickFixSummary,
                });
            }

            // 2. Top Blocker & High-Urgency Live Hotspots (capped at 6)
            int hotspotCount = 0;
            for (int i = 0; i < commandCenter.LiveHotspots.Count; i++)
            {
                var spot = commandCenter.LiveHotspots[i];
                if (spot.SeverityTier != "blocker" && spot.SeverityTier != "high") continue;
                if (hotspotCount >= 6) break;
                hotspotCount++;
                PushItem(new StudioAuthoringBacklogItem
                {
                    Id = "pack:" + spot.PackId,
                    Priority = spot.SeverityTier == "blocker" ? "critical" : "high",
                    ImpactScore = Math.Min(98, 45 + spot.UrgencyScore),
                    PillarId = spot.PillarId,
                    ActionKind = "inspect_pack",
                    WizardDomain = string.Empty,
                    TargetPackId = spot.PackId,
                    TargetEntityId = string.Empty,
                    EstimatedMinutes = spot.SeverityTier == "blocker" ? 8 : 5,
                    Title = "Resolve " + spot.PackId,
                    Rationale = spot.TopMessage,
                });
            }

            // 3. Catalog Pillar Scaffolds & Missing Asset Coverage (when catalog is loaded)
            if (catalog != null)
            {
                var stations = catalog.Stations;
                var ports = catalog.Ports;
                var packs = catalog.Packs;
                var units = catalog.Units;
                var looks = catalog.Looks;

                if (stations.Count == 0)
                {
                    PushItem(new StudioAuthoringBacklogItem
                    {
                        Id = "wizard:station:initial",
                        Priority = "high",
                        ImpactScore = 80,
                        PillarId = "stations",
                        ActionKind = "open_wizard",
                        WizardDomain = "station",
                        TargetPackId = string.Empty,
                        TargetEntityId = "orbital_hub",
                        EstimatedMinutes = 10,
                        Title = "Scaffold starter station hub",
                        Rationale = "No stations are authored in the catalog yet.",
                    });
                }

                if (ports.Count == 0)
                {
                    PushItem(new StudioAuthoringBacklogItem
                    {
                        Id = "wizard:corridor:initial",
                        Priority = "high",
                        ImpactScore = 78,
                        PillarId = "corridor",
                        ActionKind = "open_wizard",
                        WizardDomain = "corridor",
                        TargetPackId = string.Empty,
                        TargetEntityId = "belt_trade_spur",
                        EstimatedMinutes = 10,
                        Title = "Scaffold Solar Corridor trade lane",
                        Rationale = "No orbital ports or trade lanes are authored yet.",
                    });
                }
                else
                {
                    var sortedPorts = new List<StudioPortEntry>(ports);
                    sortedPorts.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                    int unstaffedAdded = 0;
                    for (int i = 0; i < sortedPorts.Count; i++)
                    {
                        var p = sortedPorts[i];
                        if (p.Vendors.Count > 0) continue;
                        if (unstaffedAdded >= 3) break;
                        unstaffedAdded++;
                        PushItem(new StudioAuthoringBacklogItem
                        {
                            Id = "wizard:storefront:" + p.Id,
                            Priority = "medium",
                            ImpactScore = 62,
                            PillarId = "corridor",
                            ActionKind = "open_wizard",
                            WizardDomain = "storefront",
                            TargetPackId = string.Empty,
                            TargetEntityId = p.Id,
                            EstimatedMinutes = 6,
                            Title = "Add storefront bundle at " + p.Id,
                            Rationale = $"Port '{p.Id}' has 0 active trade vendors.",
                        });
                    }
                }

                bool hasQuestPack = false;
                bool hasArenaPack = false;
                bool hasEncounterPack = false;
                for (int i = 0; i < packs.Count; i++)
                {
                    var pk = packs[i];
                    string rp = (pk.RepoPath ?? string.Empty).Replace('\\', '/').ToLowerInvariant();
                    string pid = (pk.Id ?? string.Empty).ToLowerInvariant();
                    if (string.Equals(pk.Family, "quests", StringComparison.Ordinal) ||
                        rp.StartsWith("quests/", StringComparison.Ordinal) ||
                        pid.Contains("quest"))
                        hasQuestPack = true;
                    if (string.Equals(pk.Kind, "arena", StringComparison.Ordinal) ||
                        rp.StartsWith("arenas/", StringComparison.Ordinal))
                        hasArenaPack = true;
                    if (rp.StartsWith("field/", StringComparison.Ordinal) || rp.Contains("raiders"))
                        hasEncounterPack = true;
                }

                if (!hasQuestPack)
                {
                    PushItem(new StudioAuthoringBacklogItem
                    {
                        Id = "wizard:quest:initial",
                        Priority = "medium",
                        ImpactScore = 60,
                        PillarId = "cast",
                        ActionKind = "open_wizard",
                        WizardDomain = "quest",
                        TargetPackId = string.Empty,
                        TargetEntityId = "station_onboarding",
                        EstimatedMinutes = 8,
                        Title = "Create starter Quest Pack",
                        Rationale = "No quest packs exist in the catalog yet.",
                    });
                }

                if (!hasArenaPack)
                {
                    PushItem(new StudioAuthoringBacklogItem
                    {
                        Id = "wizard:arena:initial",
                        Priority = "low",
                        ImpactScore = 46,
                        PillarId = "units",
                        ActionKind = "open_wizard",
                        WizardDomain = "arena",
                        TargetPackId = string.Empty,
                        TargetEntityId = "crossroads_skirmish",
                        EstimatedMinutes = 8,
                        Title = "Create Tactical Arena map",
                        Rationale = "No tactical arena packs exist in the catalog yet.",
                    });
                }

                if (!hasEncounterPack)
                {
                    PushItem(new StudioAuthoringBacklogItem
                    {
                        Id = "wizard:encounter:initial",
                        Priority = "low",
                        ImpactScore = 44,
                        PillarId = "units",
                        ActionKind = "open_wizard",
                        WizardDomain = "encounter",
                        TargetPackId = string.Empty,
                        TargetEntityId = "frontier_skirmish",
                        EstimatedMinutes = 8,
                        Title = "Create Frontier Raider encounter table",
                        Rationale = "No frontier raider encounter packs exist in the catalog yet.",
                    });
                }

                // Missing canonical fleet roster roles -> Unit Wizard
                var fleetCoverage = TacSimFleetBalanceModel.AuditRosterCoverage(
                    TacSimFleetBalanceModel.BuildReport(units, null));
                for (int i = 0; i < fleetCoverage.Roles.Count; i++)
                {
                    var role = fleetCoverage.Roles[i];
                    if (role.Covered) continue;
                    PushItem(new StudioAuthoringBacklogItem
                    {
                        Id = "wizard:unit:" + role.RecommendedWizardArchetype,
                        Priority = units.Count == 0 ? "high" : "medium",
                        ImpactScore = units.Count == 0 ? 74 : 58,
                        PillarId = "units",
                        ActionKind = "open_wizard",
                        WizardDomain = "unit",
                        TargetPackId = string.Empty,
                        TargetEntityId = role.RecommendedWizardArchetype,
                        EstimatedMinutes = 7,
                        Title = $"Author {role.Label} ({role.RecommendedWizardArchetype})",
                        Rationale = $"Campaign fleet roster is missing the {role.Label} role.",
                    });
                }

                // Ground units missing pixel Look bindings -> Look Wizard (capped at 4)
                var boundUnitIds = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < looks.Count; i++)
                    for (int j = 0; j < looks[i].Units.Count; j++)
                        boundUnitIds.Add(looks[i].Units[j]);

                var unboundGround = new List<StudioUnitCatalogEntry>();
                for (int i = 0; i < units.Count; i++)
                    if (!units[i].IsShip && !boundUnitIds.Contains(units[i].UnitId))
                        unboundGround.Add(units[i]);
                unboundGround.Sort((a, b) => string.CompareOrdinal(a.UnitId, b.UnitId));

                int lookCap = Math.Min(4, unboundGround.Count);
                for (int i = 0; i < lookCap; i++)
                {
                    var u = unboundGround[i];
                    PushItem(new StudioAuthoringBacklogItem
                    {
                        Id = "wizard:look:" + u.UnitId,
                        Priority = "medium",
                        ImpactScore = 64,
                        PillarId = "units",
                        ActionKind = "open_wizard",
                        WizardDomain = "look",
                        TargetPackId = string.Empty,
                        TargetEntityId = u.UnitId,
                        EstimatedMinutes = 6,
                        Title = "Author pixel Look for " + u.UnitId,
                        Rationale = $"Ground combat unit '{u.UnitId}' has no bound pixel Look.",
                    });
                }

                // Stations with rooms lacking examine detail prose (capped at 3)
                var sortedStations = new List<StudioStationEntry>(stations);
                sortedStations.Sort((a, b) => string.CompareOrdinal(a.PackId, b.PackId));
                int emptyDetailStations = 0;
                for (int i = 0; i < sortedStations.Count; i++)
                {
                    if (emptyDetailStations >= 3) break;
                    var st = sortedStations[i];
                    if (seenIds.Contains("pack:" + st.PackId)) continue;
                    int emptyCount = 0;
                    for (int r = 0; r < st.Rooms.Count; r++)
                        if (st.Rooms[r].Details.Count == 0) emptyCount++;
                    if (emptyCount == 0) continue;
                    emptyDetailStations++;
                    PushItem(new StudioAuthoringBacklogItem
                    {
                        Id = "pack:" + st.PackId,
                        Priority = "low",
                        ImpactScore = 42,
                        PillarId = "stations",
                        ActionKind = "inspect_pack",
                        WizardDomain = string.Empty,
                        TargetPackId = st.PackId,
                        TargetEntityId = string.Empty,
                        EstimatedMinutes = 4,
                        Title = "Enrich room details in " + st.PackId,
                        Rationale = $"{emptyCount} room(s) lack examine detail prose.",
                    });
                }
            }

            items.Sort((a, b) =>
            {
                int cmp = BacklogPriorityRank(a.Priority).CompareTo(BacklogPriorityRank(b.Priority));
                if (cmp != 0) return cmp;
                cmp = b.ImpactScore.CompareTo(a.ImpactScore);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.Id, b.Id);
            });

            var plan = new StudioAuthoringBacklogPlan();
            plan.Items.AddRange(items);
            plan.TotalItems = items.Count;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i];
                if (it.Priority == "critical") plan.CriticalCount++;
                else if (it.Priority == "high") plan.HighCount++;
                else if (it.Priority == "medium") plan.MediumCount++;
                else plan.LowCount++;

                if (it.ActionKind == "open_wizard") plan.WizardLaunchCount++;
                else if (it.ActionKind == "inspect_pack") plan.InspectPackCount++;
                else plan.AutoHealCount++;

                plan.EstimatedTotalMinutes += it.EstimatedMinutes;
            }

            plan.CoverageScore = ClampScore(
                100 - plan.CriticalCount * 20 - plan.HighCount * 10 - plan.MediumCount * 5 - plan.LowCount * 2);
            plan.CoverageGrade = QualityGradeForScore(plan.CoverageScore);
            plan.NextRecommendedActionId = items.Count > 0 ? items[0].Id : string.Empty;
            plan.Summary = items.Count == 0
                ? "Backlog clear (Grade A 100%) — all catalog pillars & workspace gates covered."
                : $"Backlog Grade {plan.CoverageGrade} ({plan.CoverageScore}%) · {items.Count} action(s) ({plan.CriticalCount} critical, {plan.WizardLaunchCount} wizard, {plan.InspectPackCount} inspect) · ~{plan.EstimatedTotalMinutes} min";

            var sb = new StringBuilder();
            sb.Append("## Studio Authoring Backlog Plan\n\n");
            sb.Append($"- **Coverage:** Grade {plan.CoverageGrade} ({plan.CoverageScore}%)\n");
            sb.Append($"- **Actions:** {items.Count} total ({plan.CriticalCount} critical, {plan.HighCount} high, {plan.MediumCount} medium, {plan.LowCount} low)\n");
            sb.Append($"- **Routes:** {plan.AutoHealCount} auto-heal · {plan.InspectPackCount} inspect · {plan.WizardLaunchCount} wizard (~{plan.EstimatedTotalMinutes} min)");
            if (items.Count > 0)
            {
                sb.Append("\n\n| Priority | Action | Target | Est. | Rationale |\n");
                sb.Append("| :---: | :--- | :--- | :---: | :--- |");
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    string target = it.ActionKind == "open_wizard"
                        ? $"wizard:{it.WizardDomain}{(!string.IsNullOrEmpty(it.TargetEntityId) ? $" ({it.TargetEntityId})" : string.Empty)}"
                        : (it.ActionKind == "inspect_pack" ? $"`{it.TargetPackId}`" : "workspace");
                    sb.Append($"\n| {it.Priority} | {(it.Title ?? string.Empty).Replace("|", "/")} | {target.Replace("|", "/")} | {it.EstimatedMinutes}m | {(it.Rationale ?? string.Empty).Replace("|", "/")} |");
                }
            }
            plan.MarkdownPlan = sb.ToString();
            return plan;
        }

        // =========================================================================
        // 12-Domain Catalog Coverage & Next-Wizard Gap Matrix (PR 262 / Engine #144)
        // =========================================================================

        private static readonly (string domain, string label, int targetMin)[] DomainCoverageSpecs = new[]
        {
            ("station", "Stations & Hubs", 2),
            ("corridor", "Solar Corridor & Ports", 2),
            ("cast", "Station Cast Packs", 2),
            ("storefront", "Storefront Vendors", 2),
            ("quest", "Quest Packs", 1),
            ("unit", "Ships & Combat Units", 4),
            ("look", "Unit Pixel Looks", 2),
            ("component", "Components & Industry", 2),
            ("mind", "Mind Doctrine Triads", 3),
            ("region", "Region Biomes", 1),
            ("arena", "Tactical Arenas", 1),
            ("encounter", "Frontier Encounters", 1),
        };

        private static int RoundIntAwayHealth(double val)
        {
            return val >= 0.0 ? (int)Math.Floor(val + 0.5) : -(int)Math.Floor(-val + 0.5);
        }

        private static bool DocHasEntryKindHealth(JsonNode doc, string targetKind)
        {
            if (doc == null || !doc.IsObject || !doc["entries"].IsObject) return false;
            foreach (var kv in doc["entries"].AsObject())
            {
                if (kv.Value != null && kv.Value.IsObject &&
                    string.Equals(kv.Value.Str("kind", string.Empty), targetKind, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public static StudioCatalogDomainCoverageReport AuditCatalogDomainCoverage(
            ContentStudioCatalog catalog,
            ContentWorkspaceChangeSet workspace)
        {
            var existingCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var stagedCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < DomainCoverageSpecs.Length; i++)
            {
                existingCounts[DomainCoverageSpecs[i].domain] = 0;
                stagedCounts[DomainCoverageSpecs[i].domain] = 0;
            }

            var catalogPackIds = new HashSet<string>(StringComparer.Ordinal);
            var existingStationIds = new HashSet<string>(StringComparer.Ordinal);

            if (catalog != null)
            {
                existingCounts["station"] = catalog.Stations.Count;
                for (int i = 0; i < catalog.Stations.Count; i++)
                    existingStationIds.Add(catalog.Stations[i].PackId);
                existingCounts["corridor"] = catalog.Ports.Count;
                int vendorSum = 0;
                for (int i = 0; i < catalog.Ports.Count; i++)
                    vendorSum += catalog.Ports[i].Vendors.Count;
                existingCounts["storefront"] = vendorSum;
                existingCounts["unit"] = catalog.Units.Count;
                existingCounts["look"] = catalog.Looks.Count;

                int castPackCount = 0;
                for (int i = 0; i < catalog.Packs.Count; i++)
                {
                    var pk = catalog.Packs[i];
                    catalogPackIds.Add(pk.Id);
                    string rp = (pk.RepoPath ?? string.Empty).Replace('\\', '/').Trim().ToLowerInvariant();
                    string pid = (pk.Id ?? string.Empty).Trim().ToLowerInvariant();
                    string fam = (pk.Family ?? string.Empty).Trim().ToLowerInvariant();
                    string kind = (pk.Kind ?? string.Empty).Trim().ToLowerInvariant();

                    if (fam == "cast" || rp.StartsWith("cast/", StringComparison.Ordinal) || pid.StartsWith("tacsim.cast.", StringComparison.Ordinal))
                        castPackCount++;
                    if (fam == "quests" || rp.StartsWith("quests/", StringComparison.Ordinal) || pid.Contains("quest"))
                        existingCounts["quest"]++;
                    if (fam == "component" || fam == "components" ||
                        rp.StartsWith("weapons/", StringComparison.Ordinal) ||
                        rp.StartsWith("sensors/", StringComparison.Ordinal) ||
                        rp.StartsWith("industry/", StringComparison.Ordinal) ||
                        rp.StartsWith("space/", StringComparison.Ordinal) ||
                        rp.StartsWith("components/", StringComparison.Ordinal))
                        existingCounts["component"]++;
                    if ((rp.StartsWith("minds/", StringComparison.Ordinal) && rp.EndsWith(".manifest.json", StringComparison.Ordinal)) ||
                        (pid.StartsWith("tacsim.mind.", StringComparison.Ordinal) && !pid.EndsWith(".envelope", StringComparison.Ordinal) && !pid.EndsWith(".script", StringComparison.Ordinal)))
                        existingCounts["mind"]++;
                    if (kind == "atlas_region" || rp.StartsWith("atlas/region.", StringComparison.Ordinal) || pid.StartsWith("region.", StringComparison.Ordinal))
                        existingCounts["region"]++;
                    if (kind == "arena" || rp.StartsWith("arenas/", StringComparison.Ordinal) || pid.StartsWith("tacsim.arena.", StringComparison.Ordinal))
                        existingCounts["arena"]++;
                    if (rp.StartsWith("field/", StringComparison.Ordinal) || rp.Contains("raiders") || pid.StartsWith("tacsim.field.", StringComparison.Ordinal))
                        existingCounts["encounter"]++;
                }

                if (castPackCount == 0 && catalog.Npcs.Count > 0)
                {
                    var npcPacks = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < catalog.Npcs.Count; i++)
                        if (!string.IsNullOrEmpty(catalog.Npcs[i].PackId)) npcPacks.Add(catalog.Npcs[i].PackId);
                    castPackCount = npcPacks.Count;
                }
                existingCounts["cast"] = castPackCount;
            }

            if (workspace != null)
            {
                var staged = workspace.GetAllFiles();
                for (int i = 0; i < staged.Count; i++)
                {
                    var sf = staged[i];
                    if (sf == null) continue;
                    if (catalogPackIds.Contains(sf.Id) || existingStationIds.Contains(sf.Id)) continue;
                    string rp = (sf.RepoPath ?? string.Empty).Replace('\\', '/').Trim().ToLowerInvariant();
                    string sid = (sf.Id ?? string.Empty).Trim().ToLowerInvariant();

                    if (rp.StartsWith("atlas/neighborhood.", StringComparison.Ordinal) || sid.StartsWith("neighborhood.", StringComparison.Ordinal))
                        stagedCounts["station"]++;
                    else if (rp.StartsWith("atlas/region.", StringComparison.Ordinal) || sid.StartsWith("region.", StringComparison.Ordinal))
                        stagedCounts["region"]++;
                    else if (rp.StartsWith("lane/", StringComparison.Ordinal) || sid.StartsWith("tacsim.lane.", StringComparison.Ordinal))
                        stagedCounts["corridor"]++;
                    else if (rp.StartsWith("cast/", StringComparison.Ordinal) || sid.StartsWith("tacsim.cast.", StringComparison.Ordinal))
                        stagedCounts["cast"]++;
                    else if (rp.Contains("storefront") || sid.Contains("storefront"))
                        stagedCounts["storefront"]++;
                    else if (rp.StartsWith("quests/", StringComparison.Ordinal) || sid.Contains("quest"))
                        stagedCounts["quest"]++;
                    else if (rp.StartsWith("looks/", StringComparison.Ordinal) || sid.StartsWith("tacsim.look.", StringComparison.Ordinal))
                        stagedCounts["look"]++;
                    else if (rp.StartsWith("units/", StringComparison.Ordinal) || DocHasEntryKindHealth(sf.CurrentDoc, "unit"))
                        stagedCounts["unit"]++;
                    else if ((rp.StartsWith("minds/", StringComparison.Ordinal) && rp.EndsWith(".manifest.json", StringComparison.Ordinal)) ||
                             (sid.StartsWith("tacsim.mind.", StringComparison.Ordinal) && !sid.EndsWith(".envelope", StringComparison.Ordinal) && !sid.EndsWith(".script", StringComparison.Ordinal)))
                        stagedCounts["mind"]++;
                    else if (rp.StartsWith("arenas/", StringComparison.Ordinal) || sid.StartsWith("tacsim.arena.", StringComparison.Ordinal))
                        stagedCounts["arena"]++;
                    else if (rp.StartsWith("field/", StringComparison.Ordinal) || rp.Contains("raiders") || sid.StartsWith("tacsim.field.", StringComparison.Ordinal))
                        stagedCounts["encounter"]++;
                    else if (rp.StartsWith("weapons/", StringComparison.Ordinal) ||
                             rp.StartsWith("sensors/", StringComparison.Ordinal) ||
                             rp.StartsWith("industry/", StringComparison.Ordinal) ||
                             rp.StartsWith("space/", StringComparison.Ordinal) ||
                             rp.StartsWith("components/", StringComparison.Ordinal))
                        stagedCounts["component"]++;
                }
            }

            var rep = new StudioCatalogDomainCoverageReport
            {
                TotalDomains = DomainCoverageSpecs.Length,
            };
            int coveredCount = 0;
            int thinCount = 0;
            int missingCount = 0;
            int scoreSum = 0;
            string firstMissing = string.Empty;
            string firstThin = string.Empty;

            for (int i = 0; i < DomainCoverageSpecs.Length; i++)
            {
                var spec = DomainCoverageSpecs[i];
                bool offered = !TacSimContentWizardModel.UnofferedWizards.ContainsKey(spec.domain);
                int ex = existingCounts[spec.domain];
                int st = stagedCounts[spec.domain];
                int tot = ex + st;
                string status = tot >= spec.targetMin ? "covered" : tot > 0 ? "thin" : "missing";
                int dScore = status == "covered"
                    ? 100
                    : status == "thin"
                        ? RoundIntAwayHealth((tot * 100.0) / spec.targetMin)
                        : 0;
                string nextAction = status == "covered"
                    ? $"Covered ({tot}/{spec.targetMin})"
                    : !offered
                        ? $"Edit the shipped pack ({tot}/{spec.targetMin})"
                    : status == "thin"
                        ? $"Expand via {spec.domain} wizard ({tot}/{spec.targetMin})"
                        : $"Create via {spec.domain} wizard (0/{spec.targetMin})";

                if (status == "covered") coveredCount++;
                else if (status == "thin")
                {
                    thinCount++;
                    if (offered && string.IsNullOrEmpty(firstThin)) firstThin = spec.domain;
                }
                else
                {
                    missingCount++;
                    if (offered && string.IsNullOrEmpty(firstMissing)) firstMissing = spec.domain;
                }
                scoreSum += dScore;

                rep.Rows.Add(new StudioCatalogDomainCoverageRow
                {
                    Domain = spec.domain,
                    Label = spec.label,
                    ExistingCount = ex,
                    StagedCount = st,
                    TotalCount = tot,
                    TargetMin = spec.targetMin,
                    Status = status,
                    DomainScore = dScore,
                    NextAction = nextAction,
                });
            }

            rep.CoveredDomainCount = coveredCount;
            rep.ThinDomainCount = thinCount;
            rep.MissingDomainCount = missingCount;
            rep.CoverageScore = RoundIntAwayHealth((double)scoreSum / DomainCoverageSpecs.Length);
            rep.CoverageGrade = QualityGradeForScore(rep.CoverageScore);
            rep.RecommendedNextWizardDomain = !string.IsNullOrEmpty(firstMissing) ? firstMissing : firstThin;
            string nextSuffix = !string.IsNullOrEmpty(rep.RecommendedNextWizardDomain)
                ? $" · Next: {rep.RecommendedNextWizardDomain} wizard"
                : " · All 12 covered";
            rep.Summary = $"12-Domain Coverage Grade {rep.CoverageGrade} ({rep.CoverageScore}%) · {coveredCount}/{rep.TotalDomains} covered · {thinCount} thin · {missingCount} missing{nextSuffix}";

            var sb = new StringBuilder();
            sb.Append("## 12-Domain Content Studio Catalog Coverage Matrix\n\n");
            sb.Append($"- **Score:** Grade {rep.CoverageGrade} ({rep.CoverageScore}%) — {coveredCount}/{rep.TotalDomains} covered, {thinCount} thin, {missingCount} missing\n");
            sb.Append($"- **Recommended Next Wizard:** {(!string.IsNullOrEmpty(rep.RecommendedNextWizardDomain) ? $"`{rep.RecommendedNextWizardDomain}`" : "None (all 12 domains covered)")}\n\n");
            sb.Append("| Domain | Wizard | Existing | Staged | Target | Status | Score |\n");
            sb.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: |");
            for (int i = 0; i < rep.Rows.Count; i++)
            {
                var r = rep.Rows[i];
                sb.Append($"\n| {r.Label} | `{r.Domain}` | {r.ExistingCount} | +{r.StagedCount} | {r.TargetMin} | {r.Status} | {r.DomainScore}% |");
            }
            rep.MarkdownMatrix = sb.ToString();
            return rep;
        }
    }

    public sealed class StudioLiveHotspot
    {
        public string PackId = string.Empty;
        public string Domain = "catalog";
        public string PillarId = "workspace";
        public int CatalogErrorCount;
        public int CatalogWarningCount;
        public int DriftCount;
        public int StagedErrorCount;
        public int StagedWarningCount;
        public int StagedScore = 100;
        public bool Regressed;
        public int ScoreDelta;
        public int CrossPackBreakCount;
        public int AutoFixableCount;
        public string RecommendedAction = "inspect_pack";
        public int UrgencyScore;
        public string SeverityTier = "low";
        public string TopMessage = string.Empty;
    }

    public sealed class StudioLiveCommandCenterReport
    {
        public StudioReleaseScorecard Scorecard = new StudioReleaseScorecard();
        public StudioWorkspaceQualityRollupReport WorkspaceRollup = new StudioWorkspaceQualityRollupReport();
        public TacSimWorkspaceQualityRollupModel.StudioWorkspaceQualityDeltaReport WorkspaceDelta =
            new TacSimWorkspaceQualityRollupModel.StudioWorkspaceQualityDeltaReport();
        public TacSimStagedCatalogOverlayModel.StudioWorkspaceCrossPackAuditReport CrossPackAudit =
            new TacSimStagedCatalogOverlayModel.StudioWorkspaceCrossPackAuditReport();
        public readonly List<StudioLiveHotspot> LiveHotspots = new List<StudioLiveHotspot>();
        public int StagedPackCount;
        public int AuditedStagedCount;
        public int RegressedPackCount;
        public int ImprovedPackCount;
        public int CrossPackBrokenCount;
        public int AutoFixableTotal;
        public int BlockerCount;
        public int LiveReadinessScore = 100;
        public string LiveGrade = "A";
        public string ReleaseVerdict = "ship_ready";
        public bool OneClickFixAvailable;
        public string OneClickFixSummary = string.Empty;
        public string MarkdownReport = string.Empty;
    }

    public sealed class StudioLiveOneClickFixResult
    {
        public bool Applied;
        public int HealedDomainFilesCount;
        public int HealedDomainActions;
        public int SyncedCrossPackFilesCount;
        public int SyncedCrossPackLinks;
        public readonly List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate> UpdatedDocs =
            new List<TacSimPrReadinessModel.StudioWorkspaceDocUpdate>();
        public int BeforeScore = 100;
        public int AfterScore = 100;
        public string BeforeGrade = "A";
        public string AfterGrade = "A";
        public string BeforeVerdict = "ship_ready";
        public string AfterVerdict = "ship_ready";
        public StudioLiveCommandCenterReport BeforeReport;
        public StudioLiveCommandCenterReport AfterReport;
        public string Summary = string.Empty;
    }

    public sealed class StudioPackTriageItem
    {
        public string PackId = string.Empty;
        public string PillarId = "workspace";
        public int ErrorCount;
        public int WarningCount;
        public int DriftCount;
        public int IssueCount;
        public int UrgencyScore;
        public string SeverityTier = "low";
        public string TopMessage = string.Empty;
    }

    public sealed class StudioReleaseScorecard
    {
        public StudioExecutiveDashboardReport Dashboard = new StudioExecutiveDashboardReport();
        public readonly List<StudioPackTriageItem> Hotspots = new List<StudioPackTriageItem>();
        public int BlockerPackCount;
        public int TotalTrackedIssues;
        public string ReleaseGateStatus = "ship_ready";
        public int EstimatedTriageMinutes;
        public string MarkdownSummary = string.Empty;
    }

    public sealed class StudioAuthoringBacklogItem
    {
        public string Id = string.Empty;
        public string Priority = "low";
        public int ImpactScore;
        public string PillarId = "workspace";
        public string ActionKind = "inspect_pack";
        public string WizardDomain = string.Empty;
        public string TargetPackId = string.Empty;
        public string TargetEntityId = string.Empty;
        public int EstimatedMinutes;
        public string Title = string.Empty;
        public string Rationale = string.Empty;
    }

    public sealed class StudioAuthoringBacklogPlan
    {
        public int TotalItems;
        public int CriticalCount;
        public int HighCount;
        public int MediumCount;
        public int LowCount;
        public int WizardLaunchCount;
        public int InspectPackCount;
        public int AutoHealCount;
        public int EstimatedTotalMinutes;
        public int CoverageScore = 100;
        public string CoverageGrade = "A";
        public string NextRecommendedActionId = string.Empty;
        public readonly List<StudioAuthoringBacklogItem> Items = new List<StudioAuthoringBacklogItem>();
        public string Summary = string.Empty;
        public string MarkdownPlan = string.Empty;
    }

    public sealed class StudioCatalogDomainCoverageRow
    {
        public string Domain = string.Empty;
        public string Label = string.Empty;
        public int ExistingCount;
        public int StagedCount;
        public int TotalCount;
        public int TargetMin;
        public string Status = "missing";
        public int DomainScore;
        public string NextAction = string.Empty;
    }

    public sealed class StudioCatalogDomainCoverageReport
    {
        public int TotalDomains = 12;
        public int CoveredDomainCount;
        public int ThinDomainCount;
        public int MissingDomainCount;
        public int CoverageScore;
        public string CoverageGrade = "F";
        public string RecommendedNextWizardDomain = string.Empty;
        public readonly List<StudioCatalogDomainCoverageRow> Rows = new List<StudioCatalogDomainCoverageRow>();
        public string Summary = string.Empty;
        public string MarkdownMatrix = string.Empty;
    }
}
