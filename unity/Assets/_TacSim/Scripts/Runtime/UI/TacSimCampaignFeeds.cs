using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the Squad window shows of the seats of an operation and of its muster (doc 53 unit CL.58), from `campaign`, as
    /// `docs/interface/08-panel-feeds.md` describes it. The operations of the trade window are in `TacSimOperationsDesk.cs`. **Whose a taken seat is stays secret:** no line here says it. The
    /// objective and the task are the declarer's own words: they are shown, and nothing is read from them. The twins are
    /// `web/src/lib/tacsim/campaignFeeds.ts` and the terminal's `squad_desk/seats.rs`.
    /// </summary>
    internal static class TacSimCampaignFeeds
    {
        public const string Feed = "campaign";
        public const string FleetFeed = "port.fleet";
        private const string Unknown = TacSimFeedWords.Unknown;

        private static string Of(JsonNode row, string key, string whenNull = "none") => TacSimFeedWords.Of(row, key, whenNull);

        // ---- Seats --------------------------------------------------------------------------------------

        /// <summary>A seat's unit and its station. Plain text.</summary>
        private static string At(JsonNode row)
        {
            string unit = row.ContainsKey("unit_name") ? row.Str("unit_name", "a unit that is gone") : Unknown;
            return $"{unit} · {row.Str("station", Unknown)}";
        }

        /// <summary>The real seconds from an answer until the offer of a seat runs out.</summary>
        private static double? SecondsLeft(JsonNode row, JsonNode frame) =>
            row["expires_ic"].IsNumber && frame["now_ic"].IsNumber
                ? (row.Long("expires_ic") - frame.Long("now_ic")) / (double)TacSimVoidOffer.IcRate
                : (double?)null;

        /// <param name="act">What can be done with the seat. The lock of a roster keeps one whose offer has run out.</param>
        private static string RunsOut(double? left, TacSimAct act)
        {
            if (left == null) return $"The offer runs out at an {Unknown} time.";
            if (left > 0) return $"The offer runs out in {TacSimSquadFeeds.Span((long)left.Value)}.";
            return act.IsOn ? "The offer has run out, but the locked roster keeps this seat open to you." : "The offer has run out.";
        }

        public static List<TacSimActCard> SeatCards(PortSectionView view)
        {
            var rows = TacSimFeedWords.Rows(view.Data);
            var driven = rows.Find(row => row.Str("state") == "driving");
            return rows.ConvertAll(row =>
            {
                string operation = row.Str("operation_id"), seat = row.Str("seat_id");
                string state = Of(row, "state", Unknown), color = "#8EB0CA";
                TacSimAct act = null;
                switch (state)
                {
                    case "open":
                        color = "#66EEAA";
                        act = TacSimAct.From("ACCEPT", PortGateButton.From(row, "can_accept"), TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand(operation, seat));
                        break;
                    case "yours":
                        state = "yours, not active yet";
                        color = "#FFCC66";
                        // Nobody drives two seats, and one that is given up does not come back.
                        act = TacSimAct.From("ACTIVATE", PortGateButton.From(row, "can_activate"), TacSimTravelSeatsOrdersState.BuildSeatActivateCommand(operation, seat),
                            driven == null ? null : TacSimSquadFeeds.GivesUpSeat(At(driven)));
                        break;
                    case "driving":
                        state = "you drive it";
                        color = "#FFCC66";
                        act = TacSimAct.From("LEAVE SEAT", PortGateButton.From(row, "can_leave"), TacSimTravelSeatsOrdersState.BuildSeatLeaveCommand(), TacSimSquadFeeds.GivesUpSeat(At(row)));
                        break;
                }
                string task = Of(row, "mission_order");
                string text = $"<b>{MushProtocol.EscapeUnityRichText(At(row))}</b> <color={color}>[{state}]</color>\n"
                    + $"Whoever has it directs {Of(row, "npc_name", "an NPC that is gone")}.\nThe task: {(task.Length > 0 ? task : "none")}\n"
                    + $"Seat {Of(row, "seat_id")} of operation #{Of(row, "operation_id")}.";
                // A driven seat stays when its offer runs out.
                if (row.Str("state") == "open" || row.Str("state") == "yours") text += $"\n{RunsOut(SecondsLeft(row, view.Frame), act)}";
                return act == null ? new TacSimActCard(text) : new TacSimActCard(text, act);
            });
        }

        /// <summary>In how many real seconds the next offer runs out, or null. That of a driven seat ends nothing.</summary>
        public static double? NextExpiry(PortSectionView view) => TacSimSquadFeeds.Soonest(TacSimFeedWords.Rows(view.Data)
            .Where(row => row.Str("state") != "driving").Select(row => SecondsLeft(row, view.Frame) ?? 0));

        // ---- The muster ---------------------------------------------------------------------------------

        /// <summary>One that is over takes no unit, and nothing can be done with it.</summary>
        internal static bool IsOver(JsonNode row) => row.Str("state") == "resolved" || row.Str("state") == "aborted";

        /// <summary>Whether the player may change it: only its declarer and staff read the terms.</summary>
        internal static bool ReadsTerms(JsonNode row) => !row.ContainsKey("terms") || !row["terms"].IsNull;

        /// <summary>The operations whose muster the player may read: those of which they read the plan. One that is over needs none.</summary>
        public static List<JsonNode> Operations(JsonNode operations) => TacSimFeedWords.Rows(operations)
            .FindAll(row => row.Str("lens") == "plan" && !IsOver(row));

        private static string Count(JsonNode row, string key, string one, string more) =>
            row[key].IsNumber && row.Long(key) == 1 ? $"1 {one}" : $"{Of(row, key)} {more}";

        /// <summary>
        /// How many units are in an operation, in plain text, and the ship that the player commands and can commit to it, or null.
        /// `hulls` is the list of `port.fleet`. A captain commits their ship, and staff any unit: the header has no `max_live`
        /// for them. An organization's ship in port with nothing filed has no captain, and is not named among the player's when
        /// she is in it.
        /// </summary>
        internal static (List<string> Lines, TacSimAct Commit) RosterOf(JsonNode row, JsonNode hulls, JsonNode frame)
        {
            var ship = TacSimFeedWords.Rows(hulls).Find(hull => hull.Bool("is_commanded"));
            bool isStaff = frame != null && frame.ContainsKey("max_live") && frame["max_live"].IsNull;
            var units = row["units"].AsArray();
            var lines = new List<string> { $"{Count(row, "unit_count", "unit", "units")} in it, {(units == null ? Unknown : units.Count.ToString())} of them yours." };
            bool isIn = units != null && ship != null && units.Exists(unit => unit.Str("id") == ship.Str("hull_id"));
            if (ship == null || isIn || !ReadsTerms(row) || IsOver(row)) return (lines, null);
            if (!isStaff && !ship.Bool("is_captain"))
            {
                if (ship["is_captain"].Kind == JsonKind.Bool)
                    lines.Add($"The {TacSimTreasury.Plain(ship, "hull_name")} has no captain now. File a passage for her, and you can commit her until she docks.");
                return (lines, null);
            }
            lines.Add($"The {TacSimTreasury.Plain(ship, "hull_name")}, which you command, is not in it.");
            return (lines, TacSimAct.From("COMMIT SHIP", PortGateButton.From(row, "can_join"), TacSimEconomyParsers.FormatOpJoinCommand(row.Str("id"), ship.Str("hull_id"))));
        }

        /// <summary>
        /// A card for each operation, and below the <paramref name="shown"/> one its muster. <paramref name="show"/> turns to
        /// another.
        /// </summary>
        public static List<TacSimActCard> OperationCards(PortSectionView operations, JsonNode hulls, JsonNode shown, Action<JsonNode> show, PortSectionView muster)
        {
            var cards = new List<TacSimActCard>();
            foreach (var row in Operations(operations.Data))
            {
                var (lines, commit) = RosterOf(row, hulls, operations.Frame);
                string text = $"<b>Operation #{Of(row, "id")}: {Of(row, "objective")}</b> <color=#8EB0CA>[{Of(row, "state")}]</color>\n{string.Join("\n", lines.Select(MushProtocol.EscapeUnityRichText))}";
                var acts = new List<TacSimAct>();
                if (commit != null) acts.Add(commit);
                bool isShown = shown != null && row["id"].IsNumber && row.Long("id") == shown.Long("operation");
                if (!isShown)
                    acts.Add(row["id"].IsNumber
                        ? new TacSimAct { Label = "SHOW MUSTER", Local = () => show(row["id"]) }
                        : TacSimAct.Off("SHOW MUSTER", "The server did not say which one it is."));
                cards.Add(new TacSimActCard(text, acts.ToArray()));
                if (isShown) cards.Add(MusterCard(muster, row["units"].AsArray()?.Count, ReadsTerms(row)));
            }
            return cards;
        }

        /// <summary>In the words of `+muster`.</summary>
        private static readonly Dictionary<string, string> FilledBy = new Dictionary<string, string>
        {
            ["player"] = "a player character",
            ["human_directed_npc"] = "a human-directed NPC",
            ["ai_npc"] = "an AI-controlled NPC",
            ["automation"] = "automation"
        };

        /// <param name="own">How many units of the operation are the player's, or null when the server did not say.</param>
        /// <param name="movesRoster">Whether the player may lock it.</param>
        private static TacSimActCard MusterCard(PortSectionView view, int? own, bool movesRoster)
        {
            if (view.Data == null) return new TacSimActCard(MushProtocol.EscapeUnityRichText(view.Notice));
            var row = view.Data;
            bool isLocked = row.Bool("is_locked");
            string roster = row["is_locked"].Kind != JsonKind.Bool ? $"roster: {Unknown}" : isLocked ? "roster locked" : "roster open";
            var lines = new List<string> { $"<color={(isLocked ? "#FFCC66" : "#66EEAA")}>[{roster}]</color> {Count(row, "vacancies", "vacancy", "vacancies")}" };
            if (view.Notice != null) lines.Insert(0, MushProtocol.EscapeUnityRichText(view.Notice));
            var slots = row["slots"]["rows"].AsArray();
            foreach (var slot in slots ?? new List<JsonNode>())
            {
                string word = Of(slot, "filled_by", Unknown);
                string filled = word == "vacant" ? "<color=#FF6E7A>vacant</color>" : FilledBy.TryGetValue(word, out string known) ? known : word;
                lines.Add($"{Of(slot["unit"], "name", "a unit that is gone")} · {Of(slot, "station")}: {filled}");
            }
            if (slots == null) lines.Add(TacSimFeedWords.UnknownList);
            else if (slots.Count == 0)
                lines.Add(own == 0
                    ? "None of your units is in it."
                    : "None of your units in it has a station yet. A ship has one once her captain gives it to somebody with +helm/station.");
            else if (TacSimFeedWords.CutLine(row["slots"]) is string cut) lines.Add(cut);
            lines.Add("Nothing says when somebody sits down or leaves. REFRESH looks again.");
            string text = string.Join("\n", lines);
            string operation = row.Str("operation_id");
            // It cannot be opened again.
            return isLocked || !movesRoster ? new TacSimActCard(text) : new TacSimActCard(text, TacSimAct.From("LOCK ROSTER", PortGateButton.From(row, "can_lock"),
                TacSimRelayFoundryAndMusterState.BuildMusterLockCommand(operation), $"locks the roster of operation #{operation} for good."));
        }
    }
}
