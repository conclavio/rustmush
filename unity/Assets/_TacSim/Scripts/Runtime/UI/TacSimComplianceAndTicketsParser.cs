namespace TacSim.UI
{
    /// <summary>
    /// The commands of the World window's desk of records: a fine is paid (`+debts/pay`), and a request is filed and
    /// answered (`+request`, `+job/comment`).
    /// </summary>
    public static class TacSimComplianceAndTicketsState
    {
        public static string BuildPayFineCommand(string fineId)
        {
            string id = TacSimSquadAndLogCommands.StripNumericId(fineId);
            return string.IsNullOrEmpty(id) ? string.Empty : $"+debts/pay #{id}";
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
    }
}
