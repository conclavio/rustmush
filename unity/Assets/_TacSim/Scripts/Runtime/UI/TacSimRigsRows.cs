using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>How full something of a rig is: a name, the figure, and the share for the bar. Both are null for what nobody told.</summary>
    internal sealed class TacSimRigGauge
    {
        internal string Name, Figure;
        internal float? Share;
    }

    /// <summary>One rig of the player, or one place of the bay that has none of theirs.</summary>
    internal sealed class TacSimRigEntry
    {
        /// <summary>`Place 1 of 2`, or null for a rig that has none now.</summary>
        internal string Place;
        /// <summary>The mark, or null for an empty place.</summary>
        internal string Mark;
        /// <summary>Where the rig of the player is, or what there is to say of a place that is not theirs: `empty`, `taken`.</summary>
        internal string Beside;
        /// <summary>A rig of the player, with all that follows. Every other place is one low line.</summary>
        internal bool IsOwn;
        internal bool IsEmpty;
        internal readonly List<TacSimRigGauge> Gauges = new List<TacSimRigGauge>();
        /// <summary>A name with its words at the right end, and quiet ones behind those.</summary>
        internal readonly List<(string Name, string Words, string Quiet)> Rows = new List<(string, string, string)>();
        /// <summary>What has to be done about the lease, or null. The sign of a warning stands before one that costs the deposit when it is overlooked.</summary>
        internal string Note;
        internal bool Warns;
    }

    /// <summary>The rigs on one ship.</summary>
    internal sealed class TacSimRigGroup
    {
        internal string HullId = string.Empty, Ship;
        /// <summary>How many places there are, for the ship whose bay the server told, or null.</summary>
        internal string Places;
        internal readonly List<TacSimRigEntry> Cards = new List<TacSimRigEntry>();
    }

    /// <summary>What the page `Rigs` says, out of the section `rigs`: by ship and by place, and the lease of each. Pure.</summary>
    internal static class TacSimRigsRows
    {
        internal const string Taken = "taken", Unlisted = "no lease names it", Empty = "empty", NoRig = "You have no rig.", NoBay = "What is in the bay is not told to you.", NoPrice = "What a lease costs is not told to you.",
            TermHasEnded = "Its term has ended. The server was asked again.", OneMoreHasEnded = "One more term has ended. The server was asked again.";

        private static string IdOf(JsonNode row) => TacSimTradeAndShipState.NormalizeHullRef(row.Str("hull_id", null));
        private static List<JsonNode> SlotsOf(JsonNode rigs) => rigs["bay"]["slots"].AsArray() ?? new List<JsonNode>();
        internal static string BayHullOf(JsonNode rigs) => rigs == null ? string.Empty : IdOf(rigs["bay"]);

        /// <summary>The ship of the bay first, and the others by name.</summary>
        /// <param name="passed">The real seconds since the answer came.</param>
        /// <param name="termEnded">A term has ended since (<see cref="TacSimHudController.RigTermEnded"/>).</param>
        internal static List<TacSimRigGroup> GroupsOf(JsonNode rigs, JsonNode frame, double passed, bool termEnded)
        {
            var rows = TacSimFeedWords.Rows(rigs);
            var groups = new List<TacSimRigGroup>();
            var placed = new HashSet<string>();
            string bay = BayHullOf(rigs);
            if (rigs["bay"].IsObject)
            {
                var slots = SlotsOf(rigs);
                var group = new TacSimRigGroup { HullId = bay, Ship = TacSimBayDesk.Said(rigs["bay"], "hull_name"), Places = rigs["bay"]["slots"].IsArray ? $"a bay with {slots.Count} {(slots.Count == 1 ? "place" : "places")}" : null };
                foreach (var slot in slots)
                {
                    string tv = slot.Str("tv_id", null);
                    var row = slot.Str("holder") == "own" && tv != null ? rows.Find(one => one.Str("tv_id", null) == tv) : null;
                    if (row != null) placed.Add(tv);
                    var card = row != null ? CardOf(row, frame, passed, termEnded) : PlaceOf(slot);
                    card.Place = PlaceName(slot, slots.Count);
                    group.Cards.Add(card);
                }
                groups.Add(group);
            }
            var rest = rows.Where(row => !placed.Contains(row.Str("tv_id", string.Empty))).GroupBy(IdOf)
                .OrderBy(ship => TacSimBayDesk.Said(ship.First(), "hull_name"), StringComparer.OrdinalIgnoreCase).ThenBy(ship => ship.Key, StringComparer.Ordinal);
            foreach (var ship in rest)
            {
                var group = groups.Find(one => one.HullId == ship.Key && ship.Key.Length > 0);
                bool isOfTheBay = group != null;
                if (!isOfTheBay) groups.Add(group = new TacSimRigGroup { HullId = ship.Key, Ship = TacSimBayDesk.Said(ship.First(), "hull_name") });
                foreach (var row in ship.OrderBy(row => row.Int("slot")).ThenBy(row => row.Str("mark", string.Empty), StringComparer.Ordinal))
                {
                    var card = CardOf(row, frame, passed, termEnded);
                    // In the bay that the server told, a rig that it has on no place has none, whatever number its lease once had.
                    if (!isOfTheBay && !IsGone(row)) card.Place = PlaceName(row, null);
                    group.Cards.Add(card);
                }
            }
            return groups;
        }

        /// <param name="count">How many places the bay has, or null while nobody told. The number of a rig can be higher than that.</param>
        private static string PlaceName(JsonNode row, int? count)
        {
            int slot = row["slot"].IsNumber ? row.Int("slot") : 0;
            return slot <= 0 ? null : slot <= count ? $"Place {slot} of {count}" : $"Place {slot}";
        }

        private static TacSimRigEntry PlaceOf(JsonNode slot)
        {
            string holder = slot.Str("holder", string.Empty);
            return new TacSimRigEntry
            {
                Mark = holder == "empty" ? null : slot.Str("mark", null), IsEmpty = holder == "empty",
                // `own` comes here when the list of the rigs was cut and has no row for it.
                Beside = holder switch { "empty" => Empty, "other" => Taken, "unlisted" => Unlisted, "own" => "yours", _ => TacSimFeedWords.Unknown },
            };
        }

        // ---- One rig ------------------------------------------------------------------------------------------------------------

        /// <summary>The lease is over and the rig somebody else's by now, so the server tells nothing of it.</summary>
        private static bool IsGone(JsonNode row) => new[] { "where", "charge_pct", "hopper_kg", "posture" }.All(key => row.ContainsKey(key) && row[key].IsNull);

        internal static TacSimRigEntry CardOf(JsonNode row, JsonNode frame, double passed, bool termEnded)
        {
            var card = new TacSimRigEntry { IsOwn = true, Mark = row.Str("mark", TacSimFeedWords.Unknown) };
            if (!IsGone(row))
            {
                string where = row["where"].Str("text", null);
                card.Beside = string.IsNullOrEmpty(where) ? "where it is, is unknown" : TacSimOwnTime.Said(where, frame.Long("now_utc", 0));
                bool knowsCharge = row["charge_pct"].IsNumber;
                card.Gauges.Add(new TacSimRigGauge { Name = "Charge", Figure = knowsCharge ? $"{row.Int("charge_pct")}%" : null, Share = knowsCharge ? row.Int("charge_pct") / 100f : (float?)null });
                long? load = Number(row, "hopper_kg"), most = Number(row, "hopper_capacity_kg");
                // One that is built without a hopper has no bar for it.
                if (most != 0L)
                    card.Gauges.Add(new TacSimRigGauge
                    {
                        Name = "Hopper", Figure = load == null ? null : most == null ? $"{Tonnes(load.Value)} t" : $"{Tonnes(load.Value)} of {Tonnes(most.Value)} t", Share = load == null || most == null ? (float?)null : (float)load.Value / most.Value,
                    });
                card.Rows.Add(("Posture with nobody at its controls", row["posture"].Kind == JsonKind.String ? TacSimFeedWords.Capital(row.Str("posture")) : TacSimFeedWords.Unknown, null));
            }
            PutLease(card, row, frame, passed, termEnded);
            return card;
        }

        private static long? Number(JsonNode row, string key) => row[key].IsNumber ? row.Long(key) : (long?)null;
        private static string Tonnes(long kg) => (kg / 1000.0).ToString("#,##0.##", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>In the order in which the command `+tv` says it.</summary>
        private static void PutLease(TacSimRigEntry card, JsonNode row, JsonNode frame, double passed, bool termEnded)
        {
            if (row.Str("standing") == "title")
            {
                card.Rows.Add(("Lease", "yours by title, no lease", null));
                return;
            }
            string deposit = Number(row, "deposit_minor") is { } held ? TacSimKitWords.Credits(held) : TacSimFeedWords.Unknown;
            card.Rows.Add(("Lease", Number(row, "fee_minor") is { } fee ? TacSimKitWords.Credits(fee) : TacSimFeedWords.Unknown, $"with a deposit of {deposit}"));
            if (row.Bool("lease_ended")) card.Note = "Its lease has ended: hand it back.";
            else if (row.Str("status") == "forfeit") card.Note = "Its deposit is forfeit: hand it back.";
            else if (termEnded && HasEnded(row, frame, passed)) (card.Note, card.Warns) = (row.Bool("past_term") ? OneMoreHasEnded : TermHasEnded, true);
            else if (row.Bool("past_term")) (card.Note, card.Warns) = ($"Past its term: you owe {(Number(row, "owed_minor") is { } owed ? TacSimKitWords.Credits(owed) : "an unknown sum")} at your next lease or return.", true);
            else
            {
                bool isKnown = row["lease_ended"].Kind == JsonKind.Bool && row["past_term"].Kind == JsonKind.Bool && row["remaining_term_ic_secs"].IsNumber;
                long left = isKnown ? Math.Max(0L, row.Long("remaining_term_ic_secs") - (TacSimIcRate.IsStopped ? 0L : (long)(passed * TacSimIcRate.Now))) : 0L;
                var (words, quiet) = !isKnown ? (TacSimFeedWords.Unknown, null) : left == 0L ? ("at any moment now", null) : SpanOf(left);
                card.Rows.Add(("Runs out in", words, quiet));
            }
        }

        /// <summary>`6 d 23 h` and `(167 game days)`.</summary>
        private static (string, string) SpanOf(long gameSeconds)
        {
            string both = TacSimPortActs.Left(gameSeconds);
            int at = both.IndexOf(" left (", StringComparison.Ordinal);
            return (both.Substring(0, at), both.Substring(at + 6));
        }

        /// <summary>Whether it was the term of this rig: of several, the others still run.</summary>
        private static bool HasEnded(JsonNode row, JsonNode frame, double passed)
        {
            var alone = JsonNode.NewObject();
            var rows = JsonNode.NewArray();
            rows.Add(row);
            alone["rows"] = rows;
            // The client asks a second after the end, and the two clocks of the page begin in the same frame.
            return TacSimSquadFeeds.NextTermEnd(new PortSectionView(PortSectionState.Data, alone, frame)) is { } next && next - 1.0 <= passed + 0.5;
        }

        // ---- Without a rig --------------------------------------------------------------------------------------------------------

        /// <summary>The least that a lease costs. It is a fact about the price, and names no design.</summary>
        internal static string PriceOf(JsonNode rigs)
        {
            var offers = rigs["lease_offers"].AsArray();
            // Without the price of each nobody knows which is the least.
            if (offers == null || offers.Count == 0 || !offers.TrueForAll(one => one["fee_minor"].IsNumber && one["term_ic_days"].IsNumber)) return NoPrice;
            var least = offers.OrderBy(one => one.Long("fee_minor")).First();
            return $"A lease costs from {TacSimKitWords.Credits(least.Long("fee_minor"))} for {TacSimPortActs.Term(least["term_ic_days"])}{(Number(least, "deposit_minor") > 0L ? ", with a deposit" : string.Empty)}.";
        }

        /// <summary>What stands over the rigs, a line each: why the server tells of no bay, and that there is no rig or that there can be more.</summary>
        internal static List<string> LinesOf(JsonNode rigs, JsonNode frame)
        {
            var lines = new List<string>();
            bool isListed = rigs["rows"].IsArray;
            if (!isListed) lines.Add(TacSimFeedWords.UnknownList);
            else if (rigs.Bool("record_unreadable")) lines.Add("A record cannot be read, so there can be more.");
            if (TacSimFeedWords.CutLine(rigs) is { } cut) lines.Add(cut);
            if (lines.Count == 0 && TacSimFeedWords.Rows(rigs).Count == 0) lines.Add($"{NoRig} {PriceOf(rigs)}");
            if (!rigs["bay"].IsObject) lines.Add(rigs.Str("bay_blocked_text", null) is { Length: > 0 } why ? TacSimOwnTime.Said(why, frame.Long("now_utc", 0)) : NoBay);
            return lines;
        }

        // ---- The way to the bay -----------------------------------------------------------------------------------------------------

        /// <summary>
        /// What brings the player to the vehicle bay, or null where nothing does. Aboard the ship whose bay it is alone, and not in an encounter, in a docking or
        /// in a pod: the server takes its command in the hold, and from every other room the character walks there.
        /// </summary>
        /// <param name="isHeld">The ship is in an encounter or docks.</param>
        internal static string WayToBay(JsonNode rigs, MushRoomView room, bool isHeld)
        {
            var here = room?.TacSim;
            string bay = BayHullOf(rigs);
            if (isHeld || bay.Length == 0 || here == null || here.Mode != "interior" || here.SimInPod || here.RoomTemplateId == "bay" || TacSimTradeAndShipState.NormalizeHullRef(here.HullId) != bay) return null;
            return here.RoomTemplateId == "hold" ? TacSimFieldAndRigsCommands.BuildTvBayCommand(true) : "action:goto_bay";
        }
    }
}
