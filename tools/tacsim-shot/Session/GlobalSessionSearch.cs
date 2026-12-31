using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TacSimShot.Audit;
using TacSimShot.Compare;
using TacSimShot.Models;
using TacSimShot.Png;

namespace TacSimShot.Session;

public sealed record SearchTerm(string? Field, string Value, bool Negated = false);

public sealed record GlobalSearchQuery(
    string RawQuery,
    List<SearchTerm> Terms)
{
    public bool RequiresAuditRules => Terms.Any(t => string.Equals(t.Field, "rule", StringComparison.OrdinalIgnoreCase));
    public bool RequiresPngChunks => Terms.Any(t =>
        t.Field == null ||
        t.Field.Equals("ocr", StringComparison.OrdinalIgnoreCase) ||
        t.Field.Equals("note", StringComparison.OrdinalIgnoreCase) ||
        t.Field.Equals("feed", StringComparison.OrdinalIgnoreCase) ||
        t.Field.Equals("client", StringComparison.OrdinalIgnoreCase) ||
        t.Field.Equals("modal", StringComparison.OrdinalIgnoreCase));
}

public sealed record GlobalSearchHit(
    string SessionFolder,
    string SessionName,
    string SessionFullPath,
    SessionShotEntry Shot,
    string ClientKind,
    List<string> MatchedReasons,
    string Snippet);

public sealed record GlobalSearchResult(
    string RawQuery,
    int SessionsScanned,
    int ShotsScanned,
    long ElapsedMs,
    List<GlobalSearchHit> Hits);

