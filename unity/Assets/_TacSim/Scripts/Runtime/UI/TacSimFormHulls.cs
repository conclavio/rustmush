using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>A ship or a rig that a form can name, each once, whichever lists have it.</summary>
    internal sealed class TacSimFormHull
    {
        /// <summary>As the commands take it: `#564`.</summary>
        public string Id, Name;
        /// <summary>A rig, and not a ship.</summary>
        public bool IsRig;
        /// <summary>The player holds the title, a charter of the Co-op, a live lease, or the command.</summary>
        public bool IsTitled, IsChartered, IsLeased, IsCommanded;
        /// <summary>The player only serves aboard, or sails it for the fleet.</summary>
        public bool IsOfOthers;
        /// <summary>The title is another one's, who only lets the player use it.</summary>
        public bool IsLent;
        /// <summary>The organization that holds the title, by its number, and its name. Null for none, and while nobody has said.</summary>
        public string Owner, OwnerName;
        /// <summary>The port that it is docked at, by the word of a command and by its name, or null.</summary>
        public string Venue, PortName;
        /// <summary>Where it is, in a few words, or null.</summary>
        public string Lies;

        internal string The => IsRig ? Name : $"the {Name}";
    }

    /// <summary>
    /// The ships and the rigs of the player for the lists of the forms, and which of them fit each form. The server asks for another right each time, so each
    /// form has a rule of its own here. Nothing is marked or put first: they stand by name.
    /// </summary>
    internal static class TacSimFormHulls
    {
        /// <param name="ships">`hulls` of `port.fleet`.</param>
        /// <param name="rigs">`rigs` of `port.operations`.</param>
        /// <param name="assets">`assets` of `port.finance`.</param>
        /// <param name="me">The id of the player's character.</param>
        internal static List<TacSimFormHull> Of(JsonNode ships, JsonNode rigs, JsonNode assets, string me)
        {
            var all = new Dictionary<string, TacSimFormHull>();
            TacSimFormHull One(JsonNode row, string id, string name, bool isRig)
            {
                if (!IsText(row, id)) return null;
                if (!all.TryGetValue(row.Str(id), out var hull)) all.Add(row.Str(id), hull = new TacSimFormHull { Id = row.Str(id), IsRig = isRig, Name = IsText(row, name) ? row.Str(name) : row.Str(id) });
                return hull;
            }
            foreach (var row in TacSimFeedWords.Rows(ships))
            {
                if (!(One(row, "hull_id", "hull_name", false) is { } ship)) continue;
                (ship.IsChartered, ship.IsCommanded) = (row.Str("standing") == "charter", IsTrue(row, "is_commanded"));
                ship.IsOfOthers = row.Str("standing") == "crew" || row.Str("standing") == "fleet";
                string berth = row.Str("berth_state");
                if (berth == "docked" && IsText(row, "venue") && IsText(row, "port_name")) (ship.Venue, ship.PortName) = (row.Str("venue"), row.Str("port_name"));
                ship.Lies = berth == "docked" || berth == "settled" ? IsText(row, "port_name") ? $"at {row.Str("port_name")}" : null : berth == "under_way" ? "under way" : null;
            }
            foreach (var row in TacSimFeedWords.Rows(rigs))
            {
                // One that went back is not the player's any more.
                if (IsTrue(row, "lease_ended") || IsTrue(row, "repossessed") || !(One(row, "tv_id", "tv_name", true) is { } rig)) continue;
                (rig.IsLeased, rig.Lies) = (true, IsText(row["where"], "port_name") ? $"at {row["where"].Str("port_name")}" : row["where"].Str("kind") == "bay" && IsText(row, "hull_name") ? $"aboard the {row.Str("hull_name")}" : null);
            }
            foreach (var row in TacSimFeedWords.Rows(assets))
            {
                string kind = row.Str("kind");
                if (kind != "ship" && kind != "rig" || !(One(row, "object_id", "object_name", kind == "rig") is { } hull)) continue;
                var owner = row["owner"];
                // An organization lends to people who are none of its own. Whoever may lend its things on is one of them.
                if (owner.Str("kind") == "organization") hull.IsLent = me != null && row["assignment"]["to"].Str("id") == me && !IsTrue(row, "can_assign");
                if (owner.Str("kind") == "organization") (hull.Owner, hull.OwnerName) = (TacSimAccountPicks.Number(owner, "id"), IsText(owner, "name") ? owner.Str("name") : HiddenOrganization);
                // A thing that somebody lent to the player is `is_personal` too, and the title is not theirs.
                else if (IsTrue(row, "is_personal") && (me == null || owner.Str("id") == me)) hull.IsTitled = true;
                else hull.IsLent = true;
            }
            return all.Values.OrderBy(hull => hull.Name, StringComparer.OrdinalIgnoreCase).ThenBy(hull => hull.Id, StringComparer.Ordinal).ToList();
        }

        /// <summary>Whoever answers for the title lets somebody recover it: who holds it, the members of the organization that does, and with a live charter or lease the player. Who was only lent the thing does not.</summary>
        internal static List<TacSimFormHull> ToAuthorize(List<TacSimFormHull> all) => all.FindAll(hull => hull.IsTitled || hull.IsChartered || hull.IsLeased || !hull.IsLent && (hull.Owner != null || !hull.IsOfOthers));

        /// <summary>A retrieval is for the one with the title, or with a charter of the Co-op. The owner brings a leased rig in.</summary>
        /// <param name="mayPayFor">Whether the player may pay from an account of the organization with this number.</param>
        internal static List<TacSimFormHull> ToBringIn(List<TacSimFormHull> all, Func<string, bool> mayPayFor) => all.FindAll(hull => hull.IsTitled || !hull.IsRig && hull.IsChartered || hull.Owner != null && mayPayFor(hull.Owner));

        private static bool IsOf(TacSimFormHull hull, string organization) => organization != null ? organization.Length > 0 && (hull.Owner == organization || string.Equals(hull.OwnerName, organization, StringComparison.OrdinalIgnoreCase)) : hull.IsTitled || hull.IsCommanded || hull.IsChartered;

        /// <summary>For an escort of the next passage: a ship that is docked somewhere, of the player or of this organization.</summary>
        internal static List<TacSimFormHull> ToGuardOnPassage(List<TacSimFormHull> all, string organization) => all.FindAll(hull => !hull.IsRig && hull.Venue != null && IsOf(hull, organization));

        /// <summary>For an escort in a field: a ship or a rig, and for the player the leased ones too.</summary>
        internal static List<TacSimFormHull> ToGuardInField(List<TacSimFormHull> all, string organization) => all.FindAll(hull => IsOf(hull, organization) || organization == null && hull.IsLeased);

        /// <summary>Ships and rigs as a list to pick from. Two with one name have their numbers.</summary>
        internal static List<TacSimKitPickGroup> Groups(List<TacSimFormHull> hulls)
        {
            TacSimKitPick PickOf(TacSimFormHull hull) => new TacSimKitPick
            {
                Id = hull.Id, Words = NameIn(hulls, hull), Aside = TacSimMoneyRows.Joined(hull.Lies, hull.OwnerName == null ? null : $"of {hull.OwnerName}") is { Length: > 0 } aside ? aside : null,
            };
            return new[] { ("Ships", hulls.FindAll(hull => !hull.IsRig)), ("Rigs", hulls.FindAll(hull => hull.IsRig)) }.Where(group => group.Item2.Count > 0)
                .Select(group => new TacSimKitPickGroup { Head = group.Item1, Aside = "by name", Rows = group.Item2.ConvertAll(PickOf) }).ToList();
        }

        internal static string NameIn(List<TacSimFormHull> hulls, TacSimFormHull hull) => hulls.Exists(one => one.Id != hull.Id && one.Name == hull.Name) ? $"{hull.Name} ({hull.Id})" : hull.Name;
    }
}
