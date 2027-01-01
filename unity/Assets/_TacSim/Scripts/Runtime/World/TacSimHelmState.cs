using TacSim.Core;
using TacSim.Space;

namespace TacSim.World
{
    /// <summary>What the panel of the helm is about. New ones go at the end.</summary>
    internal enum TacSimHelmBoard
    {
        /// <summary>Nobody sits there.</summary>
        None,
        /// <summary>An encounter, a belt, free flight or a docking by hand: the older helm.</summary>
        Old,
        Pad, Berth, Arrived, Cleared, Held, Voyage, Stopped, Unknown,
    }

    /// <summary>
    /// Which helm stands, the older one or the quiet one, and with which board. It is the one place that decides it. `space.cockpit` says what the
    /// ship does, and `port.trade` has the names and the hours.
    /// </summary>
    internal readonly struct TacSimHelmState
    {
        /// <summary>So long the board before stays while the two feeds say different things. They come at different moments.</summary>
        internal const float LongestDoubt = 3f;

        internal readonly TacSimHelmBoard Board;
        /// <summary>The ship is a wreck that no passage takes on. A ship without hull on a passage is none.</summary>
        internal readonly bool IsWreck;
        /// <summary>The player has a station of the bridge.</summary>
        internal readonly bool HasStation;
        /// <summary>When the two began to say different things, or null.</summary>
        private readonly float? _doubtSince;

        internal bool IsQuiet => Board != TacSimHelmBoard.None && Board != TacSimHelmBoard.Old;

        private TacSimHelmState(TacSimHelmBoard board, SpaceFlightController space, float? doubtSince)
        {
            Board = board;
            IsWreck = space != null && space.FlightMode == "adrift";
            HasStation = space != null && space.ActiveBridgeSeat.Length > 0 && space.ActiveBridgeSeat != "none";
            _doubtSince = doubtSince;
        }

        /// <summary>The same with the older helm, for a board that has no page.</summary>
        internal TacSimHelmState AsOld() => new TacSimHelmState(TacSimHelmBoard.Old, IsWreck, HasStation);

        private TacSimHelmState(TacSimHelmBoard board, bool isWreck, bool hasStation) => (Board, IsWreck, HasStation, _doubtSince) = (board, isWreck, hasStation, null);

        /// <summary>Where a feed has the ship.</summary>
        private enum Place { NotSaid, Berth, Passage, Nowhere, FreeFlight }

        /// <param name="hasTrip">The next trip is known, so an arrival gives way to it (<see cref="TacSim.UI.TacSimHelmTrip"/>).</param>
        /// <param name="before">What this gave before.</param>
        internal static TacSimHelmState Of(TacSimActiveStage stage, SpaceFlightController space, TacSimTradeAndShipState trade, bool hasTrip, TacSimHelmState before, float now)
        {
            if (stage != TacSimActiveStage.ShipHelmSeated) return new TacSimHelmState(TacSimHelmBoard.None, space, null);
            string mode = space == null ? string.Empty : space.FlightMode;
            // An older server sends a frame without a mode. A refusal, and the answer for a ship that stopped at no port, are no frame.
            bool isOld = space != null && (space.IsDockingActive || mode.Length == 0 && space.HasOrderFrame) || mode is "bubble" or "cluster" or "free_flight";
            if (isOld) return new TacSimHelmState(TacSimHelmBoard.Old, space, null);

            var (flies, lies) = (OfTheCockpit(mode), OfTheTrade(trade));
            bool differs = flies != Place.NotSaid && lies != Place.NotSaid && flies != lies;
            float? since = differs ? before._doubtSince ?? now : null;
            if (differs && before.Board != TacSimHelmBoard.None && now - since.Value < LongestDoubt) return new TacSimHelmState(before.Board, space, since);
            return new TacSimHelmState(BoardOf(flies == Place.NotSaid ? lies : flies, trade, hasTrip), space, since);
        }

        private static Place OfTheCockpit(string mode) => mode switch
        {
            "docked" => Place.Berth, "passage" => Place.Passage, "adrift" => Place.Nowhere, _ => Place.NotSaid,
        };

        private static Place OfTheTrade(TacSimTradeAndShipState trade) => (trade?.BerthState ?? string.Empty) switch
        {
            "docked" or "settled" => Place.Berth, "under_way" => Place.Passage, "elsewhere" => Place.Nowhere, "free_flight" => Place.FreeFlight, _ => Place.NotSaid,
        };

        private static TacSimHelmBoard BoardOf(Place place, TacSimTradeAndShipState trade, bool hasTrip) => place switch
        {
            Place.FreeFlight => TacSimHelmBoard.Old,
            Place.Nowhere => TacSimHelmBoard.Stopped,
            Place.Passage => TacSimHelmBoard.Voyage,
            Place.Berth when trade != null && trade.IsVoyageDeparting => trade.IsLaunchHeld == true ? TacSimHelmBoard.Held : TacSimHelmBoard.Cleared,
            Place.Berth when trade != null && trade.BerthState == "settled" => TacSimHelmBoard.Pad,
            Place.Berth when trade != null && trade.RecentArrivalPort.Length > 0 && !hasTrip => TacSimHelmBoard.Arrived,
            Place.Berth => TacSimHelmBoard.Berth,
            _ => TacSimHelmBoard.Unknown,
        };
    }
}
