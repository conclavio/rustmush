using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimCampaignFeeds;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>What the rows of the declared operations are made of: the answers, which row is open, and what the forms are about.</summary>
    internal sealed class TacSimOperationsLook
    {
        public JsonNode Operations, Frame, Hulls;
        /// <summary>The number of the operation that is open, or null.</summary>
        public string Open;
        public Action<string> Turn = _ => { };
        /// <summary>The term whose form stands under the table, as `bond`, or null.</summary>
        public string Term;
        /// <summary>How much game time has passed since the answer.</summary>
        public double PassedIcSecs;
        /// <summary>What the server said against an act, by its id.</summary>
        public Func<string, string> RefusalOf = _ => null;
    }

    /// <summary>The same operations as rows of a table of the kit. What a term, a bond and a gate mean is the same as in the cards.</summary>
    internal static partial class TacSimOperationsDesk
    {
        internal const string DeclareId = "op:declare", TermId = "op:term", AddId = "op:add", TakeId = "op:take";
        /// <summary>The server takes no more letters for what one is for (`MAX_OBJECTIVE_BYTES`), and no other notice. The game counts both in hours. A test holds them to `mush-campaign/src/record.rs`.</summary>
        internal const int MostLetters = 240, LeastNoticeHours = 28 * 24, MostNoticeHours = 84 * 24;
        internal const string NotSaidFor = "Say what the operation is for.", NoEqualSign = "What it is for cannot have the sign = in it.", NotSaidWhat = "Say what the term is to be.", PickTerm = "Pick a term.", NoUnit = "Pick a ship, or type the number of a unit.";
        private const string NoticeAlone = "You read its notice alone, which does not say whether it has begun, was called off or is over.";
        private const int Words = 0, Parts = 1;
        private const double Hour = 3_600.0;

        internal static readonly IReadOnlyList<TacSimKitColumn> Columns = new[]
        {
            new TacSimKitColumn { Head = "Operation, yours first, then those whose plan you read, then notices", Grows = true, Least = 260f }, new TacSimKitColumn { Head = "State", Least = 124f, IsRight = true }, new TacSimKitColumn(),
        };
        /// <summary>For the terms and the units of the one that is open.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> PartColumns = new[] { new TacSimKitColumn { Least = 190f }, new TacSimKitColumn { Grows = true, Least = 260f }, new TacSimKitColumn() };

        // ---- Words ------------------------------------------------------------------------------------------------------

        /// <summary>`1 of 32 of your own that may be open`. The number of rows is another one. Staff have no limit. Null while nobody has said.</summary>
        internal static string HowMany(JsonNode frame)
        {
            if (frame == null || !frame["live_count"].IsNumber) return null;
            long live = frame.Long("live_count");
            if (frame["max_live"].IsNumber) return $"{live} of {frame.Long("max_live")} of your own that may be open";
            return !IsNullField(frame, "max_live") ? null : live == 1 ? "1 of your own is open" : $"{live} of your own are open";
        }

        /// <summary>`1 d 4 h (28 game days)`. Hours of the game are whole, and so are its days then.</summary>
        internal static string Hours(long gameHours)
        {
            string game = gameHours >= 48 && gameHours % 24 == 0 ? $"{Count(gameHours / 24)} game days" : gameHours == 1 ? "1 game hour" : $"{Count(gameHours)} game hours";
            return $"{TacSimChartWords.Span(gameHours * Hour)} ({game})";
        }

        private static string Count(long number) => number.ToString("#,##0", CultureInfo.InvariantCulture);

        private static string HoursIn(JsonNode terms, string key) => terms[key].IsNumber ? Hours(terms.Long(key)) : Unknown;
        private static string SpanBetween(JsonNode from, JsonNode to) => !from.IsNumber || !to.IsNumber ? "an unknown time" : TimeOf(to.AsLong() - from.AsLong());
        private static string TimeOf(long icSecs) => icSecs % (long)Hour == 0 ? Hours(icSecs / (long)Hour) : TacSimChartWords.Flight(icSecs);

        private static (string Word, TacSimKitTone Tone) PillOf(JsonNode row)
        {
            switch (row.Str("state"))
            {
                case "declared": return ("declared", TacSimKitTone.Plain);
                case "activated": return ("notice runs", TacSimKitTone.Plain);
                case "running": return ("window open", TacSimKitTone.Live);
                case "resolving": return ("being settled", TacSimKitTone.Plain);
                case "resolved": return ("over", TacSimKitTone.Plain);
                case "aborted": return ("called off", TacSimKitTone.Plain);
                default: return (Unknown, TacSimKitTone.Open);
            }
        }

        /// <summary>
        /// When the window opens and closes, and nothing of one that was called off. One that is only declared has no countdown: its notice counts from
        /// its activation. A notice does not tell whether the operation still stands.
        /// </summary>
        internal static string TimesOf(JsonNode row, JsonNode frame, double passed)
        {
            string state = row.Str("state");
            if (state == "aborted") return null;
            if (state == "declared") return $"Once it is activated, the window opens after {SpanBetween(row["notice_ic"], row["opens_ic"])} and stays open for {SpanBetween(row["opens_ic"], row["closes_ic"])}.";
            double? Left(string key) => row[key].IsNumber && frame != null && frame["now_ic"].IsNumber ? row.Long(key) - frame.Long("now_ic") - passed : (double?)null;
            double? opens = Left("opens_ic"), closes = Left("closes_ic");
            if (opens == null || closes == null) return "When the window opens and closes is unknown.";
            bool goes = state == "activated" || state == "running";
            if (closes <= 0) return goes ? "The time of the window is over." : "The window was set to close before now.";
            string close = $"in {TacSimChartWords.Flight(closes.Value)}";
            if (opens <= 0) return goes ? $"The window closes {close}." : $"The window was set to open before now, and is set to close {close}.";
            string open = $"in {TacSimChartWords.Flight(opens.Value)}";
            return goes ? $"The window opens {open} and closes {close}." : $"The window is set to open {open} and to close {close}.";
        }

        /// <summary>How a term stands. The two times are the player's own first.</summary>
        internal static string TermOf(JsonNode row, string term) => term == "notice" ? HoursIn(row["terms"], "notice_ic_hours") : term == "window" ? HoursIn(row["terms"], "window_ic_hours") : Standing(row, term);

        private static string Quoted(JsonNode row) => $"\"{Plain(row, "objective")}\"";

        // ---- Rows -------------------------------------------------------------------------------------------------------

        /// <summary>A row for each operation in the order of the server, and under the open one its terms and its units.</summary>
        internal static List<TacSimKitTableRow> TableOf(TacSimOperationsLook look)
        {
            var rows = new List<TacSimKitTableRow>();
            foreach (var row in TacSimFeedWords.Rows(look.Operations))
            {
                string id = Plain(row, "id"), key = $"op:{id}";
                bool isOpen = look.Open == id, isPlan = row.Str("lens") == "plan";
                var declarer = row["declarer"];
                string by = !row.ContainsKey("declarer") ? $"Operation {id}. Who declared it is unknown." : declarer.IsNull ? $"Operation {id}. Who declared it is not disclosed."
                    : $"Operation {id}, declared by {(IsText(declarer, "name") ? declarer.Str("name") : NamedParty(declarer))}.";
                var acts = isOpen && isPlan ? StateActsOf(row) : new List<TacSimAct>();
                string paused = !isPlan || IsNullField(row, "paused_text") ? null : row.ContainsKey("paused_text") ? $"It has stopped, and staff know of it: {Plain(row, "paused_text")}" : $"Whether it has stopped is {Unknown}.";
                string refused = acts.Select(act => look.RefusalOf(act.Id)).FirstOrDefault(words => words != null);
                rows.Add(new TacSimKitTableRow
                {
                    Key = key, Set = Words, IsPicked = isOpen, Open = () => look.Turn(id), Acts = acts.ToArray(),
                    Cells = new[]
                    {
                        new TacSimKitCell { Words = isPlan ? Plain(row, "objective") : row.Str("lens") == "notice" ? "A notice" : Unknown, IsStrong = true, Second = by },
                        isPlan ? new TacSimKitCell { Tag = PillOf(row) } : null,
                    },
                    Second = TimesOf(row, look.Frame, look.PassedIcSecs), SecondSpan = 2, Under = string.Join("\n", new[] { paused, refused }.Where(words => words != null)), IsRefused = refused != null || row.ContainsKey("paused_text") && paused != null,
                });
                if (!isOpen) continue;
                if (isPlan) AddPlan(rows, look, row, key);
                else rows.Add(new TacSimKitTableRow { Key = $"{key}:notice", Says = NoticeAlone });
            }
            return rows;
        }

        private static TacSimKitTableRow Part(string key, string label, string words, params TacSimAct[] acts) => new TacSimKitTableRow
        {
            Key = key, Set = Parts, FromTop = true, Acts = acts, Cells = new[] { new TacSimKitCell { Words = label, Ink = TacSimKitInk.Quiet }, new TacSimKitCell { Words = words } },
        };

        private static void AddPlan(List<TacSimKitTableRow> rows, TacSimOperationsLook look, JsonNode row, string key)
        {
            if (row["terms"].IsObject)
            {
                foreach (var (term, title) in Terms)
                {
                    var one = Part($"{key}:{term}", title, TermOf(row, term));
                    one.IsPicked = look.Term != null && term == TermOfField(look.Term);
                    rows.Add(one);
                }
            }
            else
            {
                rows.Add(Part($"{key}:targets", TitleOf("targets"), Targets(row)));
                rows.Add(Part($"{key}:stakes", TitleOf("stakes"), Plain(row, "stake_count")));
                rows.Add(Part($"{key}:bond", TitleOf("bond"), BondState(row)));
                rows.Add(new TacSimKitTableRow { Key = $"{key}:rest", Says = row.ContainsKey("terms") ? "Only its declarer and staff read its other terms." : $"Its other terms are {Unknown}." });
            }
            if (row.Str("state") == "resolving") rows.Add(Part($"{key}:pending", "Still to be settled", row["pending_count"].IsNumber ? $"{row.Long("pending_count")} {(row.Long("pending_count") == 1 ? "part" : "parts")} of it" : Unknown));
            AddUnits(rows, look, row, key);
        }

        private static void AddUnits(List<TacSimKitTableRow> rows, TacSimOperationsLook look, JsonNode row, string key)
        {
            var units = row["units"].AsArray();
            var add = ShipToAdd(row, look.Hulls, look.Frame, out string why);
            var all = Part($"{key}:units", "Units", $"{Plain(row, "unit_count")} in it, {(units == null ? Unknown : units.Count.ToString(CultureInfo.InvariantCulture))} of them yours", add == null ? Array.Empty<TacSimAct>() : new[] { add });
            Refused(all, look);
            if (all.Under == null) all.Under = why;
            rows.Add(all);
            if (units == null || IsOver(row)) return;
            foreach (var unit in units)
            {
                string number = Plain(unit, "id"), name = Plain(unit, "name", "a unit that is gone");
                var one = Part($"{key}:unit:{number}", "Yours", $"{name} ({number})", TakeOutOf(row, $"{key}:out:{number}", "Take out", number, name));
                Refused(one, look);
                rows.Add(one);
            }
        }

        private static void Refused(TacSimKitTableRow row, TacSimOperationsLook look)
        {
            string words = row.Acts.Select(act => look.RefusalOf(act.Id)).FirstOrDefault(said => said != null);
            if (words != null) (row.Under, row.IsRefused) = (words, true);
        }

        // ---- Acts -------------------------------------------------------------------------------------------------------

        private static TacSimAct Dressed(TacSimAct act, string id, string asks = "Confirm", TacSimKitKind kind = TacSimKitKind.Normal)
        {
            (act.Id, act.Asks, act.Kind) = (id, asks, kind);
            return act;
        }

        /// <summary>Those who read the terms move it from state to state, each act by its own flag. Each says what becomes of the bond.</summary>
        internal static List<TacSimAct> StateActsOf(JsonNode row)
        {
            var acts = new List<TacSimAct>();
            if (!ReadsTerms(row) || IsOver(row)) return acts;
            string id = Plain(row, "id"), key = $"op:{id}", state = row.Str("state"), which = Quoted(row);
            bool known = StateWords(state) != null;
            var bond = BondOf(row);
            if (state == "declared" || !known)
                acts.Add(Dressed(Ends("Activate", PortGateButton.From(row, "can_activate"), TacSimEconomyParsers.FormatOpActivateCommand(id),
                    $"activates {which} and freezes its terms. {(bond.Has ? $"{bond.Money} is reserved as its bond, and {bond.Goes}." : "It has no bond, so nothing is reserved.")}", bond.IsWhole), $"{key}:activate"));
            if (state != "declared" && state != "resolving")
                acts.Add(Dressed(Ends("Concede", PortGateButton.From(row, "can_concede"), TacSimEconomyParsers.FormatOpConcedeFailureCommand(id),
                    $"concedes {which} as failed. {(bond.Has ? $"Its bond is {bond.Money}, and {bond.Goes}." : "It has no bond.")}", bond.IsWhole), $"{key}:concede", "Confirm concede", TacSimKitKind.Destructive));
            // After the activation only staff call one off.
            if (state == "declared" || !known || IsTrue(row, "can_drop"))
                acts.Add(Dressed(Ends("Drop", PortGateButton.From(row, "can_drop"), TacSimEconomyParsers.FormatOpDropCommand(id), $"drops {which} for good.{BondAfterDrop(BondState(row))}"), $"{key}:drop", "Confirm drop", TacSimKitKind.Destructive));
            return acts;
        }

        private static string BondAfterDrop(string money)
        {
            switch (money)
            {
                case "reserved": return " Its bond comes back.";
                case "not reserved yet": return " Nothing is reserved yet.";
                case "not held any more": return " Its bond is not held any more.";
                default: return string.Empty;
            }
        }

        private static TacSimAct TakeOutOf(JsonNode row, string id, string label, string unit, string which) => Dressed(Ends(label, PortGateButton.From(row, "can_withdraw"),
            TacSimEconomyParsers.FormatOpWithdrawCommand(Plain(row, "id"), unit), $"takes {which} out of {Quoted(row)}."), id);

        /// <summary>
        /// The act that adds the ship of the player, or null: it is in already, or it has no captain now. A captain adds their ship, and staff any unit.
        /// </summary>
        private static TacSimAct ShipToAdd(JsonNode row, JsonNode hulls, JsonNode frame, out string why)
        {
            why = null;
            var ship = TacSimFeedWords.Rows(hulls).Find(hull => hull.Bool("is_commanded"));
            var units = row["units"].AsArray();
            if (ship == null || !TakesUnits(row) || units != null && units.Exists(unit => unit.Str("id") == ship.Str("hull_id"))) return null;
            string name = Plain(ship, "hull_name");
            bool isStaff = frame != null && frame.ContainsKey("max_live") && frame["max_live"].IsNull;
            if (!isStaff && !ship.Bool("is_captain"))
            {
                if (ship["is_captain"].Kind == JsonKind.Bool) why = $"The {name} has no captain now. File a passage for the ship, and you can add it until it docks.";
                return null;
            }
            var act = Dressed(TacSimAct.From($"Add the {name}", PortGateButton.From(row, "can_join"), TacSimEconomyParsers.FormatOpJoinCommand(Plain(row, "id"), ship.Str("hull_id"))), $"op:{Plain(row, "id")}:ship");
            act.GoesOnce = true;
            return act;
        }

        /// <summary>Units go in until it is settled. Only those who read its terms add one.</summary>
        internal static bool TakesUnits(JsonNode row) => row.Str("lens") == "plan" && ReadsTerms(row) && !IsOver(row) && row.Str("state") != "resolving";

        // ---- The forms --------------------------------------------------------------------------------------------------

        /// <summary>The operation that the forms are about: the open one, when the player reads its terms and it is not over.</summary>
        internal static JsonNode ChangeableIn(JsonNode operations, string open) => open == null ? null : Operations(operations).Find(row => Plain(row, "id") == open && ReadsTerms(row));

        /// <summary>The terms stand from the activation on. The server says so by its flag.</summary>
        internal static bool TakesTerms(JsonNode row) => row.Str("state") == "declared" || StateWords(row.Str("state")) == null || IsTrue(row, "can_amend");

        internal static List<TacSimKitPick> TermPicks() => Fields.Select(one => new TacSimKitPick { Id = one.Field, Words = one.Label }).ToList();
        internal static string LabelOfField(string field) => Fields.FirstOrDefault(one => one.Field == field).Label;
        private static string TermOfField(string field) => Fields.FirstOrDefault(one => one.Field == field).Term;
        /// <summary>The row of the term that an entry changes, or null.</summary>
        internal static string KeyOfField(string operation, string field) => TermOfField(field) is { } term ? $"op:{operation}:{term}" : null;
        internal static bool IsTime(string field) => field == "notice" || field == "window";
        /// <summary>What the box of a term takes, in the words of a hint. Null for one that only clears.</summary>
        internal static string TakesOf(string field) => field == "notice" ? $"{TacSimChartWords.Span(LeastNoticeHours * Hour)} to {TacSimChartWords.Span(MostNoticeHours * Hour)} ({LeastNoticeHours / 24} to {MostNoticeHours / 24} game days)"
            : IsTime(field) ? "how long the window stays open" : Fields.FirstOrDefault(one => one.Field == field).Takes is { } takes ? $"It takes: {takes}." : null;

        /// <summary>The hours of the game in what the player typed, as real hours or as days of the game. Null when it is no time, or no whole hour of the game.</summary>
        internal static long? GameHours(string typed, bool isReal)
        {
            if (!decimal.TryParse((typed ?? string.Empty).Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal amount) || amount <= 0m || amount > 100_000m) return null;
            decimal hours = amount * (isReal ? (decimal)TacSimIcRate.Now : 24m);
            return hours == decimal.Truncate(hours) && hours >= 1m ? (long)hours : (long?)null;
        }

        internal static TacSimAct DeclareAct(JsonNode frame, string objective)
        {
            var gate = PortGateButton.From(frame ?? JsonNode.NewObject(), "can_declare");
            string command = TacSimEconomyParsers.FormatOpDeclareCommand(objective);
            var act = gate.Interactable && command.Length == 0
                ? TacSimAct.Off("Declare", (objective ?? string.Empty).IndexOf('=') >= 0 ? NoEqualSign : NotSaidFor)
                : TacSimAct.From("Declare", gate, command);
            act.GoesOnce = true;
            return Dressed(act, DeclareId);
        }

        /// <param name="value">What the player typed. Of a time it is a number, and <paramref name="isReal"/> says of what.</param>
        internal static TacSimAct TermAct(JsonNode row, string field, string value, bool isReal)
        {
            const string label = "Set the term";
            TacSimAct Made()
            {
                if (LabelOfField(field) == null) return TacSimAct.Off(label, PickTerm);
                string to = TakesOf(field) == null ? "none" : IsTime(field) ? GameHours(value, isReal)?.ToString(CultureInfo.InvariantCulture) : value;
                string command = TacSimEconomyParsers.FormatOpTermsCommand(Plain(row, "id"), field, to);
                var gate = PortGateButton.From(row, "can_amend");
                return gate.Interactable && command.Length == 0 ? TacSimAct.Off(label, IsTime(field) && !string.IsNullOrWhiteSpace(value) ? "Type a time of whole game hours." : NotSaidWhat) : TacSimAct.From(label, gate, command);
            }
            var act = Dressed(Made(), TermId);
            act.GoesOnce = true;
            return act;
        }

        /// <summary>Adds a unit by its number, and takes one out: for staff, and for a unit that is in no list.</summary>
        internal static (TacSimAct Add, TacSimAct Take) UnitActs(JsonNode row, string unit)
        {
            bool none = TacSimEconomyParsers.FormatOpJoinCommand(Plain(row, "id"), unit).Length == 0;
            string number = (unit ?? string.Empty).Trim().TrimStart('#');
            var gate = PortGateButton.From(row, "can_join");
            var add = Dressed(!gate.Offered || !TakesUnits(row) ? new TacSimAct { Label = "Add a unit", Offered = false } : none && gate.Interactable ? TacSimAct.Off("Add a unit", NoUnit)
                : TacSimAct.From("Add a unit", gate, TacSimEconomyParsers.FormatOpJoinCommand(Plain(row, "id"), unit)), AddId);
            add.GoesOnce = true;
            var can = PortGateButton.From(row, "can_withdraw");
            var take = none && can.Interactable ? Dressed(TacSimAct.Off("Take it out", NoUnit), TakeId) : TakeOutOf(row, TakeId, "Take it out", number, $"unit #{number}");
            // While it is settled the button is there only when the server allows it.
            if (!TakesUnits(row) && !can.Interactable) take.Offered = false;
            return (add, take);
        }

        /// <summary>The ships of the player, for the box. One that is in the operation is off.</summary>
        internal static List<TacSimKitPick> ShipPicks(JsonNode row, JsonNode hulls)
        {
            var units = row["units"].AsArray() ?? new List<JsonNode>();
            return TacSimFeedWords.Rows(hulls).Where(hull => IsText(hull, "hull_id")).Select(hull => new TacSimKitPick
            {
                Id = hull.Str("hull_id"), Words = Plain(hull, "hull_name"), Aside = hull.Str("hull_id"), WhyOff = units.Exists(unit => unit.Str("id") == hull.Str("hull_id")) ? "in it" : null,
            }).ToList();
        }
    }
}
