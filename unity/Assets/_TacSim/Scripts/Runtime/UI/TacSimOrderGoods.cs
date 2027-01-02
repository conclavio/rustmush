using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>
    /// The goods that an order can name, in groups, for the list of the form: every good of the reference but the parts and the kits, as the server
    /// takes them. No feed has the groups, so they stand here, and a good that they do not know yet stands under `Other goods`.
    /// </summary>
    internal static class TacSimOrderGoods
    {
        internal const string Aboard = "Aboard", Other = "Other goods", NoPrice = "no price yet";

        internal const string Minerals = "Minerals and finds";
        private static readonly (string Head, string[] Goods)[] Groups =
        {
            ("Ice and fuel", new[] { "propellant", "volatiles" }),
            ("Metals and ore", new[] { "metals", "structural_alloys", "carbon_feedstock", "metal_ore", "ice_ore", "carbon_ore", "strategic_ore" }),
            ("Yard goods", new[] { "industrial_parts", "instrument_boards" }),
            ("Ship's stores", new[] { "provisions" }),
            ("Arms and parts", new[] { "ammo_ap_30", "ammo_ball_762", "ammo_he_105", "ammo_missile", "decoy_canister", "pd_box", "relay_blank", "spinal_round", "torpedo" }),
        };

        /// <summary>The ids of the goods that an order takes.</summary>
        internal static IReadOnlyList<string> All => _all ??= Ref.At("goods").AsObject().Where(good => good.Value.Str("class") != "part" && good.Value.Str("class") != "kit").Select(good => good.Key).ToList();
        private static List<string> _all;

        private static string GroupOf(string good)
        {
            foreach (var (head, goods) in Groups)
                if (Array.IndexOf(goods, good) >= 0) return head;
            return IsMineralOrFind(good) ? Minerals : Other;
        }

        /// <summary>Cases of a mineral, and what somebody has lost out there: stowed as ore, and not counted in tonnes.</summary>
        internal static bool IsMineralOrFind(string good) => Ref.Text("goods", good, "stowage") == "stow.ore" && Ref.Text("goods", good, "unit") != "t";

        /// <param name="isBuy">For an order to buy. Else for one that sells, where the goods aboard come first.</param>
        /// <param name="port">Where the order would run, or null when nobody can name it.</param>
        internal static List<TacSimKitPickGroup> Of(TacSimHudController hud, bool isBuy, string port)
        {
            var trade = hud.Trade;
            if (trade == null) return new List<TacSimKitPickGroup>();
            var aboard = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var lot in trade.CargoLots.Where(lot => lot != null && lot.Quantity > 0))
            {
                string slug = TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId);
                aboard[slug] = (aboard.TryGetValue(slug, out long before) ? before : 0L) + lot.Quantity;
            }
            var groups = Groups.Select(group => group.Head).Append(Minerals).Append(Other).ToList();
            if (!isBuy) groups.Insert(0, Aboard);
            return All.Select(good => (Head: !isBuy && aboard.ContainsKey(good) ? Aboard : GroupOf(good), Row: RowOf(trade, good, isBuy, port, aboard.TryGetValue(good, out long units) ? units : 0L)))
                .GroupBy(one => one.Head, StringComparer.Ordinal).OrderBy(group => groups.IndexOf(group.Key))
                .Select(group => new TacSimKitPickGroup { Head = group.Key, Rows = group.Select(one => one.Row).OrderBy(row => row.Words, StringComparer.OrdinalIgnoreCase).ToList() }).ToList();
        }

        private static TacSimKitPick RowOf(TacSimTradeAndShipState trade, string good, bool isBuy, string port, long aboard)
        {
            string unit = Ref.Text("goods", good, "unit");
            var row = new TacSimKitPick { Id = good, Words = TacSimTradeWords.NameOf(trade, good, null, false), Aside = aboard > 0L ? $"{TacSimTradeWords.Amount(aboard, unit)} aboard" : null, WhyOff = TacSimSpreads.WhyNotStowed(trade, good) };
            if (string.IsNullOrEmpty(port)) return row;
            var (isKnown, minor) = PriceAt(trade, good, isBuy, port);
            if (minor is { } price) row.Figure = $"{TacSimKitWords.Credits(price)} {TacSimTradeWords.PerUnit(unit)}".Trim();
            else if (!isKnown) row.Word = NoPrice;
            else row.Word = $"not {(isBuy ? "sold" : "bought")} {(IsHere(trade, port) || port == TacSimSpreads.Here(trade) ? "here" : "there")}";
            return row;
        }

        /// <summary>The player stands in this port, so its board can be read.</summary>
        private static bool IsHere(TacSimTradeAndShipState trade, string port) => trade.ActiveVenue.Length > 0 && TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.ActiveVenue) == port;

        /// <summary>The best price of this port: from its board where the player stands there, and else from the free bulletin.</summary>
        /// <returns>Whether anybody has said it, and then the price, or null where nobody deals in the good.</returns>
        internal static (bool IsKnown, long? Minor) PriceAt(TacSimTradeAndShipState trade, string good, bool isBuy, string port)
        {
            if (IsHere(trade, port))
            {
                var prices = trade.Listings.Where(row => !row.IsAsset && row.IsWantedBid != isBuy && row.Quantity > 0 && row.IsFunded && row.UnitPriceMinor > 0L && TacSimTradeAndShipState.CanonicalGoodSlug(row.GoodCode) == good)
                    .Select(row => row.UnitPriceMinor).ToList();
                if (prices.Count > 0) return (true, isBuy ? prices.Min() : prices.Max());
                // A board that was read to its end has it nowhere, whatever the bulletin of the morning says.
                if (trade.KnowsPort && !trade.NextAfterListingId.HasValue) return (true, null);
            }
            if (!trade.HasMarketBulletin) return (false, null);
            var quote = TacSimSpreads.Quotes(trade, good).FirstOrDefault(one => TacSimSpreads.PortOf(one) == port);
            long? minor = isBuy ? quote?.BestAskMinor : quote?.BestBidMinor;
            return (true, minor > 0L ? minor : null);
        }
    }
}
