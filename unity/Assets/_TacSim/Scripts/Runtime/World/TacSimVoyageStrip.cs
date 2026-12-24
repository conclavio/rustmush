using System;

namespace TacSim.World
{
    /// <summary>
    /// The strip that says where the ship is that the player is aboard, from `port.trade` `ship` (doc 53 unit CL.32). Its
    /// twins are the web's `voyageStrip.ts` and the terminal's `voyage_strip.rs`, and `fixtures/voyage_strip.json` has the
    /// same words for all three.
    /// </summary>
    public static class TacSimVoyageStrip
    {
        /// <summary>The words that `berth_state` can be. Any other is unknown to this client.</summary>
        public static string KnownBerthState(string word)
        {
            switch (word)
            {
                case "docked":
                case "settled":
                case "under_way":
                case "free_flight":
                case "elsewhere":
                    return word;
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// Where she is, and apart from it when she arrives, for a window with a line for each. It never takes a ship that has
        /// stopped for one that arrived, and says so when the place is unknown.
        /// </summary>
        public static (string Place, string Arrival) Words(TacSimTradeAndShipState ship, float unscaledTimeS)
        {
            string bound = string.IsNullOrEmpty(ship.VoyageDestination) ? string.Empty : $" for {ship.VoyageDestination}";
            string At(string words) => string.IsNullOrEmpty(ship.ShipPortName) ? words : $"{words} at {ship.ShipPortName}";
            switch (ship.BerthState)
            {
                case "docked":
                case "settled":
                    if (!ship.IsVoyageDeparting) return (At(ship.BerthState == "docked" ? "Docked" : "Settled on the pad"), string.Empty);
                    return (ship.IsLaunchHeld == true ? $"{At("Held")}, cleared{bound}" : $"Cleared{bound}", string.Empty);
                case "under_way":
                    if (!ship.IsVoyageUnderWay) return ("Under way", string.Empty);
                    string leg = ship.VoyageLeg > 0 && ship.VoyageTotalLegs > 0 ? $" · leg {ship.VoyageLeg} of {ship.VoyageTotalLegs}" : string.Empty;
                    return ($"Under way{bound}{leg}", Arrives(ship, unscaledTimeS));
                case "free_flight":
                    return ("In free flight", string.Empty);
                case "elsewhere":
                    return ("Stopped, at no port and on no passage", string.Empty);
                default:
                    return ("Where she is: unknown", string.Empty);
            }
        }

        public static string Line(TacSimTradeAndShipState ship, float unscaledTimeS)
        {
            var (place, arrival) = Words(ship, unscaledTimeS);
            return arrival.Length > 0 ? $"{place} · {arrival}" : place;
        }

        private static string Arrives(TacSimTradeAndShipState ship, float unscaledTimeS)
        {
            long left = ship.GetRemainingRealSeconds(unscaledTimeS);
            if (left > 0L) return $"arrives in {TacSimTradeAndShipState.FormatRealCountdown(left)}";
            if (left == 0L) return "due now";
            return string.IsNullOrEmpty(ship.VoyageEtaIcDays) ? "arrival time unknown" : $"arrives in {ship.VoyageEtaIcDays} IC days";
        }
    }
}
