using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimCampaignFeeds;
using static TacSim.UI.TacSimTreasury;
using static TacSim.UI.TacSimVaults;

namespace TacSim.UI
{
    /// <summary>
    /// What the trade window shows of the declared operations (doc 53 unit CL.55a), from `operations` of `campaign`. The
    /// server decides what a player may do. A field that is not there is unknown, never "no". The objective, the targets and
    /// the names of the sides are the declarer's own words: they are shown, and nothing is read from them. The twin is
    /// `web/src/lib/tacsim/operationsDesk.ts`, and both say the same words.
    /// </summary>
    internal static partial class TacSimOperationsDesk
    {
        public const string NoOperations = "You know of no declared operation.";
        private const string Unknown = TacSimFeedWords.Unknown;

        // ---- The terms ----------------------------------------------------------------------------------

        /// <summary>The titles of the terms, in the order in which they show.</summary>
        private static readonly (string Term, string Title)[] Terms =
        {
            ("objective", "Objective"),
            ("kind", "Decided by"),
            ("targets", "Legal targets"),
            ("stakes", "Stakes"),
            ("bond", "Bond"),
            ("sides", "Sides"),
            ("defenders", "Who may defend"),
            ("readers", "Who reads the notice"),
            ("notice", "Notice"),
            ("window", "Window")
        };

        /// <summary>
        /// What `@op/terms` sets: the term that it changes, its words in the list, and what it takes. A field that only clears
        /// takes nothing.
        /// </summary>
        private static readonly (string Field, string Term, string Label, string Takes)[] Fields =
        {
            ("objective", "objective", "Objective", "what the operation is for, in words"),
            ("objective.kind", "kind", "What decides it", "window, muster:<units>, canon:<kind>:<source> or probe:<name>:<declarer or defenders>"),
            ("target", "targets", "Add a legal target", "one kind of target"),
            ("targets", "targets", "Clear the legal targets", null),
            ("stake.front", "stakes", "Add a front to the stakes", "<region number>:<control>"),
            ("stake.outcome", "stakes", "Add a contract to the stakes", "<contract number>:<outcome>"),
            ("stakes", "stakes", "Clear the stakes", null),
            ("bond", "bond", "Bond", "<your account number>:<amount in the smallest unit>, or none"),
            ("bond.forfeit", "bond", "Who gets the bond", "#<number>:<account number>, org:<number>:<account number>, or none"),
            ("side", "sides", "Add a side", "<name>:#<number> or <name>:org:<number>"),
            ("sides", "sides", "Clear the sides", null),
            ("defender", "defenders", "Add a defender", "#<number> or org:<number>"),
            ("defenders", "defenders", "Clear the defenders", null),
            ("visibility", "readers", "Who reads the notice", "public, parties, covert, audience or announce"),
            ("notice", "notice", "Notice", "a number of IC hours"),
            ("window", "window", "Window", "a number of IC hours")
        };

        private static string TitleOf(string term) => Terms.First(one => one.Term == term).Title;

        private static string ReadersWords(string word)
        {
            switch (word)
            {
                case "public": return "everybody, with the declarer's name";
                case "parties":
                case "audience": return "the defenders, without the declarer's name";
                case "announce": return "the defenders, with the declarer's name";
                case "covert": return "nobody";
                default: return null;
            }
        }

        /// <summary>
        /// Whom a term names, with the number that `@op/terms` takes. A name that the player could not learn otherwise is not
        /// sent.
        /// </summary>
        private static string NamedParty(JsonNode who)
        {
            if (who.Str("kind") == "system") return Plain(who, "name");
            string number = who.Str("kind") == "organization" ? $"org:{Plain(who, "id")}" : Plain(who, "id");
            return IsText(who, "name") ? $"{who.Str("name")} ({number})" : number;
        }

        private static string Listed(JsonNode list, System.Func<JsonNode, string> words)
        {
            var rows = list.AsArray();
            if (rows == null) return Unknown;
            return rows.Count > 0 ? string.Join(", ", rows.Select(words)) : "none";
        }

        private static string Targets(JsonNode row) => Listed(row["legal_targets"], target => target.AsString(Unknown));

        private static string StakeWords(JsonNode stake)
        {
            switch (stake.Str("kind"))
            {
                case "front": return $"{Plain(stake, "control")} at region {Plain(stake, "region_id")}";
                case "outcome": return $"{Plain(stake, "outcome")} of contract #{Plain(stake, "contract_id")}";
                default: return Unknown;
            }
        }

