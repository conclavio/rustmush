using System;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public enum EndUserRegistryStatus
    {
        Unknown = 0,
        Closed = 1,
        Unlisted = 2,
        Registered = 3,
        Suspended = 4
    }

    public sealed class ComplianceAndTicketsSnapshot
    {
        public EndUserRegistryStatus EndUserStatus = EndUserRegistryStatus.Unknown;
        public string EndUserAccountId = string.Empty;
        public string EndUserFeeText = string.Empty;
        public string EndUserMessage = string.Empty;
        public bool EndUserPreviewArmed;
    }

    /// <summary>
    /// Wave R: Pure, headless-testable state collector for the Class III End-User Registry (`+enduser`,
    /// `+enduser/apply [go]`), until it is a section of a feed (doc 53c unit CL.36), and the commands of the desk beside it:
    /// a fine is paid (`+debts/pay`), and a request is filed and answered (`+request`, `+job/comment`).
    /// </summary>
    public sealed class TacSimComplianceAndTicketsState
    {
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

        private readonly ComplianceAndTicketsSnapshot _snapshot = new ComplianceAndTicketsSnapshot();

        public ComplianceAndTicketsSnapshot Snapshot => _snapshot;

        public void Reset()
        {
            _snapshot.EndUserStatus = EndUserRegistryStatus.Unknown;
            _snapshot.EndUserAccountId = string.Empty;
            _snapshot.EndUserFeeText = string.Empty;
            _snapshot.EndUserMessage = string.Empty;
            _snapshot.EndUserPreviewArmed = false;
        }

        public static string BuildPayFineCommand(string fineId)
        {
            string id = TacSimSquadAndLogCommands.StripNumericId(fineId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"+debts/pay #{id}";
        }

        public static string BuildEndUserApplyCommand(bool confirm)
        {
            return confirm ? "+enduser/apply go" : "+enduser/apply";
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
            string id = TacSimSquadAndLogCommands.StripNumericId(jobId);
            if (string.IsNullOrEmpty(id)) return string.Empty;
            string body = (rawComment ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (string.IsNullOrEmpty(body) || body.Length > 500) return string.Empty;
            return $"+job/comment #{id}={body}";
        }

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
            string trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed)) return false;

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

            return false;
        }
    }
}
