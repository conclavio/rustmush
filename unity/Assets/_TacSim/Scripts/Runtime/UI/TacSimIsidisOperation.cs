using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the World window shows of the Isidis operation (doc 53 unit CL.60), from `isidis_operation` of `port.network`.
    /// The server decides what a player may do. The twins are `web/src/lib/tacsim/isidisOperation.ts` and the terminal's
    /// `world_desk/isidis.rs`.
    /// </summary>
    internal static class TacSimIsidisOperation
    {
        public const string Section = "isidis_operation";
        private const long IcDay = 86_400;
        /// <summary>The server moves an operation on once a minute, so the answer is new one minute after the time.</summary>
        private const double MovedOnSeconds = 60;
        private const string AtUnknownTime = "at an unknown time";

        private static string Esc(string text) => MushProtocol.EscapeUnityRichText(text);

        /// <summary>A field in plain text. A second press shows its words plain, and a card escapes them.</summary>
        private static string Plain(JsonNode row, string key, string whenNull = "none") =>
            !row.ContainsKey(key) ? TacSimFeedWords.Unknown : row[key].IsNull ? whenNull : row[key].AsString(TacSimFeedWords.Unknown);

        private static string Span(long seconds) => TacSimFeedWords.Ago(JsonNode.FromLong(0), seconds);

        /// <summary>`3d ago (IC)`.</summary>
        private static string Ago(JsonNode row, string key, JsonNode now) =>
            row[key].IsNumber && now.IsNumber ? $"{Span(now.AsLong() - row.Long(key))} ago (IC)" : AtUnknownTime;

        /// <summary>When a moment of the IC clock comes, by that clock and by the player's own.</summary>
        private static string Ahead(JsonNode row, string key, JsonNode now)
        {
            if (!row[key].IsNumber || !now.IsNumber) return AtUnknownTime;
            long left = row.Long(key) - now.AsLong();
            if (left <= 0) return "now";
            long hours = (long)(left / TacSimVoidOffer.IcRate / 3600);
            string real = hours < 1 ? "less than one real hour" : $"about {hours} real {(hours == 1 ? "hour" : "hours")}";
            return $"in {Span(left)} (IC), {real}";
        }

        private static string Side(JsonNode row)
        {
            switch (row.Str("side"))
            {
                case "republic": return "the Republic";
                case "freeport": return "the Freeport";
                default: return TacSimFeedWords.Unknown;
            }
        }

        private static string Result(JsonNode row)
        {
            switch (row.Str("outcome"))
            {
                case "republic": return "the Republic won, and assumed the Concession's administration";
                case "freeport": return "the Freeport held the Concession";
                case "none": return "it ended with no change at Isidis";
                default: return "the result is unknown";
            }
        }

        /// <summary>`a`, `a and b`, `a, b and c`.</summary>
        private static string InWords(List<string> names) =>
            names.Count == 0 ? TacSimFeedWords.Unknown
            : names.Count == 1 ? names[0]
            : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[names.Count - 1]}";

        /// <summary>A card for the operation, one for the Concession, one for each job and the bid, and one for the past.</summary>
        public static List<TacSimActCard> Cards(PortSectionView view)
        {
            var cards = new List<TacSimActCard>();
            if (view.Notice != null) cards.Add(new TacSimActCard($"<i>{Esc(view.Notice)}</i>"));
            if (view.Data == null) return cards;
            var now = view.Frame["now_ic"];
            cards.Add(OperationCard(view.Data, now));
            cards.Add(ConcessionCard(view.Data, now));
            cards.AddRange(WorkCards(view.Data));
            string past = PastWords(view.Data, now);
            if (past != null) cards.Add(new TacSimActCard($"<b>Past Operations</b>\n{Esc(past)}"));
            return cards;
        }

        /// <summary>
        /// Whose operation it is, when, and what is at stake. **Only one in its notice or its window goes on:** a decided one
        /// stays here for months.
        /// </summary>
        private static TacSimActCard OperationCard(JsonNode held, JsonNode now)
        {
            var op = held["operation"];
            if (!held.ContainsKey("operation")) return new TacSimActCard($"<b>Operation {TacSimFeedWords.Unknown}</b>");
            if (op.IsNull) return new TacSimActCard("<b>No operation is declared at Isidis</b>\nWhen the Concession Review fills, the Republic declares one.");
            string phase, when, color = "#88CCEE";
            switch (op.Str("phase"))
            {
                case "notice":
                    phase = "NOTICE";
                    color = "#FF7782";
                    when = $"The window opens {Ahead(op, "opens_ic", now)}, and closes {Ahead(op, "closes_ic", now)}.";
                    break;
                case "open":
                    phase = "OPEN";
                    color = "#FF7782";
                    when = $"The window is open. It closes {Ahead(op, "closes_ic", now)}.";
                    break;
                case "settling":
                    phase = "SETTLING";
                    when = "The window is closed, and the result is not settled yet.";
                    break;
                case "decided":
                    phase = "DECIDED";
                    when = $"Decided: {Result(op)}.";
                    break;
                default:
                    phase = "UNKNOWN";
                    when = $"Where it stands: {TacSimFeedWords.Unknown}";
                    break;
            }
            bool undated = op.ContainsKey("declared_ic") && op["declared_ic"].IsNull;
            string declared = undated ? string.Empty : $"Declared {Ago(op, "declared_ic", now)}. ";
            var defenders = (op["defenders"].AsArray() ?? new List<JsonNode>()).ConvertAll(who => Plain(who, "name"));
            return new TacSimActCard(
                $"<color={color}><b>Operation #{TacSimFeedWords.Of(op, "id")} [{phase}]</b></color>\n" +
                $"<color=#FFEE88>{declared}{when}</color>\n" +
                Esc($"{Plain(op["declarer"], "name")}, for the Republic, against {InWords(defenders)}, for the Freeport, defending.\nThe stake: {Plain(held, "stake_text")}"));
        }

        /// <summary>Who holds the Concession, what decides the operation, and the clocks of the two sides.</summary>
        private static TacSimActCard ConcessionCard(JsonNode held, JsonNode now)
        {
            var lines = new List<string> { HolderWords(held, now), FarmWords(held["tank_farm"], now) };
            var clocks = held["clocks"].AsArray();
            if (clocks == null) lines.Add($"The clocks: {TacSimFeedWords.Unknown}");
            foreach (var clock in clocks ?? new List<JsonNode>())
            {
                bool full = clock["filled"].IsNumber && clock["segments"].IsNumber && clock.Long("filled") >= clock.Long("segments");
                lines.Add($"{Plain(clock, "title")} ({Side(clock)}): {Plain(clock, "filled")} of {Plain(clock, "segments")}{(full ? ", filled" : string.Empty)}.");
            }
            return new TacSimActCard($"<b>The Concession</b>\n{Esc(string.Join("\n", lines))}");
        }

        private static string HolderWords(JsonNode held, JsonNode now)
        {
            var holder = held["holder"];
            if (!held.ContainsKey("holder")) return $"Isidis now: {TacSimFeedWords.Unknown}";
            if (holder.IsNull) return "Isidis now: nobody administers the Concession.";
            bool undated = holder.ContainsKey("since_ic") && holder["since_ic"].IsNull;
            string span = undated ? string.Empty
                : holder["since_ic"].IsNumber && now.IsNumber ? $", for {Span(now.AsLong() - holder.Long("since_ic"))} (IC)"
                : $", since an {TacSimFeedWords.Unknown} time";
            return $"Isidis now: {Side(holder)} administers the Concession{span}. {Plain(holder, "terms_text")}";
        }

        private static string FarmWords(JsonNode farm, JsonNode now)
        {
            string rule = $"How it is decided: the Freeport holds if Occator's tank farm at Isidis has at least {Plain(farm, "target_t")} t of " +
                $"{Plain(farm, "good_label")} when the window closes.";
            if (farm.ContainsKey("level_t") && farm["level_t"].IsNull) return $"{rule} It has not been read yet.";
            string since = $"on an {TacSimFeedWords.Unknown} day";
            if (farm["read_ic_day"].IsNumber && now.IsNumber)
            {
                long days = Math.Max(0, now.AsLong() / IcDay - farm.Long("read_ic_day"));
                since = days == 0 ? "today (IC)" : $"{days} IC {(days == 1 ? "day" : "days")} ago";
            }
            return $"{rule} The last reading is {Plain(farm, "level_t")} t, first read {since}.";
        }

        /// <summary>The meter of the tank farm: how full it is of what decides the operation, or null when that is unknown.</summary>
        public static float? FarmFill(JsonNode held)
        {
            var farm = held?["tank_farm"];
            if (farm == null || !farm["level_t"].IsNumber || !farm["target_t"].IsNumber || farm.Long("target_t") <= 0) return null;
            return (float)Math.Min(1.0, Math.Max(0.0, farm.Double("level_t") / farm.Double("target_t")));
        }

        public static string FarmLabel(JsonNode held)
        {
            var farm = held["tank_farm"];
            return $"OCCATOR TANK FARM ({Plain(farm, "good_label").ToUpperInvariant()}): {Plain(farm, "level_t")} / {Plain(farm, "target_t")} t";
        }

        /// <summary>Plain text, or null when there was no operation before this one.</summary>
        private static string PastWords(JsonNode held, JsonNode now)
        {
            if (!held["past"]["rows"].IsArray) return TacSimFeedWords.UnknownList;
            var rows = TacSimFeedWords.Rows(held["past"]);
            return rows.Count == 0 ? null
                : string.Join("\n", rows.Select(row => $"Operation #{Plain(row, "id")}, declared {Ago(row, "declared_ic", now)}: {Result(row)}."));
        }

        /// <summary>
        /// In how many real seconds the window has opened or closed, or null when neither is ahead: no hint tells of that.
        /// </summary>
        public static double? NextTimeIn(PortSectionView view)
        {
            if (view.Data == null || !view.Frame["now_ic"].IsNumber) return null;
            var op = view.Data["operation"];
            long now = view.Frame.Long("now_ic");
            var left = new[] { "opens_ic", "closes_ic" }.Where(key => op[key].IsNumber && op.Long(key) > now)
                .Select(key => (op.Long(key) - now) / (double)TacSimVoidOffer.IcRate).ToList();
            return left.Count > 0 ? left.Min() + MovedOnSeconds : (double?)null;
        }

        // ---- The work for it ----------------------------------------------------------------------------

        /// <summary>The jobs and the bid, while the operation goes on.</summary>
        private static IEnumerable<TacSimActCard> WorkCards(JsonNode held)
        {
            var op = held["operation"];
            bool over = held.ContainsKey("operation") && (op.IsNull || op.Str("phase") == "settling" || op.Str("phase") == "decided");
            if (over) yield break;
            var work = held["work"];
            foreach (var row in TacSimFeedWords.Rows(work)) yield return JobCard(row);
            bool noBid = held.ContainsKey("bid") && held["bid"].IsNull;
            if (!noBid) yield return BidCard(held["bid"]);
            string note = !work["rows"].IsArray ? TacSimFeedWords.UnknownList
                : work.Bool("record_unreadable") ? "A record cannot be read, so there can be more."
                : work["rows"].Count == 0 && noBid ? "No job is posted for it now." : null;
            string cut = TacSimFeedWords.CutLine(work);
            if (note != null || cut != null) yield return new TacSimActCard(string.Join(" ", new[] { note, cut }.Where(line => line != null)));
        }

        /// <summary>
        /// The button that takes a job or sells into the bid. Nobody agrees to what they were not told (Q-53-7), so it is off
        /// unless the server said every figure.
        /// </summary>
        private static TacSimAct Takes(string label, PortGateButton gate, string command, string names, bool isComplete) =>
            gate.Interactable && command != null && !isComplete
                ? TacSimAct.Off(label, "The server did not say all of its terms.")
                : TacSimAct.From(label, gate, command, names);

        private static bool IsNumber(string text) => !string.IsNullOrEmpty(text) && text.All(c => c >= '0' && c <= '9');

        private static TacSimActCard JobCard(JsonNode row)
        {
            string id = Plain(row, "job");
            string job = IsNumber(row.Str("job")) ? row.Str("job") : null;
            string pay = Plain(row, "pay_text");
            string port = Plain(row, "port_name");
            bool timed = row["term"].Str("kind") == "from_acceptance" && row["term"]["term_ic_secs"].IsNumber;
            string within = timed ? $"within {Span(row["term"].Long("term_ic_secs"))} (IC) of taking it" : $"term: {TacSimFeedWords.Unknown}";
            bool bondless = row.ContainsKey("bond_text") && row["bond_text"].IsNull;
            string bond = bondless ? "no bond" : $"a bond of {Plain(row, "bond_text")}";
            bool isComplete = row["pay_text"].Kind == JsonKind.String && row.ContainsKey("bond_text") && timed;
            var gate = PortGateButton.From(row, "can_take");
            string Names(string what) => $"takes {what} for {pay}, with {bond}, to be done {within}.";
            string Head(string title) => $"<b>{Esc(title)}</b>  <color=#72F0AD><b>{Esc(pay)}</b></color>\n";

            if (row.Str("kind") == "haul")
            {
                var haul = row["haul"];
                string load = $"{Plain(haul, "qty")} t of {Plain(haul, "good_label")}";
                string way = $"from {Plain(haul["from"], "port_name")} to {Plain(haul["to"], "port_name")}";
                return new TacSimActCard(
                    Head($"Haul #{id}") + Esc($"Carry {load} {way}, with {bond}, {within}. Take it at {port}."),
                    Takes("ACCEPT", gate, job == null ? null : $"+haul/accept {job} go", Names($"haul #{id}"), isComplete));
            }
            // The `subject` of an escort names a wrong ship while nobody has taken its haul, so it is not shown.
            var escort = row["escort"];
            string whom = Plain(escort, "hull_name", "whoever takes the haul");
            string journey = $"from {Plain(escort["journey"]["from"], "port_name")} to {Plain(escort["journey"]["to"], "port_name")}";
            string text = Head($"Escort #{id}") + Esc($"Guard {whom} on the passage {journey}, with {bond}, {within}. It is posted at {port}.");
            var ships = escort["with"].AsArray() ?? new List<JsonNode>();
            if (!gate.Interactable || ships.Count == 0) return new TacSimActCard(text, Takes("ACCEPT", gate, null, null, isComplete));
            return new TacSimActCard(text, ships.Select(ship =>
            {
                string hull = ship.Str("hull_id");
                string name = Plain(ship, "hull_name");
                bool known = job != null && hull != null && hull.StartsWith("#", StringComparison.Ordinal) && IsNumber(hull.Substring(1));
                return Takes($"ACCEPT WITH {name.ToUpperInvariant()}", PortGateButton.From(ship, "can_take"),
                    known ? $"+escort/accept {job} with={hull} go" : null, Names($"escort #{id} with {name}"), isComplete);
            }).ToArray());
        }

        /// <summary>What the Republic buys so that it does not reach Isidis.</summary>
        private static TacSimActCard BidCard(JsonNode bid)
        {
            string good = Plain(bid, "good_label");
            string price = $"{Plain(bid, "unit_price_text")} a tonne";
            string most = $"{Plain(bid, "remaining")} t";
            string listing = bid["listing_id"].IsNumber ? bid.Long("listing_id").ToString(CultureInfo.InvariantCulture) : null;
            return new TacSimActCard(
                $"<b>The Republic's bid #{TacSimFeedWords.Of(bid, "listing_id")}</b>  <color=#72F0AD><b>{Esc(price)}</b></color>\n" +
                Esc($"{Plain(bid["buyer"], "name")} buys up to {most} of {good}. Sell into it at {Plain(bid, "port_name")}."),
                Takes("SELL ALL", PortGateButton.From(bid, "can_sell"), listing == null ? null : $"+market/sell {listing}=all",
                    $"sells all the {good} that you hold there into the bid, {most} at most, for {price}.",
                    bid["unit_price_text"].Kind == JsonKind.String && bid["remaining"].IsNumber));
        }
    }
}
