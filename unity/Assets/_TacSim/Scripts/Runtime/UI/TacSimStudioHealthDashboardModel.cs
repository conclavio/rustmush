// Unity Content Studio Executive Health Dashboard aggregating live scores
// across Stations, Cast & Quests, Fleet Units & Looks, Components & Economy,
// Solar Corridor, and Workspace PR Readiness — parity with
// web/src/lib/content/studio-health-dashboard.ts (PR 50).
using System;
using System.Collections.Generic;
using System.Text;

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
}
