using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.UI;

namespace TacSim.World
{
    /// <summary>What goes between the hold of the ship and the player's locker at this port, and why nothing does.</summary>
    internal enum TacSimCargoStand
    {
        /// <summary>Both ways.</summary>
        Open,
        /// <summary>Only from the locker into the hold: the ship flies under a charter of the Co-op.</summary>
        Charter,
        NoShip, UnderWay, Aboard,
        /// <summary>The ship has stopped somewhere, or flies free: it is at no port and on no passage.</summary>
        AtNoPort,
        /// <summary>On a landing pad, or at a place without a port.</summary>
        NoPort,
        Elsewhere, Cleared, ForSale,
        /// <summary>The player may fly the ship, and an officer of its organization trades from its hold.</summary>
        NotTheirs
    }

    /// <summary>A line for each good that moves, in the order of the list, and how much all of it weighs.</summary>
    internal sealed class TacSimCargoRun
    {
        public readonly List<string> Lines = new List<string>();
        public long Kg;
        /// <summary>The fuel and the provisions of it that go into the ship, which has room of its own for them: how much of which good.</summary>
        public readonly List<(HoldCargoLot Lot, int Amount)> Supplies = new List<(HoldCargoLot, int)>();
        /// <summary>What of the weight is not fuel or provisions for the ship.</summary>
        public long GoodsKg;
        /// <summary>The room ends before the list does, so its order decides what stays behind.</summary>
        public bool IsCut;
        /// <summary>There is something in the list that could move if it had room.</summary>
        public bool HasAny;
    }

    /// <summary>
    /// The moves between the hold and the locker (`@inv/move`): how much of a good can move, how much of that has room, the line that goes out, and the
    /// words for a figure. Pure: nothing is sent from here. Two rules count for what fits, the tonnes and the cubic meters, and the smaller of them holds.
    /// </summary>
    internal static class TacSimCargoMoves
    {
        /// <param name="isForSale">The ship is offered on the market.</param>
        /// <param name="mayTrade">Whether the player may trade from its hold (`may_trade_hold`), or null while nobody told: then the server answers.</param>
        internal static TacSimCargoStand StandOf(TacSimTradeAndShipState trade, bool isForSale, bool? mayTrade)
        {
            if (!HasShip(trade)) return TacSimCargoStand.NoShip;
            if (trade.ActiveVenue.Length == 0)
            {
                if (!trade.AtBerth) return trade.BerthState is "free_flight" or "elsewhere" ? TacSimCargoStand.AtNoPort : TacSimCargoStand.UnderWay;
                return !trade.IsOnPad && (trade.IsAboard || trade.AboardDockedPortHint.Length > 0) ? TacSimCargoStand.Aboard : TacSimCargoStand.NoPort;
            }
            if (!trade.IsShipDockedHere) return TacSimCargoStand.Elsewhere;
            if (trade.IsClearedToLeave) return TacSimCargoStand.Cleared;
            if (isForSale) return TacSimCargoStand.ForSale;
            if (mayTrade == false) return TacSimCargoStand.NotTheirs;
            return trade.ShipHoldCharterLocked ? TacSimCargoStand.Charter : TacSimCargoStand.Open;
        }

        internal static bool HasShip(TacSimTradeAndShipState trade) => trade.ShipHullId.Length > 0 || trade.HasAuthoritativeStowage;

        /// <summary>"The Salt Moth", at the beginning of a sentence or in it.</summary>
        internal static string ShipName(TacSimTradeAndShipState trade, bool begins = false) => $"{(begins ? "The" : "the")} {(trade.ShipHullName.Length > 0 ? trade.ShipHullName : "ship")}";

        /// <summary>Why nothing moves, once, or null. The one of a charter is the server's.</summary>
        internal static string Why(TacSimCargoStand stand, TacSimTradeAndShipState trade)
        {
            string ship = ShipName(trade, begins: true);
            switch (stand)
            {
                case TacSimCargoStand.Charter: return trade.StaysAboardText.Length > 0 ? trade.StaysAboardText : null;
                case TacSimCargoStand.UnderWay: return "Under way: the hold can be read, and nothing can be moved or sold until the ship is docked.";
                case TacSimCargoStand.AtNoPort: return "The ship is at no port: the hold can be read, and nothing can be moved or sold until the ship is docked.";
                case TacSimCargoStand.Aboard: return "You are aboard: goods are moved and sold from the port.";
                case TacSimCargoStand.NoPort: return "Goods are moved and sold only in a port.";
                case TacSimCargoStand.Cleared: return $"{ship} is cleared to sail, so its hold is closed.";
                case TacSimCargoStand.ForSale: return $"{ship} is for sale, so its hold is closed until the sale is over or withdrawn.";
                case TacSimCargoStand.NotTheirs: return $"You may fly {ShipName(trade)}, but not trade from its hold.";
                case TacSimCargoStand.Elsewhere:
                    return trade.AtBerth && trade.ShipPortName.Length > 0 ? $"{ship} lies at {trade.ShipPortName}. Nothing moves between its hold and this locker." : $"{ship} is not in this port. Nothing moves between its hold and this locker.";
                default: return null;
            }
        }

