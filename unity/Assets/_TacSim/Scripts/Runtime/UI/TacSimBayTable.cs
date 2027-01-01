using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>A section of a hull, for a bar.</summary>
    internal readonly struct TacSimBaySection
    {
        internal readonly string Name, Figure, MoreWords, Word;
        internal readonly float? Share, More;
        internal TacSimBaySection(string name, string figure, float? share, float? more, string moreWords, string word) => (Name, Figure, Share, More, MoreWords, Word) = (name, figure, share, more, moreWords, word);
    }

    /// <summary>What the page asks its owner while it makes the rows.</summary>
    internal sealed class TacSimBayAsks
    {
        /// <summary>The jobs that the player ticked, by their selectors. Those that can no longer be ordered are taken out.</summary>
        public List<string> Ticks = new List<string>();
        /// <summary>The player pressed the row of a job.</summary>
        public Action<string> Tick = _ => { };
        /// <summary>Whether the act with this id is on its way, and what the server has against it, or null.</summary>
        public Func<string, bool> IsOut = _ => false;
        public Func<string, string> Refused = _ => null;
        /// <summary>Game seconds since the answer came.</summary>
        public double Passed;
        /// <summary>What every act that goes to the server gets, such as what it waits for.</summary>
        public Action<TacSimAct> Wire = _ => { };
    }

    /// <summary>What the ship bay says of one hull, ready for a page.</summary>
    internal sealed class TacSimBaySheet
    {
        /// <summary>`OWP-ES-01, rig: unarmed, needs repair`, and the quiet line on where the work is done and by what right.</summary>
        public string Condition, Stands;
        /// <summary>The one reason of the server that no work can be ordered now. No row repeats it.</summary>
        public string Held;
        public List<(string Words, bool IsBad)> Warnings = new List<(string, bool)>();
        public List<TacSimBaySection> Sections = new List<TacSimBaySection>();
        /// <summary>In place of the bars, while nobody has said how the sections are.</summary>
        public string NoSections;
        /// <summary>A tick can bring words under the bars: their place is there from the start, so that no row moves under the mouse.</summary>
        public bool CanTickArmor;
        public List<TacSimKitTableRow> Rows = new List<TacSimKitTableRow>();
        /// <summary>The two orders of the foot, or null where there is no work, and what stands beside them.</summary>
        public TacSimAct Order, All;
        public string OneAtATime;
        /// <summary>What the server has against an act of the foot.</summary>
        public string Refused;
    }

    /// <summary>
    /// The rows of the ship bay, out of the whole row of a hull in `bay` of `port.industry`. It knows no window. The server decides what is true, what an
    /// act costs and whether the player may. A field that is not there is unknown, and never zero or "no". Its reasons stand whole, and a reason that
    /// rows after each other share stands once over them.
    /// </summary>
    internal static class TacSimBayTable
    {
        internal const string OrderId = "bay:order", AllId = "bay:all", CancelId = "bay:cancel", BerthId = "bay:berth", ReturnId = "bay:return", ScrapId = "bay:scrap";
        internal const string FitId = "bay:fit:", StripId = "bay:strip:", StowId = "bay:stow:", JobKey = "bay:job:", PartKey = "bay:part:";
        internal const string TickFirst = "Tick the work to order.", NothingToDo = "Nothing needs doing.", TakesFirst = "The next armor work takes from it first.";
        internal const string PaysNothing = "The workshop pays by the whole tonne. It takes this material and pays nothing.";
        internal const string AtRisk = "At your risk: the claim on this ship is open, and a failed claim repays nothing.", NoRight = "You hold no right to have this hull worked on.";
        private const string Unknown = TacSimFeedWords.Unknown, NotSaidHowMuch = "The server did not say how much it is.";

        /// <summary>The work has a tick and two figures. All else has a name, words and its acts.</summary>
        internal static readonly TacSimKitColumn[] WorkColumns =
        {
            new TacSimKitColumn { Least = 26f }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn { Least = 110f, IsRight = true }, new TacSimKitColumn { Least = 150f, IsRight = true }, new TacSimKitColumn(),
        };
        internal static readonly TacSimKitColumn[] PartColumns = { new TacSimKitColumn { Least = 200f }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn() };

        private sealed class Maker
        {
            public JsonNode Row;
            public TacSimBayAsks Asks;
            public TacSimBaySheet Sheet;
            public string Hull;
            public bool IsRig, IsAway, IsOpen, HasPlace;
            public string Kind => IsRig ? "rig" : "ship";
        }

        /// <param name="row">The whole row of a hull.</param>
        internal static TacSimBaySheet Of(JsonNode row, TacSimBayAsks asks)
        {
            var sheet = new TacSimBaySheet();
            var it = new Maker
            {
                Row = row, Asks = asks, Sheet = sheet, Hull = Said(row, "hull_id"), IsRig = IsRig(row), IsAway = row["facility"].Bool("away"), IsOpen = row["last_order"].Str("status") == "open",
                // Without a place nothing can be done, and the sentence on that is enough.
                HasPlace = !IsNullIn(row, "facility"),
            };
            sheet.Condition = ConditionOf(row);
            sheet.Held = Is(row, "can_order", false) ? Words(row, "order_blocked_text") : null;
            sheet.Stands = TacSimWorksWords.Joined(StandsIn(it), RightOf(row));
            if (sheet.Stands.Length == 0) sheet.Stands = null;
            Warn(it);
            Jobs(it, out var work);
            Order(it);
            if (it.IsOpen) UnderWay(it);
            sheet.Rows.AddRange(work);
            Sections(it);
            Parts(it);
            Magazines(it);
            if (!it.IsOpen) UnderWay(it);
            Loose(it);
            Berth(it);
            Scrap(it);
            return sheet;
        }

        internal static bool IsRig(JsonNode row) => row.Str("class") == "rig";

        private static string Words(JsonNode row, string key) => row[key].Kind == JsonKind.String && row.Str(key).Length > 0 ? row.Str(key) : null;
        private static string Credits(long minor) => TacSimKitWords.Credits(minor);
        private static string The(string id) => $"the {TacSimPartLabels.Of(id)}";
        private static string Time(JsonNode row, string key) => Number(row, key) is { } secs ? TacSimChartWords.Flight(secs) : Unknown;
        private static string About(string time) => time == Unknown ? "in a time that nobody has told" : $"about {time}";

        /// <summary>`unjam the cannon, rearm the cannon and armor the hull`.</summary>
        private static string Listed(IReadOnlyList<string> words) => words.Count < 2 ? string.Concat(words) : $"{string.Join(", ", words.Take(words.Count - 1))} and {words[words.Count - 1]}";

        // ---- Over the table ---------------------------------------------------------------------------------------------

        private static string ConditionOf(JsonNode row)
        {
            string name = string.Join(", ", new[] { Said(row, "hull_name", null), Said(row, "class", null), Said(row, "mark", null) }.Where(words => words != null && words != Unknown).Distinct());
            string repair = Is(row, "needs_repair", true) ? "needs repair" : Is(row, "needs_repair", false) ? "needs no repair" : null;
            string condition = Words(row, "condition");
            string says = condition == null && repair == null ? "condition unknown" : string.Join(", ", condition ?? "condition unknown", repair ?? "nobody has told whether it needs repair");
            return $"{(name.Length == 0 ? "This hull" : name)}: {says}";
        }

        private static string StandsIn(Maker it)
        {
            var (row, facility) = (it.Row, it.Row["facility"]);
            if (!row.ContainsKey("facility")) return "Where the work would be done is unknown.";
            if (facility.IsNull)
            {
                string why = Words(row, "facility_blocked_text") ?? "Where the work would be done is not told to you.";
                return why == it.Sheet.Held ? null : why;
            }
            if (it.IsAway) return "In a carrier bay away from port: the crew does the work, no fee, twice the time.";
            string port = Words(row, "port_name"), at = port == null ? null : $" at {port}", shop = Words(facility, "workshop_name") ?? Words(row["berthed"], "workshop_name");
            string rate = Number(facility, "multiplier_permille") is { } permille ? $", labor at {(permille / 1000m).ToString("0.###", CultureInfo.InvariantCulture)} times the base rate" : null;
            if (facility.Str("class") != "workshop") return $"In a {Said(facility, "class")}{at}{rate}.";
            string worked = shop == null ? "worked on in a workshop" : $"worked on in the {shop}";
            return $"{(Is(row, "docked", true) ? "Docked" : "Berthed")}{at}, {worked}{rate}.";
        }

        private static string RightOf(JsonNode row)
        {
            if (!row.ContainsKey("right")) return "What right you hold is unknown.";
            return row["right"].IsNull ? null : $"Your right: {Said(row["right"], "text")}.";
        }

        private static void Warn(Maker it)
        {
            var row = it.Row;
            void Say(string words, bool bad = false) => it.Sheet.Warnings.Add((words, bad));
            if (IsNullIn(row, "right")) Say(NoRight);
            if (row["right"].Str("kind") == "salvor") Say(AtRisk, true);
            if (row["held_for"].IsObject) Say($"The {it.Kind} is held for {Said(row["held_for"], "name")}.");
            // The server says so itself when it refuses the work for it.
            if (Is(row, "under_sale", true) && it.Sheet.Held == null) Say($"The {it.Kind} is up for sale.");
            if (row["scrapped_ic"].IsNumber) Say("Scrapped: a shell that nobody can mend.", true);
            if (Is(row, "settling", true)) Say("The stores of the bay are still settling the last work.");
            if (Is(row, "record_unreadable", true)) Say("The record of the bay cannot be read.", true);
        }

        private static void Sections(Maker it)
        {
            var sheet = it.Sheet;
            var jobs = (ListOf(it.Row["quote"]["jobs"]) ?? new List<JsonNode>()).FindAll(job => KindOf(job) == "armor");
            sheet.CanTickArmor = !it.IsOpen && jobs.Exists(job => Is(job, "can_order", true));
            var rows = ListOf(it.Row["sections"]);
            if (rows == null || rows.Count == 0) sheet.NoSections = "How its sections are is unknown.";
            foreach (var section in rows ?? new List<JsonNode>())
            {
                string id = Said(section, "section");
                long? points = Number(section, "points"), most = Number(section, "points_max");
                float? share = points != null && most > 0 ? points.Value / (float)most.Value : (float?)null, more = null;
                string moreWords = null;
                long back = jobs.Where(job => job["job"].Str("section") == id && it.Asks.Ticks.Contains(Said(job, "selector"))).Sum(job => Number(job, "points") ?? 0);
                if (share != null && back > 0)
                {
                    long then = Math.Min(most.Value, points.Value + back);
                    (more, moreWords) = (then / (float)most.Value, $"with the ticked work {TacSimTradeWords.Count(then)}");
                }
                // A section reads `intact` while its armor is gone, so the points speak and only another word is worth a place.
                string word = Said(section, "condition");
                sheet.Sections.Add(new TacSimBaySection(TacSimPartLabels.Name(id), points == null || most == null ? null : $"{TacSimTradeWords.Count(points.Value)} of {TacSimTradeWords.Count(most.Value)}", share, more, moreWords, word == "intact" ? null : word));
            }
        }

        // ---- The work ---------------------------------------------------------------------------------------------------

        private static string KindOf(JsonNode job) => job["job"].Str("kind");

        /// <summary>What a job is about: its section, its part, its mount or its fault.</summary>
        private static string TargetOf(JsonNode job)
        {
            var on = job["job"];
            return new[] { "section", "component", "mount", "crit" }.Select(key => on.Str(key)).FirstOrDefault(id => !string.IsNullOrEmpty(id));
        }

        private static string RoundsOf(JsonNode job) => Number(job["job"], "rounds") is { } rounds ? $", {TacSimTradeWords.Count(rounds)} {(job["job"].Str("mount") == "decoys" ? "canisters" : "rounds")}" : string.Empty;

        /// <summary>`unjam the cannon`, for a sentence. A kind of work that this client does not know has the words of the server.</summary>
        internal static string DoesOf(JsonNode job)
        {
            string kind = KindOf(job), target = TargetOf(job);
            if (target == null) return Said(job, "text").Replace('_', ' ');
            switch (kind)
            {
                case "armor":
                case "rebuild":
                case "mend":
                case "unjam": return $"{kind} {The(target)}";
                case "crit": return $"mend {The(target)}";
                case "replace": return job["job"]["lot"].Kind == JsonKind.String ? $"fit {The(target)} with a part" : $"replace {The(target)}";
                case "rearm": return $"{(job["job"].ContainsKey("good") && job["job"]["good"].IsNull ? "recharge" : "rearm")} {The(target)}{RoundsOf(job)}";
                case "magazine": return $"rearm {The(target)}{RoundsOf(job)}";
                default: return Said(job, "text").Replace('_', ' ');
            }
        }

        private static TacSimKitCell PriceOf(JsonNode job, bool away)
        {
            // The crew cannot do it, and no workshop has said what it asks.
            if (away && job.Str("needs_facility") == "workshop") return new TacSimKitCell { Words = "only in a workshop", Ink = TacSimKitInk.Quiet };
            string labor = Cost(job, "cost", away);
            bool none = Number(job, "part_minor") == 0 || away && IsNullIn(job, "part_minor");
            string part = none ? null : $"+ {(KindOf(job) == "replace" ? "part" : "rounds")} {Cost(job, "part", false)}";
            return new TacSimKitCell { Words = labor, IsFigure = labor != Unknown && labor != NoFee, Ink = labor == Unknown || labor == NoFee ? TacSimKitInk.Quiet : TacSimKitInk.Plain, Second = part };
        }

        private const string NoFee = "no fee";
        private static string Cost(JsonNode row, string key, bool away) => IsNullIn(row, key + "_minor") && away ? NoFee : Number(row, key + "_minor") is { } minor ? Credits(minor) : Unknown;

        private static bool HasNoPrice(JsonNode job, bool away) =>
            !(away && job.Str("needs_facility") == "workshop") && (Cost(job, "cost", away) == Unknown || !(away && IsNullIn(job, "part_minor")) && Number(job, "part_minor") == null);

        private static TacSimKitCell TimeCell(JsonNode job) => Number(job, "duration_ic_secs") is { } secs
            ? new TacSimKitCell { Words = TacSimChartWords.Span(secs), Unit = $"({TacSimChartWords.Game(secs)})", UnitIsWords = true, IsFigure = true }
            : new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet };

        /// <summary>A row with the act that it is about, before the reasons that several share are taken together.</summary>
        private sealed class Line
        {
            public TacSimKitTableRow Row;
            public string Why;
            public Line(TacSimKitTableRow row, string why = null) => (Row, Why) = (row, why);
        }

        /// <summary>The jobs that are still open to the player: while an order is under way, those on other sections and parts alone.</summary>
        private static List<JsonNode> JobsOf(Maker it)
        {
            var jobs = ListOf(it.Row["quote"]["jobs"]);
            if (jobs == null || !it.IsOpen) return jobs;
            var busy = TacSimFeedWords.PlainRows(it.Row["last_order"]["jobs"]).Select(TargetOf).Where(target => target != null).ToList();
            return jobs.FindAll(job => !busy.Contains(TargetOf(job)));
        }

        private static void Jobs(Maker it, out List<TacSimKitTableRow> rows)
        {
            rows = new List<TacSimKitTableRow>();
            var (row, asks) = (it.Row, it.Asks);
            var jobs = JobsOf(it);
            // What has left the list, and what the bay no longer takes, leaves the order too.
            asks.Ticks.RemoveAll(tick => jobs == null || !jobs.Exists(job => Said(job, "selector") == tick && CanTick(job, it.IsAway)));
            void Say(List<TacSimKitTableRow> into, string key, string words) => into.Add(new TacSimKitTableRow { Key = key, Says = words });
            if (!it.HasPlace || it.IsOpen && (jobs == null || jobs.Count == 0)) return;
            var lines = new List<Line>();
            var after = new List<TacSimKitTableRow>();
            if (jobs == null)
            {
                // The one reason stands over the table, and one who has no right is told so there.
                if (it.Sheet.Held != null || IsNullIn(row, "right")) return;
                Say(after, "bay:no-quote", IsNullIn(row, "quote") ? "What the work costs is not told to you." : "What the work costs is unknown.");
            }
            else if (jobs.Count == 0) Say(after, "bay:nothing", NothingToDo);
            bool isOut = asks.IsOut(OrderId);
            foreach (var job in jobs ?? new List<JsonNode>())
            {
                string selector = Said(job, "selector");
                bool can = CanTick(job, it.IsAway), on = asks.Ticks.Contains(selector);
                lines.Add(new Line(new TacSimKitTableRow
                {
                    Key = JobKey + selector, Tick = on ? isOut ? TacSimTick.Sent : TacSimTick.On : can ? TacSimTick.Off : TacSimTick.Cannot, IsPicked = on, LineFrom = 1,
                    Open = can && !isOut ? () => asks.Tick(selector) : (Action)null,
                    Cells = new[] { null, new TacSimKitCell { Words = TacSimFeedWords.Capital(DoesOf(job)) }, PriceOf(job, it.IsAway), TimeCell(job) },
                }, can ? null : ReasonOf(job, it.IsAway)));
                lines.AddRange(Fits(it, job));
            }
            if (jobs != null && jobs.Count > 0 && !it.IsOpen) Totals(it, after);
            if (lines.Count + after.Count == 0) return;
            rows.Add(new TacSimKitTableRow { Key = "bay:work", Group = it.IsOpen ? "Other work" : "Work, in the order of the workshop" });
            rows.AddRange(Together(lines, it.Sheet.Held, "bay:work", count => $"It holds up the {count} jobs under it."));
            rows.AddRange(after);
        }

        private static bool CanTick(JsonNode job, bool away) => Is(job, "can_order", true) && !HasNoPrice(job, away);
        private static string ReasonOf(JsonNode job, bool away) => !Is(job, "can_order", true) ? PortGateButton.From(job, "can_order").Reason : HasNoPrice(job, away) ? NotSaidHowMuch : null;

        /// <summary>The loose parts in the hold that go into the slot of a `replace`.</summary>
        private static IEnumerable<Line> Fits(Maker it, JsonNode job)
        {
            if (IsNullIn(job, "fits") || it.IsOpen) yield break;
            string key = Said(job, "selector"), part = The(job["job"].Str("component"));
            var rows = ListOf(job["fits"]);
            if (rows == null)
            {
                if (KindOf(job) == "replace") yield return new Line(new TacSimKitTableRow { Key = $"bay:no-fits:{key}", Says = "Which parts in the hold fit it is unknown." });
                yield break;
            }
            string cost = Cost(job, "cost", it.IsAway);
            foreach (var fit in rows)
            {
                string selector = Said(fit, "selector"), condition = Words(fit, "condition") ?? "condition unknown", time = Time(fit, "duration_ic_secs");
                string price = cost == NoFee ? "without a fee" : $"for {cost}";
                var act = Act(it, FitId + selector, "Fit", $"fits {part} from the hold ({condition}) {price}, {About(time)}. The {it.Kind} is held until it is done.", $"+bay/fit {it.Hull}={selector}",
                    Priced(PortGateButton.From(fit, "can_fit"), cost));
                act.Price = cost == NoFee || cost == Unknown ? null : cost;
                // Its own time: away from port the job has a workshop's.
                yield return LineOf(it, act, new TacSimKitTableRow
                {
                    Key = act.Id, LineFrom = 1, Cells = new[] { null, new TacSimKitCell { Words = $"{TacSimPartLabels.Name(job["job"].Str("component"))} from the hold, {condition}" }, null, TimeCell(fit) },
                });
            }
            string cut = TacSimFeedWords.CutLine(job["fits"]);
            if (cut != null) yield return new Line(new TacSimKitTableRow { Key = $"bay:more-fits:{key}", Says = cut });
        }

        private static void Totals(Maker it, List<TacSimKitTableRow> into)
        {
            var quote = it.Row["quote"];
            var all = quote["total"];
            if (!quote.ContainsKey("total")) into.Add(new TacSimKitTableRow { Key = "bay:total", Says = "What all the work costs is unknown." });
            if (!all.IsObject) return;
            string fee = Cost(all, "fee", it.IsAway);
            into.Add(new TacSimKitTableRow
            {
                Key = "bay:total", Cells = new[] { null, new TacSimKitCell { Words = "All the work", IsStrong = true }, new TacSimKitCell { Words = fee, IsFigure = fee != Unknown && fee != NoFee, IsStrong = true }, TimeCell(all) },
            });
            var draws = ListOf(quote["draws"]);
            if (draws == null) into.Add(new TacSimKitTableRow { Key = "bay:draws", Says = "What all the work takes from the hold is unknown." });
            else
            {
                string From(JsonNode draw) => draw.Str("source") == "hold" ? "from the hold" : draw.Str("source") == "stores" ? "from the workshop's stores" : $"from {Said(draw, "source")}";
                var says = draws.ConvertAll(draw => $"It takes {(Number(draw, "units") is { } units ? TacSimTradeWords.Count(units) : Unknown)} of {Said(draw, "good_label")} {From(draw)}.");
                if (quote["bale_after"].IsObject) says.Add($"It leaves {Kilos(quote["bale_after"])} of loose material.");
                if (says.Count > 0) into.Add(new TacSimKitTableRow { Key = "bay:draws", Says = string.Join(" ", says) });
            }
        }

        /// <summary>The two orders of the foot: what is ticked, and all of it.</summary>
        private static void Order(Maker it)
        {
            var (sheet, asks) = (it.Sheet, it.Asks);
            var jobs = ListOf(it.Row["quote"]["jobs"]);
            if (!it.HasPlace || it.IsOpen || jobs == null || jobs.Count == 0) return;
            string held = $"The {it.Kind} is held until it is done.";
            sheet.OneAtATime = $"One order at a time. {held}";
            bool isOut = asks.IsOut(OrderId) || asks.IsOut(AllId);
            var ticked = jobs.FindAll(job => asks.Ticks.Contains(Said(job, "selector")));
            if (ticked.Count == 0) sheet.Order = new TacSimAct { Id = OrderId, Label = "Order", Reason = sheet.Held != null ? null : TickFirst };
            else
            {
                var (_, minor, why) = PriceTogether(ticked, it.IsAway);
                var secs = ticked.ConvertAll(job => Number(job, "duration_ic_secs"));
                string time = secs.Contains(null) ? Unknown : TacSimChartWords.Flight(secs.Sum().Value), fee = minor is { } sum && sum > 0 ? $"for {Credits(sum)}" : "without a fee";
                var open = PortGateButton.From(ticked[0], "can_order");
                sheet.Order = Act(it, OrderId, $"Order {ticked.Count} {(ticked.Count == 1 ? "job" : "jobs")}", $"orders {Listed(ticked.ConvertAll(DoesOf))} {fee}, {About(time)}. {held}",
                    $"+bay/order {it.Hull}={string.Join(",", ticked.Select(job => Said(job, "selector")))}", why == null ? open : open.Off(why));
                sheet.Order.Price = minor is { } price && price > 0 ? Credits(price) : null;
            }
            var all = it.Row["quote"]["total"];
            if (all.IsObject)
            {
                string cost = Cost(all, "fee", it.IsAway);
                sheet.All = Act(it, AllId, "Order all", $"orders all the work {(cost == NoFee ? "without a fee" : $"for {cost}")}, {About(Time(all, "duration_ic_secs"))}. {held}", $"+bay/order {it.Hull}=all", Priced(PortGateButton.From(all, "can_order"), cost));
                sheet.All.Price = cost == NoFee || cost == Unknown ? null : cost;
                // Over the jobs already.
                if (sheet.All.Reason == sheet.Held) sheet.All.Reason = null;
                sheet.All.IsOut = isOut;
            }
            sheet.Order.IsOut = isOut;
            sheet.Refused = asks.Refused(OrderId) ?? asks.Refused(AllId);
        }

        private static void UnderWay(Maker it)
        {
            var order = it.Row["last_order"];
            var rows = it.Sheet.Rows;
            if (!it.Row.ContainsKey("last_order")) rows.Add(new TacSimKitTableRow { Key = "bay:last", Says = "What was ordered last is unknown." });
            if (!order.IsObject) return;
            string seq = Said(order, "seq"), status = Said(order, "status");
            long? fee = Number(order, "fee_minor");
            string price = fee == 0 ? NoFee : fee is { } minor ? Credits(minor) : "fee unknown";
            var does = TacSimFeedWords.PlainRows(order["jobs"]).ConvertAll(DoesOf);
            string place = Words(order, "facility_class") is { } where ? $"In a {where}" : null, state;
            if (status == "open")
            {
                if (Number(order, "paused_remaining_ic_secs") is { } waits) state = $"waits under a field with {Left(waits)}";
                else if (Number(order, "remaining_ic_secs") is { } left) state = left - it.Asks.Passed > 0d ? $"about {Left(left - it.Asks.Passed)}" : "finishing";
                else state = "how long it takes still is unknown";
            }
            else state = status == "canceled" ? $"canceled: {Said(order, "note", "no reason was recorded")}" : status;
            var line = new TacSimKitTableRow
            {
                Key = "bay:last", Set = 1, FromTop = true, Cells = new[]
                {
                    new TacSimKitCell { Words = $"Order {seq}", IsStrong = true, Second = price },
                    new TacSimKitCell { Words = does.Count > 0 ? TacSimFeedWords.Capital(Listed(does)) : "What is done is not told to you.", Second = TacSimFeedWords.Capital(place == null ? state : $"{place}, {state}") },
                },
            };
            rows.Add(new TacSimKitTableRow { Key = "bay:last-order", Group = it.IsOpen ? "Work under way" : "The last order" });
            TacSimAct cancel = null;
            // Without an open order there is nothing to cancel, and the reason would only say so.
            if (it.IsOpen || !order.ContainsKey("status"))
            {
                // Others than the one who booked it may cancel it, and the fee is not theirs.
                string back = fee == 0 ? string.Empty : $" {(fee is { } paid ? $"Its {Credits(paid)} go" : "Its fee, which is unknown, goes")} back to whoever paid {(fee == null ? "it" : "them")}.";
                cancel = Act(it, CancelId, "Cancel", $"cancels order {seq}.{back}", $"+bay/cancel {it.Hull}", PortGateButton.From(it.Row, "can_cancel"));
                (cancel.Kind, cancel.Asks) = (TacSimKitKind.Destructive, "Confirm cancel");
            }
            rows.AddRange(Together(new List<Line> { LineOf(it, cancel, line) }, null, null, null));
        }

        private static string Left(double secs) => $"{TacSimChartWords.Span(secs)} left ({TacSimChartWords.Game(secs)})";

        // ---- The rest ---------------------------------------------------------------------------------------------------

        private static void Parts(Maker it)
        {
            var rows = ListOf(it.Row["components"]);
            if (rows != null && rows.Count == 0) return;
            Group(it, "bay:parts", "Parts");
            if (rows == null)
            {
                it.Sheet.Rows.Add(new TacSimKitTableRow { Key = "bay:no-parts", Says = "Its parts are unknown." });
                return;
            }
            var lines = rows.ConvertAll(part =>
            {
                string id = Said(part, "component"), condition = Words(part, "condition") ?? Unknown;
                bool loads = !IsNullIn(part, "rounds_max");
                string rounds = loads ? $", {Of(part, "rounds", "rounds_max")} rounds" : null;
                string fresh = part["part"].IsObject ? $". A new one costs {Cost(part["part"], "price", false)}" : null;
                TacSimAct strip = null;
                if (it.HasPlace)
                {
                    strip = Act(it, StripId + id, "Take off", $"takes {The(id)} off into the hold.", $"+bay/strip {it.Hull}={id}", PortGateButton.From(part, "can_strip"));
                }
                return LineOf(it, strip, new TacSimKitTableRow
                {
                    Key = PartKey + id, Set = 1, Cells = new[]
                    {
                        new TacSimKitCell { Words = TacSimPartLabels.Name(id), IsStrong = true },
                        new TacSimKitCell { Words = $"{TacSimFeedWords.Capital(condition)}{rounds}", Second = $"On {The(Said(part, "section"))}{fresh}." },
                    },
                });
            });
            it.Sheet.Rows.AddRange(Together(lines, it.Sheet.Held, "bay:parts", count => $"It holds for the {count} parts under it."));
        }

        private static string Of(JsonNode row, string has, string most)
        {
            string One(string key) => Number(row, key) is { } count ? TacSimTradeWords.Count(count) : Unknown;
            return $"{One(has)} of {One(most)}";
        }

        private static void Magazines(Maker it)
        {
            // Null for one who is told nothing of them, and empty for a rig.
            if (IsNullIn(it.Row, "magazines")) return;
            var rows = ListOf(it.Row["magazines"]);
            if (rows != null && rows.Count == 0) return;
            Group(it, "bay:magazines", "Magazines");
            if (rows == null)
            {
                it.Sheet.Rows.Add(new TacSimKitTableRow { Key = "bay:no-magazines", Says = "Its magazines are unknown." });
                return;
            }
            it.Sheet.Rows.AddRange(rows.ConvertAll(magazine =>
            {
                string mount = Said(magazine, "mount");
                return new TacSimKitTableRow
                {
                    Key = $"bay:magazine:{mount}", Set = 1, Cells = new[]
                    {
                        new TacSimKitCell { Words = TacSimPartLabels.Name(mount), IsStrong = true },
                        // Null when no good of the market loads it.
                        new TacSimKitCell { Words = $"{Of(magazine, "rounds", "rounds_max")} {(mount == "decoys" ? "canisters" : "rounds")}", Second = mount == "decoys" || IsNullIn(magazine, "good_label") ? null : $"Loaded with {Said(magazine, "good_label")}." },
                    },
                };
            }));
        }

        private static string Kilos(JsonNode bale)
        {
            string One(string key) => Number(bale, key) is { } kg ? $"{TacSimTradeWords.Count(kg)} kg" : Unknown;
            return $"{One("alloys_kg")} of alloys and {One("fittings_kg")} of fittings";
        }

        private static void Loose(Maker it)
        {
            var (bale, offer) = (it.Row["bale"], it.Row["bale_return"]);
            bool isTold = offer.IsObject && it.HasPlace;
            if (!bale.IsObject)
            {
                // Nothing to sell: the sentence of the server, without a button, unless it is the one over the table.
                string why = isTold ? Words(offer, "return_blocked_text") : null;
                // Nor the one that holds for the whole workshop, which says nothing of any material.
                if (why == null || why == it.Sheet.Held || why == Words(it.Row["scrap"], "scrap_blocked_text")) return;
                Group(it, "bay:loose", "Loose material");
                it.Sheet.Rows.Add(new TacSimKitTableRow { Key = ReturnId, Says = why });
                return;
            }
            TacSimAct sell = null;
            if (isTold)
            {
                string credit = Cost(offer, "credit", false);
                string deed = Number(offer, "credit_minor") == 0 ? $"sells the loose material. {PaysNothing}" : $"sells {Kilos(bale)} for {credit}.";
                sell = Act(it, ReturnId, "Sell the loose material", deed, $"+bay/return {it.Hull}", Priced(PortGateButton.From(offer, "can_return"), credit));
                // Null while the workshop does not take it, and no figure of before stands there then.
                if (sell.IsOn) (sell.Price, sell.IsIncome) = (credit, Number(offer, "credit_minor") > 0);
            }
            Group(it, "bay:loose", "Loose material");
            it.Sheet.Rows.AddRange(Together(new List<Line> { LineOf(it, sell, new TacSimKitTableRow { Key = ReturnId, Set = 1, Cells = new[] { new TacSimKitCell { Words = Kilos(bale), Second = TakesFirst, Span = 2 }, null } }) }, it.Sheet.Held, null, null));
        }

        /// <summary>Out of a bay and back into one. The server would refuse both for a ship, so they stand for a rig alone.</summary>
        private static void Berth(Maker it)
        {
            if (!it.IsRig || !it.HasPlace) return;
            var lines = new List<Line>();
            void Offer(TacSimAct act, string words)
            {
                if (act.Offered) lines.Add(LineOf(it, act, new TacSimKitTableRow { Key = act.Id, Set = 1, Cells = new[] { new TacSimKitCell { Words = words, Span = 2 }, null } }));
            }
            // The line over the table says already that it is berthed.
            if (!it.Row["berthed"].IsObject) Offer(Act(it, BerthId, "Berth", null, $"+bay/berth {it.Hull}", PortGateButton.From(it.Row, "can_berth")), "A workshop takes the rig out of the bay of its carrier.");
            if (!it.Row.ContainsKey("stow_targets")) lines.Add(new Line(new TacSimKitTableRow { Key = "bay:no-stow", Says = "Which carriers can take it is unknown." }));
            foreach (var target in ListOf(it.Row["stow_targets"]) ?? new List<JsonNode>())
            {
                string ship = Said(target, "hull_id"), name = Said(target, "hull_name");
                Offer(Act(it, StowId + ship, $"Stow in {name}", null, $"+bay/stow {it.Hull}={ship}", PortGateButton.From(target, "can_stow")), $"Into the bay of the {name}.");
            }
            if (lines.Count == 0) return;
            Group(it, "bay:place", "Berth");
            it.Sheet.Rows.AddRange(Together(lines, it.Sheet.Held, null, null));
        }

        private static void Scrap(Maker it)
        {
            var offer = it.Row["scrap"];
            // One who is not told of it, or a field that is missing: no button that ends a hull stands there on a guess.
            if (!offer.IsObject || !it.HasPlace) return;
            string credit = Cost(offer, "credit", false);
            var act = Act(it, ScrapId, "Scrap", $"breaks the hull up for good, for {credit}.", $"+bay/scrap {it.Hull}", Priced(PortGateButton.From(offer, "can_scrap"), credit));
            (act.Kind, act.Asks) = (TacSimKitKind.Destructive, "Confirm scrap");
            if (act.IsOn) act.Price = credit;
            if (!act.Offered) return;
            Group(it, "bay:scrap-head", "Scrap");
            it.Sheet.Rows.AddRange(Together(new List<Line> { LineOf(it, act, new TacSimKitTableRow { Key = ScrapId, Set = 1, Cells = new[] { new TacSimKitCell { Words = $"The workshop breaks the {it.Kind} up and pays for it. Nothing brings it back.", Span = 2 }, null } }) }, it.Sheet.Held, null, null));
        }

        // ---- Rows and their reasons -------------------------------------------------------------------------------------

        private static void Group(Maker it, string key, string name) => it.Sheet.Rows.Add(new TacSimKitTableRow { Key = key, Group = name });

        /// <param name="names">What the second press does, or null for an act of one press.</param>
        private static TacSimAct Act(Maker it, string id, string label, string names, string command, PortGateButton gate)
        {
            var act = TacSimAct.From(label, gate, command, names);
            (act.Id, act.GoesOnce) = (id, true);
            it.Asks.Wire(act);
            return act;
        }

        private static Line LineOf(Maker it, TacSimAct act, TacSimKitTableRow row)
        {
            if (act == null || !act.Offered) return new Line(row);
            string refused = it.Asks.Refused(act.Id);
            row.Acts = new[] { act };
            if (refused != null) (row.Under, row.IsRefused) = (refused, true);
            return new Line(row, act.IsOn ? null : act.Reason);
        }

        /// <summary>
        /// The rows with their reasons: one that stands over the table already is not said again, and one that several rows after each other share, letter
        /// for letter, stands once over them, with how many they are.
        /// </summary>
        private static IEnumerable<TacSimKitTableRow> Together(List<Line> lines, string said, string key, Func<int, string> holds)
        {
            for (int i = 0; i < lines.Count;)
            {
                string why = lines[i].Why;
                int to = i + 1;
                while (why != null && to < lines.Count && lines[to].Why == why) to++;
                bool once = why != null && why != said && holds != null && to - i > 1;
                if (once)
                {
                    // The words of the server, and how many rows they are about on a line of its own.
                    yield return new TacSimKitTableRow { Key = $"{key}:why:{lines[i].Row.Key}", Says = $"{why}\n{holds(to - i)}" };
                }
                for (; i < to; i++)
                {
                    var row = lines[i].Row;
                    bool isSaid = once || why == said;
                    if (row.Acts == null) row.Under ??= isSaid ? null : why;
                    else if (isSaid && why != null) row.Acts[0].Reason = null;
                    yield return row;
                }
            }
        }
    }
}
