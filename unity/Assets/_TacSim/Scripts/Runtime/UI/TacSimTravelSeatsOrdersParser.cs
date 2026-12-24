using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    public sealed class AtlasTravelRouteEntry
    {
        public string Place = string.Empty;
        public string Mode = "foot";
        public string Way = string.Empty;
        public string Eta = string.Empty;
        public string LeavesFrom = string.Empty;
        public bool IsStrandedEnd;
    }

    public sealed class ProxySeatOfferEntry
    {
        public string SeatId = string.Empty;
        public string OperationId = string.Empty;
        public string Station = string.Empty;
        public bool IsTaken;
        public bool IsAcceptedByMe;
    }

    public sealed class TravelSeatsOrdersSnapshot
    {
        // The roads out of here
        public string TravelNotice = string.Empty;
        public readonly List<AtlasTravelRouteEntry> Routes = new List<AtlasTravelRouteEntry>();

        // Proxy Seats
        public bool HasSeatsData;
        public string SeatsNotice = string.Empty;
        public string ActiveSeatId = string.Empty;
        public string ActiveSeatNpc = string.Empty;
        public string ActiveSeatStation = string.Empty;
        public readonly List<ProxySeatOfferEntry> Seats = new List<ProxySeatOfferEntry>();
    }

    /// <summary>
    /// Wave S pure parser, stateful line folder, and safe command builder for:
    /// - The roads out of here (+travel)
    /// - Proxy Seats & Crew Call (+seat/list, +seat/accept, +seat/decline, +seat/activate, +seat/leave)
    /// The commands of a journey, a watch and an order to wait are here too, which `atlas.travel` shows (`TacSimTravelFeeds.cs`),
    /// and those of the orders beside the seats (+orders/ack, +order), which are a section of `port.network`.
    /// </summary>
    public sealed class TacSimTravelSeatsOrdersState
    {
        private enum StreamMode
        {
            None = 0,
            TravelRoutes = 1,
            TravelStranded = 2,
            SeatsList = 3
        }

        private static readonly Regex RouteRowRx = new Regex(
            @"^(.+?)\s+by\s+(\S+)\s+via the\s+(.+?)\s+(moments|about\s+\d+\s+(?:seconds?|minutes?))(?:\s+\(leaves from\s+(.+?)\))?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex StrandedRowRx = new Regex(
            @"^(.+?)\s+(moments|about\s+\d+\s+(?:seconds?|minutes?))$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SeatRowRx = new Regex(
            @"^([A-Za-z0-9#_-]+)\s+[—-]+\s+operation\s+([A-Za-z0-9#_-]+),\s*station\s+`([^`]+)`(\s+\(taken\))?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SeatAcceptRx = new Regex(
            @"^You accept seat\s+([A-Za-z0-9#_-]+)\s+on operation\s+([A-Za-z0-9#_-]+)\.",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SeatDeclineRx = new Regex(
            @"^You decline seat\s+([A-Za-z0-9#_-]+)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SeatTakeRx = new Regex(
            @"^You take seat\s+([A-Za-z0-9#_-]+):\s*you now direct\s+(.+?)\s+at\s+`([^`]+)`\.",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex NumericRx = new Regex(@"(\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public TravelSeatsOrdersSnapshot Snapshot { get; } = new TravelSeatsOrdersSnapshot();
        private StreamMode _stream = StreamMode.None;
        // The seats this player held when a new list began. The server's list says "(taken)", not by whom.
        private readonly HashSet<string> _acceptedSeats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void Reset()
        {
            Snapshot.TravelNotice = string.Empty;
            Snapshot.Routes.Clear();

            Snapshot.HasSeatsData = false;
            Snapshot.SeatsNotice = string.Empty;
            Snapshot.ActiveSeatId = string.Empty;
            Snapshot.ActiveSeatNpc = string.Empty;
            Snapshot.ActiveSeatStation = string.Empty;
            Snapshot.Seats.Clear();

            _stream = StreamMode.None;
        }

        public static string BuildTravelDepartCommand(string place, string mode = null)
        {
            string cleanPlace = SanitizeToken(place, 64).Replace("/", string.Empty).Trim();
            if (string.IsNullOrEmpty(cleanPlace)) return null;
            string cleanMode = SanitizeToken(mode, 24).Replace("/", string.Empty).Replace(" ", string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(cleanMode))
                return "+travel " + cleanPlace;
            return "+travel " + cleanPlace + "/" + cleanMode;
        }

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

        public static string BuildSeatDeclineCommand(string opId, string seatId)
        {
            string op = NormalizeOperationId(opId);
            string seat = NormalizeSeatId(seatId);
            return op != null && seat != null ? "+seat/decline " + op + "/" + seat : null;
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
            bool indented = rawLine.StartsWith("  ", StringComparison.Ordinal);
            string trimmed = rawLine.Trim();

            // ---- Travel Options (+travel) ----
            if (trimmed == "You know no road out of here.")
            {
                Snapshot.Routes.Clear();
                Snapshot.TravelNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (trimmed == "From here you can travel to:")
            {
                Snapshot.Routes.Clear();
                Snapshot.TravelNotice = string.Empty;
                _stream = StreamMode.TravelRoutes;
                return true;
            }

            if (trimmed == "From here on the road you can go to:")
            {
                Snapshot.Routes.Clear();
                Snapshot.TravelNotice = "Stranded on the road — pick an end to continue.";
                _stream = StreamMode.TravelStranded;
                return true;
            }

            if (trimmed.StartsWith("+travel <place>", StringComparison.Ordinal))
            {
                if (_stream == StreamMode.TravelRoutes) _stream = StreamMode.None;
                return true;
            }

            if (indented && _stream == StreamMode.TravelRoutes)
            {
                Match rm = RouteRowRx.Match(trimmed);
                if (rm.Success)
                {
                    Snapshot.Routes.Add(new AtlasTravelRouteEntry
                    {
                        Place = rm.Groups[1].Value.Trim(),
                        Mode = rm.Groups[2].Value.Trim(),
                        Way = rm.Groups[3].Value.Trim(),
                        Eta = rm.Groups[4].Value.Trim(),
                        LeavesFrom = rm.Groups[5].Success ? rm.Groups[5].Value.Trim() : string.Empty,
                        IsStrandedEnd = false
                    });
                    return true;
                }
            }

            if (indented && _stream == StreamMode.TravelStranded)
            {
                Match sm = StrandedRowRx.Match(trimmed);
                if (sm.Success)
                {
                    Snapshot.Routes.Add(new AtlasTravelRouteEntry
                    {
                        Place = sm.Groups[1].Value.Trim(),
                        Mode = "foot",
                        Way = "current road",
                        Eta = sm.Groups[2].Value.Trim(),
                        IsStrandedEnd = true
                    });
                    return true;
                }
            }

            // ---- Proxy Seats (+seat/*) ----
            if (trimmed == "No seats are offered to you." || trimmed == "No seats are offered.")
            {
                Snapshot.HasSeatsData = true;
                Snapshot.Seats.Clear();
                Snapshot.SeatsNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (trimmed == "Seats offered to you:")
            {
                Snapshot.HasSeatsData = true;
                _acceptedSeats.Clear();
                foreach (var seat in Snapshot.Seats)
                    if (seat.IsAcceptedByMe) _acceptedSeats.Add($"{seat.OperationId}/{seat.SeatId}");
                Snapshot.Seats.Clear();
                Snapshot.SeatsNotice = string.Empty;
                _stream = StreamMode.SeatsList;
                return true;
            }

            if (indented && _stream == StreamMode.SeatsList)
            {
                Match sr = SeatRowRx.Match(trimmed);
                if (sr.Success)
                {
                    string seatId = sr.Groups[1].Value.Trim();
                    string opId = sr.Groups[2].Value.Trim();
                    bool taken = sr.Groups[4].Success;
                    Snapshot.Seats.Add(new ProxySeatOfferEntry
                    {
                        SeatId = seatId,
                        OperationId = opId,
                        Station = sr.Groups[3].Value.Trim(),
                        IsTaken = taken,
                        IsAcceptedByMe = taken && _acceptedSeats.Contains($"{opId}/{seatId}")
                    });
                    return true;
                }
            }

            Match sa = SeatAcceptRx.Match(trimmed);
            if (sa.Success)
            {
                string seatId = sa.Groups[1].Value.Trim();
                string opId = sa.Groups[2].Value.Trim();
                Snapshot.HasSeatsData = true;
                Snapshot.SeatsNotice = trimmed;
                bool updated = false;
                for (int i = 0; i < Snapshot.Seats.Count; i++)
                {
                    if (string.Equals(Snapshot.Seats[i].SeatId, seatId, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(Snapshot.Seats[i].OperationId, opId, StringComparison.OrdinalIgnoreCase))
                    {
                        Snapshot.Seats[i].IsTaken = true;
                        Snapshot.Seats[i].IsAcceptedByMe = true;
                        updated = true;
                    }
                }
                if (!updated)
                {
                    Snapshot.Seats.Add(new ProxySeatOfferEntry
                    {
                        SeatId = seatId,
                        OperationId = opId,
                        Station = "assigned",
                        IsTaken = true,
                        IsAcceptedByMe = true
                    });
                }
                _stream = StreamMode.None;
                return true;
            }

            Match sd = SeatDeclineRx.Match(trimmed);
            if (sd.Success)
            {
                string seatId = sd.Groups[1].Value.Trim();
                Snapshot.SeatsNotice = trimmed;
                Snapshot.Seats.RemoveAll(s => string.Equals(s.SeatId, seatId, StringComparison.OrdinalIgnoreCase));
                _stream = StreamMode.None;
                return true;
            }

            Match st = SeatTakeRx.Match(trimmed);
            if (st.Success)
            {
                Snapshot.ActiveSeatId = st.Groups[1].Value.Trim();
                Snapshot.ActiveSeatNpc = st.Groups[2].Value.Trim();
                Snapshot.ActiveSeatStation = st.Groups[3].Value.Trim();
                Snapshot.SeatsNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (trimmed == "You leave the seat; its declared controller takes it back." ||
                trimmed == "You are driving no seat.")
            {
                Snapshot.ActiveSeatId = string.Empty;
                Snapshot.ActiveSeatNpc = string.Empty;
                Snapshot.ActiveSeatStation = string.Empty;
                Snapshot.SeatsNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (!indented)
            {
                _stream = StreamMode.None;
            }
            return false;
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
