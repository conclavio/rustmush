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

    public sealed class AtlasCheckpointEntry
    {
        public string Name = string.Empty;
        public string Way = string.Empty;
    }

    public sealed class ProxySeatOfferEntry
    {
        public string SeatId = string.Empty;
        public string OperationId = string.Empty;
        public string Station = string.Empty;
        public bool IsTaken;
        public bool IsAcceptedByMe;
    }

    public sealed class OrderEnvelopeEntry
    {
        public string Id = string.Empty;
        public bool IsOutbound;
        public int Revision;
        public string State = string.Empty;
        public string Hops = string.Empty;
        public string Age = string.Empty;
        public string Source = string.Empty;
        public string Payload = string.Empty;
        public bool CanAcknowledge => !IsOutbound && string.Equals(State, "Delivered", StringComparison.OrdinalIgnoreCase);
    }

    public sealed class StandingOrderEntry
    {
        public int Revision;
        public string Payload = string.Empty;
        public string Source = string.Empty;
    }

    public sealed class TravelSeatsOrdersSnapshot
    {
        // Travel & Stakeout
        public bool HasTravelStatus;
        public bool IsTraveling;
        public bool IsAboardCarrier;
        public bool IsStranded;
        public bool IsHeld;
        public string TravelStatusText = string.Empty;
        public string StandingVehicle = string.Empty;
        public string TravelNotice = string.Empty;
        public readonly List<AtlasTravelRouteEntry> Routes = new List<AtlasTravelRouteEntry>();

        public string ActiveWatchCheckpoint = string.Empty;
        public string ActiveWatchWay = string.Empty;
        public string WatchNotice = string.Empty;
        public readonly List<AtlasCheckpointEntry> Checkpoints = new List<AtlasCheckpointEntry>();

        public string HeldTarget = string.Empty;
        public string PendingInterceptTarget = string.Empty;
        public string InterceptNotice = string.Empty;

        // Proxy Seats
        public bool HasSeatsData;
        public string SeatsNotice = string.Empty;
        public string ActiveSeatId = string.Empty;
        public string ActiveSeatNpc = string.Empty;
        public string ActiveSeatStation = string.Empty;
        public readonly List<ProxySeatOfferEntry> Seats = new List<ProxySeatOfferEntry>();

        // Standing Orders & Envelopes
        public bool HasOrdersData;
        public string OrdersNotice = string.Empty;
        public readonly List<StandingOrderEntry> StandingOrders = new List<StandingOrderEntry>();
        public readonly List<OrderEnvelopeEntry> Envelopes = new List<OrderEnvelopeEntry>();
    }

    /// <summary>
    /// Wave S pure parser, stateful line folder, and safe command builder for:
    /// - Atlas Travel, Checkpoint Watch & Interception (+travel, +travel/status, +stakeout, +intercept)
    /// - Proxy Seats & Crew Call (+seat/list, +seat/accept, +seat/decline, +seat/activate, +seat/leave)
    /// - Standing Orders & Command Envelopes (+orders, +orders/ack, +order)
    /// </summary>
    public sealed class TacSimTravelSeatsOrdersState
    {
        private enum StreamMode
        {
            None = 0,
            TravelRoutes = 1,
            TravelStranded = 2,
            StakeoutList = 3,
            SeatsList = 4,
            OrdersList = 5
        }

        private static readonly Regex StandingVehicleRx = new Regex(
            @"^The\s+(.+?)\s+stands here;\s*board it and it will take you\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex RouteRowRx = new Regex(
            @"^(.+?)\s+by\s+(\S+)\s+via the\s+(.+?)\s+(moments|about\s+\d+\s+(?:seconds?|minutes?))(?:\s+\(leaves from\s+(.+?)\))?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex StrandedRowRx = new Regex(
            @"^(.+?)\s+(moments|about\s+\d+\s+(?:seconds?|minutes?))$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex AboardCarrierRx = new Regex(
            @"^You are aboard the\s+(.+?),\s*under way:\s*leg\s+(\d+)\s+of\s+(\d+),\s*bound for\s+(.+?);\s*it arrives in\s+(.+?)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex AboardVehicleRx = new Regex(
            @"^You are aboard the\s+(.+?):\s*(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex StrandedStatusRx = new Regex(
            @"^You are stopped on the\s+(.+?),\s*(\d+)\s+checkpoints?\s+along;",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex OnRoadStatusRx = new Regex(
            @"^(?:On the\s+.+?,\s*past\s+.+?;|At the end of the\s+.+\.)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex HeldStatusRx = new Regex(
            @"^(.+?)\s+is stopped at\s+(.+?)\s+by\s+(.+?)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex CheckpointRowRx = new Regex(
            @"^(.+?)\s+on the\s+(.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SettleWatchRx = new Regex(
            @"^You settle in at\s+(.+?)\.\s*Anything that comes along the\s+(.+?)\s+stops in front of you;",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex HoldTargetRx = new Regex(
            @"^You hold the\s+(.+?)\s+here\s+\(\+intercept/release lets it go\)\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex WaitTargetRx = new Regex(
            @"^You wait for the\s+(.+?):\s*if it comes this way,\s*you stop it\.$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ReleaseHoldRx = new Regex(
            @"^You (?:let the|release the hold on the)\s+(.+?)\s*(?:go on\.|go\.|\.)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex StopWaitingRx = new Regex(
            @"^You stop waiting for the\s+(.+?)\.$",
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

        private static readonly Regex OutboundEnvelopeRx = new Regex(
            @"^->\s+#(\d+)\s+rev\s+(\d+)\s+([A-Za-z]+)\s+age\s+(\S+)\s+from\s+(.+?)\s{2,}""(.*)""$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex InboundEnvelopeRx = new Regex(
            @"^<-\s+#(\d+)\s+rev\s+(\d+)\s+([A-Za-z]+)\s+hops\s+(\d+/\d+)\s+age\s+(\S+)\s+from\s+(.+?)\s{2,}""(.*)""$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex StandingOrderRx = new Regex(
            @"^Standing order:\s*revision\s+(\d+)\s+[—-]+\s+""(.*)""\s+\(from\s+(.+?)\)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex OrderQueuedRx = new Regex(
            @"^Queued revision\s+(\d+)\s+to\s+(.+?)\s+as envelope\s+#(\d+)\.",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex AckQueuedRx = new Regex(
            @"^(?:Acknowledgement queued as|Already acknowledged;)\s+envelope\s+#(\d+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex NumericRx = new Regex(@"(\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public TravelSeatsOrdersSnapshot Snapshot { get; } = new TravelSeatsOrdersSnapshot();
        private StreamMode _stream = StreamMode.None;
        private bool _freshOrdersPending;
        // The seats this player held when a new list began. The server's list says "(taken)", not by whom.
        private readonly HashSet<string> _acceptedSeats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public void Reset()
        {
            Snapshot.HasTravelStatus = false;
            Snapshot.IsTraveling = false;
            Snapshot.IsAboardCarrier = false;
            Snapshot.IsStranded = false;
            Snapshot.IsHeld = false;
            Snapshot.TravelStatusText = string.Empty;
            Snapshot.StandingVehicle = string.Empty;
            Snapshot.TravelNotice = string.Empty;
            Snapshot.Routes.Clear();

            Snapshot.ActiveWatchCheckpoint = string.Empty;
            Snapshot.ActiveWatchWay = string.Empty;
            Snapshot.WatchNotice = string.Empty;
            Snapshot.Checkpoints.Clear();

            Snapshot.HeldTarget = string.Empty;
            Snapshot.PendingInterceptTarget = string.Empty;
            Snapshot.InterceptNotice = string.Empty;

            Snapshot.HasSeatsData = false;
            Snapshot.SeatsNotice = string.Empty;
            Snapshot.ActiveSeatId = string.Empty;
            Snapshot.ActiveSeatNpc = string.Empty;
            Snapshot.ActiveSeatStation = string.Empty;
            Snapshot.Seats.Clear();

            Snapshot.HasOrdersData = false;
            Snapshot.OrdersNotice = string.Empty;
            Snapshot.StandingOrders.Clear();
            Snapshot.Envelopes.Clear();

            _stream = StreamMode.None;
            _freshOrdersPending = false;
        }

        public void PrepareFreshOrdersQuery()
        {
            _freshOrdersPending = true;
            _stream = StreamMode.OrdersList;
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

        public static string BuildStakeoutStartCommand(string checkpoint)
        {
            string clean = SanitizeToken(checkpoint, 64);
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
                Snapshot.StandingVehicle = string.Empty;
                Snapshot.TravelNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            Match sv = StandingVehicleRx.Match(trimmed);
            if (sv.Success)
            {
                Snapshot.StandingVehicle = sv.Groups[1].Value.Trim();
                Snapshot.TravelNotice = trimmed;
                return true;
            }

            if (trimmed == "From here you can travel to:")
            {
                Snapshot.Routes.Clear();
                Snapshot.StandingVehicle = string.Empty;
                Snapshot.TravelNotice = string.Empty;
                _stream = StreamMode.TravelRoutes;
                return true;
            }

            if (trimmed == "From here on the road you can go to:")
            {
                Snapshot.Routes.Clear();
                Snapshot.StandingVehicle = string.Empty;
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

            // ---- Travel Status (+travel/status) ----
            if (trimmed == "You are not traveling.")
            {
                Snapshot.HasTravelStatus = true;
                Snapshot.IsTraveling = false;
                Snapshot.IsAboardCarrier = false;
                Snapshot.IsStranded = false;
                Snapshot.IsHeld = false;
                Snapshot.TravelStatusText = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (AboardCarrierRx.IsMatch(trimmed))
            {
                Snapshot.HasTravelStatus = true;
                Snapshot.IsTraveling = true;
                Snapshot.IsAboardCarrier = true;
                Snapshot.IsStranded = false;
                Snapshot.IsHeld = false;
                Snapshot.TravelStatusText = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (AboardVehicleRx.IsMatch(trimmed))
            {
                Snapshot.HasTravelStatus = true;
                Snapshot.IsTraveling = true;
                Snapshot.IsAboardCarrier = false;
                Snapshot.IsStranded = false;
                Snapshot.IsHeld = trimmed.Contains("is stopped at");
                Snapshot.TravelStatusText = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (StrandedStatusRx.IsMatch(trimmed))
            {
                Snapshot.HasTravelStatus = true;
                Snapshot.IsTraveling = false;
                Snapshot.IsAboardCarrier = false;
                Snapshot.IsStranded = true;
                Snapshot.IsHeld = false;
                Snapshot.TravelStatusText = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (OnRoadStatusRx.IsMatch(trimmed))
            {
                Snapshot.HasTravelStatus = true;
                Snapshot.IsTraveling = true;
                Snapshot.IsAboardCarrier = false;
                Snapshot.IsStranded = false;
                Snapshot.IsHeld = false;
                Snapshot.TravelStatusText = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (HeldStatusRx.IsMatch(trimmed))
            {
                Snapshot.HasTravelStatus = true;
                Snapshot.IsTraveling = true;
                Snapshot.IsAboardCarrier = false;
                Snapshot.IsStranded = false;
                Snapshot.IsHeld = true;
                Snapshot.TravelStatusText = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            // ---- Checkpoint Watch (+stakeout) ----
            if (trimmed == "No road out of here has a checkpoint you could watch.")
            {
                Snapshot.Checkpoints.Clear();
                Snapshot.WatchNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (trimmed == "Checkpoints you could watch from here:")
            {
                Snapshot.Checkpoints.Clear();
                Snapshot.WatchNotice = string.Empty;
                _stream = StreamMode.StakeoutList;
                return true;
            }

            if (trimmed.StartsWith("+stakeout <checkpoint>", StringComparison.Ordinal))
            {
                if (_stream == StreamMode.StakeoutList) _stream = StreamMode.None;
                return true;
            }

            if (indented && _stream == StreamMode.StakeoutList)
            {
                Match cm = CheckpointRowRx.Match(trimmed);
                if (cm.Success)
                {
                    Snapshot.Checkpoints.Add(new AtlasCheckpointEntry
                    {
                        Name = cm.Groups[1].Value.Trim(),
                        Way = cm.Groups[2].Value.Trim()
                    });
                    return true;
                }
            }

            Match sw = SettleWatchRx.Match(trimmed);
            if (sw.Success)
            {
                Snapshot.ActiveWatchCheckpoint = sw.Groups[1].Value.Trim();
                Snapshot.ActiveWatchWay = sw.Groups[2].Value.Trim();
                Snapshot.WatchNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            if (trimmed == "You give up the watch.")
            {
                Snapshot.ActiveWatchCheckpoint = string.Empty;
                Snapshot.ActiveWatchWay = string.Empty;
                Snapshot.WatchNotice = trimmed;
                _stream = StreamMode.None;
                return true;
            }

            // ---- Intercept (+intercept) ----
            Match ht = HoldTargetRx.Match(trimmed);
            if (ht.Success)
            {
                Snapshot.HeldTarget = ht.Groups[1].Value.Trim();
                Snapshot.InterceptNotice = trimmed;
                return true;
            }

            Match wt = WaitTargetRx.Match(trimmed);
            if (wt.Success)
            {
                Snapshot.PendingInterceptTarget = wt.Groups[1].Value.Trim();
                Snapshot.InterceptNotice = trimmed;
                return true;
            }

            Match rh = ReleaseHoldRx.Match(trimmed);
            if (rh.Success)
            {
                Snapshot.HeldTarget = string.Empty;
                Snapshot.InterceptNotice = trimmed;
                return true;
            }

            Match stw = StopWaitingRx.Match(trimmed);
            if (stw.Success)
            {
                Snapshot.PendingInterceptTarget = string.Empty;
                Snapshot.InterceptNotice = trimmed;
                return true;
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

            // ---- Standing Orders & Envelopes (+orders / +order) ----
            if (trimmed == "No traffic.")
            {
                Snapshot.HasOrdersData = true;
                Snapshot.Envelopes.Clear();
                Snapshot.StandingOrders.Clear();
                Snapshot.OrdersNotice = trimmed;
                _freshOrdersPending = false;
                _stream = StreamMode.None;
                return true;
            }

            Match outEnv = OutboundEnvelopeRx.Match(trimmed);
            if (outEnv.Success)
            {
                FlushPendingOrdersIfNeeded();
                Snapshot.HasOrdersData = true;
                Snapshot.OrdersNotice = string.Empty;
                UpsertEnvelope(new OrderEnvelopeEntry
                {
                    Id = outEnv.Groups[1].Value,
                    IsOutbound = true,
                    Revision = ParseIntSafe(outEnv.Groups[2].Value),
                    State = outEnv.Groups[3].Value,
                    Age = outEnv.Groups[4].Value,
                    Source = outEnv.Groups[5].Value.Trim(),
                    Payload = outEnv.Groups[6].Value
                });
                return true;
            }

            Match inEnv = InboundEnvelopeRx.Match(trimmed);
            if (inEnv.Success)
            {
                FlushPendingOrdersIfNeeded();
                Snapshot.HasOrdersData = true;
                Snapshot.OrdersNotice = string.Empty;
                UpsertEnvelope(new OrderEnvelopeEntry
                {
                    Id = inEnv.Groups[1].Value,
                    IsOutbound = false,
                    Revision = ParseIntSafe(inEnv.Groups[2].Value),
                    State = inEnv.Groups[3].Value,
                    Hops = inEnv.Groups[4].Value,
                    Age = inEnv.Groups[5].Value,
                    Source = inEnv.Groups[6].Value.Trim(),
                    Payload = inEnv.Groups[7].Value
                });
                return true;
            }

            Match so = StandingOrderRx.Match(trimmed);
            if (so.Success)
            {
                FlushPendingOrdersIfNeeded();
                Snapshot.HasOrdersData = true;
                Snapshot.OrdersNotice = string.Empty;
                UpsertStandingOrder(new StandingOrderEntry
                {
                    Revision = ParseIntSafe(so.Groups[1].Value),
                    Payload = so.Groups[2].Value,
                    Source = so.Groups[3].Value.Trim()
                });
                return true;
            }

            if (OrderQueuedRx.IsMatch(trimmed) || AckQueuedRx.IsMatch(trimmed))
            {
                Snapshot.OrdersNotice = trimmed;
                return true;
            }

            if (!indented)
            {
                _stream = StreamMode.None;
            }
            return false;
        }

        private void FlushPendingOrdersIfNeeded()
        {
            if (!_freshOrdersPending) return;
            _freshOrdersPending = false;
            Snapshot.Envelopes.Clear();
            Snapshot.StandingOrders.Clear();
        }

        private void UpsertEnvelope(OrderEnvelopeEntry entry)
        {
            for (int i = 0; i < Snapshot.Envelopes.Count; i++)
            {
                if (Snapshot.Envelopes[i].Id == entry.Id)
                {
                    Snapshot.Envelopes[i] = entry;
                    return;
                }
            }
            Snapshot.Envelopes.Add(entry);
        }

        private void UpsertStandingOrder(StandingOrderEntry entry)
        {
            for (int i = 0; i < Snapshot.StandingOrders.Count; i++)
            {
                if (string.Equals(Snapshot.StandingOrders[i].Source, entry.Source, StringComparison.OrdinalIgnoreCase))
                {
                    Snapshot.StandingOrders[i] = entry;
                    return;
                }
            }
            Snapshot.StandingOrders.Add(entry);
        }

        private static int ParseIntSafe(string s) => int.TryParse(s, out int v) ? v : 0;

        private static string SanitizeToken(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string cleaned = raw.Replace("\r", " ").Replace("\n", " ").Trim();
            if (cleaned.Length > maxLen) cleaned = cleaned.Substring(0, maxLen).Trim();
            return cleaned;
        }
    }
}
