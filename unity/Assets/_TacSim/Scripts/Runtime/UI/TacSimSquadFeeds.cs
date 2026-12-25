using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>A button of a row, with the command that it sends.</summary>
    internal sealed class TacSimAct
    {
        public string Label;
        /// <summary>False when the act is not for this player: then there is no button.</summary>
        public bool Offered = true;
        /// <summary>Why the button is off, or null. Plain text.</summary>
        public string Reason;
        /// <summary>Null while the button is off.</summary>
        public string Command;
        /// <summary>
        /// What an act does that ends or spends something. It takes a second press and goes out once. Null for another.
        /// </summary>
        public string Names;
        /// <summary>For a button of the window alone, which sends nothing.</summary>
        public Action Local;

        public bool IsOn => Command != null || Local != null;

        public static TacSimAct From(string label, PortGateButton gate, string command, string names = null)
        {
            string reason = gate.Reason;
            if (gate.Interactable && string.IsNullOrEmpty(command)) reason = "The server did not say which one it is.";
            bool on = gate.Interactable && !string.IsNullOrEmpty(command);
            return new TacSimAct { Label = label, Offered = gate.Offered, Reason = reason, Command = on ? command : null, Names = names };
        }

        /// <summary>One that has no gate: the server answers it.</summary>
        public static TacSimAct Free(string label, string command) => string.IsNullOrEmpty(command)
            ? Off(label, "The server did not say which one it is.")
            : new TacSimAct { Label = label, Command = command };

        public static TacSimAct Off(string label, string reason) => new TacSimAct { Label = label, Reason = reason };

        /// <summary>An act of a desk.</summary>
        public static TacSimAct Of(TacSimBayAct act) => From(act.Label.ToUpperInvariant(), act.Gate, act.Command, act.Twice ? act.Names : null);
    }

    /// <summary>A row of a list: its words, which are rich text, and its buttons.</summary>
    internal sealed class TacSimActCard
    {
        public string Text;
        public readonly List<TacSimAct> Acts = new List<TacSimAct>();
        /// <summary>Buttons of the window that belong to it and stand somewhere else. Their reasons stand here too.</summary>
        public readonly List<TacSimAct> Elsewhere = new List<TacSimAct>();

        public TacSimActCard(string text, params TacSimAct[] acts)
        {
            Text = text;
            Acts.AddRange(acts.Where(act => act.Offered));
        }

        /// <summary>Why buttons are off, each reason once, after the names of its buttons. Plain text.</summary>
        public List<string> WhyOff() => Acts.Concat(Elsewhere)
            .Where(act => act.Offered && !act.IsOn && !string.IsNullOrEmpty(act.Reason))
            .GroupBy(act => act.Reason)
            .Select(same => $"{string.Join(", ", same.Select(act => act.Label).Distinct())}: {same.Key}")
            .ToList();
    }

    /// <summary>
    /// What the windows show of the parties, the fields, the rigs and the billets (doc 53 unit CL.38a), from `party` and
    /// `port.operations`, and of the homes (CL.56), from `home`. The server decides what a player may do. **The name of a party and the role of a member are words
    /// that somebody wrote: they are shown, and nothing is read from them.** The twins are
    /// `web/src/lib/tacsim/squadFeeds.ts` and the terminal's `squad_desk/`.
    /// </summary>
    internal static class TacSimSquadFeeds
    {
        public const string PartyFeed = "party";
        public const string HomeFeed = "home";
        public const string OperationsFeed = "port.operations";
        private const string NotSaid = "The server did not say whether you can.";

        private static string Esc(string text) => MushProtocol.EscapeUnityRichText(text ?? string.Empty);
        private static string Of(JsonNode row, string key, string whenNull = "none") => TacSimFeedWords.Of(row, key, whenNull);
        private static List<JsonNode> Array(JsonNode list) => list.AsArray() ?? new List<JsonNode>();

        /// <summary>
        /// The line of a list, as <see cref="TacSimFeedWords.ListLine"/> has it. One in which a record cannot be read may have
        /// more rows, so it is never called empty.
        /// </summary>
        public static string ListLine(PortSectionView view, string empty) =>
            view.Notice == null && view.Data.Bool("record_unreadable")
                ? "A record cannot be read, so there can be more."
                : TacSimFeedWords.ListLine(view, empty);

        // ---- Parties ------------------------------------------------------------------------------------

        /// <summary>A person's name, plain. The game no longer has everybody whom a party or a home names.</summary>
        private static string NameOf(JsonNode person)
        {
            if (!person.ContainsKey("name")) return TacSimFeedWords.Unknown;
            return person["name"].IsNull ? "somebody who has left the game" : person.Str("name");
        }

        /// <summary>How long an invitation stands.</summary>
        private static string RunsOut(JsonNode row, JsonNode frame)
        {
            if (!row["expires_utc"].IsNumber || !frame["now_utc"].IsNumber) return $"runs out: {TacSimFeedWords.Unknown}";
            long left = row.Long("expires_utc") - frame.Long("now_utc");
            return left > 0 ? $"runs out in {Span(left)}" : "has run out";
        }

        internal static string Span(long seconds) => TacSimFeedWords.Ago(JsonNode.FromLong(0), seconds);

        public static List<TacSimActCard> InvitationCards(PortSectionView view)
        {
            var cards = new List<TacSimActCard>();
            foreach (var row in TacSimFeedWords.Rows(view.Data))
            {
                string id = row["party"].Str("id");
                cards.Add(new TacSimActCard(
                    $"<color=#66FFCC><b>INVITE #{Of(row["party"], "id")}</b></color> <b>{Of(row["party"], "name")}</b> · from {Esc(NameOf(row["from"]))}, {RunsOut(row, view.Frame)}",
                    TacSimAct.From("ACCEPT", PortGateButton.From(row, "can_accept"), TacSimSquadAndLogCommands.BuildPartyAcceptCommand(id)),
                    TacSimAct.From("DECLINE", PortGateButton.From(row, "can_decline"), TacSimSquadAndLogCommands.BuildPartyDeclineCommand(id))));
            }
            return cards;
        }

        /// <summary>
        /// A card for each party, and below it one for each member and each person invited. The boxes under the list act on the
        /// party that <paramref name="chosen"/> names, and <paramref name="choose"/> names another.
        /// </summary>
        public static List<TacSimActCard> PartyCards(PortSectionView view, string chosen, Action<string> choose)
        {
            var cards = new List<TacSimActCard>();
            foreach (var row in TacSimFeedWords.Rows(view.Data))
            {
                string id = row.Str("id", string.Empty);
                string state = row.Str("state") == "locked" ? "locked to a job" : Of(row, "state");
                string color = row.Str("state") == "locked" ? "#FFBB55" : "#66EEAA";
                string known = row["members"].IsArray ? string.Empty : $"\nMembers: {TacSimFeedWords.Unknown}";
                if (!row["invited"].IsArray) known += $"\nPending invites: {TacSimFeedWords.Unknown}";
                var card = new TacSimActCard(
                    $"<b>#{Of(row, "id")} {Of(row, "name")}</b>  <color={color}>[{state.ToUpperInvariant()}]</color> · Lead: <b>{Esc(NameOf(row["leader"]))}</b>{known}",
                    new TacSimAct { Label = id == chosen ? "TARGET" : "SELECT", Local = () => choose(id) },
                    TacSimAct.From("LEAVE", PortGateButton.From(row, "can_leave"), PartyCommand("leave", id), "leaves the party."),
                    TacSimAct.From("DISBAND", PortGateButton.From(row, "can_disband"), PartyCommand("disband", id), "disbands the party for good."));
                card.Elsewhere.Add(Invite(row));
                card.Elsewhere.Add(SetRole(row));
                cards.Add(card);
                foreach (var who in Array(row["members"]))
                {
                    string role = who["role"].IsNull && who.ContainsKey("role") ? string.Empty : $" <color=#66EECC>[{Of(who, "role")}]</color>";
                    cards.Add(new TacSimActCard(
                        $"      {Esc(NameOf(who))}{role}",
                        TacSimAct.From("REMOVE", PortGateButton.From(who, "can_kick"), OnPerson("kick", id, who), $"removes {NameOf(who)} from the party.")));
                }
                foreach (var who in Array(row["invited"]))
                {
                    cards.Add(new TacSimActCard(
                        $"      <color=#FFCC66>Invited:</color> {Esc(NameOf(who))}, {RunsOut(who, view.Frame)}",
                        TacSimAct.From("UNINVITE", PortGateButton.From(row, "can_uninvite"), OnPerson("uninvite", id, who))));
                }
            }
            return cards;
        }

        /// <summary>Whether somebody can be invited to this party. The box beside the button names whom.</summary>
        public static TacSimAct Invite(JsonNode party) =>
            TacSimAct.From("INVITE", PortGateButton.From(party, "can_invite"), PartyCommand("invite", party.Str("id")));

        public static TacSimAct SetRole(JsonNode party) =>
            TacSimAct.From("SET ROLE", PortGateButton.From(party, "can_set_role"), PartyCommand("role", party.Str("id")));

        private static string PartyCommand(string verb, string partyId)
        {
            string id = TacSimSquadAndLogCommands.StripNumericId(partyId);
            return id.Length == 0 ? string.Empty : $"+party/{verb} {id}";
        }

        private static string OnPerson(string verb, string partyId, JsonNode person)
        {
            string party = PartyCommand(verb, partyId);
            string who = TacSimSquadAndLogCommands.StripNumericId(person.Str("id"));
            return party.Length == 0 || who.Length == 0 ? string.Empty : $"{party} #{who}";
        }

        /// <summary>In how many real seconds the next invitation of these two lists runs out, or null.</summary>
        public static double? NextExpiry(JsonNode parties, JsonNode invitations, JsonNode frame)
        {
            var rows = TacSimFeedWords.Rows(parties).SelectMany(party => Array(party["invited"])).Concat(TacSimFeedWords.Rows(invitations));
            return Soonest(rows.Where(row => row["expires_utc"].IsNumber).Select(row => (double)(row.Long("expires_utc") - frame.Long("now_utc"))));
        }

        /// <summary>When to ask again: a second after the first of these times that has not passed, or null.</summary>
        internal static double? Soonest(IEnumerable<double> left)
        {
            var next = left.Where(secs => secs > 0).ToList();
            return next.Count > 0 ? next.Min() + 1 : (double?)null;
        }

        /// <summary>The words of a box that the feed shows once the server has taken them: the name of a new party.</summary>
        public static List<string> CreatedParties(string name, JsonNode parties) =>
            TacSimFeedWords.Rows(parties).FindAll(party => party.Str("name") == name).ConvertAll(party => party.Str("id"));

        private static bool IsSomebody(JsonNode person, string typed) =>
            person.Str("id") == typed || string.Equals(person.Str("name"), typed, StringComparison.OrdinalIgnoreCase);

        /// <summary><paramref name="words"/> is what `+party/invite` got: the party's number and whom.</summary>
        public static List<string> InvitedPeople(string words, JsonNode parties) => NamedIn(words, parties, "id", "invited");

        /// <summary><paramref name="words"/> is the number of a party or of a home, and whom somebody typed.</summary>
        private static List<string> NamedIn(string words, JsonNode list, string id, string people)
        {
            int at = words.IndexOf(' ');
            var found = TacSimFeedWords.Rows(list).Find(row => row.Str(id) == words.Substring(0, at)) ?? JsonNode.Null;
            return Array(found[people]).FindAll(who => IsSomebody(who, words.Substring(at + 1))).ConvertAll(who => who.Str("id"));
        }

        /// <summary><paramref name="words"/> is what `+party/role` got: the party's number, whom, `=` and the role.</summary>
        public static List<string> GivenRoles(string words, JsonNode parties)
        {
            int at = words.IndexOf(' ');
            int isAt = words.IndexOf('=');
            var party = TacSimFeedWords.Rows(parties).Find(row => row.Str("id") == words.Substring(0, at)) ?? JsonNode.Null;
            return Array(party["members"])
                .FindAll(who => IsSomebody(who, words.Substring(at + 1, isAt - at - 1)) && who.ContainsKey("role") && who.Str("role", string.Empty) == words.Substring(isAt + 1))
                .ConvertAll(who => who.Str("id"));
        }

        // ---- Homes --------------------------------------------------------------------------------------

        /// <summary>
        /// A card for each home, and below it one for each guest. The box under the list lets somebody into the home that
        /// <paramref name="chosen"/> names, and <paramref name="choose"/> names another.
        /// </summary>
        public static List<TacSimActCard> HomeCards(JsonNode homes, string chosen, Action<string> choose)
        {
            var cards = new List<TacSimActCard>();
            foreach (var row in TacSimFeedWords.Rows(homes))
            {
                string id = row.Str("tenancy_id", string.Empty);
                string title = $"<b>{Of(row, "property")} (#{Of(row, "tenancy_id")})</b>";
                if (row.Bool("is_under_review"))
                {
                    cards.Add(new TacSimActCard($"{title} <color=#FFBB55>[UNDER REVIEW]</color>\nStaff have to repair the records of this home. Until then only they get in, and no rent is taken."));
                    continue;
                }
                string status = Of(row, "status").Replace('_', ' ').ToUpperInvariant();
                string guests = row["guests"].IsArray ? $"{Array(row["guests"]).Count} of {Of(row, "max_guests")}" : TacSimFeedWords.Unknown;
                var card = new TacSimActCard(
                    $"{title} <color=#66EEAA>[{status}]</color>\n{string.Join("\n", HomeLines(row))}\nGuests: {guests}",
                    new TacSimAct { Label = id == chosen ? "TARGET" : "SELECT", Local = () => choose(id) },
                    MoveOut(row));
                card.Elsewhere.Add(Admit(row));
                cards.Add(card);
                foreach (var who in Array(row["guests"]))
                {
                    cards.Add(new TacSimActCard($"      <color=#FFCC66>Guest:</color> {Esc(NameOf(who))}",
                        TacSimAct.Free("SEND AWAY", TacSimHomeCommands.BuildGuestRemoveCommand(who.Str("id"), id))));
                }
            }
            return cards;
        }

        private static List<string> HomeLines(JsonNode row)
        {
            string tenants = row["tenants"].IsArray ? Esc(string.Join(", ", Array(row["tenants"]).Select(NameOf))) : TacSimFeedWords.Unknown;
            var lines = new List<string> { $"Tenants: {tenants}", $"Funding: {Funding(row["funding"])}" };
            var term = row["inspection"];
            if (!row.ContainsKey("inspection")) lines.Add($"Inspection: {TacSimFeedWords.Unknown}");
            else if (!term.IsNull) lines.Add($"Inspection: {Of(term["who"], "name", "somebody who is gone")} ({Of(term, "when").Replace('_', ' ')})");
            if (row["is_with_staff"].Kind != JsonKind.Bool) lines.Add($"Whether staff were asked to decide: {TacSimFeedWords.Unknown}");
            else if (row.Bool("is_with_staff")) lines.Add("<color=#FFCC66>Staff were asked to decide. Nothing else will happen on its own.</color>");
            return lines;
        }

        /// <summary>Who carries the home, as `+home` says it. The amount and the date of a rent are in `port.finance`.</summary>
        private static string Funding(JsonNode funding)
        {
            string Number(string key) => funding.ContainsKey(key) && funding[key].IsNull ? "none yet" : $"#{Of(funding, key)}";
            string kind = funding.Str("kind");
            if (kind == "exact") return $"exact, contract {Number("contract_id")}, rent obligation {Number("obligation_id")}";
            return kind == "abstract" ? $"abstract, {Of(funding, "standing")}" : TacSimFeedWords.Unknown;
        }

        private static TacSimAct MoveOut(JsonNode row)
        {
            // Nobody gives up what they were not told of (Q-53-7).
            if (row["leaving_ends_it_for_all"].Kind != JsonKind.Bool)
                return TacSimAct.Off("MOVE OUT", "The server did not say whether it ends the home for everybody.");
            var act = TacSimAct.Free("MOVE OUT", TacSimHomeCommands.BuildHomeLeaveCommand(row.Str("tenancy_id")));
            string all = row.Bool("leaving_ends_it_for_all") ? " and ends the home for everybody" : string.Empty;
            act.Names = $"moves you out of {row.Str("property", TacSimFeedWords.Unknown)} (#{row.Str("tenancy_id")}) for good{all}.";
            return act;
        }

        /// <summary>Whether somebody can be let into this home. The box beside the button names whom.</summary>
        public static TacSimAct Admit(JsonNode home) =>
            TacSimAct.From("ADMIT", PortGateButton.From(home, "can_admit_guest"), TacSimHomeCommands.BuildHomeLeaveCommand(home.Str("tenancy_id")));

        /// <summary>
        /// The home that the box acts on: the one that was chosen, or the only one. Nobody gets a key to a home that the player
        /// did not mean.
        /// </summary>
        public static JsonNode TargetHome(JsonNode homes, string chosen)
        {
            var rows = TacSimFeedWords.Rows(homes).FindAll(home => !home.Bool("is_under_review"));
            return rows.Count == 1 ? rows[0] : rows.Find(home => home.Str("tenancy_id") == chosen) ?? JsonNode.Null;
        }

        /// <summary>The places that let the player in. The server says nothing more of them.</summary>
        public static List<TacSimActCard> GuestCards(JsonNode places) =>
            TacSimFeedWords.Rows(places).ConvertAll(row => new TacSimActCard($"<b>{Of(row, "property")}</b>: you are a guest here."));

        /// <summary><paramref name="words"/> is the home's number and whom the player let in.</summary>
        public static List<string> AdmittedGuests(string words, JsonNode homes) => NamedIn(words, homes, "tenancy_id", "guests");

        // ---- Fields -------------------------------------------------------------------------------------

        private static string Signed(JsonNode delta) =>
            delta.IsNumber ? delta.AsLong().ToString("+0;-0;0", CultureInfo.InvariantCulture) : TacSimFeedWords.Unknown;

        /// <summary>What a void would cancel.</summary>
        public static TacSimActCard VoidCard(JsonNode offer)
        {
            string count = Of(offer, "change_count");
            var lines = new List<string>
            {
                $"<color=#FF6E7A><b>Your party fired on a friend.</b> A void cancels {count} {(count == "1" ? "change" : "changes")} of standing. Yours:</color>"
            };
            if (!offer["changes"].IsArray) lines.Add(TacSimFeedWords.Unknown);
            foreach (var change in Array(offer["changes"]))
            {
                string effects = change["effects"].IsArray
                    ? string.Join(", ", Array(change["effects"]).Select(e => $"{Of(e, "faction_name", "a faction that hides itself")} {Signed(e["delta"])}"))
                    : TacSimFeedWords.Unknown;
                lines.Add($"Field #{Of(change, "ordinal")} on {Of(change, "port_name")}, party {Of(change, "party")}: {effects}");
            }
            lines.Add("Your next command ends this offer, whatever it is.");
            return new TacSimActCard(string.Join("\n", lines),
                TacSimAct.From("VOID FRIENDLY FIRE", PortGateButton.From(offer, "can_void"), TacSimFieldAndRigsCommands.BuildFieldVoidCommand()));
        }

        /// <summary>A card for each field that holds a party of the player's, and for its leader one for each other party.</summary>
        public static List<TacSimActCard> FieldCards(PortSectionView fields)
        {
            var cards = new List<TacSimActCard>();
            foreach (var row in TacSimFeedWords.Rows(fields.Data))
            {
                string units = row["party_units"].IsArray
                    ? string.Join(" · ", Array(row["party_units"]).Select(UnitWords))
                    : $"Units of your party: {TacSimFeedWords.Unknown}";
                var others = Array(row["parties"]).FindAll(party => !party.Bool("is_own"));
                string parties = !row.ContainsKey("parties") ? $"\nThe other parties: {TacSimFeedWords.Unknown}"
                    : row["parties"].IsNull ? "\nThe leader of your party marks the others."
                    : others.Count == 0 ? "\nNo other party is on the ground." : string.Empty;
                cards.Add(new TacSimActCard(
                    $"<color=#FFCC66><b>Field #{Of(row, "ordinal")} is open on {Of(row, "port_name")}</b></color>\nYour party is <b>{Of(row, "party")}</b>; {Of(row, "party_count")} parties are on the ground.\n{units}{parties}"));
                cards.AddRange(others.Select(party => MarkCard(party, row, fields.Old)));
            }
            return cards;
        }

        private static string UnitWords(JsonNode unit)
        {
            var notes = new List<string>();
            if (unit.Bool("is_pilot")) notes.Add("you fly it");
            if (unit.Bool("is_aboard")) notes.Add("you are aboard");
            if (unit["arrived"].Kind != JsonKind.Bool) notes.Add($"arrived: {TacSimFeedWords.Unknown}");
            else if (!unit.Bool("arrived")) notes.Add("still on the way");
            string name = Of(unit, "unit_name");
            return notes.Count > 0 ? $"{name} ({string.Join(", ", notes)})" : name;
        }

        private static TacSimActCard MarkCard(JsonNode party, JsonNode field, bool old)
        {
            string letter = party.Str("party");
            string mark = Of(party, "mark", "no mark");
            string color = mark == "hostile" ? "#FF6E7A" : mark == "friendly" ? "#66EEAA" : "#8EB0CA";
            // With this, a cleared mark is hostile again.
            string stance = party.Bool("is_hostile_by_stance") ? ", which an organization of yours declared" : string.Empty;
            var gate = PortGateButton.From(party, "can_mark");
            TacSimAct Mark(string label, string word) => old && gate.Interactable
                ? TacSimAct.Off(label, "This list may be out of date, and the letters go with the field.")
                : TacSimAct.From(label, gate, TacSimFieldAndRigsCommands.BuildFieldMarkPartyCommand(field.Str("site"), field.Long("ordinal"), letter, word));
            return new TacSimActCard($"Party {Of(party, "party")}: <color={color}><b>{mark}</b></color>{stance}",
                Mark("HOSTILE", "hostile"), Mark("FRIENDLY", "friendly"), Mark("CLEAR MARK", "clear"));
        }

        /// <summary>The fields that are open, whoever is in them.</summary>
        public static string OpenFieldsLine(PortSectionView view)
        {
            var names = TacSimFeedWords.Rows(view.Data).ConvertAll(row => $"{Of(row, "port_name")} (field #{Of(row, "ordinal")})");
            string line = ListLine(view, "No field is open anywhere.");
            string open = names.Count > 0 ? $"Open fields: {string.Join(", ", names)}" : string.Empty;
            return open.Length > 0 && line != null ? $"{open}\n{Esc(line)}" : open + Esc(line);
        }

        /// <summary>
        /// Why no contact can be marked or fired on from the window, or null. Both open a field, and inside one the server
        /// refuses both.
        /// </summary>
        public static string NoContactAct(PortSectionView fields)
        {
            const string unknown = "It is not known whether you are in a field, and this opens one.";
            if (fields.Data == null || fields.Old || !fields.Data["rows"].IsArray) return unknown;
            if (TacSimFeedWords.Rows(fields.Data).Count > 0)
                return "This opens a field, and you are in one: mark a party of it, and fire from your cockpit.";
            return fields.Data.Bool("record_unreadable") ? unknown : null;
        }

        // ---- Rigs ---------------------------------------------------------------------------------------

        private static string Tonnes(long kg) => (kg / 1000.0).ToString("0.##", CultureInfo.InvariantCulture);

        /// <summary>Where the lease stands, in the order in which `+tv` says it.</summary>
        private static string LeaseWords(JsonNode row)
        {
            if (row.Str("standing") == "title") return "<color=#66EEAA>yours by title, no lease</color>";
            if (row.Bool("lease_ended")) return "<color=#FF6E7A>its lease has ended: hand it back</color>";
            if (row.Str("status") == "forfeit") return "<color=#FF6E7A>its deposit is forfeit: hand it back</color>";
            if (row.Bool("past_term")) return $"<color=#FFCC66>past its term: you owe {Of(row, "owed_text")} at your next lease or return</color>";
            bool known = row["lease_ended"].Kind == JsonKind.Bool && row["past_term"].Kind == JsonKind.Bool && row["remaining_term_ic_secs"].IsNumber;
            return known
                ? $"<color=#66EEAA>leased for {Span(row.Long("remaining_term_ic_secs"))} more (IC)</color>"
                : $"lease: {TacSimFeedWords.Unknown}";
        }

        /// <summary>Why a lease or a return is off while <see cref="Settles"/> is null.</summary>
        private const string Unsettled = "It is not known what Occator takes first for rigs past their term.";
        /// <summary>The same from the end of a term until the list has been read again.</summary>
        private const string TermEnded = "The term of a rig has ended since this list was read.";

        /// <summary>The name of a rig in a sentence. Nothing takes slot 0.</summary>
        private static string RigName(JsonNode row)
        {
            string mark = row.Str("mark", TacSimFeedWords.Unknown);
            int slot = row["slot"].IsNumber ? row.Int("slot") : 0;
            return slot > 0 ? $"rig {slot} ({mark})" : mark;
        }

        /// <summary>
        /// What a lease and a return settle before anything else, in plain words: what the player owes for each of their
        /// rigs past its term. Null when the list does not tell all of it. No sum: for a rig that the account cannot pay
        /// for, Occator takes the deposit and nothing from the account.
        /// </summary>
        private static string Settles(JsonNode rigs)
        {
            if (!rigs["rows"].IsArray || rigs.Bool("truncated") || rigs.Bool("record_unreadable")) return null;
            var each = new List<string>();
            foreach (var row in TacSimFeedWords.Rows(rigs))
            {
                // Null is the word for a rig that is held by title.
                if (row.ContainsKey("past_term") && row["past_term"].IsNull) continue;
                if (row["past_term"].Kind != JsonKind.Bool) return null;
                if (!row.Bool("past_term")) continue;
                if (row["owed_text"].Kind != JsonKind.String) return null;
                each.Add($"{row.Str("owed_text")} for {RigName(row)}");
            }
            return each.Count == 0
                ? string.Empty
                : $" First Occator takes what you owe for rigs past their term: {string.Join(", ", each)}. It keeps the deposit of each that your account cannot pay for.";
        }

        /// <summary>
        /// In how many real seconds the client asks for the rigs again: one second after the next term of a rig ends. For one
        /// that is past its term the sum grows then. A lease that is over and a rig that is held by title have none.
        /// </summary>
        public static double? NextTermEnd(PortSectionView rigs) => Soonest(TacSimFeedWords.Rows(rigs.Data)
            .Where(row => row["past_term"].Kind == JsonKind.Bool && !row.Bool("lease_ended") && row.Str("status") == "active")
            .Where(row => row["term_ends_ic"].IsNumber && row["terms_due"].IsNumber && rigs.Frame["now_ic"].IsNumber)
            .Where(row => row.Long("terms_due") == 0 || (row["leased_at_ic"].IsNumber && row.Long("terms_paid") > 0))
            .Select(row =>
            {
                double ends = row.Long("term_ends_ic");
                if (row.Long("terms_due") > 0) ends += row.Long("terms_due") * (ends - row.Long("leased_at_ic")) / row.Long("terms_paid");
                return (ends - rigs.Frame.Long("now_ic")) / TacSimVoidOffer.IcRate;
            }));

        /// <summary>What a return comes to, or null when the server did not say all of it. Plain text.</summary>
        private static string ReturnNames(string rig, JsonNode terms)
        {
            if (terms["is_write_off"].Kind != JsonKind.Bool || !terms.ContainsKey("restoration_minor") || !terms["debt_minor"].IsNumber) return null;
            string owes = terms.Long("debt_minor") > 0 ? $" You still owe {terms.Str("debt_text", TacSimFeedWords.Unknown)}." : string.Empty;
            string act = $"hands {rig} back to Occator.";
            if (terms.Bool("is_write_off")) return $"{act} It is a wreck and will not come back: Occator keeps the deposit.{owes}";
            if (terms["restoration_minor"].IsNull) return $"{act} It is past repair: Occator keeps the deposit.{owes}";
            if (terms["deposit_released_text"].Kind != JsonKind.String) return null;
            string damage = terms["restoration_minor"].IsNumber && terms.Long("restoration_minor") == 0
                ? string.Empty
                : $" Its damage costs {terms.Str("restoration_text", TacSimFeedWords.Unknown)}.";
            return $"{act}{damage} {terms.Str("deposit_released_text")} of the deposit comes back.{owes}";
        }

        /// <summary>Whether `+tv/&lt;slot&gt;` can name another rig than <paramref name="row"/>'s.</summary>
        private static bool SharesNumber(JsonNode rigs, JsonNode row)
        {
            bool IsOther(JsonNode it) => it["slot"].IsNumber && it.Int("slot") == row.Int("slot") && it.Str("tv_id") != row.Str("tv_id");
            // A lease that is over has no number any more.
            return TacSimFeedWords.Rows(rigs).Exists(it => !(it.ContainsKey("is_reached_by_tv") && it["is_reached_by_tv"].IsNull) && IsOther(it))
                || Array(rigs["bay"]["slots"]).Exists(it => it.Str("holder") != "empty" && IsOther(it));
        }

        /// <param name="termEnded">The term of a rig has ended since, and nobody can agree to what the list says.</param>
        public static List<TacSimActCard> RigCards(JsonNode rigs, bool termEnded = false) => TacSimFeedWords.Rows(rigs).ConvertAll(row => RigCard(rigs, row, termEnded));

        private static TacSimActCard RigCard(JsonNode rigs, JsonNode row, bool termEnded)
        {
            // Nothing takes slot 0, so a rig without a number has no command.
            int slot = row["slot"].IsNumber ? row.Int("slot") : 0;
            string mark = row.Str("mark", TacSimFeedWords.Unknown);
            bool Tells(string key) => !row.ContainsKey(key) || !row[key].IsNull;

            var acts = new List<TacSimAct>();
            // Null for a lease that is over: the rig is somebody else's by then.
            if (Tells("cab"))
            {
                var cab = row["cab"];
                bool toldInside = cab["is_inside"].Kind == JsonKind.Bool;
                if (!toldInside || !cab.Bool("is_inside"))
                    acts.Add(TacSimAct.From("BOARD CAB", PortGateButton.From(cab, "can_board"), TacSimFieldAndRigsCommands.BuildTvBoardCommand(slot, true)));
                if (!toldInside || cab.Bool("is_inside"))
                    acts.Add(TacSimAct.From("LEAVE CAB", PortGateButton.From(cab, "can_leave"), TacSimFieldAndRigsCommands.BuildTvBoardCommand(slot, false)));
            }
            if (Tells("is_reached_by_tv"))
            {
                string number = row.Str("slot", TacSimFeedWords.Unknown);
                string away = !row.ContainsKey("is_reached_by_tv") ? NotSaid
                    : row.Bool("is_reached_by_tv") ? null : $"The command +tv/{number} does not reach this rig now, only the rig that you fly or those of the ship that you command.";
                // A lessee aboard clears their own plan without the helm, so the server answers it unless the number is another rig's.
                string taken = away == null || away == NotSaid ? away
                    : SharesNumber(rigs, row) ? $"Another rig has its number ({number}) now." : null;
                TacSimAct Works(string label, string command) => away != null ? TacSimAct.Off(label, away) : TacSimAct.Free(label, command);
                acts.Add(Works("POST: RETURN", TacSimFieldAndRigsCommands.BuildTvPostureCommand(slot, "return")));
                acts.Add(Works("POST: GUARD", TacSimFieldAndRigsCommands.BuildTvPostureCommand(slot, "guard")));
                acts.Add(Works("POST: HOLD", TacSimFieldAndRigsCommands.BuildTvPostureCommand(slot, "hold")));
                acts.Add(taken != null ? TacSimAct.Off("CLEAR PLAN", taken) : TacSimAct.Free("CLEAR PLAN", TacSimFieldAndRigsCommands.BuildTvPlanClearCommand(slot)));
            }
            string names = ReturnNames(RigName(row), row["return_terms"]);
            var first = Settles(rigs);
            var gate = PortGateButton.From(row, "can_return");
            // Nobody gives up what they were not told of (Q-53-7).
            if (gate.Interactable && names == null) gate = gate.Off("The server did not say what the return costs.");
            if (gate.Interactable && termEnded) gate = gate.Off(TermEnded);
            if (gate.Interactable && first == null) gate = gate.Off(Unsettled);
            acts.Add(TacSimAct.From("SIGN LOANS", PortGateButton.From(row, "can_sign_loans"), TacSimFieldAndRigsCommands.BuildTvSignLoansCommand(slot),
                $"signs for the equipment loans of {RigName(row)}"));
            acts.Add(TacSimAct.From("HAND BACK", gate, TacSimFieldAndRigsCommands.BuildTvReturnCommand(slot), names == null ? string.Empty : names + first));

            var detail = new List<string>();
            if (Tells("where")) detail.Add(row.ContainsKey("where") ? Of(row["where"], "text") : TacSimFeedWords.Unknown);
            if (Tells("hopper_kg"))
                detail.Add(row["hopper_kg"].IsNumber && row["hopper_capacity_kg"].IsNumber
                    ? $"hopper {Tonnes(row.Long("hopper_kg"))} of {Tonnes(row.Long("hopper_capacity_kg"))} t"
                    : $"hopper {TacSimFeedWords.Unknown}");
            if (row.Bool("queued_unload")) detail.Add("it empties into the hold as soon as there is room");
            if (Tells("posture")) detail.Add($"posture: {Of(row, "posture")}");
            string loans = LoansLine(row);
            if (loans.Length > 0) detail.Add(Esc(loans));
            string charge = Tells("charge_pct") ? $" <color=#66EEAA>[{Of(row, "charge_pct")}% charge]</color>" : string.Empty;
            string title = slot > 0 ? $"Rig {slot}: {Esc(mark)}" : $"Rig: {Esc(mark)}";
            return new TacSimActCard($"<b>{title}</b>, of the {Of(row, "hull_name")}{charge} · {LeaseWords(row)}\n{string.Join(" · ", detail)}", acts.ToArray());
        }

        /// <summary>The rights that Occator lends with a rig, empty when there are none. The other clients say it in the same words.</summary>
        public static string LoansLine(JsonNode row)
        {
            if (TacSimBayDesk.IsNullIn(row, "loans")) return string.Empty;
            var loans = TacSimBayDesk.ListOf(row["loans"]);
            if (loans == null) return $"loans: {TacSimFeedWords.Unknown}";
            var each = loans.ConvertAll(loan =>
            {
                string right = TacSimBayDesk.Said(loan, "capability");
                right = (right.StartsWith("unit.", StringComparison.Ordinal) ? right.Substring(5) : right).Replace('_', ' ');
                if (TacSimBayDesk.Is(loan, "is_allowed", false)) return $"{right} (not in force)";
                if (!TacSimBayDesk.Is(loan, "is_allowed", true)) return $"{right} (in force: {TacSimFeedWords.Unknown})";
                return TacSimBayDesk.Is(loan, "is_delegable", true) ? $"{right} (you can lend it on)" : right;
            });
            return each.Count > 0 ? $"loans: {string.Join(", ", each)}" : string.Empty;
        }

        /// <summary>The slots of the bay that `+tv` reads, or why it reads none, with the button for the soundings.</summary>
        public static TacSimActCard BayCard(JsonNode rigs)
        {
            string words;
            if (!rigs.ContainsKey("bay")) words = $"The bay: {TacSimFeedWords.Unknown}";
            else if (rigs["bay"].IsNull) words = Esc(rigs.Str("bay_blocked_text", "There is no bay here."));
            else
            {
                var bay = rigs["bay"];
                string slots = bay["slots"].IsArray ? string.Join("; ", Array(bay["slots"]).Select(SlotWords)) : TacSimFeedWords.Unknown;
                words = $"The bay of the {Of(bay, "hull_name")}: {slots}.";
            }
            bool quiet = rigs.Bool("quiet_soundings");
            string label = quiet ? "HEAR SOUNDINGS" : "MUTE SOUNDINGS";
            return new TacSimActCard(words, rigs["quiet_soundings"].Kind == JsonKind.Bool
                ? TacSimAct.Free(label, TacSimFieldAndRigsCommands.BuildTvQuietCommand(!quiet))
                : TacSimAct.Off(label, "The server did not say whether they are off."));
        }

        private static string SlotWords(JsonNode slot)
        {
            string mark = Of(slot, "mark");
            string holder = slot.Str("holder");
            string has = holder == "empty" ? "empty"
                : holder == "own" ? $"{mark}, yours"
                : holder == "unlisted" ? $"{mark}, in no lease that can be read"
                : holder == "other" ? $"{mark}, somebody else's"
                : TacSimFeedWords.Unknown;
            return $"{Of(slot, "slot")} {has}";
        }

        /// <summary>
        /// What somebody gives up who leaves a seat: nobody can accept that one again. <paramref name="at"/> is its unit and
        /// its station. Plain text.
        /// </summary>
        public static string GivesUpSeat(string at) => $"gives up your seat at {at} for good.";

        /// <summary>What Occator leases, a card for each design.</summary>
        public static List<TacSimActCard> LeaseCards(JsonNode rigs, bool termEnded = false)
        {
            if (!rigs["lease_offers"].IsArray) return new List<TacSimActCard> { new TacSimActCard("What Occator leases is unknown.") };
            var first = Settles(rigs);
            return Array(rigs["lease_offers"]).ConvertAll(row =>
            {
                string unit = row.Str("unit", TacSimFeedWords.Unknown);
                string design = unit.Substring(unit.LastIndexOf('.') + 1);
                if (design.StartsWith("tv_", StringComparison.Ordinal)) design = design.Substring(3);
                bool told = row["fee_minor"].IsNumber && row["deposit_minor"].IsNumber && row["term_ic_days"].IsNumber && row.ContainsKey("design");
                string price = $"{row.Str("fee_text", TacSimFeedWords.Unknown)} for {row.Str("term_ic_days", TacSimFeedWords.Unknown)} IC days, and {row.Str("deposit_text", TacSimFeedWords.Unknown)} held as a deposit";
                var gate = PortGateButton.From(row, "can_lease");
                // Nobody pays what they were not told (Q-53-7).
                if (gate.Interactable && !told) gate = gate.Off("The server did not say how much it is.");
                if (gate.Interactable && termEnded) gate = gate.Off(TermEnded);
                if (gate.Interactable && first == null) gate = gate.Off(Unsettled);
                string names = told && first != null
                    ? $"takes {TacSimEconomyParsers.FormatMinorCreditsCompact(row.Long("fee_minor") + row.Long("deposit_minor"))}: {price}.{first}"
                    : string.Empty;
                return new TacSimActCard(
                    $"<b>{Esc(TacSimFeedWords.Capital(design.Replace('_', ' ')))}</b>: {Esc(price)}",
                    TacSimAct.From("LEASE", gate, TacSimFieldAndRigsCommands.BuildTvLeaseCommand(row.Str("design")), names));
            });
        }

        // ---- Billets ------------------------------------------------------------------------------------

        public static List<TacSimActCard> BilletCards(JsonNode stations) => TacSimFeedWords.Rows(stations).ConvertAll(row =>
        {
            string unit = row.Str("unit_id");
            string station = row.Str("station");
            bool focused = row.Bool("is_focused");
            // The seat of a crew member whom the player directs. Its three gates are false.
            bool directs = row.ContainsKey("directs_id") && !row["directs_id"].IsNull;
            string what = directs ? $"You direct {Of(row, "directs_name")}" : $"Role: {Of(row, "role", "the unit has no such station")}";
            string text = $"<b>{Of(row, "unit_name")}</b> · {Of(row, "station")}{(focused ? " <color=#55FF99><b>[FOCUSED]</b></color>" : string.Empty)}\n<color=#8EB0CA>{what}</color>";
            if (directs)
            {
                var leave = TacSimAct.Free("LEAVE SEAT", TacSimTravelSeatsOrdersState.BuildSeatLeaveCommand());
                leave.Names = GivesUpSeat($"{(row.ContainsKey("unit_name") ? row.Str("unit_name") : TacSimFeedWords.Unknown)} · {station}");
                return new TacSimActCard(text, leave);
            }
            var acts = new List<TacSimAct>
            {
                focused ? TacSimAct.Free("RELEASE FOCUS", "+focus/release")
                    : TacSimAct.From("TAKE CONTROL", PortGateButton.From(row, "can_focus"), TacSimEconomyParsers.FormatStationFocusCommand(unit, station))
            };
            // The server knows both only for the station that the player drives.
            if (focused || row["is_focused"].Kind != JsonKind.Bool)
            {
                acts.Add(TacSimAct.From("REQUEST HANDOFF", PortGateButton.From(row, "can_handoff"), TacSimEconomyParsers.FormatStationHandoffCommand(unit, station)));
                acts.Add(TacSimAct.From("GIVE UP CONTROL", PortGateButton.From(row, "can_release"), TacSimEconomyParsers.FormatStationReleaseCommand(unit, station), "gives up your control of the station."));
            }
            return new TacSimActCard(text, acts.ToArray());
        });
    }
}