        /// <summary>Whether the money is held. `bond_state` stays "reserved" when the money has gone.</summary>
        private static string BondState(JsonNode row)
        {
            switch (row.Str("bond_state"))
            {
                case "none": return "none";
                case "not_placed": return "not reserved yet";
                case "reserved": return IsOver(row) || IsNullField(row["terms"]["bond"], "hold_id") ? "not held any more" : "reserved";
                default: return Unknown;
            }
        }

        /// <summary>The bond in the terms. Without one <c>Has</c> is false.</summary>
        /// <returns>
        /// <c>Goes</c> says who has it when the operation fails. Nobody agrees to what they were not told (Q-53-7), so
        /// <c>IsWhole</c> says whether the server told all of it.
        /// </returns>
        private static (bool Has, string Money, string Goes, bool IsWhole) BondOf(JsonNode row)
        {
            if (IsNullField(row["terms"], "bond")) return (false, null, null, true);
            JsonNode bond = row["terms"]["bond"], to = bond["forfeit_to"];
            bool comesBack = IsNullField(bond, "forfeit_to");
            return (
                true,
                $"{Plain(bond, "amount_text")} on account #{Plain(bond, "account_id")}",
                comesBack
                    ? "it comes back also when the operation fails"
                    : $"it goes to {NamedParty(to)}, account #{Plain(bond, "forfeit_account_id")}, if the operation fails",
                IsText(bond, "amount_text") && bond["account_id"].IsNumber
                    && (comesBack || (bond["forfeit_account_id"].IsNumber && (to["id"].IsNumber || IsText(to, "id")))));
        }

        /// <summary>How a term stands, for whoever may set it.</summary>
        private static string Standing(JsonNode row, string term)
        {
            var terms = row["terms"];
            switch (term)
            {
                case "objective": return Plain(row, "objective");
                case "kind": return Plain(terms, "objective_kind");
                case "targets": return Targets(row);
                case "stakes": return Listed(terms["stakes"], StakeWords);
                case "bond":
                    var bond = BondOf(row);
                    return bond.Has ? $"{bond.Money}, {BondState(row)}; {bond.Goes}" : "none";
                case "sides": return Listed(terms["sides"], side => $"{Plain(side, "name")}: {NamedParty(side["principal"])}");
                case "defenders": return Listed(terms["defenders"], NamedParty);
                case "readers":
                    string word = Plain(terms, "visibility"), readers = ReadersWords(word);
                    var others = terms["other_readers"].AsArray() ?? new List<JsonNode>();
                    return $"{word}{(readers == null ? string.Empty : $", which is {readers}")}{(others.Count > 0 ? $"; and {string.Join(", ", others.Select(NamedParty))}" : string.Empty)}";
                case "notice": return $"{Plain(terms, "notice_ic_hours")} IC hours";
                default: return $"{Plain(terms, "window_ic_hours")} IC hours";
            }
        }

        // ---- The operations -----------------------------------------------------------------------------

        /// <summary>The state in words, or null for one that this client does not know.</summary>
        private static string StateWords(string state)
        {
            switch (state)
            {
                case "declared": return "declared, and not activated yet";
                case "activated": return "activated: the notice runs";
                case "running": return "running: its window is open";
                case "resolving": return "being settled";
                case "resolved": return "over";
                case "aborted": return "called off";
                default: return null;
            }
        }

        private static string SpanOf(JsonNode from, JsonNode to)
        {
            var frame = JsonNode.NewObject();
            frame["now_ic"] = from;
            string words = When("ic", to, frame);
            return words.StartsWith("in ", System.StringComparison.Ordinal) ? words.Substring(3) : words;
        }

        /// <summary>
        /// When the window opens and closes. It does not say that the operation runs, because a notice does not tell.
        /// </summary>
        private static string WindowLine(JsonNode row, JsonNode frame)
        {
            JsonNode opens = row["opens_ic"], closes = row["closes_ic"];
            // The notice of one that is only declared counts from its activation, and the window goes with it.
            if (row.Str("state") == "declared")
                return $"Once it is activated, its window opens after {SpanOf(row["notice_ic"], opens)} and stays open for {SpanOf(opens, closes)}.";
            string open = When("ic", opens, frame), close = When("ic", closes, frame);
            if (close == "now") return "Its window was set to close before now.";
            if (open == "now") return $"Its window was set to open before now, and is set to close {close}.";
            return $"Its window is set to open {open} and to close {close}.";
        }

