using System;
using System.Collections.Generic;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The trip that the player is about to make, and what she still lacks for it. The player's own pick goes first, then the port of the
    /// quest. Without one of them there is no trip: the client picks none.
    /// </summary>
    internal sealed class TacSimTradeTrip
    {
        public string Port, Name;
        /// <summary>In tonnes and in crew-days, for the ship as she is loaded now.</summary>
        public int FuelMissing, StoresMissing;
        /// <summary>What all of it costs here.</summary>
        public long CostMinor;
        /// <summary>Buys it, or as much as the money covers, on the second press. Null when nothing is missing or for sale.</summary>
        public TacSimAct TopUp;

        /// <returns>Null when nobody picked a trip.</returns>
        internal static TacSimTradeTrip Of(TacSimHudController hud)
        {
            var trade = hud.Trade;
            if (trade == null) return null;
            string port = trade.PickedTrip ?? (hud.QuestJournal != null && hud.QuestJournal.TryGetActiveDestinationPort(out var quest) ? quest.PortId : null);
            if (string.IsNullOrEmpty(port) || string.Equals(port, trade.PlanningPort, StringComparison.OrdinalIgnoreCase)) return null;
            var passage = trade.Passages.To(port);
            int fuel = trade.FuelForVoyage(passage) ?? 0, stores = passage.StoresNeededDays ?? 0;
            var trip = new TacSimTradeTrip
            {
                Port = port, Name = TacSimTradeAndShipState.FormatArrivalPortDisplayName(port),
                FuelMissing = trade.KnowsTank ? Math.Max(0, fuel - trade.TankTonnes) : 0, StoresMissing = trade.KnowsStores ? Math.Max(0, stores - trade.StoresCrewDays) : 0,
            };
            if (!trade.TryComputeRouteSupplyTopUps(fuel, stores, trip.Name, out var plan)) return trip;
            trip.CostMinor = plan.TotalCostMinor;
            // Both when the money is there for both, else the first that is short.
            bool buysFuel = plan.HasFuel, buysStores = plan.HasStores && (plan.CanBuyAll || !buysFuel);
            var lines = hud.TopUpBuys(plan, buysFuel, buysStores);
            lines.RemoveAll(string.IsNullOrEmpty);
            if (lines.Count == 0) return trip;
            var goods = new List<string>(2);
            if (buysFuel) goods.Add($"{TacSimTradeWords.Amount(plan.Fuel.BuyQuantity, "t")} of reaction mass");
            if (buysStores) goods.Add($"{TacSimTradeWords.Amount(plan.Stores.BuyQuantity, "crew_day")} of provisions");
            string price = TacSimKitWords.Credits((buysFuel ? plan.Fuel.CostMinor : 0L) + (buysStores ? plan.Stores.CostMinor : 0L)), sends = string.Join("\n", lines);
            trip.TopUp = new TacSimAct
            {
                Id = "trip:top-up", Label = $"{(buysFuel && buysStores ? "Top up" : buysFuel ? "Fuel" : "Stores")} for {trip.Name}", Price = price,
                Command = sends, Names = $"buys {string.Join(" and ", goods)} for {price}",
                // The board is read again between the two purchases.
                IsOut = trade.IsSent(sends) || hud.BatchQueue.Goes(sends),
            };
            return trip;
        }
    }
}
