using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>How long the player has, by the choices over the runs.</summary>
    internal enum TacSimRunTime { AnHour, Evening, Night }

    /// <summary>The landing sites of one body that the ship can clear for, as one row among the runs.</summary>
    internal sealed class TacSimRunSites
    {
        public string Key, Body;
        public int Count;
        /// <summary>The shortest of their flights with a full hold, in seconds of the game, and what it burns. Null while nobody can plan one.</summary>
        public double? Seconds;
        public int? BurnT;
        /// <summary>Another site of the body takes longer.</summary>
        public bool IsLeast;
    }

    /// <summary>
    /// The time that the player has, and the two groups that it makes of the runs. It hides and moves no row: the runs stand by their flight times
    /// already, so it only says where the line between the groups is.
    /// </summary>
    internal readonly struct TacSimRunLimit
    {
        /// <summary>In real seconds, or null without a limit.</summary>
        internal readonly double? Within;
        internal readonly string Inside, Beyond;

        private TacSimRunLimit(double within, string inside, string beyond) => (Within, Inside, Beyond) = (within, inside, beyond);

        internal static int HoursOf(TacSimRunTime time) => time == TacSimRunTime.AnHour ? 1 : time == TacSimRunTime.Evening ? 3 : 10;

        /// <param name="time">The choice, or null.</param>
        /// <param name="backAt">The moment that the player typed in its place, or null.</param>
        internal static TacSimRunLimit Of(TacSimRunTime? time, long? backAt, long nowUtc)
        {
            if (time is { } picked) return new TacSimRunLimit(HoursOf(picked) * 3_600.0, $"Within {HoursOf(picked)} h, one way", $"Longer than {HoursOf(picked)} h, one way");
            return backAt is long at && at > nowUtc ? new TacSimRunLimit(at - nowUtc, $"There by {TacSimOwnTime.Clock(at)}", "There later") : default;
        }

        /// <param name="icSeconds">Of the flight, in seconds of the game.</param>
        internal bool Holds(double icSeconds) => Within is { } within && icSeconds / TacSimIcRate.Now <= within;
    }

    /// <summary>What the page Runs from here says, without a window.</summary>
    internal static class TacSimRunWords
    {
        /// <summary>The one name of the act that puts orders under "To file", in every window.</summary>
        internal const string Add = "Add to the plan";
        internal const string NoFlight = "No flight time", NoPrices = "no prices yet", NoGain = "No good sells for more elsewhere than it costs here.";
        internal const string NoHour = "An hour reads like 07:10.", HourIsOver = "That hour has passed.";
        internal const string NotOpened = "Press a run to see what it costs and what is left.";
        /// <summary>The same with a night picked, or an hour typed: a night starts with a run too.</summary>
        internal const string NotOpenedForNight = "Press a run to see what it costs and what is left, and to plan the night with it.";
        internal const string PlanTheNight = "Plan the night";
        internal const string Limits = "The orders get price limits: 5% over the price here, 10% under the price there. You can change them before you file.";
        internal const string AtAPad = "No trade run starts at a landing site.", InFreeFlight = "Runs start at a port, and the ship is in free flight.", AtNoPort = "Runs start at a port, and the ship lies at none.", NobodyAtAPort = "Runs start at a port.";
        private const string Gains = "Goods that sell for more there than they cost here.", LeftIs = "What is left is before the berth, the duty and the Co-op's share.", Losses = "A run that loses money after fuel stands here too.";

        /// <summary>Why no run starts now, or null when the list can stand there.</summary>
        internal static string WhyNone(TacSimTradeAndShipState trade)
        {
            var stand = new TacSimShipStand(trade, null);
            if (stand.HasPassage) return $"Runs start where the ship lies. {Docks(trade)}";
            if (stand.IsInFreeFlight) return InFreeFlight;
            if (trade.IsOnPad) return AtAPad;
            if (stand.IsAtNoBerth) return AtNoPort;
            return trade.KnowsPort && TacSimSpreads.Here(trade).Length == 0 ? NobodyAtAPort : null;
        }

        private static string Docks(TacSimTradeAndShipState trade)
        {
            if (trade.VoyageEtaRealSeconds <= 0L) return "It is under way, and nobody has said when it docks.";
            long now = TacSimOwnTime.Now, at = now + trade.GetRemainingRealSeconds(Time.unscaledTime);
            return $"It docks at {TacSimOwnTime.Clock(at)} {TacSimOwnTime.Day(at, now)}.";
        }

        /// <summary>Under the list.</summary>
        internal static string Foot(TacSimTradeAndShipState trade)
        {
            string bulletin = TacSimSpreads.BulletinLine(trade, trade.Rigs.Clock.Now);
            return trade.ShipHullId.Length > 0 ? $"{bulletin} {LeftIs} {Gains} {Losses}" : $"{bulletin} {Gains}";
        }

        /// <summary>Over the list, when a time is picked and no run is so short. Null when one is, and while no flight is known.</summary>
        internal static string NoneFits(IReadOnlyList<TacSimSpreadRun> runs, TacSimRunLimit limit)
        {
            var shortest = limit.Within == null ? null : runs.FirstOrDefault(run => run.Seconds.HasValue);
            return shortest == null || limit.Holds(shortest.Seconds.Value) ? null : $"No trade run fits. The shortest is {shortest.ToName}, {TacSimSpreads.FlightWords(shortest.Seconds.Value)} one way.";
        }

        // ---- The landing sites --------------------------------------------------------------------------------------

        /// <summary>A bay for rigs, by the unit that the server names. Without one the ship has nothing to do at a landing site.</summary>
        internal static bool TakesRigs(TacSimTradeAndShipState trade)
        {
            string unit = TacSimEconomyParsers.ShipUnitKey(trade);
            return trade.ShipHullId.Length > 0 && unit.Length > 0 && Ref.At("units", unit)["bay"].IsObject;
        }

        /// <summary>The bodies with landing sites that the port clears for, each once. None for a hull without a bay for rigs.</summary>
        internal static List<TacSimRunSites> Sites(TacSimTradeAndShipState trade)
        {
            if (!trade.HasChartHere || !TakesRigs(trade)) return new List<TacSimRunSites>();
            string here = TacSimSpreads.Here(trade);
            return Ref.SiteIds.Where(site => site != here && TacSimSpreads.Clears(trade, site)).GroupBy(BodyOf, StringComparer.Ordinal).Select(body =>
            {
                var flights = body.Select(site => trade.PassageInView(here, site)).Where(flight => flight.HasValue).Select(flight => flight.Value).OrderBy(flight => flight.Seconds).ToList();
                return new TacSimRunSites
                {
                    Key = $"sites:{body.Key}", Body = char.ToUpperInvariant(body.Key[0]) + body.Key.Substring(1), Count = body.Count(), Seconds = flights.Count > 0 ? flights[0].Seconds : (double?)null,
                    BurnT = flights.Count > 0 ? flights[0].BurnT : (int?)null, IsLeast = flights.Count > 0 && TacSimSpreads.FlightWords(flights[0].Seconds) != TacSimSpreads.FlightWords(flights[flights.Count - 1].Seconds),
                };
            }).ToList();
        }

        /// <summary>The body in the picture, which is the planet of a moon.</summary>
        private static string BodyOf(string site)
        {
            string body = Ref.BodyOfPort(site), planet = Ref.HasBody(body) ? Ref.ParentOfBody(body) : null;
            return string.IsNullOrEmpty(planet) ? body : planet;
        }

        internal static string SitesWords(TacSimRunSites sites) => $"{sites.Count} landing {(sites.Count == 1 ? "site" : "sites")} on {sites.Body}";

        /// <summary>Under a run, here and in the list of the page Tonight.</summary>
        internal static string PricesOf(TacSimSpreadRun run) => $"buy at {TacSimTradeWords.Number(run.AskMinor)}, sells at {TacSimTradeWords.Number(run.BidMinor)} · buyer takes {TacSimTradeWords.Amount(run.Takes, run.Unit)}";

        // ---- The opened run -----------------------------------------------------------------------------------------

        private static string Price(TacSimSpreadRun run, long minor) => $"{TacSimKitWords.Credits(minor)} {TacSimTradeWords.PerUnit(run.Unit)}".Trim();

        internal static string LoadWords(TacSimSpreadRun run) => run.Load == null ? TacSimFeedWords.Unknown : $"{TacSimTradeWords.Amount(run.Load.Value, run.Unit)}, {WhyNoMore(run.Limit)}";

        private static string WhyNoMore(TacSimLoadLimit limit) => limit switch
        {
            TacSimLoadLimit.Hold => "the hold limits it",
            TacSimLoadLimit.Cash => "the money limits it",
            TacSimLoadLimit.Stock => "no more is for sale",
            _ => "the buyer takes no more",
        };

        private static TacSimKitInk InkOf(long minor) => minor > 0L ? TacSimKitInk.Gain : minor < 0L ? TacSimKitInk.Loss : TacSimKitInk.Plain;

        /// <param name="hasShip">Without a ship there is no load, and nothing is left of it.</param>
        internal static TacSimKitValue[] Values(TacSimSpreadRun run, bool hasShip)
        {
            var values = new List<TacSimKitValue> { new TacSimKitValue("Buy here at", Price(run, run.AskMinor)), new TacSimKitValue("Sells there at, the highest bid", Price(run, run.BidMinor)) };
            if (hasShip) values.Add(new TacSimKitValue("Load", LoadWords(run), isWords: true));
            values.Add(new TacSimKitValue("The buyer takes", TacSimTradeWords.Amount(run.Takes, run.Unit)));
            if (run.Seconds == null) return values.ToArray();
            values.Add(TacSimKitValue.Line);
            values.Add(new TacSimKitValue("Flight, the soonest with a full hold", TacSimSpreads.FlightWords(run.Seconds.Value)));
            values.Add(new TacSimKitValue("Fuel and provisions for it", $"{run.BurnT} t · {run.CrewDays} {(run.CrewDays == 1 ? "crew-day" : "crew-days")}"));
            values.Add(new TacSimKitValue("They cost", TacSimKitWords.Credits(run.CostMinor ?? 0L)));
            if (run.LeftMinor == null) return values.ToArray();
            values.Add(TacSimKitValue.Line);
            values.Add(new TacSimKitValue("Is left", TacSimTradeWords.Signed(run.LeftMinor.Value), InkOf(run.LeftMinor.Value)));
            if (run.HourMinor is { } hour) values.Add(new TacSimKitValue("An hour of flight", TacSimTradeWords.Signed(hour), InkOf(hour)));
            return values.ToArray();
        }

        /// <summary>Why a run that stands there cannot go on a plan, for a ship that could carry it. Null when it can, and where the card says it already.</summary>
        internal static string WhyNotPlanned(TacSimTradeAndShipState trade, TacSimSpreadRun run)
        {
            if (TacSimSpreads.CanBePlanned(trade, run) || run.Seconds == null) return null;
            if (run.Load == null) return "How much of it the ship can take is unknown.";
            if (run.Load == 0) return run.Limit == TacSimLoadLimit.Cash ? "The money buys none of it." : "The hold has no room for it.";
            return TacSimEconomyParsers.IsStandingOrderEligibleGood(run.Good) ? $"The ship cannot clear for {run.ToName} now." : "No order buys a part: it passes by its own lot.";
        }
    }
}
