using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Space;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>
    /// What the player has picked on the page Tonight: when they are back, and which run the ship flies until then. It files nothing and sends
    /// nothing: <see cref="TacSimNightLook.Orders"/> go under "To file" as the orders of every other window do.
    /// </summary>
    internal sealed class TacSimNight
    {
        /// <summary>What becomes of a purchase of which only a part can be had.</summary>
        internal const string Hold = "hold", Part = "partial";
        /// <summary>The ids of two arrivals. The others are spans as the server takes them (<see cref="TacSimArrival.Later"/>).</summary>
        internal const string Soonest = "soonest", Back = "back";

        /// <summary>What the player typed in a field that follows the run until then. Null: it still does.</summary>
        private string _load, _buyLimit, _saleLimit;
        /// <summary>The ship and the port that the run was picked for.</summary>
        private string _pickedFor;

        /// <summary>The hour as it was typed, and the moment that it was then: the next such hour in the player's own time. It stays that one, over midnight too.</summary>
        internal string Hour { get; private set; } = string.Empty;
        internal long? BackUtc { get; private set; }
        /// <summary>The run by its key, or null for none. Nothing picks one but the player.</summary>
        internal string RunKey { get; private set; }
        internal string Short = Hold, Arrival = Soonest;
        internal bool OwnsBuyLimit => _buyLimit != null;
        internal bool OwnsSaleLimit => _saleLimit != null;

        internal void TypeHour(string typed, long nowUtc)
        {
            Hour = (typed ?? string.Empty).Trim();
            long? today = TacSimOwnTime.MomentOf(Hour, 0, nowUtc);
            BackUtc = today > nowUtc ? today : TacSimOwnTime.MomentOf(Hour, 1, nowUtc);
        }

        /// <summary>The hour of another page, as it was typed there, and its moment. Read anew it could be one of another day.</summary>
        internal void TakeHour(string typed, long? utc) => (Hour, BackUtc) = ((typed ?? string.Empty).Trim(), utc);

        internal void TypeLoad(string typed) => _load = (typed ?? string.Empty).Trim();
        internal void TypeBuyLimit(string typed) => _buyLimit = (typed ?? string.Empty).Trim();
        internal void TypeSaleLimit(string typed) => _saleLimit = (typed ?? string.Empty).Trim();

        /// <summary>Another run fills the load and the limits anew. The same one leaves them as they are.</summary>
        internal void PickRun(string key, TacSimTradeAndShipState trade)
        {
            _pickedFor = PlaceOf(trade);
            if (RunKey == key) return;
            RunKey = key;
            (_load, _buyLimit, _saleLimit) = (null, null, null);
        }

        /// <summary>Its orders are under "To file" now. The hour stays.</summary>
        internal void DropRun()
        {
            (RunKey, _load, _buyLimit, _saleLimit) = (null, null, null, null);
            (Short, Arrival) = (Hold, Soonest);
        }

        /// <summary>Another character plays.</summary>
        internal void Reset()
        {
            DropRun();
            (Hour, BackUtc) = (string.Empty, null);
        }

        private static string PlaceOf(TacSimTradeAndShipState trade) => $"{trade.ShipHullId} {TacSimSpreads.Here(trade)}";

        /// <summary>All of it as things stand now.</summary>
        internal TacSimNightLook LookAt(TacSimHudController hud, long nowUtc)
        {
            var trade = hud.Trade;
            var runs = TacSimSpreads.Runs(trade, true, null, TacSimSpreadOrder.ByFlight);
            // A run starts where this ship lies. Of another ship, or at another port, it is not the one that was picked.
            var run = RunKey == null || _pickedFor != PlaceOf(trade) ? null : runs.Find(one => one.Key == RunKey);
            if (run == null && RunKey != null) DropRun();
            return new TacSimNightLook(this, hud, runs, run, nowUtc, _load ?? run?.Load?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                _buyLimit ?? LimitWords(run == null ? 0 : TacSimEconomyParsers.BuyLimitOf(run.AskMinor)), _saleLimit ?? LimitWords(run == null ? 0 : TacSimEconomyParsers.SaleLimitOf(run.BidMinor)));
        }

        private static string LimitWords(int credits) => credits > 0 ? credits.ToString(CultureInfo.InvariantCulture) : string.Empty;
    }

    /// <summary>What keeps the purchase from all of the load.</summary>
    internal enum TacSimNightLack { None, Price, Hold, Stock, Money }

    /// <summary>
    /// The night as it stands at one moment: the orders, which arrival the ship can keep, its hours, and what the button waits for. It is worked out
    /// anew at each draw. The words are those of <see cref="TacSimNightWords"/>.
    /// </summary>
    internal sealed class TacSimNightLook
    {
        private const double DaySecs = 86_400.0;
        /// <summary>The hour of docking is only about, so two hours that lie nearer together than this are not compared.</summary>
        internal const long ApartSecs = 600L;

        private readonly TacSimHudController _hud;
        private readonly TacSimSailingPlan _plan;
        private readonly TacSimPlanDraft _draft;
        private readonly int _first;

        internal readonly TacSimNight Night;
        internal readonly TacSimTradeAndShipState Trade;
        internal readonly long Now;
        internal readonly IReadOnlyList<TacSimSpreadRun> Runs;
        /// <summary>The picked run, or null.</summary>
        internal readonly TacSimSpreadRun Run;
        /// <summary>What stands in the three fields.</summary>
        internal readonly string Load, BuyLimit, SaleLimit;
        /// <summary>The load in units, or null when the field has no amount that can be sent.</summary>
        internal readonly int? Count;
        /// <summary>The orders of the night. None without a run and without an amount.</summary>
        internal readonly IReadOnlyList<TacSimDraftOrder> Orders = Array.Empty<TacSimDraftOrder>();
        /// <summary>The filed plan with the orders under "To file" and these behind them, as they will stand once they are added. The draft of the player has not got them.</summary>
        internal readonly TacSimPlanAhead Ahead;
        /// <summary>The place of the first of them there.</summary>
        internal int First => _first;
        /// <summary>The way out in real seconds: with what is aboard now, and with a full hold. Nothing that is bought makes the first shorter. Null while nobody has said.</summary>
        internal readonly double? LoadedSecs, FullSecs;

        internal TacSimNightLook(TacSimNight night, TacSimHudController hud, IReadOnlyList<TacSimSpreadRun> runs, TacSimSpreadRun run, long now, string load, string buyLimit, string saleLimit)
        {
            (Night, _hud, Trade, Runs, Run, Now) = (night, hud, hud.Trade, runs, run, now);
            (Load, BuyLimit, SaleLimit) = (load, buyLimit, saleLimit);
            (_plan, _draft, _first) = (hud.SailingPlan, hud.PlanDraft, hud.PlanDraft.Orders.Count);
            Count = TacSimEconomyParsers.WholeOf(load, TacSimEconomyParsers.MaxOrderAmount);
            if (run == null) return;
            (LoadedSecs, FullSecs) = (LoadedOf(hud, run.To), run.Seconds / TacSimIcRate.Now);
            if (Count is int units) Orders = Write(units);
            // A draft of its own, for the numbers and the ports. It can send nothing.
            var preview = new TacSimPlanDraft(_ => { }, () => 0f, () => { });
            preview.Insert(0, _draft.Orders);
            preview.Insert(_first, Orders);
            Ahead = new TacSimPlanAhead(_plan, preview, Trade);
        }

        /// <summary>The chart has this flight for the load of the ship only when that lies there. Else the server sends the flight with a full hold in its place.</summary>
        private static double? LoadedOf(TacSimHudController hud, string to)
        {
            var frame = hud.SolarMap == null ? null : hud.SolarMap.CurrentFrame;
            if (frame == null || !frame.Vantage.IsAboard || TacSimTradeAndShipState.VenueNamed(frame.Vantage.Port, out _) != TacSimSpreads.Here(hud.Trade)) return null;
            return frame.Routes.Find(route => route.Venue == to)?.Loaded?.TotalSeconds / TacSimIcRate.Now;
        }

        private List<TacSimDraftOrder> Write(int units)
        {
            var orders = TacSimEconomyParsers.BuildArbitrageLoopCommands(Run.Good, units, Run.AskMinor, Run.To, Run.BidMinor, includeConsumableFill: true,
                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(_hud.PlanAhead, TacSimSpreads.Here(Trade), Run.From), arrive: Span(Arrival) == null ? null : Arrival, maxLimit: 0, minLimit: 0, onShort: Night.Short)
                .Select(line => TacSimDraftOrder.Of(line, Now)).ToList();
            foreach (var order in orders)
            {
                // As it is typed, also one that cannot be sent: its row says why, as it will on the next page.
                if (order.LimitWord == "min") order.Limit = SaleLimit;
                else if (order.LimitWord == "max" && !order.IsFill) order.Limit = BuyLimit;
            }
            // The moment itself, and never the hour in words: that would be the next such hour when it is read.
            if (Arrival == TacSimNight.Back && orders.FindLast(order => order.Kind == "depart") is { } departure) departure.ArrivesUtc = BackUtc;
            return orders;
        }

        // ---- What stands before these orders ------------------------------------------------------------------------

        /// <summary>Filed orders, or some under "To file", run before these.</summary>
        internal bool HasBefore => _plan.Steps.Count > 0 || _first > 0;

        /// <summary>
        /// They run at once. Only then the hold, the money and the flight of now are theirs, and the hour of leaving is known. While nobody has
        /// said what is filed it is not so.
        /// </summary>
        internal bool RunsAtOnce => _plan.Free.HasValue && !HasBefore && _plan.State != "held" && _plan.State != "paused";

        /// <summary>Their departure is the next one from this berth. Filed purchases and sales can stand before it.</summary>
        internal bool IsNextDeparture => _hud.PlanAhead.IsNext(_first);

        /// <summary>Why they wait for a press of the player on Resume, or null.</summary>
        internal string WaitsForResume => TacSimPlanFoot.WaitsForResume(_plan) ?? (_draft.Orders.Exists(order => order.Kind == "stop") ? TacSimPlanFoot.AfterAStop : null);

        /// <summary>
        /// The purchases are made while the player is ashore: no departure and no stop stands before them, filed or new, and the plan goes on by itself.
        /// False while nobody has said what is filed.
        /// </summary>
        internal bool BuysComeFirst => _plan.Free.HasValue && IsNextDeparture && WaitsForResume == null && !Holds;

        /// <summary>The goods that no order buys for the way back to this port, which comes first then. Null without a way back, and when it has them.</summary>
        internal IReadOnlyList<string> WayBackLacks
        {
            get
            {
                if (Orders.Count == 0 || Orders[0].Kind != "depart") return null;
                int last = _draft.Orders.FindLastIndex(order => order.Kind == "depart");
                var has = _draft.Orders.Skip(last + 1).Where(order => order.IsFill).Select(order => order.Good).ToList();
                if (last < 0) has.AddRange(_plan.Steps.Skip(_plan.Steps.FindLastIndex(step => step.What.Str("kind") == "depart") + 1).Where(step => step.What.Str("qty") == "fill").Select(step => step.What.Str("good")));
                var lacks = new[] { "propellant", "provisions" }.Where(good => !has.Contains(good)).ToList();
                return lacks.Count > 0 ? lacks : null;
            }
        }

        /// <summary>How many more orders fit on the plan now, or null while nobody can say.</summary>
        internal int? Free => _hud.PlanAhead.Free;

        internal string Here => Ref.PortName(TacSimSpreads.Here(Trade));
        internal string ShipName => Trade.ShipHullName.Length > 0 ? Trade.ShipHullName : null;

        // ---- The arrival --------------------------------------------------------------------------------------------

        /// <summary>The moment when the player is back. Null without an hour, and once that has passed: an order for it would be refused on the next page.</summary>
        internal long? BackUtc => Night.BackUtc is long at && at >= Now + TacSimDraftOrder.PastSecs ? at : (long?)null;

        /// <summary>What is wrong with the hour that the player typed, or null.</summary>
        internal string WhyBadHour => Night.Hour.Length == 0 ? null : Night.BackUtc == null ? TacSimRunWords.NoHour : BackUtc == null ? TacSimRunWords.HourIsOver : null;

        /// <summary>Both places are on one body, and the server knows one time for that hop.</summary>
        internal bool HasOneTime => Ref.BodyOfPort(Run.From) is { Length: > 0 } body && body == Ref.BodyOfPort(Run.To);

        /// <summary>The arrival that the orders have.</summary>
        internal string Arrival => HasOneTime ? TacSimNight.Soonest : Night.Arrival;

        /// <summary>In real seconds from now, or null for the soonest and for an hour that is not there.</summary>
        internal double? SecondsOf(string arrival) => arrival == TacSimNight.Back ? BackUtc - Now : Span(arrival);

        private static double? Span(string arrival) => arrival.Length > 2 && arrival[0] == '+' && arrival[arrival.Length - 1] == 'h' ? 3_600.0 * int.Parse(arrival.Substring(1, arrival.Length - 2), CultureInfo.InvariantCulture) : (double?)null;

        /// <summary>The ship cannot fly so fast even with what is aboard now.</summary>
        internal bool IsTooSoon(string arrival) => RunsAtOnce && SecondsOf(arrival) < LoadedSecs;
        /// <summary>It cannot with a full hold.</summary>
        internal bool IsTight(string arrival) => RunsAtOnce && !IsTooSoon(arrival) && !BuysNothing && SecondsOf(arrival) < FullSecs;
        /// <summary>An order of arrival reaches no further. On the day that the clock goes back the next such hour can be an hour more away.</summary>
        internal bool IsTooFar(string arrival) => SecondsOf(arrival) > DaySecs;

        /// <summary>Whether the order can name this arrival. A flight that takes long is no reason against one.</summary>
        internal bool CanArrive(string arrival) => arrival == TacSimNight.Soonest ||
            !IsTooSoon(arrival) && !IsTooFar(arrival) && (arrival != TacSimNight.Back || BackUtc != null && IsNextDeparture);

        /// <summary>A later arrival than the picked one can be picked.</summary>
        internal bool HasLaterArrival => !HasOneTime && DocksUtc is long docks && TacSimArrival.Later.Append(TacSimNight.Back).Any(arrival => CanArrive(arrival) && Now + SecondsOf(arrival) > docks + ApartSecs);

        /// <summary>About when the ship docks there. Null where nobody can say: the flight is not known, orders run before these, or the ship waits for its captain. And where it stays.</summary>
        internal long? DocksUtc
        {
            get
            {
                if (Run == null || !RunsAtOnce || !Trade.IsAboard || Holds) return null;
                double? takes = Arrival == TacSimNight.Soonest || IsTight(Arrival) ? IsSoonestFull ? FullSecs : LoadedSecs : SecondsOf(Arrival);
                return takes is double secs ? Now + (long)secs : (long?)null;
            }
        }

        // ---- The load -----------------------------------------------------------------------------------------------

        /// <summary>What the soonest flight still lacks is known: the flight, the tank and the provisions.</summary>
        internal bool KnowsNeeds => Run.Seconds != null && Trade.KnowsTank && Trade.KnowsStores;
        /// <summary>The money for it is taken off. For another arrival the server keeps back another sum, and nobody knows it here.</summary>
        internal bool KeepsForFlight => Arrival == TacSimNight.Soonest && KnowsNeeds;

        /// <summary>The most that the money buys of it, after what the soonest flight still lacks where that is the one. Null while nobody knows the money.</summary>
        internal long? MoneyBuys => Trade.KnownCreditsMinor is long credits ? Math.Max(0L, credits - (KeepsForFlight ? Run.LacksMinor : 0L)) / Run.AskMinor : (long?)null;

        /// <summary>
        /// How much of the load can be had now, and the first thing that keeps the ship from all of it, in the order of the server: a price over the limit buys
        /// nothing. Only for orders that run at once. Of others nobody knows it, and then it is all.
        /// </summary>
        internal (TacSimNightLack Lack, long Units) Gets
        {
            get
            {
                if (!(Count is int units)) return (TacSimNightLack.None, 0L);
                if (!RunsAtOnce) return (TacSimNightLack.None, units);
                if (TacSimEconomyParsers.WholeOf(BuyLimit, int.MaxValue) is int limit && limit * 100L < Run.AskMinor) return (TacSimNightLack.Price, 0L);
                var gets = (Lack: TacSimNightLack.None, Units: (long)units);
                void Cut(long? to, TacSimNightLack by)
                {
                    if (to < gets.Units) gets = (by, to.Value);
                }
                Cut(Trade.RoomAboard(Run.Good), TacSimNightLack.Hold);
                Cut(Run.Stock, TacSimNightLack.Stock);
                Cut(MoneyBuys, TacSimNightLack.Money);
                return gets;
            }
        }

        /// <summary>As things stand the plan holds at the purchase, and the ship stays at the berth.</summary>
        internal bool Holds => Night.Short == TacSimNight.Hold && Gets.Lack != TacSimNightLack.None;
        /// <summary>The ship leaves without any of the load.</summary>
        internal bool BuysNothing => Night.Short == TacSimNight.Part && Gets.Lack != TacSimNightLack.None && Gets.Units == 0L;
        /// <summary>The flight of a full hold counts as the soonest, and only without the load that with what is aboard now.</summary>
        internal bool IsSoonestFull => !BuysNothing || LoadedSecs == null;
        /// <summary>What the ship has of it at the other port, or null without an amount and when it stays.</summary>
        internal long? Brings => Count == null || Holds ? (long?)null : Gets.Units;

        /// <summary>The port has none of this good to sell now. False while nobody has read that.</summary>
        internal bool IsSoldOut(string good) => TacSimOrderGoods.PriceAt(Trade, good, true, TacSimSpreads.Here(Trade)) is { IsKnown: true, Minor: null };

        // ---- What the button waits for ------------------------------------------------------------------------------

        /// <summary>
        /// Why these orders cannot go under "To file" now: a word for the button, or a sentence over it. Both are null where the page says it already,
        /// at the arrival. <c>IsOn</c>: they can.
        /// </summary>
        internal (bool IsOn, string Stop, string Why) Gate
        {
            get
            {
                (bool, string, string) Off(string why) => (false, null, why);
                if (_hud.ShipStop is { } stop) return (false, stop, null);
                if (Run == null) return Off("Pick a run.");
                // What was typed by hand can go where the client could not tell the load.
                if (Run.Load != null && !TacSimSpreads.CanBePlanned(Trade, Run)) return Off(TacSimNightWords.WhyOff(Run, Trade, false));
                if (Count == null) return Off(Load.Length == 0 ? "Type an amount." : "An amount is a whole number from 1 to 100,000.");
                if ((TacSimDraftOrder.WhyBadLimit(BuyLimit) ?? TacSimDraftOrder.WhyBadLimit(SaleLimit)) is { } limit) return Off(limit);
                if (!CanArrive(Arrival)) return Off(null);
                if (_plan.MayTradeHold == false) return Off("You may fly this ship, but not trade from its hold.");
                return _hud.WhyNoRun(Orders.Count) is { } why ? Off(why) : (true, null, null);
            }
        }
    }
}
