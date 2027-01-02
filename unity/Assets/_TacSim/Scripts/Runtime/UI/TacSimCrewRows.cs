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
    /// The people for hire in the room and those whom the player has hired (board 11-3), from `crew_for_hire` and `crew` of `port.jobs`, in the order of the
    /// server. Of somebody who is held nothing says where they are.
    /// </summary>
    internal static class TacSimCrewRows
    {
        internal const string ForHireHead = "For hire in this room", CrewHead = "Your crew", NobodyForHire = "Nobody here is for hire.", NobodyHired = "You have hired nobody.", NoTerms = "The server did not send the terms.", ArrearsUnknown = "Whether you owe any wages is unknown.";
        private const string Unknown = TacSimFeedWords.Unknown, Ship = "ship", Unit = "unit", Captured = "captured";

        internal static readonly IReadOnlyList<TacSimKitColumn> Columns = new[] { new TacSimKitColumn { Head = "Who", Grows = true, Least = 220f }, new TacSimKitColumn { Head = "State", Least = 150f }, new TacSimKitColumn { Head = "Wage", Least = 176f }, new TacSimKitColumn() };
        /// <summary>Of a low row under somebody: a pill, and the words behind it.</summary>
        internal static readonly IReadOnlyList<TacSimKitColumn> UnderColumns = new[] { new TacSimKitColumn { Least = 60f }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn() };

        /// <summary>A wage is paid for each game day, which is an hour of the player at the usual rate of the clock.</summary>
        internal static string Line => TacSimJobWords.IsDayAnHour ? "a wage is by the hour, which is a game day" : "a wage is by the game day";

        private static string NameOf(JsonNode row) => Plain(row["person"], "name", Unknown);
        private static string IdOf(JsonNode row) => IsText(row["person"], "id") ? row["person"].Str("id") : null;
        private static string ActId(JsonNode row, string does) => $"crew:{IdOf(row) ?? Unknown}:{does}";

        /// <summary>The name, with its number where another one in the list has the same.</summary>
        private static TacSimKitCell Who(JsonNode row, IReadOnlyList<JsonNode> all, string facts)
        {
            string number = all.Count(one => NameOf(one) == NameOf(row)) > 1 ? IdOf(row) : null;
            return new TacSimKitCell { Words = $"{NameOf(row)}{(number == null ? string.Empty : $" ({number})")}", IsStrong = true, Second = facts };
        }

        private static TacSimKitCell Wage(JsonNode row)
        {
            var (words, under) = TacSimJobWords.Wage(row);
            return new TacSimKitCell { Words = words, Second = under, Ink = words == Unknown || words == TacSimJobWords.NoWage ? TacSimKitInk.Quiet : TacSimKitInk.Plain };
        }

        /// <summary>A head, its rows, and what the server left out of them.</summary>
        /// <param name="list">The section, or null when it did not come.</param>
        private static IEnumerable<TacSimKitTableRow> Group(string key, string head, JsonNode list, string none, Func<JsonNode, IReadOnlyList<JsonNode>, IEnumerable<TacSimKitTableRow>> rowsOf)
        {
            var all = TacSimFeedWords.Rows(list);
            yield return new TacSimKitTableRow { Key = key, Group = head, Aside = all.Count > 0 ? TacSimJobsPage.Count(all.Count) : null };
            foreach (var row in all.SelectMany(row => rowsOf(row, all))) yield return row;
            int i = 0;
            foreach (string line in list == null ? new[] { TacSimFeedWords.UnknownList } : LeftOutOf(list)) yield return new TacSimKitTableRow { Key = $"{key}:left:{i++}", Says = line };
            if (all.Count == 0 && i == 0) yield return new TacSimKitTableRow { Key = $"{key}:none", Says = none };
        }

        /// <param name="offered">How many players offer to work on the board of this port, and whether that is all of them. Null while nobody knows, and for none.</param>
        internal static List<TacSimKitTableRow> Of(JsonNode forHire, JsonNode crew, TacSimJobsLook look, (int Many, bool IsAll)? offered, Action openBoard, Action openDebts)
        {
            var rows = Group("for-hire", ForHireHead, forHire, NobodyForHire, (row, all) => new[] { ForHire(row, all, look) }).ToList();
            if (offered is { } players && players.Many > 0)
                rows.Add(new TacSimKitTableRow { Key = "offered", Cells = new[] { new TacSimKitCell { Parts = new[] { (OfferedWords(players.Many, players.IsAll), openBoard) }, Ink = TacSimKitInk.Quiet, Span = 3 } } });
            rows.AddRange(Group("crew", CrewHead, crew, NobodyHired, (row, all) => Hired(row, all, look, openDebts)));
            return rows;
        }

        private static string OfferedWords(int many, bool isAll) => !isAll ? "Players offer to work, on the board" : many == 1 ? "1 player offers to work, on the board" : $"{many} players offer to work, on the board";

        // ---- For hire ---------------------------------------------------------------------------------------------------

        private static TacSimKitTableRow ForHire(JsonNode row, IReadOnlyList<JsonNode> all, TacSimJobsLook look)
        {
            var made = new TacSimKitTableRow { Key = $"hire:{IdOf(row) ?? NameOf(row)}", Cells = new[] { Who(row, all, Joined(TacSimJobWords.Rank(row), TacSimJobWords.Duties(row))), new TacSimKitCell { Words = "for hire" }, Wage(row) } };
            look.Put(made, Hire(row));
            return made;
        }

        private static TacSimAct Hire(JsonNode row)
        {
            var gate = PortGateButton.From(row, "can_hire");
            string id = IdOf(row), hash = IsText(row, "terms_hash") ? row.Str("terms_hash") : null, wage = TacSimJobWords.Wage(row).Words;
            bool isFree = wage == TacSimJobWords.NoWage;
            if (gate.Interactable && hash == null) gate = gate.Off(NoTerms);
            if (gate.Interactable && (wage == Unknown || !isFree && !IsText(row["payee"], "name"))) gate = gate.Off(TacSimJobRows.NotAllTerms);
            var act = TacSimAct.From("Hire", gate, id == null || hash == null ? null : $"+sortie/hire {id}={hash}", $"hires {NameOf(row)} for {(isFree ? "no wage" : $"{wage}, paid to {Plain(row["payee"], "name")}")}.");
            act.Id = ActId(row, "hire");
            return act;
        }

        // ---- The crew ---------------------------------------------------------------------------------------------------

        private static IEnumerable<TacSimKitTableRow> Hired(JsonNode row, IReadOnlyList<JsonNode> all, TacSimJobsLook look, Action openDebts)
        {
            var place = row["location"];
            string kind = place.Str("kind"), id = IdOf(row);
            string hiredAt = kind == Captured ? null : IsText(row["hired_in"], "port_name") ? $"hired at {row["hired_in"].Str("port_name")}" : null;
            var made = new TacSimKitTableRow { Key = $"crew:{id ?? NameOf(row)}", Cells = new[] { Who(row, all, Joined(TacSimJobWords.Rank(row), TacSimJobWords.Duties(row), hiredAt)), new TacSimKitCell { Words = TacSimJobWords.Place(place) }, Wage(row) } };
            TacSimAct Once(string label, string gate, string does, string command)
            {
                var act = TacSimAct.From(label, PortGateButton.From(row, gate), id == null ? null : $"{command} {id}");
                (act.Id, act.GoesOnce) = (ActId(row, does), true);
                return act.Offered ? act : null;
            }
            var ends = Red(TacSimAct.From("Discharge", PortGateButton.From(row, "can_discharge"), id == null ? null : $"+sortie/discharge {id}", $"ends the hire of {NameOf(row)} and settles the last wage."), ActId(row, "discharge"));
            look.Put(made, kind == Ship || kind == Captured ? null : Once("Call aboard", "can_board", "board", "+sortie/board"), kind == Unit ? Once("Ask to leave the rig", "can_unseat", "unseat", "+sortie/unseat") : null, ends.Offered ? ends : null);
            yield return made;
            if (Owed(row, made.Key, openDebts) is { } owed) yield return owed;
        }

        private static TacSimKitTableRow Owed(JsonNode row, string key, Action openDebts)
        {
            if (!row["arrears_minor"].IsNumber) return new TacSimKitTableRow { Key = $"{key}:owed", Says = ArrearsUnknown };
            if (row.Long("arrears_minor") <= 0L) return null;
            return new TacSimKitTableRow
            {
                Key = $"{key}:owed", Set = 1,
                Cells = new[]
                {
                    new TacSimKitCell { Tag = ("owed", TacSimKitTone.Bad), TagIsFirst = true },
                    new TacSimKitCell { Parts = new (string, Action)[] { ($"You owe {TacSimKitWords.Credits(row.Long("arrears_minor"))} of wages. ", null), ("Debts", openDebts) }, Ink = TacSimKitInk.Loss, Span = 2 },
                },
            };
        }
    }
}
