using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;

namespace TacSim.UI
{
    internal enum TacSimCargoSort { Name, Mass, Paid }

    /// <summary>What the rows of the cargo window are drawn for.</summary>
    internal sealed class TacSimCargoAsk
    {
        public TacSimTradeAndShipState Trade;
        public TacSimCargoStand Stand;
        public string Search = string.Empty;
        public TacSimCargoSort Sort;
        /// <summary>The key of the row that is open, or null.</summary>
        public string Open;
        /// <summary>The amounts that the player set, by the id of the row.</summary>
        public IReadOnlyDictionary<string, int> Amounts = new Dictionary<string, int>();
        /// <summary>A haul that the player carries holds just this much of a good of the hold.</summary>
        public Func<string, int, bool> IsForJob = (_, _) => false;
        /// <summary>The player's own open listings of a good at this port add up to just this much.</summary>
        public Func<string, int, bool> IsListed = (_, _) => false;
        /// <summary>What the server said against the last press of an act, by its id, or null.</summary>
        public Func<string, string> Refused = _ => null;
        /// <summary>The last thing that is done with each act that sends something: what it waits for, and whether it can go now.</summary>
        public Action<TacSimAct> Wire = _ => { };
        /// <summary>Opens the row with this key, or closes it.</summary>
        public Action<string> Toggle = _ => { };
        public Action InHand = () => { }, Exchange, JobBoard = () => { };
    }

    /// <summary>
    /// The rows of the cargo window, of the hold and of the locker, in one form: what a good is, how much of it there is, what it cost, and the move to the
    /// other side with an amount and a button for all that fits. Nothing says what a good is worth. Pure: what a press does comes from the owner.
    /// </summary>
    internal static class TacSimCargoRows
    {
        /// <summary>The name of a row in the scene, with the code of its good behind it, and what stands behind that for the acts of a row in the locker.</summary>
        internal const string HoldName = "CargoHold_", LockerName = "CargoLocker_", ActsName = "_acts";
        internal const string AllIn = "cargo:in:all", AllOut = "cargo:out:all";
        /// <summary>The set of columns of the supplies and of a sentence in the list of the hold, and of the acts in the locker.</summary>
        private const int Other = 1;
        private const string Between = " · ";

        private static TacSimKitColumn Column(string head, float least, bool isRight = false, bool grows = false) => new TacSimKitColumn { Head = head, Least = least, IsRight = isRight, Grows = grows };

        private static string HeadOf(TacSimCargoSort sort) => sort == TacSimCargoSort.Mass ? "Good, by mass" : sort == TacSimCargoSort.Paid ? "Good, by what was paid" : "Good, by name";

        /// <summary>With acts the volume stands under the mass, since they need the room.</summary>
        internal static IReadOnlyList<TacSimKitColumn> HoldColumns(TacSimCargoSort sort, bool moves) => moves
            ? new[] { Column(HeadOf(sort), 140f, grows: true), Column("Mass", 72f, true), Column("Paid", 104f, true), Column(null, 0f) }
            : new[] { Column(HeadOf(sort), 200f, grows: true), Column("Mass", 100f, true), Column("Volume", 100f, true), Column("Paid", 168f, true) };
        internal static readonly IReadOnlyList<TacSimKitColumn>[] HoldMore = { new[] { Column(null, 200f, grows: true), Column(null, 120f, true), Column(null, 130f, true) } };
        internal static readonly IReadOnlyList<TacSimKitColumn> LockerColumns = new[] { Column(null, 140f, grows: true), Column(null, 90f, true) };
        internal static readonly IReadOnlyList<TacSimKitColumn>[] LockerMore = { new[] { Column(null, 0f, grows: true), Column(null, 0f) } };

        // ---- Which goods, and in which order ------------------------------------------------------------------

        internal static string GoodOf(HoldCargoLot lot) => TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId);
        internal static string NameOf(TacSimTradeAndShipState trade, HoldCargoLot lot) => TacSimTradeWords.NameOf(trade, lot.GoodId, lot.Label, isAsset: false);

        /// <summary>The goods of a list in the order that the player picked. Mined goods cost 0, and those whose cost nobody knows stand last.</summary>
        internal static List<HoldCargoLot> Sorted(TacSimTradeAndShipState trade, IEnumerable<HoldCargoLot> lots, TacSimCargoSort sort)
        {
            var all = lots.Where(lot => lot != null && lot.Quantity > 0).OrderBy(lot => NameOf(trade, lot), StringComparer.OrdinalIgnoreCase);
            return (sort switch
            {
                TacSimCargoSort.Mass => all.OrderByDescending(lot => lot.TotalMassKg),
                TacSimCargoSort.Paid => all.OrderByDescending(lot => TacSimHoldSales.CostOf(trade, lot).UnitMinor ?? -1L),
                _ => all,
            }).ToList();
        }

