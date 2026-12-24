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

    public sealed class SquadAndLogSnapshot
    {
        public readonly List<PartyRecordEntry> Parties = new List<PartyRecordEntry>();
        public readonly List<PartyInviteEntry> Invitations = new List<PartyInviteEntry>();
        public string PartyNotice = string.Empty;
    }

    /// <summary>
    /// What `+party` prints, until the parties move onto their feed (doc 53c unit CL.38a), and the commands of the party, the
    /// receipts of private sales and the notes. The receipts and the notes themselves come from feeds. A hull's black box
    /// (`+hull/box`) is only read, so the window shows the server's words.
    /// </summary>
    public sealed class TacSimSquadAndLogState
    {
        private enum StreamMode
        {
            None = 0,
            PartiesMine = 1,
            PartiesInvites = 2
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

        private static readonly Regex RxSafeLabel = new Regex(
            @"^[A-Za-z0-9][A-Za-z0-9 .,'&_-]{0,47}$",
            RegexOptions.Compiled);

        /// <summary>The server's own rule for a category.</summary>
        private static readonly Regex RxNoteCategory = new Regex(
            @"^[a-z0-9_.-]{1,64}\z",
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

        public SquadAndLogSnapshot Snapshot => _snapshot;

        public void Reset()
        {
            _snapshot.Parties.Clear();
            _snapshot.Invitations.Clear();
            _snapshot.PartyNotice = string.Empty;
            _stream = StreamMode.None;
            _currentParty = null;
        }

        public void PrepareFreshPartyQuery()
        {
            _stream = StreamMode.None;
            _currentParty = null;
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

        public static string BuildLawReportCommand(string quoteId)
        {
            string q = StripNumericId(quoteId);
            return string.IsNullOrEmpty(q) ? string.Empty : $"+law/report {q} go";
        }

        public static string BuildBlackBoxCommand(string hullId, int count = 24)
        {
            string id = StripNumericId(hullId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            int clamped = Math.Max(1, Math.Min(32, count));
            return $"+hull/box #{id} {clamped}";
        }

        /// <summary>The whole new text of the player's own note. The server says when it is too long. A command is one line.</summary>
        public static string BuildNoteWriteCommand(string rawCategory, string rawText)
        {
            string erase = BuildNoteDeleteCommand(rawCategory);
            string body = OneLine(rawText).Trim();
            return erase.Length == 0 || body.Length == 0 ? string.Empty : erase + body;
        }

        /// <summary>Without a text the note goes.</summary>
        public static string BuildNoteDeleteCommand(string rawCategory)
        {
            string category = (rawCategory ?? string.Empty).Trim().ToLowerInvariant();
            return RxNoteCategory.IsMatch(category) ? $"+note me/{category}=" : string.Empty;
        }

        /// <summary>A command and a box are one line. A box takes the line breaks out without a space.</summary>
        public static string OneLine(string text) => Regex.Replace(text ?? string.Empty, @"[\r\n]+", " ");

        public bool IsInPlayerAuthoredStream =>
            _stream == StreamMode.PartiesMine ||
            _stream == StreamMode.PartiesInvites;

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

            }

            return false;
        }
    }
}
