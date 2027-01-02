using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>Everybody whom an answer of the server names, each once, with the name if any answer has it. The ids are as the commands take them: `#4` and `org:0`.</summary>
    internal sealed class TacSimNamedOnes
    {
        internal const string Organization = "org:";
        private readonly Dictionary<string, string> _all = new Dictionary<string, string>();

        internal IReadOnlyDictionary<string, string> All => _all;
        internal static bool IsOrganization(string id) => id.StartsWith(Organization, StringComparison.Ordinal);

        internal void Add(string id, string name)
        {
            if (id != null && (!_all.TryGetValue(id, out string before) || before == null)) _all[id] = name;
        }

        private static string NameOf(JsonNode who, string key = "name") => IsText(who, key) ? who.Str(key) : null;

        internal void Person(JsonNode who) => Add(IsText(who, "id") && Regex.IsMatch(who.Str("id"), @"^#\d+$") ? who.Str("id") : null, NameOf(who));

        /// <summary>A person or an organization.</summary>
        internal void Principal(JsonNode who)
        {
            if (who.Str("kind") == "organization") Add(TacSimAccountPicks.Number(who, "id") is { } id ? Organization + id : null, NameOf(who));
            else if (who.Str("kind") == "object") Person(who);
        }

        /// <summary>The organizations of the accounts. The number of one can be 0, and a null one is not told.</summary>
        internal void OfAccounts(JsonNode accounts)
        {
            foreach (var account in TacSimFeedWords.Rows(accounts)) Add(TacSimAccountPicks.Number(account, "organization_id") is { } id ? Organization + id : null, NameOf(account, "organization_name"));
        }

        /// <summary>The members of the parties of the player.</summary>
        /// <param name="invited">Those too who have yet to say whether they come.</param>
        internal void OfParties(JsonNode parties, bool invited)
        {
            foreach (var party in TacSimFeedWords.Rows(parties))
            {
                Person(party["leader"]);
                foreach (var who in Each(party["members"]).Concat(invited ? Each(party["invited"]) : new List<JsonNode>())) Person(who);
            }
        }

        private static List<JsonNode> Each(JsonNode list) => list.AsArray() ?? new List<JsonNode>();
    }

    /// <summary>
    /// The accounts, people and organizations that a box offers, by name. It offers what the client knows, and marks none of it. Everything else can still be
    /// typed. The boxes of an operation and those of the money have the same.
    /// </summary>
    internal static class TacSimAccountPicks
    {
        internal const string ByNumber = "type", Nobody = "none", TypeWords = "Type a number", NoAmount = "Type an amount of credits, such as 100 or 0.50.";
        /// <summary>The instrument of an account that holds credits.</summary>
        internal const string Credits = "tacsim.credit";

        /// <summary>A number of a row as a command takes it, or null.</summary>
        internal static string Number(JsonNode row, string key) => row[key].IsNumber ? row.Long(key).ToString(CultureInfo.InvariantCulture) : null;
        internal static JsonNode AccountOf(JsonNode accounts, string id) => id == null ? null : TacSimFeedWords.Rows(accounts).Find(row => Number(row, "id") == id);

        /// <summary>The accounts with this instrument that a command can name, in the order of the feed. The caller says what else they have to be.</summary>
        /// <param name="except">The number of one that is left out, or null.</param>
        internal static List<JsonNode> OfInstrument(JsonNode accounts, string instrument, string except = null) =>
            instrument == null ? new List<JsonNode>() : TacSimFeedWords.Rows(accounts).FindAll(one => one.Str("instrument") == instrument && Number(one, "id") is { } id && id != except);

        /// <summary>`23,493 cr free`, and the words of the server for what is no credit.</summary>
        internal static string FreeOn(JsonNode account) =>
            account.Str("instrument") == Credits && account["available_minor"].IsNumber ? $"{TacSimKitWords.Credits(account.Long("available_minor"))} free" : $"{Plain(account, "available_text")} free";

        internal static TacSimKitPick Named(string id, string name) => new TacSimKitPick { Id = id, Words = name ?? id, Aside = name == null ? null : id };

        /// <summary>By name, and behind those the ones without a name.</summary>
        internal static List<TacSimKitPick> ByName(IEnumerable<TacSimKitPick> picks) =>
            picks.OrderBy(pick => pick.Aside == null).ThenBy(pick => pick.Words, StringComparer.OrdinalIgnoreCase).ThenBy(pick => pick.Id, StringComparer.Ordinal).ToList();

        internal static TacSimKitPick Typed => new TacSimKitPick { Id = ByNumber, Words = TypeWords };

        /// <summary>
        /// For whom something is: nobody, the people in the room, those of the party, and the organizations that the accounts name. Nobody stands there twice. A
        /// group without a row stays away.
        /// </summary>
        /// <param name="nobody">The words for the entry `Nobody`, or null where somebody has to be named.</param>
        /// <param name="parties">`parties` of the feed `party`, or null while it is not here.</param>
        /// <param name="room">Who is in the room, without the player.</param>
        /// <param name="me">The id of the player, who is a member of the party too.</param>
        internal static List<TacSimKitPickGroup> People(string nobody, JsonNode accounts, JsonNode parties, IReadOnlyList<(string Id, string Name)> room, string me)
        {
            var (here, party, organizations) = (new TacSimNamedOnes(), new TacSimNamedOnes(), new TacSimNamedOnes());
            foreach (var (id, name) in room) here.Add(id, string.IsNullOrEmpty(name) ? null : name);
            party.OfParties(parties, invited: false);
            organizations.OfAccounts(accounts);
            // The room has the names of the party at hand, and the other way round.
            foreach (var who in party.All.Where(who => here.All.ContainsKey(who.Key)).ToList()) here.Add(who.Key, who.Value);
            List<TacSimKitPick> Rows(TacSimNamedOnes ones, Func<string, bool> isIn) => ByName(ones.All.Where(who => who.Key != me && isIn(who.Key)).Select(who => Named(who.Key, who.Value)));
            var groups = new List<TacSimKitPickGroup>
            {
                new TacSimKitPickGroup { Rows = nobody == null ? new List<TacSimKitPick>() : new List<TacSimKitPick> { new TacSimKitPick { Id = Nobody, Words = nobody } } },
                new TacSimKitPickGroup { Head = "People here", Aside = "by name", Rows = Rows(here, _ => true) },
                new TacSimKitPickGroup { Head = "Your party", Aside = "by name", Rows = Rows(party, id => !here.All.ContainsKey(id)) },
                new TacSimKitPickGroup { Head = "Organizations", Aside = "by name", Rows = Rows(organizations, _ => true) },
                new TacSimKitPickGroup { Head = "Other", Rows = { Typed } },
            };
            groups.RemoveAll(group => group.Rows.Count == 0);
            return groups;
        }
    }
}
