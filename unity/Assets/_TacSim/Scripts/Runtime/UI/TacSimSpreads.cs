using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>In what order the runs stand. Each goes by a figure or a name that the table shows, and none is an opinion.</summary>
    internal enum TacSimSpreadOrder
    {
        ByGood, ByHour,
        /// <summary>One run behind the other by the time of its flight, then by the names of the port and the good. What has no flight comes last.</summary>
        ByFlight
    }

    /// <summary>What keeps a load from being larger.</summary>
    internal enum TacSimLoadLimit { None, Hold, Cash, Stock, Buyer }

    /// <summary>What is known of the flight of a run.</summary>
    internal enum TacSimFlightState
    {
        Known,
        /// <summary>The port where she lies clears nobody for the other one.</summary>
        NoRoute,
        /// <summary>The run starts at a port where she does not lie. The server tells flights from her berth alone.</summary>
        FromElsewhere,
        /// <summary>The sky chart of this port has not come yet.</summary>
        NotRead,
        /// <summary>There is a route, and nobody can fly it today with a full hold.</summary>
        NotPlanned,
        /// <summary>She lies at no port.</summary>
        AtSea
    }

    /// <summary>A good of the bulletin that sells at one port for more than it costs at another.</summary>
    internal sealed class TacSimSpreadRun
    {
        public string Key, Good, GoodName, Unit, From, FromName, To, ToName;
        /// <summary>It is bought where she lies, or where the player stands while they have no ship.</summary>
        public bool StartsHere;
        public long AskMinor, BidMinor;
        /// <summary>The gain in parts of the price, in percent.</summary>
        public int Percent;
        /// <summary>How much is for sale, and how much is bought, at those two prices.</summary>
        public int Stock, Takes;
        /// <summary>The most that she can carry of it now, and what limits it. Null while the hold or the money is not known, and without a ship.</summary>
        public int? Load;
        public TacSimLoadLimit Limit;
        public TacSimFlightState Flight;
        /// <summary>How long it takes, in seconds of the game, with a full hold at the soonest arrival.</summary>
        public double? Seconds;
        /// <summary>What that flight burns, and the crew-days that it takes for one aboard.</summary>
        public int? BurnT, CrewDays;
        /// <summary>The fuel and the stores of that flight.</summary>
        public long? CostMinor;
        /// <summary>What the fuel and the stores cost that she still lacks for that flight, or 0 when nobody knows. A plan buys no cargo with this money.</summary>
        public long LacksMinor;
        /// <summary>What the load gains less that, and the same for an hour of the player's time.</summary>
        public long? LeftMinor, HourMinor;
        /// <summary>How much more a unit of it brings at that port when a works mills it first, or 0. Then what it becomes, and how much of that the port takes.</summary>
        public long RefinedMoreMinor;
        public string RefinedName, RefinedUnit;
        public int RefinedTakes;

        public long GainMinor => BidMinor - AskMinor;
    }

    /// <summary>Two runs that take her out and home again, neither with an empty hold.</summary>
    internal sealed class TacSimRoundTrip
    {
        public string Key;
        public TacSimSpreadRun Out, Back;
        /// <summary>By the money that she has after the first sale, and the room that is free then.</summary>
        public int BackLoad;
        public long OutMinor, BackMinor;
        /// <summary>What the Co-op takes of both sales out of a chartered hold. The two figures over it are without it.</summary>
        public long ShareMinor;
    }

    /// <summary>
    /// The free bulletin as a list of runs: what each load gains, what its flight takes, and what is left. All of it is worked out from what the
    /// server has sent already. The web has the same sums (`tradePlans.ts`), and `fixtures/spreads.json` holds both to them.
    /// </summary>
    internal static class TacSimSpreads
    {
        /// <summary>In seconds of the game.</summary>
        internal const double Day = 86_400.0;

        /// <summary>The port where a run can start now: where her ship lies, else where the player stands. Nothing while she is on her way.</summary>
        internal static string Here(TacSimTradeAndShipState trade) => IsAtSea(trade) ? string.Empty : trade.PlanningPort;

        /// <summary>A ship is there, and she lies at no berth.</summary>
        internal static bool IsAtSea(TacSimTradeAndShipState trade) => !trade.AtBerth && (trade.IsAboard || trade.ShipHullId.Length > 0);

        // ---- The runs -----------------------------------------------------------------------------------------

        /// <param name="search">A part of the name of a good or a port, or nothing for all.</param>
        internal static List<TacSimSpreadRun> Runs(TacSimTradeAndShipState trade, bool fromHereOnly, string search, TacSimSpreadOrder order)
        {
            string here = Here(trade);
            var runs = trade.ComputeBulletinSpreadMatrix().Where(pair => Stows(trade, pair.GoodSlug)).Select(pair => Of(trade, pair, here)).Where(run => (!fromHereOnly || run.StartsHere) && Matches(run, search)).ToList();
            if (order == TacSimSpreadOrder.ByFlight)
                return runs.OrderBy(run => run.Seconds ?? double.MaxValue).ThenBy(run => run.ToName, StringComparer.OrdinalIgnoreCase).ThenBy(run => run.GoodName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(run => run.FromName, StringComparer.OrdinalIgnoreCase).ToList();
            var goods = runs.GroupBy(run => run.Good, StringComparer.Ordinal).Select(good => (Name: good.First().GoodName, Here: good.Any(run => run.StartsHere), Most: good.Max(run => run.HourMinor),
                Runs: good.OrderBy(run => order == TacSimSpreadOrder.ByHour && run.HourMinor.HasValue ? -run.HourMinor.Value : long.MaxValue).ThenBy(run => run.Seconds ?? double.MaxValue)
                    .ThenByDescending(run => run.StartsHere).ThenBy(run => run.FromName, StringComparer.OrdinalIgnoreCase).ThenBy(run => run.ToName, StringComparer.OrdinalIgnoreCase)));
            return goods.OrderBy(good => order == TacSimSpreadOrder.ByHour && good.Most.HasValue ? -good.Most.Value : long.MaxValue).ThenByDescending(good => good.Here)
                .ThenBy(good => good.Name, StringComparer.OrdinalIgnoreCase).SelectMany(good => good.Runs).ToList();
        }

        /// <summary>
        /// Whether the hull has a place for a good at all. Ore goes into a prospector alone, and no hull has a place for what is stowed as a kit,
        /// such as relay blanks. While nobody has said which hull it is, every good counts.
        /// </summary>
        internal static bool Stows(TacSimTradeAndShipState trade, string good) => WhyNotStowed(trade, good) == null;

        internal const string NoOre = "this ship takes no ore", NoPlace = "this ship has no place for it";

        /// <summary>The same in words, or null when it has a place.</summary>
        internal static string WhyNotStowed(TacSimTradeAndShipState trade, string good)
        {
            string stowage = trade.FindGoodByNameOrCode(good)?.Stowage;
            return !(TacSimBelts.TakesOre(trade) is { } takesOre) ? null : stowage == "stow.kit" ? NoPlace : stowage == "stow.ore" && !takesOre ? NoOre : null;
        }

        private static bool Has(string words, string search) => !string.IsNullOrEmpty(words) && words.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>By the words that a command takes too: a player who types `luna` there finds Aitken Highport here.</summary>
        private static bool Matches(TacSimSpreadRun run, string search) =>
            string.IsNullOrEmpty(search) || new[] { run.GoodName, run.FromName, run.ToName, run.Good, run.From, run.To }.Any(words => Has(words, search));

        private static string Venue(string port)
        {
            string venue = TacSimTradeAndShipState.VenueNamed(port, out _);
            return venue.Length > 0 ? venue : port;
        }

        private static TacSimSpreadRun Of(TacSimTradeAndShipState trade, TacSimTradeAndShipState.BulletinCommoditySpreadRow pair, string here)
        {
            var run = new TacSimSpreadRun
            {
                Key = $"{pair.GoodSlug}:{pair.BuyPortId}:{pair.SellPortId}", Good = pair.GoodSlug, GoodName = TacSimTradeWords.NameOf(trade, pair.GoodSlug, null, false), Unit = UnitOf(trade, pair.GoodSlug),
                From = Venue(pair.BuyPortId), FromName = pair.BuyPortName, To = Venue(pair.SellPortId), ToName = pair.SellPortName,
                AskMinor = pair.BuyAskMinor, BidMinor = pair.SellBidMinor, Percent = (int)pair.RoiPercent, Stock = pair.BuyAskQty, Takes = pair.SellBidQty,
            };
            run.StartsHere = here.Length > 0 && run.From == here;
            var passage = Fly(trade, run, here);
            (run.Load, run.Limit) = LoadOf(run, trade.RoomAboard(run.Good), trade.KnownCreditsMinor - run.LacksMinor);
            if (passage.HasValue && run.Load > 0) Gain(run, passage.Value.Seconds);
            Refine(trade, run);
            return run;
        }

        private static string UnitOf(TacSimTradeAndShipState trade, string good) => trade.FindGoodByNameOrCode(good)?.LedgerUnit ?? string.Empty;

        /// <summary>The smallest of the hold, the money, the stock and the buyer, and which of them it is.</summary>
        /// <param name="room">How much of it the ship can take then, or null while nobody knows.</param>
        /// <param name="cashMinor">
        /// All of the money but for what the ship still lacks for the flight (<see cref="TacSimSpreadRun.LacksMinor"/>): the server keeps that back, and does not buy at all
        /// when the rest is too little for the order.
        /// </param>
        internal static (int? Load, TacSimLoadLimit Limit) LoadOf(TacSimSpreadRun run, int? room, long? cashMinor)
        {
            // Not known is not 0.
            if (room == null || cashMinor == null) return (null, TacSimLoadLimit.None);
            var most = (Load: (long)room.Value, Limit: TacSimLoadLimit.Hold);
            void Cut(long to, TacSimLoadLimit by)
            {
                if (to < most.Load) most = (to, by);
            }
            Cut(Math.Max(0L, cashMinor.Value) / run.AskMinor, TacSimLoadLimit.Cash);
            Cut(run.Stock, TacSimLoadLimit.Stock);
            Cut(run.Takes, TacSimLoadLimit.Buyer);
            return ((int)most.Load, most.Limit);
        }

        private static (double Seconds, int SoloDays, int BurnT)? Fly(TacSimTradeAndShipState trade, TacSimSpreadRun run, string here)
        {
            run.Flight = FlightOf(trade, run, here);
            if (run.Flight != TacSimFlightState.Known || !(trade.PassageInView(run.From, run.To) is { } passage)) return null;
            long fuel = PriceOf(trade, "propellant", run.From), stores = PriceOf(trade, "provisions", run.From);
            (run.Seconds, run.BurnT, run.CrewDays) = (passage.Seconds, passage.BurnT, passage.SoloDays);
            run.CostMinor = passage.BurnT * fuel + passage.SoloDays * stores;
            run.LacksMinor = LacksOf(trade, passage.BurnT, passage.SoloDays, fuel, stores);
            return passage;
        }

        /// <summary>The fuel for maneuvers has to be aboard beside the burn. What nobody has said is not missing.</summary>
        private static long LacksOf(TacSimTradeAndShipState trade, int burnT, int soloDays, long fuel, long stores) =>
            (trade.KnowsTank ? Math.Max(0, burnT + trade.ChartManeuverT - trade.TankTonnes) * fuel : 0L) + (trade.KnowsStores ? Math.Max(0, soloDays - trade.StoresCrewDays) * stores : 0L);

        /// <summary>What the fuel and the stores cost that the ship lacks for the flight from here to this port, or 0 while nobody knows the flight.</summary>
        internal static long LacksFor(TacSimTradeAndShipState trade, string from, string to) =>
            trade.PassageInView(from, to) is { } passage ? LacksOf(trade, passage.BurnT, passage.SoloDays, PriceOf(trade, "propellant", from), PriceOf(trade, "provisions", from)) : 0L;

        private static void Gain(TacSimSpreadRun run, double seconds)
        {
            run.LeftMinor = run.GainMinor * run.Load.Value - run.CostMinor;
            // A flight of nothing has no hour. The figure is a whole credit: more would be a promise.
            if (seconds > 0.0) run.HourMinor = 100L * TacSimTradeAndShipState.RoundHalfUp(run.LeftMinor.Value / 100.0 * 3_600.0 * TacSimIcRate.Now / seconds);
        }

        private static TacSimFlightState FlightOf(TacSimTradeAndShipState trade, TacSimSpreadRun run, string here)
        {
            if (IsAtSea(trade)) return TacSimFlightState.AtSea;
            if (!run.StartsHere) return TacSimFlightState.FromElsewhere;
            if (!trade.HasChartHere) return TacSimFlightState.NotRead;
            if (!trade.ClearsFor(run.To)) return TacSimFlightState.NoRoute;
            return trade.PassageInView(here, run.To).HasValue ? TacSimFlightState.Known : TacSimFlightState.NotPlanned;
        }

        internal static IEnumerable<PortBulletinQuote> Quotes(TacSimTradeAndShipState trade, string good) =>
            trade.BulletinByGood.TryGetValue(good, out var quotes) && quotes != null ? quotes.Where(quote => quote != null) : Enumerable.Empty<PortBulletinQuote>();

        internal static string PortOf(PortBulletinQuote quote) => Venue((string.IsNullOrEmpty(quote.PortId) ? quote.Venue : quote.PortId ?? string.Empty).Trim().ToLowerInvariant());

        /// <summary>What a tonne of fuel or a crew-day of stores costs at this port. Where it has none, what the first port of the bulletin asks, and else the price of the catalog.</summary>
        internal static long PriceOf(TacSimTradeAndShipState trade, string good, string port)
        {
            var asks = Quotes(trade, good).Where(quote => quote.BestAskMinor > 0L).ToList();
            if (asks.Count > 0) return (asks.Find(quote => PortOf(quote) == port) ?? asks[0]).BestAskMinor.Value;
            int catalog = trade.FindGoodByNameOrCode(good)?.ReferencePriceCr ?? 0;
            return catalog > 0 ? catalog * 100L : Ref.GoodPrice(good);
        }

        /// <summary>A works can mill the good on the way to its buyer. That counts only when the same port buys what comes out (53a B-347).</summary>
        private static void Refine(TacSimTradeAndShipState trade, TacSimSpreadRun run)
        {
            var mill = Ref.MillOf(run.Good);
            var bid = mill == null ? null : Quotes(trade, mill.Output).FirstOrDefault(quote => quote.BestBidMinor > 0L && PortOf(quote) == run.To);
            if (bid == null) return;
            long more = TacSimTradeAndShipState.RoundHalfUp(bid.BestBidMinor.Value * mill.OutputQty / (double)mill.Inputs[0].Qty) - run.BidMinor;
            if (more <= 0L) return;
            (run.RefinedMoreMinor, run.RefinedTakes) = (more, bid.BidQuantity);
            (run.RefinedName, run.RefinedUnit) = (TacSimTradeWords.NameOf(trade, mill.Output, null, false), UnitOf(trade, mill.Output));
        }

        // ---- Out and back ---------------------------------------------------------------------------------------

        /// <summary>
        /// Every pair of runs from here to a port and home again, by the flight out. Which one is worth it, the player says. The bulletin tells
        /// no flight home.
        /// </summary>
        internal static List<TacSimRoundTrip> Loops(TacSimTradeAndShipState trade, string search)
        {
            string here = Here(trade);
            var trips = new List<TacSimRoundTrip>();
            if (here.Length == 0) return trips;
            var runs = Runs(trade, false, null, TacSimSpreadOrder.ByGood);
            foreach (var outward in runs.Where(run => CanBePlanned(trade, run)))
                foreach (var home in runs.Where(run => run.From == outward.To && run.To == here && IsOrdered(run) && Ref.HasRoute(run.From, here)))
                {
                    long gain = outward.GainMinor * outward.Load.Value;
                    long share = ShareOf(trade, outward, outward.Load.Value);
                    // What she carried out is sold then, so its room is free again, and what the player gets for it is in the purse.
                    int load = LoadOf(home, trade.RoomAboard(home.Good), trade.KnownCreditsMinor - outward.LacksMinor + gain - share).Load ?? 0;
                    if (load == 0 || !Matches(outward, search) && !Matches(home, search)) continue;
                    trips.Add(new TacSimRoundTrip
                    {
                        Key = $"loop:{outward.Good}:{outward.To}:{home.Good}", Out = outward, Back = home, BackLoad = load, OutMinor = gain, BackMinor = home.GainMinor * load, ShareMinor = share + ShareOf(trade, home, load),
                    });
                }
            return trips.OrderBy(trip => trip.Out.Seconds ?? double.MaxValue).ThenBy(trip => trip.Out.ToName, StringComparer.OrdinalIgnoreCase).ThenBy(trip => trip.Out.GoodName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(trip => trip.Back.GoodName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>What the Co-op takes when so many are sold at the end of the run: nothing without a charter.</summary>
        private static long ShareOf(TacSimTradeAndShipState trade, TacSimSpreadRun run, int load) => TacSimTradeAndShipState.ComputeSaleNetProceeds(
            run.BidMinor, load, referenceMinor: trade.ResolveGoodReferencePriceMinor(run.Good, run.BidMinor), coopSharePermille: trade.CharterSharePermille).CoopShareMinor;

        // ---- The plan ---------------------------------------------------------------------------------------------

        /// <summary>Whether a sailing plan can carry it out: it starts here, there is something to load, she can clear for the port, and the good is one that an order takes.</summary>
        internal static bool CanBePlanned(TacSimTradeAndShipState trade, TacSimSpreadRun run) => run.StartsHere && run.Load > 0 && IsOrdered(run) && Clears(trade, run.To);

        private static bool IsOrdered(TacSimSpreadRun run) => TacSimEconomyParsers.IsStandingOrderEligibleGood(run.Good);

        /// <summary>Two feeds name the ports that she can clear for. Neither may say no. One that is still of her last berth says nothing.</summary>
        internal static bool Clears(TacSimTradeAndShipState trade, string port)
        {
            bool isListed = trade.Passages.Ports != null && trade.Passages.From == Here(trade);
            return (isListed || trade.HasChartHere) && (!isListed || trade.Passages.CanClearFor(port)) && (!trade.HasChartHere || trade.ClearsFor(port));
        }

        /// <summary>The orders of a run, with a limit on each price. They go behind the filed plan and the new orders, so they begin with a departure when those end at another port.</summary>
        internal static List<string> Orders(TacSimTradeAndShipState trade, TacSimPlanAhead plan, TacSimSpreadRun run) =>
            TacSimEconomyParsers.BuildArbitrageLoopCommands(run.Good, run.Load ?? 0, run.AskMinor, run.To, run.BidMinor, preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(plan, Here(trade), run.From));

        /// <summary>Those of both ways, or none when one of them cannot be ordered.</summary>
        internal static List<string> Orders(TacSimTradeAndShipState trade, TacSimPlanAhead plan, TacSimRoundTrip trip)
        {
            var orders = Orders(trade, plan, trip.Out);
            var home = TacSimEconomyParsers.BuildArbitrageLoopCommands(trip.Back.Good, trip.BackLoad, trip.Back.AskMinor, trip.Back.To, trip.Back.BidMinor);
            if (orders.Count == 0 || home.Count == 0) return new List<string>();
            orders.AddRange(home);
            return orders;
        }

        // ---- The words ----------------------------------------------------------------------------------------------

        /// <summary>How old the bulletin is, in real seconds, or null when nobody has said. It runs on by the clock of the game.</summary>
        /// <param name="icNow">The clock of the game, or null while nobody has said.</param>
        internal static double? AgeSeconds(TacSimTradeAndShipState trade, double? icNow)
        {
            if (!trade.HasMarketBulletin) return null;
            double ic = trade.BulletinPublishedIcSecs > 0L && icNow.HasValue ? icNow.Value - trade.BulletinPublishedIcSecs : trade.BulletinAgeIcHours * 3_600.0;
            return Math.Max(0.0, ic) / TacSimIcRate.Now;
        }

        /// <summary>Where the prices come from, how old they are, and what the flights are for.</summary>
        internal static string BulletinLine(TacSimTradeAndShipState trade, double? icNow)
        {
            var says = new List<string>();
            if (AgeSeconds(trade, icNow) is { } age)
            {
                says.Add($"From the free bulletin, {Old(age)}.");
                if (trade.BulletinCadence == "daily") says.Add($"A new one comes each game day, {Every(Day / TacSimIcRate.Now)}.");
            }
            if (IsAtSea(trade)) says.Add("Flights are known at a berth.");
            else says.Add($"Flight and fuel: {(trade.HasNoShip ? $"for {HullOf(trade)} with" : "with")} a full hold, at the soonest arrival.");
            if (trade.HasNoShip) says.Add("Without a ship there is no load to work out.");
            return string.Join(" ", says);
        }

        private static string HullOf(TacSimTradeAndShipState trade)
        {
            string hull = trade.HasChartHere && trade.ChartHull.Length > 0 ? trade.ChartHull : "Dray";
            return $"{("aeiou".IndexOf(char.ToLowerInvariant(hull[0])) >= 0 ? "an" : "a")} {hull}";
        }

        private static string Counted(long count, string one) => $"{count.ToString(CultureInfo.InvariantCulture)} {one}{(count == 1 ? string.Empty : "s")}";

        internal static string Old(double seconds)
        {
            long minutes = (long)(seconds / 60.0), hours = minutes / 60L;
            return minutes < 1L ? "less than a minute old" : $"{(hours < 1L ? Counted(minutes, "minute") : hours < 48L ? Counted(hours, "hour") : Counted(hours / 24L, "day"))} old";
        }

        private static string Every(double seconds)
        {
            long minutes = (long)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero), hours = (long)Math.Round(seconds / 3_600.0, MidpointRounding.AwayFromZero);
            return minutes == 60L ? "once a real hour" : minutes > 60L ? $"every {Counted(hours, "real hour")}" : minutes > 1L ? $"every {minutes} real minutes" : "every real minute or less";
        }

        /// <summary>How long a flight takes in real time: "3 h 06 min", "44 min" and "1 d 4 h".</summary>
        internal static string FlightWords(double icSeconds)
        {
            long minutes = Math.Max(1L, (long)Math.Round(icSeconds / TacSimIcRate.Now / 60.0, MidpointRounding.AwayFromZero));
            return minutes < 60L ? $"{minutes} min" : minutes < 1_440L ? $"{minutes / 60L} h {minutes % 60L:00} min" : $"{minutes / 1_440L} d {minutes % 1_440L / 60L} h";
        }

        /// <summary>Why a run from here has no flight, in place of its figures. Null for one that has them, and for one that starts elsewhere.</summary>
        /// <param name="hasNoChart">The chart of this port was asked for and did not come.</param>
        internal static string NoFlightWords(TacSimSpreadRun run, bool hasNoChart) => run.Flight switch
        {
            TacSimFlightState.NoRoute => $"No route from {run.FromName}, so no flight and nothing to work out.",
            TacSimFlightState.NotRead => hasNoChart ? TacSimSpreadsView.NoAnswer : "The flight is being read.",
            TacSimFlightState.NotPlanned => "This passage cannot be planned now.",
            _ => null,
        };

        /// <summary>The word behind a load.</summary>
        internal static string LimitWord(TacSimLoadLimit limit) => limit switch
        {
            TacSimLoadLimit.Hold => "hold",
            TacSimLoadLimit.Cash => "cash",
            TacSimLoadLimit.Stock => "stock",
            TacSimLoadLimit.Buyer => "buyer",
            _ => string.Empty,
        };

        /// <summary>What stands under a run whose good brings more when it was milled, or nothing.</summary>
        internal static string RefinedWords(TacSimSpreadRun run, string port)
        {
            long credits = run.RefinedMoreMinor / 100L;
            if (credits <= 0L) return null;
            string per = TacSimTradeWords.PerUnit(run.Unit);
            return $"Refined first, as {run.RefinedName}, {port} pays {TacSimTradeWords.Signed(credits * 100L)}{(per.Length > 0 ? $" {per}" : string.Empty)} more, before the works fee. It takes {TacSimTradeWords.Amount(run.RefinedTakes, run.RefinedUnit)}.";
        }

        /// <summary>Why the money buys less than all of it could, or nothing.</summary>
        internal static string KeptWords(TacSimSpreadRun run) => run.Limit != TacSimLoadLimit.Cash || run.LacksMinor <= 0L ? null
            : $"Keeps {TacSimKitWords.Credits(run.LacksMinor)} for the fuel and stores still to buy.";

        /// <summary>What stands under a run, or nothing.</summary>
        internal static string Under(TacSimSpreadRun run, string port)
        {
            string says = string.Join(" ", new[] { KeptWords(run), RefinedWords(run, port) }.Where(words => words != null));
            return says.Length == 0 ? null : says;
        }

        /// <summary>What a round trip carries and gains. The flight home has no figure anywhere yet.</summary>
        internal static string TripWords(TacSimRoundTrip trip)
        {
            string Gain(long minor) => TacSimTradeWords.Signed(minor).Replace(" cr", string.Empty);
            string before = trip.ShareMinor > 0L ? "fuel and the Co-op's share" : "fuel";
            return $"Out with {TacSimTradeWords.Amount(trip.Out.Load ?? 0, trip.Out.Unit)} of {trip.Out.GoodName}, back with {TacSimTradeWords.Amount(trip.BackLoad, trip.Back.Unit)} of {trip.Back.GoodName}: " +
                $"{Gain(trip.OutMinor)} and {Gain(trip.BackMinor)}, {TacSimKitWords.Credits(trip.OutMinor + trip.BackMinor)} before {before}. The way back has no flight time yet.";
        }
    }
}