        internal static bool Matches(TacSimTradeAndShipState trade, HoldCargoLot lot, string search) =>
            search.Length == 0 || new[] { NameOf(trade, lot), GoodOf(lot).Replace('_', ' ') }.Any(words => words.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0);

        // ---- The rows -----------------------------------------------------------------------------------------

        /// <summary>The goods of the hold, and under them the supplies of the ship.</summary>
        internal static List<TacSimKitTableRow> OfHold(TacSimCargoAsk ask, IReadOnlyList<HoldCargoLot> goods, IReadOnlyList<HoldCargoLot> supplies, bool isEmpty)
        {
            bool moves = TacSimCargoMoves.Goes(ask.Stand, ask.Trade, intoLocker: true);
            var rows = goods.Select(lot => RowOf(ask, lot, HoldName, moves, null)).ToList();
            if (isEmpty)
            {
                var words = new List<(string, Action)> { ("The hold is empty. ", null) };
                if (ask.Exchange != null) words.AddRange(new (string, Action)[] { ("Exchange", ask.Exchange), (" · ", null) });
                words.Add(("Job board", ask.JobBoard));
                rows.Add(new TacSimKitTableRow { Key = "CargoEmpty", Set = Other, Cells = new[] { new TacSimKitCell { Parts = words } } });
            }
            if (supplies.Count == 0) return rows;
            rows.Add(new TacSimKitTableRow { Key = "CargoSupplies", Group = "Supplies", Aside = "apart from the cargo" });
            foreach (var lot in supplies)
            {
                string where = GoodOf(lot) == "propellant" ? "in the tank" : "in the stores";
                // What the client made up from a gauge has nothing that could move.
                rows.Add(moves && TacSimCargoMoves.Free(lot) > 0 ? RowOf(ask, lot, HoldName, true, where) : new TacSimKitTableRow
                {
                    Key = HoldName + GoodOf(lot), Set = Other,
                    Cells = new[]
                    {
                        new TacSimKitCell { Words = NameOf(ask.Trade, lot), IsStrong = true }, new TacSimKitCell { Words = TacSimTradeWords.Amount(lot.Quantity, lot.Unit), IsFigure = true },
                        new TacSimKitCell { Words = where, Ink = TacSimKitInk.Quiet },
                    },
                });
            }
            return rows;
        }

        /// <summary>The goods of the locker: each a row with its name and its mass, and one under it with the acts.</summary>
        internal static List<TacSimKitTableRow> OfLocker(TacSimCargoAsk ask, IReadOnlyList<HoldCargoLot> goods)
        {
            bool moves = TacSimCargoMoves.Goes(ask.Stand, ask.Trade, intoLocker: false);
            var rows = new List<TacSimKitTableRow>();
            foreach (var lot in goods)
            {
                var row = RowOf(ask, lot, LockerName, false, null, inLocker: true);
                rows.Add(row);
                if (!moves || TacSimCargoMoves.Free(lot) <= 0) continue;
                var acts = new TacSimKitTableRow { Key = row.Key + ActsName, Set = Other, Cells = new TacSimKitCell[1] };
                PutActs(ask, lot, acts, intoLocker: false);
                rows.Add(acts);
            }
            return rows;
        }

        private static TacSimKitTableRow RowOf(TacSimCargoAsk ask, HoldCargoLot lot, string name, bool moves, string where, bool inLocker = false)
        {
            var trade = ask.Trade;
            string key = name + GoodOf(lot), held = HeldWords(ask, lot, inLocker, out bool isForJob), volume = $"{TacSimCargoMoves.Measure(lot.TotalVolumeL)} m³";
            var second = new[]
            {
                // The mass says it for what is counted in tonnes.
                lot.Unit == "t" ? null : TacSimCargoMoves.Count(lot.Quantity, lot.Unit), where,
                lot.HandingOverQuantity >= lot.Quantity ? "all of it going out" : lot.HandingOverQuantity > 0 ? $"{TacSimCargoMoves.Count(lot.HandingOverQuantity, lot.Unit)} going out" : null, isForJob ? null : held,
            }.Where(words => !string.IsNullOrEmpty(words)).ToList();
            bool isStacked = moves || inLocker;
            var mass = new TacSimKitCell { Words = $"{TacSimCargoMoves.Measure(lot.TotalMassKg)} t", IsFigure = true, Second = isStacked ? volume : null, SecondIsFigure = isStacked };
            var names = new TacSimKitCell { Words = NameOf(trade, lot), IsStrong = true };
            bool isOpen = ask.Open == key;
            var body = isOpen ? MoreOf(trade, lot) : new List<TacSimKitCell>();
            if (isForJob) body.Insert(0, new TacSimKitCell { Parts = new[] { (held, ask.InHand) } });
            var row = new TacSimKitTableRow
            {
                Key = key, Open = () => ask.Toggle(key), IsPicked = isOpen, Second = second.Count > 0 ? string.Join(Between, second) : null,
                Cells = inLocker ? new[] { names, mass } : moves ? new[] { names, mass, PaidOf(trade, lot) } : new[] { names, mass, new TacSimKitCell { Words = volume, IsFigure = true }, PaidOf(trade, lot) },
                Body = body.Count > 0 ? body.ToArray() : null,
            };
            if (moves && TacSimCargoMoves.Free(lot) > 0) PutActs(ask, lot, row, intoLocker: true);
            return row;
        }

