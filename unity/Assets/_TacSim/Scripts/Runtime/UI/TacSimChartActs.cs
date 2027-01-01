using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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
        internal const string DepartureId = "chart:departure", DepartId = "chart:depart", SuppliesId = "chart:supplies", AshoreId = "chart:ashore", ExchangeId = "chart:exchange", RigId = "chart:rig", GroundId = "chart:ground";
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
            var stand = TacSimChartStand.Of(state);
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

            it._thenDepart = Joined(it.LeavesAtOnce(state) ? Flight(it.Passage) : string.Empty, trade.RigWarning(place.Venue));
            if (!stand.HasPassage) it.Reasons(state, stand, clears);
            it.OffersPlan = stand.HasPassage || stand.IsAtNoBerth;
            if (!it.OffersPlan && !state.IsOnPad && stand.Stop == null) it.Supplies = it.SuppliesOf(map, state, place);
            if (state.IsOnPad) it.Under = NoMarket;

            // It would open on another port where the ship cannot clear for this one.
            var departure = it.OffersPlan || clears == false ? null : new TacSimAct
            {
                Id = DepartureId, Label = "Open the departure", Kind = quest.Port == place.Venue ? TacSimKitKind.Way : TacSimKitKind.Normal, IsUnknown = clears == null && stand.Stop == null,
                Local = clears == true && stand.Stop == null ? () => map.OpenSailingPlan(place.Venue) : (Action)null,
            };
            var rig = state.IsOnPad ? RigOf(state) : null;
            it.Left = rig != null ? new[] { rig } : new[] { departure, it.Depart };
            it.Right = (rig != null ? new[] { departure, it.Depart } : None).Concat(new[] { it.Supplies, ground }).Where(act => act != null).ToArray();
            return it;
        }

        private static string Joined(params string[] sentences) => string.Join(" ", sentences.Where(one => !string.IsNullOrEmpty(one)));

        /// <summary>A body that the Registry has not surveyed has no ground chart. While nobody has said, the chart itself will.</summary>
        private static bool GroundIsRead(TacSimChartState state, SolarChartPlace place) => state.Surveys == null || state.Surveys.SurveyOf(place.Body).State != PortSectionState.Refused;

        private void Reasons(TacSimChartState state, TacSimChartStand stand, bool? clears)
        {
            if (clears == null) Why.Add((Asked, TacSimKitLine.Tone.Reason));
            else if (clears == false) Why.Add((stand.IsAtNoBerth ? StartsAtABerth : NoPassage, TacSimKitLine.Tone.Reason));
            else Why.AddRange(WhyNot(state.Trade, Passage));
        }

        /// <summary>The lines of the server why the ship cannot leave, each whole, or none. Ashore it says from where the player undocks, and that is no fault.</summary>
        internal static List<(string Plain, TacSimKitLine.Tone Tone)> WhyNot(TacSimTradeAndShipState trade, TacSimPassage passage)
        {
            if (passage.CanDepart == true) return new List<(string, TacSimKitLine.Tone)>();
            var tone = trade.IsAboard && (passage.CanDepart == false || passage.Tag == "[NO PASSAGE]") ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason;
            return passage.Reason.Split('\n').Append(passage.Advice).Select(line => line.Trim()).Where(line => line.Length > 0).Select(line => (line, tone)).ToList();
        }

        // ---- The departure ------------------------------------------------------------------------------------------

        private bool LeavesAtOnce(TacSimChartState state) => Passage?.CanDepart == true && !StandsStill(state) && state.Hud != null && state.Hud.SailingPlan.LeavesAtOnce == true;
        private static bool StandsStill(TacSimChartState state) => state.Hud != null && (state.Hud.SailingPlan.State == "paused" || state.Hud.SailingPlan.State == "held");

        private static TacSimAct DepartOf(TacSimSolarSystemMap map, TacSimChartState state, TacSimChartStand stand, SolarChartPlace place, TacSimChartQuest quest, bool? clears, TacSimPassage passage)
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

        /// <summary>`3 h 05 min (3.1 game days), there about 14:05 (21:05 UTC) today. Takes 31 of 60 t of fuel and 6 of 60 crew-days. 1 t of fuel stays aboard for maneuvers. Duty about 20 cr.`</summary>
        internal static string Flight(TacSimPassage passage)
        {
            if (!(passage?.IcSecs is { } secs)) return string.Empty;
            var takes = new List<string>(2);
            if (passage.BurnT.HasValue && passage.TankT.HasValue) takes.Add($"{passage.BurnT} of {passage.TankT} t of fuel");
            if (passage.CrewDays.HasValue && passage.StoresDays.HasValue) takes.Add($"{passage.CrewDays} of {passage.StoresDays} crew-days");
            return Joined(There(TacSimChartWords.Flight(secs), passage), takes.Count > 0 ? $"Takes {string.Join(" and ", takes)}." : null,
                passage.BurnT.HasValue && passage.TankT.HasValue && passage.ManeuverT > 0 ? $"{passage.ManeuverT} t of fuel stays aboard for maneuvers." : null, Duty(passage));
        }

        /// <summary>`1 min, there about 14:05 (21:05 UTC) today.` Of a passage with a time.</summary>
        internal static string There(string span, TacSimPassage passage)
        {
            long now = TacSimOwnTime.Now, there = passage.ArrivesUtc ?? (long)Math.Floor(now + passage.IcSecs.Value / TacSimIcRate.Now);
            return $"{span}, there about {TacSimOwnTime.Clock(there)} {TacSimOwnTime.Day(there, now)}.";
        }

        internal static string Duty(TacSimPassage passage) => string.IsNullOrEmpty(passage?.DutyText) ? string.Empty : $"Duty about {passage.DutyText}.";

        /// <summary>
        /// What the player has picked on the sailing desk for this place, since the figures and the order count it in, or nothing. It says of which
        /// figures, for it stands apart from them.
        /// </summary>
        internal static string PickedWords(TacSimTradeAndShipState trade, string venue)
        {
            if (!(trade?.Passages.PickedFor(venue) is { } picked)) return string.Empty;
            var also = new List<string>(2);
            if (!string.IsNullOrEmpty(picked.Via)) also.Add($"by {trade.Passages.Ports?.Find(port => port.Venue == venue)?.Via.Find(way => way.Id == picked.Via).Label ?? "another way"}");
            if (picked.Throttle < 1000) also.Add($"at throttle {picked.Throttle} of 1000");
            if (picked.Arrive == null) return $"Fuel and provisions as picked under Departure: {string.Join(", ", also)}.";
            also.Insert(0, ArrivalWords(picked.Arrive));
            return $"Fuel and provisions for the arrival picked under Departure: {string.Join(", ", also)}.";
        }

        /// <summary>`8 h after leaving`, or `07:10 (14:10 UTC)` for an hour of the clock, which the desk holds in UTC.</summary>
        private static string ArrivalWords(string arrive)
        {
            var span = Regex.Match(arrive, @"^\+([0-9]+)([hm])$");
            if (!span.Success) return TacSimOwnTime.Said($"{arrive} UTC", TacSimOwnTime.Now);
            long minutes = long.Parse(span.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) * (span.Groups[2].Value == "h" ? 60L : 1L);
            string says = minutes < 60L ? $"{minutes} min" : minutes % 60L == 0L ? $"{minutes / 60L} h" : $"{minutes / 60L} h {minutes % 60L:00} min";
            return $"{says} after leaving";
        }

        // ---- Fuel and provisions ------------------------------------------------------------------------------------

        private TacSimAct SuppliesOf(TacSimSolarSystemMap map, TacSimChartState state, SolarChartPlace place)
        {
            var trade = state.Trade;
            if (Passage == null || !Passage.IsShort) return null;
            // A full tank takes no more, however much the flight needs.
            bool takesFuel = Passage.TankShortT > 0 && (!trade.KnowsTank || trade.TankTonnes < trade.TankLimitTonnes);
            bool takesStores = Passage.StoresShortDays > 0 && (!trade.KnowsStores || trade.StoresCrewDays < trade.StoresLimitCrewDays);
            if (!takesFuel && !takesStores) return null;
            // Nobody aboard sells any.
            if (trade.AboardDockedPortHint.Length > 0) return new TacSimAct { Id = AshoreId, Label = "Step ashore to restock", Command = "+ship/leave" };
            // While the ship lies elsewhere, goods that are bought here go to a locker.
            if (state.Hud == null || !trade.IsShipDockedHere) return null;
            var trip = TacSimTradeTrip.For(state.Hud, place.Venue, SuppliesId);
            if (trip.TopUp != null)
            {
                trip.TopUp.Label = "Top up";
                if (trip.FuelBeyondTheTank > 0) _thenSupplies = $"The tank is full then, and {TacSimChartWords.TonnesAre(trip.FuelBeyondTheTank)} still missing.";
                return trip.TopUp;
            }
            // The passage can be from before a purchase. By what is aboard nothing is missing then, and the next answer says so too.
            bool isBought = trip.FuelMissing + trip.StoresMissing == 0 && (trade.KnowsTank || !(Passage.TankShortT > 0)) && (trade.KnowsStores || !(Passage.StoresShortDays > 0));
            return trip.CostMinor == 0L && !isBought ? new TacSimAct { Id = ExchangeId, Label = "Open the Exchange", Local = map.OpenExchange } : null;
        }

        private static TacSimAct RigOf(TacSimChartState state)
        {
            if (!(TacSimRecoverRig.Slot is { } slot)) return null;
            string order = TacSimRecoverRig.Command, busy = state.Hud?.RigProgress == null ? null : state.Hud.RigProgress.WhyNot(order);
            return new TacSimAct { Id = RigId, Label = $"Recover rig {slot}", Command = string.IsNullOrEmpty(busy) ? order : null, Reason = string.IsNullOrEmpty(busy) ? null : busy };
        }
    }
}
