using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimMoneyRows;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>
    /// The hulls in salvage that the player has a part in, and the restored ones that a recovery house sells (board 11-4), from `salvage` and `used_hulls` of
    /// `port.operations`. Whoever holds a hull files the claim, and anybody else with a part in it can contest that one.
    /// </summary>
    internal static class TacSimSalvageRows
    {
        internal const string ClaimsHead = "Your claims", SaleHead = "Restored hulls for sale", NoClaim = "You have a part in no salvage claim.", NoHull = "No recovery house has a hull for sale.", PickGround = "Pick a ground.",
            NotFiled = "No claim has been filed yet.", IsPaused = "The time to contest it is paused.", WindowOver = "The time to contest it is over.", TitleAlone = "your title alone, which never defeats a lawful claim";
        private const string Unknown = TacSimFeedWords.Unknown;

        internal static readonly IReadOnlyList<TacSimKitColumn> Columns = new[] { new TacSimKitColumn { Head = "Hull", Grows = true, Least = 220f }, new TacSimKitColumn { Head = "State", Least = 110f }, new TacSimKitColumn { Head = "Time, or price", Least = 216f }, new TacSimKitColumn() };
        /// <summary>A ground under a claim: whether it is picked, its name, and what it rests on.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> GroundColumns = new[] { new TacSimKitColumn { Least = 26f }, new TacSimKitColumn { Least = 130f }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn() };

        /// <summary>The grounds of a contest. The first has the word of no ground, and the server takes the strongest one that the player holds.</summary>
        internal static readonly IReadOnlyList<(string Word, string Name, string Says)> Grounds = new[]
        {
            (string.Empty, "Without a ground", "the registry takes the strongest that you hold"), ("recovery", "Recovery", "your own record of an unlawful recovery"),
            ("procedure", "Procedure", "the registry's own records"), ("right", "Right", "an authorization of yours that bound them"),
        };

        private static readonly Dictionary<string, string> Parts = new Dictionary<string, string> { { "custodian", "you hold it" }, { "title", "you answer for its title" }, { "landholder", "it lay on your block" }, { "evidence", "you hold evidence of the recovery" } };

        private static string IdOf(JsonNode row) => IsText(row, "hull_id") ? row.Str("hull_id") : null;
        private static string NameOf(JsonNode row) => Plain(row, "hull_name", "hull without a name");
        private static string NumberOf(IReadOnlyList<JsonNode> all, JsonNode row) => TacSimJobWords.Number(all, row, NameOf, "hull_id") is { } number ? $" ({number})" : string.Empty;

        /// <summary>Whether the player holds evidence of how the hull was recovered, and can hand it to somebody.</summary>
        internal static bool HasEvidence(JsonNode row) => IdOf(row) != null && Has(row, "evidence");

        // ---- Claims -----------------------------------------------------------------------------------------------------

        /// <summary>What the player opened and picked for a contest.</summary>
        internal sealed class Contests
        {
            /// <summary>The hull whose grounds lie open, by its number, or null.</summary>
            public string Open;
            /// <summary>The word of the picked ground, or null for none.</summary>
            public string Ground;
            public Action<string> Turn = _ => { };
            public Action<string> Pick = _ => { };
        }

        internal static List<TacSimKitTableRow> Of(JsonNode custody, JsonNode usedHulls, TacSimJobsLook look, Contests contests)
        {
            var rows = new List<TacSimKitTableRow>();
            void Group(string key, string head, JsonNode list, string none, Func<JsonNode, IReadOnlyList<JsonNode>, IEnumerable<TacSimKitTableRow>> rowsOf)
            {
                var all = TacSimFeedWords.Rows(list);
                rows.Add(new TacSimKitTableRow { Key = key, Group = head, Aside = all.Count > 0 ? TacSimJobsPage.Count(all.Count) : null });
                rows.AddRange(all.SelectMany(row => rowsOf(row, all)));
                var left = (list == null ? new[] { TacSimFeedWords.UnknownList } : LeftOutOf(list)).ToList();
                if (all.Count == 0 && left.Count == 0) left.Add(none);
                rows.AddRange(left.Select((line, i) => new TacSimKitTableRow { Key = $"{key}:left:{i}", Says = line }));
            }
            Group("claims", ClaimsHead, custody, NoClaim, (row, all) => Claim(row, all, look, contests));
            Group("sale", SaleHead, usedHulls, NoHull, (row, all) => new[] { Sale(row, all, look) });
            return rows;
        }

        /// <summary>How long the claim can still be contested, in real seconds. Null while it is paused, when the time is over for good, and when nobody has said.</summary>
        private static double? WindowOf(JsonNode row, TacSimJobsLook look) => row.Str("claim_status") == "filed" && IsFalse(row, "claim_window_paused") && row["claim_window_ends_utc"].IsNumber && look.Frame["now_utc"].IsNumber
            ? row.Long("claim_window_ends_utc") - look.Frame.Long("now_utc") - Math.Max(0d, look.Passed) : (double?)null;

        internal static bool Counts(JsonNode custody, TacSimJobsLook look) => TacSimFeedWords.Rows(custody).Exists(row => WindowOf(row, look) > 0d);

        private static IEnumerable<TacSimKitTableRow> Claim(JsonNode row, IReadOnlyList<JsonNode> all, TacSimJobsLook look, Contests contests)
        {
            string id = IdOf(row), number = NumberOf(all, row), status = row.Str("claim_status");
            var made = new TacSimKitTableRow
            {
                Key = $"hull:{id}", Cells = new[]
                {
                    new TacSimKitCell { Words = $"{NameOf(row)}{number}", IsStrong = true, Second = Joined(Where(row), Part(row)) },
                    new TacSimKitCell { Words = status == "owed" ? "no claim filed yet" : status == "filed" ? "claim filed" : Unknown }, status == "filed" ? Window(row, look) : null,
                },
            };
            var contest = PortGateButton.From(row, "can_contest");
            string closed = contest.Offered ? WhyClosed(row, look, contest.Reason) : null;
            bool isOpen = contest.Offered && closed == null && id != null && contests.Open == id;
            var box = Reads($"hull:{id}:box", "Read the black box", id == null ? null : TacSimEconomyParsers.FormatSalvageInspectCommand(id));
            look.Put(made, box, File(row, id, number), contest.Offered ? Contest(row, id, number, contest, closed, isOpen, contests) : null);
            yield return made;
            if (!isOpen) yield break;
            foreach (var (word, name, says) in Grounds)
            {
                // While the claim can be contested at all, only the one without a ground has a flag. The server answers for the others.
                bool can = word.Length > 0 || contest.Interactable;
                string rests = word.Length == 0 && IsTitleAlone(row) ? TitleAlone : says;
                yield return new TacSimKitTableRow
                {
                    Key = $"hull:{id}:ground:{word}", Set = 1, Radio = can ? contests.Ground == word : (bool?)null, Open = can && contests.Ground != word ? () => contests.Pick(word) : (Action)null,
                    Cells = new[] { null, new TacSimKitCell { Words = name, IsWhole = true, Ink = can ? TacSimKitInk.Plain : TacSimKitInk.Second }, new TacSimKitCell { Words = can ? rests : contest.Reason ?? PortGateButton.NotSaid, Ink = TacSimKitInk.Quiet, Span = 2 } },
                };
            }
        }

        private static bool Has(JsonNode row, string role) => row["roles"].AsArray()?.Exists(one => one.AsString() == role) == true;
        /// <summary>Without evidence the server takes the title as the ground, and that one never wins.</summary>
        private static bool IsTitleAlone(JsonNode row) => Has(row, "title") && !Has(row, "evidence");

        /// <summary>Why the claim can be contested on no ground at all now, or null. The command asks for an open window before it looks at a ground.</summary>
        /// <param name="reason">That of the server, which is the same for each ground then.</param>
        private static string WhyClosed(JsonNode row, TacSimJobsLook look, string reason)
        {
            if (row.Str("claim_status") == "owed") return reason ?? NotFiled;
            if (IsTrue(row, "claim_window_paused")) return reason ?? IsPaused;
            if (!IsWindowOver(row, look)) return null;
            // The window can have run out since the answer, and its reason was for another thing then.
            bool wasOver = !(row["claim_window_ends_utc"].IsNumber && look.Frame["now_utc"].IsNumber && row.Long("claim_window_ends_utc") > look.Frame.Long("now_utc"));
            return wasOver && reason != null ? reason : WindowOver;
        }

        private static bool IsWindowOver(JsonNode row, TacSimJobsLook look) => row.Str("claim_status") == "filed" && (WindowOf(row, look) is { } left ? left <= 0d : IsFalse(row, "claim_window_paused") && IsNullField(row, "claim_window_ends_utc"));

        private static string Where(JsonNode row)
        {
            string carrier = IsText(row, "carrier_name") ? $"the {row.Str("carrier_name")}" : "an unknown ship";
            return IsTrue(row, "in_space") ? $"in tow of {carrier}, in space" : IsFalse(row, "in_space") ? $"brought to {Plain(row, "port_name", "an unknown port")} by {carrier}" : "where it is is unknown";
        }

        private static string Part(JsonNode row)
        {
            var roles = row["roles"].AsArray();
            return roles == null ? null : roles.Count == 0 ? "you were told of the claim" : string.Join(", ", roles.Select(role => Parts.TryGetValue(role.AsString(Unknown), out string words) ? words : role.AsString(Unknown).Replace('_', ' ')));
        }

        private static TacSimKitCell Window(JsonNode row, TacSimJobsLook look)
        {
            string contests = row["claim_contest_count"].IsNumber ? $"{TacSimTradeWords.Count(row.Long("claim_contest_count"))} {(row.Long("claim_contest_count") == 1L ? "contest" : "contests")}" : "how many contests is unknown";
            string words;
            if (IsTrue(row, "claim_window_paused")) words = "the time to contest it is paused";
            else if (WindowOf(row, look) is { } left) words = left > 0d ? $"can be contested for {TacSimMoneyWords.Span(left).Replace(' ', '\u00a0')} more" : "the time to contest it is over";
            else words = IsFalse(row, "claim_window_paused") && IsNullField(row, "claim_window_ends_utc") ? "the time to contest it is over" : "how long it can be contested is unknown";
            return new TacSimKitCell { Words = words, Second = contests };
        }

        private static TacSimAct File(JsonNode row, string id, string number)
        {
            var act = TacSimAct.From("File claim", PortGateButton.From(row, "can_file"), id == null ? null : $"+salvage/claim {id} go", $"files your claim on the {NameOf(row)}{number}. It can be contested for a time.");
            act.Id = $"hull:{id}:file";
            return act.Offered ? act : null;
        }

        /// <summary>The button opens the grounds, and sends with one that is picked.</summary>
        private static TacSimAct Contest(JsonNode row, string id, string number, PortGateButton gate, string closed, bool isOpen, Contests contests)
        {
            TacSimAct act;
            if (closed != null) act = TacSimAct.Off("Contest", closed);
            else if (!isOpen) act = new TacSimAct { Label = "Contest", Local = id == null ? (Action)null : () => contests.Turn(id) };
            else if (contests.Ground == null || contests.Ground.Length == 0 && !gate.Interactable) act = TacSimAct.Off("Contest", PickGround);
            else
            {
                string word = contests.Ground, on = word == "recovery" ? "on its unlawful recovery" : word == "procedure" ? "on its procedure" : word == "right" ? "on your own right" : IsTitleAlone(row) ? "on your title alone. A title alone never defeats a lawful claim" : "on the strongest ground that you hold";
                act = TacSimAct.From(word.Length == 0 ? "Contest" : $"Contest: {word}", new PortGateButton(true, true, null), TacSimEconomyParsers.FormatSalvageContestCommand(id, word, true), $"contests the claim on the {NameOf(row)}{number} {on}.");
            }
            act.Id = $"hull:{id}:contest";
            return act;
        }

        // ---- For sale ---------------------------------------------------------------------------------------------------

        private static TacSimKitTableRow Sale(JsonNode row, IReadOnlyList<JsonNode> all, TacSimJobsLook look)
        {
            string id = IdOf(row), name = $"{NameOf(row)}{NumberOf(all, row)}", kind = Plain(row, "class", Unknown), house = Plain(row, "house_name", Unknown), port = Plain(row, "port_name", Unknown);
            string price = row["price_minor"].IsNumber ? TacSimKitWords.Credits(row.Long("price_minor")) : null;
            var made = new TacSimKitTableRow
            {
                Key = $"sale:{id}", Cells = new[]
                {
                    new TacSimKitCell { Words = name, IsStrong = true, Second = Joined(kind == Unknown ? "of an unknown class" : kind, $"at {port}", $"from {house}") }, new TacSimKitCell { Words = "for sale" },
                    price == null ? new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet } : new TacSimKitCell { Words = price, IsFigure = true },
                },
            };
            var gate = PortGateButton.From(row, "can_buy");
            if (gate.Interactable && (price == null || kind == Unknown || house == Unknown || port == Unknown)) gate = gate.Off(TacSimJobRows.NotAllTerms);
            string what = kind.Length > 0 && "aeiouAEIOU".IndexOf(kind[0]) >= 0 ? "an" : "a";
            var act = Dressed(TacSimAct.From("Buy", gate, id == null ? null : $"+salvage/buy {id} go", $"buys {name}, {what} {kind} at {port}, from {house} for {price}."), $"hull:{id}:buy", price);
            look.Put(made, act.Offered ? act : null);
            return made;
        }
    }
}
