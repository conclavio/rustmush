using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>
    /// The goods that the box of the prices and that of a bid offer, in three groups, each by name. Nothing is marked in them. The box of the prices has what is on
    /// the board of the port and what the player holds there. Away from a port it has the goods of the bulletin and of the hold.
    /// </summary>
    internal static class TacSimGoodsHere
    {
        internal const string Common = "Common goods", Parts = "Parts";

        private static string Slug(string good) => TacSimTradeAndShipState.CanonicalCargoGoodSlug(good);

        /// <summary>The ids of the goods, each once.</summary>
        /// <param name="depth">`order_depth` at the port here, or null away from one.</param>
        /// <param name="picked">The one that stands on the page stays in the list wherever the player goes.</param>
        internal static List<string> Of(TacSimTradeAndShipState trade, JsonNode depth, string picked)
        {
            var goods = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in TacSimFeedWords.Rows(depth)) goods.Add(Slug(row.Str("good", string.Empty)));
            if (trade != null)
            {
                if (depth == null) goods.UnionWith(trade.BulletinByGood.Keys.Select(Slug));
                if (depth == null || trade.IsShipDockedHere) goods.UnionWith(trade.HoldStock.Where(lot => lot != null && lot.Quantity > 0).Select(lot => Slug(lot.GoodId)));
                if (depth != null && trade.PortLockerOpen) goods.UnionWith(trade.PortLockerItems.Where(lot => lot != null && lot.Quantity > 0).Select(lot => Slug(lot.GoodId)));
            }
            if (picked != null) goods.Add(picked);
            goods.Remove(string.Empty);
            // A ship or a facility has a row in the book too. It has no past prices, and its offers stand on the Exchange.
            return goods.Where(good => !TacSimTradeWords.IsAssetCode(good)).ToList();
        }

        /// <summary>Every good that somebody can bid for, as far as the client knows: those of the board and those of the reference. Nobody can bid for a ship or a facility.</summary>
        internal static List<string> ToBidFor(JsonNode depth) => TacSimFeedWords.Rows(depth).Select(row => Slug(row.Str("good", string.Empty))).Concat(Ref.At("goods").AsObject().Keys).Where(good => good.Length > 0 && !TacSimTradeWords.IsAssetCode(good)).Distinct().ToList();

        /// <summary>`30 goods here`: how many the book has, without the ships and the facilities in it. Of a list that was cut only the part that came can be counted.</summary>
        internal static string Many(JsonNode depth)
        {
            long count = TacSimFeedWords.Rows(depth).Count(row => !TacSimTradeWords.IsAssetCode(row.Str("good")));
            return $"{(TacSimFeedWords.CutLine(depth) == null ? string.Empty : "more than ")}{TacSimTradeWords.Count(count)} {(count == 1L ? "good" : "goods")} here";
        }

        internal static string NameOf(TacSimTradeAndShipState trade, JsonNode depth, string good) => TacSimTradeWords.NameOf(trade, good, TacSimPriceBook.RowOf(depth, good)?.Str("good_label", null), false);

        private static string GroupOf(string good) => !Ref.HasGood(good) ? Common : Ref.Text("goods", good, "class") == "part" ? Parts : TacSimOrderGoods.IsMineralOrFind(good) || Ref.IsFind(good) ? TacSimOrderGoods.Minerals : Common;

        internal static List<TacSimKitPickGroup> Groups(IEnumerable<(string Good, string Name)> goods) =>
            goods.GroupBy(one => GroupOf(one.Good)).OrderBy(group => Array.IndexOf(new[] { Common, TacSimOrderGoods.Minerals, Parts }, group.Key))
                .Select(group => new TacSimKitPickGroup { Head = group.Key, Aside = "by name", Rows = ByName(group).Select(one => new TacSimKitPick { Id = one.Good, Words = one.Name }).ToList() }).ToList();

        private static IEnumerable<(string Good, string Name)> ByName(IEnumerable<(string Good, string Name)> goods) => goods.OrderBy(one => one.Name, StringComparer.OrdinalIgnoreCase).ThenBy(one => one.Good, StringComparer.Ordinal);

        /// <summary>The first one of the box, which the page opens with when nobody has picked one. It is a page to read, and recommends nothing.</summary>
        internal static string First(IEnumerable<(string Good, string Name)> goods) => Groups(goods).FirstOrDefault()?.Rows[0].Id;
    }
}
