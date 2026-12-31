using System.Text;
using System.Text.RegularExpressions;
using TacSimShot.Audit;
using TacSimShot.Catalog;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Session;

namespace TacSimShot.Export;

public sealed record FlowNode(
    string NodeId,
    string Label,
    string Kind,
    int FirstSequence,
    List<int> Sequences,
    int VisitCount,
    int ModalDepth,
    string? ActiveScreen,
    string? RoomId,
    string? TriageStatus,
    bool IsEntry,
    bool IsDeadEnd);

public sealed record FlowEdge(
    string FromNodeId,
    string ToNodeId,
    string TriggerLabel,
    int Count,
    List<int> SampleSequences);

public sealed record FlowDiagnostic(
    string RuleId,
    AuditSeverity Severity,
    string Title,
    string Detail,
    List<int> AffectedSequences);

public sealed record NavigationFlowGraph(
    string SessionName,
    string GeneratedAtUtc,
    int TotalShots,
    int NodeCount,
    int EdgeCount,
    int MaxModalChainDepth,
    int DeadEndCount,
    List<string> UncapturedCatalogScreens,
    List<FlowNode> Nodes,
    List<FlowEdge> Edges,
    List<FlowDiagnostic> Diagnostics);

/// <summary>
/// Auto-infers a directed screen navigation flow graph from ordered captures using each shot's
/// <c>roomId</c>, <c>location</c>, <c>activeScreen</c>, <c>openModals</c>, and <c>activeTabs</c>.
/// Surfaces deep modal chains (≥ 4 hops), dead-ends, and uncaptured catalog screens, and exports
/// clean Mermaid flowcharts.
/// </summary>
public static partial class NavigationFlowAnalyzer
{
    public static NavigationFlowGraph Analyze(
        string sessionName,
        string sessionDir,
        IReadOnlyList<SessionShotEntry> shots,
        string? repoRootPath = null,
        bool preserveInputOrder = false)
    {
        var ordered = preserveInputOrder
            ? shots.Where(s => !s.IsVideo).ToList()
            : shots.Where(s => !s.IsVideo).OrderBy(s => s.Sequence).ToList();
        var nodeOrder = new List<string>();
        var nodeAcc = new Dictionary<string, NodeAcc>(StringComparer.OrdinalIgnoreCase);
        var edgeAcc = new Dictionary<(string From, string To, string Trigger), EdgeAcc>(new EdgeKeyComparer());
        var diagnostics = new List<FlowDiagnostic>();

        string? prevNodeId = null;
        SessionShotEntry? prevShot = null;
        var activeModalChainNodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int maxModalChain = 0;
        var deepChainSeqs = new List<int>();
        var visitedScreens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clientCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < ordered.Count; i++)
        {
            var shot = ordered[i];
            if (!string.IsNullOrWhiteSpace(shot.ActiveScreen))
                visitedScreens.Add(shot.ActiveScreen.Trim());

            string client = InferClientFromShot(shot);
            clientCounts[client] = clientCounts.GetValueOrDefault(client) + 1;

            var openModals = shot.OpenModals ?? [];
            var (nodeId, label, kind) = DeriveNodeIdentity(shot);
            bool hasModal = openModals.Count > 0;
            int currentModalDepth;

            if (hasModal)
            {
                activeModalChainNodes.Add(nodeId);
                currentModalDepth = Math.Max(activeModalChainNodes.Count, openModals.Count);
            }
            else
            {
                activeModalChainNodes.Clear();
                currentModalDepth = 0;
            }

            if (currentModalDepth > maxModalChain)
                maxModalChain = currentModalDepth;
            if (currentModalDepth >= 4)
                deepChainSeqs.Add(shot.Sequence);

            if (!nodeAcc.TryGetValue(nodeId, out var acc))
            {
                acc = new NodeAcc
                {
                    NodeId = nodeId,
                    Label = label,
                    Kind = kind,
                    FirstSequence = shot.Sequence,
                    ActiveScreen = shot.ActiveScreen,
                    RoomId = shot.RoomId,
                    TriageStatus = shot.TriageStatus,
                    IsEntry = i == 0
                };
                nodeAcc[nodeId] = acc;
                nodeOrder.Add(nodeId);
            }
            acc.Sequences.Add(shot.Sequence);
            acc.VisitCount++;
            acc.ModalDepth = Math.Max(acc.ModalDepth, currentModalDepth);
            if (!string.IsNullOrWhiteSpace(shot.TriageStatus))
                acc.TriageStatus = shot.TriageStatus;

            if (prevNodeId != null && prevShot != null && !string.Equals(prevNodeId, nodeId, StringComparison.OrdinalIgnoreCase))
            {
                string trigger = DescribeTransitionTrigger(prevShot, shot);
                var eKey = (prevNodeId, nodeId, trigger);
                if (!edgeAcc.TryGetValue(eKey, out var ea))
                {
                    ea = new EdgeAcc { From = prevNodeId, To = nodeId, Trigger = trigger };
                    edgeAcc[eKey] = ea;
                }
                ea.Count++;
                if (ea.SampleSequences.Count < 8)
                    ea.SampleSequences.Add(shot.Sequence);
            }

            prevNodeId = nodeId;
            prevShot = shot;
        }

