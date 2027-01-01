using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What the server counts of a step of a quest (`progress` of a checkpoint), in the words of the tracker. Plain text. A server
    /// that does not count sends none, and then the client goes by what it sees aboard.
    /// </summary>
    internal static class TacSimQuestProgress
    {
        /// <summary>The kind of a step that waits for an order at the works.</summary>
        public const string WorksStep = "works_order";
        /// <summary>The command of the button that opens the works desk.</summary>
        public const string OpenWorks = "ui:open_industry";

        public static bool IsWorks(MushQuestCheckpoint step) => step?.Objective?.Kind == WorksStep;

        /// <summary>Whether the works has all that it needs for the step, so that there is only to wait.</summary>
        public static bool IsWorksBusy(MushQuestCheckpoint step) => step?.Progress?.Stage == "working";

        /// <summary>Whether the server says of a run that its goods are not all bought. It counts only what was bought for the quest.</summary>
        public static bool IsBuying(MushQuestCheckpoint step) => step?.Objective?.Kind == "trade" && step.Progress?.Stage == "buy";

        /// <summary>Whether the server speaks of goods that are sold now, not of their purchase.</summary>
        private static bool Sells(MushQuestCheckpoint step) =>
            step.Objective?.Kind == "market_sale" || (step.Objective?.Kind == "trade" && step.Progress?.Stage == "sell");

        /// <summary>Goods of this step are sold, and the payment has yet to come. Until then there is nothing to do elsewhere.</summary>
        public static bool IsSaleSettling(MushQuestCheckpoint step) => step.Progress != null && step.Progress.Pending > 0 && Sells(step);

        /// <summary>
        /// `12 of 20 t sold` or `0 of 5 runs collected`, or that a payment is on its way. Nothing when the server does not count.
        /// </summary>
        public static string Count(MushQuestCheckpoint step)
        {
            var progress = step?.Progress;
            if (progress == null) return string.Empty;
            string kind = step.Objective?.Kind;
            bool sells = Sells(step), buys = kind == "market_purchase" || (kind == "trade" && !sells);
            if (progress.Pending > 0 && (sells || buys))
                return $"{(progress.Left > 0 ? $"{progress.Have + progress.Pending} of {Whole(step)} {(sells ? "sold" : "bought")}" : sells ? "Sold" : "Bought")}, payment settling...";
            return $"{progress.Have} of {Whole(step)} {(sells ? "sold" : buys ? "bought" : kind == WorksStep ? "collected" : "mined")}";
        }

        /// <summary>How much the step asks for, with what is counted: `20 t`, `10 crew-days` or `5 runs`.</summary>
        private static string Whole(MushQuestCheckpoint step)
        {
            long need = step.Progress.Need;
            if (IsWorks(step)) return $"{need} {(need == 1 ? "run" : "runs")}";
            string good = step.Objective?.Commodity;
            return TacSimFeedWords.Amount(need, !string.IsNullOrEmpty(good) && TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : null);
        }

        // ---- The works ----------------------------------------------------------------------------------

        /// <summary>The recipe `metals` is `Metal ore milling`. Null for one that this build does not know.</summary>
        private static TacSimReference.Recipe RecipeOf(MushQuestCheckpoint step) =>
            TacSimReference.RecipesOf("works").Find(recipe => recipe.Id == step.Objective.Recipe);

        internal static string Goods(long amount, string good) =>
            $"{TacSimFeedWords.Amount(amount, TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : null)} of {good.Replace('_', ' ')}";

        /// <summary>
        /// What to do now for an order at the works: `Order 5 runs of metal ore milling`. <paramref name="orders"/> is what
        /// <see cref="OrdersFor"/> gave, or null, and <paramref name="passed"/> the real seconds since the feed sent them.
        /// </summary>
        public static string WorksWords(MushQuestCheckpoint step, List<JsonNode> orders, double passed)
        {
            var progress = step.Progress;
            if (progress == null) return string.Empty;
            var recipe = RecipeOf(step);
            switch (progress.Stage)
            {
                case "order":
                    int runs = Math.Max(1, progress.Left);
                    string what = recipe != null ? char.ToLowerInvariant(recipe.Label[0]) + recipe.Label.Substring(1) : step.Objective.Recipe.Replace('_', ' ');
                    return $"Order {runs} {(runs == 1 ? "run" : "runs")} of {what}";
                case "supply":
                    var lacks = Lacks(orders);
                    // A part of the bill may be there. How much is missing is said only when the orders were read.
                    string missing = lacks.Count > 0 ? string.Join(" and ", lacks.Select(good => Goods(good.Units, good.Good)))
                        : recipe != null ? $"the rest of the {string.Join(" and ", recipe.Inputs.Select(input => input.Good.Replace('_', ' ')))}"
                        : "what the order still needs";
                    return $"Bring {missing} to the works";
                case "working":
                    double? left = SecondsLeft(orders) - passed;
                    return left > 0 ? $"The works is busy: ready in {TacSimRigDoing.ClockText((long)Math.Ceiling(left.Value))}" : "The works is busy";
                case "collect":
                    long made = orders?.Where(order => order.Str("phase") == "delivered").Sum(order => order.Long("quantity")) ?? 0;
                    return recipe == null ? "Collect what the works made" : $"Collect {Goods((made > 0 ? made : progress.Pending) * recipe.OutputQty, recipe.Output)}";
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// The player's own open orders of the step's recipe at the step's port, out of the answer of `port.industry`: the newest,
        /// and no more of them than the quest waits for. Null while they were not read. An order says at which port its works is. One of a
        /// server that does not say it can be of any other port than the player's, so then the orders are the quest's only when they are
        /// exactly the runs that it waits for.
        /// </summary>
        public static List<JsonNode> OrdersFor(MushQuestCheckpoint step, PortSectionView view)
        {
            if (view.Data == null) return null;
            bool isThere = view.Frame.Str("venue") == step.Objective.Market;
            long left = step.Progress?.Pending ?? 0;
            bool IsThere(JsonNode order) => order["venue"].AsString(null) is { } venue ? venue == step.Objective.Market : order.Bool("at_current_port", true) == isThere;
            var own = TacSimFeedWords.Rows(view.Data)
                .Where(order => order.Str("recipe") == step.Objective.Recipe && order["closed"].IsNull && IsThere(order) &&
                    order.Bool("is_requester", true) && order["beneficiary"].Str("kind") != "organization").ToList();
            if (!isThere && own.Any(order => order["venue"].AsString(null) == null) && own.Sum(order => order.Long("quantity")) != left) return null;
            return own.TakeWhile(order =>
            {
                bool counts = left > 0;
                left -= order.Long("quantity");
                return counts;
            }).ToList();
        }

        private static List<(string Good, long Units)> Lacks(List<JsonNode> orders) =>
            (orders ?? new List<JsonNode>()).Where(order => order.Str("phase") == "booked")
                .SelectMany(order => TacSimFeedWords.PlainRows(order["bill"]))
                .Where(line => line.Long("shortfall") > 0)
                .GroupBy(line => line.Str("good"))
                .Select(lines => (lines.Key, lines.Sum(line => line.Long("shortfall")))).ToList();

        /// <summary>The real seconds until the first running order is done, as the feed had it. The works does its work by the unit, so it is ready up to one unit sooner.</summary>
        private static double? SecondsLeft(List<JsonNode> orders)
        {
            double unit = 86_400.0 / TacSimReference.Constant("work_units_per_day") / TacSimIcRate.Now;
            return orders?.Where(order => order.Str("phase") == "running" && order["total_units"].AsLong() > 0)
                .Select(order => (double?)((order.Long("total_units") - order.Long("progress_units")) * unit)).Min();
        }
    }
}
