using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimMoneyRows;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>The passages that the player agreed on as a captain, from `passengers` of `port.fleet`, in the order of the server: those that go on first.</summary>
    internal static class TacSimPassengerRows
    {
        internal const string None = "You have agreed on no passage.", IsOver = TacSimInHandRows.IsOver;
        private const string Unknown = TacSimFeedWords.Unknown, Booked = "booked", Aboard = "aboard";

        internal static readonly IReadOnlyList<TacSimKitColumn> Columns = new[] { new TacSimKitColumn { Head = "Who", Grows = true, Least = 200f }, new TacSimKitColumn { Head = "State", Least = 72f }, new TacSimKitColumn { Head = "Time left", Least = 120f }, new TacSimKitColumn { Head = "Fare", Least = 130f }, new TacSimKitColumn() };

        private static bool IsLive(JsonNode row) => row.Str("phase") == Booked || row.Str("phase") == Aboard;
        private static double? LeftOf(JsonNode row, TacSimJobsLook look) => !IsLive(row) || !row["remaining_deadline_ic_secs"].IsNumber ? null : TacSimJobWords.LeftOf(row.Long("remaining_deadline_ic_secs"), look.Passed);

        /// <summary>Whether a time of them runs.</summary>
        internal static bool Counts(IEnumerable<JsonNode> passages, TacSimJobsLook look) => passages.Any(row => LeftOf(row, look) > 0.0);

        internal static List<TacSimKitTableRow> Of(IReadOnlyList<JsonNode> passages, TacSimJobsLook look) => passages.Select(row =>
        {
            string name = Plain(row, "npc_name", Unknown), id = IsText(row, "npc_id") ? row.Str("npc_id") : null;
            // The same traveler can have gone twice, and the finished ones stand in the list too.
            string number = passages.Count(one => Plain(one, "npc_name", Unknown) == name && Plain(one, "npc_id") != Plain(row, "npc_id")) > 0 ? id : null;
            var made = new TacSimKitTableRow
            {
                Key = $"fare:{Plain(row, "id", id)}",
                Cells = new[] { new TacSimKitCell { Words = $"{name}{(number == null ? string.Empty : $" ({number})")}", IsStrong = true, Second = Way(row) }, new TacSimKitCell { Words = PhaseOf(row) }, Time(row, look), Fare(row) },
            };
            look.Put(made, row.Str("phase") == Booked ? Invite(row, id) : null, IsLive(row) ? Cancel(row, id, name) : null);
            return made;
        }).ToList();

        private static string Way(JsonNode row) => $"to {Plain(row["to"], "port_name", Unknown)}, from {Plain(row["from"], "port_name", Unknown)}, on {(IsText(row, "hull_name") ? $"the {row.Str("hull_name")}" : "an unknown ship")}";

        private static string PhaseOf(JsonNode row) => row.Str("phase") == "delivered" ? "arrived" : TacSimJobWords.Word(row, "phase");

        private static TacSimKitCell Time(JsonNode row, TacSimJobsLook look)
        {
            if (!IsLive(row)) return null;
            if (!(LeftOf(row, look) is { } left)) return new TacSimKitCell { Words = Unknown, Ink = TacSimKitInk.Quiet };
            if (left <= 0.0) return new TacSimKitCell { Words = IsOver };
            var (real, game) = TacSimJobWords.Term(left);
            return real == null ? new TacSimKitCell { Words = game } : new TacSimKitCell { Words = real, IsFigure = true, Second = $"({game})" };
        }

        private static TacSimKitCell Fare(JsonNode row) => new TacSimKitCell
        {
            Words = row["fare_minor"].IsNumber ? TacSimKitWords.Credits(row.Long("fare_minor")) : Unknown, IsFigure = row["fare_minor"].IsNumber, Ink = row["fare_minor"].IsNumber ? TacSimKitInk.Plain : TacSimKitInk.Quiet, Second = FareState(row),
        };

        /// <summary>A canceled one has the same answer whether its fare was ever held or not.</summary>
        private static string FareState(JsonNode row) => row.Str("phase") == "canceled" ? "goes back if it was held" : IsTrue(row, "paid") ? "paid" : IsTrue(row, "fare_reserved") ? "held until arrival"
            : IsFalse(row, "fare_reserved") ? "not held yet" : "unknown whether it is held";

        private static TacSimAct Invite(JsonNode row, string id)
        {
            var act = TacSimAct.From("Invite aboard", PortGateButton.From(row, "can_board"), id == null ? null : $"+passage/board {id}");
            (act.Id, act.GoesOnce) = ($"fare:{id}:board", true);
            return act.Offered ? act : null;
        }

        private static string FareAfterCancel(JsonNode row) => IsTrue(row, "fare_reserved") ? "The fare goes back to the traveler." : IsFalse(row, "fare_reserved") ? "No fare is held yet." : "A fare that is held goes back to the traveler.";

        private static TacSimAct Cancel(JsonNode row, string id, string name)
        {
            var act = Red(TacSimAct.From("Cancel", PortGateButton.From(row, "can_cancel"), id == null ? null : $"+passage/cancel {id}", $"ends the passage of {name}. {FareAfterCancel(row)}"), $"fare:{id}:cancel");
            return act.Offered ? act : null;
        }
    }
}
