using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class LegalOffenseEntry
    {
        public string Polity = string.Empty;
        public string Detail = string.Empty;
    }

    public sealed class LegalRestrictionEntry
    {
        public string Polity = string.Empty;
        public string Detail = string.Empty;
        public readonly List<string> UnpaidFineIds = new List<string>();
    }

    public sealed class LegalStandingLossEntry
    {
        public string Polity = string.Empty;
        public int Score;
    }

    public enum EndUserRegistryStatus
    {
        Unknown = 0,
        Closed = 1,
        Unlisted = 2,
        Registered = 3,
        Suspended = 4
    }

    public sealed class SupportTicketRow
    {
        public string Id = string.Empty;
        public string Queue = string.Empty;
        public string Status = string.Empty;
        public string Title = string.Empty;
        public string Opener = string.Empty;
        public string Assignee = string.Empty;
    }

    public sealed class SupportTicketComment
    {
        public int Index;
        public string Author = string.Empty;
        public string Age = string.Empty;
        public string Text = string.Empty;
    }

    public sealed class SupportTicketDetail
    {
        public string Id = string.Empty;
        public string Queue = string.Empty;
        public string Title = string.Empty;
        public string Status = string.Empty;
        public string Opener = string.Empty;
        public string Assignee = string.Empty;
        public string TimingLine = string.Empty;
        public string Tags = string.Empty;
        public readonly List<SupportTicketComment> Comments = new List<SupportTicketComment>();
    }

    public sealed class ComplianceAndTicketsSnapshot
    {
        public bool HasRecordData;
        public readonly List<LegalOffenseEntry> Offenses = new List<LegalOffenseEntry>();
        public readonly List<LegalRestrictionEntry> Restrictions = new List<LegalRestrictionEntry>();
        public readonly List<LegalStandingLossEntry> StandingLosses = new List<LegalStandingLossEntry>();
        public readonly List<string> ImpoundedHulls = new List<string>();
        public string RecordNotice = string.Empty;

        public EndUserRegistryStatus EndUserStatus = EndUserRegistryStatus.Unknown;
        public string EndUserAccountId = string.Empty;
        public string EndUserFeeText = string.Empty;
        public string EndUserMessage = string.Empty;
        public bool EndUserPreviewArmed;

        public readonly List<SupportTicketRow> Tickets = new List<SupportTicketRow>();
        public string TicketsNotice = string.Empty;
        public SupportTicketDetail SelectedTicket;
    }

    /// <summary>
    /// Wave R: Pure, headless-testable state collector and command builder for:
    /// - Legal Record &amp; Impounds (`+record`)
    /// - Class III End-User Registry (`+enduser`, `+enduser/apply [go]`)
    /// - Support Tickets &amp; Requests (`+jobs`, `+job &lt;#&gt;`, `+request`, `+job/comment`)
    /// </summary>
    public sealed class TacSimComplianceAndTicketsState
    {
        private enum StreamMode
        {
            None = 0,
            Offenses = 1,
            Restrictions = 2,
            StandingLost = 3,
            JobsTable = 4,
            JobDetail = 5,
            JobComments = 6
        }

        private static readonly Regex RxPolityDetail = new Regex(
            @"^(?<polity>[^:]{2,64}):\s*(?<detail>.+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxFineClause = new Regex(
            @"\bfines?\s+(?<list>#\d+(?:\s*(?:,|and)\s*#\d+)*)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxFineId = new Regex(
            @"#(?<id>\d+)",
            RegexOptions.Compiled);

        private static readonly Regex RxStandingLoss = new Regex(
            @"^(?<polity>[^:]{2,64}):\s*(?<score>-?\d+)\.?$",
            RegexOptions.Compiled);

        private static readonly Regex RxImpoundedHull = new Regex(
            @"^The Registry holds the core fitted on the\s+(?<hull>.+?)\s+impounded\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxEndUserUnlisted = new Regex(
            @"^The Registry does not list you as a Class III end user\.\s+\+enduser/apply registers you:\s*(?<fee>[^,]+),",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxEndUserListed = new Regex(
            @"^The Registry lists you as a Class III end user(?:,\s*account\s+#(?<acct>\d+)|:\s*(?<fee>[^,]+)\s+paid,\s*account\s+#(?<acct2>\d+))",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxEndUserSuspended = new Regex(
            @"^The Registry has suspended your Class III end-user registration,\s*account\s+#(?<acct>\d+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxEndUserPreview = new Regex(
            @"^The Registry registers you as a Class III end user for\s+(?<fee>[^,]+),\s*once\.",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxJobsTableRow = new Regex(
            @"^(?<id>\d+)\s+(?<queue>[A-Za-z0-9_-]{2,12})\s+(?<status>Open|In progress|Resolved|Denied)\s+(?<rest>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxJobDetailHeader = new Regex(
            @"^Job\s+(?<id>\d+)\s+\[(?<queue>[^\]]+)\]\s+--\s+(?<title>.+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxJobDetailMeta = new Regex(
            @"^Status:\s*(?<status>.+?)\s{2,}Opener:\s*(?<opener>.+?)\s{2,}Assignee:\s*(?<assignee>.+)$",
            RegexOptions.Compiled);

        private static readonly Regex RxJobComment = new Regex(
            @"^(?<idx>\d+)\.\s+(?<author>.+?)\s+\((?<age>[^)]+)\):\s*(?<text>.+)$",
            RegexOptions.Compiled);

        private readonly ComplianceAndTicketsSnapshot _snapshot = new ComplianceAndTicketsSnapshot();
        private StreamMode _stream = StreamMode.None;

        public ComplianceAndTicketsSnapshot Snapshot => _snapshot;

        public void Reset()
        {
            _snapshot.HasRecordData = false;
            _snapshot.Offenses.Clear();
            _snapshot.Restrictions.Clear();
            _snapshot.StandingLosses.Clear();
            _snapshot.ImpoundedHulls.Clear();
            _snapshot.RecordNotice = string.Empty;
            _snapshot.EndUserStatus = EndUserRegistryStatus.Unknown;
            _snapshot.EndUserAccountId = string.Empty;
            _snapshot.EndUserFeeText = string.Empty;
            _snapshot.EndUserMessage = string.Empty;
            _snapshot.EndUserPreviewArmed = false;
            _snapshot.Tickets.Clear();
            _snapshot.TicketsNotice = string.Empty;
            _snapshot.SelectedTicket = null;
            _stream = StreamMode.None;
        }

        public void PrepareFreshRecordQuery()
        {
            _snapshot.HasRecordData = false;
            _snapshot.Offenses.Clear();
            _snapshot.Restrictions.Clear();
            _snapshot.StandingLosses.Clear();
            _snapshot.ImpoundedHulls.Clear();
            _snapshot.RecordNotice = string.Empty;
        }

        public static string BuildPayFineCommand(string fineId)
        {
            string id = TacSimSquadAndLogState.StripNumericId(fineId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"+debts/pay #{id}";
        }

        public static string BuildEndUserApplyCommand(bool confirm)
        {
            return confirm ? "+enduser/apply go" : "+enduser/apply";
        }

        public static string BuildTicketReadCommand(string jobId)
        {
            string id = TacSimSquadAndLogState.StripNumericId(jobId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"+job #{id}";
        }

        public static string BuildNewRequestCommand(string rawTitle, string rawBody)
        {
            string title = (rawTitle ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Replace("=", " ").Trim();
            string body = (rawBody ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (string.IsNullOrEmpty(title) || title.Length > 80) return string.Empty;
            if (string.IsNullOrEmpty(body) || body.Length > 500) return string.Empty;
            return $"+request {title}={body}";
        }

        public static string BuildTicketCommentCommand(string jobId, string rawComment)
        {
            string id = TacSimSquadAndLogState.StripNumericId(jobId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            string body = (rawComment ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (string.IsNullOrEmpty(body) || body.Length > 500) return string.Empty;
            return $"+job/comment #{id}={body}";
        }

        public bool IsInPlayerAuthoredStream =>
            _stream == StreamMode.JobsTable || _stream == StreamMode.JobDetail;

        public bool IngestOutput(string rawBlock)
        {
            if (string.IsNullOrWhiteSpace(rawBlock)) return false;
            string[] lines = rawBlock.Replace("\r\n", "\n").Split('\n');
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (IngestSingleLine(lines[i]))
                    changed = true;
            }
            return changed;
        }

        private bool IngestSingleLine(string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return false;
            bool indented = rawLine.Length >= 2 && rawLine[0] == ' ' && rawLine[1] == ' ';
            string trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed)) return false;

            // --- +record sections ---
            if (string.Equals(trimmed, "No offense is proven against you.", StringComparison.Ordinal))
            {
                _snapshot.HasRecordData = true;
                _snapshot.Offenses.Clear();
                _snapshot.ImpoundedHulls.Clear();
                _snapshot.StandingLosses.Clear();
                _snapshot.RecordNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }
            if (string.Equals(trimmed, "Proven offenses:", StringComparison.Ordinal))
            {
                _snapshot.HasRecordData = true;
                _snapshot.Offenses.Clear();
                _snapshot.ImpoundedHulls.Clear();
                _snapshot.StandingLosses.Clear();
                _snapshot.RecordNotice = string.Empty;
                _stream = StreamMode.Offenses;
                return true;
            }
            if (string.Equals(trimmed, "No restriction is in force.", StringComparison.Ordinal))
            {
                _snapshot.HasRecordData = true;
                _snapshot.Restrictions.Clear();
                _stream = StreamMode.None;
                return true;
            }
            if (string.Equals(trimmed, "Restrictions in force:", StringComparison.Ordinal))
            {
                _snapshot.HasRecordData = true;
                _snapshot.Restrictions.Clear();
                _stream = StreamMode.Restrictions;
                return true;
            }
            if (trimmed.StartsWith("Your standing where an offense is proven", StringComparison.Ordinal))
            {
                _snapshot.HasRecordData = true;
                _snapshot.StandingLosses.Clear();
                _stream = StreamMode.StandingLost;
                return true;
            }
            var imp = RxImpoundedHull.Match(trimmed);
            if (imp.Success)
            {
                _snapshot.HasRecordData = true;
                string hull = imp.Groups["hull"].Value.Trim();
                if (!_snapshot.ImpoundedHulls.Contains(hull))
                    _snapshot.ImpoundedHulls.Add(hull);
                _stream = StreamMode.None;
                return true;
            }

            // --- +enduser lines ---
            if (string.Equals(trimmed, "The Registry takes no end-user registrations on this world.", StringComparison.Ordinal))
            {
                _snapshot.EndUserStatus = EndUserRegistryStatus.Closed;
                _snapshot.EndUserMessage = trimmed;
                _snapshot.EndUserPreviewArmed = false;
                return true;
            }
            var euUn = RxEndUserUnlisted.Match(trimmed);
            if (euUn.Success)
            {
                _snapshot.EndUserStatus = EndUserRegistryStatus.Unlisted;
                _snapshot.EndUserFeeText = euUn.Groups["fee"].Value.Trim();
                _snapshot.EndUserMessage = $"Not registered as a Class III end user (one-time fee: {_snapshot.EndUserFeeText}).";
                _snapshot.EndUserPreviewArmed = false;
                return true;
            }
            var euPrev = RxEndUserPreview.Match(trimmed);
            if (euPrev.Success)
            {
                _snapshot.EndUserStatus = EndUserRegistryStatus.Unlisted;
                _snapshot.EndUserFeeText = euPrev.Groups["fee"].Value.Trim();
                _snapshot.EndUserMessage = $"Ready to register as a Class III end user for {_snapshot.EndUserFeeText} (one-time fee).";
                _snapshot.EndUserPreviewArmed = true;
                return true;
            }
            var euList = RxEndUserListed.Match(trimmed);
            if (euList.Success)
            {
                _snapshot.EndUserStatus = EndUserRegistryStatus.Registered;
                _snapshot.EndUserAccountId = euList.Groups["acct"].Success ? euList.Groups["acct"].Value : euList.Groups["acct2"].Value;
                _snapshot.EndUserMessage = $"Registered Class III End User (Account #{_snapshot.EndUserAccountId}).";
                _snapshot.EndUserPreviewArmed = false;
                return true;
            }
            var euSusp = RxEndUserSuspended.Match(trimmed);
            if (euSusp.Success)
            {
                _snapshot.EndUserStatus = EndUserRegistryStatus.Suspended;
                _snapshot.EndUserAccountId = euSusp.Groups["acct"].Value;
                _snapshot.EndUserMessage = trimmed;
                _snapshot.EndUserPreviewArmed = false;
                return true;
            }

            // --- +jobs & +job ---
            if (string.Equals(trimmed, "No jobs to show.", StringComparison.Ordinal))
            {
                _snapshot.Tickets.Clear();
                _snapshot.TicketsNotice = "No support tickets or requests open.";
                _stream = StreamMode.None;
                return true;
            }
            if (trimmed.StartsWith("Job", StringComparison.Ordinal) &&
                trimmed.IndexOf("Queue", StringComparison.Ordinal) > 0 &&
                trimmed.IndexOf("Opener / Assignee", StringComparison.Ordinal) > 0)
            {
                _snapshot.Tickets.Clear();
                _snapshot.TicketsNotice = string.Empty;
                _stream = StreamMode.JobsTable;
                return true;
            }
            var jh = RxJobDetailHeader.Match(trimmed);
            if (jh.Success)
            {
                _snapshot.SelectedTicket = new SupportTicketDetail
                {
                    Id = jh.Groups["id"].Value,
                    Queue = jh.Groups["queue"].Value.Trim(),
                    Title = jh.Groups["title"].Value.Trim()
                };
                _stream = StreamMode.JobDetail;
                return true;
            }

            // --- Stream bodies ---
            switch (_stream)
            {
                case StreamMode.Offenses:
                    if (!indented) { _stream = StreamMode.None; return false; }
                    var om = RxPolityDetail.Match(trimmed);
                    if (!om.Success) return false;
                    _snapshot.Offenses.Add(new LegalOffenseEntry
                    {
                        Polity = om.Groups["polity"].Value.Trim(),
                        Detail = om.Groups["detail"].Value.Trim()
                    });
                    return true;

                case StreamMode.Restrictions:
                    if (!indented) { _stream = StreamMode.None; return false; }
                    var rm = RxPolityDetail.Match(trimmed);
                    if (!rm.Success) return false;
                    var entry = new LegalRestrictionEntry
                    {
                        Polity = rm.Groups["polity"].Value.Trim(),
                        Detail = rm.Groups["detail"].Value.Trim()
                    };
                    // Review B-46: Only capture `#digits` inside explicit `fine(s) #...` clauses so
                    // unrelated `#id` mentions (e.g. faction #3 or hull #42) never become unpaid fine IDs.
                    var clauseMatches = RxFineClause.Matches(entry.Detail);
                    for (int c = 0; c < clauseMatches.Count; c++)
                    {
                        var fineMatches = RxFineId.Matches(clauseMatches[c].Groups["list"].Value);
                        for (int i = 0; i < fineMatches.Count; i++)
                        {
                            string fid = fineMatches[i].Groups["id"].Value;
                            if (!entry.UnpaidFineIds.Contains(fid))
                                entry.UnpaidFineIds.Add(fid);
                        }
                    }
                    _snapshot.Restrictions.Add(entry);
                    return true;

                case StreamMode.StandingLost:
                    if (!indented) { _stream = StreamMode.None; return false; }
                    var sm = RxStandingLoss.Match(trimmed);
                    if (!sm.Success) return false;
                    int sc = int.TryParse(sm.Groups["score"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
                    _snapshot.StandingLosses.Add(new LegalStandingLossEntry
                    {
                        Polity = sm.Groups["polity"].Value.Trim(),
                        Score = sc
                    });
                    return true;

                case StreamMode.JobsTable:
                    if (trimmed.StartsWith("Showing ", StringComparison.Ordinal))
                    {
                        _stream = StreamMode.None;
                        return true;
                    }
                    var tr = RxJobsTableRow.Match(trimmed);
                    if (!tr.Success)
                    {
                        _stream = StreamMode.None;
                        return false;
                    }
                    string rest = tr.Groups["rest"].Value.Trim();
                    string titlePart = rest;
                    string opener = string.Empty;
                    string assignee = string.Empty;
                    int slash = rest.LastIndexOf(" / ", StringComparison.Ordinal);
                    if (slash > 0)
                    {
                        assignee = rest.Substring(slash + 3).Trim();
                        string left = rest.Substring(0, slash).TrimEnd();
                        int dblSpace = left.LastIndexOf("  ", StringComparison.Ordinal);
                        if (dblSpace > 0)
                        {
                            titlePart = left.Substring(0, dblSpace).Trim();
                            opener = left.Substring(dblSpace + 2).Trim();
                        }
                        else
                        {
                            int sp = left.LastIndexOf(' ');
                            if (sp > 0)
                            {
                                titlePart = left.Substring(0, sp).Trim();
                                opener = left.Substring(sp + 1).Trim();
                            }
                        }
                    }
                    _snapshot.Tickets.Add(new SupportTicketRow
                    {
                        Id = tr.Groups["id"].Value,
                        Queue = tr.Groups["queue"].Value.Trim(),
                        Status = tr.Groups["status"].Value.Trim(),
                        Title = titlePart,
                        Opener = opener,
                        Assignee = assignee
                    });
                    return true;

                case StreamMode.JobDetail:
                    if (_snapshot.SelectedTicket == null) { _stream = StreamMode.None; return false; }
                    var dm = RxJobDetailMeta.Match(trimmed);
                    if (dm.Success)
                    {
                        _snapshot.SelectedTicket.Status = dm.Groups["status"].Value.Trim();
                        _snapshot.SelectedTicket.Opener = dm.Groups["opener"].Value.Trim();
                        _snapshot.SelectedTicket.Assignee = dm.Groups["assignee"].Value.Trim();
                        return true;
                    }
                    if (trimmed.StartsWith("Opened:", StringComparison.Ordinal))
                    {
                        _snapshot.SelectedTicket.TimingLine = trimmed;
                        return true;
                    }
                    if (trimmed.StartsWith("Tags:", StringComparison.Ordinal))
                    {
                        _snapshot.SelectedTicket.Tags = trimmed.Substring("Tags:".Length).Trim();
                        return true;
                    }
                    if (string.Equals(trimmed, "Comments:", StringComparison.Ordinal))
                    {
                        _stream = StreamMode.JobComments;
                        return true;
                    }
                    if (string.Equals(trimmed, "No comments.", StringComparison.Ordinal))
                    {
                        _stream = StreamMode.None;
                        return true;
                    }
                    return false;

                case StreamMode.JobComments:
                    if (!indented || _snapshot.SelectedTicket == null)
                    {
                        _stream = StreamMode.None;
                        return false;
                    }
                    var cm = RxJobComment.Match(trimmed);
                    if (!cm.Success) { _stream = StreamMode.None; return false; }
                    int cIdx = int.TryParse(cm.Groups["idx"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ci) ? ci : 0;
                    _snapshot.SelectedTicket.Comments.Add(new SupportTicketComment
                    {
                        Index = cIdx,
                        Author = cm.Groups["author"].Value.Trim(),
                        Age = cm.Groups["age"].Value.Trim(),
                        Text = cm.Groups["text"].Value.Trim()
                    });
                    return true;
            }

            return false;
        }
    }
}
