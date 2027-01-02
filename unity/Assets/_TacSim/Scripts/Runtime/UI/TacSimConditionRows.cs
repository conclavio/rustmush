using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// The condition of the player's own character: how they are, where, who is on the way to them, and what the treatment does. The server tells it to nobody
    /// else. Pure. Each sentence is made of the fields, and only the reason of the one act is the server's own.
    /// </summary>
    internal sealed class TacSimConditionRows
    {
        internal const string ExtractId = "self:extract", Fit = "You are fit.";
        private const string Extract = "+sortie/extract";

        internal readonly struct Line
        {
            internal readonly string Words;
            /// <summary>The release fee was charged: a way to the debts stands beside it.</summary>
            internal readonly bool IsOfDebt;
            internal Line(string words, bool isOfDebt = false) => (Words, IsOfDebt) = (words, isOfDebt);
        }

        /// <summary>The player is fit and nothing goes on: one quiet line says all of it.</summary>
        internal bool IsQuiet { get; private set; }
        /// <summary>The player is hurt, held, stranded, in processing, waits for a pickup, or nobody can tell.</summary>
        internal bool IsTrouble { get; private set; }
        internal List<Line> Lines { get; } = new List<Line>();
        /// <summary>What asks a recovery service, or null where it is not about this player.</summary>
        internal TacSimAct Act { get; private set; }

        private static bool Is(JsonNode row, string key, bool wanted) => TacSimBayDesk.Is(row, key, wanted);
        private static string Said(JsonNode row, string key) => TacSimBayDesk.Said(row, key, TacSimFeedWords.Unknown);

        /// <param name="row">`crew_status` of `port.fleet`.</param>
        /// <param name="frame">The whole answer, for the clock of the game.</param>
        /// <param name="passed">How many real seconds ago it came.</param>
        internal static TacSimConditionRows Of(JsonNode row, JsonNode frame, double passed)
        {
            var it = new TacSimConditionRows();
            var at = row["location"];
            string condition = row["condition"].Kind == JsonKind.String ? row.Str("condition") : null, place = at.IsObject ? at.Str("kind") : null;
            bool isDark = Is(row, "record_unreadable", true), isFit = condition == "fit", canExtract = Is(row, "can_extract", true), waits = Is(row, "awaiting_pickup", true);
            bool isComing = row["extraction"].IsObject, isTreated = row["treatment"].IsObject, isStranded = place == "stranded", isHeld = place == "captured" || Is(row, "in_custody", true);
            bool isAtEase = TacSimBayDesk.IsNullIn(row, "location") || place == "unit" || place == "carrier" || place == "port";
            bool knowsRest = TacSimBayDesk.IsNullIn(row, "extraction") && TacSimBayDesk.IsNullIn(row, "treatment");
            it.IsQuiet = !isDark && isFit && isAtEase && knowsRest && !canExtract && !waits && !isHeld;
            it.IsTrouble = isDark || !isFit || isStranded || isHeld || waits || place == "processing";
            if (it.IsQuiet)
            {
                it.Say(Fit);
                return it;
            }
            if (isDark)
            {
                it.Say("Your record cannot be read, so nobody knows your condition.");
                return it;
            }
            it.Say(condition == null ? "Your condition is unknown." : $"You are {condition.Replace('_', ' ')}.");
            it.SayPlace(row, at, place, frame, passed);
            if (waits) it.Say("You are waiting for your pickup.");
            it.SayComing(row, frame, passed);
            it.SayTreatment(row, condition, frame, passed);
            if (!isComing && (isStranded || place == "captured" || canExtract)) it.Act = ActOf(row, place);
            return it;
        }

        private void Say(string words, bool isOfDebt = false) => Lines.Add(new Line(words, isOfDebt));

        private void SayPlace(JsonNode row, JsonNode at, string place, JsonNode frame, double passed)
        {
            switch (place)
            {
                case "unit": Say($"You are aboard the {Said(at, "unit_name")}."); break;
                case "carrier": Say($"You are aboard the {Said(at, "hull_name")}."); break;
                case "stranded": Say($"You are stranded on {Said(at, "port_name")} in the {Said(at, "unit_name")}."); break;
                case "port": Say($"You are at {Said(at, "port_name")}."); break;
                case "captured": Say($"You are held aboard the {Said(at, "carrier_name")}, in the custody of {Said(at, "captor_name")}."); break;
                case "processing":
                    Say($"You are in processing at {Said(at, "port_name")}, free {InAbout(at, "release_due_ic", frame, passed)}.");
                    if (at["charge_obligation_id"].IsNumber) Say("The release fee is charged.", isOfDebt: true);
                    break;
                default:
                    if (!TacSimBayDesk.IsNullIn(row, "location")) Say("Where you are is unknown.");
                    break;
            }
        }

        private void SayComing(JsonNode row, JsonNode frame, double passed)
        {
            var coming = row["extraction"];
            if (coming.IsObject) Say($"{(Is(coming, "forced", true) ? "A pickup after your ejection" : "A recovery service")} takes you to {Said(coming, "port_name")} {InAbout(coming, "due_ic", frame, passed)}.");
            else if (!TacSimBayDesk.IsNullIn(row, "extraction")) Say("Whether somebody is on the way to you is unknown.");
        }

        private void SayTreatment(JsonNode row, string condition, JsonNode frame, double passed)
        {
            var under = row["treatment"];
            if (under.IsObject)
            {
                string room = Is(under, "medical", true) ? ", in its medical room" : string.Empty;
                // Who leaves the port loses the treatment.
                Say($"You are under treatment at {Said(under, "port_name")}{room}: fit again {InAbout(under, "due_ic", frame, passed)}, if you stay at the port.");
                if (Is(under, "waiting_for_bed", true)) Say("Every bed of its medical room is taken, and it is sooner when one is free.");
            }
            else if (!TacSimBayDesk.IsNullIn(row, "treatment")) Say("Whether you are under treatment is unknown.");
            else if (condition != null && condition != "fit") Say("Treatment begins at the next port that you stand in.");
        }

        /// <summary>`in about 1 h (24 game hours)`: rounded up, so that nobody is there too early.</summary>
        internal static string InAbout(JsonNode row, string key, JsonNode frame, double passed)
        {
            if (!row[key].IsNumber || frame == null || !frame["now_ic"].IsNumber) return "in an unknown time";
            double left = row.Long(key) - frame.Long("now_ic") - (TacSimIcRate.IsStopped ? 0d : Math.Max(0d, passed) * TacSimIcRate.Now);
            if (left <= 0d) return "at any moment now";
            long hours = (long)Math.Ceiling(left / 3_600d), minutes = (long)Math.Ceiling(left / TacSimIcRate.Now / 60d);
            string real = minutes % 60L == 0L && minutes < 1_440L ? $"{minutes / 60L} h" : TacSimMoneyWords.Span(minutes * 60d);
            return $"in about {real} ({hours} game hour{(hours == 1L ? string.Empty : "s")})";
        }

        private static TacSimAct ActOf(JsonNode row, string place)
        {
            // The server goes by the place as well: who is aboard somebody's ship is talked free, and who is alone in a unit is fetched.
            string does = place == "captured" || place == "carrier" ? "asks a recovery service to negotiate your release."
                : $"asks a recovery service to bring you to a port.{(place == "stranded" || place == "unit" ? " Your unit, its cargo and its log stay where they are." : string.Empty)}";
            var act = TacSimAct.From("Request extraction", PortGateButton.From(row, "can_extract"), Extract, does);
            act.Id = ExtractId;
            return act;
        }
    }
}
