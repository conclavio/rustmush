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
    /// `web/src/lib/tacsim/operationsDesk.ts`, and both say the same words, but for <see cref="OnlyAsks"/>, which the web
    /// does not say yet, and the short times of the list.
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
        /// takes nothing, and what a time takes is in <see cref="TakesOf"/>.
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
            ("notice", "notice", "Notice", null),
            ("window", "window", "Window", null)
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

        /// <summary>How a term stands, for whoever may set it. The two that are hours are in <see cref="TermOf"/>.</summary>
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
                default: return null;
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

        // ---- To declare one, and to change it -----------------------------------------------------------

        /// <summary>The operations that went out from the box: those with these words that the player can change.</summary>
        public static List<string> DeclaredAs(string command, JsonNode operations) => TacSimFeedWords.Rows(operations)
            .FindAll(row => ReadsTerms(row) && TacSimEconomyParsers.FormatOpDeclareCommand(row.Str("objective")) == command)
            .ConvertAll(row => Plain(row, "id"));
    }
}
