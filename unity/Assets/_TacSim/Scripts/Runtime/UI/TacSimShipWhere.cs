using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// Where a ship is, in words for the line behind its name: of the ship of `port.trade`, and of every ship of the player in `hulls` of `port.fleet`. So
    /// the cargo window and the dossier say the same of one ship. The strip of the voyage has words of its own, which three clients share. Pure.
    /// </summary>
    internal sealed class TacSimShipWhere
    {
        /// <summary>`docked at Ceres Freeport, cleared for Ahuna Flank`, or empty while nobody told.</summary>
        internal string Where { get; private set; } = string.Empty;
        /// <summary>What goes on with the ship besides that: `docking`, `wrecked`, `for sale`.</summary>
        internal IReadOnlyList<string> Besides { get; private set; } = Array.Empty<string>();
        /// <summary>Why its passage stopped, in the words of the server, or null.</summary>
        internal string StoppedText { get; private set; }

        /// <summary>All of the line.</summary>
        internal string Words => string.Join(" · ", new[] { Where }.Concat(Besides).Where(words => words.Length > 0));

        /// <summary>The ship of `port.trade`.</summary>
        /// <param name="now">In unscaled seconds.</param>
        internal static TacSimShipWhere Of(TacSimTradeAndShipState trade, float now, bool isForSale = false) => new TacSimShipWhere
        {
            Where = WhereIs(trade.BerthState, trade.ShipPortName, trade.VoyageDestination, trade.IsVoyageDeparting, trade.IsVoyageUnderWay, trade.SecondsUntilArrival(now), TacSimHelmWords.GameDays(trade)),
            Besides = isForSale ? new[] { ForSale } : Array.Empty<string>(),
        };

        /// <summary>A row of `hulls`.</summary>
        /// <param name="passed">The real seconds since the answer came.</param>
        /// <param name="space">What the cockpit says, or null. It is about the ship that the player stands in, so it counts for that one alone.</param>
        internal static TacSimShipWhere Of(JsonNode row, JsonNode frame, double passed, SpaceFlightController space = null, bool isForSale = false)
        {
            var passage = row["voyage"]["passage"];
            string status = passage.Str("status", string.Empty), stopped = row["voyage"].Str("stopped_text", null);
            double? left = passage.IsObject ? TacSimTravelFeeds.SecondsTo(passage["arrival_ic"], frame["now_ic"], TacSimIcRate.Now, passed) : null;
            var besides = new List<string>();
            if (space != null && IsStoodIn(row))
            {
                if (space.IsDockingActive) besides.Add("docking");
                if (space.IsHullWrecked) besides.Add("wrecked");
            }
            if (isForSale) besides.Add(ForSale);
            return new TacSimShipWhere
            {
                Where = WhereIs(row.Str("berth_state", string.Empty), row.Str("port_name", string.Empty), passage.Str("to_port_name", string.Empty), status == "departing", status == "under_way", left is { } seconds ? (long)Math.Floor(seconds) : (long?)null, null),
                Besides = besides, StoppedText = stopped == null ? null : TacSimOwnTime.Said(stopped, frame.Long("now_utc", 0)),
            };
        }

        /// <summary>The player commands this ship and is aboard it, so the cockpit that the client is told of is that of this ship.</summary>
        internal static bool IsStoodIn(JsonNode row) => row.Bool("is_commanded") && row.Bool("aboard");

        private const string ForSale = "for sale";

        private static string WhereIs(string berth, string port, string bound, bool isDeparting, bool isUnderWay, long? secondsLeft, string gameDays)
        {
            string to = bound.Length > 0 ? $" for {bound}" : string.Empty, at = port.Length > 0 ? $" at {port}" : string.Empty;
            switch (berth)
            {
                case "docked":
                case "settled": return $"{(berth == "docked" ? "docked" : "settled on the pad")}{at}{(isDeparting ? $", cleared{to}" : string.Empty)}";
                case "under_way":
                    string left = secondsLeft is { } seconds ? seconds > 0L ? $", {TacSimHelmWords.TimeLeft(seconds)} left" : $", {TacSimHelmWords.DueNow}" : gameDays != null ? $", {gameDays} left" : string.Empty;
                    return isUnderWay ? $"under way{to}{left}" : "under way";
                case "free_flight": return "in free flight";
                case "elsewhere": return "stopped, at no port and on no passage";
                default: return berth.Replace('_', ' ');
            }
        }

        /// <summary>A ship with an open offer on the market, among what the player has listed (`my_listings`).</summary>
        internal static bool IsForSale(PortSectionView listings, string hullId)
        {
            string ship = TacSimTradeAndShipState.NormalizeHullRef(hullId);
            return ship.Length > 0 && TacSimFeedWords.Rows(listings.Data).Exists(row =>
                row.Bool("is_open") && row.Str("side") == "ask" && TacSimTradeAndShipState.NormalizeHullRef(row.Str("object_id", string.Empty)) == ship);
        }
    }
}
