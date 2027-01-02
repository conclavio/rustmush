using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.World;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>What the forms that post a job have in common: a sum that was typed, whose money it is, and the ports and the organizations to pick from. None of it fills anything in.</summary>
    internal static class TacSimPostWords
    {
        internal const string You = "you", NoFee = "Type the fee in whole credits.", YourTrip = "your trip", FeeLabel = "Fee", FromTheirAccount = "The fee comes from the account of {0}.";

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

        /// <summary>The player first, whose number is <see cref="You"/>, and then each organization by name.</summary>
        internal static List<TacSimKitPickGroup> ForWhom(JsonNode accounts)
        {
            var groups = new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = { new TacSimKitPick { Id = You, Words = You } } } };
            groups.AddRange(OfOrganizations(accounts));
            return groups;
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