        private static List<string> PlanLines(JsonNode row, JsonNode frame, List<string> roster)
        {
            var lines = new List<string> { $"Declared by {NamedParty(row["declarer"])}.", WindowLine(row, frame) };
            if (!IsNullField(row, "paused_text"))
                lines.Add(row.ContainsKey("paused_text") ? $"It has stopped, and staff know of it: {Plain(row, "paused_text")}." : $"Whether it has stopped is {Unknown}.");
            if (row.Str("state") == "resolving") lines.Add($"Parts of it that are still to be settled: {Plain(row, "pending_count")}.");
            lines.AddRange(roster);
            if (row["terms"].IsObject)
            {
                lines.AddRange(Terms.Skip(1).Select(one => $"{one.Title}: {Standing(row, one.Term)}."));
                return lines;
            }
            lines.AddRange(new[] { $"Legal targets: {Targets(row)}.", $"Stakes: {Plain(row, "stake_count")}.", $"Bond: {BondState(row)}." });
            if (!row.ContainsKey("terms")) lines.Add($"Its other terms are {Unknown}.");
            return lines;
        }

        /// <summary>Those who read the terms move it from state to state. Each act says what it does with the bond.</summary>
        private static List<TacSimAct> StateActs(JsonNode row)
        {
            var acts = new List<TacSimAct>();
            if (!ReadsTerms(row) || IsOver(row)) return acts;
            string id = Plain(row, "id"), state = row.Str("state"), which = $"operation #{id} \"{Plain(row, "objective")}\"";
            bool known = StateWords(state) != null;
            var bond = BondOf(row);
            if (state == "declared" || !known)
                acts.Add(Ends("ACTIVATE", PortGateButton.From(row, "can_activate"), TacSimEconomyParsers.FormatOpActivateCommand(id),
                    $"activates {which} and freezes its terms; {(bond.Has ? $"{bond.Money} is reserved as its bond, and {bond.Goes}" : "it has no bond, so nothing is reserved")}",
                    bond.IsWhole));
            if (state != "declared" && state != "resolving")
                acts.Add(Ends("CONCEDE", PortGateButton.From(row, "can_concede"), TacSimEconomyParsers.FormatOpConcedeFailureCommand(id),
                    $"concedes {which} as failed; {(bond.Has ? $"its bond is {bond.Money}, and {bond.Goes}" : "it has no bond")}",
                    bond.IsWhole));
            // After the activation only staff call one off.
            string money = BondState(row);
            if (state == "declared" || !known || IsTrue(row, "can_drop"))
                acts.Add(Ends("DROP", PortGateButton.From(row, "can_drop"), TacSimEconomyParsers.FormatOpDropCommand(id),
                    $"drops {which} for good{(money == "reserved" ? "; its bond comes back" : money == "not held any more" ? "; its bond is not held any more" : string.Empty)}"));
            return acts;
        }

        private static TacSimAct TakeOut(JsonNode row, string label, string unit, string which) =>
            Ends(label, PortGateButton.From(row, "can_withdraw"), TacSimEconomyParsers.FormatOpWithdrawCommand(Plain(row, "id"), unit), $"takes {which} out of operation #{Plain(row, "id")}");

        /// <summary>
        /// The rows of `operations`, and below each one a row for each unit of the player's in it: the buttons of a row stand
        /// side by side, and the names of many units would be cut.
        /// </summary>
        /// <param name="hulls">The list of `port.fleet`, for the ship that the player commands.</param>
        public static List<TacSimActCard> Rows(JsonNode operations, JsonNode frame, JsonNode hulls) => TacSimFeedWords.Rows(operations).SelectMany(row =>
        {
            string title = $"Operation #{Plain(row, "id")}";
            if (row.Str("lens") != "plan")
            {
                return new[]
                {
                    Card($"{title} — {(row.Str("lens") == "notice" ? "a notice" : Unknown)}", new[]
                    {
                        IsNullField(row, "declarer") ? "Who declared it is not disclosed." : $"Declared by {NamedParty(row["declarer"])}.",
                        WindowLine(row, frame),
                        "You read its notice alone, which does not say whether it has begun, was called off or is over."
                    }, new TacSimAct[0])
                };
            }
            var (roster, commit) = RosterOf(row, hulls, frame);
            var acts = StateActs(row);
            if (commit != null) acts.Add(commit);
            var units = IsOver(row) ? new List<JsonNode>() : row["units"].AsArray() ?? new List<JsonNode>();
            var main = Card($"{title}: {Plain(row, "objective")} — {StateWords(row.Str("state")) ?? Plain(row, "state")}", PlanLines(row, frame, roster), acts);
            return units.Select(unit =>
            {
                string which = $"{Plain(unit, "name", "a unit that is gone")} ({Plain(unit, "id")})";
                return Card($"Yours in operation #{Plain(row, "id")}: {which}", new string[0], new[] { TakeOut(row, "TAKE OUT", Plain(unit, "id"), which) });
            }).Prepend(main).ToArray();
        }).ToList();

