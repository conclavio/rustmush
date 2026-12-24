using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class PartyMemberEntry
    {
        public string Name = string.Empty;
        public string Role = string.Empty;
    }

    public sealed class PartyRecordEntry
    {
        public string Id = string.Empty;
        public string Name = string.Empty;
        public string Status = "forming";
        public bool IsLocked;
        public string Leader = string.Empty;
        public readonly List<PartyMemberEntry> Members = new List<PartyMemberEntry>();
        public readonly List<string> Invited = new List<string>();
    }

    public sealed class PartyInviteEntry
    {
        public string PartyId = string.Empty;
        public string PartyName = string.Empty;
        public string FromLeader = string.Empty;
    }

    public sealed class LawReceiptEntry
    {
        public string QuoteId = string.Empty;
        public string Side = string.Empty; // "bought" | "sold"
        public string Units = string.Empty;
        public string Good = string.Empty;
        public string Venue = string.Empty;
        public bool Reported;
    }

    public sealed class CharacterNoteEntry
    {
        public string Category = string.Empty;
        public string Text = string.Empty;
        public bool Approved;
        public bool StaffOnly;
    }

    public sealed class SquadAndLogSnapshot
    {
        public readonly List<PartyRecordEntry> Parties = new List<PartyRecordEntry>();
        public readonly List<PartyInviteEntry> Invitations = new List<PartyInviteEntry>();
        public string PartyNotice = string.Empty;

        public readonly List<LawReceiptEntry> LawReceipts = new List<LawReceiptEntry>();
        public string LawNotice = string.Empty;
        public string PendingReportPreviewQuote = string.Empty;
        public string PendingReportPreviewText = string.Empty;

        public readonly List<CharacterNoteEntry> Notes = new List<CharacterNoteEntry>();
        public string NotesNotice = string.Empty;
    }

    /// <summary>
    /// Wave P: Pure, headless-testable parser and command builder for `+party`, `+law`, and `+notes` / `+note`.
    /// A hull's black box (`+hull/box`) is only read, so the window shows the server's words.
    /// </summary>
    public sealed class TacSimSquadAndLogState
    {
        private enum StreamMode
        {
            None = 0,
            PartiesMine = 1,
            PartiesInvites = 2,
            LawReceipts = 3,
            NotesList = 4
        }

        private static readonly Regex RxPartyHeader = new Regex(
            @"^(?<id>#?\d+)\s+(?<name>.+?)\s+[—-]\s+(?<status>forming|locked to a job(?:\s*\([^)]+\))?|disbanded(?:\s*\([^)]+\))?),\s+led\s+by\s+(?<leader>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxPartyInvite = new Regex(
            @"^(?<id>#?\d+)\s+(?<name>.+?)\s+[—-]\s+from\s+(?<leader>.+?)\s+\(\+party/accept\b",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxMemberRole = new Regex(
            @"^(?<name>.+?)\s+\[(?<role>[^\]]+)\]$",
            RegexOptions.Compiled);

        private static readonly Regex RxLawReceipt = new Regex(
            @"^sale\s+(?<quote>\d+):\s+(?<side>bought|sold)\s+(?<units>\d+)\s+(?<good>.+?)\s+at\s+(?<venue>.+?)(?<rep>\s+\(reported\))?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Review B-17: server emits literal `+law/report <quote> go` (`crates/tacsim/src/port/law_report.rs:103`).
        private static readonly Regex RxLawPreview = new Regex(
            @"^Report\s+.+?\s+for\s+that\s+sale\..*?\+law/report\s+(?<quote>\d+|<quote>)\s+go",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxNoteRow = new Regex(
            @"^(?<cat>[A-Za-z0-9_.-]{1,32})\s+(?<tags>(?:\[(?:staff-only|approved|unapproved)\]\s*)+)\s+(?<text>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RxSafeLabel = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9 .,'&_-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxSafeNoteCat = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9_-]{0,23}$",
            RegexOptions.Compiled);

        private static readonly Regex RxSafeActor = new Regex(
            @"^[#A-Za-z0-9][A-Za-z0-9 .,'_-]{0,47}$",
            RegexOptions.Compiled);

        private static readonly Regex RxActorDbref = new Regex(
            @"\((#\d+)\)\s*$",
            RegexOptions.Compiled);

        private readonly SquadAndLogSnapshot _snapshot = new SquadAndLogSnapshot();
        private StreamMode _stream = StreamMode.None;
        private PartyRecordEntry _currentParty;
        private string _pendingReportDraftQuote = string.Empty;

        public SquadAndLogSnapshot Snapshot => _snapshot;

        public void Reset()
        {
            _snapshot.Parties.Clear();
            _snapshot.Invitations.Clear();
            _snapshot.PartyNotice = string.Empty;
            _snapshot.LawReceipts.Clear();
            _snapshot.LawNotice = string.Empty;
            _snapshot.PendingReportPreviewQuote = string.Empty;
            _snapshot.PendingReportPreviewText = string.Empty;
            _snapshot.Notes.Clear();
            _snapshot.NotesNotice = string.Empty;
            _stream = StreamMode.None;
            _currentParty = null;
            _pendingReportDraftQuote = string.Empty;
        }

        public void PrepareFreshPartyQuery()
        {
            _stream = StreamMode.None;
            _currentParty = null;
        }

        public void PrepareLawReportPreview(string quoteId)
        {
            _pendingReportDraftQuote = StripNumericId(quoteId);
        }

        public static string StripNumericId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().TrimStart('#');
            if (s.Length == 0 || s.Length > 16) return string.Empty;
            for (int i = 0; i < s.Length; i++)
                if (!char.IsDigit(s[i])) return string.Empty;
            return s;
        }

        public static string BuildPartyCreateCommand(string rawName)
        {
            string clean = (rawName ?? string.Empty).Trim();
            return RxSafeLabel.IsMatch(clean) ? $"+party/create {clean}" : string.Empty;
        }

        /// <summary>
        /// Review B-13: Server renders party members and invitees as `Name (#12)`.
        /// Extract `#12` when present so kick/uninvite/role work against real server rosters.
        /// </summary>
        public static string ExtractPartyActorTarget(string rawPlayer)
        {
            string trimmed = (rawPlayer ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed)) return string.Empty;
            var m = RxActorDbref.Match(trimmed);
            if (m.Success) return m.Groups[1].Value;
            return RxSafeActor.IsMatch(trimmed) ? trimmed : string.Empty;
        }

        public static string BuildPartyInviteCommand(string rawPlayer, string partyId = null)
        {
            string who = ExtractPartyActorTarget(rawPlayer);
            if (string.IsNullOrEmpty(who)) return string.Empty;
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? $"+party/invite {who}" : $"+party/invite {pid} {who}";
        }

        public static string BuildPartyUninviteCommand(string rawPlayer, string partyId = null)
        {
            string who = ExtractPartyActorTarget(rawPlayer);
            if (string.IsNullOrEmpty(who)) return string.Empty;
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? $"+party/uninvite {who}" : $"+party/uninvite {pid} {who}";
        }

        public static string BuildPartyAcceptCommand(string partyId)
        {
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? string.Empty : $"+party/accept {pid}";
        }

        public static string BuildPartyDeclineCommand(string partyId)
        {
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? string.Empty : $"+party/decline {pid}";
        }

        public static string BuildPartyLeaveCommand(string partyId = null)
        {
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? "+party/leave" : $"+party/leave {pid}";
        }

        public static string BuildPartyDisbandCommand(string partyId = null)
        {
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? "+party/disband" : $"+party/disband {pid}";
        }

        public static string BuildPartyKickCommand(string rawPlayer, string partyId = null)
        {
            string who = ExtractPartyActorTarget(rawPlayer);
            if (string.IsNullOrEmpty(who)) return string.Empty;
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? $"+party/kick {who}" : $"+party/kick {pid} {who}";
        }

        public static string BuildPartyRoleCommand(string rawPlayer, string rawRole, string partyId = null)
        {
            string who = ExtractPartyActorTarget(rawPlayer);
            if (string.IsNullOrEmpty(who)) return string.Empty;
            string role = (rawRole ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(role) && !RxSafeLabel.IsMatch(role)) return string.Empty;
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid)
                ? $"+party/role {who}={role}"
                : $"+party/role {pid} {who}={role}";
        }

        public static string BuildLawReportCommand(string quoteId, bool confirm)
        {
            string q = StripNumericId(quoteId);
            if (string.IsNullOrEmpty(q)) return string.Empty;
            return confirm ? $"+law/report {q} go" : $"+law/report {q}";
        }

        public static string BuildBlackBoxCommand(string hullId, int count = 24)
        {
            string id = StripNumericId(hullId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            int clamped = Math.Max(1, Math.Min(32, count));
            return $"+hull/box #{id} {clamped}";
        }

        public static string BuildNoteWriteCommand(string actorTarget, string rawCategory, string rawText)
        {
            string who = (actorTarget ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(who)) who = "me";
            if (!RxSafeActor.IsMatch(who)) return string.Empty;
            string cat = (rawCategory ?? string.Empty).Trim();
            if (!RxSafeNoteCat.IsMatch(cat)) return string.Empty;
            string body = (rawText ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (string.IsNullOrEmpty(body) || body.Length > 400) return string.Empty;
            return $"+note {who}/{cat}={body}";
        }

        public static string BuildNoteDeleteCommand(string actorTarget, string rawCategory)
        {
            string who = (actorTarget ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(who)) who = "me";
            if (!RxSafeActor.IsMatch(who)) return string.Empty;
            string cat = (rawCategory ?? string.Empty).Trim();
            if (!RxSafeNoteCat.IsMatch(cat)) return string.Empty;
            return $"+note {who}/{cat}=";
        }

        public bool IsInPlayerAuthoredStream =>
            _stream == StreamMode.PartiesMine ||
            _stream == StreamMode.PartiesInvites ||
            _stream == StreamMode.NotesList;

        public bool IngestOutput(string rawBlock)
        {
            if (string.IsNullOrWhiteSpace(rawBlock)) return false;
            string[] lines = rawBlock.Replace("\r\n", "\n").Split('\n');
            int nonEmptyCount = 0;
            string firstNonEmpty = string.Empty;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0) continue;
                if (nonEmptyCount == 0) firstNonEmpty = t;
                nonEmptyCount++;
            }
            if (nonEmptyCount > 1 && string.Equals(firstNonEmpty, "Invitations:", StringComparison.Ordinal))
            {
                _stream = StreamMode.None;
                _currentParty = null;
            }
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
            bool indented2 = rawLine.Length >= 2 && rawLine[0] == ' ' && rawLine[1] == ' ';
            bool indented4 = rawLine.Length >= 4 && rawLine[0] == ' ' && rawLine[1] == ' ' && rawLine[2] == ' ' && rawLine[3] == ' ';
            string trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed)) return false;

            // --- Party headers & empty states ---
            if (string.Equals(trimmed, "You are not in a party.", StringComparison.Ordinal))
            {
                _snapshot.Parties.Clear();
                _snapshot.Invitations.Clear();
                _snapshot.PartyNotice = trimmed;
                _stream = StreamMode.None;
                _currentParty = null;
                return true;
            }
            if (string.Equals(trimmed, "Parties you are in:", StringComparison.Ordinal))
            {
                // Review B-13: Server prints "Parties you are in:" BEFORE "Invitations:" and omits
                // "Invitations:" when empty — clear both lists so stale invites never persist.
                _snapshot.Parties.Clear();
                _snapshot.Invitations.Clear();
                _snapshot.PartyNotice = string.Empty;
                _currentParty = null;
                _stream = StreamMode.PartiesMine;
                return true;
            }
            if (string.Equals(trimmed, "Invitations:", StringComparison.Ordinal))
            {
                if (_stream != StreamMode.PartiesMine)
                    _snapshot.Parties.Clear();
                _snapshot.Invitations.Clear();
                _snapshot.PartyNotice = string.Empty;
                _currentParty = null;
                _stream = StreamMode.PartiesInvites;
                return true;
            }

            // --- Law headers & preview ---
            if (string.Equals(trimmed, "You hold no receipts of private sales of restricted goods.", StringComparison.Ordinal))
            {
                _snapshot.LawReceipts.Clear();
                _snapshot.LawNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }
            if (string.Equals(trimmed, "Your receipts of private sales of restricted goods:", StringComparison.Ordinal))
            {
                _snapshot.LawReceipts.Clear();
                _snapshot.LawNotice = string.Empty;
                _stream = StreamMode.LawReceipts;
                return true;
            }
            var lp = RxLawPreview.Match(trimmed);
            if (lp.Success)
            {
                string rawTok = lp.Groups["quote"].Value;
                string numericTok = StripNumericId(rawTok);
                if (string.IsNullOrEmpty(numericTok))
                    numericTok = StripNumericId(_pendingReportDraftQuote);
                if (string.IsNullOrEmpty(numericTok))
                {
                    for (int ri = 0; ri < _snapshot.LawReceipts.Count; ri++)
                    {
                        if (!_snapshot.LawReceipts[ri].Reported)
                        {
                            numericTok = _snapshot.LawReceipts[ri].QuoteId;
                            break;
                        }
                    }
                }
                _snapshot.PendingReportPreviewQuote = numericTok;
                int idx = trimmed.IndexOf("To file the report", StringComparison.OrdinalIgnoreCase);
                _snapshot.PendingReportPreviewText = idx > 0 ? trimmed.Substring(0, idx).Trim() : trimmed;
                return true;
            }
            if (string.Equals(trimmed, "Your report is filed with the port's authority.", StringComparison.Ordinal))
            {
                _snapshot.PendingReportPreviewQuote = string.Empty;
                _snapshot.PendingReportPreviewText = string.Empty;
                _snapshot.LawNotice = trimmed;
                return true;
            }

            // --- Notes headers ---
            if (string.Equals(trimmed, "You have no notes.", StringComparison.Ordinal))
            {
                _snapshot.Notes.Clear();
                _snapshot.NotesNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }
            if (string.Equals(trimmed, "Your notes:", StringComparison.Ordinal))
            {
                _snapshot.Notes.Clear();
                _snapshot.NotesNotice = string.Empty;
                _stream = StreamMode.NotesList;
                return true;
            }

            // --- Stream bodies ---
            switch (_stream)
            {
                case StreamMode.PartiesMine:
                    if (!indented2)
                    {
                        _stream = StreamMode.None;
                        _currentParty = null;
                        return false;
                    }
                    if (!indented4)
                    {
                        var ph = RxPartyHeader.Match(trimmed);
                        if (ph.Success)
                        {
                            string st = ph.Groups["status"].Value.Trim();
                            _currentParty = new PartyRecordEntry
                            {
                                Id = StripNumericId(ph.Groups["id"].Value),
                                Name = ph.Groups["name"].Value.Trim(),
                                Status = st,
                                IsLocked = st.StartsWith("locked", StringComparison.OrdinalIgnoreCase),
                                Leader = ph.Groups["leader"].Value.Trim()
                            };
                            _snapshot.Parties.Add(_currentParty);
                            return true;
                        }
                    }
                    else if (_currentParty != null)
                    {
                        if (trimmed.StartsWith("invited:", StringComparison.OrdinalIgnoreCase))
                        {
                            string rest = trimmed.Substring("invited:".Length).Trim();
                            string[] invs = rest.Split(',');
                            for (int i = 0; i < invs.Length; i++)
                            {
                                string inv = invs[i].Trim();
                                if (!string.IsNullOrEmpty(inv)) _currentParty.Invited.Add(inv);
                            }
                            return true;
                        }
                        if (string.Equals(trimmed, "(nobody)", StringComparison.OrdinalIgnoreCase))
                            return true;

                        string[] members = trimmed.Split(',');
                        for (int i = 0; i < members.Length; i++)
                        {
                            string m = members[i].Trim();
                            if (string.IsNullOrEmpty(m)) continue;
                            var rm = RxMemberRole.Match(m);
                            if (rm.Success)
                            {
                                _currentParty.Members.Add(new PartyMemberEntry
                                {
                                    Name = rm.Groups["name"].Value.Trim(),
                                    Role = rm.Groups["role"].Value.Trim()
                                });
                            }
                            else
                            {
                                _currentParty.Members.Add(new PartyMemberEntry { Name = m });
                            }
                        }
                        return true;
                    }
                    return false;

                case StreamMode.PartiesInvites:
                    if (!indented2)
                    {
                        _stream = StreamMode.None;
                        return false;
                    }
                    var im = RxPartyInvite.Match(trimmed);
                    if (!im.Success) return false;
                    _snapshot.Invitations.Add(new PartyInviteEntry
                    {
                        PartyId = StripNumericId(im.Groups["id"].Value),
                        PartyName = im.Groups["name"].Value.Trim(),
                        FromLeader = im.Groups["leader"].Value.Trim()
                    });
                    return true;

                case StreamMode.LawReceipts:
                    if (!indented2)
                    {
                        _stream = StreamMode.None;
                        return false;
                    }
                    var lr = RxLawReceipt.Match(trimmed);
                    if (!lr.Success) return false;
                    _snapshot.LawReceipts.Add(new LawReceiptEntry
                    {
                        QuoteId = lr.Groups["quote"].Value,
                        Side = lr.Groups["side"].Value.ToLowerInvariant(),
                        Units = lr.Groups["units"].Value,
                        Good = lr.Groups["good"].Value.Trim(),
                        Venue = lr.Groups["venue"].Value.Trim(),
                        Reported = lr.Groups["rep"].Success
                    });
                    return true;

                case StreamMode.NotesList:
                    if (!indented2)
                    {
                        _stream = StreamMode.None;
                        return false;
                    }
                    var nr = RxNoteRow.Match(trimmed);
                    if (!nr.Success) return false;
                    string tags = nr.Groups["tags"].Value.ToLowerInvariant();
                    _snapshot.Notes.Add(new CharacterNoteEntry
                    {
                        Category = nr.Groups["cat"].Value.Trim(),
                        Approved = tags.Contains("[approved]"),
                        StaffOnly = tags.Contains("[staff-only]"),
                        Text = nr.Groups["text"].Value.Trim()
                    });
                    return true;
            }

            return false;
        }
    }
}
