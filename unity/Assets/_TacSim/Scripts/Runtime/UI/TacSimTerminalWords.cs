using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What stands in the head of the trade terminal. All words are plain.</summary>
    internal sealed class TacSimTerminalHead
    {
        public string Kicker = string.Empty, Title = string.Empty, Credits = string.Empty;
        public bool KnowsCredits;
        /// <summary>The ship, or the locker while no ship of the player is here, and what has room there.</summary>
        public string ShipName = string.Empty, ShipLine = string.Empty;
        /// <summary>The part of <see cref="ShipLine"/> that the quest still needs more of.</summary>
        public (int From, int Length)? QuestPart;
    }

    /// <summary>The words of that head: by the tab, the place and the ship, and never by who opened the window.</summary>
    internal static class TacSimTerminalWords
    {
        private const string Between = " · ";
        internal const string WholePort = "Commodity Exchange";

        /// <param name="place">Where the player stands, or the empty place while nobody has told.</param>
        /// <param name="need">What the open quest wants of this port, or null.</param>
        /// <param name="now">For the way of a ship, in unscaled seconds.</param>
        /// <param name="isHistoryOld">The tab of the prices still shows the 24-week history.</param>
        internal static TacSimTerminalHead Of(TradeTerminalTab tab, TacSimTradeView view, in TacSimPlaceLine place, TacSimTradeAndShipState trade, QuestTradeNeed? need, float now, bool isHistoryOld = true)
        {
            var shop = tab == TradeTerminalTab.Exchange && (view == TacSimTradeView.ForSale || view == TacSimTradeView.Wanted) ? trade?.OpenShop : null;
            var head = new TacSimTerminalHead
            {
                Title = shop != null ? shop.Name : TitleOf(tab, isHistoryOld),
                Kicker = shop != null ? Join(trade.PortHereName, shop.KeeperName, shop.RoomName)
                    : tab == TradeTerminalTab.Sailing || place.Aboard ? OfShip(place, trade, now) : OfPlace(place, trade),
                KnowsCredits = trade?.KnownCreditsMinor != null,
                Credits = trade?.KnownCreditsMinor is { } minor ? TacSimKitWords.Credits(minor) : TacSimFeedWords.Unknown,
            };
            if (trade == null) return head;
            if (trade.HasNoShip || trade.IsShipElsewhere && IsTold(trade))
            {
                bool locker = !trade.IsAboard && trade.CanTakeGoodsHere == true;
                head.ShipName = locker ? "Locker" : "Ship";
                head.ShipLine = locker ? $"Buys go to your locker here{Between}{TacSimTradeWords.Thousands(trade.PortLockerMassKg)}/{TacSimTradeWords.Thousands(trade.PortLockerMassLimitKg)} t" : "No ship of yours is here";
                return head;
            }
            head.ShipName = trade.ShipHullName.Length > 0 ? trade.ShipHullName : "Your ship";
            string wants = need is { WantsBuy: true } open && !open.IsBoughtElsewhere(trade) && open.StillNeeded(trade) > 0 ? PartFor(open.CommoditySlug) : null;
            foreach (var (part, words) in PartsOf(trade))
            {
                if (head.ShipLine.Length > 0) head.ShipLine += Between;
                if (part != null && part == wants) head.QuestPart = (head.ShipLine.Length, words.Length);
                head.ShipLine += words;
            }
            return head;
        }

        /// <summary>What the tab of the prices is called on its row, while the older body stands in it and after.</summary>
        internal static string NameOfHistory(bool isOld) => isOld ? "24-week history" : "Prices & listings";

        private static string TitleOf(TradeTerminalTab tab, bool isHistoryOld) => tab switch
        {
            TradeTerminalTab.History => isHistoryOld ? "24-week history" : "Prices and listings",
            TradeTerminalTab.Money => "Money",
            TradeTerminalTab.Jobs => "Jobs and crew",
            TradeTerminalTab.Industry => "Works and shipyard",
            TradeTerminalTab.Sailing => "Sailing plan",
            _ => WholePort,
        };

        private static string OfPlace(in TacSimPlaceLine place, TacSimTradeAndShipState trade) => Join(place.Port.Length > 0 ? place.Port : trade?.PortHereName, place.Title);

        /// <summary>The ship and where she is: <c>Salt Moth · docked at Ceres Freeport</c>.</summary>
        private static string OfShip(in TacSimPlaceLine place, TacSimTradeAndShipState trade, float now)
        {
            string name = trade != null && trade.ShipHullName.Length > 0 ? trade.ShipHullName : place.Aboard ? place.Title : string.Empty;
            if (name.Length == 0) return OfPlace(place, trade);
            string where = trade != null && trade.BerthState.Length > 0 ? TacSimVoyageStrip.Words(trade, now).Place : string.Empty;
            return Join(name, where.Length > 0 ? char.ToLowerInvariant(where[0]) + where.Substring(1) : string.Empty);
        }

        /// <summary>Whether the server has said anything of a ship. Until then nobody knows that none is here.</summary>
        private static bool IsTold(TacSimTradeAndShipState trade) => trade.ShipHullId.Length > 0 || trade.HasAuthoritativeStowage || trade.BerthState.Length > 0;

        private const string Hold = "hold", Tank = "tank", Stores = "stores";

        private static string PartFor(string good) => good == "propellant" ? Tank : good == "provisions" ? Stores : Hold;

        private static IEnumerable<(string Part, string Words)> PartsOf(TacSimTradeAndShipState trade)
        {
            string unknown = TacSimFeedWords.Unknown;
            yield return (Hold, trade.KnowsHoldMass ? $"{Hold} {TacSimTradeWords.Thousands(trade.HoldMassKg)}/{trade.HoldMassLimitTonnes} t" : $"{Hold} {unknown}");
            if (trade.KnowsHoldVolume) yield return (null, $"{TacSimTradeWords.Thousands(trade.HoldVolumeL)}/{trade.HoldVolumeLimitM3:0} m³");
            yield return (Tank, trade.KnowsTank ? $"{Tank} {TacSimTradeWords.Thousands(trade.TankKg)}/{trade.TankLimitTonnes} t" : $"{Tank} {unknown}");
            yield return (Stores, trade.KnowsStores ? $"{Stores} {trade.StoresCrewDays} d" : $"{Stores} {unknown}");
        }

        private static string Join(params string[] parts) => string.Join(Between, parts.Where(part => !string.IsNullOrEmpty(part)));
    }
}