        /// <summary>
        /// Why a part of it cannot move. The feed does not say it, so the client says more only where one thing alone explains all of it: a haul that the
        /// player carries, or, for the locker, the player's own listings while the hold has no held part of the same good.
        /// </summary>
        private static string HeldWords(TacSimCargoAsk ask, HoldCargoLot lot, bool inLocker, out bool isForJob)
        {
            isForJob = false;
            int held = TacSimCargoMoves.Held(lot);
            string good = GoodOf(lot);
            if (TacSimTradeAndShipState.IsPartGood(good)) return "cannot be moved";
            // Supplies that the client made up from a gauge say nothing of this.
            if (held <= 0 || lot.IsSupply) return null;
            string amount = TacSimCargoMoves.Count(held, lot.Unit), of = held == lot.Quantity ? amount : $"{amount} of it";
            if (!inLocker && ask.IsForJob(good, held))
            {
                isForJob = true;
                return $"{of} {(held == 1 ? "is" : "are")} held for the job";
            }
            if (inLocker && ask.IsListed(good, held) && !ask.Trade.CargoLots.Exists(one => GoodOf(one) == good && TacSimCargoMoves.Held(one) > 0)) return $"{amount} held by a listing";
            return held == lot.Quantity ? "cannot be moved" : $"{of} {(held == 1 ? "is" : "are")} held and cannot be moved";
        }

        /// <summary>What a unit cost, in the words of the hold on the Exchange.</summary>
        internal static TacSimKitCell PaidOf(TacSimTradeAndShipState trade, HoldCargoLot lot)
        {
            var (cost, words, isPartlyMined) = TacSimHoldSales.CostOf(trade, lot);
            if (words == "mined") return new TacSimKitCell { Words = words, IsWhole = true, Second = "nothing paid" };
            if (!(cost is { } minor)) return new TacSimKitCell { Words = words, Ink = TacSimKitInk.Quiet };
            string per = TacSimTradeWords.PerUnit(lot.Unit);
            return new TacSimKitCell { Words = TacSimTradeWords.Number(minor), Unit = per.Length > 0 ? $"cr {per}" : "cr", UnitIsWords = true, IsFigure = true, Second = isPartlyMined ? "partly mined" : "bought" };
        }

        /// <summary>What a row that is open says more: what the good is, what one of it weighs and takes, and what was paid in all.</summary>
        private static List<TacSimKitCell> MoreOf(TacSimTradeAndShipState trade, HoldCargoLot lot)
        {
            TacSimKitCell Says(string words) => new TacSimKitCell { Words = words, Ink = TacSimKitInk.Quiet };
            var more = new List<TacSimKitCell>();
            if (!string.IsNullOrWhiteSpace(lot.Note)) more.Add(Says(lot.Note.Trim()));
            string volume = lot.UnitVolumeL >= 100 ? $"{TacSimCargoMoves.Measure(lot.UnitVolumeL)} m³" : $"{lot.UnitVolumeL} L";
            string mass = lot.UnitMassKg >= 1000 ? $"{TacSimCargoMoves.Measure(lot.UnitMassKg)} t" : $"{lot.UnitMassKg} kg";
            string one = TacSimCargoMoves.Count(1, lot.Unit);
            if (lot.UnitVolumeL > 0) more.Add(Says(lot.Unit == "t" ? $"1 t takes {volume}." : lot.UnitMassKg > 0 ? $"{one} weighs {mass} and takes {volume}." : $"{one} takes {volume}."));
            if (lot.CostSource != "mined" && TacSimHoldSales.CostOf(trade, lot).UnitMinor is { } cost) more.Add(Says($"{TacSimKitWords.Credits(lot.TotalCostMinor ?? cost * lot.Quantity)} paid in all."));
            return more;
        }

        // ---- The acts -----------------------------------------------------------------------------------------

        /// <summary>The id of the amount of a row, and of its first act. `:all` behind it is the second one.</summary>
        internal static string IdOf(string good, bool intoLocker) => $"cargo:{(intoLocker ? "in" : "out")}:{good}";

