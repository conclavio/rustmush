using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// What the page Tonight says, without a window. It promises no sale, and it says "about" before every hour that depends on the flight. A figure
    /// that nobody knows is left out. Coming back before the ship docks is no fault, and a long flight is none either.
    /// </summary>
    internal static class TacSimNightWords
    {
        internal const string Title = "Tonight", About = "What the ship does while you are logged off. A long flight goes by while you are away.";
        internal const string PickOne = "Pick a run to see its orders.", TypeOne = "Type an amount to see the orders.", NoLimit = "Fuel and provisions have no price limit. If the ship cannot get enough, it waits at the berth until you press Resume. Any cargo is paid by then.";
        internal const string UnderAdd = "You check and file the orders on the next page. Until then nothing runs, and orders that are not filed are lost when you log off.";
        internal const string Before = "These orders run after those that stand before them, so the hour of leaving is unknown.";
        internal const string Ashore = "You are ashore. The ship leaves only with you aboard.", BuysAshore = "The buys are made and paid all the same.";
        internal const string HoldHint = "Then nothing is bought, and the ship waits at the berth until you press Resume.", PartHint = "Then the plan goes on with what it got, also with an empty hold.";
        internal const string OneTime = "Both places are on one body, and that hop has one time.", UnknownLoad = "How much of it the ship can take is unknown.", UnknownFlight = "The flight time is unknown.";
        internal const string AllTheMoney = "This takes all your money. If a price rises, only a part can be had.", UnknownNeeds = "Whether the money is enough for fuel and provisions too is unknown.";
        /// <summary>The load is that of the soonest arrival, and the server keeps back what the picked one needs.</summary>
        internal const string MoreForLater = "For a later arrival the ship can need less fuel, so the money can buy more of it.";
        internal const string WhenBack = "When I am back", TypeTheHour = "For \"When I am back\" type the hour first.", OnlyNext = "\"When I am back\" is only for the next departure from this berth.", TooFar = "24 h after leaving is the latest arrival.";

        private const TacSimKitLine.Tone Gray = TacSimKitLine.Tone.Reason, Red = TacSimKitLine.Tone.Refused;

        private static string At(long utc, long now) => $"{TacSimOwnTime.Clock(utc)} {TacSimOwnTime.Day(utc, now)}";
        private static string Span(double secs) => TacSimChartWords.Span(secs * TacSimIcRate.Now);
        private static string Count(TacSimNightLook look, long units) => TacSimTradeWords.Amount(units, look.Run.Unit);

        // ---- The fields ---------------------------------------------------------------------------------------------

        /// <summary>Behind the hour: `your time · in 8 h 11 min · tomorrow`.</summary>
        internal static string BehindHour(TacSimNightLook look)
        {
            if (!(look.BackUtc is long at)) return "your time";
            string day = TacSimOwnTime.Day(at, look.Now);
            return $"your time · in {Span(at - look.Now)}{(day == "today" ? string.Empty : $" · {day}")}";
        }

        internal static string NameOf(TacSimSpreadRun run) => $"{run.ToName} · {run.GoodName}";

        /// <summary>Why a run cannot be picked, in the words of the page Runs, or null when it can.</summary>
        internal static string WhyOff(TacSimSpreadRun run, TacSimTradeAndShipState trade, bool hasNoChart) =>
            TacSimSpreads.CanBePlanned(trade, run) ? null : TacSimRunWords.WhyNotPlanned(trade, run) ?? TacSimSpreads.NoFlightWords(run, hasNoChart);

        /// <summary>The runs to pick from, in the order of the page Runs. None is marked.</summary>
        internal static List<TacSimKitPickGroup> Picks(TacSimNightLook look, bool hasNoChart) => new List<TacSimKitPickGroup>
        {
            new TacSimKitPickGroup
            {
                Head = "Runs from here, by flight time",
                Rows = look.Runs.Select(run =>
                {
                    string why = WhyOff(run, look.Trade, hasNoChart);
                    return new TacSimKitPick
                    {
                        // The reason is a sentence, so it has the second line, and a word stands at the right.
                        Id = run.Key, Words = NameOf(run), Second = why ?? TacSimRunWords.PricesOf(run), Figure = run.Seconds is double secs ? $"{TacSimSpreads.FlightWords(secs)} · {run.BurnT} t" : null,
                        WhyOff = why == null ? null : run.Seconds == null ? "no flight" : run.Load == null ? "load unknown" : run.Load == 0 ? "no load" : "not on a plan",
                    };
                }).ToList(),
            },
        };

        private static string Limit(long minor, string by, bool owns, string rule) => $"Today {TacSimKitWords.Credits(minor)}{by}.{(owns ? string.Empty : $" The limit is {rule} it, in whole credits.")}";

        internal static string BuyHint(TacSimNightLook look) => Limit(look.Run.AskMinor, string.Empty, look.Night.OwnsBuyLimit, "5% over");
        internal static string SaleHint(TacSimNightLook look) => $"{Limit(look.Run.BidMinor, " by the bulletin", look.Night.OwnsSaleLimit, "10% under")} What does not sell stays aboard, and the plan goes on. Then the ship waits at the berth.";

        /// <summary>Under the load: why not all of it can be had, or that it takes all the money. Only what holds for orders that run at once.</summary>
        internal static List<(string Words, TacSimKitLine.Tone Tone)> OfLoad(TacSimNightLook look)
        {
            var says = new List<(string, TacSimKitLine.Tone)>();
            var run = look.Run;
            if (run.Load == null) says.Add((UnknownLoad, Gray));
            if (!look.RunsAtOnce || !(look.Count is int units)) return says;
            var (lack, gets) = look.Gets;
            string why = lack switch
            {
                TacSimNightLack.Price => $"The price is {TacSimKitWords.Credits(run.AskMinor)} now, over your limit.",
                TacSimNightLack.Hold => $"The hold takes {Count(look, gets)} now.",
                TacSimNightLack.Stock => $"Only {Count(look, gets)} {(gets == 1 ? "is" : "are")} for sale here at that price.",
                TacSimNightLack.Money => gets == 0 ? "The money buys none of it." : $"The money buys about {Count(look, gets)}{(look.KeepsForFlight ? ", after fuel and provisions" : string.Empty)}.",
                _ => null,
            };
            if (why != null) says.Add(($"{why} {(look.Holds ? "The plan would hold here." : look.BuysNothing ? "None of it would be bought." : "The ship would take the part.")}", Red));
            else if (run.Limit == TacSimLoadLimit.Cash && units >= run.Load)
            {
                if (!look.KnowsNeeds) says.Add((UnknownNeeds, Gray));
                else if (look.KeepsForFlight || run.LacksMinor == 0L) says.Add((AllTheMoney, Gray));
                else if (units == run.Load) says.Add((MoreForLater, Gray));
            }
            return says;
        }

        /// <summary>
        /// Under the sale: the buyer of the bulletin has no room for all that the ship brings. The order sells to one buyer, once. "May", since that one
        /// can have room again when the ship docks.
        /// </summary>
        internal static string OfSale(TacSimNightLook look) => look.Brings is long brings && brings > look.Run.Takes
            ? $"By the bulletin, {look.Run.ToName} takes {Count(look, look.Run.Takes)} at that price. {Count(look, brings - look.Run.Takes)} of the load may stay aboard." : null;

        internal static string SaleWords(TacSimNightLook look) => look.Count is int units ? $"Sell {Count(look, units)}," : "Sell it,";

        // ---- The arrival --------------------------------------------------------------------------------------------

        internal static IReadOnlyList<TacSimKitChoice> Arrivals(TacSimNightLook look)
        {
            var choices = new List<TacSimKitChoice> { new TacSimKitChoice(TacSimNight.Soonest, "Soonest") };
            if (look.HasOneTime) return choices;
            // The reason stands under them: they are as wide as their words.
            TacSimKitChoice Of(string arrival, string words) => new TacSimKitChoice(arrival, words, whyOff: look.CanArrive(arrival) ? null : "off");
            choices.AddRange(TacSimArrival.Later.Select(arrival => Of(arrival, TacSimArrival.SpanName(arrival))));
            choices.Add(Of(TacSimNight.Back, WhenBack));
            return choices;
        }

        internal static string ArrivalHint(TacSimNightLook look)
        {
            if (look.HasOneTime) return OneTime;
            string burns = look.Run.BurnT is int fuel ? $" The soonest burns about {fuel} t of fuel with a full hold." : string.Empty;
            return $"Hours after leaving, 24 h at most.{burns} What another arrival still needs of fuel and provisions stands at Check on the next page.";
        }

        /// <summary>Under the arrivals: why some are off, and what the picked one can come to.</summary>
        internal static List<(string Words, TacSimKitLine.Tone Tone)> OfArrival(TacSimNightLook look, bool hasNoChart)
        {
            var says = new List<(string, TacSimKitLine.Tone)>();
            if (TacSimSpreads.NoFlightWords(look.Run, hasNoChart) is { } unread) says.Add((unread, Gray));
            if (look.HasOneTime) return says;
            string on = look.Arrival;
            var spans = TacSimArrival.Later.Where(look.IsTooSoon).ToList();
            if (spans.Count > 0)
            {
                var names = spans.Select(TacSimArrival.SpanName).ToList();
                string which = names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[names.Count - 1]}";
                says.Add(($"{which} {(names.Count == 1 ? "is" : "are")} too short: with what is aboard now the flight takes {Span(look.LoadedSecs.Value)}.", spans.Contains(on) ? Red : Gray));
            }
            if (WhyNotBack(look) is { } why) says.Add((why, on == TacSimNight.Back ? Red : Gray));
            if (on == TacSimNight.Soonest || !look.CanArrive(on)) return says;
            string tight = look.IsTight(on) ? $"With a full hold the soonest takes {Span(look.FullSecs.Value)}." : null;
            if (on == TacSimNight.Back) says.Add((TacSimTripActs.Joined(tight, TacSimDepartFields.TooLateFor(look.BackUtc.Value)), Gray));
            else if (tight != null) says.Add(($"{tight} If the ship cannot be there in time, it goes as fast as it can, and that can take all the fuel that it can spare.", Gray));
            return says;
        }

        /// <summary>Why the ship cannot be told to dock when the player is back. Null when it can, and where the field of the hour says it.</summary>
        private static string WhyNotBack(TacSimNightLook look)
        {
            if (look.WhyBadHour != null) return null;
            if (look.BackUtc == null) return TypeTheHour;
            if (!look.IsNextDeparture) return OnlyNext;
            if (look.IsTooFar(TacSimNight.Back)) return TooFar;
            if (!look.IsTooSoon(TacSimNight.Back)) return null;
            string soonest = look.FullSecs is double full ? $" With a full hold the soonest is about {At(look.Now + (long)full, look.Now)}." : string.Empty;
            return $"The ship cannot be at {look.Run.ToName} by {At(look.BackUtc.Value, look.Now)}.{soonest}";
        }

        // ---- What the night is --------------------------------------------------------------------------------------

        /// <summary>The whole night in words, or null without orders.</summary>
        internal static string Sentence(TacSimNightLook look)
        {
            if (look.Run == null || !(look.Count is int units)) return null;
            var run = look.Run;
            bool isPart = look.Night.Short == TacSimNight.Part, isAboard = look.Trade.IsAboard;
            string ship = look.ShipName ?? "ship", per = TacSimTradeWords.PerUnit(run.Unit);
            if (look.Holds) return $"As things stand the plan holds at the purchase of the {run.GoodName}, and the {ship} stays at the berth until you press Resume.";
            // Nothing is said of a sale with a limit that cannot be sent, and of none of the load.
            string sells = look.BuysNothing || !TacSimDraftOrder.IsGoodLimit(look.SaleLimit) ? null : look.SaleLimit.Length == 0 ? $"sells the {run.GoodName} at what is bid then" : $"offers the {run.GoodName} at no less than {look.SaleLimit} cr{(per.Length > 0 ? $" {per}" : string.Empty)}";
            string buys = look.BuysNothing ? $"none of the {run.GoodName}, only" : $"{(isPart ? "up to " : string.Empty)}{Count(look, units)} of {run.GoodName} and";
            string leaves = $"The {ship} buys {buys} what fuel and provisions the flight still needs, and leaves for {run.ToName} once {(isAboard ? "they" : "you")} are aboard.";
            string there = look.DocksUtc is long docks
                ? $"It docks there about {At(docks, look.Now)}, after {TacSimChartWords.Flight((docks - look.Now) * TacSimIcRate.Now)}{(look.Arrival == TacSimNight.Soonest ? $", the soonest with {(look.IsSoonestFull ? "a full hold" : "what is aboard now")}" : string.Empty)}{(sells == null ? "." : $", and {sells}.")}"
                : TacSimTripActs.Joined(isAboard && look.RunsAtOnce ? UnknownFlight : null, sells == null ? null : $"There it {sells}.");
            string back = look.RunsAtOnce && look.BackUtc is long at ? $"You are back at {At(at, look.Now)}." : null;
            return TacSimTripActs.Joined(leaves, there, back);
        }

        /// <summary>The hour of docking beside that of coming back, or null when they are near together or one is unknown.</summary>
        internal static string Comparison(TacSimNightLook look)
        {
            if (!(look.DocksUtc is long docks) || !(look.BackUtc is long back)) return null;
            if (back - docks >= TacSimNightLook.ApartSecs)
                return $"The ship then waits {Span(back - docks)} at the berth.{(look.HasLaterArrival ? " A later arrival can take less fuel, and it takes more provisions." : string.Empty)}";
            return docks - back >= TacSimNightLook.ApartSecs ? $"You are back {Span(docks - back)} before the ship docks." : null;
        }

        /// <summary>That other orders run before these, or that the plan waits for the player. Null for orders that run at once.</summary>
        internal static (string Words, TacSimKitLine.Tone Tone)? StandBefore(TacSimNightLook look) =>
            look.WaitsForResume is { } waits ? (waits, Red) : look.HasBefore ? (Before, Gray) : ((string, TacSimKitLine.Tone)?)null;

        /// <summary>That the ship leaves only with the player, and whether the purchases before that are made. Null aboard.</summary>
        internal static string WhenAshore(TacSimNightLook look) => look.Trade.IsAboard ? null : look.BuysComeFirst ? $"{Ashore} {BuysAshore}" : Ashore;

        /// <summary>The way back to this port comes first, and no order buys for it. The ship can lie at the other port with hardly any fuel. Null when each has its orders.</summary>
        internal static string WayBackLacks(TacSimNightLook look)
        {
            if (!(look.WayBackLacks is { } lacks)) return null;
            string what = lacks.Count > 1 ? "fuel and provisions" : lacks[0] == "propellant" ? "fuel" : "provisions";
            return $"No order buys {what} for the flight back to {look.Here}.";
        }

        /// <summary>What this port does not sell now of what the flight needs. Both orders stay: with enough aboard they buy nothing and the plan goes on.</summary>
        internal static IEnumerable<string> NotForSale(TacSimNightLook look)
        {
            var trade = look.Trade;
            string Line(string what, string verb, bool knows, string aboard) => $"No {what} {verb} for sale at {look.Here} now. The ship leaves only if {(knows ? $"the {aboard} aboard are" : "what is aboard is")} enough for the arrival you picked.";
            if (look.IsSoldOut("propellant")) yield return Line("fuel", "is", trade.KnowsTank, $"{trade.TankTonnes} t");
            if (look.IsSoldOut("provisions")) yield return Line("provisions", "are", trade.KnowsStores, TacSimChartWords.CrewDays(trade.StoresCrewDays));
        }

        /// <summary>Behind the head of the orders: `5 of 11 free places`.</summary>
        internal static string Places(TacSimNightLook look) => look.Orders.Count == 0 ? null : look.Free is int free ? $"{look.Orders.Count} of {free} free {(free == 1 ? "place" : "places")}" : $"{look.Orders.Count} orders";
    }
}
