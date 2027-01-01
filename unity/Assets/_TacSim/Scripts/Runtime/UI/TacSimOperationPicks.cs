using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>What the player sets one term to, until it goes out. A pick and a typed number are two ways to say the same, and the last one counts.</summary>
    internal sealed class TacSimOperationTerm
    {
        /// <summary>The field of `@op/terms`, as `bond.forfeit`, or null while none is picked.</summary>
        public string Field;
        /// <summary>The id of the entry that is picked in the box, or null.</summary>
        public string Pick;
        /// <summary>What was typed: an amount, a name, a number of an account, a time, or all of the value.</summary>
        public string Typed = string.Empty;
        /// <summary>A time was typed in real hours, and not in days of the game.</summary>
        public bool IsReal = true;
    }

    /// <summary>What the client was told that helps to pick: all operations that the player knows, their accounts, and their parties. Each is null while it is not here.</summary>
    internal sealed class TacSimOperationKnown
    {
        public JsonNode Operations, Accounts, Parties;
    }

    /// <summary>How a term is set.</summary>
    internal enum TacSimOperationControl
    {
        /// <summary>It only clears.</summary>
        Nothing,
        Words, Time, Readers, Bond, Forfeit, Side, Defender,
    }

    /// <summary>
    /// The accounts, people and words that the boxes of a term offer, and the value that goes out. It offers what the client knows, by name, and marks none of
    /// it. Of an account it offers those alone that the server can take (`bond_accounts_refusal`). Everything else can still be typed.
    /// </summary>
    internal static class TacSimOperationPicks
    {
        internal const string ByNumber = "type", None = "none", TypeWords = "Type a number";
        internal const string BondFirst = "Set the bond first.", NoAccount = "Pick an account.", NoAmount = "Type an amount of credits, such as 100 or 0.50.", NoWholeAmount = "Type an amount that is a whole number.",
            NotWhole = "This account does not hold credits. Its amount is typed whole, in its smallest unit.", NoReader = "Pick who reads it.", NoOne = "Pick a person or an organization.", NoNumber = "Type the number of their account.",
            NoName = "Say the name of the side.", NoSign = "The name of a side cannot have : or = in it.";
        private const string Credits = "tacsim.credit", Organization = "org:", Names = "name", Account = "account:", Amount = "amount:";

        /// <summary>The whole set of the server, and what each does now (`apply_field` of `mush-campaign/src/commands.rs`). A test holds both to it.</summary>
        internal static readonly (string Word, string Means)[] Readers =
        {
            ("public", "everybody, with the declarer's name"),
            ("parties", "whoever may defend, without the declarer's name"),
            ("audience", "as parties, and those who may defend now go on reading if taken out"),
            ("announce", "as audience, with the declarer's name"),
            ("covert", "nobody outside the operation"),
        };

        internal static TacSimOperationControl ControlOf(string field)
        {
            switch (field)
            {
                case null: return TacSimOperationControl.Nothing;
                case "visibility": return TacSimOperationControl.Readers;
                case "bond": return TacSimOperationControl.Bond;
                case "bond.forfeit": return TacSimOperationControl.Forfeit;
                case "side": return TacSimOperationControl.Side;
                case "defender": return TacSimOperationControl.Defender;
            }
            return TacSimOperationsDesk.IsTime(field) ? TacSimOperationControl.Time : TacSimOperationsDesk.TakesOf(field) == null ? TacSimOperationControl.Nothing : TacSimOperationControl.Words;
        }

        /// <summary>It has a box with entries of its own beside the one of the terms.</summary>
        internal static bool HasBox(string field) => ControlOf(field) >= TacSimOperationControl.Readers;
        /// <summary>It names somebody, so the parties of the player are asked for.</summary>
        internal static bool WantsPeople(string field) => ControlOf(field) >= TacSimOperationControl.Forfeit;
        internal static string LabelOfBox(string field) => field == "visibility" ? "Readers" : field == "bond" ? "Account" : "Who";
        internal static string HintOfBox(string field) => field == "visibility" ? "Pick the readers" : field == "bond" ? "Pick an account" : "Pick who";

        // ---- Accounts ---------------------------------------------------------------------------------------------------

        private static string Number(JsonNode row, string key) => row[key].IsNumber ? row.Long(key).ToString(CultureInfo.InvariantCulture) : null;
        private static JsonNode AccountOf(JsonNode accounts, string id) => id == null ? null : TacSimFeedWords.Rows(accounts).Find(row => Number(row, "id") == id);
        /// <summary>The server reserves a bond on an active account of the declarer alone.</summary>
        private static bool IsForABond(JsonNode account) => IsTrue(account, "is_personal") && account.Str("status") == "active" && Number(account, "id") != null;

        /// <summary>Those of an organization that can take this bond. The number of an organization can be 0, and a null one is not told.</summary>
        private static List<JsonNode> AccountsFor(string organization, JsonNode row, JsonNode accounts)
        {
            string bond = Number(row["terms"]["bond"], "account_id"), instrument = AccountOf(accounts, bond)?.Str("instrument", null);
            return instrument == null ? new List<JsonNode>() : TacSimFeedWords.Rows(accounts).FindAll(one =>
                Number(one, "organization_id") == organization && one.Str("status") == "active" && one.Str("instrument") == instrument && Number(one, "id") is { } id && id != bond);
        }

        // ---- People and organizations -----------------------------------------------------------------------------------

        /// <summary>Everybody whom an answer names, each once, with the name if any answer has it. The ids are as `@op/terms` takes them: `#4` and `org:0`.</summary>
        private static Dictionary<string, string> Everybody(TacSimOperationKnown known)
        {
            var all = new Dictionary<string, string>();
            void Add(string id, string name)
            {
                if (id != null && (!all.TryGetValue(id, out string before) || before == null)) all[id] = name;
            }
            string NameOf(JsonNode who, string key = "name") => IsText(who, key) ? who.Str(key) : null;
            void Person(JsonNode who) => Add(IsText(who, "id") && Regex.IsMatch(who.Str("id"), @"^#\d+$") ? who.Str("id") : null, NameOf(who));
            void Principal(JsonNode who)
            {
                if (who.Str("kind") == "organization") Add(Number(who, "id") is { } id ? Organization + id : null, NameOf(who));
                else if (who.Str("kind") == "object") Person(who);
            }
            List<JsonNode> Each(JsonNode list) => list.AsArray() ?? new List<JsonNode>();
            foreach (var row in TacSimFeedWords.Rows(known.Operations))
            {
                var terms = row["terms"];
                Principal(row["declarer"]);
                foreach (var who in Each(terms["defenders"]).Concat(Each(terms["other_readers"])).Concat(Each(terms["sides"]).Select(side => side["principal"]))) Principal(who);
                Principal(terms["bond"]["forfeit_to"]);
            }
            foreach (var account in TacSimFeedWords.Rows(known.Accounts)) Add(Number(account, "organization_id") is { } id ? Organization + id : null, NameOf(account, "organization_name"));
            foreach (var party in TacSimFeedWords.Rows(known.Parties))
            {
                Person(party["leader"]);
                foreach (var who in Each(party["members"]).Concat(Each(party["invited"]))) Person(who);
            }
            return all;
        }

        private static List<TacSimKitPick> ByName(IEnumerable<TacSimKitPick> picks) =>
            picks.OrderBy(pick => pick.Aside == null).ThenBy(pick => pick.Words, StringComparer.OrdinalIgnoreCase).ThenBy(pick => pick.Id, StringComparer.Ordinal).ToList();

        private static TacSimKitPick Named(string id, string name) => new TacSimKitPick { Id = id, Words = name ?? id, Aside = name == null ? null : id };

        private static TacSimKitPickGroup Others(params TacSimKitPick[] picks) => new TacSimKitPickGroup { Head = "Other", Rows = picks.Append(new TacSimKitPick { Id = ByNumber, Words = TypeWords }).ToList() };

        private static List<TacSimKitPickGroup> People(TacSimOperationKnown known, Func<KeyValuePair<string, string>, IEnumerable<TacSimKitPick>> ofOrganization, TacSimKitPickGroup others)
        {
            var all = Everybody(known);
            bool IsOne(KeyValuePair<string, string> who) => who.Key.StartsWith(Organization, StringComparison.Ordinal);
            return new List<TacSimKitPickGroup>
            {
                new TacSimKitPickGroup { Head = "Organizations", Aside = "by name", Rows = ByName(all.Where(IsOne).SelectMany(ofOrganization)) },
                new TacSimKitPickGroup { Head = "People", Aside = "by name", Rows = ByName(all.Where(who => !IsOne(who)).Select(who => Named(who.Key, who.Value))) },
                others,
            };
        }

        /// <summary>The entries of the box of a term.</summary>
        /// <param name="row">The operation.</param>
        internal static List<TacSimKitPickGroup> Groups(string field, JsonNode row, TacSimOperationKnown known)
        {
            IEnumerable<TacSimKitPick> Itself(KeyValuePair<string, string> who) => new[] { Named(who.Key, who.Value) };
            switch (ControlOf(field))
            {
                case TacSimOperationControl.Readers:
                    return new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = Readers.Select(one => new TacSimKitPick { Id = one.Word, Words = one.Word, Second = one.Means }).ToList() } };
                case TacSimOperationControl.Bond:
                    return new List<TacSimKitPickGroup>
                    {
                        new TacSimKitPickGroup
                        {
                            Head = "Your accounts", Rows = TacSimFeedWords.Rows(known.Accounts).Where(IsForABond).Select(one => new TacSimKitPick
                            {
                                Id = Number(one, "id"), Words = Plain(one, "name"), Aside = $"#{Number(one, "id")}", Word = FreeOn(one),
                            }).ToList(),
                        },
                        Others(new TacSimKitPick { Id = None, Words = "No bond" }),
                    };
                case TacSimOperationControl.Forfeit:
                    return People(known, who =>
                    {
                        var accounts = AccountsFor(who.Key.Substring(Organization.Length), row, known.Accounts);
                        return accounts.Count == 0 ? Itself(who) : accounts.Select(one => new TacSimKitPick { Id = $"{who.Key}:{Number(one, "id")}", Words = who.Value ?? who.Key, Aside = $"account #{Number(one, "id")}" });
                    }, Others(new TacSimKitPick { Id = None, Words = "Nobody" }));
                case TacSimOperationControl.Side:
                case TacSimOperationControl.Defender:
                    return People(known, Itself, Others());
                default: return new List<TacSimKitPickGroup>();
            }
        }

        private static string FreeOn(JsonNode account) => account.Str("instrument") == Credits && account["available_minor"].IsNumber ? $"{TacSimKitWords.Credits(account.Long("available_minor"))} free" : $"{Plain(account, "available_text")} free";

        /// <summary>The entry that is picked, or null: also when it is no longer there.</summary>
        internal static TacSimKitPick PickOf(TacSimOperationTerm term, JsonNode row, TacSimOperationKnown known) =>
            term.Pick == null ? null : Groups(term.Field, row, known).SelectMany(group => group.Rows).FirstOrDefault(pick => pick.Id == term.Pick);

        // ---- What is typed ----------------------------------------------------------------------------------------------

        /// <summary>What the field of a term is about now, or null for no field. When this changes, the words in the field are about something else and go.</summary>
        internal static string FieldOf(TacSimOperationTerm term, JsonNode row, TacSimOperationKnown known)
        {
            var control = ControlOf(term.Field);
            if (control == TacSimOperationControl.Nothing || control == TacSimOperationControl.Readers) return null;
            if (control <= TacSimOperationControl.Time) return term.Field;
            if (term.Pick == ByNumber) return ByNumber;
            if (control == TacSimOperationControl.Side) return Names;
            if (term.Pick == null || term.Pick == None || control == TacSimOperationControl.Defender || PickOf(term, row, known) == null) return null;
            if (control == TacSimOperationControl.Bond) return Amount + AccountOf(known.Accounts, term.Pick)?.Str("instrument");
            return IsWithAccount(term.Pick) ? null : Account + term.Pick;
        }

        /// <summary>`org:30:47`, and not `org:30` or `#4`.</summary>
        private static bool IsWithAccount(string pick) => pick.StartsWith(Organization, StringComparison.Ordinal) && pick.IndexOf(':', Organization.Length) >= 0;

        internal static bool IsInCredits(string about) => about == Amount + Credits;
        internal static string LabelOfField(string about) => about == Names ? "Name" : about != null && about.StartsWith(Amount, StringComparison.Ordinal) ? "Amount" : about != null && about.StartsWith(Account, StringComparison.Ordinal) ? "Account" : about == "notice" || about == "window" ? "How long" : "Value";
        internal static string HintOfField(string about)
        {
            switch (LabelOfField(about))
            {
                case "Name": return "what the side is called";
                case "Amount": return "how much";
                case "Account": return "its number";
                case "How long": return "how long";
                default: return "what it is to be";
            }
        }

        // ---- What goes out ----------------------------------------------------------------------------------------------

        /// <summary>The value for `@op/terms`, or why there is none yet.</summary>
        internal static (string Value, string Why) ValueOf(TacSimOperationTerm term, JsonNode row, TacSimOperationKnown known)
        {
            var control = ControlOf(term.Field);
            string typed = (term.Typed ?? string.Empty).Trim();
            (string, string) Of(string value, string why) => string.IsNullOrEmpty(value) ? (null, why) : (value, null);
            switch (control)
            {
                case TacSimOperationControl.Nothing: return (None, null);
                case TacSimOperationControl.Words: return Of(typed, TacSimOperationsDesk.NotSaidWhat);
                case TacSimOperationControl.Time:
                    return Of(TacSimOperationsDesk.GameHours(typed, term.IsReal)?.ToString(CultureInfo.InvariantCulture), typed.Length == 0 ? TacSimOperationsDesk.NotSaidWhat : "Type a time of whole game hours.");
            }
            // The server takes nobody for a bond that there is not.
            if (control == TacSimOperationControl.Forfeit && IsNullField(row["terms"], "bond")) return (null, BondFirst);
            if (term.Pick == ByNumber) return Of(typed, TacSimOperationsDesk.NotSaidWhat);
            string pick = PickOf(term, row, known)?.Id;
            switch (control)
            {
                case TacSimOperationControl.Readers: return Of(pick, NoReader);
                case TacSimOperationControl.Bond:
                    if (pick == null || pick == None) return Of(pick, NoAccount);
                    bool isCredits = IsInCredits(FieldOf(term, row, known));
                    string amount = isCredits ? TacSimCoreTable.MinorOf(typed)?.ToString(CultureInfo.InvariantCulture) : Regex.IsMatch(typed, "^[1-9][0-9]{0,17}$") ? typed : null;
                    return Of(amount == null ? null : $"{pick}:{amount}", isCredits ? NoAmount : NoWholeAmount);
                case TacSimOperationControl.Forfeit:
                    if (pick == null || pick == None || IsWithAccount(pick)) return Of(pick, NoOne);
                    string account = typed.TrimStart('#');
                    return Of(Regex.IsMatch(account, "^[0-9]{1,19}$") ? $"{pick}:{account}" : null, NoNumber);
                case TacSimOperationControl.Side:
                    if (typed.IndexOfAny(new[] { ':', '=' }) >= 0) return (null, NoSign);
                    return typed.Length == 0 ? (null, NoName) : Of(pick == null ? null : $"{typed}:{pick}", NoOne);
                default: return Of(pick, NoOne);
            }
        }

        /// <summary>A quiet line under the form: what the pick or the typed words mean. Null for nothing to say.</summary>
        internal static string NoteOf(TacSimOperationTerm term, JsonNode row, TacSimOperationKnown known)
        {
            switch (ControlOf(term.Field))
            {
                case TacSimOperationControl.Nothing: return term.Field == null ? null : "It is none then.";
                case TacSimOperationControl.Time: return TacSimOperationsDesk.GameHours(term.Typed, term.IsReal) is { } hours ? $"{TacSimOperationsDesk.Hours(hours)}." : null;
                case TacSimOperationControl.Readers:
                    string means = Readers.FirstOrDefault(one => one.Word == term.Pick).Means;
                    return means == null ? null : $"{TacSimFeedWords.Capital(means)}.";
                case TacSimOperationControl.Bond:
                    string about = FieldOf(term, row, known);
                    if (about == null || about == ByNumber) return null;
                    return !IsInCredits(about) ? NotWhole : TacSimCoreTable.MinorOf(term.Typed) is { } minor ? $"{TacSimKitWords.Credits(minor)} on account #{term.Pick}, reserved when you activate it." : null;
                default: return null;
            }
        }
    }
}
