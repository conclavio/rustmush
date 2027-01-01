using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>The sections of the tab Works &amp; yard, in the order of its sidebar.</summary>
    internal enum TacSimWorksSection { Orders, Refining, Munitions, Parts, Modules, LightYard, HeavyYard, CoopYard, ShipBay, CoreShop, Posture, Operations }

    /// <summary>A good of a recipe, and how many units of it one run takes or makes.</summary>
    internal readonly struct TacSimWorksGood
    {
        internal readonly string Good, Label;
        internal readonly long Units;
        internal TacSimWorksGood(string good, string label, long units) => (Good, Label, Units) = (good, label, units);
    }

    /// <summary>A recipe as the port has it, or as the reference has it where no port has said anything: then it has no <see cref="Row"/>.</summary>
    internal sealed class TacSimWorksRecipe
    {
        /// <summary>The word of the commands.</summary>
        public string Id;
        /// <summary>The name of the reference, and for a recipe that it does not know the id without its underscores.</summary>
        public string Name;
        /// <summary>`works` or `yard`.</summary>
        public string Front;
        public TacSimWorksSection Section;
        /// <summary>The row of the feed, or null for one out of the reference.</summary>
        public JsonNode Row;
        /// <summary>For one run. Null while nobody has said it.</summary>
        public int? WorkUnits;
        public long? FeeMinor;
        /// <summary>The most runs that one order takes. A hull is one to an order.</summary>
        public int? MostRuns;
        /// <summary>What one run takes and makes, or null while nobody has said it.</summary>
        public IReadOnlyList<TacSimWorksGood> Inputs, Outputs;
    }

    /// <summary>What an order is doing: a word for its pill, and a line of the client, or null.</summary>
    internal readonly struct TacSimWorksOrderState
    {
        internal readonly string Word, Line;
        internal readonly TacSimKitTone Tone;
        internal TacSimWorksOrderState(string word, TacSimKitTone tone, string line = null) => (Word, Tone, Line) = (word, tone, line);
    }

    /// <summary>
    /// The words of the works and the yard, out of what the feed says. It knows no window and draws nothing. Times are the player's own first, and the
    /// game's in brackets. What nobody has said is unknown, and never 0.
    /// </summary>
    internal static class TacSimWorksWords
    {
        internal const string WorksFront = "works", YardFront = "yard";
        /// <summary>The one port whose yard is a heavy one. No feed says it from another port, and the reference marks only the recipes. A test holds it to the lane.</summary>
        internal const string HeavyYardPort = "stickney";
        private const double GameDay = 86_400.0;

        /// <summary>The seconds of the game that one unit of work takes.</summary>
        internal static double UnitSecs => GameDay / TacSimReference.Constant("work_units_per_day");

        /// <summary>`23 min (9.0 game hours)` for so many units of work, and `unknown` while nobody has said how many.</summary>
        internal static string Time(long? units) => units is { } some ? TacSimChartWords.Flight(some * UnitSecs) : TacSimFeedWords.Unknown;

        // ---- Money ------------------------------------------------------------------------------------------------------

        internal const string NoBookingFee = "No booking fee.";

        /// <summary>`847 cr held now, back when the order is done`. A house that orders at its own works holds nothing.</summary>
        internal static string HeldNow(long? minor) => minor == null ? TacSimFeedWords.Unknown : minor == 0 ? NoBookingFee : $"{TacSimKitWords.Credits(minor.Value)} held now, back when the order is done";

        // ---- Goods ------------------------------------------------------------------------------------------------------

        /// <summary>`5 t`, and `1` for a part, by the unit of the reference. A hull is no good of it, and is counted by itself.</summary>
        internal static string Amount(string good, long units) => TacSimTradeWords.Amount(units, TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : null);

        /// <summary>`5 carbon ore, run-of-mine` and, of several, ` + ` between them. `unknown` while nobody has said what it is.</summary>
        internal static string Goods(IReadOnlyList<TacSimWorksGood> goods) => goods == null || goods.Count == 0 ? TacSimFeedWords.Unknown : string.Join(" + ", goods.Select(good => $"{TacSimTradeWords.Count(good.Units)} {good.Label}"));

        /// <summary>
        /// What the hold covers of one run: `hold: 3 runs`, `hold: 3 of 5 t` for less than one run of one good, and `hold: enough of 1 of 3 kinds` for
        /// less than one of several. Null without a hold here, and while nobody has said what a run takes.
        /// </summary>
        /// <param name="inHold">How much of a good is in the hold of the ship at this port, or null for no such ship.</param>
        internal static string HoldCovers(IReadOnlyList<TacSimWorksGood> inputs, Func<string, int?> inHold)
        {
            if (inputs == null || inputs.Count == 0 || inputs.Any(one => one.Units <= 0 || inHold(one.Good) == null)) return null;
            long runs = inputs.Min(one => inHold(one.Good).Value / one.Units);
            if (runs > 0) return $"hold: {runs} {(runs == 1 ? "run" : "runs")}";
            if (inputs.Count > 1) return $"hold: enough of {inputs.Count(one => inHold(one.Good) >= one.Units)} of {inputs.Count} kinds";
            return $"hold: {inHold(inputs[0].Good)} of {Amount(inputs[0].Good, inputs[0].Units)}";
        }

        // ---- The sections -----------------------------------------------------------------------------------------------

        /// <summary>
        /// Where a recipe stands. What the reference does not know stands with the refining, or in the yard that can build it: nothing that the server
        /// lists is left out.
        /// </summary>
        /// <param name="output">The good that it makes.</param>
        internal static TacSimWorksSection SectionOf(string front, bool isHeavy, string output)
        {
            if (front == YardFront) return isHeavy ? TacSimWorksSection.HeavyYard : TacSimWorksSection.LightYard;
            output ??= string.Empty;
            if (output.StartsWith("tacsim.part.core.", StringComparison.Ordinal)) return TacSimWorksSection.Modules;
            if (output.StartsWith("tacsim.part.", StringComparison.Ordinal)) return TacSimWorksSection.Parts;
            return TacSimReference.HasGood(output) && !TacSimReference.At("goods", output, "rounds_per_unit").IsNull ? TacSimWorksSection.Munitions : TacSimWorksSection.Refining;
        }

        internal static bool IsOfRecipes(TacSimWorksSection section) => section >= TacSimWorksSection.Refining && section <= TacSimWorksSection.HeavyYard;
        /// <summary>The front that a section of recipes belongs to, or null.</summary>
        internal static string FrontOf(TacSimWorksSection section) => !IsOfRecipes(section) ? null : section >= TacSimWorksSection.LightYard ? YardFront : WorksFront;

        /// <summary>The name of a recipe, which the feed does not have.</summary>
        internal static string NameOf(string recipe) => ReferenceOf(recipe)?.Label is { Length: > 0 } label ? label : TacSimFeedWords.Capital((recipe ?? string.Empty).Replace('_', ' '));

        private static TacSimReference.Recipe ReferenceOf(string recipe) => string.IsNullOrEmpty(recipe) || !TacSimReference.At("recipes").ContainsKey(recipe) ? null : TacSimReference.RecipeOf(recipe);

        private static string FrontOf(TacSimReference.Recipe recipe) => recipe.Shop == "works" ? WorksFront : recipe.Shop == "yard" || recipe.Shop == "heavy_yard" ? YardFront : null;

        /// <summary>The section of a recipe by the reference alone, for a quest that names one before the port was asked. Null for one that the reference does not know.</summary>
        internal static TacSimWorksSection? SectionOf(string recipe) => ReferenceOf(recipe) is { } known && FrontOf(known) is { } front ? SectionOf(front, known.Shop == "heavy_yard", known.Output) : (TacSimWorksSection?)null;

        /// <summary>The recipes of a section out of the reference, for a port that lacks the front: what they take and make, in the order of their ids, without any price.</summary>
        internal static IReadOnlyList<TacSimWorksRecipe> OfReference(TacSimWorksSection section) => new[] { "works", "yard", "heavy_yard" }.SelectMany(TacSimReference.RecipesOf).Where(recipe => SectionOf(recipe.Id) == section).Select(recipe => new TacSimWorksRecipe
        {
            Id = recipe.Id, Name = NameOf(recipe.Id), Front = FrontOf(recipe), Section = section, WorkUnits = recipe.WorkUnits,
            Inputs = recipe.Inputs.Select(one => new TacSimWorksGood(one.Good, LabelOf(one.Good), one.Qty)).ToList(),
            Outputs = new[] { new TacSimWorksGood(recipe.Output, LabelOf(recipe.Output, recipe.Label), recipe.OutputQty) },
        }).ToList();

        /// <param name="other">For a hull, which is no good of the reference.</param>
        private static string LabelOf(string good, string other = null) => TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "label") : other ?? TacSimFeedWords.Unknown;

        /// <summary>The names of the ports where a section can be ordered. Empty for a section without recipes.</summary>
        internal static List<string> PortsOf(TacSimWorksSection section) =>
            (!(FrontOf(section) is { } front) ? new List<string>() : section == TacSimWorksSection.HeavyYard ? new List<string> { HeavyYardPort } : TacSimReference.PortsWith(front)).ConvertAll(TacSimReference.PortName);

        /// <summary>The same in the words of a sentence: `The heavy yard is at Stickney Yards.` Null for a section without recipes.</summary>
        internal static string WhereIs(TacSimWorksSection section) =>
            FrontOf(section) is { } front ? $"The {(section == TacSimWorksSection.HeavyYard ? "heavy yard" : front)} {(front == WorksFront ? "are" : "is")} at {TacSimChartWords.And(PortsOf(section))}." : null;

        // ---- An order ---------------------------------------------------------------------------------------------------

        internal const string CannotBeRead = "The record of this order cannot be read.";

        /// <summary>
        /// What an order is doing. The words of the server (`phase_text`) stand before this line, whole: this says only what the client adds. A word that
        /// it does not know is no broken record, and nothing is added to it.
        /// </summary>
        /// <param name="passedIcSecs">How much game time has passed since the server sent the row.</param>
        internal static TacSimWorksOrderState StateOf(JsonNode order, double passedIcSecs)
        {
            string phase = order.Str("phase", null), front = order.Str("front") == YardFront ? YardFront : WorksFront;
            if (Is(order, "record_unreadable", true) || string.IsNullOrEmpty(phase)) return new TacSimWorksOrderState(TacSimFeedWords.Unknown, TacSimKitTone.Open, CannotBeRead);
            switch (phase)
            {
                case "booked": return new TacSimWorksOrderState(IsShort(order) ? "needs goods" : "waits", TacSimKitTone.Plain);
                case "supplied": return new TacSimWorksOrderState("waits", TacSimKitTone.Plain);
                case "starting": return new TacSimWorksOrderState("starts", TacSimKitTone.Live);
                case "running": return new TacSimWorksOrderState("runs", TacSimKitTone.Live, LeftOf(order, passedIcSecs));
                case "awaiting_delivery": return new TacSimWorksOrderState("done", TacSimKitTone.Live);
                case "delivered": return new TacSimWorksOrderState("ready", TacSimKitTone.Good, StorageOf(order, passedIcSecs));
                case "canceled":
                case "failed":
                    return new TacSimWorksOrderState(phase, phase == "failed" ? TacSimKitTone.Bad : TacSimKitTone.Plain, IsOpen(order) ? "Ready to collect: the materials that are left." : null);
                case "collected": return new TacSimWorksOrderState("collected", TacSimKitTone.Plain, CommissionOf(order));
                case "seized": return new TacSimWorksOrderState("taken", TacSimKitTone.Bad, $"Its storage was not paid, and the {front} kept the goods.");
                default: return new TacSimWorksOrderState(TacSimFeedWords.Unknown, TacSimKitTone.Open);
            }
        }

        internal static bool IsOpen(JsonNode order) => order["closed"].IsNull;

        /// <summary>Whether goods of its bill are missing still. What nobody can say counts as missing nothing: the words of the server have it.</summary>
        internal static bool IsShort(JsonNode order) => TacSimFeedWords.PlainRows(order["bill"]).Any(line => Number(line, "shortfall") > 0);

        /// <summary>The works does its work by the unit, so this is about, and at its end the order is not done at once.</summary>
        private static string LeftOf(JsonNode order, double passed)
        {
            if (!(Number(order, "total_units") is { } total) || !(Number(order, "progress_units") is { } done)) return null;
            double left = (total - done) * UnitSecs - passed;
            return left > 0d ? $"about {TacSimChartWords.Span(left)} left ({TacSimChartWords.Game(left)})" : "finishing";
        }

        /// <summary>How long its storage is still free, or what it costs now. Null for an order that nobody is charged for.</summary>
        internal static string StorageOf(JsonNode order, double passed)
        {
            if (!(Number(order, "storage_grace_remaining_ic_secs") is { } free)) return null;
            double left = free - passed;
            return left > 0d ? $"storage free for {TacSimChartWords.Span(left)} ({TacSimChartWords.Game(left)})" : StorageCosts(Number(order, "booking_minor") is { } minor ? TacSimKitWords.Credits(minor) : null, order.Str("front") == YardFront ? YardFront : WorksFront);
        }

        /// <summary>`Storage costs 847 cr an hour now (one game day). When the account is empty, the works keeps the goods.` The server charges the booking fee of the order for each day of the game.</summary>
        /// <param name="price">In words, or null while nobody has said it.</param>
        internal static string StorageCosts(string price, string front)
        {
            string span = TacSimChartWords.Span(GameDay);
            return $"Storage costs {price ?? "an unknown fee"} {(span == "1 h 00 min" ? "an hour" : $"every {span}")} now (one game day). When the account is empty, the {front} keeps the goods.";
        }

        /// <summary>The hull that a finished order of the yard made, or nothing for one that made goods.</summary>
        private static string CommissionOf(JsonNode order)
        {
            var hull = order["commission"];
            if (hull.IsNull) return null;
            if (Is(hull, "record_unreadable", true)) return "The record of its hull cannot be read.";
            string mark = Said(hull, "mark");
            if (!Is(hull, "is_done", true)) return $"The yard is laying up {mark}.";
            return hull["hull_id"].IsNull ? $"It made {mark}." : $"It made {mark}: {Said(hull, "hull_name")} ({Said(hull, "hull_id")}).";
        }

        /// <summary>Several reasons as sentences of one line, each once.</summary>
        internal static string Joined(params string[] reasons) => string.Join(" ", reasons.Where(reason => !string.IsNullOrEmpty(reason)).Distinct());

        // ---- What the works says late -------------------------------------------------------------------------------------

        /// <summary>
        /// How the works ends its line on a move that it gave up (`settle` in `port/works.rs`): it has tried several times by then, and says it long after
        /// the press. A test holds it to the source of the server.
        /// </summary>
        internal const string MoveGivenUp = ": the goods could not be moved; nothing moved.";
        private static readonly Regex OrderGivenUp = new Regex($"^Order ([0-9]+){Regex.Escape(MoveGivenUp)}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>The number of the order that such a line is about, or null for any other line.</summary>
        internal static string OrderOfLine(string plain) => OrderGivenUp.Match(plain ?? string.Empty) is { Success: true } found ? found.Groups[1].Value : null;
    }
}
