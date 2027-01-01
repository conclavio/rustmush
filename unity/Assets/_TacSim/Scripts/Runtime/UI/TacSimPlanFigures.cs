using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>
    /// What the client can say of an order before the game is asked: the hold and the money of a purchase, what a port pays, and what a departure
    /// takes. Each figure is of this good and this amount, and where nobody knows one there is none. Plain text.
    /// </summary>
    internal static class TacSimPlanFigures
    {
        internal const string LaterDeparture = "The load is not known yet, so there are no figures.";

        /// <summary>What the line says, and whether something in it is too much or too little.</summary>
        internal readonly struct Figure
        {
            internal readonly string Words;
            internal readonly bool IsWrong;
            /// <summary>The amount that fits, when this one does not.</summary>
            internal readonly int CutTo;
            /// <summary>For a sale, how much of the good is aboard.</summary>
            internal readonly int Aboard;
            internal Figure(string words, bool isWrong = false, int cutTo = 0, int aboard = 0) => (Words, IsWrong, CutTo, Aboard) = (words ?? string.Empty, isWrong, cutTo, aboard);
        }

        // ---- What the filed plan earns ------------------------------------------------------------------------------

        /// <summary>`The plan buys for about 900 cr and sells for about 1,200 cr, +300 cr before fuel, stores and duty.`, or nothing.</summary>
        internal static string PlanProfit(TacSimTradeAndShipState trade, TacSimSailingPlan plan)
        {
            // What the order at the counter did is not counted yet.
            if (trade == null || plan.Steps.Exists(step => step.IsAtCounter) || !trade.TryPlanProfit(plan.Steps, out long spent, out long earned, out _)) return string.Empty;
            string About(long minor) => TacSimKitWords.Credits(RoundToCredits(minor));
            var parts = new List<string>();
            if (spent > 0L) parts.Add($"buys for about {About(spent)}");
            if (earned > 0L) parts.Add($"sells for about {About(earned)}");
            if (parts.Count == 0) return string.Empty;
            string net = parts.Count == 2 ? $", {TacSimTradeWords.Signed(RoundToCredits(earned - spent))} before fuel, stores and duty" : string.Empty;
            return $"The plan {string.Join(" and ", parts)}{net}.";
        }

        private static long RoundToCredits(long minor) => (long)System.Math.Round(minor / 100m, System.MidpointRounding.AwayFromZero) * 100L;

        // ---- A purchase and a sale ----------------------------------------------------------------------------------

        /// <param name="at">The place of the order under "To file".</param>
        /// <param name="amount">Null for as much as there is room for, and for all that is aboard.</param>
        internal static Figure Trade(TacSimHudController hud, int at, bool isBuy, string good, int? amount, int limit)
        {
            var trade = hud.Trade;
            if (trade == null || string.IsNullOrEmpty(good)) return default;
            if (Later(hud, at) is { } where) return new Figure(AtAnotherPort(trade, hud.PlanAhead, at, where, isBuy, good));
            return isBuy ? Buy(trade, good, amount, limit) : Sell(trade, good, amount);
        }

        /// <summary>The order runs at the berth where the ship lies, before any departure.</summary>
        internal static bool RunsHere(TacSimHudController hud, int at) => hud.Trade != null && Later(hud, at) == null;

        /// <summary>After what the order runs, or null for one that runs at the berth where the ship lies, so that the board here counts.</summary>
        private static string Later(TacSimHudController hud, int at) => DepartsBefore(hud, at) ? "Runs after the departure"
            : hud.Trade.HasPassage ? "Runs after the docking"
            : hud.Trade.IsShipElsewhere ? "Runs where the ship lies" : null;

        /// <summary>A departure stands before this place, on the filed plan or under "To file".</summary>
        private static bool DepartsBefore(TacSimHudController hud, int at) =>
            hud.SailingPlan.Steps.Exists(step => step.What.Str("kind") == "depart") || hud.PlanDraft.Orders.Take(at).Any(order => order.Kind == "depart");

        private static string AtAnotherPort(TacSimTradeAndShipState trade, TacSimPlanAhead ahead, int at, string where, bool isBuy, string good)
        {
            string port = ahead.PortAt(at), name = ahead.PortNameAt(at);
            if (string.IsNullOrEmpty(name)) return $"{where}, at a port that nobody can name yet.";
            string says = $"{where}, at {name}.", unit = TacSimOrderWords.Ledger(good);
            var quotes = trade.GetBulletinQuotesForGood(good);
            if (quotes == null || quotes.Count == 0) return $"{says} No price is known there yet.";
            var here = quotes.Find(quote => quote != null && TacSimTradeAndShipState.ResolveCanonicalVenuePortId(!string.IsNullOrEmpty(quote.PortId) ? quote.PortId : quote.Venue ?? quote.PortName) == port);
            long price = (isBuy ? here?.BestAskMinor : here?.BestBidMinor) ?? 0L;
            int count = here == null ? 0 : isBuy ? here.AskQuantity : here.BidQuantity;
            return price <= 0L || count <= 0 ? $"{says} By the bulletin nobody there {(isBuy ? "sells" : "buys")} it."
                : $"{says} By the bulletin the port {(isBuy ? "asks" : "pays")} {TacSimKitWords.Credits(price)} {TacSimTradeWords.PerUnit(unit)} for up to {TacSimTradeWords.Amount(count, unit)}.";
        }

        private static Figure Buy(TacSimTradeAndShipState trade, string good, int? amount, int limit)
        {
            if (!trade.TryEvaluateSailingOrderLegPreview(true, good, amount.HasValue ? "count" : "fill", amount ?? 0, limit, null, out var it)) return default;
            string unit = TacSimOrderWords.Ledger(good);
            string Count(long quantity) => TacSimTradeWords.Amount(quantity, unit);
            string fits;
            if (it.IsConsumable)
                fits = it.ExceedsCapacity ? $"Over the {(good == "propellant" ? "tank" : "locker")} ({Count(it.EffectiveQty)}; max {Count(it.MaxFitQty)})" : $"{(good == "propellant" ? "Tank" : "Locker")} +{Count(it.EffectiveQty)} (max {Count(it.MaxFitQty)})";
            else
            {
                string load = string.Format(CultureInfo.InvariantCulture, "{0:#,##0.#} t / {1:#,##0.0} m³", it.RequiredMassKg / 1000m, it.RequiredVolumeL / 1000m);
                fits = it.ExceedsCapacity ? $"Over hold ({load}; max {Count(it.MaxFitQty)})" : $"Hold +{load} (max {Count(it.MaxFitQty)})";
            }
            string cost = it.EstTotalMinor > 0L ? $" · about {TacSimKitWords.Credits(RoundToCredits(it.EstTotalMinor))}" : string.Empty;
            if (it.ShortCredits) cost += $" (short {TacSimKitWords.Credits(RoundToCredits(it.EstTotalMinor - trade.CreditsMinor))})";
            if (it.CapMismatch) cost += $". The board asks {TacSimKitWords.Credits(it.UnitPriceMinor)} {TacSimTradeWords.PerUnit(unit)}, which is over the limit";
            return new Figure(fits + cost, it.ExceedsCapacity || it.ShortCredits, it.RecommendedClampQty);
        }

        private static Figure Sell(TacSimTradeAndShipState trade, string good, int? amount)
        {
            if (!trade.TryEvaluateSailingOrderLegPreview(false, good, amount.HasValue ? "count" : "all", amount ?? 0, 0, null, out var it)) return default;
            string unit = TacSimOrderWords.Ledger(good);
            var bids = (trade.Listings ?? new List<MarketListingRow>())
                .Where(row => row != null && row.IsWantedBid && row.IsFunded && row.Quantity > 0 && row.UnitPriceMinor > 0L && TacSimOrderWords.IdOf(row.GoodCode) == good)
                .OrderByDescending(row => row.UnitPriceMinor).ToList();
            string buyer = bids.Count == 0 ? "Nobody here buys it now."
                : $"{(string.IsNullOrEmpty(bids[0].VendorName) ? "The highest bidder" : bids[0].VendorName)} pays {TacSimKitWords.Credits(bids[0].UnitPriceMinor)} {TacSimTradeWords.PerUnit(unit)} for up to {TacSimTradeWords.Amount(bids[0].Quantity, unit)}.";
            if (it.NotHeld) return new Figure($"None of it is aboard now. {buyer}");
            if (it.ExceedsHold) return new Figure($"Only {TacSimTradeWords.Amount(it.HeldQty, unit)} {(it.HeldQty == 1 ? "is" : "are")} aboard. {buyer}", isWrong: true, aboard: it.HeldQty);
            long brings = PricedUnits.PriceFromBook(bids.ConvertAll(row => new PricedUnits(row.UnitPriceMinor, row.Quantity)), it.EffectiveQty, out int sold);
            return new Figure(sold > 0 ? $"{TacSimTradeWords.Amount(sold, unit)} for about {TacSimKitWords.Credits(RoundToCredits(brings))}. {buyer}" : buyer, aboard: it.HeldQty);
        }

        // ---- A departure --------------------------------------------------------------------------------------------

        /// <summary>
        /// `At the load now: 5 h 21 min (5.4 game days). Takes 56 of 80 t of fuel and 6 of 120 crew-days of provisions.`, with what is missing for it. In
        /// place of figures it has the server's words why there are none.
        /// </summary>
        /// <param name="passage">As the server has it for the load now, or null while it was not asked for.</param>
        /// <param name="warning">What the ship lacks for the place beside the passage, such as a rig, or nothing.</param>
        internal static Figure Departure(TacSimPassage passage, string warning = null)
        {
            if (passage == null || passage.State == PortSectionState.Loading || passage.State == PortSectionState.NotHere) return new Figure(warning);
            if (!(passage.IcSecs is { } secs)) return new Figure(TacSimTripActs.Joined(passage.Reason, warning), isWrong: passage.State != PortSectionState.NoAnswer);
            var takes = new List<string>(2);
            if (passage.BurnT.HasValue && passage.TankT.HasValue) takes.Add($"{passage.BurnT} of {passage.TankT} t of fuel");
            if (passage.CrewDays.HasValue && passage.StoresDays.HasValue) takes.Add($"{passage.CrewDays} of {passage.StoresDays} crew-days of provisions");
            var lacks = new List<string>(2);
            if (passage.TankShortT > 0) lacks.Add($"{passage.TankShortT} t of fuel");
            if (passage.StoresShortDays > 0) lacks.Add($"{TacSimChartWords.CrewDays(passage.StoresShortDays.Value)} of provisions");
            return new Figure(TacSimTripActs.Joined($"At the load now: {TacSimChartWords.Flight(secs)}.", takes.Count > 0 ? $"Takes {string.Join(" and ", takes)}." : null, TacSimTripActs.Duty(passage),
                lacks.Count > 0 ? $"{string.Join(" and ", lacks)} short." : null, warning), isWrong: lacks.Count > 0);
        }

        /// <summary>That a departure cannot run before an hour which another one is fixed to, or nothing.</summary>
        /// <param name="leaves">When it is to leave, or null without an hour.</param>
        internal static string TooSoon(TacSimHudController hud, int at, long? leaves, long nowUtc)
        {
            var ahead = hud.PlanAhead;
            if (!(leaves is long hour) || !(ahead.NotBefore(at) is { } before) || hour >= before.Utc) return string.Empty;
            string first = before.Order is int order ? $"Order {order} leaves only at" : !DepartsBefore(hud, at) ? "The ship docks only at" : "An order before it leaves only at";
            string port = ahead.PortNameAt(at);
            return $"{first} {TacSimOwnTime.Clock(before.Utc)} {TacSimOwnTime.Day(before.Utc, nowUtc)}, so the ship cannot be at {(string.IsNullOrEmpty(port) ? "the next port" : port)} by then.";
        }
    }

    /// <summary>
    /// The passages of departures that are no trip of the sailing desk, such as one under "To file" with an arrival of its own. What the desk has
    /// picked it takes from there. What nobody has read at the last draw is not asked for any more.
    /// </summary>
    internal sealed class TacSimPlanPassages
    {
        private sealed class Asked
        {
            internal readonly PortFeedPane Pane = new PortFeedPane(PortFeedStore.PassageFeed, PortFeedStore.WholeFrame);
            internal JsonNode Params;
            internal PortSectionView View;
            internal TacSimPassage Passage;
            internal bool IsRead;
        }

        private readonly System.Func<PortFeedStore> _store;
        private readonly Dictionary<string, Asked> _asked = new Dictionary<string, Asked>();

        internal TacSimPlanPassages(System.Func<PortFeedStore> store) => _store = store;

        internal void Begin()
        {
            foreach (var asked in _asked.Values) asked.IsRead = false;
        }

        internal void End()
        {
            foreach (string key in _asked.Keys.Where(key => !_asked[key].IsRead).ToList())
            {
                _asked[key].Pane.Close();
                _asked.Remove(key);
            }
        }

        /// <summary>Null for a place that this port does not clear the ship for: the server would only refuse the question.</summary>
        internal TacSimPassage Of(TacSimTradeAndShipState trade, TacSimDeparting voyage)
        {
            if (trade == null || voyage == null || trade.HasPassage || !trade.Passages.CanClearFor(voyage.To)) return null;
            var (arrive, via, throttle) = trade.Passages.PickedFor(voyage.To) ?? (null, null, 1000);
            if (voyage.FuelT == null && arrive == voyage.Arrive && (via ?? string.Empty) == (voyage.Via ?? string.Empty) && throttle == voyage.Throttle) return trade.Passages.To(voyage.To);
            string key = $"{voyage.To} {voyage.Via} {voyage.Throttle} {voyage.Arrive} {voyage.FuelT}";
            if (!_asked.TryGetValue(key, out var asked))
            {
                var query = JsonNode.NewObject();
                query["to"] = JsonNode.FromString(voyage.To);
                if (!string.IsNullOrEmpty(voyage.Via)) query["via"] = JsonNode.FromString(voyage.Via);
                if (voyage.Throttle < 1000) query["throttle"] = JsonNode.FromLong(voyage.Throttle);
                if (!string.IsNullOrEmpty(voyage.Arrive)) query["arrive"] = JsonNode.FromString(voyage.Arrive);
                if (voyage.FuelT is int most) query["fuel"] = JsonNode.FromLong(most);
                _asked.Add(key, asked = new Asked { Params = query });
            }
            asked.IsRead = true;
            Read(asked, trade);
            return asked.Passage;
        }

        private bool Read(Asked asked, TacSimTradeAndShipState trade)
        {
            var made = TacSimPassages.AnswersForTests?.Invoke(trade, asked.Params);
            if (made == null) asked.Pane.Follow(true, _store?.Invoke(), asked.Params);
            var view = made != null ? new PortSectionView(PortSectionState.Data, made, made) : asked.Pane.View(PortFeedStore.WholeFrame);
            if (made == null && ReferenceEquals(view, asked.View)) return false;
            asked.View = view;
            asked.Passage = TacSimPassage.Read(view);
            return made == null;
        }

        /// <summary>In each frame.</summary>
        /// <returns>Whether an answer has come, so that the page draws again.</returns>
        internal bool TakeNews(TacSimTradeAndShipState trade)
        {
            bool news = false;
            foreach (var asked in _asked.Values) news |= Read(asked, trade);
            return news;
        }

        internal void Close()
        {
            Begin();
            End();
        }
    }
}
