using System.Text.RegularExpressions;

namespace TacSim.UI
{
    /// <summary>
    /// The commands of the seats of an operation, which `campaign` shows (`TacSimCampaignFeeds.cs`), those of a journey, a watch
    /// and an order to wait, which `atlas.travel` shows (`TacSimTravelFeeds.cs`), and those of the orders beside the seats
    /// (+orders/ack, +order), which are a section of `port.network`.
    /// </summary>
    public static class TacSimTravelSeatsOrdersState
    {
        private static readonly Regex NumericRx = new Regex(@"(\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static string BuildTravelCancelCommand() => "+travel/cancel";

        /// <summary>With the whole name: `+stakeout` takes that before a part of another's.</summary>
        public static string BuildStakeoutStartCommand(string checkpoint)
        {
            string clean = SanitizeToken(checkpoint, int.MaxValue);
            return string.IsNullOrEmpty(clean) ? null : "+stakeout " + clean;
        }

        public static string BuildStakeoutEndCommand() => "+stakeout/end";

        public static string BuildInterceptCommand(string traveler)
        {
            string clean = SanitizeToken(traveler, 64);
            return string.IsNullOrEmpty(clean) ? null : "+intercept " + clean;
        }

        public static string BuildInterceptReleaseCommand(string traveler)
        {
            string clean = SanitizeToken(traveler, 64);
            return string.IsNullOrEmpty(clean) ? null : "+intercept/release " + clean;
        }

        public static string NormalizeOperationId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Match m = NumericRx.Match(raw.Trim());
            return m.Success && m.Groups[1].Value != "0" ? "op" + m.Groups[1].Value : null;
        }

        public static string NormalizeSeatId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            Match m = NumericRx.Match(raw.Trim());
            return m.Success && m.Groups[1].Value != "0" ? "seat" + m.Groups[1].Value : null;
        }

        public static string BuildSeatAcceptCommand(string opId, string seatId)
        {
            string op = NormalizeOperationId(opId);
            string seat = NormalizeSeatId(seatId);
            return op != null && seat != null ? "+seat/accept " + op + "/" + seat : null;
        }

        public static string BuildSeatActivateCommand(string opId, string seatId)
        {
            string op = NormalizeOperationId(opId);
            string seat = NormalizeSeatId(seatId);
            return op != null && seat != null ? "+seat/activate " + op + "/" + seat : null;
        }

        public static string BuildSeatLeaveCommand() => "+seat/leave";

        public static string BuildOrderIssueCommand(string recipient, string orderText)
        {
            string cleanRec = SanitizeToken(recipient, 64).Replace("=", string.Empty).Trim();
            string cleanBody = SanitizeToken(orderText, 300);
            if (string.IsNullOrEmpty(cleanRec) || string.IsNullOrEmpty(cleanBody)) return null;
            return "+order " + cleanRec + "=" + cleanBody;
        }

        public static string BuildOrderAckCommand(string envelopeId)
        {
            if (string.IsNullOrWhiteSpace(envelopeId)) return null;
            Match m = NumericRx.Match(envelopeId.Trim());
            return m.Success ? "+orders/ack #" + m.Groups[1].Value : null;
        }

        private static string SanitizeToken(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string cleaned = raw.Replace("\r", " ").Replace("\n", " ").Trim();
            if (cleaned.Length > maxLen) cleaned = cleaned.Substring(0, maxLen).Trim();
            return cleaned;
        }
    }
}
