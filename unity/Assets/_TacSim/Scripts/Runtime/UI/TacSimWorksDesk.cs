using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>What the supply card reads of an open order.</summary>
    public sealed class TacSimOrderFacts
    {
        public string OrderId = string.Empty;
        public string Recipe = string.Empty;
        /// <summary>What its bill still lacks.</summary>
        public List<(string Good, int Units)> Shortfalls = new List<(string Good, int Units)>();
    }

    /// <summary>
    /// The works and the yard (doc 53 unit CL.36): what `facilities`, `orders` and `recipes` of `port.industry` say, and what
    /// the player may do there, as `docs/interface/08-panel-feeds.md` describes it. The twins are `worksDesk.ts` on the web and
    /// `works.rs` of the terminal. All three make the same rows with the same words, and
    /// `web/src/lib/fixtures/works_desk_words.json` holds them to that. The rules are those of <see cref="TacSimBayDesk"/>.
    /// </summary>
    internal static class TacSimWorksDesk
    {
        private const string Unknown = TacSimFeedWords.Unknown;
        public const string Finished = "Finished orders";
        private const string Yours = "Your orders";
        /// <summary>The most finished orders that the desk shows.</summary>
        private const int FinishedShown = 8;
        private static readonly string[] Fronts = { "works", "yard" };

        /// <summary>An order is closed by the time that the yard hands its hull over.</summary>
        public static JsonNode EveryOrder()
        {
            var asks = JsonNode.NewObject();
            asks["include_closed"] = JsonNode.FromBool(true);
            return asks;
        }

        /// <summary>The one recipe with what so many runs of it take.</summary>
        public static JsonNode OfRecipe(string recipe, int quantity)
        {
            var asks = JsonNode.NewObject();
            asks["recipe"] = JsonNode.FromString(recipe);
            asks["quantity"] = JsonNode.FromLong(quantity);
            return asks;
        }

        private static string FrontOf(JsonNode row) => row.Str("front") == "yard" ? "yard" : "works";

        /// <summary>`5 of structural alloy stock, 1 of carbon ore`</summary>
        private static string Goods(IEnumerable<JsonNode> rows, string units) =>
            rows == null ? Unknown : string.Join(", ", rows.Select(row => $"{Said(row, units)} of {Said(row, "good_label")}"));

        private static TacSimBayGroup Group(string title, params TacSimBayLine[] lines) => new TacSimBayGroup { Title = title, Lines = lines.ToList() };

        // ---- The fronts ---------------------------------------------------------------------------------

        /// <summary>The works and the yard of the port, and how many orders the player may have. <paramref name="frame"/> is the whole answer.</summary>
        public static TacSimBayGroup FrontsOf(JsonNode facilities, JsonNode frame)
        {
            var group = Group("The works and the yard");
            foreach (string front in Fronts)
            {
                if (IsNullIn(facilities, front)) continue;
                if (!facilities.ContainsKey(front))
                {
                    group.Lines.Add(Line($"Whether there is a {front} here is unknown."));
                    continue;
                }
                var row = facilities[front];
                string kind = Is(row, "is_heavy_yard", true) ? ", a heavy yard" : string.Empty;
                string slots = $"{Said(row, "free_slots", Unknown)} of {Said(row, "max_slots")} slots free";
                group.Lines.Add(Line($"The {front}: {Said(row, "name")}{kind}, {slots}, booking fee {Price(row, "booking_fee")}."));
                string reason = PortGateButton.From(row, "may_order").Reason;
                if (reason != null) group.Lines.Add(Line(reason, true));
            }
            if (group.Lines.Count == 0) group.Lines.Add(Line("There is no works and no yard here."));
            group.Lines.Add(Line($"Your open orders: {Said(frame, "open_contract_count", Unknown)} of the {Said(frame, "max_open_contracts")} that you may have."));
            return group;
        }

        // ---- The player's orders ------------------------------------------------------------------------

        private static bool IsOpen(JsonNode order) => order["closed"].IsNull;

        /// <summary>`Order 169: fittings x1 at the works`</summary>
        private static string TitleOf(JsonNode order) =>
            $"Order {Said(order, "id")}: {Said(order, "recipe")} x{Said(order, "quantity")} at the {Said(order, "front")}";

        /// <summary>The orders of the player and of the organizations that they act for: one group for each open one.</summary>
        public static List<TacSimBayGroup> OrdersOf(JsonNode orders)
        {
            var rows = ListOf(orders);
            if (rows == null) return new List<TacSimBayGroup> { Group(Yours, Line(TacSimFeedWords.UnknownList)) };
            var open = rows.FindAll(IsOpen);
            var closed = rows.FindAll(order => !IsOpen(order));
            var groups = open.ConvertAll(order => new TacSimBayGroup { Title = TitleOf(order), Lines = OrderLines(order) });
            var notes = Group(Yours);
            if (open.Count == 0) notes.Lines.Add(Line("You have no open order."));
            if (Is(orders, "record_unreadable", true)) notes.Lines.Add(Line("A record cannot be read, so there can be more.", true));
            string cut = TacSimFeedWords.CutLine(orders);
            if (cut != null) notes.Lines.Add(Line(cut));
            if (notes.Lines.Count > 0) groups.Add(notes);
            if (closed.Count > 0)
            {
                var done = Group(Finished);
                done.Lines.AddRange(closed.Take(FinishedShown).Select(order => Line($"{TitleOf(order)}: {Said(order, "closed")}.{Commission(order)}")));
                if (closed.Count > FinishedShown) done.Lines.Add(Line($"{closed.Count - FinishedShown} more not shown."));
                groups.Add(done);
            }
            return groups;
        }

        /// <summary>The hull that a finished order made. The bay desk has her, once she is there.</summary>
        private static string Commission(JsonNode order)
        {
            if (IsNullIn(order, "commission")) return string.Empty;
            if (!order.ContainsKey("commission")) return " Which hull it made is unknown.";
            var hull = order["commission"];
            if (Is(hull, "record_unreadable", true)) return " The record of its hull cannot be read.";
            string mark = Said(hull, "mark");
            if (!Is(hull, "is_done", true)) return $" The yard is laying up {mark}.";
            return IsNullIn(hull, "hull_id") ? $" It made {mark}." : $" It made {mark}: {Said(hull, "hull_name")} ({Said(hull, "hull_id")}).";
        }

        /// <summary>Whether the work is done or over, so that there is something to collect and nothing to cancel.</summary>
        private static bool IsOver(JsonNode order) => order.Str("phase") is "delivered" or "canceled" or "failed";

        private static List<TacSimBayLine> OrderLines(JsonNode order)
        {
            string id = Said(order, "id");
            string verb = "+" + FrontOf(order);
            var lines = new List<TacSimBayLine> { Line($"{Said(order, "facility_name")}: {Said(order, "phase_text", Unknown)}.", Is(order, "record_unreadable", true)) };
            if (Is(order, "is_requester", false)) lines.Add(Line($"{(IsNullIn(order, "requester") ? "A colleague" : Said(order["requester"], "name"))} booked it."));
            if (order["beneficiary"].Str("kind") == "organization") lines.Add(Line($"What it makes goes to {Said(order["beneficiary"], "name")}."));
            lines.Add(Line($"Fee {Price(order, "pinned_fee")}, booking fee {Price(order, "booking")}."));
            if (Is(order, "fee_risen", true))
                lines.Add(Line($"The fee is {Price(order, "live_fee")} now. For that the order will be canceled once it has its materials, and the booking fee and the materials come back.", true));
            if (Is(order, "settling", true)) lines.Add(Line("The counter is still settling its last step."));
            bool here = !Is(order, "at_current_port", false);
            var bill = ListOf(order["bill"]);
            if (bill == null) lines.Add(Line("What it needs is unknown."));
            var lacks = (bill ?? new List<JsonNode>()).FindAll(good => Number(good, "shortfall") != 0);
            lines.AddRange(lacks.Select(good => BillLine(good, verb, id, here)));
            if (!here)
            {
                lines.Add(Line("Its counter is at another port, and what you do with it is done there."));
                return lines;
            }
            if (lacks.Count > 0 && !IsOver(order)) lines.Add(Delivery(order, lacks, verb, id));
            if (IsOver(order)) lines.AddRange(Collection(order, verb, id));
            else lines.Add(Cancellation(order, verb, id));
            return lines;
        }

        /// <summary>A line of the bill that is short, and what the next purchase for it takes, from whom and for how much.</summary>
        private static TacSimBayLine BillLine(JsonNode good, string verb, string id, bool here)
        {
            string label = Said(good, "good_label");
            string text = $"{label}: {Said(good, "delivered", Unknown)} of {Said(good, "required")} delivered";
            if (!here) return Line(text, true);
            var next = good["next_purchase"];
            string cost = Price(next, "total");
            var gate = Priced(PortGateButton.From(good, "can_buy"), cost);
            string command = $"{verb}/buy {id}={Said(good, "good")}";
            string units = Said(next, "quantity"), seller = Said(next, "seller_name");
            if (!gate.Interactable) return Line(text, true, Act("Pay Bill", $"Buy {label}", command, gate));
            if (next.Str("offer") == "unlisted")
            {
                // The port lists it for the player alone. It still asks twice: the same line pays once the good is listed.
                string names = $"Have {seller} list {units} of {label} for you at {Said(next, "unit_text")} each";
                return Line($"{text}. {seller} can list {units} for you, for {cost}", true, Act("List It", names, command, gate));
            }
            return Line($"{text}. Next: {units} from {seller} for {cost}", true, Act("Pay Bill", $"Buy {units} of {label} from {seller} for {cost}", command, gate));
        }

        private static TacSimBayLine Delivery(JsonNode order, List<JsonNode> lacks, string verb, string id)
        {
            var gate = PortGateButton.From(order, "can_deliver");
            var held = lacks.FindAll(good => Number(good, "deliverable_units") != 0);
            string brings = gate.Interactable ? $": {Goods(held, "deliverable_units")}" : string.Empty;
            return Line($"What you hold for it{brings}", false, Act("Deliver", Deed($"Deliver what order {id} still needs", brings, gate), $"{verb}/deliver {id}=all", gate, false));
        }

        private static IEnumerable<TacSimBayLine> Collection(JsonNode order, string verb, string id)
        {
            var gate = PortGateButton.From(order, "can_collect");
            bool made = order.Str("phase") == "delivered";
            bool hull = made && FrontOf(order) == "yard";
            string what = hull ? "the hull that it made" : made ? "what it made" : "the materials that are left";
            string names = hull ? $"Take over the hull of order {id}" : $"Collect {what} for order {id} into your docked hold";
            yield return Line($"Ready to collect: {what}", false, Act(hull ? "Commission" : "Collect", names, $"{verb}/collect {id}", gate, false));
            long? free = Number(order, "storage_grace_remaining_ic_secs");
            if (free == null) yield break;
            yield return free > 0 ? Line($"Storage is free for {IcTime(free / 86_400, "day")} more.") : Line("Storage costs a slot-day for each IC day now.", true);
        }

        private static TacSimBayLine Cancellation(JsonNode order, string verb, string id)
        {
            string booking = Price(order, "booking"), forfeit = Price(order, "cancel_forfeit");
            // Null while it cannot be canceled, and then the gate says why.
            var gate = Priced(Priced(PortGateButton.From(order, "can_cancel"), booking), forfeit);
            string loses = $" and lose the booking fee of {booking}{(Number(order, "cancel_forfeit_minor") == 0 ? string.Empty : $", and {forfeit} for the work done")}";
            return Line("Its cancellation", false, Act("Cancel", Deed($"Cancel order {id}", loses, gate), $"{verb}/cancel {id}", gate));
        }

        /// <summary>The commands that collect every order whose gate is open.</summary>
        public static List<string> Collects(JsonNode orders) =>
            (ListOf(orders) ?? new List<JsonNode>())
                .Where(order => Is(order, "can_collect", true) && !Is(order, "at_current_port", false))
                .Select(order => $"+{FrontOf(order)}/collect {Said(order, "id")}").ToList();

        // ---- What an order takes ------------------------------------------------------------------------

        /// <summary>
        /// What one recipe takes, with its price, before the player books it. <paramref name="row"/> is the recipe's row in the
        /// answer to <see cref="OfRecipe"/>, null when the port does not make it, and <paramref name="facility"/> the row of the
        /// front that has it. <paramref name="organization"/> is whom the player books it for, empty for themself.
        /// </summary>
        public static TacSimBayGroup QuoteOf(JsonNode row, string front, JsonNode facility, string organization = "")
        {
            const string title = "What an order takes";
            if (row == null) return Group(title, Line("This port does not make it."));
            string recipe = Said(row, "recipe");
            if (!row.ContainsKey("quote")) return Group($"{title}: {recipe}", Line("What an order takes is unknown."));
            var group = Group($"{title}: {recipe}");
            var quote = row["quote"];
            if (quote.IsNull) group.Lines.Add(Line(Said(row, "quote_blocked_text", "No such order is taken here."), true));
            else
            {
                string named = $"{recipe} x{Said(quote, "quantity")}";
                group.Title = $"{title}: {named}";
                group.Lines.Add(Line($"It takes {Goods(ListOf(quote["bill"]), "units")}."));
                group.Lines.Add(Line($"Each run makes {Goods(ListOf(row["outputs"]), "units")}."));
                group.Lines.Add(Book(quote, recipe, named, front, facility, organization));
            }
            group.Lines.AddRange(Fund(row, recipe));
            return group;
        }

        /// <summary>An organization as the command takes it. The player types a name or a number, with or without the prefix.</summary>
        private static string PrincipalOf(string organization) => organization.StartsWith("org:", StringComparison.Ordinal) ? organization : $"org:{organization}";

        private static TacSimBayLine Book(JsonNode quote, string recipe, string named, string front, JsonNode facility, string organization)
        {
            string fee = Price(quote, "fee"), booking = Price(quote, "booking_fee"), days = IcTime(Number(quote, "ic_days"), "day");
            var gate = Priced(Priced(PortGateButton.From(facility, "may_order"), fee), booking);
            string runs = front == "works" && Number(quote, "quantity") != 1 ? $" {Said(quote, "quantity")}" : string.Empty;
            string whom = organization.Length == 0 ? string.Empty : $" for {organization}";
            string names = Deed($"Book {named}{whom}", $": a booking fee of {booking} now and a fee of {fee} when the work starts, in {days}", gate);
            string command = $"+{front}/order {recipe}{runs}{(organization.Length == 0 ? string.Empty : $"={PrincipalOf(organization)}")}";
            return Line($"Fee {fee}, booking fee {booking}, {days}, {Said(quote, "work_units")} units of work", false, Act("Book", names, command, gate));
        }

        /// <summary>What a hull costs an organization that orders her for itself, for those that the player may spend for.</summary>
        private static IEnumerable<TacSimBayLine> Fund(JsonNode row, string recipe)
        {
            // Null at a yard that takes no such order, and for one who acts for no organization.
            if (IsNullIn(row, "fund")) return Array.Empty<TacSimBayLine>();
            if (!row.ContainsKey("fund")) return new[] { Line("Whether an organization can order it for itself is unknown.") };
            var terms = row["fund"];
            string cost = Price(terms, "price");
            var rows = ListOf(terms["organizations"]);
            if (rows == null) return new[] { Line("Which organizations can order it for themselves is unknown.") };
            return rows.ConvertAll(org =>
            {
                string name = Said(org, "organization_name");
                var gate = Priced(PortGateButton.From(org, "can_fund"), cost);
                string names = Deed($"Order {recipe} for {name}", $" from its treasury for {cost}, in {IcTime(Number(terms, "ic_days"), "day")}", gate);
                return Line($"For {name}, from its treasury: {cost}", false, Act("Fund", names, $"+yard/fund {recipe}=org:{Said(org, "organization_id")}", gate));
            });
        }

        /// <summary>The row of the recipe that was asked for, and the front that has it.</summary>
        public static (JsonNode Row, string Front) QuotedRow(JsonNode recipes)
        {
            foreach (string front in Fronts)
                if (ListOf(recipes[front])?.FirstOrDefault() is JsonNode row) return (row, front);
            return (null, "works");
        }

        // ---- For the cards of the profit advisor --------------------------------------------------------

        private static List<(string Good, int Units)> Amounts(IEnumerable<JsonNode> rows, string units) =>
            rows.Where(row => row["good"].Kind == JsonKind.String && Number(row, units) > 0).Select(row => (row.Str("good"), (int)row.Long(units))).ToList();

        /// <summary>What the order takes that the player asks about, null when no such order is taken.</summary>
        public static TacSimOrderFacts QuoteFacts(JsonNode recipes)
        {
            var row = recipes != null ? QuotedRow(recipes).Row : null;
            var bill = row != null ? ListOf(row["quote"]["bill"]) : null;
            return bill == null ? null : new TacSimOrderFacts { Recipe = Said(row, "recipe"), Shortfalls = Amounts(bill, "units") };
        }

        /// <summary>The open orders of the player at this port, null while they were not read.</summary>
        public static List<TacSimOrderFacts> FactsOfOrders(JsonNode orders) =>
            (orders != null ? ListOf(orders) : null)?.FindAll(order => IsOpen(order) && !Is(order, "at_current_port", false)).ConvertAll(order => new TacSimOrderFacts
            {
                OrderId = Said(order, "id"),
                Recipe = Said(order, "recipe"),
                Shortfalls = Amounts(ListOf(order["bill"]) ?? new List<JsonNode>(), "shortfall"),
            });
    }
}
