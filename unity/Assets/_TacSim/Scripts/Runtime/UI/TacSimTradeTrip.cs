using System;
using System.Collections.Generic;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The trip that the player is about to make, and what the ship still lacks for it. The player's own pick goes first, then the port of the
    /// quest. Without one of them there is no trip: the client picks none.
    /// </summary>
    internal sealed class TacSimTradeTrip
    {
        /// <summary>The number of the act that buys the supplies.</summary>
        internal const string ActId = "trip:top-up";

        public string Port, Name;
        /// <summary>In tonnes and in crew-days, for the ship as she is loaded now. 0 as well while the figures of the passage are not here.</summary>
        public int FuelMissing, StoresMissing;
        /// <summary>
        /// What all of that costs here, also when the money does not reach. 0 when it is not for sale here, or would not come aboard: goods go to the
        /// locker while the ship lies elsewhere.
        /// </summary>
        public long CostMinor;
        /// <summary>How much of the fuel stays missing also with a full tank, once <see cref="TopUp"/> has filled it. 0 when it buys all, or not even that much.</summary>
        public int FuelBeyondTheTank;
        /// <summary>
        /// Buys it, or as much as the money covers, on the second press. Null when nothing is missing, or none of it can be bought into her here.
        /// </summary>
        public TacSimAct TopUp;

        /// <returns>Null when nobody picked a trip.</returns>
        internal static TacSimTradeTrip Of(TacSimHudController hud)
        {
            var trade = hud.Trade;
            if (trade == null) return null;
            string port = trade.PickedTrip ?? hud.PortOfTheQuest;
            return string.IsNullOrEmpty(port) || port == trade.PlanningPort ? null : For(hud, port, ActId);
        }

        /// <summary>The same for a port that is told, such as the one that is picked on the solar chart. The sum is the one of the terminal.</summary>
        /// <param name="id">The number of its act.</param>
        internal static TacSimTradeTrip For(TacSimHudController hud, string port, string id)
        {
            var trade = hud.Trade;
            var (fuel, stores) = NeedsOf(trade, port);
            var trip = new TacSimTradeTrip { Port = port, Name = TacSimTradeAndShipState.FormatArrivalPortDisplayName(port) };
            (trip.FuelMissing, trip.StoresMissing) = MissingOf(trade, fuel, stores);
            if (trip.FuelMissing + trip.StoresMissing == 0 || !trade.IsShipDockedHere) return trip;
            bool IsSold(string good) => trade.Listings.Exists(row => !row.IsWantedBid && row.Quantity > 0 && row.UnitPriceMinor > 0L && TacSimTradeAndShipState.CanonicalGoodSlug(row.GoodCode) == good);
            if ((trip.FuelMissing == 0 || IsSold("propellant")) && (trip.StoresMissing == 0 || IsSold("provisions")))
                trip.CostMinor = trade.EstimateRouteSupplyReserveMinor(trip.FuelMissing > 0 ? fuel : 0, trip.StoresMissing > 0 ? stores : 0);
            // The refit wants an empty ship.
            if (hud.QuestJournal != null && hud.QuestJournal.TryGetRefitHoldReadiness(trade, out _)) return trip;
            if (trade.TryComputeRouteSupplyTopUps(trip.FuelMissing > 0 ? fuel : 0, trip.StoresMissing > 0 ? stores : 0, trip.Name, out var plan))
            {
                trip.TopUp = TopUpOf(hud, plan, trip.Name, id);
                if (plan.HasFuel && trade.TankTonnes + plan.Fuel.BuyQuantity == trade.TankLimitTonnes) trip.FuelBeyondTheTank = Math.Max(0, fuel - trade.TankLimitTonnes);
            }
            // Not even one unit of it can be paid.
            else if (trade.ShortText(trip.CostMinor) is { Length: > 0 } shortBy)
                trip.TopUp = new TacSimAct
                {
                    Id = id, Label = $"{(trip.FuelMissing == 0 ? "Stores" : trip.StoresMissing == 0 ? "Fuel" : "Top up")} for {trip.Name}", Price = TacSimKitWords.Credits(trip.CostMinor), Reason = $"{shortBy}.",
                };
            return trip;
        }

        private static (int Fuel, int Stores) NeedsOf(TacSimTradeAndShipState trade, string port)
        {
            var passage = trade.Passages.To(port);
            return (trade.FuelForVoyage(passage) ?? 0, passage.StoresNeededDays ?? 0);
        }

        /// <summary>What nobody has said is not missing.</summary>
        private static (int Fuel, int Stores) MissingOf(TacSimTradeAndShipState trade, int fuel, int stores) =>
            (trade.KnowsTank ? Math.Max(0, fuel - trade.TankTonnes) : 0, trade.KnowsStores ? Math.Max(0, stores - trade.StoresCrewDays) : 0);

        private static TacSimAct TopUpOf(TacSimHudController hud, RouteSupplyTopUpPlan plan, string name, string id)
        {
            var trade = hud.Trade;
            // Both when the money is there for both, else the first that is short.
            bool buysFuel = plan.HasFuel, buysStores = plan.HasStores && (plan.CanBuyAll || !buysFuel);
            var lines = hud.TopUpBuys(plan, buysFuel, buysStores);
            lines.RemoveAll(string.IsNullOrEmpty);
            if (lines.Count == 0) return null;
            string sends = string.Join("\n", lines), price = TacSimKitWords.Credits((buysFuel ? plan.Fuel.CostMinor : 0L) + (buysStores ? plan.Stores.CostMinor : 0L));
            var goods = Goods(buysFuel ? plan.Fuel.BuyQuantity : 0, buysStores ? plan.Stores.BuyQuantity : 0);
            // The board is read again between the two purchases, and the first is out of the list then.
            bool isOut = trade.IsSent(sends) || hud.BatchQueue.Goes(sends);
            return new TacSimAct
            {
                Id = id, Label = $"{(buysFuel && buysStores ? "Top up" : buysFuel ? "Fuel" : "Stores")} for {name}", Price = price,
                // The server takes one act of a player at a time. The view says once that another run goes.
                Command = isOut || !trade.IsRunOut ? sends : null, Names = $"buys {goods} for {price}", IsOut = isOut,
            };
        }

        /// <summary>"17 t of reaction mass and 6 crew-days of provisions", or nothing for none of them.</summary>
        private static string Goods(int fuel, int stores)
        {
            var goods = new List<string>(2);
            if (fuel > 0) goods.Add($"{TacSimTradeWords.Amount(fuel, "t")} of reaction mass");
            if (stores > 0) goods.Add($"{TacSimTradeWords.Amount(stores, "crew_day")} of provisions");
            return string.Join(" and ", goods);
        }

        /// <summary>What she still lacks for the flight to a port, in the same words, or nothing. While the figures are not here an empty tank still says so.</summary>
        internal static string LacksFor(TacSimTradeAndShipState trade, string port)
        {
            var (fuel, stores) = NeedsOf(trade, port);
            var (noFuel, noStores) = MissingOf(trade, fuel, stores);
            if (fuel > 0 || stores > 0) return Goods(noFuel, noStores);
            var none = new List<string>(2);
            if (trade.KnowsTank && trade.TankTonnes <= 0) none.Add("reaction mass");
            if (trade.KnowsStores && trade.StoresCrewDays <= 0) none.Add("provisions");
            return string.Join(" and ", none);
        }
    }
}
