using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Space;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>How the player's ship stands to the solar chart: whether there is one, whether it lies at a berth, and what stops it.</summary>
    internal readonly struct TacSimChartStand
    {
        internal readonly bool HasShip;
        /// <summary>Cleared to leave and still at the berth.</summary>
        internal readonly bool IsDeparting;
        internal readonly bool IsUnderWay, IsInFreeFlight;
        /// <summary>It lies at no berth and is on no passage: in free flight, or stopped at no port. No feed says where it is, no passage starts there, and the autopilot takes it on.</summary>
        internal readonly bool IsAtNoBerth;
        /// <summary>`Hull wrecked` or `Docking`, or null.</summary>
        internal readonly string Stop;

        internal TacSimChartStand(TacSimTradeAndShipState trade, SpaceFlightController space)
        {
            HasShip = trade != null && trade.ShipHullId.Length > 0;
            IsDeparting = trade != null && trade.IsVoyageDeparting && trade.HasPassage;
            IsUnderWay = trade != null && trade.HasPassage && !IsDeparting;
            IsInFreeFlight = trade != null && trade.BerthState == "free_flight";
            IsAtNoBerth = IsInFreeFlight || HasShip && !trade.AtBerth && !trade.HasPassage;
            Stop = space == null ? null : space.IsHullWrecked ? "Hull wrecked" : space.IsDockingActive ? "Docking" : null;
        }

        internal static TacSimChartStand Of(TacSimChartState state) => new TacSimChartStand(state.Trade, state.Space);

        /// <summary>The chart is of a port where the ship does not lie, so its flights start at the wrong port.</summary>
        internal bool IsAway => IsUnderWay || IsAtNoBerth;
        /// <summary>The fuel of the trip is out of the tank.</summary>
        internal bool HasPassage => IsUnderWay || IsDeparting;
    }

    internal enum TacSimChartTradeCase
    {
        /// <summary>Nobody can say, or it does not matter there.</summary>
        None,
        /// <summary>A landing site.</summary>
        NoMarket,
        /// <summary>There is no bulletin.</summary>
        NoPrices,
        /// <summary>The hold is empty: how many goods gain there. None is named (ruled on 2026-12-31).</summary>
        Gains,
        /// <summary>What the cargo brings.</summary>
        Cargo,
        /// <summary>Nobody there buys any of the cargo.</summary>
        NoBuyer
    }

    /// <summary>What trade there is at a port, for the row of the table and for the card. Both have it from here, so they never say two things.</summary>
    internal readonly struct TacSimChartTrade
    {
        internal readonly TacSimChartTradeCase Case;
        internal readonly int Goods;
        /// <summary>What the player gets for all that the port takes, after the Co-op's share.</summary>
        internal readonly long SumMinor;
        /// <summary>The gain or the loss on it, or null when a part of it was mined or came at a price that nobody knows.</summary>
        internal readonly long? GainMinor;
        /// <summary>`62 t of metal ore, run-of-mine, at 70 cr a tonne` for one good alone, else nothing.</summary>
        internal readonly string Lot;

        internal TacSimChartTrade(TacSimChartTradeCase how, int goods = 0, long sumMinor = 0L, long? gainMinor = null, string lot = null) =>
            (Case, Goods, SumMinor, GainMinor, Lot) = (how, goods, sumMinor, gainMinor, lot);

        internal string Sum => $"about {TacSimKitWords.Credits(100L * TacSimTradeAndShipState.RoundHalfUp(SumMinor / 100.0))}";
        internal string Gain => GainMinor is { } gain ? TacSimTradeWords.Signed(100L * TacSimTradeAndShipState.RoundHalfUp(gain / 100.0)) : null;
        internal TacSimKitInk Ink => GainMinor > 0L ? TacSimKitInk.Gain : GainMinor < 0L ? TacSimKitInk.Loss : TacSimKitInk.Plain;
        internal string Words => Case switch
        {
            TacSimChartTradeCase.NoMarket => "no market",
            TacSimChartTradeCase.NoPrices => "no prices yet",
            TacSimChartTradeCase.Gains => TacSimChartWords.Gains(Goods),
            TacSimChartTradeCase.NoBuyer => "no buyer there",
            TacSimChartTradeCase.Cargo => Sum,
            _ => "–",
        };
    }

    /// <summary>The trade of all ports for one draw. What the bulletin gains from here is read once for all of them.</summary>
    internal sealed class TacSimChartTrades
    {
        private readonly TacSimTradeAndShipState _trade;
        private readonly bool _isKnown, _hasCargo;
        private Dictionary<string, int> _gains;

        internal TacSimChartTrades(TacSimChartState state)
        {
            _trade = state.Trade;
            if (_trade == null || state.Frame == null || TacSimChartStand.Of(state).IsAway) return;
            // The sums start at the port where the ship lies, or the player without one. A chart of another port has other flights.
            string here = state.Frame.Places.FirstOrDefault(place => place.IsHere)?.Venue;
            if (string.IsNullOrEmpty(here) || here != TacSimSpreads.Here(_trade)) return;
            _hasCargo = _trade.CargoLots.Exists(lot => lot != null && lot.Quantity > 0 && !lot.IsSupply);
            bool isUnread = !_hasCargo && _trade.ShipHullId.Length > 0 && !_trade.KnowsHoldMass;
            // Nothing is sold on a pad, so nothing can be bought for a trip either.
            _isKnown = _hasCargo || !isUnread && !state.IsOnPad;
        }

        internal TacSimChartTrade Of(SolarChartPlace place)
        {
            if (place.IsSite) return new TacSimChartTrade(TacSimChartTradeCase.NoMarket);
            if (!_isKnown || place.IsHere || place.Route == null) return default;
            if (!_trade.HasMarketBulletin) return new TacSimChartTrade(TacSimChartTradeCase.NoPrices);
            if (!_hasCargo) return new TacSimChartTrade(TacSimChartTradeCase.Gains, Gains.TryGetValue(place.Venue, out int goods) ? goods : 0);
            if (!_trade.TryEstimateDestinationCargoNetPnl(place.Venue, out var pays) || pays.NetProceedsMinor <= 0L) return new TacSimChartTrade(TacSimChartTradeCase.NoBuyer);
            return new TacSimChartTrade(TacSimChartTradeCase.Cargo, pays.GoodCount, pays.NetProceedsMinor, pays.KnowsGain ? pays.NetPnlMinor : (long?)null, pays.GoodCount == 1 ? LotOf(pays.Good, pays.NetProceedsMinor) : null);
        }

        /// <summary>From here to one port there is one run of a good.</summary>
        private Dictionary<string, int> Gains => _gains ??= TacSimSpreads.Runs(_trade, true, null, TacSimSpreadOrder.ByGood).GroupBy(run => run.To, StringComparer.Ordinal)
            .ToDictionary(port => port.Key, port => port.Count(), StringComparer.Ordinal);

        private string LotOf((string Slug, int Takes, int Held, long BidMinor) good, long sumMinor)
        {
            string unit = _trade.FindGoodByNameOrCode(good.Slug)?.LedgerUnit, per = TacSimTradeWords.PerUnit(unit);
            string price = $"{TacSimKitWords.Credits(good.BidMinor)}{(per.Length > 0 ? $" {per}" : string.Empty)}";
            string takes = good.Takes < good.Held ? ", all that the port takes" : string.Empty, share = sumMinor < good.Takes * good.BidMinor ? ", less the Co-op's share" : string.Empty;
            return $"{TacSimTradeWords.Goods(good.Takes, unit, TacSimTradeWords.NameOf(_trade, good.Slug, null, isAsset: false))}{takes}, at {price}{share}";
        }
    }

    /// <summary>
    /// The rows of the ports and the landing sites on the solar chart. The ports stand in the order of the flight time that their column shows, which
    /// is a fact and no advice, and the sites by their names.
    /// </summary>
    internal static class TacSimChartRows
    {
        internal const string NoRoute = "No route from here", NotPlannable = "not plannable", ByName = "by name", OutAlone = "by name · the way out alone";

        /// <summary>The key of the head of a group.</summary>
        internal static string GroupOf(string body) => $"group:{body}";

        internal static string Tonnes(double tonnes) => $"{tonnes.ToString("0.#", CultureInfo.InvariantCulture)} t";
        internal static string Figures(double icSecs, double burnT) => $"{TacSimChartWords.Span(icSecs)} · {Tonnes(burnT)}";

        /// <summary>The site is on the body where the chart is of, so its flight is a hop.</summary>
        internal static bool IsHop(TacSimSolarChartFrame frame, SolarChartPlace place) =>
            string.Equals(frame.PrimaryBodyId(place.Body), frame.PrimaryBodyId(frame.Vantage.Body), StringComparison.OrdinalIgnoreCase);

        internal static TacSimKitColumn[] Columns(TacSimChartState state, bool isAway) => Columns(state.IsOnPad, state.HasOwnLoad && !isAway, isAway);

        /// <param name="atLoad">With the figures at the load aboard before those of a full hold.</param>
        internal static TacSimKitColumn[] Columns(bool isOnPad, bool atLoad, bool isAway)
        {
            var columns = new List<TacSimKitColumn> { new TacSimKitColumn { Head = isOnPad ? "Home port" : "Ports, by flight time", Least = 156f, Grows = true } };
            // With two loads they leave the port the room for `Shipyard on Phobos, Mars` on one line at the smallest window, and one alone has room for `No route from here`.
            if (atLoad) columns.Add(new TacSimKitColumn { Head = "Load now", Least = 106f, IsRight = true });
            columns.Add(new TacSimKitColumn { Head = "Full hold", Least = atLoad ? 106f : 122f, IsRight = true });
            if (!isAway) columns.Add(new TacSimKitColumn { Head = "Trade there", Least = 94f });
            columns.Add(new TacSimKitColumn());
            return columns.ToArray();
        }

        /// <param name="open">A press on the row of a place.</param>
        /// <param name="spreads">A press on its count of goods.</param>
        internal static List<TacSimKitTableRow> Of(TacSimChartState state, bool isAway, Func<SolarChartPlace, TacSimChartTrade> trade, Action<SolarChartPlace> open, Action<SolarChartPlace> spreads)
        {
            var frame = state.Frame;
            var rows = new List<TacSimKitTableRow>();
            if (frame == null) return rows;
            bool atLoad = state.HasOwnLoad && !isAway;
            SolarChartPassage Shown(SolarChartPlace place) => atLoad ? place.Route?.Loaded : place.Route?.Full;
            TacSimKitTableRow Row(SolarChartPlace place) => RowOf(state, place, atLoad, isAway, trade, open, spreads);

            // Those that go now by the figure of the first load, then those that nobody can plan at it, and then those without a route.
            var ports = frame.Places.Where(place => !place.IsSite && !place.IsHere).ToList();
            if (state.IsOnPad) ports.RemoveAll(place => place.Route == null);
            rows.AddRange(ports.OrderBy(place => place.Route == null).ThenBy(place => Shown(place) == null).ThenBy(place => Shown(place)?.TotalSeconds ?? 0.0).ThenBy(place => place.Name, StringComparer.OrdinalIgnoreCase).Select(Row));
            if (state.IsOnPad) return rows;

            string here = frame.PrimaryBodyId(frame.Vantage.Body);
            var bodies = frame.Places.Where(place => place.IsSite && !place.IsHere).GroupBy(place => frame.PrimaryBodyId(place.Body), StringComparer.OrdinalIgnoreCase)
                .OrderBy(body => !string.Equals(body.Key, here, StringComparison.OrdinalIgnoreCase)).ThenBy(body => frame.NameOf(body.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var body in bodies)
            {
                rows.Add(new TacSimKitTableRow { Key = GroupOf(body.Key), Group = $"Landing sites on {frame.NameOf(body.Key)}", Aside = body.Any(place => place.Route != null) ? OutAlone : ByName });
                rows.AddRange(body.OrderBy(place => place.Name, StringComparer.OrdinalIgnoreCase).Select(Row));
            }
            return rows;
        }

        private static TacSimKitTableRow RowOf(TacSimChartState state, SolarChartPlace place, bool atLoad, bool isAway, Func<SolarChartPlace, TacSimChartTrade> trade, Action<SolarChartPlace> open, Action<SolarChartPlace> spreads)
        {
            bool isOfQuest = place.Venue == state.QuestPort, isHop = place.IsSite && IsHop(state.Frame, place);
            var cells = new List<TacSimKitCell>
            {
                new TacSimKitCell { Words = place.Name, IsStrong = true, Ink = isOfQuest ? TacSimKitInk.Quest : TacSimKitInk.Plain, Second = isHop ? null : place.About?.Kind },
            };
            if (place.Route == null)
            {
                // Under way "here" is not where the ship is.
                cells.Add(Quiet(isAway ? "no route" : NoRoute, atLoad ? 2 : 1));
                if (atLoad) cells.Add(null);
            }
            else
            {
                if (atLoad) cells.Add(LoadOf(place.Route.Loaded, isHop));
                cells.Add(LoadOf(place.Route.Full, isHop));
            }
            if (!isAway) cells.Add(TradeOf(trade(place), () => spreads(place)));
            return new TacSimKitTableRow
            {
                Key = place.Venue, IsOfQuest = isOfQuest, IsPicked = state.Pick.Kind == TacSimChartPicks.Place && state.Pick.Port == place.Venue, Open = () => open(place), Cells = cells.ToArray(),
            };
        }

        private static TacSimKitCell Quiet(string words, int span = 1) => new TacSimKitCell { Words = words, Ink = TacSimKitInk.Quiet, Span = span };

        private static TacSimKitCell LoadOf(SolarChartPassage passage, bool isHop)
        {
            if (passage == null) return Quiet(NotPlannable);
            if (isHop) return new TacSimKitCell { Words = Figures(passage.TotalSeconds, passage.BurnTonnes), IsFigure = true };
            return new TacSimKitCell { Words = TacSimChartWords.Span(passage.TotalSeconds), IsFigure = true, Second = Tonnes(passage.BurnTonnes), SecondIsFigure = true };
        }

        private static TacSimKitCell TradeOf(TacSimChartTrade trade, Action open)
        {
            if (trade.Case == TacSimChartTradeCase.Gains && trade.Goods > 0) return new TacSimKitCell { Parts = new[] { (trade.Words, open) } };
            if (trade.Case != TacSimChartTradeCase.Cargo) return Quiet(trade.Words);
            if (trade.Gain != null) return new TacSimKitCell { Words = trade.Gain, IsFigure = true, Ink = trade.Ink, Second = trade.Sum };
            const string About = "about";
            return new TacSimKitCell { First = About, Words = trade.Sum.Substring(About.Length + 1), IsFigure = true };
        }
    }
}
