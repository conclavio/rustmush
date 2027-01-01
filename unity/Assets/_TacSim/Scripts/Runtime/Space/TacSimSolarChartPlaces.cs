using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.Space
{
    /// <summary>
    /// A port or a landing site of the solar chart. The feed has a row with a flight for each one that the ship can clear for from here, and one
    /// with what it is for each other market port. A landing site without a flight is in the reference alone: it has a name and a body.
    /// </summary>
    public sealed class SolarChartPlace
    {
        /// <summary>What an order names, such as `stickney`.</summary>
        public string Venue = string.Empty;
        public string Name = string.Empty;
        /// <summary>The body that it is on, which can be a moon.</summary>
        public string Body = string.Empty;
        /// <summary>A landing site, by the reference of the server, and never by its name.</summary>
        public bool IsSite;
        /// <summary>The chart is of this port or site.</summary>
        public bool IsHere;
        /// <summary>The flight there, or null: none goes from here.</summary>
        public SolarChartRoute Route;
        /// <summary>What it is, in the words of the server, or null.</summary>
        public TacSimPlaceAbout About;
    }

    public sealed partial class TacSimSolarChartFrame
    {
        private List<SolarChartPlace> _places;
        private (int Routes, int Others, string Port, string Body) _placesOf;

        /// <summary>
        /// The ports and sites of the reference in its order, and then each place of the feed that is not in it. A place with a flight has the body
        /// and the texts that the feed says.
        /// </summary>
        public IReadOnlyList<SolarChartPlace> Places
        {
            get
            {
                var of = (Routes.Count, OtherPorts.Count, Vantage.Port, Vantage.Body);
                if (_places != null && _placesOf == of) return _places;
                _placesOf = of;
                return _places = MakePlaces();
            }
        }

        private List<SolarChartPlace> MakePlaces()
        {
            string here = TacSimTradeAndShipState.VenueNamed(Vantage.Port, out _);
            var places = TacSimReference.PortIds.Select(id => new SolarChartPlace
            {
                Venue = id, Name = TacSimReference.PortName(id), Body = TacSimReference.BodyOfPort(id), IsSite = TacSimReference.IsSite(id), IsHere = id == here,
            }).ToList();
            if (here.Length == 0 && Vantage.Port.Length > 0) places.Add(new SolarChartPlace { Venue = Vantage.Port.ToLowerInvariant(), Name = Vantage.Port, IsHere = true });
            foreach (var route in Routes)
            {
                string venue = TacSimTradeAndShipState.VenueNamed(route.PortId, out _);
                var place = places.Find(one => venue.Length > 0 ? one.Venue == venue : string.Equals(one.Venue, route.PortId, StringComparison.OrdinalIgnoreCase));
                if (place == null) places.Add(place = new SolarChartPlace { Venue = route.PortId, Name = route.To });
                place.Route ??= route;
                if (route.Body.Length > 0) place.Body = route.Body;
                place.About = route.About;
            }
            foreach (var other in OtherPorts)
            {
                var place = places.Find(one => string.Equals(one.Venue, other.Venue, StringComparison.OrdinalIgnoreCase));
                if (place == null) places.Add(place = new SolarChartPlace { Venue = other.Venue, Name = other.Name.Length > 0 ? other.Name : other.Venue });
                place.About ??= other.About;
            }
            var port = places.Find(one => one.IsHere);
            if (port == null) return places;
            if (Vantage.Body.Length > 0) port.Body = Vantage.Body;
            port.About = Vantage.About ?? port.About;
            return places;
        }

        /// <summary>The ports and sites at this body or at its moons, in the order of <see cref="Places"/>. Mars has three.</summary>
        public List<SolarChartPlace> PlacesAt(string body)
        {
            string primary = PrimaryBodyId(body);
            return Places.Where(place => string.Equals(PrimaryBodyId(place.Body), primary, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>The place with this venue word or this whole name, or null.</summary>
        public SolarChartPlace FindPlace(string nameOrVenue)
        {
            if (string.IsNullOrWhiteSpace(nameOrVenue)) return null;
            string said = nameOrVenue.Trim(), venue = TacSimTradeAndShipState.VenueNamed(said, out _);
            bool Is(string name) => string.Equals(name, said, StringComparison.OrdinalIgnoreCase);
            return Places.FirstOrDefault(place => venue.Length > 0 ? place.Venue == venue : Is(place.Venue) || Is(place.Name));
        }

        /// <summary>
        /// The body that the picture places for this one: a moon stands at its planet. The server puts ports on Phobos and Luna, and the pictures
        /// show Mars and the Earth.
        /// </summary>
        public string PrimaryBodyId(string body)
        {
            if (string.IsNullOrEmpty(body)) return body;
            var found = FindBody(body);
            // One that the frame does not have can still be in the reference.
            string parent = found != null ? found.ParentId : TacSimReference.HasBody(body.ToLowerInvariant()) ? TacSimReference.ParentOfBody(body.ToLowerInvariant()) : null;
            return string.IsNullOrEmpty(parent) ? body : parent;
        }

        /// <summary>The name of a body with a capital: the server sends `juno` for its id and for its label.</summary>
        public string NameOf(string body)
        {
            string label = FindBody(body)?.Label;
            if (string.IsNullOrEmpty(label)) label = body ?? string.Empty;
            return label.Length == 0 ? label : char.ToUpperInvariant(label[0]) + label.Substring(1);
        }
    }
}
