using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The card of what is picked on the solar chart (board C): a port, a landing site, a body of the sky, or the place where the chart is of. It
    /// says what the flight takes, what the cargo brings, when it is faster, what the place is, and what the ground has. A part that nobody has
    /// said is not there.
    /// </summary>
    internal sealed class TacSimChartPlaceCard
    {
        internal const string NoRoute = "No route from here.", SameBody = "On the same body: no distance, no signal delay", NoBuyer = "no buyer", TradeThere = "Trade there", CargoThere = "Your cargo there";
        private const string With = "Launch window, with a full hold", Window = "Launch window", Between = " · ";

        private readonly TacSimSolarSystemMap _map;
        private TacSimChartState _state;
        private TacSimChartStand _stand;
        private TacSimChartQuest _quest;
        private TacSimSolarChartFrame Sky => _state.Frame;

        internal TacSimChartPlaceCard(TacSimSolarSystemMap map, RectTransform into, Font font)
        {
            _map = map;
            Frame = new TacSimChartCard(into, "PlaceCard", font, map.Desk);
        }

        /// <summary>Its frame, with the buttons and the words.</summary>
        internal TacSimChartCard Frame { get; }
        internal bool IsShown => Frame.Root.gameObject.activeSelf;
        internal string Shown => IsShown ? Frame.Shown : string.Empty;

        /// <summary>What the ship has of what the flight takes, a line each, and whether something of it lacks. Nothing while nobody has said.</summary>
        internal string Fuel { get; private set; } = string.Empty;
        internal string Provisions { get; private set; } = string.Empty;
        internal string Cargo { get; private set; } = string.Empty;
        internal bool IsFuelShort { get; private set; }
        internal bool AreProvisionsShort { get; private set; }

        internal void Draw(TacSimChartState state, TacSimChartTrades trades, TacSimChartQuest quest, TacSimChartActs acts, float y, float width, float height)
        {
            (_state, _stand, _quest) = (state, TacSimChartStand.Of(state), quest);
            (Fuel, Provisions, Cargo, IsFuelShort, AreProvisionsShort) = (string.Empty, string.Empty, string.Empty, false, false);
            var pick = state.Pick;
            var place = pick.Place;
            var here = Sky?.Places.FirstOrDefault(one => one.IsHere);
            bool isBody = pick.Kind == TacSimChartPicks.Body;
            TacSimKitWords.Switch(Frame.Root, Sky != null && (place != null || isBody || here != null));
            Frame.Begin(place != null ? $"place:{place.Venue}" : isBody ? $"body:{pick.Body}" : $"here:{here?.Venue}");
            // The frame lays out a head also while there is no chart and the card is off the screen.
            Frame.Head(string.Empty, TacSimKitInk.Plain, string.Empty, null, false);
            if (Sky != null)
            {
                if (place != null) DrawPlace(place, trades.Of(place), acts);
                else if (isBody) DrawBody(pick.Body);
                else if (here != null) DrawHere(here);
            }
            Frame.End(0f, y, width, height);
        }

        // ---- A port or a landing site ---------------------------------------------------------------------------

        private void DrawPlace(SolarChartPlace place, TacSimChartTrade trade, TacSimChartActs acts)
        {
            bool isOfQuest = _quest.Port == place.Venue, isPort = !place.IsSite;
            string kind = place.About?.Kind ?? Sky.NameOf(Sky.PrimaryBodyId(place.Body));
            Frame.Head(isOfQuest ? $"{kind}{Between}the quest's place" : kind, TacSimKitInk.Plain, place.Name, WayTo(place), isOfQuest);
            if (place.Route != null)
            {
                Needs(place, acts.Passage);
                if (isPort) CargoOf(trade);
                WindowOf(place);
                if (isPort) GainsOf(place, trade);
            }
            if (isOfQuest) QuestLine();
            Texts(place);
            if (place.Route == null) Frame.Line(NoRoute, TacSimKitLine.Tone.Reason);
            else MoreOf(place, acts.Passage);
            if (place.IsSite) Ground(place);
            Frame.Foot(acts.Why, acts.Then, acts.Left, acts.Right, acts.Under, acts.OffersPlan ? ("Open the plan", () => _map.OpenSailingPlan(null)) : ((string, Action)?)null);
        }

        /// <summary>The distance and the signal. A site on the body where the chart is of has neither, and its home port says so.</summary>
        private string WayTo(SolarChartPlace place)
        {
            string way = FarOf(Sky.FindBody(place.Body));
            if (way != null || !TacSimChartRows.IsHop(Sky, place)) return way;
            return place.IsSite ? null : SameBody;
        }

        private static string FarOf(SolarChartBody body) => body == null || body.Here || body.FromHereAu == null ? null
            : TacSimChartWords.Far(body.FromHereAu.Value) + (body.LagSeconds.HasValue ? Between + TacSimChartWords.Signal(body.LagSeconds.Value) : string.Empty);

        /// <summary>Fuel, provisions and hold. All of it comes from one answer: from the passage, or until that is here from the flight of the chart at the load aboard.</summary>
        private void Needs(SolarChartPlace place, TacSimPassage passage)
        {
            if (!_stand.HasShip) return;
            if (_stand.HasPassage)
            {
                Frame.Words(TacSimPassages.FuelIsSpent, TacSimKitInk.Quiet);
                return;
            }
            var trade = _state.Trade;
            int? tank = trade.KnowsTank ? trade.TankTonnes : (int?)null, stores = trade.KnowsStores ? trade.StoresCrewDays : (int?)null, fuel, days, fuelShort, daysShort;
            if (passage?.TankNeededT != null || passage?.StoresNeededDays != null)
                (tank, fuel, fuelShort, stores, days, daysShort) = (passage.TankT, passage.TankNeededT, passage.TankShortT, passage.StoresDays, passage.StoresNeededDays, passage.StoresShortDays);
            else if (!place.IsSite && _state.HasOwnLoad && !_stand.IsAway && place.Route.Loaded is { } loaded)
            {
                // The chart has the way out alone, which is all of it to a port and never to a site.
                (fuel, days) = ((int)Math.Ceiling(loaded.BurnTonnes), (int)Math.Ceiling(loaded.CrewDays));
                (fuelShort, daysShort) = (fuel - tank, days - stores);
            }
            else return;

            IsFuelShort = fuelShort > 0;
            AreProvisionsShort = daysShort > 0;
            Fuel = $"Fuel {OfNeed(tank, fuel, fuelShort, "t", " t")}";
            Provisions = $"Provisions {OfNeed(stores, days, daysShort, "crew-days", string.Empty)}";
            bool hasBar = place.IsSite && passage?.BurnT != null && passage.HomeBurnT != null && fuel != null && tank != null;
            Frame.Figure("Fuel", OfNeed(tank, fuel, fuelShort, "t", " t"), isShort: IsFuelShort, atRight: hasBar);
            if (hasBar) Frame.Bar(passage.BurnT.Value, passage.HomeBurnT.Value, fuel.Value, tank.Value, IsFuelShort);
            Frame.Figure("Provisions", OfNeed(stores, days, daysShort, "crew-days", string.Empty), right: ("Hold", HoldOf(trade)), isShort: AreProvisionsShort);
            if (place.IsSite && passage?.HomeCrewDays > 0) Frame.Small($"{passage.HomeCrewDays} of them held back for the way home");
            Frame.Small(TacSimChartActs.PickedWords(trade, place.Venue));
        }

        /// <summary>`5 of 50 t · 45 t short`, and `2 of 6 crew-days · 4 short`.</summary>
        private static string OfNeed(int? has, int? needs, int? missing, string unit, string shortUnit) =>
            $"{Count(has)} of {Count(needs)} {unit}{(missing > 0 ? $"{Between}{Count(missing)}{shortUnit} short" : string.Empty)}";

        private static string Count(int? figure) => figure?.ToString("#,##0", CultureInfo.InvariantCulture) ?? "?";

        /// <summary>`67/100 t`.</summary>
        internal static string HoldOf(TacSimTradeAndShipState trade) =>
            trade.KnowsHoldMass ? $"{TacSimTradeWords.Thousands(trade.HoldMassKg)}/{TacSimTradeWords.Count(trade.HoldMassLimitTonnes)} t" : TacSimFeedWords.Unknown;

        private void CargoOf(TacSimChartTrade trade)
        {
            if (trade.Case == TacSimChartTradeCase.NoBuyer)
            {
                Cargo = $"{CargoThere} {NoBuyer}";
                Frame.Figure(CargoThere, NoBuyer, TacSimKitInk.Quiet);
            }
            if (trade.Case != TacSimChartTradeCase.Cargo) return;
            Cargo = string.Join(" ", new[] { CargoThere, trade.Sum, trade.Gain }.Where(part => part != null));
            Frame.Figure(CargoThere, trade.Sum, aside: trade.Gain, asideInk: trade.Ink);
            string cost = trade.GainMinor is { } gain ? $"{(gain > 0L ? "over cost" : gain < 0L ? "under cost" : "at cost")}, before fuel" : null;
            Frame.Small(string.Join(Between, new[] { cost, trade.Lot }.Where(part => part != null)));
        }

        /// <summary>For an empty hold: how many goods gain there, and none by its name (ruled on 2026-12-31).</summary>
        private void GainsOf(SolarChartPlace place, TacSimChartTrade trade)
        {
            if (trade.Case != TacSimChartTradeCase.Gains) return;
            Frame.Label(TradeThere);
            if (trade.Goods > 0) Frame.Links((trade.Words, null, () => _map.Hud.OpenSpreadsTo(place.Name)));
            else Frame.Words(trade.Words, TacSimKitInk.Quiet);
        }

        // ---- When it is faster ----------------------------------------------------------------------------------

        private void WindowOf(SolarChartPlace place)
        {
            var window = Sky.FindWindowForPort(place.Route.To);
            if (window == null) return;
            if (window.IsTheSameEveryDay)
            {
                Frame.Label(Window);
                Frame.Words($"The same every day: {TacSimChartWords.Span(window.Now.TotalSeconds)}, {TacSimChartRows.Tonnes(window.Now.BurnTonnes)}.");
                return;
            }
            Frame.Label(With);
            var rows = new List<(string, string, string)> { ("Now", TacSimChartRows.Figures(window.Now.TotalSeconds, window.Now.BurnTonnes), null), DayOf("Fastest", window.Fastest) };
            if (window.Worst != null) rows.Add(DayOf("Slowest", window.Worst));
            Frame.Rows(rows.ToArray());
            var least = window.Cheapest;
            // Less of it than on the fastest day, so it is another day.
            if (least != null && least.BurnTonnes < window.Fastest.BurnTonnes)
                Frame.Small($"Least fuel: {TacSimChartRows.Tonnes(least.BurnTonnes)} {TacSimChartWords.OnDay(least.OffsetDays)}, {TacSimChartWords.Span(least.TotalSeconds)}.", underFigure: false);
        }

        /// <summary>A day that is today has the figures of the first row, so only its word stands there.</summary>
        private static (string, string, string) DayOf(string name, SolarChartWindowDay day) =>
            day.OffsetDays <= 0 ? (name, TacSimChartWords.OnDay(0), null) : (name, TacSimChartRows.Figures(day.TotalSeconds, day.BurnTonnes), TacSimChartWords.OnDay(day.OffsetDays));

        // ---- What the place is ----------------------------------------------------------------------------------

        private void QuestLine()
        {
            var (words, trouble) = _quest.Line;
            Frame.Quest(words);
            Frame.Line(trouble, TacSimKitLine.Tone.Refused);
        }

        private void Texts(SolarChartPlace place)
        {
            Frame.Words(place.About?.About);
            Frame.Words(place.About?.Why);
        }

        private void MoreOf(SolarChartPlace place, TacSimPassage passage)
        {
            Frame.Small(TacSimChartActs.Duty(passage), underFigure: false);
            var legs = place.Route.Legs;
            if (legs.Count < 2) return;
            string by = And(legs.Take(legs.Count - 1).Select(leg => Sky.NameOf(leg.To)));
            var direct = place.Route.Direct;
            Frame.Small($"By {by}, {legs.Count} legs.{(direct == null ? string.Empty : $" The straight way: {TacSimChartWords.Span(direct.TotalSeconds)}, {TacSimChartRows.Tonnes(direct.BurnTonnes)}.")}", underFigure: false);
        }

        private static string And(IEnumerable<string> names)
        {
            var all = names.ToList();
            return all.Count < 2 ? string.Concat(all) : $"{string.Join(", ", all.Take(all.Count - 1))} and {all[all.Count - 1]}";
        }

        /// <summary>What the Registry says of the ground of a site.</summary>
        private void Ground(SolarChartPlace place)
        {
            if (_state.Surveys == null) return;
            _state.Surveys.Want(place.Body);
            var survey = _state.Surveys.SurveyOf(place.Body);
            var site = survey.SiteOf(place.Venue);
            if (survey.State == PortSectionState.Loading || survey.State == PortSectionState.Data && site == null) return;
            Frame.Label("Ground");
            if (site == null)
            {
                Frame.Line(survey.Trouble, TacSimKitLine.Tone.Reason);
                return;
            }
            Frame.Words(site.Survey);
            Frame.Words(string.Join(Between, new[] { site.Tenure, site.BestLine }.Where(part => !string.IsNullOrEmpty(part))));
        }

        // ---- A body, and here -----------------------------------------------------------------------------------

        private void DrawBody(string id)
        {
            var body = Sky.FindBody(id);
            var places = Sky.PlacesAt(id).OrderBy(place => place.IsSite).ThenBy(place => place.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Frame.Head(places.Count == 0 ? "A body with no port" : places.Count == 1 ? "A body with 1 place" : $"A body with {places.Count} places", places.Count == 0 ? TacSimKitInk.Quiet : TacSimKitInk.Plain, Sky.NameOf(id), FarOf(body), false);
            if (places.Count > 0)
                Frame.Links(places.Select(place => (place.Name, $"{(place.IsSite ? "site" : "port")}{(place.Route == null ? $"{Between}no route" : string.Empty)}", (Action)(() => _map.Pick(pick => pick.PickPort(place.Venue))))).ToArray());
            if (body != null)
            {
                string Degrees(double value, string form) => value.ToString(form, CultureInfo.InvariantCulture);
                Frame.Words($"{TacSimChartWords.Far(body.RadiusAu)} from the Sun{Between}longitude {Degrees(body.LonDeg, "0.0")}{Between}latitude {Degrees(body.LatDeg, "+0.0;-0.0;0.0")}");
                var moons = Sky.Bodies.Where(moon => string.Equals(moon.ParentId, body.Id, StringComparison.OrdinalIgnoreCase)).Select(moon => Sky.NameOf(moon.Id)).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
                var more = new[] { body.PeriodDays is { } period && period > 0.0 ? TacSimChartWords.Orbit(period) : null, moons.Count == 0 ? null : $"{(moons.Count == 1 ? "Moon" : "Moons")}: {And(moons)}." };
                Frame.Small(string.Join(" ", more.Where(part => part != null)), underFigure: false);
            }
            if (places.Count == 0) Frame.Line(NoRoute, TacSimKitLine.Tone.Reason);
        }

        /// <summary>The place where the chart is of. The player is there, or the ship is, or neither.</summary>
        private void DrawHere(SolarChartPlace place)
        {
            var trade = _state.Trade;
            string who = _stand.IsAway ? "The chart starts here" : _stand.HasShip && trade.IsShipElsewhere && trade.ShipDockedPort.Length > 0 ? "The ship lies here" : "You are here";
            bool isOfQuest = _quest.Port == place.Venue;
            Frame.Head(string.Join(Between, new[] { who, place.About?.Kind ?? Sky.NameOf(place.Body), isOfQuest ? "the quest's place" : null }.Where(part => !string.IsNullOrEmpty(part))), TacSimKitInk.Plain, place.Name, null, isOfQuest);
            Texts(place);
            if (isOfQuest) QuestLine();
            if (place.IsSite) Ground(place);
        }
    }
}
