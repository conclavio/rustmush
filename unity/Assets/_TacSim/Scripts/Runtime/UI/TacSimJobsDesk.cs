using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>What the cargo planner reads of a job that the player can take now.</summary>
    internal sealed class TacSimJobFacts
    {
        public string Title = string.Empty;
        /// <summary>The word of the port where it ends.</summary>
        public string EndsAt = string.Empty;
        public string PayText = string.Empty;
        public long PayMinor;
        public long BondMinor;
        /// <summary>The good of a haul, with what all of it weighs and the room it takes.</summary>
        public string Good;
        public long MassKg;
        public long VolumeL;
        public TacSimBayAct Take;
    }

    /// <summary>What the payroll card reads of the crew and the passengers.</summary>
    internal sealed class TacSimRosterFacts
    {
        public int CrewCount;
        public long DailyWageMinor;
        /// <summary>The passages that are not over.</summary>
        public List<(long? FareMinor, TacSimBayAct Invite)> Passengers = new List<(long? FareMinor, TacSimBayAct Invite)>();
    }

    /// <summary>
    /// Jobs, crew, passengers and salvage (doc 53 unit CL.37): what `port.jobs`, `passengers` of `port.fleet`, and `salvage`
    /// and `used_hulls` of `port.operations` say, and what the player may do there, as `docs/interface/08-panel-feeds.md`
    /// describes it. The twins are `jobsDesk.ts` on the web and `jobs.rs` of the terminal. All three make the same rows with
    /// the same words, and `web/src/lib/fixtures/jobs_desk_words.json` holds them to that. The rules are those of
    /// <see cref="TacSimBayDesk"/>.
    /// </summary>
    internal static class TacSimJobsDesk
    {
        public const string JobsFeed = "port.jobs";
        public const string FleetFeed = "port.fleet";
        private const string Unknown = TacSimFeedWords.Unknown;
        private const long Day = 86_400;
        private static readonly PortGateButton Open = PortGateButton.From(Always(), "can_act");

        private static JsonNode Always()
        {
            var row = JsonNode.NewObject();
            row["can_act"] = JsonNode.FromBool(true);
            return row;
        }

        /// <summary>The board of a port, empty for the one where the player stands, with the jobs of one kind, empty for all.</summary>
        public static JsonNode BoardOf(string venue, string kind)
        {
            var asks = JsonNode.NewObject();
            if (!string.IsNullOrEmpty(venue)) asks["venue"] = JsonNode.FromString(venue);
            if (!string.IsNullOrEmpty(kind)) asks["kind"] = JsonNode.FromString(kind);
            return asks;
        }

        /// <summary>A page to somebody. The press writes its first words in the input line, and the player says the rest.</summary>
        public static bool IsPageTo(string command) => command.StartsWith("page ", StringComparison.Ordinal);

        /// <summary>Whether a card's command only prints what the Jobs tab shows. The press opens the tab in its place.</summary>
        public static bool OpensJobs(string command) => command == "+passage" || command == "+salvage" || command == "+sortie/crew" || command == "+survey";

        private static string PortOf(JsonNode row) => Said(row, "port_name", Unknown);
        private static string NameOf(JsonNode row) => Said(row, "name", Unknown);

        /// <summary>The words in a plain array, null when it is not there.</summary>
        private static List<string> WordsIn(JsonNode list) => list.AsArray()?.ConvertAll(word => word.AsString(Unknown));

        /// <summary>A time of the IC clock in whole days, or in hours when it is less than one.</summary>
        internal static string IcSpan(long? secs) =>
            secs < Day ? IcTime(Math.Max(0, secs.Value / 3_600), "hour") : IcTime(secs / Day, "day");

        /// <summary>How long it is from <paramref name="now"/> to a moment of the row, both on one clock.</summary>
        internal static long? Until(JsonNode row, string key, long? now) => Number(row, key) - now;

        /// <summary>What a list says beside its rows: that it is empty, was not read whole, or was cut.</summary>
        internal static List<TacSimBayLine> NotesOf(JsonNode list, string empty, bool tellsOfCut = true)
        {
            var notes = new List<TacSimBayLine>();
            var rows = ListOf(list);
            if (rows == null)
            {
                notes.Add(Line(TacSimFeedWords.UnknownList));
                return notes;
            }
            if (Is(list, "record_unreadable", true)) notes.Add(Line("A record cannot be read, so there can be more.", true));
            else if (rows.Count == 0) notes.Add(Line(empty));
            string cut = tellsOfCut ? TacSimFeedWords.CutLine(list) : null;
            if (cut != null) notes.Add(Line(cut));
            return notes;
        }

        /// <summary>A group for each row of a list, and one for its notes.</summary>
        private static List<TacSimBayGroup> GroupsOf(string title, JsonNode list, string empty, Func<JsonNode, TacSimBayGroup> groupOf)
        {
            var groups = new List<TacSimBayGroup>();
            var notes = NotesOf(list, empty);
            if (notes.Count > 0) groups.Add(new TacSimBayGroup { Title = title, Lines = notes });
            groups.AddRange((ListOf(list) ?? new List<JsonNode>()).Select(groupOf));
            return groups;
        }

        // ---- A job --------------------------------------------------------------------------------------

        private static readonly Dictionary<string, string> Kinds = new Dictionary<string, string>
        {
            { "haul", "Haul" }, { "escort", "Escort" }, { "survey", "Survey" }, { "retrieval", "Retrieval" }, { "passage", "Passage" }, { "crew", "Crew" },
        };

        private static JsonNode AboutOf(JsonNode row) => row[Said(row, "kind")];

        /// <summary>`a rating for mining, technician`</summary>
        private static string Skills(JsonNode row)
        {
            string rank = row.Str("rank") == "rating" ? "a rating" : row.Str("rank") == "officer" ? "an officer" : $"of rank {Said(row, "rank", Unknown)}";
            var duties = WordsIn(row["duties"]);
            return $"{rank} for {(duties == null ? "unknown duties" : duties.Count == 0 ? "no duty" : string.Join(", ", duties))}";
        }

        /// <summary>What a job is about, in a few words.</summary>
        private static string Matter(JsonNode row)
        {
            var about = AboutOf(row);
            switch (row.Str("kind"))
            {
                case "haul": return $"{Said(about, "qty")} of {Said(about, "good_label")} to {PortOf(about["to"])}";
                case "escort":
                    string whom = Said(about, "hull_name", "whoever takes the haul");
                    var way = about["journey"];
                    if (way.Str("kind") == "passage") return $"{whom} from {PortOf(way["from"])} to {PortOf(way["to"])}";
                    return way.Str("kind") == "field" ? $"{whom} in the field at {PortOf(way)}" : $"{whom} on an unknown journey";
                case "survey": return $"block {Said(about, "block")} of {PortOf(about)}";
                case "retrieval": return $"{Said(about, "hull_name")} to {PortOf(about["to"])}";
                case "passage": return $"{NameOf(about["traveler"])} to {PortOf(about["to"])}";
                case "crew": return $"{NameOf(about["person"])}, {Skills(about)}";
                default: return Said(row, "subject", Unknown);
            }
        }

        /// <summary>`Haul 19: 3 of metal concentrate to Stickney Yards`</summary>
        private static string TitleOf(JsonNode row) =>
            $"{(Kinds.TryGetValue(Said(row, "kind"), out string kind) ? kind : "Job")} {Said(row, "job")}: {Matter(row)}";

        /// <summary>The goods, the pockets, or where the hull lies.</summary>
        private static List<TacSimBayLine> Details(JsonNode row)
        {
            var about = AboutOf(row);
            var lines = new List<TacSimBayLine>();
            switch (row.Str("kind"))
            {
                case "haul":
                    lines.Add(Line($"They load at {PortOf(about["from"])}: {Said(about, "mass_kg", Unknown)} kg and {Said(about, "volume_l", Unknown)} L."));
                    break;
                case "survey":
                    lines.Add(Line(about.ContainsKey("pockets_done")
                        ? $"{Said(about, "pockets_done")} of {Said(about, "pocket_count")} pockets to sound are done."
                        : $"{Said(about, "pocket_count")} pockets to sound."));
                    break;
                case "retrieval":
                    var lies = about["lies"];
                    lines.Add(Line(IsNullIn(about, "lies") ? "Where she lies is not told any more."
                        : lies.Str("kind") == "site" ? $"She lies at {PortOf(lies)}."
                        : lies.Str("kind") == "aboard" ? $"She lies aboard {Said(lies, "carrier_name")}."
                        : lies.Str("kind") == "elsewhere" ? "She lies elsewhere." : "Where she lies is unknown."));
                    break;
            }
            return lines;
        }

        private static string Pays(JsonNode row)
        {
            string daily = row["term"].Str("kind") == "daily" ? " an IC day" : string.Empty;
            long? perTonne = Number(AboutOf(row), "pay_per_tonne_minor");
            string rate = perTonne == null ? string.Empty : $", {(perTonne.Value / 100m).ToString("0.00", CultureInfo.InvariantCulture)}cr a tonne";
            string talk = Is(row, "is_negotiable", true) ? ", to be agreed" : string.Empty;
            string bond = IsNullIn(row, "bond_minor") ? string.Empty : $" The bond is {Price(row, "bond")}.";
            return $"{(row.Str("side") == "offered" ? "Asks" : "Pays")} {Price(row, "pay")}{daily}{rate}{talk}.{bond}";
        }

        // ---- The board ----------------------------------------------------------------------------------

        private static JsonNode PortAtEnd(JsonNode row)
        {
            var about = AboutOf(row);
            var way = about["journey"]["to"];
            return way.IsObject ? way : about["to"];
        }

        /// <summary>Where a job ends, by the word of its port, or empty for one without an end.</summary>
        private static string EndOf(JsonNode row) => PortAtEnd(row).Str("venue", string.Empty);

        /// <summary>
        /// The board of a port. The server sorts it: what the player can take, then by the time left. <paramref name="route"/> is the port that they plan for,
        /// which the server does not know: its jobs come first. <paramref name="nowIc"/> is that of the answer.
        /// </summary>
        public static List<TacSimBayGroup> BoardDesk(JsonNode board, long? nowIc, string route = "")
        {
            string title = IsNullIn(board, "port_name") && IsNullIn(board, "venue") ? "Jobs" : $"Jobs at {Said(board, "port_name", Said(board, "venue"))}";
            TacSimBayGroup Head(List<TacSimBayLine> lines) => new TacSimBayGroup { Title = title, Lines = lines };
            if (IsNullIn(board, "venue"))
                return new List<TacSimBayGroup> { Head(new List<TacSimBayLine> { Line("You are not at a market. Choose whose board to read.") }) };
            var rows = ListOf(board);
            var notes = rows == null || rows.Count == 0 || Is(board, "record_unreadable", true)
                ? NotesOf(board, "No job is posted here.", tellsOfCut: false) : new List<TacSimBayLine>();
            if (Is(board, "more_posted", true)) notes.Add(Line($"The first {rows?.Count ?? 0} are shown, and more are posted."));
            bool OnRoute(JsonNode row) => !string.IsNullOrEmpty(route) && EndOf(row) == route;
            var groups = new List<TacSimBayGroup>();
            if (notes.Count > 0) groups.Add(Head(notes));
            // The sort is stable, so each part keeps the server's order.
            groups.AddRange((rows ?? new List<JsonNode>()).OrderBy(row => OnRoute(row) ? 0 : 1)
                .Select(row => new TacSimBayGroup { Title = TitleOf(row), Lines = PostedLines(row, nowIc, OnRoute(row)) }));
            return groups;
        }

        /// <summary>The board without what the player cannot take now, or null when that leaves nothing.</summary>
        public static JsonNode TakeableOf(JsonNode board)
        {
            var rows = ListOf(board);
            if (rows == null || rows.Count == 0) return board;
            var left = JsonNode.NewArray();
            foreach (var row in rows.Where(row => !Is(row, "can_take", false))) left.Add(row);
            if (left.AsArray().Count == 0) return null;
            var some = board.Clone();
            some["rows"] = left;
            return some;
        }

        private static List<TacSimBayLine> PostedLines(JsonNode row, long? nowIc, bool onRoute)
        {
            bool escort = row.Str("kind") == "escort";
            var lines = new List<TacSimBayLine> { Line($"{Pays(row)}{TermOf(row, nowIc)} Posted by {NameOf(row["poster"])}.", false, escort ? null : Takes(row)) };
            lines.AddRange(Details(row));
            if (onRoute) lines.Add(Line("It ends at the port that is set on the Sailing tab."));
            if (row["for_operation"].IsNumber) lines.Add(Line("It is work for the Isidis operation."));
            if (escort) lines.AddRange(Guards(row));
            return lines;
        }

        private static string TermOf(JsonNode row, long? nowIc)
        {
            var term = row["term"];
            switch (term.Str("kind"))
            {
                case "from_acceptance": return $" It must be done within {IcSpan(Number(term, "term_ic_secs"))} of taking it.";
                case "by": return $" It must be done within {IcSpan(Until(term, "deadline_ic", nowIc))}.";
                case "on_performance": return " It is paid when it is done.";
                case "daily": return string.Empty;
                default: return " When it must be done is unknown.";
            }
        }

        /// <summary>The act that takes a job, begins the talk about a fare, or writes to somebody who offers to work.</summary>
        private static TacSimBayAct Takes(JsonNode row)
        {
            string job = Said(row, "job");
            var gate = PortGateButton.From(row, "can_take");
            switch (row.Str("kind"))
            {
                case "crew":
                    string who = NameOf(row["poster"]);
                    return who == Unknown ? null : Act("Page", $"Write a page to {who}", $"page {who}=", Open, false);
                case "passage": return Act("Ask Fare", $"Ask {NameOf(AboutOf(row)["traveler"])} what they pay", $"+passage/offer {job}", gate, false);
                case "haul": return Taking(row, gate, string.Empty, $"+haul/accept {job} go");
                case "survey": return Taking(row, gate, string.Empty, $"+survey/accept {job} go");
                case "retrieval": return Taking(row, gate, string.Empty, $"+salvage/accept {job} go");
                default: return null;
            }
        }

        /// <summary>Taking a job, with what it pays and what the player leaves for it.</summary>
        private static TacSimBayAct Taking(JsonNode row, PortGateButton open, string how, string command)
        {
            string pay = Price(row, "pay");
            string bond = IsNullIn(row, "bond_minor") ? null : Price(row, "bond");
            var gate = Priced(Priced(open, pay), bond ?? pay);
            string costs = bond == null ? string.Empty : $", and leave a bond of {bond}";
            return Act("Take", Deed($"Take {Said(row, "kind")} {Said(row, "job")}{how}", $" for {pay}{costs}", gate), command, gate);
        }

        /// <summary>The ships and rigs that the player could guard her with.</summary>
        private static List<TacSimBayLine> Guards(JsonNode row)
        {
            var rows = ListOf(AboutOf(row)["with"]);
            if (rows == null) return new List<TacSimBayLine> { Line("Which of your ships and rigs can guard her is unknown.") };
            if (rows.Count == 0)
                return new List<TacSimBayLine> { Line(PortGateButton.From(row, "can_take").Reason ?? "You have nothing that can guard her.", true) };
            return rows.ConvertAll(guard =>
            {
                string name = $"{Said(guard, "hull_name")} ({Said(guard, "hull_id")})";
                string command = $"+escort/accept {Said(row, "job")} with={Said(guard, "hull_id")} go";
                return Line($"Guard with {name}", false, Taking(row, PortGateButton.From(guard, "can_take"), $" with {name}", command));
            });
        }

        // ---- The player's own jobs ----------------------------------------------------------------------

        /// <summary>The jobs that the player posted or took. <paramref name="nowIc"/> is that of the answer.</summary>
        public static List<TacSimBayGroup> WorkDesk(JsonNode work, long? nowIc) =>
            GroupsOf("Your work", work, "You have no job under way.", row => new TacSimBayGroup { Title = TitleOf(row), Lines = WorkLines(row, nowIc) });

        /// <summary>Whether the player has this part in a job. While their parts are unknown, the gate alone decides.</summary>
        private static bool Plays(JsonNode row, string role) => WordsIn(row["roles"])?.Contains(role) ?? true;

        private static List<TacSimBayLine> WorkLines(JsonNode row, long? nowIc)
        {
            long? stage = Until(row, "deadline_ic", nowIc);
            bool over = stage <= 0;
            string left = IsNullIn(row, "deadline_ic") ? string.Empty
                : over ? " Its time is over."
                : IsNullIn(row, "taker") ? $" It waits {IcSpan(stage)} more for a taker." : $" {IcSpan(stage)} left.";
            var lines = new List<TacSimBayLine>
            {
                Line($"{Parties(row)} Stage: {Said(row, "stage_text", Unknown)}.{left}", over, Delivery(row)),
                Line(Pays(row), false, Withdrawal(row)),
            };
            lines.AddRange(Details(row));
            return lines;
        }

        /// <summary>`Shipper posted it, and you took it.` An organization's part is told by its name.</summary>
        private static string Parties(JsonNode row)
        {
            var roles = WordsIn(row["roles"]) ?? new List<string>();
            string Who(string role) => roles.Contains(role) && row[role].Str("kind") != "organization" ? "you" : NameOf(row[role]);
            string took = IsNullIn(row, "taker") ? "nobody has taken it yet" : $"{Who("taker")} took it";
            return $"{TacSimFeedWords.Capital(Who("poster"))} posted it, and {took}.";
        }

        /// <summary>Handing the goods over is the taker's alone. Whoever posted the haul has no such act (B-251).</summary>
        private static TacSimBayAct Delivery(JsonNode row)
        {
            if (row.Str("kind") != "haul" || !Plays(row, "taker")) return null;
            string job = Said(row, "job");
            return Act("Deliver", $"Deliver haul {job} at {PortOf(AboutOf(row)["to"])}", $"+haul/deliver {job} go", PortGateButton.From(row, "can_deliver"), false);
        }

        private static TacSimBayAct Withdrawal(JsonNode row)
        {
            string job = Said(row, "job"), kind = row.Str("kind");
            var gate = PortGateButton.From(row, "can_withdraw");
            if (kind == "survey") return Act("Give Up", $"Give up survey {job}, and its pay goes back to {NameOf(row["poster"])}", $"+survey/cancel {job} go", gate);
            if ((kind != "haul" && kind != "escort") || !Plays(row, "poster")) return null;
            return Act("Withdraw", $"Withdraw {kind} {job}, and its pay comes back", $"+{kind}/withdraw {job} go", gate);
        }

        // ---- Crew ---------------------------------------------------------------------------------------

        /// <summary>What somebody earns, or null when the port has nobody to pay it to.</summary>
        internal static string WageOf(JsonNode row) =>
            IsNullIn(row, "payee") || IsNullIn(row, "daily_wage_minor") ? null : $"{Price(row, "daily_wage")} an IC day";

        /// <summary>The people for hire in the room where the player stands.</summary>
        public static TacSimBayGroup ForHireDesk(JsonNode people)
        {
            var group = new TacSimBayGroup { Title = "For hire in this room", Lines = NotesOf(people, "Nobody here is for hire.") };
            foreach (var row in ListOf(people) ?? new List<JsonNode>())
            {
                string name = NameOf(row["person"]);
                string wage = WageOf(row);
                string text = $"{name}, {Skills(row)}: {(wage == null ? "no wage" : $"{wage}, paid to {NameOf(row["payee"])}")}";
                string terms = Said(row, "terms_hash", Unknown);
                var gate = PortGateButton.From(row, "can_hire");
                if (wage != null) gate = Priced(gate, Price(row, "daily_wage"));
                if (gate.Interactable && terms == Unknown) gate = gate.Off("The server did not send the terms.");
                string names = Deed($"Hire {name}", wage == null ? " for no wage" : $" for {wage}", gate);
                group.Lines.Add(Line(text, false, Act("Hire", names, $"+sortie/hire {Said(row["person"], "id")}={terms}", gate)));
            }
            return group;
        }

        /// <summary>The people whom the player has hired.</summary>
        public static List<TacSimBayGroup> CrewDesk(JsonNode crew) =>
            GroupsOf("Your crew", crew, "You have hired nobody.", row =>
            {
                string name = NameOf(row["person"]), id = Said(row["person"], "id");
                return new TacSimBayGroup { Title = $"{name} ({id})", Lines = HireLines(row, name, id) };
            });

        private static List<TacSimBayLine> HireLines(JsonNode row, string name, string id)
        {
            string wage = WageOf(row), arrears = Price(row, "arrears");
            bool owes = Number(row, "arrears_minor") != 0;
            string owed = !owes ? string.Empty : arrears == Unknown ? " Whether you owe any is unknown." : $" You owe {arrears} of wages.";
            string pay = wage == null ? "No wage is charged." : $"The wage is {wage}, paid to {NameOf(row["payee"])}.";
            var where = row["location"];
            return new List<TacSimBayLine>
            {
                Line($"{TacSimFeedWords.Capital(Skills(row))}, hired at {PortOf(row["hired_in"])}."),
                Line($"{pay}{owed}", owes, Act("Discharge", $"End the hire of {name} and settle the last wage", $"+sortie/discharge {id}", PortGateButton.From(row, "can_discharge"))),
                Line($"Now {PlaceOf(where)}.", where.Str("kind") == "captured"),
                Line("A place aboard your ship", false, Act("Board", $"Call {name} aboard your ship", $"+sortie/board {id}", PortGateButton.From(row, "can_board"), false)),
                Line("The way out of a unit", false, Act("Unseat", $"Ask {name} to leave the unit", $"+sortie/unseat {id}", PortGateButton.From(row, "can_unseat"), false)),
            };
        }

        private static string PlaceOf(JsonNode where)
        {
            switch (where.Str("kind"))
            {
                case "port": return $"in port at {PortOf(where)}";
                case "ship": return $"aboard {Said(where, "hull_name")} ({Said(where, "hull_id")})";
                case "unit": return $"in {Said(where, "unit_name")} ({Said(where, "unit_id")})";
                case "captured": return "captured";
                case "elsewhere": return "elsewhere";
                default: return "in a place that is unknown";
            }
        }

        // ---- Passengers ---------------------------------------------------------------------------------

        private static readonly Dictionary<string, string> Phases = new Dictionary<string, string>
        {
            { "booked", "Booked on" }, { "aboard", "Aboard" }, { "delivered", "Arrived on" }, { "canceled", "Canceled on" },
        };

        internal static TacSimBayAct Invite(JsonNode row) =>
            Act("Invite Aboard", $"Invite {Said(row, "npc_name")} aboard", $"+passage/board {Said(row, "npc_id")}", PortGateButton.From(row, "can_board"), false);

        /// <summary>The passages that the player agreed on as a captain.</summary>
        public static List<TacSimBayGroup> PassengersDesk(JsonNode passengers) =>
            GroupsOf("Your passengers", passengers, "You have agreed on no passage.", row =>
            {
                string name = Said(row, "npc_name"), phase = row.Str("phase");
                bool booked = phase == "booked", live = booked || phase == "aboard";
                string left = live ? $" {IcSpan(Number(row, "remaining_deadline_ic_secs"))} left." : string.Empty;
                string stands = phase != null && Phases.TryGetValue(phase, out string words) ? words : $"{TacSimFeedWords.Capital(Said(row, "phase", Unknown))}:";
                var cancel = Act("Cancel", $"Cancel the passage of {name}, and the fare goes back to them", $"+passage/cancel {Said(row, "npc_id")}", PortGateButton.From(row, "can_cancel"));
                return new TacSimBayGroup
                {
                    Title = $"{name} to {PortOf(row["to"])}",
                    Lines = new List<TacSimBayLine>
                    {
                        Line($"{stands} {Said(row, "hull_name")} ({Said(row, "hull_id")}), from {PortOf(row["from"])}.{left}", false, booked ? Invite(row) : null),
                        Line($"The fare is {Price(row, "fare")}, {FareState(row)}.", false, live ? cancel : null),
                    },
                };
            });

        private static string FareState(JsonNode row) =>
            row.Str("phase") == "canceled" ? "and it goes back"
            : Is(row, "paid", true) ? "and it is paid"
            : Is(row, "fare_reserved", true) ? "held until they arrive"
            : Is(row, "fare_reserved", false) ? "and it is not held yet" : "and whether it is held is unknown";

        // ---- Salvage ------------------------------------------------------------------------------------

        private static readonly Dictionary<string, string> Parts = new Dictionary<string, string>
        {
            { "custodian", "you hold her" }, { "title", "you answer for the title that she had" }, { "landholder", "she lay on your block" },
            { "evidence", "you hold evidence of the recovery" },
        };

        /// <summary>The salvaged hulls that the player has a part in. <paramref name="nowUtc"/> is that of the answer.</summary>
        public static List<TacSimBayGroup> SalvageDesk(JsonNode salvage, long? nowUtc) =>
            GroupsOf("Salvage claims", salvage["custody"], "You have a part in no salvage claim.", row => new TacSimBayGroup
            {
                Title = $"{Said(row, "hull_name")} ({Said(row, "hull_id")})",
                Lines = CustodyLines(row, nowUtc),
            });

        private static List<TacSimBayLine> CustodyLines(JsonNode row, long? nowUtc)
        {
            string id = Said(row, "hull_id"), hull = Said(row, "hull_name"), carrier = Said(row, "carrier_name");
            var roles = WordsIn(row["roles"]);
            string part = roles == null ? "unknown" : roles.Count == 0 ? "you were told of the claim"
                : string.Join(", ", roles.Select(role => Parts.TryGetValue(role, out string words) ? words : role));
            var file = Act("File Claim", $"File your claim on {hull}", $"+salvage/claim {id} go", PortGateButton.From(row, "can_file"));
            var contest = Act("Contest", $"Contest the claim on {hull}", $"+salvage/contest {id} go", PortGateButton.From(row, "can_contest"));
            return new List<TacSimBayLine>
            {
                Line($"Your part: {part}."),
                Line(Is(row, "in_space", true) ? $"She is in space with {carrier}." : $"{carrier} brought her to {PortOf(row)}."),
                // One of the two gates is null for everybody.
                Line(ClaimOf(row, nowUtc), false, file.Gate.Offered ? file : contest),
            };
        }

        private static string ClaimOf(JsonNode row, long? nowUtc)
        {
            string status = row.Str("claim_status");
            if (status == "owed") return "No claim on her is filed yet.";
            if (status != "filed") return "Whether a claim on her is filed is unknown.";
            long? ends = Until(row, "claim_window_ends_utc", nowUtc);
            string window = Is(row, "claim_window_paused", true) ? "The time to contest it is paused"
                : IsNullIn(row, "claim_window_ends_utc") || ends <= 0 ? "The time to contest it is over"
                : $"It can be contested for {RealSpan(ends)} more";
            return $"The claim is filed, contract #{Said(row, "claim_contract_id")}. {window}. Contests: {Said(row, "claim_contest_count", Unknown)}.";
        }

        /// <summary>A time of the real clock.</summary>
        private static string RealSpan(long? secs)
        {
            if (secs == null) return "an unknown time";
            var (count, unit) = secs >= Day ? (secs.Value / Day, "day") : secs >= 3_600 ? (secs.Value / 3_600, "hour") : ((secs.Value + 59) / 60, "minute");
            return $"{count} {unit}{(count == 1 ? string.Empty : "s")}";
        }

        /// <summary>What the recovery houses have restored and sell.</summary>
        public static TacSimBayGroup UsedHullsDesk(JsonNode hulls)
        {
            var group = new TacSimBayGroup { Title = "Restored hulls for sale", Lines = NotesOf(hulls, "No recovery house has a hull for sale.") };
            foreach (var row in ListOf(hulls) ?? new List<JsonNode>())
            {
                string name = $"{Said(row, "hull_name")} ({Said(row, "hull_id")})", house = Said(row, "house_name"), cost = Price(row, "price");
                var gate = Priced(PortGateButton.From(row, "can_buy"), cost);
                var buy = Act("Buy", Deed($"Buy {name}", $" from {house} for {cost}", gate), $"+salvage/buy {Said(row, "hull_id")} go", gate);
                group.Lines.Add(Line($"{name}, {Said(row, "class")}, at {PortOf(row)}: {cost} from {house}", false, buy));
            }
            return group;
        }

        // ---- For the cards of the profit advisor --------------------------------------------------------

        /// <summary>The jobs of the board that the player can take. One whose load or pay was not sent is left out.</summary>
        public static List<TacSimJobFacts> FactsOfJobs(JsonNode board)
        {
            var facts = new List<TacSimJobFacts>();
            foreach (var row in (board != null ? ListOf(board) : null) ?? new List<JsonNode>())
            {
                bool isHaul = row.Str("kind") == "haul";
                var acts = row.Str("kind") == "escort" ? Guards(row).ConvertAll(guard => guard.Act) : new List<TacSimBayAct> { Takes(row) };
                var take = acts.Find(act => act != null && act.Gate.Interactable);
                long? pay = Number(row, "pay_minor"), bond = IsNullIn(row, "bond_minor") ? 0 : Number(row, "bond_minor");
                long? mass = isHaul ? Number(AboutOf(row), "mass_kg") : 0, volume = isHaul ? Number(AboutOf(row), "volume_l") : 0;
                // What is still to be agreed is no pay to plan with.
                if (take == null || !Is(row, "is_negotiable", false) || pay == null || bond == null || mass == null || volume == null) continue;
                facts.Add(new TacSimJobFacts
                {
                    Title = TitleOf(row), EndsAt = EndOf(row), PayText = Price(row, "pay"), PayMinor = pay.Value, BondMinor = bond.Value,
                    Good = isHaul ? Said(AboutOf(row), "good") : null, MassKg = mass.Value, VolumeL = volume.Value, Take = take,
                });
            }
            return facts;
        }

        /// <summary>Null while one of the two lists was not read, or a record or a wage in it.</summary>
        public static TacSimRosterFacts FactsOfRoster(JsonNode crew, JsonNode passengers)
        {
            var hires = crew != null ? ListOf(crew) : null;
            var people = passengers != null ? ListOf(passengers) : null;
            if (hires == null || people == null || Is(crew, "record_unreadable", true) || Is(passengers, "record_unreadable", true)) return null;
            var wages = hires.ConvertAll(row => IsNullIn(row, "daily_wage_minor") ? 0 : Number(row, "daily_wage_minor"));
            if (wages.Contains(null)) return null;
            var facts = new TacSimRosterFacts { CrewCount = hires.Count, DailyWageMinor = wages.Sum(wage => wage.Value) };
            foreach (var row in people.Where(row => row.Str("phase") == "booked" || row.Str("phase") == "aboard"))
            {
                var invite = Invite(row);
                facts.Passengers.Add((Number(row, "fare_minor"), invite.Gate.Interactable ? invite : null));
            }
            return facts;
        }
    }
}
