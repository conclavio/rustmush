using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    internal enum TacSimWorksQuoteStage
    {
        /// <summary>The player has picked no recipe of this section.</summary>
        Nothing,
        Asking,
        /// <summary>The server did not answer, or takes no question now. <see cref="TacSimWorksQuote.Says"/> is why.</summary>
        NoAnswer,
        /// <summary>The server takes no such order. <see cref="TacSimWorksQuote.Says"/> is its reason, whole.</summary>
        Refused,
        Here,
        /// <summary>It was ordered, and <see cref="TacSimWorksQuote.Says"/> has the number of the order, or the treasury that was asked for it.</summary>
        Booked
    }

    /// <summary>
    /// What the card of a quote says, in each of its states: what so many runs take, what of it is in the hold, what they make, how long that takes and
    /// what it costs, and the one or two ways to order it. Every figure is that of the server for just these runs. Nothing is multiplied here but the
    /// goods that come out.
    /// </summary>
    internal sealed class TacSimWorksQuote
    {
        internal const string Pick = "Pick a recipe to see what it takes and what it costs.", Asks = "Asking what it takes and what it costs...", NotMade = "This port does not make it.";
        internal const string NotSaidWhat = "The server did not say what it takes.", AskAgainId = "quote:again";

        internal TacSimWorksQuoteStage Stage { get; private set; }
        /// <summary>The figures are those of other runs, and the ones for these are on their way.</summary>
        internal bool IsOld { get; private set; }
        /// <summary>The name of the recipe.</summary>
        internal string Title { get; private set; }
        internal string Says { get; private set; }
        /// <summary>How many runs one order takes at the most, or null for a hull: the order is for one, and nothing is to be picked.</summary>
        internal int? MostRuns { get; private set; }
        /// <summary>The product is no good of the market, so nobody is named who buys it.</summary>
        internal bool IsHull { get; private set; }
        /// <summary>The code of what it makes.</summary>
        internal string Makes { get; private set; }
        internal IReadOnlyList<string> Heads { get; private set; } = Array.Empty<string>();
        internal IReadOnlyList<TacSimKitGridRow> Rows { get; private set; } = Array.Empty<TacSimKitGridRow>();
        /// <summary>Which column is that of what is missing, or -1 while there is no hold here to compare with.</summary>
        internal int LossColumn { get; private set; } = -1;
        internal IReadOnlyList<TacSimKitValue> Values { get; private set; } = Array.Empty<TacSimKitValue>();
        /// <summary>What stands under the buttons: what is missing, and what the account has to cover.</summary>
        internal IReadOnlyList<(string Plain, TacSimKitLine.Tone Tone)> Why { get; private set; } = Array.Empty<(string, TacSimKitLine.Tone)>();
        internal TacSimAct Book { get; private set; }
        /// <summary>For the picked organization, out of its treasury. Null where the yard takes no such order from it.</summary>
        internal TacSimAct Fund { get; private set; }
        /// <summary>What that order costs, and how long it takes, as a quiet line under its button.</summary>
        internal string FundWords { get; private set; }

        /// <param name="section">The open one. The quote of a recipe from another section does not stand in it.</param>
        /// <param name="credits">What is on the account of the player, or null while nobody has said it.</param>
        internal static TacSimWorksQuote Of(TacSimWorksState state, TacSimWorksSection section, long? credits)
        {
            if (state.Asked == null || state.SectionOf(state.Asked) != section) return new TacSimWorksQuote { Says = Pick };
            string front = TacSimWorksWords.FrontOf(section);
            var recipe = state.RecipeOf(state.Asked);
            var quote = new TacSimWorksQuote
            {
                Title = recipe?.Name ?? TacSimWorksWords.NameOf(state.Asked), IsHull = front == TacSimWorksWords.YardFront, Makes = recipe?.Outputs?.Select(good => good.Good).FirstOrDefault(),
                MostRuns = front == TacSimWorksWords.WorksFront && recipe?.MostRuns is > 1 and var most ? most : (int?)null,
            };
            if (state.IsOrdered)
            {
                (quote.Stage, quote.Says) = (TacSimWorksQuoteStage.Booked, state.BookedOrder != null ? $"Order {state.BookedOrder} is booked."
                    : $"Sent to the treasury of {state.FundedBy}. Its yard agent books the order, and then it stands in the list.");
                return quote;
            }
            quote.Read(state, recipe, front, credits);
            quote.Book.Id = TacSimWorksState.BookId;
            if (quote.Book.IsOn && state.IsQuoteOfTheQuest) quote.Book.Kind = TacSimKitKind.Quest;
            quote.Book.IsOut = state.IsBooking(TacSimWorksState.BookId);
            if (quote.Fund != null) quote.Fund.IsOut = state.IsBooking(quote.Fund.Id);
            return quote;
        }

        private static string Runs(int runs) => runs == 1 ? "1 run" : $"{runs} runs";

        private void Read(TacSimWorksState state, TacSimWorksRecipe recipe, string front, long? credits)
        {
            string label = IsHull ? "Book" : $"Book {Runs(state.Runs)}";
            Book = TacSimAct.Off(label, null);
            var now = state.Quote;
            var shown = now.Data != null ? now : now.State == PortSectionState.Loading ? state.LastQuote : null;
            if (shown == null)
            {
                bool isOut = now.State == PortSectionState.Loading;
                (Stage, Says) = (isOut ? TacSimWorksQuoteStage.Asking : TacSimWorksQuoteStage.NoAnswer, isOut ? Asks : now.Notice);
                return;
            }
            IsOld = now.Data == null;
            var row = state.QuotedRow(shown);
            if (row == null || row["quote"].IsNull)
            {
                // Without a reason the server was not asked for a number of runs, and that is no refusal.
                string why = row == null ? NotMade : row["quote_blocked_text"].AsString(null);
                (Stage, Says) = why == null ? (TacSimWorksQuoteStage.NoAnswer, NotSaidWhat) : (TacSimWorksQuoteStage.Refused, why);
                return;
            }
            Stage = TacSimWorksQuoteStage.Here;
            var quote = row["quote"];
            var house = state.HouseAt(front);
            long? fee = Number(quote, "fee_minor"), held = house is { } one ? one.HeldMinor : Number(quote, "booking_fee_minor");
            var under = new List<(string, TacSimKitLine.Tone)>();
            void Because(string plain, TacSimKitLine.Tone tone = TacSimKitLine.Tone.Reason)
            {
                if (!string.IsNullOrEmpty(plain)) under.Add((plain, tone));
            }
            Because(state.Refusals.Of(TacSimWorksState.BookId), TacSimKitLine.Tone.Refused);
            Because(ReadBill(state, ListOf(quote["bill"])));
            long runs = Number(quote, "quantity") ?? state.Runs;
            string worker = IsHull ? "yard" : "works";
            Values = new[]
            {
                new TacSimKitValue("It makes", Made(recipe, runs), isWords: true), new TacSimKitValue("Time", TacSimWorksWords.Time(Number(quote, "work_units")), isWords: true),
                new TacSimKitValue("Fee of the work", fee is { } costs ? $"{TacSimKitWords.Credits(costs)} when the work starts" : TacSimFeedWords.Unknown, isWords: true),
                new TacSimKitValue("Booking fee", TacSimWorksWords.HeldNow(held), isWords: true),
            };
            if (credits is { } has && fee is { } f && held is { } h && has < f + h) Because($"The account must cover the fee too when the work starts. Else the {worker} cancels the order{(h == 0 ? "." : " and keeps the booking fee.")}");

            string refused = house is { } by ? by.Refused : WhyNot(state.Front(front));
            if (now.Trouble != null) refused ??= now.Notice;
            else if (fee == null || held == null) refused ??= NotSaidHowMuch;
            Book = refused != null ? TacSimAct.Off(label, refused) : BookAct(state, label, front, runs, fee.Value, held.Value, house);
            if (house is { } whom) ReadFund(state, row, whom);
            if (Fund != null) Because(state.Refusals.Of(Fund.Id), TacSimKitLine.Tone.Refused);
            Why = under;
            if (!IsOld) return;
            // The reasons stay, since a button under the mouse would move with them, and nothing goes out for figures of other runs.
            Book = TacSimAct.Off(label, null);
            if (Fund != null) Fund = new TacSimAct { Id = Fund.Id, Label = Fund.Label };
        }

        /// <summary>What the server has against an order of the player themself, or null.</summary>
        /// <param name="front">The row of the works or the yard.</param>
        internal static string WhyNot(JsonNode front)
        {
            var gate = PortGateButton.From(front ?? JsonNode.NewObject(), "may_order");
            return gate.Interactable ? null : gate.Reason ?? TacSimWorksState.DidNotSayWhether;
        }

        /// <summary>The goods, and beside them what is in the hold and what is missing. Without a ship here nothing is compared.</summary>
        /// <returns>What is missing, in a sentence, or null.</returns>
        private string ReadBill(TacSimWorksState state, List<JsonNode> bill)
        {
            bill ??= new List<JsonNode>();
            bool hasHold = bill.Count > 0 && bill.All(line => state.InHold(line.Str("good")) != null);
            Heads = hasHold ? new[] { "It takes", "Needed", "In hold", "Missing" } : new[] { "It takes", "Needed" };
            LossColumn = hasHold ? 2 : -1;
            var missing = new List<(JsonNode Line, long Units)>();
            Rows = bill.ConvertAll(line =>
            {
                string good = line.Str("good"), label = line.Str("good_label", good);
                long needed = line.Long("units");
                if (!hasHold) return new TacSimKitGridRow(label, TacSimWorksWords.Amount(good, needed));
                long has = state.InHold(good).Value, lacks = Math.Max(0L, needed - has);
                if (lacks > 0) missing.Add((line, lacks));
                return new TacSimKitGridRow(label, TacSimWorksWords.Amount(good, needed), TacSimWorksWords.Amount(good, has), lacks > 0 ? TacSimWorksWords.Amount(good, lacks) : null);
            });
            if (missing.Count == 0) return null;
            bool isOne = missing.Count == 1 && missing[0].Units == 1;
            string what = missing.Count > 1 ? $"{missing.Count} kinds"
                : TacSimTradeWords.Goods(missing[0].Units, UnitOf(missing[0].Line.Str("good")), TacSimShops.ShortLabel(missing[0].Line.Str("good_label", missing[0].Line.Str("good"))));
            return $"{what} {(isOne ? "is" : "are")} missing. The order is booked short and waits for {(isOne ? "it" : "them")}.";
        }

        private static string UnitOf(string good) => TacSimReference.HasGood(good) ? TacSimReference.Text("goods", good, "unit") : null;

        private static string Made(TacSimWorksRecipe recipe, long runs) =>
            recipe?.Outputs == null ? TacSimFeedWords.Unknown : string.Join(" + ", recipe.Outputs.Select(good => $"{TacSimWorksWords.Amount(good.Good, good.Units * runs)} {good.Label}"));

        /// <summary>`metal ore milling` in a sentence. A name that begins with a figure, a short form or a mark keeps its letters.</summary>
        private static string InSentence(string name) => name.Length > 1 && char.IsUpper(name[0]) && char.IsLower(name[1]) ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name;

        private TacSimAct BookAct(TacSimWorksState state, string label, string front, long runs, long fee, long held, TacSimWorksHouse? house)
        {
            string what = IsHull ? $"one {Title}" : $"{Runs((int)runs)} of {InSentence(Title)}";
            string costs = held == 0 ? "no booking fee" : TacSimWorksWords.HeldNow(held);
            string names = $"books {what}: {costs}, and a fee of {TacSimKitWords.Credits(fee)} when the work starts.{(house is { } gets ? $" You pay, and {gets.Name} gets it." : string.Empty)}";
            return new TacSimAct
            {
                Label = label, Price = held == 0 ? null : TacSimKitWords.Credits(held), Names = names, After = () => state.NoteBooking(),
                Command = $"+{front}/order {state.Asked}{(IsHull || runs == 1 ? string.Empty : $" {runs}")}{(house is { } whom ? $"=org:{whom.Id}" : string.Empty)}",
            };
        }

        /// <summary>The other way to order for an organization: all of it at once out of its treasury. Only the yard sends such terms.</summary>
        private void ReadFund(TacSimWorksState state, JsonNode row, TacSimWorksHouse house)
        {
            var terms = row["fund"];
            var org = TacSimFeedWords.Rows(terms["organizations"]).Find(one => Said(one, "organization_id") == house.Id);
            if (terms.IsNull || org == null) return;
            string id = TacSimWorksState.FundId + house.Id;
            long? price = Number(terms, "price_minor"), days = Number(terms, "ic_days");
            string cost = price is { } some ? TacSimKitWords.Credits(some) : TacSimFeedWords.Unknown, when = days is { } count ? TacSimChartWords.OnDay((int)count) : "in an unknown time";
            FundWords = $"From the treasury of {house.Name}: {cost}, {when}.";
            var gate = PortGateButton.From(org, "can_fund");
            if (!gate.Offered) return;
            string why = gate.Interactable ? price == null ? NotSaidHowMuch : null : gate.Reason ?? TacSimWorksState.DidNotSayWhether;
            Fund = why != null ? TacSimAct.Off("Fund", why) : new TacSimAct
            {
                Label = "Fund", Price = cost, Command = $"+yard/fund {state.Asked}=org:{house.Id}", Names = $"orders one {Title} for {house.Name} from its treasury for {cost}, {when}.", After = () => state.NoteBooking(id, house.Name),
            };
            Fund.Id = id;
        }
    }
}
