using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Arena;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the cards of the order, the detachment and the squad say. Plain data, out of a frame and of what was answered here.</summary>
    internal static class TacSimSquadWords
    {
        internal const string PracticeHead = "Practice detachment", PairHead = "The machine of your pod pair", SquadsHead = "Squads", Unread = "cannot be read", YouLead = "you lead", NobodyLeads = "nobody leads",
            TheyHoldFire = "They hold fire", NothingOrdered = "Nothing ordered from here yet.", NotAnswered = "not answered", Me = "me", AMachine = "a machine",
            HoldMeans = "fires nothing", AdvanceMeans = "no fire on the way", WhatTheyFind = "what they find", DefaultPlace = "Advance to", DefaultUnit = "Support";

        // ---- The order to me ---------------------------------------------------------------------------------

        internal static string OrderFrom(ArenaDetachmentOrder order) => $"Order from {order.From}";
        internal static string Answered(ArenaDetachmentOrder order) => order.Response switch { "wilco" => "you answered Wilco", "negative" => "you answered Negative", _ => NotAnswered };

        // ---- A detachment ------------------------------------------------------------------------------------

        internal static ArenaDetachmentSlot LeaderOf(ArenaDetachmentState all) => all.Slots.FirstOrDefault(slot => slot.Slot == all.LeaderSlot);

        internal static string Leads(ArenaDetachmentState all, string own) => LeaderOf(all) is not { } leader ? NobodyLeads : leader.Callsign == own ? YouLead : $"{leader.Pilot ?? leader.Callsign} leads";

        /// <summary>Behind the callsign of a slot, from the longest words to the shortest: a slot is one line, and the last ones have room in it.</summary>
        /// <param name="ordered">What was ordered from here and went out, or null.</param>
        internal static IEnumerable<string> Slot(ArenaDetachmentSlot slot, bool isOwn, bool isLeader, string ordered)
        {
            if (ordered != null && !isOwn)
            {
                yield return $"ordered: {ordered}";
                yield return ordered;
            }
            else yield return isOwn ? "you" : isLeader ? "leader" : slot.Pilot ?? AMachine;
        }

        /// <summary>Who gets the next order, with the whole name of the pilot: `to RE · Margit Søndergaard-Achebe`.</summary>
        internal static string To(ArenaDetachmentSlot slot) => slot == null ? "to all" : $"to {slot.Callsign} · {slot.Pilot ?? AMachine}";

        // ---- A squad -----------------------------------------------------------------------------------------

        internal static string Head(TacSimFightFrame.Orders command) => command.Squads.Count == 0 ? PairHead : command.Squads.Count == 1 ? $"Squad {command.Squads[0].Id}" : SquadsHead;

        /// <summary>`to red-2: RC, RR`. The server sends an order to these and to nobody else.</summary>
        internal static string To(TacSimFightFrame.Orders command, string picked)
        {
            if (command.Squads.Count == 0) return $"to {command.Wingman}";
            var squad = command.Squads.FirstOrDefault(one => one.Id == picked);
            return $"to {squad?.Id ?? "all"}: {string.Join(", ", squad?.Units ?? command.Squads.SelectMany(one => one.Units))}";
        }

        /// <summary>The same for what is picked now, without the units: `to all`, `to RE`, `to red-2`.</summary>
        internal static string ToNow(TacSimFight fight)
        {
            if (fight.Detachment is { } all) return $"to {all.Slots.FirstOrDefault(slot => Number(slot) == fight.SlotPicked)?.Callsign ?? "all"}";
            return fight.Frame.Command is { } command ? To(command, fight.SquadPicked).Split(':')[0] : "to all";
        }

        // ---- Lists -------------------------------------------------------------------------------------------

        /// <summary>
        /// Whom the ordered ones can support: the player, then the units that the card knows, then friends on the sensors. In a detachment the server takes its
        /// members alone. They stand as they come, and none is marked. Who gets the order is not among them where a slot, a squad or the one machine is picked: the
        /// server makes an order to support oneself into one to engage.
        /// </summary>
        internal static IReadOnlyList<TacSimKitChoice> Support(TacSimFight fight)
        {
            var (frame, all) = (fight.Frame, fight.Detachment);
            var found = new List<TacSimKitChoice> { new TacSimKitChoice(frame.Callsign, Me, frame.Callsign) };
            void Add(string callsign, string aside)
            {
                if (found.All(one => one.Id != callsign)) found.Add(new TacSimKitChoice(callsign, callsign, aside));
            }
            if (all != null)
            {
                foreach (var slot in all.Slots.Where(slot => Number(slot) != fight.SlotPicked)) Add(slot.Callsign, slot.Pilot ?? AMachine);
                return found;
            }
            var squads = frame.Command?.Squads ?? Array.Empty<TacSimFightFrame.Squad>();
            var ordered = (squads.FirstOrDefault(squad => squad.Id == fight.SquadPicked)?.Units ?? squads.SelectMany(squad => squad.Units)).ToList();
            bool isPicked = squads.Any(squad => squad.Id == fight.SquadPicked);
            if (frame.Command?.Wingman is { } wingman) ordered.Add(wingman);
            foreach (string unit in squads.SelectMany(squad => squad.Units)) Add(unit, AMachine);
            foreach (var one in fight.Contacts.Where(one => one.Side == TacSimFightSide.Friend && !one.IsWreck)) Add(one.Name, TacSimFightWords.Machine(one.UnitType));
            if (isPicked || ordered.Count == 1) found.RemoveAll(one => ordered.Contains(one.Id));
            return found;
        }

        internal static IReadOnlyList<TacSimKitChoice> Places(TacSimFight fight) => (fight.Ground?.Places ?? Array.Empty<TacSimFightMapData.Place>()).Select(place => new TacSimKitChoice(place.Letter, $"{place.Letter}  {place.Name}")).ToList();

        internal static string Number(ArenaDetachmentSlot slot) => slot.Slot.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// What came of the orders that went out from here. The server tells no standing order, only a line for each, and the log has all of them whole.
    /// The line is known by how it begins and never by being the next one: many other answers have the same tag.
    /// </summary>
    internal sealed class TacSimSquadAnswers
    {
        private const string Ordered = "Ordered ", Released = "Released ", Sent = "Order sent", OfSquad = "Squad ", RunOut = "has run out", Mine = ": your ", Release = "release", ErrorTopic = "error";
        /// <summary>The tags of the arena and of a detachment.</summary>
        private static readonly string[] Topics = { "arena", "arena-notice", "tacsim.detachment", "sortie" };

        private readonly Dictionary<string, string> _said = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _ordered = new Dictionary<string, string>();
        private string _newest;
        private (string To, string What, string Whole)? _asked;

        internal void Forget()
        {
            _said.Clear();
            _ordered.Clear();
            (_newest, _asked) = (null, null);
        }

        /// <summary>An order went to a detachment. What it asked for is said only when the server took it.</summary>
        /// <param name="to">The callsign of the slot, or null for all.</param>
        /// <param name="what">The one word of it, as `engage`.</param>
        /// <param name="whole">As it went out, from that word on.</param>
        internal void Went(string to, string what, string whole) => _asked = (to, what, Plainly(whole));

        /// <summary>`ENGAGE BA HOLD FIRE` as `engage BA, holding fire`. Names of units and places keep their letters.</summary>
        internal static string Plainly(string whole)
        {
            const string hold = " HOLD FIRE";
            bool holds = whole.EndsWith(hold, StringComparison.Ordinal);
            string[] words = (holds ? whole.Substring(0, whole.Length - hold.Length) : whole).Split(' ');
            words[0] = words[0].ToLowerInvariant();
            if (words[0] == "screen" && words.Length > 1 && int.TryParse(words[1], out int heading)) words[1] = heading.ToString("000", CultureInfo.InvariantCulture) + "°";
            return string.Join(" ", words) + (holds ? ", holding fire" : string.Empty);
        }

        /// <returns>Whether a card has something else to say now.</returns>
        internal bool Hear(in TacSimLogLine line, TacSimFightFrame frame)
        {
            // The arena has a source of its own. What a player says has another.
            if (!(line.Source is LogSource.System or LogSource.Fight)) return false;
            // What was refused never went out, so the next answer is not about it.
            if (line.Topic == ErrorTopic) _asked = null;
            if (Array.IndexOf(Topics, line.Topic) < 0) return false;
            string words = line.Plain;
            if (words.StartsWith(Sent, StringComparison.Ordinal))
            {
                string to = _asked?.To, what = _asked?.What, whole = _asked?.Whole;
                _asked = null;
                _newest = what == null ? $"{Sent}." : $"{Sent} to {to ?? "all"}: {whole}.";
                if (what == null) return true;
                if (to == null) _ordered.Clear();
                // A release gives them back to their minds: then nothing is ordered.
                if (what == Release) _ordered.Remove(to ?? string.Empty);
                else _ordered[to ?? string.Empty] = what;
                if (what == Release && to != null && _ordered.ContainsKey(string.Empty)) _ordered[to] = null;
                return true;
            }
            string whom = words.StartsWith(Ordered, StringComparison.Ordinal) ? words.Substring(Ordered.Length) : words.StartsWith(Released, StringComparison.Ordinal) ? words.Substring(Released.Length) : null;
            if (whom != null)
            {
                int end = whom.IndexOf(" to ", StringComparison.Ordinal);
                if (end < 0) return false;
                Keep(whom.Substring(0, end).Split(new[] { ", ", " and " }, StringSplitOptions.RemoveEmptyEntries), words);
                return true;
            }
            if (!words.StartsWith(OfSquad, StringComparison.Ordinal) || !words.Contains(RunOut) || words.IndexOf(':') is var colon && colon < 0) return false;
            string squad = words.Substring(OfSquad.Length, colon - OfSquad.Length);
            // One of another squad is nothing that was ordered from here.
            if (!words.Contains(Mine) && frame?.Command?.Squads.Any(one => one.Id == squad) != true) return false;
            Keep(new[] { squad }, words);
            return true;
        }

        private void Keep(IEnumerable<string> whom, string words)
        {
            foreach (string one in whom) _said[one] = words;
            _newest = words;
        }

        /// <summary>What was ordered of a unit of a detachment and went out, or null.</summary>
        internal string OrderedOf(string callsign) => _ordered.TryGetValue(callsign, out string one) ? one : _ordered.TryGetValue(string.Empty, out string all) ? all : null;

        /// <summary>The last answer about this squad, or the last of all.</summary>
        internal string Of(string squad) => squad == null ? _newest : _said.TryGetValue(squad, out string words) ? words : null;

        /// <summary>
        /// The answer on two lines: whom and what, up to the colon, and how long it stands, which is the last sentence of the server. What it does between them is on
        /// the buttons, and in the log. One without a colon, and the end of an order, stand whole.
        /// </summary>
        internal static (string First, string Second) Lines(string words)
        {
            if (string.IsNullOrEmpty(words)) return (null, null);
            bool isOrder = words.StartsWith(Ordered, StringComparison.Ordinal), isRelease = words.StartsWith(Released, StringComparison.Ordinal);
            int colon = words.IndexOf(':');
            if (!isOrder && !isRelease || colon < 0) return (words, null);
            string first = words.Substring(0, colon) + ".";
            int last = words.TrimEnd('.').LastIndexOf(". ", StringComparison.Ordinal);
            return (first, isOrder && last > colon ? words.Substring(last + 2) : null);
        }
    }
}
