using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Space;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>
    /// The rows of every list of places: the departure, the form of an order, and later the autopilot. The ports come first, in the order of their
    /// flight times where somebody knows them, which is a fact and no advice. Then come the landing sites of each body by name.
    /// </summary>
    internal static class TacSimSailingPlaces
    {
        internal const string NotPlannable = TacSimChartRows.NotPlannable;

        /// <param name="places">In any order, each once.</param>
        /// <param name="withFigures">For a departure from this berth, now. Only the chart of the port where the ship lies has them.</param>
        internal static List<TacSimKitPickGroup> Of(TacSimHudController hud, IReadOnlyList<(string Venue, string Name)> places, bool withFigures)
        {
            var groups = new List<TacSimKitPickGroup>();
            if (places == null || places.Count == 0) return groups;
            var trade = hud.Trade;
            var frame = hud.SolarMap == null ? null : hud.SolarMap.CurrentFrame;
            string here = trade?.PlanningPort;
            bool isHere = frame != null && !string.IsNullOrEmpty(here) && World.TacSimTradeAndShipState.VenueNamed(frame.Vantage.Port, out _) == here;
            bool knows = withFigures && isHere, atLoad = knows && frame.Vantage.IsAboard;
            string quest = hud.PortOfTheQuest;

            var clears = trade?.Passages.Ports;
            TacSimKitPick RowOf((string Venue, string Name) place, out double seconds)
            {
                var on = frame?.FindPlace(place.Venue);
                var flight = !knows ? null : atLoad ? on?.Route?.Loaded : on?.Route?.Full;
                seconds = flight?.TotalSeconds ?? double.MaxValue;
                return new TacSimKitPick
                {
                    Id = place.Venue, Words = place.Name, IsOfQuest = place.Venue == quest,
                    Aside = IsSite(place.Venue, on) ? null : (clears?.Find(port => port.Venue == place.Venue)?.About ?? on?.About)?.Kind,
                    Figure = flight == null ? null : TacSimChartRows.Figures(flight.TotalSeconds, flight.BurnTonnes), Word = knows && on != null && flight == null ? NotPlannable : null,
                };
            }

            var ports = new List<(TacSimKitPick Row, double Seconds)>();
            var sites = new List<(TacSimKitPick Row, string Body)>();
            foreach (var place in places)
            {
                var row = RowOf(place, out double seconds);
                var on = frame?.FindPlace(place.Venue);
                if (IsSite(place.Venue, on)) sites.Add((row, BodyOf(frame, place.Venue, on)));
                else ports.Add((row, seconds));
            }
            if (ports.Count > 0)
                groups.Add(new TacSimKitPickGroup
                {
                    Head = knows ? "Ports, by flight time" : "Ports, by name", Aside = !knows ? null : atLoad ? "with the load aboard" : "with a full hold",
                    Rows = ports.OrderBy(port => port.Seconds).ThenBy(port => port.Row.Words, StringComparer.OrdinalIgnoreCase).Select(port => port.Row).ToList(),
                });
            string home = string.IsNullOrEmpty(here) ? null : BodyOf(frame, here, frame?.FindPlace(here));
            foreach (var body in sites.GroupBy(site => site.Body, StringComparer.OrdinalIgnoreCase).OrderBy(body => !string.Equals(body.Key, home, StringComparison.OrdinalIgnoreCase)).ThenBy(body => NameOf(frame, body.Key), StringComparer.OrdinalIgnoreCase))
                groups.Add(new TacSimKitPickGroup
                {
                    Head = $"Landing sites on {NameOf(frame, body.Key)}", Aside = "by name", Rows = body.Select(site => site.Row).OrderBy(row => row.Words, StringComparer.OrdinalIgnoreCase).ToList(),
                });
            return groups;
        }

        private static bool IsSite(string venue, SolarChartPlace on) => on?.IsSite ?? Ref.IsSite(venue);

        /// <summary>The body in the picture, which is the planet of a moon.</summary>
        private static string BodyOf(TacSimSolarChartFrame frame, string venue, SolarChartPlace on)
        {
            string body = on?.Body ?? Ref.BodyOfPort(venue);
            if (frame != null) return frame.PrimaryBodyId(body);
            string planet = Ref.HasBody(body) ? Ref.ParentOfBody(body) : null;
            return string.IsNullOrEmpty(planet) ? body : planet;
        }

        private static string NameOf(TacSimSolarChartFrame frame, string body)
        {
            if (frame != null) return frame.NameOf(body);
            string name = body ?? string.Empty;
            return name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);
        }
    }
}