/// <summary>
/// Cross-session structured search engine scanning every session under the shots root at once.
/// Supports typed prefixes (<c>feed:</c>, <c>modal:</c>, <c>screen:</c>, <c>room:</c>,
/// <c>triage:</c>, <c>tag:</c>, <c>client:</c>, <c>session:</c>, <c>rule:</c>, <c>ocr:</c>,
/// <c>note:</c>), optional negation (<c>-triage:Approved</c>), quoted phrases, and free-text
/// matching across manifests, OCR lines, panel feeds, and redline annotations.
/// </summary>
public static class GlobalSessionSearch
{
    private static readonly HashSet<string> KnownPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "feed", "modal", "screen", "room", "triage", "tag", "client", "session", "rule", "ocr", "note"
    };

    public static GlobalSearchQuery ParseQuery(string? rawQuery)
    {
        var terms = new List<SearchTerm>();
        if (string.IsNullOrWhiteSpace(rawQuery))
            return new GlobalSearchQuery(string.Empty, terms);

        var tokens = Tokenize(rawQuery);
        foreach (string tok in tokens)
        {
            if (string.IsNullOrWhiteSpace(tok)) continue;
            bool negated = false;
            string body = tok;
            if (body.Length > 1 && body[0] == '-')
            {
                negated = true;
                body = body[1..];
            }

            int colon = body.IndexOf(':');
            if (colon > 0 && colon < body.Length - 1)
            {
                string prefix = body[..colon];
                if (KnownPrefixes.Contains(prefix))
                {
                    string val = Unquote(body[(colon + 1)..]);
                    if (!string.IsNullOrEmpty(val))
                        terms.Add(new SearchTerm(prefix.ToLowerInvariant(), val, negated));
                    continue;
                }
            }

            string plain = Unquote(body);
            if (!string.IsNullOrEmpty(plain))
                terms.Add(new SearchTerm(null, plain, negated));
        }

        return new GlobalSearchQuery(rawQuery.Trim(), terms);
    }

    public static GlobalSearchResult SearchAllSessions(
        SessionManager manager,
        string rawQuery,
        string? repoRootPath = null,
        int maxResults = 300,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var query = ParseQuery(rawQuery);
        var hits = new List<GlobalSearchHit>();
        var sessions = manager.ListSessions();
        int sessionsScanned = 0;
        int shotsScanned = 0;

        foreach (var sess in sessions)
        {
            ct.ThrowIfCancellationRequested();
            if (!MatchesSessionTerms(query, sess)) continue;

            sessionsScanned++;
            var manifest = SessionStore.TryReadManifestReadOnly(sess.FullPath);
            if (manifest == null) continue;

            var shots = manifest.Shots.OrderBy(s => s.Sequence).ToList();
            if (shots.Count == 0) continue;

            // Only run QA audit if the query actually filters by rule:
            Dictionary<int, List<AuditFinding>>? findingsBySeq = null;
            if (query.RequiresAuditRules)
            {
                var audit = SessionAuditEngine.AuditSession(
                    sess.DisplayName,
                    sess.FullPath,
                    shots,
                    new AuditOptions(RepoRootPath: repoRootPath),
                    ct);
                findingsBySeq = audit.Findings
                    .Where(f => f.Sequence > 0)
                    .GroupBy(f => f.Sequence)
                    .ToDictionary(g => g.Key, g => g.ToList());
            }

            foreach (var shot in shots)
            {
                ct.ThrowIfCancellationRequested();
                shotsScanned++;

                if (!PassesManifestPreFilter(query, shot, findingsBySeq))
                    continue;

                var eval = EvaluateShot(sess, shot, query, findingsBySeq);
                if (eval != null)
                {
                    hits.Add(eval);
                    if (hits.Count >= maxResults)
                        goto Done;
                }
            }
        }

    Done:
        sw.Stop();
        return new GlobalSearchResult(query.RawQuery, sessionsScanned, shotsScanned, sw.ElapsedMilliseconds, hits);
    }

    private static bool MatchesSessionTerms(GlobalSearchQuery query, SessionSummary sess)
    {
        foreach (var t in query.Terms)
        {
            if (!string.Equals(t.Field, "session", StringComparison.OrdinalIgnoreCase)) continue;
            bool match = sess.DisplayName.Contains(t.Value, StringComparison.OrdinalIgnoreCase)
                || sess.FolderName.Contains(t.Value, StringComparison.OrdinalIgnoreCase);
            if (t.Negated ? match : !match) return false;
        }
        return true;
    }

    private static bool PassesManifestPreFilter(
        GlobalSearchQuery query,
        SessionShotEntry shot,
        Dictionary<int, List<AuditFinding>>? findingsBySeq)
    {
        foreach (var t in query.Terms)
        {
            switch (t.Field)
            {
                case "triage":
                {
                    bool match = t.Value.Equals("none", StringComparison.OrdinalIgnoreCase)
                        ? string.IsNullOrWhiteSpace(shot.TriageStatus)
                        : (!string.IsNullOrWhiteSpace(shot.TriageStatus) &&
                           shot.TriageStatus.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (t.Negated ? match : !match) return false;
                    break;
                }
                case "tag":
                {
                    bool match = (shot.Tags ?? []).Any(x => !string.IsNullOrEmpty(x) && x.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (t.Negated ? match : !match) return false;
                    break;
                }
                case "screen":
                {
                    bool match = !string.IsNullOrWhiteSpace(shot.ActiveScreen) &&
                        shot.ActiveScreen.Contains(t.Value, StringComparison.OrdinalIgnoreCase);
                    if (t.Negated ? match : !match) return false;
                    break;
                }
                case "room":
                {
                    bool match = (!string.IsNullOrWhiteSpace(shot.RoomId) && shot.RoomId.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrWhiteSpace(shot.Location) && shot.Location.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (t.Negated ? match : !match) return false;
                    break;
                }
                case "rule":
                {
                    bool match = findingsBySeq != null &&
                        findingsBySeq.TryGetValue(shot.Sequence, out var fl) &&
                        fl.Any(f => f.RuleId.Contains(t.Value, StringComparison.OrdinalIgnoreCase) ||
                                    f.Title.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (t.Negated ? match : !match) return false;
                    break;
                }
            }
        }
        return true;
    }

    private static GlobalSearchHit? EvaluateShot(
        SessionSummary sess,
        SessionShotEntry shot,
        GlobalSearchQuery query,
        Dictionary<int, List<AuditFinding>>? findingsBySeq)
    {
        Dictionary<string, PngTextChunk>? chunks = null;
        VisionChunk? vision = null;
        AnnotationsChunk? annotations = null;
        JsonNode? panelsNode = null;
        bool chunksLoaded = false;

        void EnsureChunksLoaded()
        {
            if (chunksLoaded) return;
            chunksLoaded = true;
            if (shot.IsVideo || !SessionStore.IsSafeBareFileName(shot.FileName)) return;
            string pngPath = Path.Combine(sess.FullPath, shot.FileName);
            if (!File.Exists(pngPath)) return;
            try
            {
                chunks = PngMetadataCodec.ReadTextChunksFromFile(pngPath);
            }
            catch { return; }

            if (chunks.TryGetValue(PngChunkKeywords.Vision, out var vc))
            {
                try { vision = JsonSerializer.Deserialize<VisionChunk>(vc.Text, TacSimJsonOptions.Pretty); }
                catch { }
            }
            if (chunks.TryGetValue(PngChunkKeywords.Annotations, out var ac))
            {
                try { annotations = JsonSerializer.Deserialize<AnnotationsChunk>(ac.Text, TacSimJsonOptions.Pretty); }
                catch { }
            }
            if (chunks.TryGetValue(PngChunkKeywords.Panels, out var pc))
            {
                try { panelsNode = JsonNode.Parse(pc.Text); }
                catch { }
            }
        }

        string clientKind = DetectFastClientKind(shot);
        var reasons = new List<string>();
        string? snippet = null;

        if (query.Terms.Count == 0)
        {
            return new GlobalSearchHit(
                sess.FolderName, sess.DisplayName, sess.FullPath, shot, clientKind,
                ["all"], BuildDefaultSnippet(shot));
        }

        foreach (var t in query.Terms)
        {
            bool matched = false;
            string? termReason = null;
            string? termSnippet = null;

            switch (t.Field)
            {
                case "session":
                    matched = sess.DisplayName.Contains(t.Value, StringComparison.OrdinalIgnoreCase)
                        || sess.FolderName.Contains(t.Value, StringComparison.OrdinalIgnoreCase);
                    if (matched) termReason = $"session:{sess.DisplayName}";
                    break;

                case "triage":
                    matched = t.Value.Equals("none", StringComparison.OrdinalIgnoreCase)
                        ? string.IsNullOrWhiteSpace(shot.TriageStatus)
                        : (!string.IsNullOrWhiteSpace(shot.TriageStatus) &&
                           shot.TriageStatus.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (matched) termReason = $"triage:{shot.TriageStatus ?? "none"}";
                    break;

                case "tag":
                    matched = (shot.Tags ?? []).Any(x => !string.IsNullOrEmpty(x) && x.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (matched) termReason = $"tag:{t.Value}";
                    break;

                case "screen":
                    matched = !string.IsNullOrWhiteSpace(shot.ActiveScreen) &&
                        shot.ActiveScreen.Contains(t.Value, StringComparison.OrdinalIgnoreCase);
                    if (matched) termReason = $"screen:{shot.ActiveScreen}";
                    break;

                case "room":
                    matched = (!string.IsNullOrWhiteSpace(shot.RoomId) && shot.RoomId.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrWhiteSpace(shot.Location) && shot.Location.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (matched) termReason = $"room:{shot.RoomId ?? shot.Location}";
                    break;

                case "client":
                    EnsureChunksLoaded();
                    if (chunks != null) clientKind = ShotComparisonEngine.DetectClientKind(shot, chunks);
                    matched = clientKind.Contains(t.Value, StringComparison.OrdinalIgnoreCase) ||
                        (t.Value.Equals("tui", StringComparison.OrdinalIgnoreCase) && clientKind == "terminal") ||
                        (t.Value.Equals("edge", StringComparison.OrdinalIgnoreCase) && clientKind == "web");
                    if (matched) termReason = $"client:{clientKind}";
                    break;

                case "modal":
                    matched = (shot.OpenModals ?? []).Any(m => !string.IsNullOrEmpty(m) && m.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (!matched)
                    {
                        EnsureChunksLoaded();
                        if (chunks != null && chunks.TryGetValue(PngChunkKeywords.Hud, out var hc) &&
                            hc.Text.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var hud = JsonSerializer.Deserialize<HudChunk>(hc.Text, TacSimJsonOptions.Pretty);
                                matched = hud?.Modals?.Any(m => m != null && m.IsOpen && (
                                    (!string.IsNullOrEmpty(m.Id) && m.Id.Contains(t.Value, StringComparison.OrdinalIgnoreCase)) ||
                                    (!string.IsNullOrEmpty(m.DisplayName) && m.DisplayName.Contains(t.Value, StringComparison.OrdinalIgnoreCase)) ||
                                    (!string.IsNullOrEmpty(m.Title) && m.Title.Contains(t.Value, StringComparison.OrdinalIgnoreCase)))) == true;
                            }
                            catch { }
                        }
                    }
                    if (matched) termReason = $"modal:{t.Value}";
                    break;

                case "feed":
                {
                    string? feedHit = (shot.PanelFeedKeys ?? []).FirstOrDefault(k => !string.IsNullOrEmpty(k) && k.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (feedHit == null)
                    {
                        EnsureChunksLoaded();
                        feedHit = FindMatchingFeedInPanels(panelsNode, t.Value);
                    }
                    matched = feedHit != null;
                    if (matched)
                    {
                        termReason = $"feed:{feedHit}";
                        termSnippet = $"Feed: {feedHit}";
                    }
                    break;
                }

                case "rule":
                {
                    if (findingsBySeq != null && findingsBySeq.TryGetValue(shot.Sequence, out var fl))
                    {
                        var f = fl.FirstOrDefault(x =>
                            x.RuleId.Contains(t.Value, StringComparison.OrdinalIgnoreCase) ||
                            x.Title.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                        if (f != null)
                        {
                            matched = true;
                            termReason = $"rule:{f.RuleId}";
                            termSnippet = $"[{f.Severity}] {f.RuleId}: {f.Title}";
                        }
                    }
                    break;
                }

                case "ocr":
                {
                    EnsureChunksLoaded();
                    var line = vision?.OcrLines?.FirstOrDefault(l =>
                        !string.IsNullOrWhiteSpace(l.Text) &&
                        l.Text.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                    if (line != null)
                    {
                        matched = true;
                        termReason = "ocr";
                        termSnippet = $"OCR: \"{Truncate(line.Text.Trim(), 72)}\"";
                    }
                    break;
                }

                case "note":
                {
                    if (!string.IsNullOrWhiteSpace(shot.DesignNote) &&
                        shot.DesignNote.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        termReason = "note";
                        termSnippet = $"Note: {Truncate(shot.DesignNote.Trim(), 72)}";
                    }
                    else
                    {
                        EnsureChunksLoaded();
                        var pin = annotations?.Items?.FirstOrDefault(a => a != null && (
                            (!string.IsNullOrWhiteSpace(a.Label) && a.Label.Contains(t.Value, StringComparison.OrdinalIgnoreCase)) ||
                            (!string.IsNullOrWhiteSpace(a.Note) && a.Note.Contains(t.Value, StringComparison.OrdinalIgnoreCase))));
                        if (pin != null)
                        {
                            matched = true;
                            termReason = "annotation";
                            termSnippet = $"Pin [{pin.Severity}]: {Truncate((pin.Label ?? string.Empty) + (string.IsNullOrWhiteSpace(pin.Note) ? "" : " — " + pin.Note), 72)}";
                        }
                    }
                    break;
                }

                default: // Bare free-text term: manifest fields -> annotations -> OCR -> panel feed keys
                {
                    if (!string.IsNullOrWhiteSpace(shot.InferredTitle) && shot.InferredTitle.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        termReason = "title";
                        termSnippet = shot.InferredTitle;
                    }
                    else if (!string.IsNullOrWhiteSpace(shot.Location) && shot.Location.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        termReason = "location";
                        termSnippet = $"Location: {shot.Location}";
                    }
                    else if (!string.IsNullOrWhiteSpace(shot.RoomId) && shot.RoomId.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        termReason = "room";
                        termSnippet = $"Room: {shot.RoomId}";
                    }
                    else if (!string.IsNullOrWhiteSpace(shot.ActiveScreen) && shot.ActiveScreen.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        termReason = "screen";
                        termSnippet = $"Screen: {shot.ActiveScreen}";
                    }
                    else if ((shot.OpenModals ?? []).Any(m => !string.IsNullOrEmpty(m) && m.Contains(t.Value, StringComparison.OrdinalIgnoreCase)))
                    {
                        matched = true;
                        termReason = "modal";
                        termSnippet = $"Modals: {string.Join(", ", shot.OpenModals ?? [])}";
                    }
                    else if ((shot.PanelFeedKeys ?? []).Any(k => !string.IsNullOrEmpty(k) && k.Contains(t.Value, StringComparison.OrdinalIgnoreCase)))
                    {
                        string fk = (shot.PanelFeedKeys ?? []).First(k => !string.IsNullOrEmpty(k) && k.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                        matched = true;
                        termReason = "feed";
                        termSnippet = $"Feed: {fk}";
                    }
                    else if (!string.IsNullOrWhiteSpace(shot.DesignNote) && shot.DesignNote.Contains(t.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        termReason = "note";
                        termSnippet = $"Note: {Truncate(shot.DesignNote.Trim(), 72)}";
                    }
                    else if ((shot.Tags ?? []).Any(x => !string.IsNullOrEmpty(x) && x.Contains(t.Value, StringComparison.OrdinalIgnoreCase)))
                    {
                        matched = true;
                        termReason = "tag";
                        termSnippet = $"Tags: {string.Join(", ", shot.Tags ?? [])}";
                    }
                    else
                    {
                        EnsureChunksLoaded();
                        var pin = annotations?.Items?.FirstOrDefault(a => a != null && (
                            (!string.IsNullOrWhiteSpace(a.Label) && a.Label.Contains(t.Value, StringComparison.OrdinalIgnoreCase)) ||
                            (!string.IsNullOrWhiteSpace(a.Note) && a.Note.Contains(t.Value, StringComparison.OrdinalIgnoreCase))));
                        if (pin != null)
                        {
                            matched = true;
                            termReason = "annotation";
                            termSnippet = $"Pin: {Truncate(pin.Label ?? string.Empty, 72)}";
                        }
                        else
                        {
                            var ocrLine = vision?.OcrLines?.FirstOrDefault(l =>
                                !string.IsNullOrWhiteSpace(l.Text) &&
                                l.Text.Contains(t.Value, StringComparison.OrdinalIgnoreCase));
                            if (ocrLine != null)
                            {
                                matched = true;
                                termReason = "ocr";
                                termSnippet = $"OCR: \"{Truncate(ocrLine.Text.Trim(), 72)}\"";
                            }
                            else
                            {
                                string? deepFeed = FindMatchingFeedInPanels(panelsNode, t.Value);
                                if (deepFeed != null)
                                {
                                    matched = true;
                                    termReason = "panels";
                                    termSnippet = $"Panel: {deepFeed}";
                                }
                            }
                        }
                    }
                    break;
                }
            }

            if (t.Negated)
            {
                if (matched) return null;
            }
            else
            {
                if (!matched) return null;
                if (termReason != null && !reasons.Contains(termReason, StringComparer.OrdinalIgnoreCase))
                    reasons.Add(termReason);
                if (snippet == null && !string.IsNullOrWhiteSpace(termSnippet))
                    snippet = termSnippet;
            }
        }

        if (chunks != null)
            clientKind = ShotComparisonEngine.DetectClientKind(shot, chunks);

        return new GlobalSearchHit(
            SessionFolder: sess.FolderName,
            SessionName: sess.DisplayName,
            SessionFullPath: sess.FullPath,
            Shot: shot,
            ClientKind: clientKind,
            MatchedReasons: reasons,
            Snippet: snippet ?? BuildDefaultSnippet(shot));
    }

    private static string? FindMatchingFeedInPanels(JsonNode? panelsNode, string query)
    {
        if (panelsNode is not JsonObject root) return null;
        if (root["panelFeeds"] is JsonObject pf)
        {
            foreach (var kv in pf)
            {
                if (kv.Key.Contains(query, StringComparison.OrdinalIgnoreCase))
                    return kv.Key;
            }
        }
        if (root["portFeeds"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is not JsonObject row) continue;
                string feed = row["feed"]?.ToString() ?? string.Empty;
                string? section = row["section"]?.ToString();
                string key = string.IsNullOrWhiteSpace(section) ? feed : $"{feed}/{section}";
                if (key.Contains(query, StringComparison.OrdinalIgnoreCase))
                    return key;
            }
        }
        return null;
    }

    private static string DetectFastClientKind(SessionShotEntry shot)
    {
        string? detected = ShotComparisonEngine.TryDetectClientKind(shot);
        if (!string.IsNullOrEmpty(detected)) return detected;

        var tags = shot.Tags ?? [];
        if (tags.Any(t => t.Equals("web", StringComparison.OrdinalIgnoreCase) || t.Equals("edge", StringComparison.OrdinalIgnoreCase) || t.Equals("edge-web", StringComparison.OrdinalIgnoreCase) || t.Equals("catalog-web", StringComparison.OrdinalIgnoreCase)) ||
            shot.FileName.Contains("_web_", StringComparison.OrdinalIgnoreCase))
            return "web";
        if (tags.Any(t => t.Equals("terminal", StringComparison.OrdinalIgnoreCase) || t.Equals("w11term", StringComparison.OrdinalIgnoreCase) || t.Equals("tui", StringComparison.OrdinalIgnoreCase) || t.Equals("catalog-terminal", StringComparison.OrdinalIgnoreCase)) ||
            shot.FileName.Contains("_w11term_", StringComparison.OrdinalIgnoreCase) ||
            shot.FileName.Contains("_terminal_", StringComparison.OrdinalIgnoreCase))
            return "terminal";
        return "unity";
    }

    private static string BuildDefaultSnippet(SessionShotEntry shot)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(shot.ActiveScreen)) parts.Add($"screen:{shot.ActiveScreen}");
        if (!string.IsNullOrWhiteSpace(shot.Location)) parts.Add(shot.Location);
        if (shot.OpenModals.Count > 0) parts.Add($"modals:{string.Join(",", shot.OpenModals)}");
        if (!string.IsNullOrWhiteSpace(shot.TriageStatus)) parts.Add($"[{shot.TriageStatus}]");
        return parts.Count > 0 ? string.Join(" · ", parts) : shot.FileName;
    }

    private static List<string> Tokenize(string input)
    {
        var result = new List<string>();
        var cur = new StringBuilder();
        bool inQuotes = false;

        foreach (char c in input)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                cur.Append(c);
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (cur.Length > 0)
                {
                    result.Add(cur.ToString());
                    cur.Clear();
                }
            }
            else
            {
                cur.Append(c);
            }
        }
        if (cur.Length > 0) result.Add(cur.ToString());
        return result;
    }

    private static string Unquote(string s)
    {
        string trimmed = s.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
            return trimmed[1..^1];
        return trimmed;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..Math.Max(1, max - 1)] + "…";
}
