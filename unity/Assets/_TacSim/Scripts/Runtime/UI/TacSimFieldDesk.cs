using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>What the planner cards read of a claim that the player holds.</summary>
    public sealed class TacSimClaimFacts
    {
        public string Site = string.Empty;
        /// <summary>The word that the `+ship` commands take for the site.</summary>
        public string Venue = string.Empty;
        public string Block = string.Empty;
        public int WorkedT;
        public int FloorT;
        public int WorkedPct;
        internal TacSimBayAct Renew;
        public bool CanRenew => Renew != null && Renew.Gate.Interactable;
    }

    public sealed class TacSimClaimsFacts
    {
        /// <summary>Those of which the tonnes are known.</summary>
        public List<TacSimClaimFacts> Claims = new List<TacSimClaimFacts>();
        /// <summary>How many more the player holds.</summary>
        public int Unread;
        /// <summary>The blocks whose record cannot be read. Nobody knows whose they are.</summary>
        public int Dark;
        /// <summary>The most that the player may hold, or null when it is unknown.</summary>
        public int? Cap;
        public int? Held;
        public long? RenewFeeMinor;
        /// <summary>The contests that are open to the player now.</summary>
        internal List<TacSimBayAct> Contests = new List<TacSimBayAct>();
    }

    /// <summary>What the planner cards read of the player's rigs.</summary>
    public sealed class TacSimRigFacts
    {
        public int Count;
        /// <summary>The loans of Occator that are in force.</summary>
        public int Loans;
        /// <summary>A rig waits for the player to sign for its loans.</summary>
        public bool ToSign;
    }

    /// <summary>
    /// The posture of a ship, the captives, the pilot's own condition and the claims of the Registry (doc 53 unit CL.38b): what
    /// `hulls`, `captives` and `crew_status` of `port.fleet` and `claims` of `port.operations` say, and what the player may do
    /// there, as `docs/interface/08-panel-feeds.md` describes it. The twin is `fieldDesk.ts` on the web. Both make the same rows
    /// with the same words, and `web/src/lib/fixtures/field_desk_words.json` holds them to that. The rules are those of
    /// <see cref="TacSimBayDesk"/>. In the terminal these commands are typed. The rigs, their cabs and their loans are in
    /// <see cref="TacSimSquadFeeds"/>.
    /// </summary>
    internal static class TacSimFieldDesk
    {
        public const string OperationsFeed = "port.operations";
        private const string Unknown = TacSimFeedWords.Unknown;
        private const string NotSaidWhich = "The server did not say which one it is.";
        private const string NotSaidWhere = "The server did not say where it leaves them.";

        /// <summary>The player's own claims and those of their organizations.</summary>
        public static readonly JsonNode OwnClaims = Asks("own_claims_only", JsonNode.FromBool(true));

        /// <summary>The claims of one site, by its name or its key.</summary>
        public static JsonNode ClaimsAt(string site) => Asks("site", JsonNode.FromString(site));

        private static JsonNode Asks(string key, JsonNode value)
        {
            var asks = JsonNode.NewObject();
            asks[key] = value;
            return asks;
        }

        private static string Said(JsonNode row, string key) => TacSimBayDesk.Said(row, key);
        private static TacSimBayLine Line(string text, bool warn = false, TacSimBayAct act = null) => TacSimBayDesk.Line(text, warn, act);
        private static long? Until(JsonNode row, string key, long? now) => TacSimJobsDesk.Until(row, key, now);
        private static string Span(long? secs) => TacSimJobsDesk.IcSpan(secs);
        private static bool IsText(JsonNode row, string key) => row[key].Kind == JsonKind.String;

        // ---- The pilot ----------------------------------------------------------------------------------

        /// <summary>How long it is until a moment, as `+sortie/condition` tells it: whole hours, rounded up.</summary>
        private static string InAbout(JsonNode row, string key, long? now)
        {
            long? left = Until(row, key, now);
            return left == null ? "in an unknown time" : $"in about {TacSimBayDesk.IcTime((Math.Max(0, left.Value) + 3_599) / 3_600, "hour")}";
        }

        /// <summary>The player's own condition, and whether a recovery service may fetch them.</summary>
        public static List<TacSimBayGroup> Condition(JsonNode row, long? nowIc)
        {
            var lines = new List<TacSimBayLine>();
            var at = row["location"];
            if (TacSimBayDesk.Is(row, "record_unreadable", true)) lines.Add(Line("Your record cannot be read, so nobody knows your condition.", true));
            else
            {
                bool told = IsText(row, "condition");
                bool isFit = told && row.Str("condition") == "fit";
                lines.Add(Line(told ? $"You are {row.Str("condition")}." : "Your condition is unknown.", !isFit));
                lines.Add(Place(row, nowIc));
                if (Until(at, "extract_from_ic", nowIc) > 0) lines.Add(Line($"A recovery service may negotiate your release {InAbout(at, "extract_from_ic", nowIc)}."));
                var coming = row["extraction"];
                if (!row.ContainsKey("extraction")) lines.Add(Line("Whether somebody is on the way to you is unknown."));
                else if (!coming.IsNull)
                {
                    string who = TacSimBayDesk.Is(coming, "forced", true) ? "A pickup after your ejection" : "A recovery service";
                    lines.Add(Line($"{who} takes you to {Said(coming, "port_name")} {InAbout(coming, "due_ic", nowIc)}."));
                }
                var under = row["treatment"];
                if (!row.ContainsKey("treatment")) lines.Add(Line("Whether you are under treatment is unknown."));
                else if (!under.IsNull)
                {
                    string room = TacSimBayDesk.Is(under, "medical", true) ? ", in its medical room" : string.Empty;
                    string waits = TacSimBayDesk.Is(under, "waiting_for_bed", true) ? " Every bed of its medical room is taken, and it is sooner when one is free." : string.Empty;
                    lines.Add(Line($"You are under treatment at {Said(under, "port_name")}{room}: fit again {InAbout(under, "due_ic", nowIc)}, if you stay at the port.{waits}"));
                }
                else if (told && !isFit) lines.Add(Line("Treatment begins at the next port that you stand in."));
            }
            string kind = at.Str("kind");
            string does = kind == "captured" ? "Ask a recovery service to negotiate your release" : "Ask a recovery service to bring you to a port";
            var gate = PortGateButton.From(row, "can_extract");
            string names = TacSimBayDesk.Deed(does, kind == "stranded" ? ": your unit, its cargo and its log stay where they are" : string.Empty, gate);
            lines.Add(Line("Somebody who is stranded or held can be fetched.", act: TacSimBayDesk.Act("Request Extraction", names, "+sortie/extract", gate)));
            return new List<TacSimBayGroup> { new TacSimBayGroup { Title = "Your condition", Lines = lines } };
        }

        private static TacSimBayLine Place(JsonNode row, long? nowIc)
        {
            if (TacSimBayDesk.IsNullIn(row, "location")) return Line("The field has nothing on you.");
            var at = row["location"];
            string Of(string name, string id) => $"{Said(at, name)} ({Said(at, id)})";
            switch (at.Str("kind"))
            {
                case "unit": return Line($"You are aboard the {Of("unit_name", "unit_id")}.");
                case "carrier": return Line($"You are aboard the {Of("hull_name", "hull_id")}, which carries your unit.");
                case "stranded": return Line($"You are stranded on {Said(at, "port_name")} in the {Of("unit_name", "unit_id")}.", true);
                case "port": return Line($"You are at {Said(at, "port_name")}.");
                case "captured": return Line($"You are held aboard the {Of("carrier_name", "carrier_id")}, in the custody of {Said(at, "captor_name")}.", true);
                case "processing":
                    string fee = TacSimBayDesk.IsNullIn(at, "charge_obligation_id") ? string.Empty : $" The release fee is charged: debt {Said(at, "charge_obligation_id")}.";
                    return Line($"You are in processing at {Said(at, "port_name")}, and free {InAbout(at, "release_due_ic", nowIc)}.{fee}", true);
                default: return Line("Where you are is unknown.");
            }
        }

        /// <summary>
        /// In how many seconds after the answer a captive may ask for extraction, or null when that is not ahead. No hint tells of it.
        /// </summary>
        public static double? ExtractsIn(JsonNode status, JsonNode frame)
        {
            double? left = TacSimTravelFeeds.SecondsTo(status["location"]["extract_from_ic"], frame["now_ic"], TacSimVoidOffer.IcRate, 0);
            return left > 0 ? left : null;
        }

        // ---- The ship and whom she holds ----------------------------------------------------------------

        /// <summary>On what a mind flies the ship that the player commands.</summary>
        public static TacSimBayGroup Posture(JsonNode hulls, JsonNode frame)
        {
            var row = TacSimMindBerth.Commanded(hulls, frame, out string none);
            if (row == null) return new TacSimBayGroup { Title = "Her posture", Lines = { Line(none) } };
            string posture = IsText(row, "posture") ? row.Str("posture") : null;
            var group = new TacSimBayGroup { Title = $"The posture of the {TacSimBayDesk.Title(row)}" };
            group.Lines.Add(Line(posture != null ? $"While her crew has no link, a mind flies her on {posture.ToUpperInvariant()}."
                : TacSimBayDesk.IsNullIn(row, "posture") ? "Her posture is not told to you." : "Her posture is unknown."));
            var gate = PortGateButton.From(row, "may_set_posture");
            foreach (string word in new[] { "return", "guard", "hold" })
            {
                if (word == posture || !gate.Offered) continue;
                string to = word.ToUpperInvariant();
                var act = TacSimBayDesk.Act(TacSimFeedWords.Capital(word), $"Order the {Said(row, "hull_name")} to {to}", $"+ship/posture {word}", gate, twice: false);
                group.Lines.Add(Line($"She can fly on {to}.", act: act));
            }
            return group;
        }

        /// <summary>Whom the player holds.</summary>
        public static List<TacSimBayGroup> Captives(JsonNode captives, long? nowIc)
        {
            var groups = new List<TacSimBayGroup>();
            var notes = TacSimJobsDesk.NotesOf(captives, "You hold nobody aboard.");
            if (notes.Count > 0) groups.Add(new TacSimBayGroup { Title = "Captives", Lines = notes });
            foreach (var row in TacSimBayDesk.ListOf(captives) ?? new List<JsonNode>())
            {
                string name = Said(row, "person_name"), id = Said(row, "person_id");
                var to = row["released_to"];
                string leaves = to.Str("kind") switch
                {
                    "port" => $"they are set down in the arrivals of {Said(to, "port_name")}",
                    "carrier" => $"they stay aboard the {Said(to, "hull_name")} as a passenger",
                    _ => null,
                };
                var gate = PortGateButton.From(row, "can_release");
                // Nobody ends what they were not told of (Q-53-7).
                if (!Regex.IsMatch(id, @"^#\d+$")) gate = gate.Off(NotSaidWhich);
                else if (leaves == null) gate = gate.Off(NotSaidWhere);
                var release = TacSimBayDesk.Act("Release", TacSimBayDesk.Deed($"Release {name}", $": {leaves}", gate), $"+ship/release {id}", gate);
                long? held = nowIc - TacSimBayDesk.Number(row, "since_ic");
                string text = $"Held aboard the {Said(row, "carrier_name")}, {Said(row, "condition")}, for {Span(held)}.";
                groups.Add(new TacSimBayGroup { Title = $"{name} ({id})", Lines = { Line(text, act: release) } });
            }
            return groups;
        }

        // ---- Claims -------------------------------------------------------------------------------------

        private static string BlockAt(JsonNode row) => $"block {Said(row, "block")} at {Said(row, "port_name")}";
        private static string Words(JsonNode row, string key) => Said(row, key).Replace('_', ' ');
        private static string PaperWords(JsonNode paper) => $"a paper of {Words(paper, "issuer")}, which is {Said(paper, "state")}";
        private static bool IsDark(JsonNode row) => TacSimBayDesk.Is(row, "record_unreadable", true);
        private static bool IsOwn(JsonNode row) => IsDark(row) || TacSimBayDesk.Is(row["claim"], "is_own", true);

        /// <summary>What the Registry tells of a claim of a player.</summary>
        private static List<TacSimBayLine> ClaimWords(JsonNode claim, long? nowIc)
        {
            var lines = new List<TacSimBayLine>
            {
                TacSimBayDesk.Is(claim, "lapsing", true) ? Line("Its term has ended, and it lapses.", true)
                    : Line($"Its term runs {Span(Until(claim, "term_end_ic", nowIc))} more."),
            };
            if (IsDark(claim)) lines.Add(Line("What was worked on it cannot be read.", true));
            else if (claim["worked_t"].IsNumber && claim["floor_t"].IsNumber) lines.Add(Line($"Worked {Said(claim, "worked_t")} of {Said(claim, "floor_t")} t this term."));
            else if (!claim.ContainsKey("worked_t") || !claim.ContainsKey("floor_t")) lines.Add(Line("What was worked on it is unknown."));
            if (IsText(claim, "declared_ore")) lines.Add(Line($"Declared for {Words(claim, "declared_ore")}."));
            if (claim["contest_until_ic"].IsNumber) lines.Add(Line($"It can be contested for {Span(Until(claim, "contest_until_ic", nowIc))} more."));
            return lines;
        }

        /// <summary>
        /// An act on a claim that costs a fee, or nothing. Without the block and the site no command can name it.
        /// </summary>
        private static TacSimBayAct ClaimAct(JsonNode row, string verb, string label, string does, string cost, string command)
        {
            var gate = PortGateButton.From(row, $"can_{verb}");
            bool known = Regex.IsMatch(Said(row, "block"), "^[A-P]$") && Regex.IsMatch(Said(row, "site"), "^[a-z0-9_.]+$");
            gate = !known ? gate.Off(NotSaidWhich) : cost == null ? gate : TacSimBayDesk.Priced(gate, cost);
            return TacSimBayDesk.Act(label, TacSimBayDesk.Deed(does, cost == null ? string.Empty : $", for {cost}", gate), command, gate);
        }

        private static TacSimBayAct RenewOf(JsonNode list, JsonNode row) => ClaimAct(row, "renew", "Renew", $"Renew {BlockAt(row)} for one more term",
            TacSimBayDesk.Price(list, "renew_fee"), $"+claim/renew {Said(row, "site")} {Said(row, "block")} go");

        private static TacSimBayAct ContestOf(JsonNode list, JsonNode row) => ClaimAct(row, "contest", "Contest", $"Contest {BlockAt(row)}: the claim is yours for one term",
            TacSimBayDesk.Price(list, "stake_fee"), $"+claim/contest {Said(row, "block")} go");

        /// <summary>The notes of a list with <paramref name="rows"/> in place of its own.</summary>
        private static List<TacSimBayLine> NotesWith(JsonNode list, List<JsonNode> rows, string empty)
        {
            var same = JsonNode.NewObject();
            foreach (string key in new[] { "record_unreadable", "total", "truncated" }) if (list.ContainsKey(key)) same[key] = list[key];
            if (rows != null)
            {
                var array = JsonNode.NewArray();
                foreach (var row in rows) array.Add(row);
                same["rows"] = array;
            }
            return TacSimJobsDesk.NotesOf(same, empty);
        }

        /// <summary>The player's claims, what the Registry asks for, and the blocks that their rigs stand in.</summary>
        public static List<TacSimBayGroup> Claims(JsonNode list, long? nowIc)
        {
            var own = TacSimBayDesk.ListOf(list)?.FindAll(IsOwn);
            string stake = TacSimBayDesk.Price(list, "stake_fee"), renew = TacSimBayDesk.Price(list, "renew_fee");
            var first = new TacSimBayGroup { Title = "Your claims" };
            first.Lines.Add(Line(list["claims_held"].IsNumber ? $"You hold {Said(list, "claims_held")} of at most {Said(list, "max_claims")} claims." : "How many claims you hold is unknown."));
            first.Lines.Add(Line($"A stake with its first term costs {stake}, and so does a contest. One more term costs {renew}."));
            first.Lines.AddRange(NotesWith(list, own, "The Registry has no claim of yours."));
            var groups = new List<TacSimBayGroup> { first };
            groups.AddRange((own ?? new List<JsonNode>()).Select(row => OwnClaim(list, row, nowIc)));
            if (Stakes(list, stake) is TacSimBayGroup stakes) groups.Add(stakes);
            return groups;
        }

        private static TacSimBayGroup OwnClaim(JsonNode list, JsonNode row, long? nowIc)
        {
            var group = new TacSimBayGroup { Title = $"Block {Said(row, "block")} at {Said(row, "port_name")}" };
            if (IsDark(row))
            {
                group.Lines.Add(Line("Its record cannot be read, so it may be yours.", true));
                return group;
            }
            var claim = row["claim"];
            if (TacSimBayDesk.Is(claim, "player_held", false)) group.Lines.Add(Line($"{Said(claim["holder"], "name")} holds it, an organization of yours."));
            else group.Lines.AddRange(ClaimWords(claim, nowIc));
            if (row["paper"].IsObject) group.Lines.Add(Line($"It is under {PaperWords(row["paper"])}.", true));
            string release = $"Release {BlockAt(row)}: the claim ends now, and the Registry takes no stake on it from you for some days";
            var acts = new[]
            {
                Line("The Registry can add a term.", act: RenewOf(list, row)),
                Line("You can give it up.", act: ClaimAct(row, "release", "Release", release, null, $"+claim/release {Said(row, "site")} {Said(row, "block")} go")),
            };
            group.Lines.AddRange(acts.Where(line => line.Act != null));
            return group;
        }

        private static TacSimBayGroup Stakes(JsonNode list, string cost)
        {
            var group = new TacSimBayGroup { Title = "The blocks that your rigs stand in" };
            var rows = TacSimBayDesk.ListOf(list["stakes"]);
            if (rows == null) group.Lines.Add(Line("Whether a rig of yours stands in a block is unknown."));
            else if (rows.Count == 0) return null;
            foreach (var row in rows ?? new List<JsonNode>())
            {
                bool none = TacSimBayDesk.IsNullIn(row, "block");
                var gate = PortGateButton.From(row, "can_stake");
                gate = row["slot"].IsNumber ? TacSimBayDesk.Priced(gate, cost) : gate.Off(NotSaidWhich);
                string names = TacSimBayDesk.Deed(none ? "Stake a block" : $"Stake {BlockAt(row)}", $", for {cost}", gate);
                group.Lines.Add(Line($"Rig {Said(row, "slot")} stands {(none ? "in no block" : $"in {BlockAt(row)}")}.", act: TacSimBayDesk.Act("Stake", names, $"+claim/stake {Said(row, "slot")} go", gate)));
            }
            return group;
        }

        /// <summary>Who holds what at each site of the answer, as `+registry` prints it.</summary>
        public static List<TacSimBayGroup> Registry(JsonNode list, long? nowIc)
        {
            var rows = TacSimBayDesk.ListOf(list);
            var sites = TacSimBayDesk.ListOf(list["sites"]);
            if (rows == null || sites == null) return new List<TacSimBayGroup> { new TacSimBayGroup { Title = "The Registry", Lines = { Line("What the Registry has is unknown.") } } };
            string Blocks(JsonNode site, string key, string kind) => $"{Said(site, key)} {kind} block{(site.Long(key) == 1 ? string.Empty : "s")}";
            return sites.ConvertAll(site =>
            {
                var held = rows.FindAll(row => Said(row, "site") == Said(site, "site"));
                var group = new TacSimBayGroup { Title = $"The Registry at {Said(site, "port_name")}" };
                group.Lines.AddRange(held.Select(row => RegistryLine(list, row, nowIc)));
                group.Lines.AddRange(NotesWith(list, held, "No block is under claim."));
                group.Lines.Add(Line(site["open_block_count"].IsNumber && site["commons_block_count"].IsNumber
                    ? $"Nobody claims {Blocks(site, "open_block_count", "open")} and {Blocks(site, "commons_block_count", "common")}." : "How many blocks nobody claims is unknown."));
                return group;
            });
        }

        private static TacSimBayLine RegistryLine(JsonNode list, JsonNode row, long? nowIc)
        {
            string block = $"Block {Said(row, "block")}";
            if (IsDark(row)) return Line($"{block}: its record cannot be read.", true);
            string paper = row["paper"].IsObject ? PaperWords(row["paper"]) : null;
            if (TacSimBayDesk.IsNullIn(row, "claim")) return Line($"{block}: nobody holds it. It is under {paper ?? "no paper"}.");
            var claim = row["claim"];
            var told = new List<string> { $"{block}: held by {Said(claim["holder"], "name")}{(TacSimBayDesk.Is(claim, "is_own", true) ? " (yours)" : string.Empty)}." };
            if (!TacSimBayDesk.Is(claim, "player_held", false)) told.AddRange(ClaimWords(claim, nowIc).Select(line => line.Text));
            if (paper != null) told.Add($"It is under {paper}.");
            return Line(string.Join(" ", told), act: ContestOf(list, row));
        }

        // ---- What the cards and the maps read -----------------------------------------------------------

        /// <summary>Null while nothing is known of them.</summary>
        public static TacSimClaimsFacts ClaimFacts(JsonNode list)
        {
            var rows = list == null ? null : TacSimBayDesk.ListOf(list);
            if (rows == null) return null;
            int? Count(string key) => (int?)TacSimBayDesk.Number(list, key);
            var facts = new TacSimClaimsFacts { Cap = Count("max_claims"), Held = Count("claims_held"), RenewFeeMinor = TacSimBayDesk.Number(list, "renew_fee_minor") };
            foreach (var row in rows)
            {
                var claim = row["claim"];
                if (TacSimBayDesk.Is(row, "can_contest", true) && ContestOf(list, row) is TacSimBayAct contest && contest.Gate.Interactable) facts.Contests.Add(contest);
                if (IsDark(row))
                {
                    facts.Dark++;
                    continue;
                }
                if (!IsOwn(row) || TacSimBayDesk.Is(claim, "player_held", false)) continue;
                if (!claim["worked_t"].IsNumber || !claim["floor_t"].IsNumber)
                {
                    facts.Unread++;
                    continue;
                }
                int worked = claim.Int("worked_t"), floor = claim.Int("floor_t");
                facts.Claims.Add(new TacSimClaimFacts
                {
                    Site = Said(row, "port_name"), Venue = Said(row, "venue"), Block = Said(row, "block"), WorkedT = worked, FloorT = floor,
                    WorkedPct = floor > 0 ? Math.Min(100, World.TacSimTradeAndShipState.RoundHalfUpInt(worked * 100.0 / floor)) : 100,
                    Renew = RenewOf(list, row),
                });
            }
            return facts;
        }

        public static TacSimRigFacts RigFacts(JsonNode rigs)
        {
            var rows = (rigs == null ? null : TacSimBayDesk.ListOf(rigs))?.FindAll(row => !TacSimBayDesk.IsNullIn(row, "is_reached_by_tv"));
            if (rows == null) return null;
            return new TacSimRigFacts
            {
                Count = rows.Count,
                Loans = rows.Sum(row => (TacSimBayDesk.ListOf(row["loans"]) ?? new List<JsonNode>()).Count(loan => TacSimBayDesk.Is(loan, "is_allowed", true))),
                ToSign = rows.Exists(row => TacSimBayDesk.Is(row, "can_sign_loans", true)),
            };
        }

        /// <summary>
        /// Where the player's rig with this mark is: `bay`, `ground` or `away`, and empty when the list does not say. The map of a
        /// site does not say which are away.
        /// </summary>
        public static string RigPlace(JsonNode rigs, string mark) =>
            TacSimFeedWords.Rows(rigs).Find(row => row.Str("mark") == mark)?["where"].Str("kind") ?? string.Empty;

        /// <summary>A grade in words, "Fair or lean" for a field that reads two, "Unknown" for none.</summary>
        public static string GradeWords(string grade, string low)
        {
            bool known = grade == "rich" || grade == "fair" || grade == "lean" || grade == "barren";
            string words = !known ? Unknown : !string.IsNullOrEmpty(low) && low != grade ? $"{grade} or {low}" : grade;
            return TacSimFeedWords.Capital(words);
        }
    }
}
