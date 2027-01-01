using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// Where the ship is, as far as the solar chart can show it: what "here" is, and the way of a ship on its passage. The chart of a ship under way
    /// is still of a port that is not hers, and nobody says where a ship in free flight is.
    /// </summary>
    internal sealed class TacSimChartShip
    {
        /// <summary>What lies where the chart is of.</summary>
        internal enum Heres
        {
            You,
            /// <summary>The ship alone: the player stands in another port.</summary>
            Ship,
            /// <summary>Neither. The figures are of this port, and that is all.</summary>
            Nobody
        }

        internal Heres Here { get; private set; }
        /// <summary>It is on a passage. A ship that is cleared and lies at its berth still is not.</summary>
        internal bool IsUnderWay { get; private set; }
        /// <summary>The bodies of both ends in the picture, with a moon at its planet. Null for one that nobody knows.</summary>
        internal string From { get; private set; }
        internal string To { get; private set; }
        /// <summary>The name of the place ahead, as in `Stickney Yards, the port ahead`.</summary>
        internal string Ahead { get; private set; } = string.Empty;
        /// <summary>`port`, `site` or `belt`.</summary>
        internal string AheadKind { get; private set; } = "port";
        /// <summary>How much of its time is behind the ship. That is not the share of the way: it speeds up and brakes.</summary>
        internal float Part { get; private set; }
        internal string Name { get; private set; } = string.Empty;
        /// <summary>`4 h 00 min left`, or `arrival time unknown`.</summary>
        internal string Left { get; private set; } = string.Empty;
        /// <summary>`Under way for Stickney Yards · 4 h 00 min left · there 11:29 (18:29 UTC)`.</summary>
        internal string Says { get; private set; } = string.Empty;

        /// <param name="now">Of the clock that never stands still, in seconds.</param>
        internal static TacSimChartShip Of(TacSimTradeAndShipState trade, TacSimSolarChartFrame frame, float now, long nowUtc)
        {
            var ship = new TacSimChartShip();
            if (trade == null || frame == null) return ship;
            ship.IsUnderWay = trade.HasPassage && trade.IsVoyageUnderWay;
            ship.Here = HereOf(trade, frame);
            if (!ship.IsUnderWay) return ship;

            (ship.From, _, _) = EndOf(trade.VoyageOrigin, frame);
            (ship.To, ship.Ahead, ship.AheadKind) = EndOf(trade.VoyageDestination, frame);
            ship.Part = trade.GetVoyageProgress01(now);
            ship.Name = trade.ShipHullName.Length > 0 ? trade.ShipHullName : "The ship";
            long left = trade.GetRemainingRealSeconds(now);
            ship.Left = left > 0L ? TacSimJournalRows.Left(left) : left == 0L ? "due now" : trade.VoyageEtaIcDays.Length > 0 ? $"{trade.VoyageEtaIcDays} game days left" : "arrival time unknown";
            string way = ship.Ahead.Length > 0 ? $"Under way for {ship.Ahead}" : "Under way";
            ship.Says = left > 0L ? $"{way} · {ship.Left} · there {TacSimOwnTime.Clock(nowUtc + left)}" : $"{way} · {ship.Left}";
            return ship;
        }

        /// <summary>For the name in the sky and for the card, so that they never say two things.</summary>
        internal static Heres HereOf(TacSimTradeAndShipState trade, TacSimSolarChartFrame frame)
        {
            if (trade == null || frame == null) return Heres.You;
            string of = TacSimTradeAndShipState.VenueNamed(frame.Vantage.Port, out _), stands = TacSimTradeAndShipState.VenueNamed(trade.ActiveVenue, out _);
            if (stands.Length > 0 && (stands == of || of.Length == 0)) return Heres.You;
            return new TacSimChartStand(trade, null).IsAway ? Heres.Nobody : stands.Length > 0 ? Heres.Ship : Heres.You;
        }

        internal static string Words(Heres here) => here switch
        {
            Heres.You => "You are here",
            Heres.Ship => "The ship lies here",
            _ => "The chart starts here",
        };

        /// <summary>The body, the name and the kind of one end of a passage. The feed has its name, and a belt is no port.</summary>
        private static (string Body, string Name, string Kind) EndOf(string said, TacSimSolarChartFrame frame)
        {
            if (string.IsNullOrEmpty(said)) return (null, string.Empty, "port");
            string venue = TacSimTradeAndShipState.VenueNamed(said, out string label);
            if (TacSimReference.HasPort(venue)) return (InPicture(TacSimReference.BodyOfPort(venue), frame), label, TacSimReference.IsSite(venue) ? "site" : "port");
            var belt = TacSimReference.At("clusters").AsArray().Find(one => one.Str("label") == said || one.Str("id") == said);
            return belt != null ? (InPicture(belt.Str("anchor_body"), frame), belt.Str("label"), "belt") : (null, said, "port");
        }

        private static string InPicture(string body, TacSimSolarChartFrame frame)
        {
            string primary = frame.PrimaryBodyId(body);
            return frame.FindBody(primary) != null ? primary : null;
        }
    }
}