        /// <summary>How much the box of a row has: what the player set, and else what fits. It can be more than has room, and then the button says how much has.</summary>
        internal static int AmountOf(TacSimCargoAsk ask, HoldCargoLot lot, bool intoLocker)
        {
            int free = TacSimCargoMoves.Free(lot);
            return Math.Max(1, ask.Amounts.TryGetValue(IdOf(GoodOf(lot), intoLocker), out int set) ? Math.Min(set, free) : TacSimCargoMoves.Fits(ask.Trade, lot, intoLocker));
        }

        private static void PutActs(TacSimCargoAsk ask, HoldCargoLot lot, TacSimKitTableRow row, bool intoLocker)
        {
            var trade = ask.Trade;
            string id = IdOf(GoodOf(lot), intoLocker), all = id + ":all";
            int free = TacSimCargoMoves.Free(lot), fits = TacSimCargoMoves.Fits(trade, lot, intoLocker), amount = AmountOf(ask, lot, intoLocker);
            TacSimAct Move(string label, string actId, int units, string why)
            {
                var act = new TacSimAct { Id = actId, Label = label, GoesOnce = true, Reason = why, Command = why == null ? TacSimCargoMoves.Line(trade, lot, units, intoLocker) : null };
                if (!intoLocker && ask.Stand == TacSimCargoStand.Charter && act.Command != null)
                {
                    string stowage = trade.FindGoodByNameOrCode(lot.GoodId)?.Stowage;
                    act.Names = TacSimCargoMoves.IntoCharter(trade, TacSimTradeWords.Goods(units, lot.Unit, NameOf(trade, lot)), units == 1, stowage == "stow.propellant" || stowage == "stow.provisions");
                }
                ask.Wire(act);
                return act;
            }
            string Count(int units) => lot.Unit == "t" ? TacSimTradeWords.Amount(units, lot.Unit) : TacSimTradeWords.Count(units);
            row.Acts = new[]
            {
                Move(intoLocker ? "Into the locker" : "Into the hold", id, amount, TacSimCargoMoves.WhyNot(trade, lot, amount, intoLocker)),
                Move(fits >= free ? $"All {Count(free)}" : fits > 0 ? $"What fits, {Count(fits)}" : "What fits", all, fits, fits > 0 ? null : TacSimCargoMoves.WhyNot(trade, lot, free, intoLocker)),
            };
            row.Part = new TacSimMoveAmountOf(id, amount, free);
            row.Under = ask.Refused(id) ?? ask.Refused(all);
            row.IsRefused = row.Under != null;
        }

        /// <summary>What the second press does with all of it: the goods stay until they are sold, and fuel and provisions go into the tank and the stores and stay for good.</summary>
        private static string AllIntoCharter(TacSimTradeAndShipState trade, TacSimCargoRun run)
        {
            var says = new List<string>();
            if (run.GoodsKg > 0L) says.Add(TacSimCargoMoves.IntoCharter(trade, $"{TacSimCargoMoves.Measure(run.GoodsKg)} t of goods", run.GoodsKg == 1_000L, false));
            if (run.Supplies.Count > 0)
                says.Add(TacSimCargoMoves.IntoCharter(trade, string.Join(" and ", run.Supplies.Select(one => TacSimTradeWords.Goods(one.Amount, one.Lot.Unit, NameOf(trade, one.Lot)))), run.Supplies.Count == 1 && run.Supplies[0].Amount == 1, true));
            return string.Join(" ", says);
        }

        /// <summary>All of a list that fits, in its order. Null where none of it can move at all.</summary>
        internal static (TacSimAct Act, bool IsCut)? AllOf(TacSimCargoAsk ask, IReadOnlyList<HoldCargoLot> shown, bool intoLocker)
        {
            if (!TacSimCargoMoves.Goes(ask.Stand, ask.Trade, intoLocker) || !(TacSimCargoMoves.RunOf(ask.Trade, shown, intoLocker) is { HasAny: true } run)) return null;
            bool any = run.Lines.Count > 0;
            string amount = $"{TacSimCargoMoves.Measure(run.Kg)} t";
            var act = new TacSimAct
            {
                Id = intoLocker ? AllIn : AllOut, Label = any ? $"All that fits, {amount}" : "All that fits", GoesOnce = true, OutWords = "Moving...",
                Command = any ? string.Join("\n", run.Lines) : null, Reason = any ? null : "Nothing fits.",
            };
            if (any && !intoLocker && ask.Stand == TacSimCargoStand.Charter) act.Names = AllIntoCharter(ask.Trade, run);
            ask.Wire(act);
            return (act, run.IsCut);
        }
    }
}
