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
        internal static TacSimTerminalHead Of(TradeTerminalTab tab, TacSimTradeView view, in TacSimPlaceLine place, TacSimTradeAndShipState trade, QuestTradeNeed? need, float now)
        {
            var shop = tab == TradeTerminalTab.Exchange && (view == TacSimTradeView.ForSale || view == TacSimTradeView.Wanted) ? trade?.OpenShop : null;
            var head = new TacSimTerminalHead
            {
                Title = shop != null ? shop.Name : TitleOf(tab),
                Kicker = shop != null ? Join(trade.PortHereName, shop.KeeperName, shop.RoomName)
                    : tab == TradeTerminalTab.Sailing || place.Aboard ? OfShip(place, trade, now) : OfPlace(place, trade),
                Credits = trade?.KnownCreditsMinor is { } minor ? TacSimKitWords.Credits(minor) : TacSimFeedWords.Unknown,
            };
            if (trade == null) return head;
            if (trade.HasNoShip || trade.IsShipElsewhere && IsTold(trade))
            {
                bool locker = !trade.IsAboard && trade.CanTakeGoodsHere == true;
                head.ShipName = locker ? "Locker" : "Ship";
                head.ShipLine = locker ? $"Buys go to your locker here{Between}{Tonnes(trade.PortLockerMassKg)}/{Tonnes(trade.PortLockerMassLimitKg)} t" : "No ship of yours is here";
                return head;
            }
            head.ShipName = trade.ShipHullName.Length > 0 ? trade.ShipHullName : "Your ship";
            string wants = need is { WantsBuy: true } open && !open.CountsElsewhere(trade) && open.StillNeeded(trade) > 0 ? PartFor(open.CommoditySlug) : null;
            foreach (var (part, words) in PartsOf(trade))
            {
                if (head.ShipLine.Length > 0) head.ShipLine += Between;
                if (part != null && part == wants) head.QuestPart = (head.ShipLine.Length, words.Length);
                head.ShipLine += words;
            }
            return head;
        }

        private static string TitleOf(TradeTerminalTab tab) => tab switch
        {
            TradeTerminalTab.History => "24-week history",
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
            yield return (Hold, trade.KnowsHoldMass ? $"{Hold} {Tonnes(trade.HoldMassKg)}/{trade.HoldMassLimitTonnes} t" : $"{Hold} {unknown}");
            if (trade.KnowsHoldVolume) yield return (null, $"{Tonnes(trade.HoldVolumeL)}/{trade.HoldVolumeLimitM3:0} m³");
            yield return (Tank, trade.KnowsTank ? $"{Tank} {Tonnes(trade.TankKg)}/{trade.TankLimitTonnes} t" : $"{Tank} {unknown}");
            yield return (Stores, trade.KnowsStores ? $"{Stores} {trade.StoresCrewDays} d" : $"{Stores} {unknown}");
        }

        /// <summary>Thousands: tonnes of kilograms, and cubic metres of liters. Less than one of them has a decimal, and is never 0.</summary>
        private static string Tonnes(long thousandths) => thousandths <= 0L ? "0"
            : thousandths < 1000L ? Math.Min(0.9, Math.Max(0.1, thousandths / 1000.0)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
            : (thousandths / 1000L).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

        private static string Join(params string[] parts) => string.Join(Between, parts.Where(part => !string.IsNullOrEmpty(part)));
    }
}