        /// <summary>Whether goods go this way now, as far as the ship and the locker tell.</summary>
        internal static bool Goes(TacSimCargoStand stand, TacSimTradeAndShipState trade, bool intoLocker) =>
            (stand == TacSimCargoStand.Open || stand == TacSimCargoStand.Charter && !intoLocker) && trade.ShipHoldVaultId > 0UL && TacSimLockerSale.IsHere(trade);

        // ---- How much -----------------------------------------------------------------------------------------

        /// <summary>What can move: the loose units, less what is sold and waits to be handed over, which can still be among them.</summary>
        internal static int Free(HoldCargoLot lot) => Math.Max(0, lot.MovableQuantity - lot.HandingOverQuantity);

        /// <summary>What of it is held, in a sealed lot, for a job or by a listing: that cannot move.</summary>
        internal static int Held(HoldCargoLot lot) => Math.Max(0, lot.Quantity - lot.MovableQuantity);

        /// <summary>The ship has no place for this kind of good, however much room there is: the hold of a Dray takes no ore. A locker takes everything.</summary>
        internal static bool HasNoPlace(TacSimTradeAndShipState trade, HoldCargoLot lot, bool intoLocker) =>
            !intoLocker && trade.ShipAccepts is { } takes && trade.FindGoodByNameOrCode(lot.GoodId)?.Stowage is { Length: > 0 } stowage && !takes.Contains(stowage);

        /// <summary>How much more of it has room there, or null when nobody can tell: then the server answers.</summary>
        internal static int? RoomFor(TacSimTradeAndShipState trade, HoldCargoLot lot, bool intoLocker) =>
            intoLocker ? trade.LockerRoomFor(lot.GoodId) : HasNoPlace(trade, lot, false) ? 0 : trade.RoomAboard(lot.GoodId);

        /// <summary>What can move and has room.</summary>
        internal static int Fits(TacSimTradeAndShipState trade, HoldCargoLot lot, bool intoLocker) => Math.Min(Free(lot), RoomFor(trade, lot, intoLocker) ?? int.MaxValue);

        /// <summary>Why so many do not fit, or null.</summary>
        internal static string WhyNot(TacSimTradeAndShipState trade, HoldCargoLot lot, int amount, bool intoLocker)
        {
            if (!(RoomFor(trade, lot, intoLocker) is { } room) || amount <= room) return null;
            if (room > 0) return $"Room for {TacSimTradeWords.Amount(room, lot.Unit)}";
            if (intoLocker) return "No room in the locker";
            if (HasNoPlace(trade, lot, false)) return "This ship has no place for it";
            switch (trade.FindGoodByNameOrCode(lot.GoodId)?.Stowage)
            {
                case "stow.propellant": return "The tank is full";
                case "stow.provisions": return "The stores are full";
                default: return "The hold is full";
            }
        }

        internal static string Line(TacSimTradeAndShipState trade, HoldCargoLot lot, int amount, bool intoLocker)
        {
            var (from, to) = intoLocker ? (trade.ShipHoldVaultId, trade.PortLockerVaultId) : (trade.PortLockerVaultId, trade.ShipHoldVaultId);
            string line = TacSimTradeAndShipState.FormatVaultMoveCommand(from, to, lot.GoodId, amount);
            return line.Length == 0 ? null : line;
        }

