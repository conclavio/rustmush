using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>One button near the chat.</summary>
    internal sealed class TacSimOfferButton
    {
        public string Id;
        /// <summary>The words of the button at rest.</summary>
        public string Label;
        /// <summary>What it does and what it costs, for the second press.</summary>
        public string Names;
        /// <summary>The server's own line.</summary>
        public string Command;
        /// <summary>Whether it asks again: the offer costs money, or the list of the acts has it (Q-53-7).</summary>
        public bool Twice;
        public PortGateButton Gate;
        /// <summary>Who makes the offer, for the window of a talk with them.</summary>
        public string From;
    }

    /// <summary>
    /// What is offered to the player now (doc 53 unit CL.10b): a button for each offer of <see cref="PanelOffers"/>. The twins
    /// are `offers.svelte.ts` on the web and `offers.rs` of the terminal. All three make the same buttons with the same words,
    /// and `web/src/lib/fixtures/offer_buttons.json` holds them to that.
    /// </summary>
    internal static class TacSimOffers
    {
        private const string Unknown = TacSimFeedWords.Unknown;
        private static readonly PortGateButton Open = new PortGateButton(true, true, null);

        /// <summary>What a dotted path leads to: `person.id` is `id` in `person`.</summary>
        private static JsonNode At(JsonNode row, string path) => path.Split('.').Aggregate(row, (value, key) => value[key]);

        private static bool Same(JsonNode a, JsonNode b) => a.Kind == b.Kind && a.ToJson() == b.ToJson();

        /// <summary>The row that an offer points at in <paramref name="answer"/>, or null when it is not there.</summary>
        private static JsonNode RowOf(JsonNode points, JsonNode answer)
        {
            var wanted = points["match"].AsObject();
            if (wanted == null || wanted.Count == 0) return null;
            var rows = ListOf(At(answer, points.Str("list", string.Empty)));
            return rows?.Find(row => wanted.All(pair => Same(At(row, pair.Key), pair.Value)));
        }

        public static List<TacSimOfferButton> Of(PanelOffers offers) =>
            offers.Standing.Select(offer => ButtonOf(offer, offers.AnswerFor(offer))).Where(button => button != null).ToList();

        /// <summary>
        /// The button of <paramref name="offer"/>, or null when it cannot be taken now. <paramref name="answer"/> is the frame that
        /// its `row` leads to, and null while there is none.
        /// </summary>
        public static TacSimOfferButton ButtonOf(JsonNode offer, JsonNode answer)
        {
            var row = IsNullIn(offer, "row") ? offer : answer == null || answer.IsNull ? null : RowOf(offer["row"], answer);
            string command = offer.Str("command");
            if (row == null || string.IsNullOrEmpty(command)) return null;
            var made = new TacSimOfferButton
            {
                Id = Said(offer, "id"),
                Command = command,
                Twice = offer.Str("act") != "plain" || TacSimServerAct.Of(command) != null
            };
            return Fill(made, offer.Str("verb"), row) && made.Gate.Offered ? made : null;
        }

        private static bool Fill(TacSimOfferButton made, string verb, JsonNode row)
        {
            string Name(string key) => Said(row[key], "name", Unknown);
            void Say(string label, string does, string figures, PortGateButton gate, string from)
            {
                made.Label = label;
                made.Names = Deed(does, figures, gate);
                made.Gate = gate;
                made.From = from;
            }
            switch (verb)
            {
                case "accept_quote":
                {
                    string cost = Price(row, "total"), what = $"{Said(row, "quantity")} {Said(row, "good_label")}";
                    // The section has no gate: an open order can be taken.
                    var gate = row.Str("state") == "open" ? Priced(Open, cost) : default;
                    Say($"Accept Quote: {what} ({cost})", $"Buy {what} at {Said(row, "port_name")}", $" for {cost}", gate, null);
                    return true;
                }
                case "accept_fare":
                {
                    var terms = row["terms"];
                    string who = Name("from"), fare = Price(terms, "fare");
                    Say($"Accept Passage: {who} ({fare})", $"Carry {who} to {Said(terms["to"], "port_name")} aboard {Said(terms, "hull_name")}",
                        $" for {fare}", Priced(PortGateButton.From(row, "can_accept"), fare), who);
                    return true;
                }
                case "hire_crew":
                {
                    string wage = TacSimJobsDesk.WageOf(row), does = $"Hire {Name("person")}";
                    var gate = PortGateButton.From(row, "can_hire");
                    if (wage != null) gate = Priced(gate, Price(row, "daily_wage"));
                    Say($"{does} ({wage ?? "no wage"})", does, $" for {wage ?? "no wage"}", gate, Name("person"));
                    return true;
                }
                case "accept_survey":
                {
                    string job = Said(row, "job"), pay = Price(row, "pay");
                    Say($"Take Survey {job} ({pay})", $"Take survey {job}", $" for {pay}", Priced(PortGateButton.From(row, "can_take"), pay), null);
                    return true;
                }
                case "buy_core":
                {
                    string core = Said(row, "core_id"), hull = Said(row, "hull_name"), cost = Price(row, "price");
                    bool isCore = IsNullIn(row, "hull_id");
                    string what = isCore ? $"core {core}" : $"{hull} ({Said(row, "hull_id")}) with core {core}";
                    Say($"Buy {(isCore ? $"Core {core}" : hull)} ({cost})", $"Buy {what} from {Name("counterparty")}", $" for {cost}",
                        Priced(PortGateButton.From(row, "can_accept"), cost), null);
                    return true;
                }
                case "accept_quest":
                {
                    string title = Said(row, "title"), giver = Said(row, "giver_name");
                    // A quest is in the list only while it can be taken.
                    Say($"Accept Quest: {title}", $"Take on the quest {title} from {giver}", string.Empty, Open, giver);
                    return true;
                }
                case "join_party":
                    Say($"Join {Name("party")}", $"Join the party {Name("party")}, by invitation of {Name("from")}", string.Empty,
                        PortGateButton.From(row, "can_accept"), Name("from"));
                    return true;
                case "accept_seat":
                {
                    string station = Said(row, "station"), unit = Said(row, "unit_name", "a unit that is gone");
                    Say($"Accept Seat: {station} of {unit}", $"Accept the seat of {station} in {unit}, for operation #{Said(row, "operation_id")}",
                        string.Empty, PortGateButton.From(row, "can_accept"), null);
                    return true;
                }
                default:
                    return false;
            }
        }
    }
}
