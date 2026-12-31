using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>Whether the player is paid or pays.</summary>
    internal enum TacSimOfferMoney { None, In, Out }

    /// <summary>One offer: its button, and the words of its row.</summary>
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

        // ---- The same words in parts ----

        /// <summary>The word on the button, what kind of offer it is, and who or what it is about.</summary>
        public string Act, Kind, Subject;
        /// <summary>Where, for whom or from whom. Empty when there is nothing more to say.</summary>
        public string Detail;
        /// <summary>The server's own words for the money, `unknown`, or null for an offer without a price.</summary>
        public string Figure;
        public TacSimOfferMoney Money;
        /// <summary>The same money in hundredths of a credit, or null when the server did not say.</summary>
        public long? FigureMinor;
        public TacSimMark Mark;
        /// <summary>`{ clock, at }`, or JSON null for an offer that has no end.</summary>
        public JsonNode Ends;

        public string Title => $"{Kind} · {Subject}";

        /// <summary>The money as it stands on the button: `450 cr`, `+300 cr` for a player who is paid, or null.</summary>
        public string FigureShown => FigureMinor is long minor && Figure != TacSimFeedWords.Unknown
            ? $"{(Money == TacSimOfferMoney.In ? "+" : string.Empty)}{TacSimKitWords.Credits(minor)}"
            : Figure;

        /// <summary>
        /// The act for a button of the kit. It belongs to the id of the offer, and goes once: also a plain one says that it was sent,
        /// so that a double click does not send it twice.
        /// </summary>
        public TacSimAct ForKit()
        {
            var act = TacSimAct.From(Act, Gate, Command, Twice ? Names : null);
            act.Id = Id;
            act.Price = FigureShown;
            act.GoesOnce = true;
            return act;
        }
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
                Twice = offer.Str("act") != "plain" || TacSimServerAct.Of(command) != null,
                Ends = offer["ends"],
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
            void Parts(string act, string kind, string subject, string detail, TacSimMark mark = TacSimMark.Dot)
            {
                (made.Act, made.Kind, made.Subject, made.Detail, made.Mark) = (act, kind, subject, detail, mark);
            }
            void Pays(TacSimOfferMoney money, JsonNode terms, string key, string figure)
            {
                (made.Money, made.Figure, made.FigureMinor) = (money, figure, Number(terms, key + "_minor"));
            }
            switch (verb)
            {
                case "accept_quote":
                {
                    string cost = Price(row, "total"), what = $"{Said(row, "quantity")} {Said(row, "good_label")}", at = $"at {Said(row, "port_name")}";
                    // The section has no gate: an open order can be taken.
                    var gate = row.Str("state") == "open" ? Priced(Open, cost) : default;
                    Say($"Accept Quote: {what} ({cost})", $"Buy {what} {at}", $" for {cost}", gate, null);
                    Parts("Accept", "Quote", what, at);
                    Pays(TacSimOfferMoney.Out, row, "total", cost);
                    return true;
                }
                case "accept_fare":
                {
                    var terms = row["terms"];
                    string who = Name("from"), fare = Price(terms, "fare"), to = $"to {Said(terms["to"], "port_name")}";
                    Say($"Accept Passage: {who} ({fare})", $"Carry {who} {to} aboard {Said(terms, "hull_name")}",
                        $" for {fare}", Priced(PortGateButton.From(row, "can_accept"), fare), who);
                    Parts("Accept", "Passage", who, to, TacSimMark.Passenger);
                    Pays(TacSimOfferMoney.In, terms, "fare", fare);
                    return true;
                }
                case "hire_crew":
                {
                    string wage = TacSimJobsDesk.WageOf(row), who = Name("person"), does = $"Hire {who}";
                    var gate = PortGateButton.From(row, "can_hire");
                    if (wage != null) gate = Priced(gate, Price(row, "daily_wage"));
                    Say($"{does} ({wage ?? "no wage"})", does, $" for {wage ?? "no wage"}", gate, who);
                    // A wage is no total, so it stands under the name and not on the button.
                    Parts("Hire", "Hire", who, wage ?? "no wage", TacSimMark.Crew);
                    return true;
                }
                case "accept_survey":
                {
                    string job = Said(row, "job"), pay = Price(row, "pay");
                    Say($"Take Survey {job} ({pay})", $"Take survey {job}", $" for {pay}", Priced(PortGateButton.From(row, "can_take"), pay), null);
                    Parts("Take", "Survey", job, BlockOf(row["survey"]));
                    Pays(TacSimOfferMoney.In, row, "pay", pay);
                    return true;
                }
                case "buy_core":
                {
                    string core = Said(row, "core_id"), hull = Said(row, "hull_name"), cost = Price(row, "price"), seller = $"from {Name("counterparty")}";
                    bool isCore = IsNullIn(row, "hull_id");
                    string what = isCore ? $"core {core}" : $"{hull} ({Said(row, "hull_id")}) with core {core}";
                    Say($"Buy {(isCore ? $"Core {core}" : hull)} ({cost})", $"Buy {what} {seller}", $" for {cost}",
                        Priced(PortGateButton.From(row, "can_accept"), cost), null);
                    if (isCore) Parts("Buy", "Core", core, seller);
                    else Parts("Buy", "Ship", hull, $"with core {core} {seller}");
                    Pays(TacSimOfferMoney.Out, row, "price", cost);
                    return true;
                }
                case "accept_quest":
                {
                    string title = Said(row, "title"), giver = Said(row, "giver_name");
                    // A quest is in the list only while it can be taken.
                    Say($"Accept Quest: {title}", $"Take on the quest {title} from {giver}", string.Empty, Open, giver);
                    Parts("Accept", "Quest", title, $"from {giver}", TacSimMark.Offer);
                    return true;
                }
                case "join_party":
                {
                    string party = Name("party"), by = $"by invitation of {Name("from")}";
                    Say($"Join {party}", $"Join the party {party}, {by}", string.Empty, PortGateButton.From(row, "can_accept"), Name("from"));
                    Parts("Join", "Party", party, by);
                    return true;
                }
                case "accept_seat":
                {
                    string station = Said(row, "station"), unit = Said(row, "unit_name", "a unit that is gone");
                    string operation = $"for operation #{Said(row, "operation_id")}";
                    Say($"Accept Seat: {station} of {unit}", $"Accept the seat of {station} in {unit}, {operation}",
                        string.Empty, PortGateButton.From(row, "can_accept"), null);
                    Parts("Accept", "Seat", $"{station} of {unit}", operation);
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>Where a survey is: `Ahuna Flank, block A`. Empty when the server does not tell.</summary>
        private static string BlockOf(JsonNode survey) =>
            !survey.IsObject || survey.Count == 0 ? string.Empty : $"{Said(survey, "port_name")}, block {Said(survey, "block")}";
    }
}
