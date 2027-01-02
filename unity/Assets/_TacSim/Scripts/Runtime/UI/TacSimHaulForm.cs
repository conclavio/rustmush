using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the player picked and typed for a haul. Nothing is filled in.</summary>
    internal sealed class TacSimHaulDraft
    {
        /// <summary>An organization by its number, or null for the player. <see cref="Into"/> is the one whose vault gets the goods, and null for the same.</summary>
        public string For, ForName, Into, IntoName;
        /// <summary>Why nobody can tell now for which organization it is, or into whose vault the goods go. Null when that is clear.</summary>
        public string WhyFor, WhyInto;
        public string Good, Port, PortName;
        public string Amount = string.Empty, Fee = string.Empty, Value = string.Empty;
    }

    /// <summary>The goods, the sums, the reasons and the act of a haul that the player posts (board 11-5). It ships from the locker at the port where the player stands.</summary>
    internal static class TacSimHaulForm
    {
        internal const string PostId = "post:haul", LockerId = "post:locker", MoveId = "post:move", OpenLocker = "+locker/open";
        internal const string Ashore = "Jobs are posted at a port, ashore.", NoLocker = "You have no locker here. A haul ships from your locker.", LockerNotRead = "Your locker here was not read yet.", NoAmount = "An amount is a whole number.", NoValue = "Type the value in whole credits, or leave it empty.",
            ValueNote = "The declared value is at most what the goods are worth by the game's own reference, and that when it is empty.";
        /// <summary>How long it waits for somebody to take it, in game days. A test holds it to the server.</summary>
        internal const int WaitDays = 28;

        // ---- The goods --------------------------------------------------------------------------------------------------

        private static string GoodOf(HoldCargoLot lot) => TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId);
        private static string NameOf(string good) => TacSimTradeWords.NameOf(null, good, null, false);
        private static string UnitOf(string good) => TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : string.Empty;
        /// <summary>`10 t`, and `2 pieces` of what is counted by itself.</summary>
        private static string Count(long many, string good) => TacSimCargoMoves.Count((int)Math.Min(int.MaxValue, many), UnitOf(good));
        private static int FreeOf(IEnumerable<HoldCargoLot> lots, string good) => lots.Where(lot => lot != null && GoodOf(lot) == good).Sum(TacSimCargoMoves.Free);

        /// <summary>Goods go from the hold of the ship into the locker now. Whether its pilot may trade from that hold nobody has asked, so the server answers.</summary>
        private static bool CanMove(TacSimTradeAndShipState trade) => TacSimCargoMoves.StandOf(trade, false, null) == TacSimCargoStand.Open && TacSimCargoMoves.Goes(TacSimCargoStand.Open, trade, intoLocker: true);

        /// <summary>For the player what can move: in the locker here, and in the hold of an own ship that is docked here. For an organization each good, since nobody tells what is in its vault.</summary>
        internal static List<TacSimKitPickGroup> Goods(TacSimHaulDraft draft, TacSimTradeAndShipState trade)
        {
            List<TacSimKitPick> ByName(IEnumerable<TacSimKitPick> picks) => picks.OrderBy(pick => pick.Words, StringComparer.OrdinalIgnoreCase).ToList();
            var groups = new List<TacSimKitPickGroup>();
            void Add(string head, List<TacSimKitPick> rows)
            {
                if (rows.Count > 0) groups.Add(new TacSimKitPickGroup { Head = head, Rows = rows });
            }
            if (draft.For != null)
            {
                Add("Goods, by name", ByName(TacSimReference.At("goods").AsObject().Where(good => good.Value.Str("class") != "part").Select(good => new TacSimKitPick { Id = good.Key, Words = good.Value.Str("label", good.Key) })));
                return groups;
            }
            if (trade == null) return groups;
            var hold = CanMove(trade) ? trade.HoldStock.ToList() : new List<HoldCargoLot>();
            List<string> In(IEnumerable<HoldCargoLot> lots) => lots.Where(lot => lot != null && TacSimCargoMoves.Free(lot) > 0).Select(GoodOf).Distinct().ToList();
            var here = TacSimLockerSale.IsHere(trade) ? In(trade.PortLockerItems) : new List<string>();
            Add("In your locker here", ByName(here.Select(good =>
            {
                int more = FreeOf(hold, good);
                return new TacSimKitPick { Id = good, Words = NameOf(good), Aside = $"{Count(FreeOf(trade.PortLockerItems, good), good)}{(more > 0 ? $", {Count(more, good)} aboard" : string.Empty)}" };
            })));
            Add($"In the hold of {TacSimCargoMoves.ShipName(trade)}", ByName(In(hold).Where(good => !here.Contains(good)).Select(good => new TacSimKitPick { Id = good, Words = NameOf(good), Aside = Count(FreeOf(hold, good), good) })));
            return groups;
        }

        // ---- The sums ---------------------------------------------------------------------------------------------------

        private static (long Kg, long Liters)? SizeOf(TacSimHaulDraft draft) => draft.Good != null && TacSimReference.HasGood(draft.Good) && TacSimKitAmount.AmountIn(draft.Amount) is { } many
            ? ((long)many * TacSimReference.GoodMassKg(draft.Good), (long)many * TacSimReference.GoodVolumeL(draft.Good)) : ((long, long)?)null;

        /// <summary>`20 t and 40 m³ at most`</summary>
        internal static string MostWords => $"{Most} at most";
        private static string Most => $"{TacSimCargoMoves.Measure(TacSimTradeAndShipState.PortLockerMaxKg)} t and {TacSimCargoMoves.Measure(TacSimTradeAndShipState.PortLockerMaxL)} m³";

        /// <summary>`25 cr a tonne`, rounded down as the board does, or null while a part of it is missing.</summary>
        internal static string FeeHint(TacSimHaulDraft draft) => SizeOf(draft) is { Kg: > 0 } size && TacSimPostWords.WholeCredits(draft.Fee) is { } fee ? $"{TacSimKitWords.Credits(fee * 100L * 1000L / size.Kg)} a tonne" : null;

        /// <summary>What the hauler leaves, which is a share of the declared value.</summary>
        internal static string BondHint(TacSimHaulDraft draft) => TacSimPostWords.WholeCredits(draft.Value) is { } value ? $"a bond of {TacSimKitWords.Credits(value * 100L * TacSimReference.Constant("haul_bond_permille") / 1000L)}" : $"the hauler leaves {ShareWords} of it as the bond";
        private static string ShareWords => TacSimReference.Constant("haul_bond_permille") is var permille && permille == 250 ? "a quarter" : $"{(permille / 10m).ToString("0.#", CultureInfo.InvariantCulture)}%";

        /// <summary>At which value it is posted, and what the hauler leaves. Nobody sends the highest one before it is posted, so without a value there is no figure.</summary>
        private static string ValueWords(int credits) => credits > 0 ? $", with a declared value of {TacSimKitWords.Credits(credits * 100L)}, of which the hauler leaves {TacSimKitWords.Credits(credits * 100L * TacSimReference.Constant("haul_bond_permille") / 1000L)} as the bond"
            : $", at the highest declared value that the game allows, of which the hauler leaves {ShareWords} as the bond";

        internal static List<string> Notes(TacSimHaulDraft draft, string here) => new List<string>
        {
            draft.For == null ? "It ships from your locker here. A locker of yours at the other port opens with it." : $"The goods come from the vault of {draft.ForName} {(string.IsNullOrEmpty(here) ? "here" : $"at {here}")}, and the fee from its account. The game checks both.",
            $"It waits {TacSimSalvageActs.Days(WaitDays)} for a taker.", ValueNote,
        };

        // ---- What holds it up -------------------------------------------------------------------------------------------

        /// <summary>The player stands in a port. Aboard a ship that is docked there, and in a field, nothing can be shipped.</summary>
        internal static bool IsAshore(TacSimTradeAndShipState trade) => trade != null && trade.ActiveVenue.Length > 0;

        private static bool IsLockerRead(TacSimTradeAndShipState trade) => trade.HasPortLocker && TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.PortLockerVenue) == TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.ActiveVenue);

        /// <summary>Why nothing goes out of the locker, whatever was picked, or null. The goods of an organization are in no locker.</summary>
        private static string WhyNoLocker(TacSimHaulDraft draft, TacSimTradeAndShipState trade) => draft.For != null ? null : trade.PortLockerUnread ? TacSimTradeAndShipState.LockerUnreadText : !IsLockerRead(trade) ? LockerNotRead : !trade.PortLockerOpen ? NoLocker : null;

        /// <summary>`Pick the goods, the amount, the port and the fee.`, with what is missing of it, or what was typed and is no such number.</summary>
        private static string WhyMissing(TacSimHaulDraft draft)
        {
            bool Typed(string words) => !string.IsNullOrWhiteSpace(words);
            if (Typed(draft.Amount) && TacSimKitAmount.AmountIn(draft.Amount) == null) return NoAmount;
            if (Typed(draft.Fee) && TacSimPostWords.WholeCredits(draft.Fee) == null) return TacSimPostWords.NoFee;
            if (Typed(draft.Value) && TacSimPostWords.WholeCredits(draft.Value) == null) return NoValue;
            var missing = new[] { (draft.Good == null, "the goods"), (!Typed(draft.Amount), "the amount"), (draft.Port == null, "the port"), (!Typed(draft.Fee), "the fee") }.Where(one => one.Item1).Select(one => one.Item2).ToList();
            return missing.Count == 0 ? null : $"Pick {(missing.Count == 1 ? missing[0] : $"{string.Join(", ", missing.Take(missing.Count - 1))} and {missing[missing.Count - 1]}")}.";
        }

        private static bool IsTooMuch(TacSimHaulDraft draft) => SizeOf(draft) is { } size && (size.Kg > TacSimTradeAndShipState.PortLockerMaxKg || size.Liters > TacSimTradeAndShipState.PortLockerMaxL);

        /// <summary>That the locker has too little of it, or null. Of a good that only the hold has, also before an amount is typed.</summary>
        internal static string WhyTooLittle(TacSimHaulDraft draft, TacSimTradeAndShipState trade)
        {
            if (draft.For != null || draft.Good == null || !IsAshore(trade) || WhyNoLocker(draft, trade) != null || IsTooMuch(draft)) return null;
            int has = FreeOf(trade.PortLockerItems, draft.Good);
            if (!(TacSimKitAmount.AmountIn(draft.Amount) is { } many)) return has == 0 ? $"The locker has no {NameOf(draft.Good)}." : null;
            return has < many ? $"The locker has {has.ToString("N0", CultureInfo.InvariantCulture)} of {Count(many, draft.Good)}{(UnitOf(draft.Good) == "each" ? ":" : " of")} {NameOf(draft.Good)}." : null;
        }

        // ---- The acts ---------------------------------------------------------------------------------------------------

        /// <param name="creditsMinor">What the player has to spend, or null while nobody knows.</param>
        internal static TacSimAct Post(TacSimHaulDraft draft, TacSimTradeAndShipState trade, long? creditsMinor)
        {
            const string label = "Post the haul";
            string why = !IsAshore(trade) ? Ashore : draft.WhyFor ?? WhyNoLocker(draft, trade) ?? WhyMissing(draft) ?? draft.WhyInto ?? (draft.For == null && IsTooMuch(draft) ? $"A locker holds {Most} at most." : WhyTooLittle(draft, trade));
            int fee = TacSimPostWords.WholeCredits(draft.Fee) ?? 0;
            if (why == null && draft.For == null && creditsMinor is { } has && has < fee * 100L) why = TacSimPostWords.Short(fee * 100L - has);
            if (why != null) return TacSimMoneyRows.Dressed(TacSimAct.Off(label, why), PostId, fee > 0 ? TacSimKitWords.Credits(fee * 100L) : null);
            int many = TacSimKitAmount.AmountIn(draft.Amount).Value, value = TacSimPostWords.WholeCredits(draft.Value) ?? 0;
            string price = TacSimKitWords.Credits(fee * 100L), into = draft.For == null || draft.Into == draft.For ? null : draft.Into;
            string command = TacSimEconomyParsers.FormatHaulPostCommand(many, draft.Good, draft.Port, fee, true, value, draft.For == null ? null : TacSimNamedOnes.Organization + draft.For, into == null ? null : TacSimNamedOnes.Organization + into);
            string names = $"posts a haul of {TacSimTradeWords.Goods(many, UnitOf(draft.Good), NameOf(draft.Good))} to {draft.PortName}{(draft.For == null ? string.Empty : $" for {draft.ForName}")}{(into == null ? string.Empty : $", into the vault of {draft.IntoName}")}{ValueWords(value)}. The fee of {price} is held now.";
            return TacSimMoneyRows.Dressed(TacSimAct.From(label, new PortGateButton(true, true, null), command, names), PostId, price);
        }

        /// <summary>For a player without a locker here, and else null.</summary>
        internal static TacSimAct Open(TacSimHaulDraft draft, TacSimTradeAndShipState trade) => IsAshore(trade) && WhyNoLocker(draft, trade) == NoLocker ? new TacSimAct { Id = LockerId, Label = "Open a locker", Command = OpenLocker, GoesOnce = true } : null;

        /// <summary>Brings what the locker lacks out of the hold of an own ship that is docked here, when all of that can move and has room. Without an amount what fits.</summary>
        internal static TacSimAct Move(TacSimHaulDraft draft, TacSimTradeAndShipState trade)
        {
            if (WhyTooLittle(draft, trade) == null || !CanMove(trade)) return null;
            var lot = trade.HoldStock.FirstOrDefault(one => one != null && GoodOf(one) == draft.Good && TacSimCargoMoves.Free(one) > 0);
            if (lot == null || !(trade.LockerRoomFor(draft.Good) is { } room)) return null;
            int aboard = FreeOf(trade.HoldStock, draft.Good), lacks = TacSimKitAmount.AmountIn(draft.Amount) is { } many ? many - FreeOf(trade.PortLockerItems, draft.Good) : Math.Min(aboard, room);
            if (lacks <= 0 || lacks > aboard || lacks > room || !(TacSimCargoMoves.Line(trade, lot, lacks, intoLocker: true) is { } line)) return null;
            return new TacSimAct { Id = MoveId, Label = $"Move {Count(lacks, draft.Good)} into the locker", Command = trade.IsRunOut ? null : line, Reason = trade.IsRunOut ? TacSimListingRows.RunOut : null, GoesOnce = true };
        }
    }
}
