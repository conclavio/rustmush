using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>What the forms that post a job have in common: a sum that was typed, whose money it is, and the ports and the organizations to pick from. None of it fills anything in.</summary>
    internal static class TacSimPostWords
    {
        internal const string You = "you", NoFee = "Type the fee in whole credits.", YourTrip = "your trip", FeeLabel = "Fee", FromTheirAccount = "The fee comes from the account of {0}.",
            TypeOrganization = "Type another organization", OrganizationHint = "number or alias", NoOrganization = "Type the organization as its number, or as an alias of one word.";
        private const string SomeOrganization = "that organization";

        /// <summary>Whole credits, as these commands take them, or null for anything else.</summary>
        internal static int? WholeCredits(string typed) => TacSimKitAmount.AmountIn(typed);

        /// <summary>`Short 120 cr.`</summary>
        internal static string Short(long minor) => $"Short {TacSimKitWords.Credits(minor)}.";

        /// <summary>What the player has free on the own account, or null while nobody has said.</summary>
        internal static long? CreditsOf(JsonNode accounts) => TacSimMoneyRows.OwnAccount(accounts) is { } own && own["available_minor"].IsNumber ? own.Long("available_minor") : (long?)null;

        /// <summary>The organizations that the accounts name, by their number.</summary>
        internal static List<(string Id, string Name)> Organizations(JsonNode accounts)
        {
            var all = new TacSimNamedOnes();
            all.OfAccounts(accounts);
            return all.All.Select(one => (one.Key.Substring(TacSimNamedOnes.Organization.Length), one.Value ?? HiddenOrganization)).OrderBy(one => one.Item2, StringComparer.OrdinalIgnoreCase).ThenBy(one => one.Item1, StringComparer.Ordinal).ToList();
        }

        /// <summary>The player first, whose number is <see cref="You"/>, then each organization by name, and one to type: who may post for an organization need not see its account.</summary>
        internal static List<TacSimKitPickGroup> ForWhom(JsonNode accounts)
        {
            var groups = new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = { new TacSimKitPick { Id = You, Words = You } } } };
            groups.AddRange(OfOrganizations(accounts));
            return WithTyped(groups);
        }

        /// <summary>Whose vault can get the goods: any organization that the server lets the player know of, so one can be typed too. That for which the job is stands there in any case.</summary>
        internal static List<TacSimKitPickGroup> IntoWhose(JsonNode accounts, string id, string name)
        {
            var groups = OfOrganizations(accounts);
            if (!groups.Exists(group => group.Rows.Exists(pick => pick.Id == id))) groups.Insert(0, new TacSimKitPickGroup { Rows = { new TacSimKitPick { Id = id, Words = name } } });
            return WithTyped(groups);
        }

        private static List<TacSimKitPickGroup> WithTyped(List<TacSimKitPickGroup> groups)
        {
            groups.Add(new TacSimKitPickGroup { Head = "Other", Rows = { new TacSimKitPick { Id = TacSimAccountPicks.ByNumber, Words = TypeOrganization } } });
            return groups;
        }

        /// <summary>
        /// The organization that a row names, as a command takes it behind `org:`. One that was picked and that nobody names now is still that one, and
        /// <c>Why</c> says what is to be done. It never turns into the player, who would pay then.
        /// </summary>
        /// <param name="last">What the row named at the last draw.</param>
        /// <returns>An id that is null for no pick, and empty for words that name none.</returns>
        internal static (string Id, string Name, string Why) OrganizationOf(TacSimPickRow row, PortSectionView accounts, (string Id, string Name) last)
        {
            if (row.IsTyped)
            {
                string word = row.Typed.StartsWith(TacSimNamedOnes.Organization, StringComparison.OrdinalIgnoreCase) ? row.Typed.Substring(TacSimNamedOnes.Organization.Length) : row.Typed;
                word = word.TrimStart('#');
                if (word.Length == 0 || word.Any(char.IsWhiteSpace)) return (string.Empty, SomeOrganization, NoOrganization);
                var known = Organizations(accounts.Data).Find(one => one.Id == word || string.Equals(one.Name, word, StringComparison.OrdinalIgnoreCase));
                return known.Id != null ? (known.Id, known.Name, null) : (word, word.All(char.IsDigit) ? $"organization #{word}" : word, null);
            }
            if (row.Id == null || row.Id == You) return default;
            if (row.Picked is { } pick) return (pick.Id, pick.Words, null);
            string name = last.Id == row.Id ? last.Name : SomeOrganization;
            return (row.Id, name, accounts.Data == null ? $"Whether you have an account of {name} is not told now. {accounts.Notice}" : $"Your accounts do not name {name} now. Pick another one, or type it.");
        }

        internal static List<TacSimKitPickGroup> OfOrganizations(JsonNode accounts)
        {
            var all = Organizations(accounts);
            var rows = all.ConvertAll(one => new TacSimKitPick { Id = one.Id, Words = one.Name, Aside = all.Count(other => other.Name == one.Name) > 1 ? "#" + one.Id : null });
            return rows.Count == 0 ? new List<TacSimKitPickGroup>() : new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Head = "Organizations", Aside = "by name", Rows = rows } };
        }

        /// <summary>The ports with a market, by name, without the one where it begins. The one of the trip that the player picked says so, and is not filled in.</summary>
        internal static List<TacSimKitPickGroup> Ports(TacSimHudController hud, string without) => Places(hud, TacSimReference.MarketPortIds.Where(id => id != without));
        /// <summary>The landing sites, by the body that they are on.</summary>
        internal static List<TacSimKitPickGroup> Sites(TacSimHudController hud) => Places(hud, TacSimReference.SiteIds);

        private static List<TacSimKitPickGroup> Places(TacSimHudController hud, IEnumerable<string> ids)
        {
            var groups = TacSimSailingPlaces.Of(hud, ids.Select(id => (id, TacSimReference.PortName(id))).ToList(), withFigures: false);
            string trip = TacSimHelmTrip.VenueOf(hud)?.Venue;
            foreach (var pick in groups.SelectMany(group => group.Rows))
            {
                // No act here is one of the quest, so its port has no mark either.
                pick.IsOfQuest = false;
                if (pick.Id == trip) pick.Aside = YourTrip;
            }
            return groups;
        }
    }

    /// <summary>The jobs in hand at the moment when one was posted. Once there is one more, the form begins anew, so that the next two presses do not post it again.</summary>
    internal sealed class TacSimPostWent
    {
        private readonly HashSet<string> _had;

        /// <param name="work">`work` of `port.jobs`, or null while it is not here.</param>
        internal TacSimPostWent(JsonNode work) => _had = work == null ? null : new HashSet<string>(TacSimFeedWords.Rows(work).Select(TacSimJobWords.Key));

        internal bool IsIn(JsonNode work) => _had != null && TacSimFeedWords.Rows(work).Exists(row => !_had.Contains(TacSimJobWords.Key(row)) && row["roles"].AsArray()?.Exists(role => role.AsString() == "poster") == true);
    }
}