        // ---- To declare one, and to change it -----------------------------------------------------------

        /// <summary>The form that declares an operation. The header of the frame says whether the player may.</summary>
        /// <param name="isOut">One is on its way.</param>
        public static TacSimActCard DeclareCard(JsonNode frame, string objective, bool isOut)
        {
            var gate = PortGateButton.From(frame, "can_declare");
            string command = TacSimEconomyParsers.FormatOpDeclareCommand(objective);
            string most = IsNullField(frame, "max_live") ? string.Empty : $" of {Plain(frame, "max_live")} at most";
            return Card("Declare an operation", new[] { $"Yours that are not over: {Plain(frame, "live_count")}{most}." }, new[]
            {
                isOut ? TacSimAct.Off("SENT", null)
                    : gate.Interactable && command.Length == 0 ? TacSimAct.Off("DECLARE", "Say what the operation is for, without the sign =.")
                    : TacSimAct.From("DECLARE", gate, command)
            });
        }

        /// <summary>The operations that went out from the box: those with these words that the player can change.</summary>
        public static List<string> DeclaredAs(string command, JsonNode operations) => TacSimFeedWords.Rows(operations)
            .FindAll(row => ReadsTerms(row) && TacSimEconomyParsers.FormatOpDeclareCommand(row.Str("objective")) == command)
            .ConvertAll(row => Plain(row, "id"));

        /// <summary>The operations that the player can change.</summary>
        public static TacSimChoices Changeable(PortSectionView view) => ChoicesOf(new[] { view },
            Operations(view.Data).FindAll(ReadsTerms)
                .Select(row => new TacSimChoice { Value = Plain(row, "id"), Label = $"Operation #{Plain(row, "id")}: {Plain(row, "objective")}" }),
            "Choose an operation", "You have no operation to change");

        public static TacSimChoices TermChoices() => new TacSimChoices
        {
            Hint = "Choose a term",
            Rows = Fields.Select(one => new TacSimChoice { Value = one.Field, Label = one.Label }).ToList()
        };

        /// <summary>Whether the term that is chosen takes words.</summary>
        public static bool TakesWords(string field) => Fields.Any(one => one.Field == field && one.Takes != null);

        /// <summary>The form that sets a term and moves a unit by its number, as a row of the desk.</summary>
        /// <param name="operation">The number that is chosen, or empty.</param>
        public static TacSimActCard ChangeCard(JsonNode operations, string operation, string field, string value, string unit)
        {
            const string title = "Change an operation";
            var row = TacSimFeedWords.Rows(operations).Find(one => Plain(one, "id") == operation);
            if (string.IsNullOrEmpty(operation) || row == null)
                return Card(title, new string[0], new[] { "SET TERM", "COMMIT UNIT", "TAKE OUT UNIT" }.Select(label => TacSimAct.Off(label, "Choose an operation.")));
            var lines = new List<string>();
            var acts = new List<TacSimAct>();
            if (System.Array.Exists(Fields, one => one.Field == field))
            {
                var chosen = Fields.First(one => one.Field == field);
                string set = TacSimEconomyParsers.FormatOpTermsCommand(operation, field, chosen.Takes == null ? "none" : value);
                lines.Add($"{TitleOf(chosen.Term)} now: {(row.ContainsKey("terms") ? Standing(row, chosen.Term) : Unknown)}.");
                if (chosen.Takes != null) lines.Add($"It takes: {chosen.Takes}.");
                var amend = PortGateButton.From(row, "can_amend");
                acts.Add(amend.Interactable && set.Length == 0 ? TacSimAct.Off("SET TERM", "Say what it is to be.") : TacSimAct.From("SET TERM", amend, set));
            }
            else acts.Add(TacSimAct.Off("SET TERM", "Choose a term."));
            string commit = TacSimEconomyParsers.FormatOpJoinCommand(operation, unit);
            if (commit.Length == 0) acts.AddRange(new[] { "COMMIT UNIT", "TAKE OUT UNIT" }.Select(label => TacSimAct.Off(label, "Give the number of a unit.")));
            else
            {
                acts.Add(TacSimAct.From("COMMIT UNIT", PortGateButton.From(row, "can_join"), commit));
                acts.Add(TakeOut(row, "TAKE OUT UNIT", unit, $"unit #{unit.Trim().TrimStart('#')}"));
            }
            return Card(title, lines, acts);
        }
    }
}
