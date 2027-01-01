using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>A good that gains on the way back, with the orders that a pick adds.</summary>
    internal sealed class TacSimWayBackRow
    {
        /// <summary>The id of the good, and its name for the player.</summary>
        public string Good, Name;
        /// <summary><see cref="Prices"/> stands under the name: `450 cr there, 520 cr at home`. <see cref="Gain"/> stands at the right: `+70 cr a tonne`.</summary>
        public string Prices, Gain;
        /// <summary>What the orders are called under "To file", and the orders, as <see cref="TacSimHudController.AddToPlan(string, IReadOnlyList{string}, string)"/> takes them.</summary>
        public string Label;
        public IReadOnlyList<string> Orders;
    }

    /// <summary>
    /// What sells for more at home than it costs at the port where the plan ends. New orders go behind the filed plan and behind those under "To file",
    /// so the good is bought where both of them leave the ship. While that is this port, it is the place that the player has picked for the trip.
    /// </summary>
    internal static class TacSimWayBack
    {
        /// <summary>The head of the list: `From Stickney Yards to Ceres Freeport, by name`. Null without rows.</summary>
        internal static string HeadOf(TacSimHudController hud) => Of(hud).Count > 0 && Ends(hud) is { } ends ? $"From {Ref.PortName(ends.From)} to {Ref.PortName(ends.Home)}, by name" : null;

        /// <summary>By name, and none is marked. Empty when nothing gains, or nobody knows: then there is no button.</summary>
        internal static List<TacSimWayBackRow> Of(TacSimHudController hud)
        {
            var rows = new List<TacSimWayBackRow>();
            if (!(Ends(hud) is { } ends) || !(TacSimHoldAhead.Of(hud, ends.IsPicked ? ends.From : null) is { } hold)) return rows;
            var trade = hud.Trade;
            foreach (var run in TacSimSpreads.Runs(trade, false, null, TacSimSpreadOrder.ByGood).Where(run => run.From == ends.From && run.To == ends.Home).OrderBy(run => run.GoodName, StringComparer.OrdinalIgnoreCase))
            {
                int load = TacSimSpreads.LoadOf(run, hold.RoomFor(run.Good), hold.CashMinor).Load ?? 0;
                var orders = TacSimEconomyParsers.BuildArbitrageLoopCommands(run.Good, load, run.AskMinor, run.To, run.BidMinor);
                if (orders.Count == 0) continue;
                // As the sailing desk has it: with its way, its throttle and its arrival.
                if (ends.IsPicked) orders.Insert(0, trade.Passages.Command("+ship/order depart", ends.From));
                rows.Add(new TacSimWayBackRow
                {
                    Good = run.Good, Name = run.GoodName, Prices = $"{TacSimKitWords.Credits(run.AskMinor)} there, {TacSimKitWords.Credits(run.BidMinor)} at home",
                    Gain = $"{TacSimTradeWords.Signed(run.GainMinor)} {TacSimTradeWords.PerUnit(run.Unit)}".Trim(), Label = $"{run.GoodName} → {run.ToName}", Orders = orders,
                });
            }
            return rows;
        }

        /// <summary>Where the good is bought, and the port where the ship lies now. Null while the ship lies at none, and when nobody has named another one.</summary>
        private static (string From, string Home, bool IsPicked)? Ends(TacSimHudController hud)
        {
            var trade = hud.Trade;
            if (trade == null || trade.ShipHullId.Length == 0 || trade.HasPassage || !trade.HasMarketBulletin) return null;
            string home = TacSimSpreads.Here(trade), from = hud.PlanAhead.EndsAt;
            if (home.Length == 0 || from == null) return null;
            bool isPicked = from == home;
            if (isPicked) from = trade.PickedTrip;
            return string.IsNullOrEmpty(from) || from == home || !Ref.HasRoute(from, home) || isPicked && !trade.Passages.CanClearFor(from) ? ((string, string, bool)?)null : (from, home, isPicked);
        }
    }

    /// <summary>
    /// What is free in the hold, and the money that is left, once the filed plan and the orders under "To file" are carried out as they stand. It goes by
    /// the prices of the bulletin, and by the limit where that is worse, so that a load is rather too small than too large: an order that buys less than
    /// it should holds the whole plan.
    /// </summary>
    internal sealed class TacSimHoldAhead
    {
        private readonly TacSimTradeAndShipState _trade;
        private readonly Dictionary<string, long> _aboard = new Dictionary<string, long>(StringComparer.Ordinal);
        private long _massKg, _volumeL;
        private string _port;
        private bool _isFilled;

        internal long CashMinor { get; private set; }

        private TacSimHoldAhead(TacSimTradeAndShipState trade)
        {
            (_trade, _port) = (trade, TacSimSpreads.Here(trade));
            (_massKg, _volumeL, CashMinor) = (trade.HoldMassKg, trade.HoldVolumeL, trade.KnownCreditsMinor ?? 0L);
            foreach (var lot in trade.CargoLots.Where(lot => lot != null && !lot.IsSupply && lot.Quantity > 0)) Add(TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId), lot.Quantity);
        }

        /// <param name="picked">A port that the ship leaves for behind all of them, or null.</param>
        /// <returns>Null while the hold or the money is not known.</returns>
        internal static TacSimHoldAhead Of(TacSimHudController hud, string picked)
        {
            var trade = hud.Trade;
            if (!trade.KnowsHoldMass || !trade.KnowsHoldVolume || trade.KnownCreditsMinor == null) return null;
            var ahead = new TacSimHoldAhead(trade);
            foreach (var step in hud.SailingPlan.Steps)
            {
                var what = step.What;
                string kind = what.Str("kind");
                long? limit = kind == "buy" ? LongOf(what, "max_unit_price_minor") : LongOf(what, "min_unit_price_minor");
                ahead.Carry(kind, what.Str("good"), what["qty"].IsNumber ? what.Long("qty").ToString(CultureInfo.InvariantCulture) : what.Str("qty"), limit, what["to"].Str("venue"));
            }
            foreach (var order in hud.PlanDraft.Orders)
            {
                var words = order.Text.Split(' ');
                long? limit = TacSimEconomyParsers.WholeOf(order.Limit, TacSimEconomyParsers.MaxOrderLimit) is { } credits ? credits * 100L : (long?)null;
                ahead.Carry(order.Kind, order.Good, words.Length > 2 ? words[2] : null, limit, order.To);
            }
            if (picked != null) ahead.Carry("depart", null, null, null, picked);
            return ahead;
        }

        private static long? LongOf(JsonNode what, string key) => what[key].IsNumber ? what.Long(key) : (long?)null;

        private void Add(string good, long units) => _aboard[good] = Math.Max(0L, (_aboard.TryGetValue(good, out long before) ? before : 0L) + units);

        private void Carry(string kind, string good, string amount, long? limitMinor, string to)
        {
            if (kind == "depart")
            {
                // What the flight lacks is bought before it, if no order of the plan does that.
                if (!_isFilled) CashMinor -= TacSimSpreads.LacksFor(_trade, _port, TacSimTradeAndShipState.ResolveCanonicalVenuePortId(to));
                (_port, _isFilled) = (TacSimTradeAndShipState.ResolveCanonicalVenuePortId(to), true);
                return;
            }
            if (kind != "buy" && kind != "sell") return;
            good = TacSimTradeAndShipState.CanonicalCargoGoodSlug(good);
            var quote = TacSimSpreads.Quotes(_trade, good).FirstOrDefault(one => TacSimSpreads.PortOf(one) == _port);
            bool isSupply = good == "propellant" || good == "provisions";
            long units;
            if (kind == "buy")
            {
                units = amount != "fill" ? NumberOf(amount) : Math.Max(0, good == "propellant" ? _trade.TankLimitTonnes - _trade.TankTonnes : _trade.StoresLimitCrewDays - _trade.StoresCrewDays);
                CashMinor -= units * Math.Max(limitMinor ?? 0L, isSupply ? TacSimSpreads.PriceOf(_trade, good, _port) : quote?.BestAskMinor ?? 0L);
                _isFilled |= isSupply;
            }
            else
            {
                long has = _aboard.TryGetValue(good, out long aboard) ? aboard : 0L;
                units = -(amount == "all" ? has : Math.Min(has, NumberOf(amount)));
                long price = Math.Min(quote?.BestBidMinor ?? limitMinor ?? 0L, limitMinor > 0L ? limitMinor.Value : long.MaxValue);
                CashMinor += TacSimTradeAndShipState.ComputeSaleNetProceeds(price, (int)-units, referenceMinor: _trade.ResolveGoodReferencePriceMinor(good, price), coopSharePermille: _trade.CharterSharePermille).NetProceedsMinor;
            }
            if (isSupply) return;
            Add(good, units);
            _massKg += units * Ref.GoodMassKg(good);
            _volumeL += units * Ref.GoodVolumeL(good);
        }

        private static long NumberOf(string amount) => long.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out long units) ? units : 0L;

        /// <summary>How many more units of a good go into the hold then. Null for one that the reference does not know.</summary>
        internal int? RoomFor(string good)
        {
            if (!Ref.HasGood(good)) return null;
            long mass = Ref.GoodMassKg(good), volume = Ref.GoodVolumeL(good);
            long byMass = mass > 0L ? Math.Max(0L, _trade.HoldMassLimitKg - _massKg) / mass : int.MaxValue, byVolume = volume > 0L ? Math.Max(0L, _trade.HoldVolumeLimitL - _volumeL) / volume : int.MaxValue;
            return (int)Math.Min(int.MaxValue, Math.Min(byMass, byVolume));
        }
    }
}
