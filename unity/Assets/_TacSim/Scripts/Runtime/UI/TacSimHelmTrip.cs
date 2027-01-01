using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The trip that the panel of the helm is about: the one that the player picked, or else the next departure of the filed sailing plan. The port of
    /// a quest is none, and neither is the only place of a berth: nobody picked it.
    /// </summary>
    internal sealed class TacSimHelmTrip
    {
        internal enum From { Picked, Plan }

        internal string Venue, Name;
        internal From Source;
        /// <summary>What the trip takes, as it is picked on the page Departure, or as the filed order has it. Never null: without figures it says why.</summary>
        internal TacSimPassage Passage;

        /// <summary>
        /// `port.trade` has the ship on its way or at no port, while the cockpit says already that it lies somewhere. Until the two agree nobody knows
        /// the berth, and a trip from there could be to the port that was just reached.
        /// </summary>
        internal static bool IsBerthOpen(TacSimTradeAndShipState trade) => trade != null && (!trade.AtBerth || trade.IsVoyageUnderWay);

        /// <summary>The port of the trip and who named it, or null without one. It asks the server for nothing.</summary>
        internal static (string Venue, From Source)? VenueOf(TacSimHudController hud)
        {
            var trade = hud.Trade;
            if (trade == null || IsBerthOpen(trade)) return null;
            if (!string.IsNullOrEmpty(trade.PickedTrip) && trade.PickedTrip != trade.PlanningPort) return (trade.PickedTrip, From.Picked);
            // A plan that was filed elsewhere can begin with the way to this berth, and that is no trip from here.
            return DepartureOf(hud) is { } filed && filed.To != trade.PlanningPort ? (filed.To, From.Plan) : ((string, From)?)null;
        }

        /// <summary>The first departure on the filed plan that is not over, or null.</summary>
        private static TacSimDeparting DepartureOf(TacSimHudController hud) =>
            hud.SailingPlan.Steps.Find(step => step.What.Str("kind") == "depart") is { } step ? TacSimDeparting.Of(step.What) : null;

        internal static TacSimHelmTrip Of(TacSimHudController hud)
        {
            if (!(VenueOf(hud) is { } to)) return null;
            var (trade, filed) = (hud.Trade, to.Source == From.Plan ? DepartureOf(hud) : null);
            string name = filed?.Name ?? trade.Passages.Ports?.Find(port => port.Venue == to.Venue)?.Name;
            return new TacSimHelmTrip
            {
                Venue = to.Venue, Source = to.Source, Name = string.IsNullOrEmpty(name) ? TacSimTradeAndShipState.FormatArrivalPortDisplayName(to.Venue) : name,
                // The server would only refuse a question for a place that it does not clear the ship for.
                Passage = !trade.HasPassage && !trade.Passages.CanClearFor(to.Venue) ? new TacSimPassage { Reason = trade.Passages.WhyNoPlaces ?? TacSimChartActs.NoPassage, State = trade.Passages.PlacesState }
                    : (filed == null ? trade.Passages.To(to.Venue) : trade.Passages.For(filed)) ?? trade.Passages.To(to.Venue),
            };
        }

        /// <summary>The port that the next step of the quest is a flight to from this berth, or null. It is for the amber step alone: the quest picks no trip.</summary>
        internal static string QuestFlight(TacSimHudController hud) => hud.QuestJournal == null ? null : hud.QuestJournal.NextFlight;
    }
}
