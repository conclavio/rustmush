using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimMoneyRows;
using static TacSim.UI.TacSimMoneyState;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// The contracts of the player and of the organizations that the player acts for, from `contracts` of `port.finance`: the list, the terms of the open one,
    /// and its acts. Only those acts stand there that its state has, and each says why it is off in the words of the server.
    /// </summary>
    internal static class TacSimContractRows
    {
        internal const string Order = "yours first, then your organizations', the newest first", OrderWithFinished = Order + ", and finished ones last", PickOne = "Pick a contract to read its terms.", ShowFinished = "Show finished contracts", ShowAll = "Show all", ShowLess = "Show less", FinishedKey = "contracts:finished", FinishedId = "contracts:finished";
        private const string Unknown = TacSimFeedWords.Unknown;

        internal static readonly IReadOnlyList<TacSimKitColumn> Columns = new[] { new TacSimKitColumn { Grows = true, Least = 200f }, new TacSimKitColumn() };
        /// <summary>A tick before its words.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> TickColumns = new[] { new TacSimKitColumn { Least = 26f }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn() };
        /// <summary>A party or a term and what there is to say of it.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> TermColumns = new[] { new TacSimKitColumn { Grows = true, Least = 150f }, new TacSimKitColumn { IsRight = true }, new TacSimKitColumn() };
        /// <summary>A condition with its number, and whether it is met.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> ConditionColumns = new[] { new TacSimKitColumn { Least = 30f }, new TacSimKitColumn { Grows = true, Least = 200f }, new TacSimKitColumn { Least = 72f, IsRight = true }, new TacSimKitColumn() };

        private static List<JsonNode> ListOf(JsonNode list) => list.AsArray();
        private static string NameOf(JsonNode row) => Plain(row, "name", "a contract without a name");
        internal static JsonNode Of(TacSimMoneyLook look, string id) => id == null ? null : look.Rows(Contracts).Find(row => Id(row) == id);

        internal static (string Word, TacSimKitTone Tone) ChipOf(JsonNode row)
        {
            switch (row.Str("state"))
            {
                case "draft": return ("draft", TacSimKitTone.Plain);
                case "offered": return ("offered", TacSimKitTone.Live);
                case "active": return ("in force", TacSimKitTone.Plain);
                case "ready_to_settle": return ("ready to settle", TacSimKitTone.Plain);
                case "disputed": return ("disputed", TacSimKitTone.Bad);
                case "settled": return ("settled", TacSimKitTone.Plain);
                case "canceled": return ("canceled", TacSimKitTone.Plain);
                case "expired": return ("expired", TacSimKitTone.Plain);
                case null: return (Unknown, TacSimKitTone.Open);
                default: return (row.Str("state").Replace('_', ' '), TacSimKitTone.Open);
            }
        }

        // ---- Which of them wait for the player --------------------------------------------------------------------------

        private static List<JsonNode> ToAttest(JsonNode row) => (ListOf(row["conditions"]) ?? new List<JsonNode>()).FindAll(condition => IsTrue(condition, "can_attest") && !IsTrue(condition, "is_met") && condition["number"].IsNumber);

        /// <summary>It is offered and the player has not accepted it, or a word of the player's is wanted: how a dispute ends, or that a condition is true.</summary>
        internal static bool WantsPlayer(JsonNode row) => row.Str("state") == "offered" && !IsTrue(row, "accepted_by_you") || IsTrue(row, "can_agree") || ToAttest(row).Count > 0;

        /// <summary>The soonest to close first, then by name, and what has no end behind them.</summary>
        internal static List<JsonNode> InOrder(TacSimMoneyLook look) => look.Rows(Contracts).OrderBy(row => TacSimMoneyWords.SecondsTo(row["deadline"], look.Frame(Contracts), 0d) ?? double.MaxValue).ThenBy(NameOf, StringComparer.OrdinalIgnoreCase).ToList();

        // ---- Words ------------------------------------------------------------------------------------------------------

        /// <summary>`you put in 0 cr and get 200 cr`. With more than one way to end each has a sum of its own, and the contract has them.</summary>
        private static string Stake(JsonNode row)
        {
            var outcomes = ListOf(row["outcomes"]);
            string who = Whose(row, "you", name => name), s = IsTrue(row, "is_personal") ? string.Empty : "s";
            string gets = outcomes == null || outcomes.Count == 0 ? $", and what comes back is {Unknown}" : outcomes.Count > 1 ? $", and what comes back goes by how it ends" : $" and get{s} {TacSimMoneyWords.Amount(outcomes[0], "you_get")}";
            return $"{who} put{s} in {TacSimMoneyWords.Amount(row, "you_pay")}{gets}";
        }

        private static string Met(JsonNode row) => row["conditions_total"].IsNumber && row["conditions_satisfied"].IsNumber ? row.Long("conditions_total") == 0L ? "no conditions" : $"{row.Long("conditions_satisfied")} of {row.Long("conditions_total")} {(row.Long("conditions_total") == 1L ? "condition" : "conditions")} met" : $"how many conditions are met is {Unknown}";

        private static string Closes(JsonNode row, TacSimMoneyLook look) => IsNullField(row, "deadline") ? null : $"closes {TacSimMoneyWords.Clock(row["deadline"], look.Frame(Contracts), look.Passed(Contracts))}";
        private static bool IsOver(JsonNode row) => IsTrue(row, "is_terminal");

        /// <summary>The sum of one way to end, by the name that its terms give it.</summary>
        private static string Ending(JsonNode outcome) => IsNullField(outcome, "name") ? "When it ends well" : TacSimFeedWords.Capital(Plain(outcome, "name").Replace('_', ' '));

        // ---- Acts -------------------------------------------------------------------------------------------------------

        /// <summary>The acts of its state. One that the state does not have stands there only when the server allows it all the same.</summary>
        internal static List<TacSimAct> ActsOf(JsonNode row, TacSimMoneyLook look)
        {
            string id = Id(row), state = row.Str("state"), name = NameOf(row), who = Whose(row, "yourself", of => of);
            var outcomes = ListOf(row["outcomes"]);
            var acts = new List<TacSimAct>();
            TacSimAct Add(bool isItsState, string gate, string label, string verb, string tail, string names, string key, bool isComplete = true)
            {
                if (!isItsState && !IsTrue(row, gate)) return null;
                var act = Dressed(Ends(label, PortGateButton.From(row, gate), id == null ? null : $"@contract/{verb} #{id}{tail}", names, isComplete), $"contract:{id}:{key}");
                if (act.Offered) acts.Add(look.Wire(act, Contracts));
                return act;
            }
            bool priced = IsText(row, "you_pay_text") && outcomes != null && outcomes.All(end => IsText(end, "you_get_text"));
            // Whoever speaks for more than one party accepts for the one of this row, and reads which that is.
            bool named = IsText(row, "accept_as") && (IsTrue(row, "is_personal") || IsFalse(row, "is_personal") && IsText(row, "organization_name"));
            Add(state == "offered" && !IsTrue(row, "accepted_by_you"), "can_accept", "Accept", "accept", $" as={Plain(row, "accept_as")}", $"accepts {name} for {who}. {TacSimFeedWords.Capital(Stake(row))}.", "accept", priced && named);
            Add(state == "active" || state == "ready_to_settle", "can_dispute", "Dispute", "dispute", string.Empty, $"stops {name} until everybody in it agrees how it ends", "dispute");
            Add(state == "disputed", "can_agree", "Agree to settle", "agree", "=settle", $"agrees that {name} pays out by its terms", "settle");
            Add(state == "disputed", "can_agree", "Agree to refund", "agree", "=refund", $"agrees that {name} gives back what was put in", "refund");
            // Of an offer of somebody else the server says that there is no such contract, so the button is not there while the player cannot.
            if (!IsFalse(row, "can_cancel") && Add(state == "draft" || state == "offered", "can_cancel", "Cancel", "cancel", string.Empty, $"cancels {name}", "cancel") is { } cancel) Red(cancel, $"contract:{id}:cancel");
            return acts;
        }

        /// <summary>
        /// That a condition is true. There is no button where nobody says it by hand, or where it is met. Of one that is somebody else's the server speaks with
        /// numbers from 0, so beside a live contract there is none either. The number that goes out is that of the server.
        /// </summary>
        internal static TacSimAct AttestOf(JsonNode row, JsonNode condition, TacSimMoneyLook look)
        {
            var gate = PortGateButton.From(condition, "can_attest");
            bool waits = row.Str("state") == "offered" || row.Str("state") == "draft";
            if (!gate.Offered || IsTrue(condition, "is_met") || !condition["number"].IsNumber || !gate.Interactable && !waits && !gate.IsUnknown) return null;
            string id = Id(row), n = Id(condition, "number");
            return look.Wire(Dressed(Ends("Attest", gate, id == null ? null : $"@contract/attest #{id}={n}", $"says that this is true in {NameOf(row)}: {Plain(condition, "text")}", IsText(condition, "text")), $"contract:{id}:attest:{n}"), Contracts);
        }

        // ---- Rows -------------------------------------------------------------------------------------------------------

        /// <summary>One that waits for the player, on the overview, with its acts.</summary>
        internal static TacSimKitTableRow Waiting(JsonNode row, TacSimMoneyLook look)
        {
            string id = Id(row);
            var acts = new List<TacSimAct> { new TacSimAct { Id = $"contract:{id}:read", Label = "Read it", Local = () => look.Open(TacSimMoneySection.Contracts, id) } };
            var attests = ToAttest(row);
            if (row.Str("state") == "offered" && !IsTrue(row, "accepted_by_you") || IsTrue(row, "can_agree")) acts.AddRange(ActsOf(row, look).Where(act => act.Label == "Accept" || act.Label.StartsWith("Agree", StringComparison.Ordinal)));
            // Of several conditions only their rows say which is which.
            if (attests.Count == 1) acts.Add(AttestOf(row, attests[0], look));
            return Told(new TacSimKitTableRow
            {
                Key = $"contract:{Plain(row, "id")}", Acts = acts.ToArray(),
                Cells = new[]
                {
                    new TacSimKitCell { Words = "Contract", Ink = TacSimKitInk.Quiet },
                    new TacSimKitCell { Words = NameOf(row), IsStrong = true, Second = Joined(Stake(row), Met(row), Closes(row, look), TacSimMoneyWords.OfOrganization(row)) },
                    new TacSimKitCell { Tag = ChipOf(row) },
                },
            }, look);
        }

        /// <summary>All of them in the order of the server, and at the foot the tick for those that are over.</summary>
        internal static List<TacSimKitTableRow> List(TacSimMoneyLook look, string open, Action<string> turn, bool showsFinished, Action toggle)
        {
            TacSimKitCell Small(string words) => new TacSimKitCell { Words = words, Ink = TacSimKitInk.Quiet };
            var rows = look.Rows(Contracts).ConvertAll(row =>
            {
                string id = Id(row);
                return new TacSimKitTableRow
                {
                    Key = $"contract:{Plain(row, "id")}", IsPicked = open != null && id == open, Open = id == null ? (Action)null : () => turn(id),
                    Cells = new[] { new TacSimKitCell { Words = NameOf(row), IsStrong = true } },
                    Body = new[] { Small(Joined(Stake(row), Met(row))), Small(Joined($"contract #{Plain(row, "id")}", TacSimMoneyWords.OfOrganization(row))), new TacSimKitCell { Tag = ChipOf(row), TagIsFirst = true, OverTag = 4f } },
                };
            });
            var left = LeftOut(look, Contracts);
            if (rows.Count == 0 && left.Count == 0) rows.Add(new TacSimKitTableRow { Key = "none:contracts", Says = NoContract });
            rows.AddRange(left);
            rows.Add(new TacSimKitTableRow { Key = FinishedKey, Set = 1, Tick = showsFinished ? TacSimTick.On : TacSimTick.Off, Open = toggle, Cells = new[] { null, new TacSimKitCell { Words = ShowFinished } } });
            return rows;
        }

        /// <summary>The parties, the terms and the conditions of the open one.</summary>
        /// <param name="fit">The words of a condition cut to one line, and whole on as many lines as they take. Null when all of them have room on one. With an act beside them they have less.</param>
        /// <param name="isWhole">Whether the player has opened the words of this condition, by its number.</param>
        internal static List<TacSimKitTableRow> Parts(JsonNode row, TacSimMoneyLook look, Func<string, bool, (string Cut, string Whole)?> fit, Func<string, bool> isWhole, Action<string> toggle)
        {
            string key = $"contract:{Id(row)}";
            var rows = new List<TacSimKitTableRow>();
            void Head(string what, string words, string aside = null) => rows.Add(new TacSimKitTableRow { Key = $"{key}:{what}", Group = words, Aside = aside });
            void Term(string what, string label, string words, bool isFigure = false) => rows.Add(new TacSimKitTableRow { Key = $"{key}:{what}", Cells = new[] { new TacSimKitCell { Words = label }, new TacSimKitCell { Words = words, IsFigure = isFigure, IsWhole = true } } });

            Head("parties", "Parties");
            var parties = ListOf(row["parties"]);
            if (parties == null) rows.Add(new TacSimKitTableRow { Key = $"{key}:parties:none", Says = $"Who is in it is {Unknown}." });
            for (int i = 0; parties != null && i < parties.Count; i++)
                rows.Add(new TacSimKitTableRow
                {
                    Key = $"{key}:party:{i}",
                    Cells = new[] { new TacSimKitCell { Words = Party(parties[i]), IsStrong = true, Second = IsTrue(parties[i], "is_yours") ? "your side" : null }, new TacSimKitCell { Words = IsTrue(parties[i], "has_accepted") ? "has accepted" : IsFalse(parties[i], "has_accepted") ? "has not accepted" : $"whether it is accepted is {Unknown}", IsWhole = true } },
                });

            Head("terms", "Terms");
            string who = Whose(row, "You", name => name), s = IsTrue(row, "is_personal") ? string.Empty : "s";
            Term("pay", $"{who} put{s} in", TacSimMoneyWords.Amount(row, "you_pay"), isFigure: true);
            var outcomes = ListOf(row["outcomes"]);
            if (outcomes == null) rows.Add(new TacSimKitTableRow { Key = $"{key}:outcomes:none", Says = $"What it pays is {Unknown}." });
            for (int i = 0; outcomes != null && i < outcomes.Count; i++) Term($"outcome:{i}", $"{Ending(outcomes[i])}, {(IsTrue(row, "is_personal") ? "you get" : $"{who} gets")}", TacSimMoneyWords.Amount(outcomes[i], "you_get"), isFigure: true);
            if (Closes(row, look) is { } closes && !IsOver(row)) Term("closes", "Closes", closes.Substring("closes ".Length));

            var conditions = ListOf(row["conditions"]);
            Head("conditions", "Conditions", conditions == null ? null : Met(row));
            if (conditions == null) rows.Add(new TacSimKitTableRow { Key = $"{key}:conditions:none", Says = $"Its conditions are {Unknown}." });
            for (int i = 0; conditions != null && i < conditions.Count; i++) rows.Add(Condition(row, conditions[i], i, key, look, fit, isWhole, toggle));
            return rows;
        }

        private static TacSimKitTableRow Condition(JsonNode row, JsonNode condition, int at, string key, TacSimMoneyLook look, Func<string, bool, (string Cut, string Whole)?> fit, Func<string, bool> isWhole, Action<string> toggle)
        {
            string text = Plain(condition, "text"), which = $"{key}:condition:{at}";
            var act = AttestOf(row, condition, look);
            var words = new TacSimKitCell { Words = text };
            if (fit(text, act != null) is { } lines)
            {
                bool whole = isWhole(which);
                words = new TacSimKitCell { IsStacked = true, Parts = new (string, Action)[] { (whole ? lines.Whole : lines.Cut, null), (whole ? ShowLess : ShowAll, () => toggle(which)) } };
            }
            return Told(new TacSimKitTableRow
            {
                Key = which, Set = 1, FromTop = true, Acts = act == null ? Array.Empty<TacSimAct>() : new[] { act },
                Cells = new[] { new TacSimKitCell { Words = (at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), IsFigure = true }, words, new TacSimKitCell { Words = IsTrue(condition, "is_met") ? "met" : IsFalse(condition, "is_met") ? "not met" : Unknown, IsWhole = true, Ink = IsTrue(condition, "is_met") ? TacSimKitInk.Plain : TacSimKitInk.Quiet } },
            }, look);
        }
    }
}
