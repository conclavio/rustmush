using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// What the player can do about the place that is picked on the solar chart, and why not: the foot of its card. The reasons are the lines of
    /// the server. The client writes none of its own about a shortage, since the figures over them say that.
    /// </summary>
    internal sealed class TacSimChartActs
    {
        private const string Window = "chart";
        internal const string DepartureId = "chart:departure", DepartId = "chart:depart", SuppliesId = Window + TacSimTripActs.Supplies, AshoreId = Window + TacSimTripActs.Ashore, ExchangeId = Window + TacSimTripActs.Exchange, RigId = Window + TacSimTripActs.Rig, GroundId = "chart:ground";
        internal const string Asked = "The server was asked for the passage.", NoPassage = "No passage from where the ship lies.", StartsAtABerth = "A passage to a port starts at a berth.", NoMarket = "A pad has no market.";
        private static readonly TacSimAct[] None = Array.Empty<TacSimAct>();

        internal TacSimAct[] Left { get; private set; } = None;
        internal TacSimAct[] Right { get; private set; } = None;
        /// <summary>Files the departure. It is here also without a pick, and then it is off and in no foot.</summary>
        internal TacSimAct Depart { get; private set; }
        /// <summary>The one act that brings what the ship lacks: it buys it, leads ashore, or leads to the Exchange. Null when nothing lacks, or nothing helps.</summary>
        internal TacSimAct Supplies { get; private set; }
        /// <summary>The foot offers the way to the filed plan, beside the button that is off.</summary>
        internal bool OffersPlan { get; private set; }
        /// <summary>Under the buttons, or null.</summary>
        internal string Under { get; private set; }
        internal List<(string Plain, TacSimKitLine.Tone Tone)> Why { get; } = new List<(string, TacSimKitLine.Tone)>();
        /// <summary>The passage as the server has it, or null while it is not asked: without a ship, on a passage, in free flight, and for a place that the ship cannot clear for.</summary>
        internal TacSimPassage Passage { get; private set; }

        private string _thenDepart = string.Empty, _thenSupplies = string.Empty;

        /// <summary>What stands behind the deed of the act that waits: all that moves by itself.</summary>
        internal string Then(TacSimAct act) => act.Id == DepartId ? _thenDepart : act.Id == SuppliesId ? _thenSupplies : string.Empty;

        /// <param name="place">The picked place, or null.</param>
        internal static TacSimChartActs Of(TacSimSolarSystemMap map, TacSimChartState state, SolarChartPlace place, TacSimChartQuest quest)
        {
            var it = new TacSimChartActs();
            var stand = TacSimShipStand.Of(state);
            var trade = state.Trade;
            bool? clears = place != null && stand.HasShip && !stand.HasPassage && !stand.IsAtNoBerth ? trade.Passages.Ports == null ? (bool?)null : trade.Passages.CanClearFor(place.Venue) : false;
            if (clears == true) it.Passage = trade.Passages.To(place.Venue);
            it.Depart = DepartOf(map, state, stand, place, quest, clears, it.Passage);
            if (place == null) return it;
            var ground = place.IsSite && GroundIsRead(state, place) ? new TacSimAct { Id = GroundId, Label = "Ground chart", Local = () => map.OpenGroundChart(place.Body, place.Venue) } : null;
            if (!stand.HasShip || place.Route == null)
            {
                it.Right = ground == null ? None : new[] { ground };
                return it;
            }

            it._thenDepart = TacSimTripActs.Joined(it.LeavesAtOnce(state) ? TacSimTripActs.Flight(it.Passage) : string.Empty, trade.RigWarning(place.Venue));
            if (!stand.HasPassage) it.Reasons(state, stand, clears);
            it.OffersPlan = stand.HasPassage || stand.IsAtNoBerth;
            if (!it.OffersPlan && !state.IsOnPad && stand.Stop == null) it.Supplies = TacSimTripActs.SuppliesOf(state.Hud, trade, it.Passage, place.Venue, Window, map.OpenExchange, out it._thenSupplies);
            if (state.IsOnPad) it.Under = NoMarket;

            // It would open on another port where the ship cannot clear for this one.
            var departure = it.OffersPlan || clears == false ? null : new TacSimAct
            {
                Id = DepartureId, Label = "Open the departure", Kind = quest.Port == place.Venue ? TacSimKitKind.Way : TacSimKitKind.Normal, IsUnknown = clears == null && stand.Stop == null,
                Local = clears == true && stand.Stop == null ? () => map.OpenSailingPlan(place.Venue) : (Action)null,
            };
            var rig = state.IsOnPad ? TacSimTripActs.RigOf(state.Hud, Window) : null;
            it.Left = rig != null ? new[] { rig } : new[] { departure, it.Depart };
            it.Right = (rig != null ? new[] { departure, it.Depart } : None).Concat(new[] { it.Supplies, ground }).Where(act => act != null).ToArray();
            return it;
        }

        /// <summary>A body that the Registry has not surveyed has no ground chart. While nobody has said, the chart itself will.</summary>
        private static bool GroundIsRead(TacSimChartState state, SolarChartPlace place) => state.Surveys == null || state.Surveys.SurveyOf(place.Body).State != PortSectionState.Refused;

        private void Reasons(TacSimChartState state, TacSimShipStand stand, bool? clears)
        {
            if (clears == null) Why.Add((Asked, TacSimKitLine.Tone.Reason));
            else if (clears == false) Why.Add((stand.IsAtNoBerth ? StartsAtABerth : NoPassage, TacSimKitLine.Tone.Reason));
            else Why.AddRange(TacSimTripActs.WhyNot(state.Trade, Passage));
        }

        // ---- The departure ------------------------------------------------------------------------------------------

        private bool LeavesAtOnce(TacSimChartState state) => Passage?.CanDepart == true && !StandsStill(state) && state.Hud != null && state.Hud.SailingPlan.LeavesAtOnce == true;
        private static bool StandsStill(TacSimChartState state) => state.Hud != null && (state.Hud.SailingPlan.State == "paused" || state.Hud.SailingPlan.State == "held");

        private static TacSimAct DepartOf(TacSimSolarSystemMap map, TacSimChartState state, TacSimShipStand stand, SolarChartPlace place, TacSimChartQuest quest, bool? clears, TacSimPassage passage)
        {
            string why = stand.Stop ?? (!stand.HasShip ? "No ship" : stand.IsDeparting ? "Cleared to leave" : stand.IsUnderWay ? "Under way" : stand.IsAtNoBerth ? "Not at a berth"
                : quest.NeedsRig ? "Recover rig first" : place == null ? "Pick a place first" : place.Route == null || clears == false || !MushProtocol.TryValidateSafeCommandToken(place.Venue, out _, maxLen: 48) ? "No route from here" : null);
            if (why != null) return new TacSimAct { Id = DepartId, Label = why };
            const string Queue = "Queue depart";
            if (state.Hud?.SailingPlan.WhyNoOrder is { } refused) return new TacSimAct { Id = DepartId, Label = Queue, Reason = refused };
            string files = $"puts a departure for {place.Name} on the sailing plan";
            bool isFirst = state.Hud != null && state.Hud.SailingPlan.LeavesAtOnce == true;
            // The order waits until the rig is aboard. While nobody has said whether the ship can go, nobody can say that it waits either.
            bool? can = state.IsOnPad && TacSimRecoverRig.Slot != null ? false : passage?.CanDepart;
            return new TacSimAct
            {
                Id = DepartId, Label = Queue, Command = state.Trade.Passages.Command("+ship/order depart", place.Venue),
                Names = StandsStill(state) ? $"{files}. The plan stands still, and it leaves only after Resume."
                    : !isFirst ? $"{files}. It leaves by itself when its turn comes." : can == true ? $"leaves for {place.Name} at once" : can == false ? $"{files}. It waits until the ship can leave." : $"{files}. It leaves at once if the ship can.",
            };
        }
    }
}
