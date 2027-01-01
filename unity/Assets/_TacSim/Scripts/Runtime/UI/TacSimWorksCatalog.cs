using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>Whether a flight to a port can be planned from where the ship lies.</summary>
    internal enum TacSimWorksRoute
    {
        /// <summary>It is this port.</summary>
        Here,
        Open, None,
        /// <summary>No ship of the player is here, or nobody has said where it can go.</summary>
        Unknown
    }

    /// <summary>A port that buys what a recipe makes: `Ceres 520 cr, takes 7,000, here`.</summary>
    internal readonly struct TacSimWorksBuyer
    {
        internal readonly string Port, Words;
        internal readonly TacSimWorksRoute Route;
        internal TacSimWorksBuyer(string port, string words, TacSimWorksRoute route) => (Port, Words, Route) = (port, words, route);
    }

    /// <summary>Who buys what a recipe makes, by the free bulletin.</summary>
    internal sealed class TacSimWorksBuyers
    {
        internal const string NobodyBuys = "no buyer in the bulletin", NoRoute = "No route from here:";

        /// <summary>The bulletin was not read, so nobody can say.</summary>
        internal bool IsUnknown { get; private set; }
        /// <summary>This port first, then the others by flight time.</summary>
        internal IReadOnlyList<TacSimWorksBuyer> All { get; private set; } = Array.Empty<TacSimWorksBuyer>();
        /// <summary>`Sells, by flight time`, and only `Sells` while nobody has said how far the ports are.</summary>
        internal string Head { get; private set; } = "Sells";

        /// <param name="here">The port of the board, and not where the ship lies.</param>
        internal static TacSimWorksBuyers Of(TacSimTradeAndShipState trade, string good, string here)
        {
            if (trade == null || !trade.HasMarketBulletin) return new TacSimWorksBuyers { IsUnknown = true };
            bool isKnown = trade.IsShipDockedHere && trade.Passages.Ports != null;
            var all = TacSimHoldSales.BuyersOf(trade, good, here, null).ConvertAll(one =>
            {
                var route = one.IsWhereTheShipLies ? TacSimWorksRoute.Here : !isKnown ? TacSimWorksRoute.Unknown : trade.Passages.CanClearFor(one.Port) ? TacSimWorksRoute.Open : TacSimWorksRoute.None;
                return new TacSimWorksBuyer(one.Port, $"{one.Name} {TacSimKitWords.Credits(one.PriceMinor)}, takes {TacSimTradeWords.Amount(one.Takes, null)}{(route == TacSimWorksRoute.Here ? ", here" : string.Empty)}", route);
            });
            return new TacSimWorksBuyers { All = all, Head = isKnown && trade.HasChartHere ? "Sells, by flight time" : "Sells" };
        }

        /// <summary>Those without a route from here stand behind the others, whatever their flight would take.</summary>
        internal IEnumerable<TacSimWorksBuyer> Near => All.Where(one => one.Route != TacSimWorksRoute.None);
        internal IEnumerable<TacSimWorksBuyer> Far => All.Where(one => one.Route == TacSimWorksRoute.None);
        /// <summary>The ports without a route, as one sentence, or null.</summary>
        internal string FarWords => Far.Any() ? $"{NoRoute} {string.Join(" · ", Far.Select(one => one.Words))}" : null;
    }

    /// <summary>
    /// The rows of the catalog of the works and of the yard: what a recipe takes and makes, its time and its fee, how far the hold reaches, and who buys
    /// the product. It keeps the order of the server, and marks nothing but the recipe of the quest and the one whose quote is open.
    /// </summary>
    internal static class TacSimWorksCatalog
    {
        internal const string KeyOf = "recipe:", QuoteOpen = "quote open", FeeUnknown = "fee unknown";

        /// <summary>What the rows need to know beside the recipes.</summary>
        internal sealed class Ask
        {
            /// <summary>The state of the works, for the hold, the open quote, the step of the quest and its orders.</summary>
            public TacSimWorksState State;
            public TacSimTradeAndShipState Trade;
            /// <summary>The port of the board.</summary>
            public string Here;
            /// <summary>Opens the quote of a recipe.</summary>
            public Action<string> Quote;
            /// <summary>Picks the trip to a port. It gives null while none can be planned, such as with a wrecked hull.</summary>
            public Func<string, Action> Trip;
        }

        internal static TacSimKitColumn[] Columns(string front, bool hasFees) => new[]
        {
            new TacSimKitColumn { Head = $"Recipe, in the order of the {(front == TacSimWorksWords.YardFront ? "yard" : "works")}", Grows = true },
            new TacSimKitColumn { Head = hasFees ? "Fee of a run" : null, IsRight = true },
            // So wide that the words of the open quote have the room of the button, and no row changes when one opens.
            new TacSimKitColumn { Least = 92f, IsRight = true },
        };

        internal static TacSimKitTableRow[] Rows(IReadOnlyList<TacSimWorksRecipe> recipes, Ask ask) => recipes.Select(recipe => Row(recipe, ask)).ToArray();

        /// <summary>One out of the reference has no fee, no line on the hold and no quote, and stands in quiet ink.</summary>
        private static TacSimKitTableRow Row(TacSimWorksRecipe recipe, Ask ask)
        {
            bool isOfPort = recipe.Row != null, isOpen = isOfPort && IsOpen(ask.State, recipe.Id);
            string quest = isOfPort ? QuestWords(ask.State, recipe.Id, out bool isHere) : Nothing(out isHere);
            var quiet = isOfPort ? TacSimKitInk.Second : TacSimKitInk.Quiet;
            var body = new List<TacSimKitCell>
            {
                new TacSimKitCell { Second = InAndOut(recipe), SecondInk = quiet },
                new TacSimKitCell { Second = TimeAndHold(recipe, isOfPort ? ask.State : null) },
            };
            if (quest != null) body.Add(new TacSimKitCell { Second = quest, SecondInk = isHere ? TacSimKitInk.Quest : (TacSimKitInk?)null });
            if (recipe.Front == TacSimWorksWords.WorksFront && recipe.Outputs is { Count: > 0 } made) body.Add(Sells(TacSimWorksBuyers.Of(ask.Trade, made[0].Good, ask.Here), ask.Trip));
            return new TacSimKitTableRow
            {
                Key = KeyOf + recipe.Id, IsOfQuest = isHere, IsPicked = isOpen, Body = body.ToArray(), Open = isOfPort && !isOpen ? () => ask.Quote(recipe.Id) : (Action)null,
                Cells = new[]
                {
                    new TacSimKitCell { Words = recipe.Name, IsStrong = isOfPort, Ink = isOfPort ? TacSimKitInk.Plain : TacSimKitInk.Second }, FeeOf(recipe),
                    isOpen ? new TacSimKitCell { Words = QuoteOpen, IsStrong = true, IsWhole = true } : null,
                },
                Acts = isOfPort && !isOpen ? new[] { new TacSimAct { Id = KeyOf + recipe.Id, Label = "Quote", Local = () => ask.Quote(recipe.Id) } } : null,
            };
        }

        private static string Nothing(out bool isHere)
        {
            isHere = false;
            return null;
        }

        /// <summary>Its quote stands beside the list. After a booking it does not: the row asks for the next one.</summary>
        internal static bool IsOpen(TacSimWorksState state, string recipe) => state.Asked == recipe && state.BookedOrder == null;

        private static TacSimKitCell FeeOf(TacSimWorksRecipe recipe) => recipe.Row == null ? null
            : recipe.FeeMinor is { } fee ? new TacSimKitCell { Words = TacSimKitWords.Credits(fee), IsFigure = true, Unit = "a run", UnitIsWords = true }
            : new TacSimKitCell { Words = FeeUnknown, Ink = TacSimKitInk.Quiet, IsWhole = true };

        /// <summary>`5 carbon ore, run-of-mine → 4 carbon billet, pressed`.</summary>
        internal static string InAndOut(TacSimWorksRecipe recipe) =>
            // The reference has the goods of a hull and not its parts, and only the yard itself names those.
            $"{TacSimWorksWords.Goods(recipe.Inputs)}{(recipe.Row == null && recipe.Front == TacSimWorksWords.YardFront ? " + its parts" : string.Empty)} → {TacSimWorksWords.Goods(recipe.Outputs)}";

        private static string TimeAndHold(TacSimWorksRecipe recipe, TacSimWorksState state)
        {
            string time = recipe.WorkUnits == null ? "time unknown" : TacSimWorksWords.Time(recipe.WorkUnits), hold = state == null ? null : TacSimWorksWords.HoldCovers(recipe.Inputs, state.InHold);
            return hold == null ? time : $"{time} · {hold}";
        }

        /// <summary>
        /// `for the quest: 5 runs, booked as order 172`. Where the quest wants the order at another port the row says so, and is not marked: an order here
        /// would count for nothing.
        /// </summary>
        /// <returns>Null for a recipe that the tracked quest does not name.</returns>
        internal static string QuestWords(TacSimWorksState state, string recipe, out bool isHere)
        {
            isHere = false;
            if (!(state.Step is { } step) || step.Objective.Recipe != recipe) return null;
            isHere = state.StepHere != null;
            if (!isHere) return $"the quest wants it at {TacSimTradeAndShipState.FormatArrivalPortDisplayName(step.Objective.Market)}";
            if (!(step.Progress is { } progress)) return "for the quest";
            string Runs(int count) => count == 1 ? "1 run" : $"{count} runs";
            int open = Math.Max(0, progress.Need - progress.Have), booked = Math.Min(open, progress.Pending);
            if (open == 0) return "for the quest";
            if (booked == 0) return $"for the quest: {Runs(open)}";
            var orders = TacSimQuestProgress.OrdersFor(step, state.Orders)?.ConvertAll(order => TacSimBayDesk.Said(order, "id"));
            string how = orders == null || orders.Count == 0 ? "booked" : $"booked as {(orders.Count == 1 ? "order" : "orders")} {TacSimChartWords.And(orders)}";
            return booked == open ? $"for the quest: {Runs(open)}, {how}" : $"for the quest: {Runs(open)}, {booked} of them {how}";
        }

        /// <summary>`Sells: Ceres 520 cr, takes 7,000, here · Stickney 449 cr, takes 10`, each port with a route from here as a link.</summary>
        internal static TacSimKitCell Sells(TacSimWorksBuyers buyers, Func<string, Action> trip)
        {
            if (buyers.IsUnknown || buyers.All.Count == 0) return new TacSimKitCell { Second = $"Sells: {(buyers.IsUnknown ? TacSimFeedWords.Unknown : TacSimWorksBuyers.NobodyBuys)}" };
            var parts = new List<(string Words, Action Open)> { ("Sells:", null) };
            void Add(string before, IReadOnlyList<TacSimWorksBuyer> some)
            {
                if (some.Count > 0 && before != null) parts.Add(($" {before}", null));
                for (int i = 0; i < some.Count; i++)
                {
                    parts.Add(($" {some[i].Words}", some[i].Route == TacSimWorksRoute.Open ? trip(some[i].Port) : null));
                    if (i < some.Count - 1) parts.Add((" ·", null));
                }
            }
            Add(null, buyers.Near.ToList());
            if (buyers.Near.Any() && buyers.Far.Any()) parts.Add((" ·", null));
            Add(TacSimWorksBuyers.NoRoute, buyers.Far.ToList());
            return new TacSimKitCell { Ink = TacSimKitInk.Quiet, Parts = parts };
        }
    }
}
