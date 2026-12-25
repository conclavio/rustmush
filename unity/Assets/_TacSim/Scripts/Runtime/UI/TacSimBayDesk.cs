using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>What a press does on the bay desk.</summary>
    internal sealed class TacSimBayAct
    {
        /// <summary>The words of the button at rest.</summary>
        public string Label;
        /// <summary>What it does and what it costs, for the second press. Plain text.</summary>
        public string Names;
        public string Command;
        /// <summary>Spending and ending acts ask again (Q-53-7). Taking her out of a bay and putting her back do not.</summary>
        public bool Twice;
        public PortGateButton Gate;
    }

    internal sealed class TacSimBayLine
    {
        /// <summary>Plain text.</summary>
        public string Text;
        /// <summary>Something is wrong here, or missing.</summary>
        public bool Warn;
        public TacSimBayAct Act;
        /// <summary>The `selector` of a job that can go into an order with others, or null.</summary>
        public string Pick;
    }

    internal sealed class TacSimBayGroup
    {
        public string Title;
        public List<TacSimBayLine> Lines = new List<TacSimBayLine>();
    }

    /// <summary>What the cash pays for, for the repair budget of the profit advisor.</summary>
    internal sealed class TacSimRepairBudget
    {
        /// <summary>`ok` when it pays for all, `warn` for some or none, `neutral` when there is nothing to pay for.</summary>
        public string Tone = "warn";
        public string Label = string.Empty;
        public string Note = string.Empty;
        public TacSimBayAct Order;
    }

    /// <summary>What the planner cards read of a hull in the bay. Null in a field stands for "not known".</summary>
    public sealed class TacSimBayFacts
    {
        public bool? NeedsRepair;
        public bool? ShortOfRounds;
        public bool? HasOpenOrder;
        /// <summary>Her whole row.</summary>
        internal JsonNode Row = JsonNode.Null;
        internal List<JsonNode> Jobs = new List<JsonNode>();
        /// <summary>The labor of the quote: parts and rounds cost the same at every port. Null when nothing is quoted.</summary>
        public long? LaborMinor;
        /// <summary>What all her work takes from the hold, by good.</summary>
        internal List<(string Good, int Units)> FromHold = new List<(string Good, int Units)>();
    }

    /// <summary>
    /// The bay desk (doc 53 unit CL.35): what `bay` of `port.industry` says of one hull, and what the player may have done to
    /// her, as `docs/interface/08-panel-feeds.md` describes it. The twins are `bayDesk.ts` on the web and `bay.rs` of the
    /// terminal. All three make the same rows with the same words, and `web/src/lib/fixtures/bay_desk_words.json` holds them
    /// to that. The server decides what is true, what an act costs and whether the player may; a field that is not there
    /// reads as "unknown", never as zero or "no". Every text here is plain: escape it for a rich text label.
    /// </summary>
    internal static class TacSimBayDesk
    {
        public const string Feed = "port.industry";
        public const string Section = "bay";
        private const string Unknown = TacSimFeedWords.Unknown;
        private const string NotSaidHowMuch = "The server did not say how much it is.";
        private const string AtRisk = "At your risk: the claim on her is open, and a failed claim repays nothing.";

        /// <summary>The parameters that ask for the whole row of one hull. The list has it only for its first.</summary>
        public static JsonNode OfHull(string hullId)
        {
            var asks = JsonNode.NewObject();
            asks["hull_id"] = JsonNode.FromString(hullId);
            return asks;
        }

        // ---- Words --------------------------------------------------------------------------------------

        public static string Said(JsonNode row, string key, string none = "")
        {
            if (!row.ContainsKey(key)) return Unknown;
            var value = row[key];
            if (value.IsNull) return none;
            if (value.Kind != JsonKind.String && !value.IsNumber) return Unknown;
            string text = value.AsString(Unknown);
            return text.Length == 0 ? none : text;
        }

        internal static bool Is(JsonNode row, string key, bool wanted) => row[key].Kind == JsonKind.Bool && row.Bool(key) == wanted;
        internal static bool IsNullIn(JsonNode row, string key) => row.ContainsKey(key) && row[key].IsNull;
        internal static long? Number(JsonNode row, string key) => row[key].IsNumber ? row.Long(key) : (long?)null;
        internal static List<JsonNode> ListOf(JsonNode list) => list.IsArray ? list.AsArray() : list["rows"].AsArray();

        internal static TacSimBayLine Line(string text, bool warn = false, TacSimBayAct act = null, string pick = null) =>
            new TacSimBayLine { Text = text, Warn = warn, Act = act != null && act.Gate.Offered ? act : null, Pick = pick };

        internal static TacSimBayAct Act(string label, string names, string command, PortGateButton gate, bool twice = true) =>
            new TacSimBayAct { Label = label, Names = names, Command = command, Gate = gate, Twice = twice };

        /// <summary>`4h00`, as `+bay` prints a time of the IC clock.</summary>
        public static string Hours(long? secs)
        {
            if (secs == null) return Unknown;
            long minutes = Math.Max(0, secs.Value) / 60;
            return $"{minutes / 60}h{minutes % 60:00}";
        }

        /// <summary>`1 IC day`, `12 IC days`: a number of whole units of the IC clock.</summary>
        internal static string IcTime(long? count, string unit) => count == null ? $"unknown IC {unit}s" : $"{count} IC {unit}{(count == 1 ? string.Empty : "s")}";

        private static string Kilos(JsonNode bale) => $"{Said(bale, "alloys_kg")} kg of alloys and {Said(bale, "fittings_kg")} kg of fittings";

        private static bool IsAway(JsonNode row) => row["facility"].Bool("away");

        /// <summary>An amount in words. Away from port nobody is paid, and there the server sends null.</summary>
        internal static string Price(JsonNode row, string key, bool away = false) =>
            IsNullIn(row, key + "_minor") && away ? "no fee" : row[key + "_minor"].IsNumber ? Said(row, key + "_text") : Unknown;

        /// <summary>An open gate for an act without a price shuts: the player would pay what they did not see.</summary>
        internal static PortGateButton Priced(PortGateButton gate, string cost) =>
            !gate.Interactable || cost != Unknown ? gate : gate.Off(NotSaidHowMuch);

        /// <summary>What an act does, with its figures. An act that is off has none: its reason stands in their place.</summary>
        internal static string Deed(string does, string figures, PortGateButton gate) => gate.Interactable ? does + figures : does;

        // ---- The desk -----------------------------------------------------------------------------------

        /// <summary>The desk of <paramref name="row"/>, which is the whole row of a hull.</summary>
        public static List<TacSimBayGroup> Of(JsonNode row) =>
            new List<TacSimBayGroup> { State(row), LastOrder(row), Work(row), Sections(row), Parts(row), Magazines(row), Place(row) }
                .FindAll(group => group.Lines.Count > 0);

        /// <summary>`Salt Moth (#3)`</summary>
        public static string Title(JsonNode row) => $"{Said(row, "hull_name")} ({Said(row, "hull_id")})";

        /// <summary>Her condition, as every row of the list has it. The condition alone does not tell of a jam or lost armor.</summary>
        public static string Condition(JsonNode row)
        {
            string repair = Is(row, "needs_repair", true) ? "needs repair"
                : Is(row, "needs_repair", false) ? "needs no repair" : "whether she needs repair is unknown";
            return $"{Said(row, "condition", Unknown)}, {repair}";
        }

        private static TacSimBayGroup State(JsonNode row)
        {
            var lines = new List<TacSimBayLine> { Line($"Condition: {Condition(row)}.", !Is(row, "needs_repair", false)) };
            var facility = row["facility"];
            if (!row.ContainsKey("facility")) lines.Add(Line("Where she would be worked on is unknown."));
            else if (facility.IsNull) lines.Add(Line(Said(row, "facility_blocked_text", "Where she would be worked on is not told to you.")));
            else
            {
                string rate = facility["multiplier_permille"].IsNumber
                    ? $", where labor is at {(facility.Long("multiplier_permille") / 1000m).ToString("0.###", CultureInfo.InvariantCulture)} times the base rate"
                    : string.Empty;
                lines.Add(Line($"She stands in a {Said(facility, "class")}{(IsAway(row) ? " away from port, where her crew does the work for no fee" : rate)}."));
            }
            if (row["berthed"].IsObject) lines.Add(Line($"Berthed in {Said(row["berthed"], "workshop_name")}."));
            if (!row.ContainsKey("right")) lines.Add(Line("Your right over her is unknown."));
            else if (row["right"].IsNull) lines.Add(Line("You hold no right to have this hull worked on."));
            else lines.Add(Line($"Your right: {Said(row["right"], "text")}."));
            if (row["right"].Str("kind") == "salvor") lines.Add(Line(AtRisk, true));
            if (row["held_for"].IsObject) lines.Add(Line($"She is held for {Said(row["held_for"], "name")}."));
            if (Is(row, "under_sale", true)) lines.Add(Line("She is up for sale."));
            if (row["scrapped_ic"].IsNumber) lines.Add(Line("Scrapped: an irrecoverable shell.", true));
            if (Is(row, "settling", true)) lines.Add(Line("The bay's stores are still settling her last work."));
            if (Is(row, "record_unreadable", true)) lines.Add(Line("Her bay record cannot be read.", true));
            if (row["bale"].IsObject) lines.Add(Line($"Her bale: {Kilos(row["bale"])}."));
            return new TacSimBayGroup { Title = "Her state", Lines = lines };
        }

        private static TacSimBayGroup LastOrder(JsonNode row)
        {
            var group = new TacSimBayGroup { Title = "Her last order" };
            if (!row.ContainsKey("last_order")) group.Lines.Add(Line("Her last order is unknown."));
            var order = row["last_order"];
            if (!order.IsObject) return group;
            string seq = Said(order, "seq");
            string status = order.Str("status");
            string words = status == "open"
                ? order["paused_remaining_ic_secs"].IsNumber
                    ? $"waiting under a field with {Hours(order.Long("paused_remaining_ic_secs"))} left"
                    : $"open, done in {Hours(Number(order, "remaining_ic_secs"))} IC time"
                : status == "canceled" ? $"canceled ({Said(order, "note", "no reason recorded")})" : Said(order, "status");
            // An order away from port files no fee.
            string fee = Number(order, "fee_minor") == 0 ? "no fee" : Price(order, "fee", false);
            var does = (order["jobs"].AsArray() ?? new List<JsonNode>()).ConvertAll(job => Said(job, "text"));
            string text = $"Order {seq} in a {Said(order, "facility_class")} for {fee}: {words}.{(does.Count > 0 ? $" The work: {string.Join(", ", does)}." : string.Empty)}";
            // Without an open order there is nothing to cancel, and the reason would only say so.
            TacSimBayAct cancel = null;
            if (status == "open" || !order.ContainsKey("status"))
            {
                var gate = PortGateButton.From(row, "can_cancel");
                // Others than the one who booked it may cancel it, and the fee is not theirs.
                string back = fee == "no fee" ? string.Empty : $"; its fee, {(fee == Unknown ? "which is unknown" : fee)}, goes back to whoever paid it";
                cancel = Act("Cancel", Deed($"Cancel order {seq}", back, gate), $"+bay/cancel {Said(row, "hull_id")}", gate);
            }
            group.Lines.Add(Line(text, false, cancel));
            return group;
        }

        /// <summary>What a job costs: its labor, and beside it the part or the rounds from the workshop's stores.</summary>
        private static string JobPrice(JsonNode job, bool away)
        {
            // Her crew cannot do it, and no workshop has said what it asks.
            if (away && job.Str("needs_facility") == "workshop") return "only in a workshop";
            string labor = Price(job, "cost", away);
            if (Number(job, "part_minor") == 0 || (away && IsNullIn(job, "part_minor"))) return labor;
            string part = Price(job, "part", false);
            return labor == Unknown || part == Unknown ? Unknown : $"{labor} and {part} for {(KindOf(job) == "replace" ? "the part" : "the rounds")}";
        }

        private static string KindOf(JsonNode job) => job["job"].Str("kind");
        private static string TimeOf(JsonNode job) => Hours(Number(job, "duration_ic_secs"));

        private static TacSimBayGroup Work(JsonNode row)
        {
            var group = new TacSimBayGroup { Title = "Work" };
            var lines = group.Lines;
            string hull = Said(row, "hull_id");
            bool away = IsAway(row);
            var quote = row["quote"];
            var jobs = ListOf(quote["jobs"]);
            if (IsNullIn(row, "quote")) lines.Add(Line(Said(row, "order_blocked_text", "What her work costs is not told to you.")));
            else if (jobs == null) lines.Add(Line("What her work costs is unknown."));
            else if (jobs.Count == 0) lines.Add(Line("Nothing needs doing."));
            if (jobs == null || jobs.Count == 0) return group;
            foreach (var job in jobs)
            {
                string selector = Said(job, "selector");
                // No price of the rounds means that there are too few of them, and then the gate says so.
                string cost = JobPrice(job, away);
                var gate = Priced(PortGateButton.From(job, "can_order"), cost);
                string names = Deed($"Order {Said(job, "text")}", $" for {cost}, in {TimeOf(job)} IC time", gate);
                lines.Add(Line($"{Said(job, "text")}: {cost}, {TimeOf(job)}", true, Act("Order", names, $"+bay/order {hull}={selector}", gate), gate.Interactable ? selector : null));
                lines.AddRange(Fits(job, hull, away));
            }
            if (!quote.ContainsKey("total")) lines.Add(Line("What all the work costs is unknown."));
            var all = quote["total"];
            if (!all.IsObject) return group;
            string fee = Price(all, "fee", away);
            var can = Priced(PortGateButton.From(all, "can_order"), fee);
            string does = Deed("Order all the work", $" for {fee}, in {TimeOf(all)} IC time", can);
            lines.Add(Line($"All the work: {fee}, {TimeOf(all)}", false, Act("Order all", does, $"+bay/order {hull}=all", can)));
            var draws = ListOf(quote["draws"]);
            if (draws == null) lines.Add(Line("What all the work takes from the hold is unknown."));
            foreach (var draw in draws ?? new List<JsonNode>())
            {
                string source = draw.Str("source");
                string from = source == "hold" ? "the hold" : source == "stores" ? "the workshop's stores" : Said(draw, "source");
                lines.Add(Line($"It takes {Said(draw, "units")} of {Said(draw, "good_label")} from {from}."));
            }
            if (quote["bale_after"].IsObject) lines.Add(Line($"Her bale after it: {Kilos(quote["bale_after"])}."));
            if (quote["berth_cost_minor"].IsNumber) lines.Add(Line($"The berth itself costs the workshop {Said(quote, "berth_cost_text")}."));
            return group;
        }

        /// <summary>The loose parts in the hold that go into the slot of a `replace`.</summary>
        private static List<TacSimBayLine> Fits(JsonNode job, string hull, bool away)
        {
            var lines = new List<TacSimBayLine>();
            if (IsNullIn(job, "fits")) return lines;
            var rows = ListOf(job["fits"]);
            if (rows == null)
            {
                if (KindOf(job) == "replace") lines.Add(Line("Which parts in the hold fit it is unknown."));
                return lines;
            }
            string cost = Price(job, "cost", away);
            foreach (var fit in rows)
            {
                string selector = Said(fit, "selector");
                var gate = Priced(PortGateButton.From(fit, "can_fit"), cost);
                // Its own time: away from port the job has a workshop's.
                string names = Deed($"Fit {selector} from the hold", $" for {cost}, in {TimeOf(fit)} IC time", gate);
                lines.Add(Line($"From the hold: {selector}, {Said(fit, "condition", Unknown)}", false, Act("Fit", names, $"+bay/fit {hull}={selector}", gate)));
            }
            string cut = TacSimFeedWords.CutLine(job["fits"]);
            if (cut != null) lines.Add(Line(cut));
            return lines;
        }

        /// <summary>Whether it holds as much as it can. What is not known is not full.</summary>
        private static bool IsFull(JsonNode row, string has, string most) =>
            row[has].IsNumber && row[most].IsNumber && row.Long(has) >= row.Long(most);

        private static TacSimBayGroup Sections(JsonNode row)
        {
            var lines = ListOf(row["sections"])?.ConvertAll(section => Line(
                $"{Said(section, "section")}: {Said(section, "condition")}, {Said(section, "points")}/{Said(section, "points_max")} points",
                !IsFull(section, "points", "points_max")));
            return new TacSimBayGroup { Title = "Sections", Lines = lines ?? new List<TacSimBayLine> { Line("Her sections are unknown.") } };
        }

        private static TacSimBayGroup Parts(JsonNode row)
        {
            var lines = ListOf(row["components"])?.ConvertAll(part =>
            {
                string name = Said(part, "component");
                bool loads = !IsNullIn(part, "rounds_max");
                string loaded = loads ? $", {Said(part, "rounds")}/{Said(part, "rounds_max")} rounds" : string.Empty;
                string fresh = part["part"].IsObject ? $". A new one is {Said(part["part"], "good_label")}, {Said(part["part"], "price_text")}" : string.Empty;
                var strip = Act("Strip", $"Take {name} off her into the hold", $"+bay/strip {Said(row, "hull_id")}={name}", PortGateButton.From(part, "can_strip"));
                return Line($"{name} on {Said(part, "section")}: {Said(part, "condition", Unknown)}{loaded}{fresh}",
                    part.Str("condition") != "intact" || (loads && !IsFull(part, "rounds", "rounds_max")), strip);
            });
            return new TacSimBayGroup { Title = "Parts", Lines = lines ?? new List<TacSimBayLine> { Line("Her parts are unknown.") } };
        }

        private static TacSimBayGroup Magazines(JsonNode row)
        {
            var group = new TacSimBayGroup { Title = "Magazines" };
            // Null for one who is told nothing of them.
            if (IsNullIn(row, "magazines")) return group;
            group.Lines = ListOf(row["magazines"])?.ConvertAll(magazine => Line(
                $"{Said(magazine, "mount")}: {Said(magazine, "rounds")}/{Said(magazine, "rounds_max")} " +
                // Null when no good of the market loads it.
                (IsNullIn(magazine, "good_label") ? "rounds" : $"rounds, loaded with {Said(magazine, "good_label")}"),
                !IsFull(magazine, "rounds", "rounds_max"))) ?? new List<TacSimBayLine> { Line("Her magazines are unknown.") };
            return group;
        }

        /// <summary>Taking her out of a bay and putting her back, and what the workshop buys.</summary>
        private static TacSimBayGroup Place(JsonNode row)
        {
            var group = new TacSimBayGroup { Title = "Berth and scrap" };
            string hull = Said(row, "hull_id");
            void Offer(string text, TacSimBayAct does)
            {
                if (does.Gate.Offered) group.Lines.Add(Line(text, false, does));
            }
            Offer("Her berth: a workshop takes her out of her carrier's bay",
                Act("Berth", "Berth her in the workshop", $"+bay/berth {hull}", PortGateButton.From(row, "can_berth"), false));
            if (!row.ContainsKey("stow_targets")) group.Lines.Add(Line("Which carriers can take her is unknown."));
            foreach (var target in ListOf(row["stow_targets"]) ?? new List<JsonNode>())
            {
                string carrier = Title(target);
                Offer($"A carrier for her: {carrier}",
                    Act("Stow", $"Stow her in {carrier}", $"+bay/stow {hull}={Said(target, "hull_id")}", PortGateButton.From(target, "can_stow"), false));
            }
            void Sale(string key, string gate, string label, string what, string does, string command)
            {
                // One who is not told of it.
                if (IsNullIn(row, key)) return;
                var offer = row[key].IsObject ? row[key] : JsonNode.NewObject();
                string credit = Price(offer, "credit", false);
                var can = Priced(PortGateButton.From(offer, gate), credit);
                // It is null while the workshop does not take her.
                string pays = IsNullIn(offer, "credit_minor") ? "nothing now" : credit;
                Offer($"{what}: the workshop pays {pays}", Act(label, Deed(does, $", and get {credit}", can), command, can));
            }
            Sale("bale_return", "can_return", "Return", "Her bale", "Sell what is left of her bale", $"+bay/return {hull}");
            Sale("scrap", "can_scrap", "Scrap", "Her hull", "Break her up for good", $"+bay/scrap {hull}");
            return group;
        }

        // ---- Several jobs in one order ------------------------------------------------------------------

        /// <summary>
        /// One order for the jobs that the player picked, or null for none. <paramref name="picks"/> keeps those that are still in
        /// the quote. The feed prices each job as if it had the whole hold to itself, so their sum is the price only while no two
        /// of them load the same good.
        /// </summary>
        public static TacSimBayAct OrderPicked(JsonNode row, List<string> picks)
        {
            bool away = IsAway(row);
            var jobs = (ListOf(row["quote"]["jobs"]) ?? new List<JsonNode>()).FindAll(job => Is(job, "can_order", true) && picks.Contains(Said(job, "selector")));
            picks.Clear();
            picks.AddRange(jobs.Select(job => Said(job, "selector")));
            if (jobs.Count == 0) return null;
            var (price, _, why) = PriceTogether(jobs, away);
            var secs = jobs.ConvertAll(job => Number(job, "duration_ic_secs"));
            string time = Hours(secs.Contains(null) ? null : secs.Sum());
            var open = PortGateButton.From(jobs[0], "can_order");
            var gate = why == null ? open : open.Off(why);
            string names = Deed($"Order {string.Join(", ", jobs.Select(job => Said(job, "text")))}", $" for {price}, in {time} IC time", gate);
            return Act($"Order the picked ({jobs.Count})", names, $"+bay/order {Said(row, "hull_id")}={string.Join(",", picks)}", gate);
        }

        /// <summary>What several jobs cost in one order, or why that is unknown.</summary>
        public static (string Price, long? Minor, string Why) PriceTogether(IReadOnlyList<JsonNode> jobs, bool away)
        {
            // Only the rounds of a ship's magazines are for sale here. A rig's come from the hold, and have no price.
            var loaded = jobs.Where(job => KindOf(job) == "magazine").Select(job => job["job"].Str("good")).Where(good => good != null).ToList();
            if (loaded.Distinct().Count() < loaded.Count)
                return (Unknown, null, "What these cost together is unknown, because two of them load the same rounds. Order one of them alone, or all the work.");
            if (jobs.Count(job => KindOf(job) == "replace") > 1)
                return (Unknown, null, "The workshop fits one part from its stores an order. Order the others after it.");
            if (away && jobs.All(job => JobPrice(job, away) == "no fee")) return ("no fee", 0, null);
            long sum = 0;
            foreach (var job in jobs)
            {
                if (!job["cost_minor"].IsNumber || !job["part_minor"].IsNumber) return (Unknown, null, NotSaidHowMuch);
                sum += job.Long("cost_minor") + job.Long("part_minor");
            }
            return (TacSimEconomyParsers.FormatMinorCreditsCompact(sum), sum, null);
        }

        // ---- For the cards of the profit advisor --------------------------------------------------------

        /// <summary>The cheapest jobs first, as many as <paramref name="cashMinor"/> pays for in one order. Null while no balance was read.</summary>
        public static TacSimRepairBudget Budget(TacSimBayFacts bay, long? cashMinor)
        {
            TacSimRepairBudget None(string label, string note, string tone = "warn") => new TacSimRepairBudget { Label = label, Note = note, Tone = tone };
            if (bay == null || (!IsNullIn(bay.Row, "quote") && ListOf(bay.Row["quote"]["jobs"]) == null)) return None("Work Unknown", "What her work costs is unknown.", "neutral");
            if (bay.Jobs.Count == 0) return None("No Quoted Repairs", "The bay quotes no work on her.", "neutral");
            if (cashMinor == null) return None("Balance Unknown", "Your balance was not read, so what it pays for is unknown.");
            bool away = IsAway(bay.Row);
            long PriceOf(IReadOnlyList<JsonNode> jobs) => PriceTogether(jobs, away).Minor ?? long.MaxValue;
            var open = bay.Jobs.Where(job => Is(job, "can_order", true)).OrderBy(job => PriceOf(new[] { job })).ToList();
            if (open.Count == 0) return None("Nothing To Order", "The bay takes none of her jobs now. The bay desk says why.");
            var picked = new List<JsonNode>();
            foreach (var job in open)
            {
                picked.Add(job);
                if (PriceOf(picked) > cashMinor.Value) picked.RemoveAt(picked.Count - 1);
            }
            if (picked.Count == 0)
            {
                var (cheapest, _, why) = PriceTogether(new[] { open[0] }, away);
                return None("Short of Cash", why ?? $"Your balance does not pay for the cheapest job, {cheapest}.");
            }
            bool all = picked.Count == bay.Jobs.Count;
            return new TacSimRepairBudget
            {
                Tone = all ? "ok" : "warn",
                Label = all ? $"All {picked.Count} Funded" : $"Fund {picked.Count}/{bay.Jobs.Count} Now",
                Note = $"{picked.Count} of the {bay.Jobs.Count} jobs of {Title(bay.Row)} go into one order for {PriceTogether(picked, away).Price}, the cheapest first.",
                Order = OrderPicked(bay.Row, picked.ConvertAll(job => Said(job, "selector")))
            };
        }

        public static TacSimBayFacts FactsOf(JsonNode row)
        {
            if (row == null || !row.IsObject) return null;
            var jobs = ListOf(row["quote"]["jobs"]) ?? new List<JsonNode>();
            var labor = jobs.ConvertAll(job => Number(job, "cost_minor"));
            return new TacSimBayFacts
            {
                NeedsRepair = row["needs_repair"].Kind == JsonKind.Bool ? row.Bool("needs_repair") : (bool?)null,
                ShortOfRounds = IsShortOfRounds(row),
                HasOpenOrder = row.ContainsKey("last_order") ? row["last_order"].Str("status") == "open" : (bool?)null,
                Row = row,
                Jobs = jobs,
                LaborMinor = row["quote"].IsObject && !labor.Contains(null) ? labor.Sum() : null,
                FromHold = (ListOf(row["quote"]["draws"]) ?? new List<JsonNode>())
                    .Where(draw => draw.Str("source") == "hold" && draw["good"].Kind == JsonKind.String && draw["units"].IsNumber)
                    .Select(draw => (draw.Str("good"), draw.Int("units"))).ToList()
            };
        }

        private static bool? IsShortOfRounds(JsonNode row)
        {
            var parts = ListOf(row["components"]);
            var loads = ListOf(row["magazines"]);
            bool isShort = (parts ?? new List<JsonNode>()).Concat(loads ?? new List<JsonNode>())
                .Any(mount => mount["rounds"].IsNumber && mount["rounds_max"].IsNumber && mount.Long("rounds") < mount.Long("rounds_max"));
            return isShort ? true : parts == null || loads == null ? (bool?)null : false;
        }
    }
}
