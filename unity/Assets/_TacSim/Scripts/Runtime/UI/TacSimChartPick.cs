using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Space;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What is picked on the solar chart.</summary>
    internal enum TacSimChartPicks
    {
        /// <summary>Where the chart is of. The chart opens so: it picks nothing by itself.</summary>
        Here,
        /// <summary>A port or a landing site, also one that no flight goes to from here.</summary>
        Place,
        /// <summary>A body without a place, or one with several of which none is picked.</summary>
        Body,
        Belt
    }

    /// <summary>
    /// What the player has picked on the solar chart, and when that ends. It knows the frame of the chart and nothing else. A pick stays while the
    /// chart is closed and when a new frame comes, also one of another port, such as after the player has boarded. It ends with a trip: when a
    /// voyage begins and when it is over (B-338). A port that was asked for from outside, or before there was a chart, is picked once more when the next one
    /// comes.
    /// </summary>
    internal sealed class TacSimChartPick
    {
        private TacSimSolarChartFrame _frame;
        /// <summary>The port that was asked for from outside. The frame at hand may be from before a trip, so the next one decides.</summary>
        private string _awaits;

        internal TacSimChartPicks Kind { get; private set; }
        /// <summary>The venue word of the place, or null.</summary>
        internal string Port { get; private set; }
        /// <summary>The body of the place, which can be a moon, or the picked body itself, which is none. Null for a belt and for "here".</summary>
        internal string Body { get; private set; }
        /// <summary>The whole id of the belt, or null.</summary>
        internal string Belt { get; private set; }
        /// <summary>The player has picked it, and its acts work. False alone while the chart shows "here" by itself.</summary>
        internal bool IsOfThePlayer { get; private set; }

        /// <summary>The body that gets the ring in the picture: that of what is picked, with a moon at its planet. Null for "here".</summary>
        internal string RingBody => Kind switch
        {
            TacSimChartPicks.Here => null,
            TacSimChartPicks.Belt => PrimaryOf(TacSimReference.AnchorOfBelt(Belt)),
            _ => PrimaryOf(Body),
        };

        private string PrimaryOf(string body) => _frame == null ? body : _frame.PrimaryBodyId(body);

        /// <summary>The place that is picked, as the frame has it, or null.</summary>
        internal SolarChartPlace Place => Kind == TacSimChartPicks.Place ? _frame?.FindPlace(Port) : null;

        /// <summary>
        /// A new chart. It keeps the pick, or picks the port that was waited for. On a landing site, where one flight goes and there is nothing to
        /// choose, it picks the home port.
        /// </summary>
        /// <returns>Whether something else is picked now.</returns>
        internal bool Frame(TacSimSolarChartFrame frame)
        {
            var was = State;
            _frame = frame;
            if (_awaits != null)
            {
                string port = _awaits;
                _awaits = null;
                Look(port);
                // The player asked for a port, and it is the one where the chart is of now. That is no wish to look at "here".
                if (Kind == TacSimChartPicks.Here) Set(TacSimChartPicks.Here);
            }
            else if (Kind == TacSimChartPicks.Place)
            {
                var place = Place;
                if (place == null || place.IsHere) Set(TacSimChartPicks.Here);
                else Body = place.Body;
            }
            else if (Kind == TacSimChartPicks.Body && _frame.FindBody(Body) == null) Set(TacSimChartPicks.Here);
            PickHomePort();
            return !was.Equals(State);
        }

        private (TacSimChartPicks, string, string, string, bool) State => (Kind, Port, Body, Belt, IsOfThePlayer);

        private void Set(TacSimChartPicks kind, string port = null, string body = null, string belt = null, bool byPlayer = false) =>
            (Kind, Port, Body, Belt, IsOfThePlayer) = (kind, port, body, belt, byPlayer);

        private void PickHomePort()
        {
            if (Kind != TacSimChartPicks.Here || IsOfThePlayer || _frame?.Places.Any(place => place.IsHere && place.IsSite) != true) return;
            var ways = _frame.Places.Where(place => place.Route != null).ToList();
            if (ways.Count == 1) Pick(ways[0]);
        }

        private void Pick(SolarChartPlace place)
        {
            if (place.IsHere) PickHere();
            else Set(TacSimChartPicks.Place, place.Venue, place.Body, byPlayer: true);
        }

        /// <summary>
        /// Picks a body: the one place at it or at its moons, or the only one that a flight goes to, or else the body itself. A word that is also a
        /// place, such as `ceres`, is the place. The body where the chart is of is "here". A word that nothing has changes nothing.
        /// </summary>
        /// <param name="whole">The body itself also where it has one place or its name, such as Ceres in the list of a dot.</param>
        internal void PickBody(string body, bool whole = false)
        {
            _awaits = null;
            if (_frame == null || string.IsNullOrWhiteSpace(body)) return;
            string said = body.Trim();
            if (!whole && _frame.FindPlace(said) is { } named)
            {
                Pick(named);
                return;
            }
            var found = _frame.FindBody(said);
            if (found == null) return;
            string primary = _frame.PrimaryBodyId(found.Id);
            if (string.Equals(primary, _frame.PrimaryBodyId(_frame.FindHereBody()?.Id), StringComparison.OrdinalIgnoreCase))
            {
                PickHere();
                return;
            }
            List<SolarChartPlace> places = _frame.PlacesAt(primary), ways = places.Where(place => place.Route != null).ToList();
            if (!whole && (places.Count == 1 || ways.Count == 1)) Pick(ways.Count == 1 ? ways[0] : places[0]);
            else Set(TacSimChartPicks.Body, body: primary, byPlayer: true);
        }

        /// <summary>
        /// Picks a port or a site by its venue word or its whole name. A word that is none goes to <see cref="PickBody"/>, since the holotank sends
        /// `juno` this way too.
        /// </summary>
        /// <param name="waits">It was asked for from outside, and the next chart decides once more. What the player presses in this chart is of this one.</param>
        internal void PickPort(string nameOrVenue, bool waits = false)
        {
            string said = (nameOrVenue ?? string.Empty).Trim();
            if (said.Length == 0) return;
            Look(said);
            _awaits = waits || _frame == null ? said : null;
        }

        private void Look(string said)
        {
            if (_frame == null) return;
            if (_frame.FindPlace(said) is { } place) Pick(place);
            else PickBody(said);
        }

        internal void PickBelt(string id)
        {
            _awaits = null;
            string belt = (id ?? string.Empty).Trim().ToLowerInvariant();
            if (belt.Length == 0) Set(TacSimChartPicks.Here);
            else Set(TacSimChartPicks.Belt, belt: belt, byPlayer: true);
        }

        internal void PickHere()
        {
            _awaits = null;
            Set(TacSimChartPicks.Here, byPlayer: true);
        }

        /// <summary>A voyage has begun or is over, and the pick ends with it.</summary>
        /// <param name="isUnderWay">It has begun. The chart at hand is still that of the place that is left.</param>
        internal void VoyageChanged(bool isUnderWay)
        {
            // It was found in a chart already, so nothing is waited for any more.
            if (_frame != null) _awaits = null;
            Set(TacSimChartPicks.Here);
            if (!isUnderWay) PickHomePort();
        }

        /// <summary>Another character plays.</summary>
        internal void Forget()
        {
            (_frame, _awaits) = (null, null);
            Set(TacSimChartPicks.Here);
        }
    }
}