        /// <summary>
        /// All of these goods that fit, one after another: each takes its room from those behind it. Fuel goes by the tank and provisions by the stores, and
        /// all else by the tonnes and the cubic meters of the hold. What the ship has no place for is left out. Null while the room is not known.
        /// </summary>
        internal static TacSimCargoRun RunOf(TacSimTradeAndShipState trade, IEnumerable<HoldCargoLot> lots, bool intoLocker)
        {
            if (!intoLocker && !(trade.KnowsHoldMass && trade.KnowsHoldVolume)) return null;
            long kg = intoLocker ? trade.PortLockerMassLimitKg - trade.PortLockerMassKg : trade.HoldMassLimitKg - trade.HoldMassKg;
            long liters = intoLocker ? trade.PortLockerVolumeLimitL - trade.PortLockerVolumeL : trade.HoldVolumeLimitL - trade.HoldVolumeL;
            var run = new TacSimCargoRun();
            foreach (var lot in lots)
            {
                int free = Free(lot);
                // For one that is in no table of goods the server alone knows the room.
                if (free <= 0 || HasNoPlace(trade, lot, intoLocker) || !(RoomFor(trade, lot, intoLocker) is { } room)) continue;
                run.HasAny = true;
                string stowage = trade.FindGoodByNameOrCode(lot.GoodId)?.Stowage;
                bool hasOwnRoom = !intoLocker && (stowage == "stow.propellant" || stowage == "stow.provisions");
                long most = hasOwnRoom ? room : Math.Min(Units(kg, lot.UnitMassKg), Units(liters, lot.UnitVolumeL));
                int amount = (int)Math.Max(0L, Math.Min(Math.Min(free, room), most));
                run.IsCut |= amount < free;
                if (amount == 0 || !(Line(trade, lot, amount, intoLocker) is { } line)) continue;
                long mass = (long)lot.UnitMassKg * amount;
                run.Kg += mass;
                if (hasOwnRoom) run.Supplies.Add((lot, amount));
                else
                {
                    run.GoodsKg += mass;
                    (kg, liters) = (kg - mass, liters - (long)lot.UnitVolumeL * amount);
                }
                run.Lines.Add(line);
            }
            return run;
        }

        private static long Units(long room, int each) => each > 0 ? Math.Max(0L, room) / each : int.MaxValue;

        // ---- Words --------------------------------------------------------------------------------------------

        /// <summary>Thousands with one decimal: tonnes of kilograms, and cubic meters of liters. What is there is never 0.</summary>
        internal static string Measure(long thousandths) => thousandths <= 0L ? "0"
            : thousandths < 100L ? "0.1" : (thousandths / 1000.0).ToString("#,0.#", CultureInfo.InvariantCulture);

        /// <summary>"86 of 86 t", how full that is, and "· full" when it is. Null for a figure that nobody told.</summary>
        internal static (string Words, float? Share, string Full) Gauge(long used, long limit, string unit, bool isKnown, bool counts = false)
        {
            if (!isKnown) return (null, null, null);
            string Figure(long of) => counts ? TacSimTradeWords.Count(of) : Measure(of);
            return ($"{Figure(used)} of {Figure(limit)} {unit}", limit > 0L ? Math.Min(1f, used / (float)limit) : used > 0L ? 1f : 0f, limit > 0L && used >= limit ? "· full" : null);
        }

        /// <summary>"40 rounds", and "2 pieces" of what is counted by itself.</summary>
        internal static string Count(int units, string unit) => unit == "each" ? $"{TacSimTradeWords.Count(units)} {(units == 1 ? "piece" : "pieces")}" : TacSimTradeWords.Amount(units, unit);

        /// <summary>Where the ship is, for the line over its name: `docked at Ceres Freeport`, or `under way for Ceres Freeport, 2:59 left`. Empty while nobody told.</summary>
        internal static string WhereIs(TacSimTradeAndShipState trade, float now)
        {
            string bound = trade.VoyageDestination.Length > 0 ? $" for {trade.VoyageDestination}" : string.Empty, at = trade.ShipPortName.Length > 0 ? $" at {trade.ShipPortName}" : string.Empty;
            switch (trade.BerthState)
            {
                case "docked":
                case "settled": return $"{(trade.BerthState == "docked" ? "docked" : "settled on the pad")}{at}{(trade.IsVoyageDeparting ? $", cleared{bound}" : string.Empty)}";
                case "under_way":
                    string left = trade.SecondsUntilArrival(now) is { } seconds ? seconds > 0L ? $", {TacSimHelmWords.TimeLeft(seconds)} left" : $", {TacSimHelmWords.DueNow}" : TacSimHelmWords.GameDays(trade) is { } days ? $", {days} left" : string.Empty;
                    return trade.IsVoyageUnderWay ? $"under way{bound}{left}" : "under way";
                case "free_flight": return "in free flight";
                case "elsewhere": return "stopped, at no port and on no passage";
                default: return string.Empty;
            }
        }

        /// <summary>What the second press puts into a chartered hold: nothing of it comes out again.</summary>
        internal static string IntoCharter(TacSimTradeAndShipState trade, string what, bool isOne, bool isSupply)
        {
            string goes = $"{what} {(isOne ? "goes" : "go")} into {(isSupply ? string.Empty : "the hold of ")}{ShipName(trade)}. On a charter {(isOne ? "it stays" : "they stay")}";
            return isSupply ? $"{goes} aboard." : $"{goes} there until {(isOne ? "it is" : "they are")} sold, and the Co-op takes its share.";
        }
    }
}
