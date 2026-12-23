using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class BuildProposalRow
    {
        public string Id = string.Empty;
        public string Status = string.Empty;
        public string Summary = string.Empty;
    }

    public sealed class BuildProposalQuestion
    {
        public int Number;
        public string Text = string.Empty;
        public string Answer = string.Empty;
        public bool IsUnanswered => string.IsNullOrEmpty(Answer) || string.Equals(Answer, "(unanswered)", StringComparison.OrdinalIgnoreCase);
    }

    public sealed class BuildProposalDetail
    {
        public string Id = string.Empty;
        public string Status = string.Empty;
        public string Author = string.Empty;
        public string Meta = string.Empty;
        public string Brief = string.Empty;
        public string PackLine = string.Empty;
        public string NextHint = string.Empty;
        public int BlockingFindings;
        public readonly List<string> Findings = new List<string>();
        public readonly List<BuildProposalQuestion> Questions = new List<BuildProposalQuestion>();
        public readonly List<string> Feedback = new List<string>();
    }

    public sealed class WorldgenBuilderSnapshot
    {
        public bool HasStatusData;
        public string StatusNotice = string.Empty;
        public readonly List<BuildProposalRow> Proposals = new List<BuildProposalRow>();
        public BuildProposalDetail Selected;
    }

    /// <summary>
    /// Wave W pure parser, stateful line folder, and safe command builder for Player Worldgen Site Builder:
    /// +build, +build/status, +build/place, +build/show, +build/answer, +build/feedback, +build/go, +build/withdraw.
    /// </summary>
    public sealed class TacSimWorldgenBuilderState
    {
        private enum StreamMode
        {
            None = 0,
            StatusList = 1,
            DetailBody = 2,
            DetailFindings = 3,
            DetailQuestions = 4,
            DetailFeedback = 5
        }

        private static readonly Regex StatusHeaderRx = new Regex(
            @"^(\d+)\s+proposal\(s\):$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The server parts these fields with " — " (`proposal.rs`). A field may hold a hyphen, as in Mary-Ann.
        private static readonly Regex StatusRowRx = new Regex(
            @"^(\d+) — (.+?) — (.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DetailHeaderRx = new Regex(
            @"^Proposal (\d+) — (.+?) — by (.+?) — (.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex FindingsHeaderRx = new Regex(
            @"^findings\s+\((\d+)\s+blocking\):$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex QuestionRowRx = new Regex(
            @"^(\d+)\.\s+(.+?)\s+[—-]+\s+(.+)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DigitsRx = new Regex(@"(\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public WorldgenBuilderSnapshot Snapshot { get; } = new WorldgenBuilderSnapshot();
        private StreamMode _stream = StreamMode.None;

        public void Reset()
        {
            Snapshot.HasStatusData = false;
            Snapshot.StatusNotice = string.Empty;
            Snapshot.Proposals.Clear();
            Snapshot.Selected = null;
            _stream = StreamMode.None;
        }

        public static string BuildPlaceCommand(string kind, string whereOpt, string prose)
        {
            string k = SanitizeWord(kind, 24);
            string p = SanitizeText(prose, 400);
            if (string.IsNullOrEmpty(k) || string.IsNullOrEmpty(p)) return null;
            string w = SanitizeText(whereOpt, 48).Replace("=", string.Empty).Trim();
            return string.IsNullOrEmpty(w)
                ? $"+build/place {k}={p}"
                : $"+build/place {k} {w}={p}";
        }

        public static string BuildShowCommand(string id)
        {
            string n = NormalizeId(id);
            return n != null ? "+build/show " + n : null;
        }

        public static string BuildAnswerCommand(string id, int questionNum, string answer)
        {
            string n = NormalizeId(id);
            string ans = SanitizeText(answer, 400);
            if (n == null || questionNum < 1 || string.IsNullOrEmpty(ans)) return null;
            return $"+build/answer {n}/{questionNum}={ans}";
        }

        public static string BuildFeedbackCommand(string id, string text)
        {
            string n = NormalizeId(id);
            string fb = SanitizeText(text, 400);
            if (n == null || string.IsNullOrEmpty(fb)) return null;
            return $"+build/feedback {n}={fb}";
        }

        public static string BuildGoCommand(string id)
        {
            string n = NormalizeId(id);
            return n != null ? "+build/go " + n : null;
        }

        public static string BuildWithdrawCommand(string id)
        {
            string n = NormalizeId(id);
            return n != null ? "+build/withdraw " + n : null;
        }

        private static string NormalizeId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Match m = DigitsRx.Match(raw.Trim());
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string SanitizeWord(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string t = raw.Replace("\r", " ").Replace("\n", " ").Replace("=", string.Empty).Trim();
            int sp = t.IndexOf(' ');
            if (sp > 0) t = t.Substring(0, sp);
            return t.Length > maxLen ? t.Substring(0, maxLen) : t;
        }

        private static string SanitizeText(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string t = raw.Replace("\r", " ").Replace("\n", " ").Trim();
            return t.Length > maxLen ? t.Substring(0, maxLen).Trim() : t;
        }

        public bool IngestOutput(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            bool changed = false;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (IngestLine(lines[i])) changed = true;
            }
            return changed;
        }

        private bool IngestLine(string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return false;
            bool deepIndented = rawLine.StartsWith("    ", StringComparison.Ordinal);
            bool indented = rawLine.StartsWith("  ", StringComparison.Ordinal);
            string trimmed = rawLine.Trim();

            if (trimmed == "No proposals of yours.")
            {
                Snapshot.HasStatusData = true;
                Snapshot.Proposals.Clear();
                Snapshot.StatusNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (StatusHeaderRx.IsMatch(trimmed))
            {
                Snapshot.HasStatusData = true;
                Snapshot.Proposals.Clear();
                Snapshot.StatusNotice = string.Empty;
                _stream = StreamMode.StatusList;
                return true;
            }

            Match dh = DetailHeaderRx.Match(trimmed);
            if (dh.Success)
            {
                Snapshot.Selected = new BuildProposalDetail
                {
                    Id = dh.Groups[1].Value,
                    Status = dh.Groups[2].Value.Trim(),
                    Author = dh.Groups[3].Value.Trim(),
                    Meta = dh.Groups[4].Value.Trim()
                };
                _stream = StreamMode.DetailBody;
                return true;
            }

            if (indented && _stream == StreamMode.StatusList)
            {
                Match sr = StatusRowRx.Match(trimmed);
                if (sr.Success)
                {
                    Snapshot.Proposals.Add(new BuildProposalRow
                    {
                        Id = sr.Groups[1].Value,
                        Status = sr.Groups[2].Value.Trim(),
                        Summary = sr.Groups[3].Value.Trim()
                    });
                    return true;
                }
            }

            if (indented && Snapshot.Selected != null &&
                (_stream == StreamMode.DetailBody || _stream == StreamMode.DetailFindings ||
                 _stream == StreamMode.DetailQuestions || _stream == StreamMode.DetailFeedback))
            {
                if (!deepIndented)
                {
                    Match fh = FindingsHeaderRx.Match(trimmed);
                    if (fh.Success)
                    {
                        Snapshot.Selected.BlockingFindings = int.TryParse(fh.Groups[1].Value, out int b) ? b : 0;
                        _stream = StreamMode.DetailFindings;
                        return true;
                    }
                    if (trimmed == "questions:")
                    {
                        _stream = StreamMode.DetailQuestions;
                        return true;
                    }
                    if (trimmed == "feedback:")
                    {
                        _stream = StreamMode.DetailFeedback;
                        return true;
                    }
                    if (trimmed.StartsWith("brief:", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("request ", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("reconceptualizing ", StringComparison.OrdinalIgnoreCase))
                    {
                        Snapshot.Selected.Brief = trimmed;
                        _stream = StreamMode.DetailBody;
                        return true;
                    }
                    if (trimmed.StartsWith("pack ", StringComparison.OrdinalIgnoreCase))
                    {
                        Snapshot.Selected.PackLine = trimmed;
                        _stream = StreamMode.DetailBody;
                        return true;
                    }
                    if (trimmed.StartsWith("next:", StringComparison.OrdinalIgnoreCase))
                    {
                        Snapshot.Selected.NextHint = trimmed.Substring(5).Trim();
                        _stream = StreamMode.DetailBody;
                        return true;
                    }
                }
                else
                {
                    if (_stream == StreamMode.DetailFindings)
                    {
                        Snapshot.Selected.Findings.Add(trimmed);
                        return true;
                    }
                    if (_stream == StreamMode.DetailQuestions)
                    {
                        Match qm = QuestionRowRx.Match(trimmed);
                        if (qm.Success)
                        {
                            Snapshot.Selected.Questions.Add(new BuildProposalQuestion
                            {
                                Number = int.TryParse(qm.Groups[1].Value, out int n) ? n : 1,
                                Text = qm.Groups[2].Value.Trim(),
                                Answer = qm.Groups[3].Value.Trim()
                            });
                            return true;
                        }
                    }
                    if (_stream == StreamMode.DetailFeedback)
                    {
                        Snapshot.Selected.Feedback.Add(trimmed.TrimStart('-').Trim());
                        return true;
                    }
                }
            }

            if (trimmed.StartsWith("Proposal ", StringComparison.Ordinal) &&
                (trimmed.IndexOf("withdrawn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 trimmed.IndexOf("queued", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 trimmed.IndexOf("built", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 trimmed.IndexOf("answered", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                Snapshot.StatusNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (!indented) _stream = StreamMode.None;
            return false;
        }
    }
}