        var outgoingCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in edgeAcc.Values)
            outgoingCounts[e.From] = outgoingCounts.GetValueOrDefault(e.From) + 1;

        var nodes = new List<FlowNode>();
        int deadEnds = 0;
        for (int i = 0; i < nodeOrder.Count; i++)
        {
            var a = nodeAcc[nodeOrder[i]];
            bool hasOut = outgoingCounts.GetValueOrDefault(a.NodeId) > 0;
            bool isDeadEnd = nodeOrder.Count > 1 && !hasOut && a.Kind == "modal";
            if (isDeadEnd) deadEnds++;

            nodes.Add(new FlowNode(
                NodeId: a.NodeId,
                Label: a.Label,
                Kind: a.Kind,
                FirstSequence: a.FirstSequence,
                Sequences: a.Sequences,
                VisitCount: a.VisitCount,
                ModalDepth: a.ModalDepth,
                ActiveScreen: a.ActiveScreen,
                RoomId: a.RoomId,
                TriageStatus: a.TriageStatus,
                IsEntry: a.IsEntry,
                IsDeadEnd: isDeadEnd));
        }

        var edges = edgeAcc.Values
            .OrderBy(e => e.SampleSequences.FirstOrDefault())
            .Select(e => new FlowEdge(e.From, e.To, e.Trigger, e.Count, e.SampleSequences))
            .ToList();

        if (maxModalChain >= 4)
        {
            diagnostics.Add(new FlowDiagnostic(
                "DeepModalChain",
                AuditSeverity.Warning,
                $"Deep modal navigation chain ({maxModalChain} consecutive hops)",
                $"Player traversed {maxModalChain} consecutive modal/tab hops without returning to gameplay. Flatten hierarchy or surface direct shortcuts.",
                deepChainSeqs.Distinct().ToList()));
        }

        if (deadEnds > 0)
        {
            var deadNodes = nodes.Where(n => n.IsDeadEnd).ToList();
            diagnostics.Add(new FlowDiagnostic(
                "DeadEndScreen",
                AuditSeverity.Info,
                $"{deadEnds} dead-end modal/screen node(s) with no outgoing transition",
                $"Nodes with no recorded exit: {string.Join(", ", deadNodes.Take(6).Select(n => n.Label))}.",
                deadNodes.Select(n => n.FirstSequence).ToList()));
        }

        var uncapturedCatalog = new List<string>();
        string? repoRoot = ScreenCatalog.FindRepoRoot(repoRootPath);
        if (repoRoot != null && visitedScreens.Count > 0)
        {
            try
            {
                var cat = ScreenCatalog.Load(repoRoot);
                string primaryClient = clientCounts.OrderByDescending(kv => kv.Value).FirstOrDefault().Key ?? "unity";
                foreach (var entry in cat.ForClient(primaryClient))
                {
                    if (!visitedScreens.Contains(entry.Id))
                        uncapturedCatalog.Add(entry.Id);
                }
                if (uncapturedCatalog.Count > 0)
                {
                    diagnostics.Add(new FlowDiagnostic(
                        "UncapturedCatalogScreens",
                        AuditSeverity.Info,
                        $"{uncapturedCatalog.Count} {primaryClient} catalog screen(s) not visited in flow",
                        $"Unvisited IDs: {string.Join(", ", uncapturedCatalog.Take(10))}{(uncapturedCatalog.Count > 10 ? $" (+{uncapturedCatalog.Count - 10} more)" : "")}",
                        new List<int>()));
                }
            }
            catch { }
        }

        return new NavigationFlowGraph(
            SessionName: sessionName,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            TotalShots: ordered.Count,
            NodeCount: nodes.Count,
            EdgeCount: edges.Count,
            MaxModalChainDepth: maxModalChain,
            DeadEndCount: deadEnds,
            UncapturedCatalogScreens: uncapturedCatalog,
            Nodes: nodes,
            Edges: edges,
            Diagnostics: diagnostics);
    }

    /// <summary>Exports the navigation graph as a valid Mermaid flowchart with quoted labels.</summary>
    public static string ToMermaidFlowchart(NavigationFlowGraph graph, bool topDown = false)
    {
        var sb = new StringBuilder();
        sb.AppendLine(topDown ? "flowchart TD" : "flowchart LR");

        var idMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < graph.Nodes.Count; i++)
        {
            var n = graph.Nodes[i];
            string mid = $"N{i + 1}";
            idMap[n.NodeId] = mid;
            string safeLabel = SanitizeMermaidLabel($"{n.Label} (#{n.FirstSequence:D3})");
            string shape = n.Kind == "modal"
                ? $"{mid}(\"{safeLabel}\")"
                : $"{mid}[\"{safeLabel}\"]";
            sb.AppendLine($"  {shape}");
        }

        foreach (var e in graph.Edges)
        {
            if (!idMap.TryGetValue(e.FromNodeId, out string? fromId) ||
                !idMap.TryGetValue(e.ToNodeId, out string? toId))
                continue;
            string trig = SanitizeMermaidLabel(e.Count > 1 ? $"{e.TriggerLabel} ×{e.Count}" : e.TriggerLabel);
            sb.AppendLine($"  {fromId} -->|\"{trig}\"| {toId}");
        }

        // Visual styling classes for entry, modal, and dead-end nodes
        var modalIds = graph.Nodes.Where(n => n.Kind == "modal").Select(n => idMap[n.NodeId]).ToList();
        var deadIds = graph.Nodes.Where(n => n.IsDeadEnd).Select(n => idMap[n.NodeId]).ToList();
        if (modalIds.Count > 0)
        {
            sb.AppendLine("  classDef modal fill:#1b2c4a,stroke:#4ea8ff,color:#e8effa;");
            sb.AppendLine($"  class {string.Join(",", modalIds)} modal;");
        }
        if (deadIds.Count > 0)
        {
            sb.AppendLine("  classDef deadend fill:#3a2028,stroke:#f26464,color:#ffe6ea;");
            sb.AppendLine($"  class {string.Join(",", deadIds)} deadend;");
        }

        return sb.ToString();
    }

    private static (string NodeId, string Label, string Kind) DeriveNodeIdentity(SessionShotEntry shot)
    {
        var openModals = shot.OpenModals ?? [];
        var activeTabs = shot.ActiveTabs;
        if (openModals.Count > 0)
        {
            string primaryModal = openModals[^1];
            string? tab = activeTabs != null && activeTabs.TryGetValue(primaryModal, out string? t) && !string.IsNullOrWhiteSpace(t) ? t : null;
            string id = tab != null ? $"modal:{primaryModal}:{tab}" : $"modal:{primaryModal}";
            string label = tab != null ? $"{primaryModal} [{tab}]" : primaryModal;
            return (NormalizeNodeId(id), Truncate(label, 42), "modal");
        }

        if (!string.IsNullOrWhiteSpace(shot.ActiveScreen))
        {
            string scr = shot.ActiveScreen.Trim();
            string id = !string.IsNullOrWhiteSpace(shot.RoomId)
                ? $"screen:{scr}:{shot.RoomId.Trim()}"
                : $"screen:{scr}";
            string label = !string.IsNullOrWhiteSpace(shot.Location) && !shot.Location.Equals(scr, StringComparison.OrdinalIgnoreCase)
                ? $"{shot.Location} ({scr})"
                : scr;
            return (NormalizeNodeId(id), Truncate(label, 42), "screen");
        }

        if (!string.IsNullOrWhiteSpace(shot.RoomId))
        {
            string loc = !string.IsNullOrWhiteSpace(shot.Location) ? shot.Location! : shot.RoomId!;
            return (NormalizeNodeId($"room:{shot.RoomId}"), Truncate(loc, 42), "location");
        }

        string fallback = !string.IsNullOrWhiteSpace(shot.Location) ? shot.Location! : (shot.InferredTitle ?? shot.FileName);
        return (NormalizeNodeId($"loc:{fallback}"), Truncate(fallback, 42), "location");
    }

    private static string DescribeTransitionTrigger(SessionShotEntry prev, SessionShotEntry next)
    {
        var prevModals = prev.OpenModals ?? [];
        var nextModals = next.OpenModals ?? [];
        var addedModals = nextModals.Except(prevModals, StringComparer.OrdinalIgnoreCase).ToList();
        if (addedModals.Count > 0) return $"Open {addedModals[0]}";

        var removedModals = prevModals.Except(nextModals, StringComparer.OrdinalIgnoreCase).ToList();
        if (removedModals.Count > 0) return $"Close {removedModals[0]}";

        var prevTabs = prev.ActiveTabs;
        var nextTabs = next.ActiveTabs;
        if (nextTabs != null)
        {
            foreach (var kv in nextTabs)
            {
                if (prevTabs == null || !prevTabs.TryGetValue(kv.Key, out string? oldTab) || !string.Equals(oldTab, kv.Value, StringComparison.OrdinalIgnoreCase))
                    return $"Tab {kv.Value}";
            }
        }

        if (!string.Equals(prev.RoomId, next.RoomId, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(next.Location))
            return $"Move → {Truncate(next.Location!, 22)}";

        if (!string.Equals(prev.ActiveScreen, next.ActiveScreen, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(next.ActiveScreen))
            return $"Go {Truncate(next.ActiveScreen!, 22)}";

        return "Next";
    }

    private static string InferClientFromShot(SessionShotEntry shot)
    {
        string? detected = ShotComparisonEngine.TryDetectClientKind(shot);
        if (!string.IsNullOrEmpty(detected)) return detected;

        var tags = shot.Tags ?? [];
        if (tags.Any(t => t.Equals("web", StringComparison.OrdinalIgnoreCase) || t.Equals("edge", StringComparison.OrdinalIgnoreCase) || t.Equals("edge-web", StringComparison.OrdinalIgnoreCase) || t.Equals("catalog-web", StringComparison.OrdinalIgnoreCase)))
            return "web";
        if (tags.Any(t => t.Equals("terminal", StringComparison.OrdinalIgnoreCase) || t.Equals("w11term", StringComparison.OrdinalIgnoreCase) || t.Equals("tui", StringComparison.OrdinalIgnoreCase) || t.Equals("catalog-terminal", StringComparison.OrdinalIgnoreCase)))
            return "terminal";
        if (shot.FileName.Contains("_w11term_", StringComparison.OrdinalIgnoreCase) || shot.FileName.Contains("_terminal_", StringComparison.OrdinalIgnoreCase))
            return "terminal";
        if (shot.FileName.Contains("_web_", StringComparison.OrdinalIgnoreCase) || shot.FileName.Contains("_edge_", StringComparison.OrdinalIgnoreCase))
            return "web";
        return "unity";
    }

    private static string NormalizeNodeId(string raw) =>
        NonIdCharsRegex().Replace(raw.Trim().ToLowerInvariant(), "_").Trim('_');

    private static string SanitizeMermaidLabel(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        string clean = s
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\"", "'", StringComparison.Ordinal)
            .Replace("`", "'", StringComparison.Ordinal)
            .Replace("|", "/", StringComparison.Ordinal)
            .Replace("%%", "% %", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace(";", ",", StringComparison.Ordinal);
        return clean.Trim();
    }

    private static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        return s.Length <= max ? s : s[..Math.Max(1, max - 1)] + "…";
    }

    private sealed class EdgeKeyComparer : IEqualityComparer<(string From, string To, string Trigger)>
    {
        public bool Equals((string From, string To, string Trigger) x, (string From, string To, string Trigger) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.From, y.From) &&
            StringComparer.OrdinalIgnoreCase.Equals(x.To, y.To) &&
            StringComparer.OrdinalIgnoreCase.Equals(x.Trigger, y.Trigger);

        public int GetHashCode((string From, string To, string Trigger) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.From),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.To),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Trigger));
    }

    private sealed class NodeAcc
    {
        public string NodeId = string.Empty;
        public string Label = string.Empty;
        public string Kind = "location";
        public int FirstSequence;
        public List<int> Sequences { get; } = new();
        public int VisitCount;
        public int ModalDepth;
        public string? ActiveScreen;
        public string? RoomId;
        public string? TriageStatus;
        public bool IsEntry;
    }

    private sealed class EdgeAcc
    {
        public string From = string.Empty;
        public string To = string.Empty;
        public string Trigger = string.Empty;
        public int Count;
        public List<int> SampleSequences { get; } = new();
    }

    [GeneratedRegex(@"[^a-z0-9:_-]+")]
    private static partial Regex NonIdCharsRegex();
}
