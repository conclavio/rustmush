using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    /// <summary>
    /// The commands of a party, of the report of a private sale, of a character note and of a hull's black box, which is only
    /// read. What the windows show comes from feeds: the parties in `TacSimSquadFeeds.cs`.
    /// </summary>
    public static class TacSimSquadAndLogCommands
    {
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

        /// <summary>Whom somebody typed: a name, a number, or `Name (#12)` as `+party` prints it.</summary>
        public static string ExtractPartyActorTarget(string rawPlayer)
        {
            string trimmed = (rawPlayer ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed)) return string.Empty;
            var m = RxActorDbref.Match(trimmed);
            if (m.Success) return m.Groups[1].Value;
            return RxSafeActor.IsMatch(trimmed) ? trimmed : string.Empty;
        }

        /// <summary>Without the number of a party the game takes the only one that the player leads.</summary>
        public static string BuildPartyInviteCommand(string rawPlayer, string partyId = null)
        {
            string who = ExtractPartyActorTarget(rawPlayer);
            if (string.IsNullOrEmpty(who)) return string.Empty;
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? $"+party/invite {who}" : $"+party/invite {pid} {who}";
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

        /// <summary>Without a role the member has none any more.</summary>
        public static string BuildPartyRoleCommand(string rawPlayer, string rawRole, string partyId)
        {
            string who = ExtractPartyActorTarget(rawPlayer);
            if (string.IsNullOrEmpty(who)) return string.Empty;
            string role = (rawRole ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(role) && !RxSafeLabel.IsMatch(role)) return string.Empty;
            string pid = StripNumericId(partyId);
            return string.IsNullOrEmpty(pid) ? string.Empty : $"+party/role {pid} {who}={role}";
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
    }
}
