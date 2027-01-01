using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// The runs of the free bulletin as figures and words, without a window. `web/src/lib/fixtures/spreads.json` holds Unity and the web
    /// (`spreads.test.ts`) to the same sums.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimSpreadsTests
    {
        private static readonly JsonNode Fixture = RecordedPortServer.InRepository("web/src/lib/fixtures/spreads.json");

        /// <summary>The bulletin of the fixture. <paramref name="change"/> replaces the prices of a port, as a case does.</summary>
        internal static JsonNode Bulletin(string here, JsonNode change = null)
        {
            var byGood = JsonNode.NewObject();
            foreach (var good in Fixture["bulletin"].AsObject())
            {
                var ports = new Dictionary<string, JsonNode>(good.Value.AsObject());
                foreach (var one in change != null && change[good.Key].IsObject ? change[good.Key].AsObject() : new Dictionary<string, JsonNode>()) ports[one.Key] = one.Value;
                byGood[good.Key] = JsonNode.NewArray();
                foreach (var port in ports)
                {
                    string Side(string side, string name) => port.Value[side].IsArray
                        ? $@"""best_{name}_minor"":{port.Value[side].AsArray()[0].AsLong()},""best_{name}_qty"":{port.Value[side].AsArray()[1].AsLong()}" : $@"""best_{name}_minor"":null,""best_{name}_qty"":0";
                    byGood[good.Key].Add(JsonNode.Parse($@"{{""venue"":""{port.Key}"",""port_id"":""{port.Key}"",""port_name"":""{TacSimReference.PortName(port.Key)}"",{Side("ask", "ask")},{Side("bid", "bid")},""is_current_port"":{(port.Key == here ? "true" : "false")}}}"));
                }
            }
            var bulletin = JsonNode.Parse(@"{""published_ic_day"":10,""published_ic_secs"":864000,""age_ic_hours"":2,""cadence"":""daily""}");
            bulletin["by_good"] = byGood;
            return bulletin;
        }

        internal const string EmptyHold = @"{""cargo_kg"":0,""cargo_limit_kg"":100000,""cargo_l"":0,""cargo_limit_l"":120000,""tank_kg"":60000,""tank_limit_kg"":80000,""stores_days"":40,""stores_limit_days"":120,""items"":[],""supplies"":[]}";

        internal static string Ship(string port = "ceres_port", string hold = EmptyHold, string state = "docked") =>
            $@"{{""hull_id"":""#99"",""hull_name"":""Starling"",""class"":""Dray"",""docked"":{(port == null ? "false" : "true")},""berth_state"":""{(port == null ? "under_way" : state)}"",""port"":{(port == null ? "null" : $@"""{port}""")},
                ""port_name"":null,""voyage"":null,""stowage"":{hold}}}";

        /// <param name="venue">Where the player stands, or null aboard.</param>
        internal static JsonNode Frame(string ship, string venue = "ceres", long? credits = 2_500_000, JsonNode change = null, string aboardAt = null)
        {
            var frame = JsonNode.Parse($@"{{""enabled"":true,""venue"":{(venue == null ? "null" : $@"""{venue}""")},""port_name"":{(venue == null ? "null" : $@"""{TacSimReference.PortName(venue)}""")},
                ""aboard_docked_port"":{(aboardAt == null ? "null" : $@"""{aboardAt}""")},""next_after"":null,""listings"":[],""ship"":{ship}}}");
            if (credits.HasValue) frame["balance_minor"] = JsonNode.FromLong(credits.Value);
            frame["market_bulletins"] = Bulletin(venue, change);
            return frame;
        }

        /// <summary>The chart of a port with a full hold. A flight without figures is one that nobody can plan.</summary>
        internal static TacSim.Space.TacSimSolarChartFrame Chart(string port, string hull, params (string Venue, string Full)[] routes) => TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(
            $@"{{""chart"":{{""vantage"":{{""port"":""{TacSimReference.PortName(port)}"",""hull"":""{hull}"",""maneuver_t"":{Fixture.Long("maneuver_t")}}},""routes"":[{string.Join(",", routes.Select(route => $@"{{""to"":""{route.Venue}"",""venue"":""{route.Venue}"",""full"":{route.Full}}}"))}]}}}}"));

        internal static TacSim.Space.TacSimSolarChartFrame ChartOfCeres(string hull = "Dray-class bulk hauler") =>
            Chart("ceres", hull, FlightsOf(null));

        private static (string Venue, string Full)[] FlightsOf(JsonNode it) => Fixture["flights"].AsObject().Select(one => (one.Key, (it != null && it["flights"][one.Key].IsObject ? it["flights"][one.Key] : one.Value).ToJson())).ToArray();

        internal static TacSimTradeAndShipState Trade(JsonNode frame, bool charted = true)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(frame);
            if (charted) trade.ObserveSkyChart(ChartOfCeres());
            return trade;
        }

        private static List<TacSimSpreadRun> Runs(TacSimTradeAndShipState trade, string search = null, bool fromHere = false, TacSimSpreadOrder order = TacSimSpreadOrder.ByGood) => TacSimSpreads.Runs(trade, fromHere, search, order);
        private static TacSimSpreadRun Run(TacSimTradeAndShipState trade, string good, string from, string to) => Runs(trade).Single(run => (run.Good, run.From, run.To) == (good, from, to));

        // ---- The sums -----------------------------------------------------------------------------------------

        private static IEnumerable<string> Cases => Fixture["cases"].AsArray().Select(one => one.Str("name"));
        private static string Said(long? number) => number?.ToString() ?? "null";
        private static string Said(JsonNode number) => number.IsNumber ? number.AsLong().ToString() : "null";

        [TestCaseSource(nameof(Cases))]
        public void BothClientsHaveTheseSums(string name)
        {
            var it = Fixture["cases"].AsArray().Single(one => one.Str("name") == name);
            string hold = it["hold"].IsObject ? it["hold"].ToJson() : "{}";
            var frame = Frame(Ship(hold: hold), credits: it["credits_minor"].IsNumber ? it.Long("credits_minor") : (long?)null, change: it["bulletin"]);
            if (it["share_permille"].IsNumber) frame["ship"]["stowage"]["charter_locked"] = JsonNode.FromBool(true);
            var trade = Trade(frame);
            if (it["share_permille"].IsNumber) CharterFeed.Give(trade, charter: $@"{{""share_permille"":{it.Long("share_permille")}}}");
            trade.ObserveSkyChart(Chart("ceres", "Dray", FlightsOf(it)));
            CollectionAssert.AreEquivalent(
                it["runs"].AsArray().Select(run => $"{run.Str("good")} {run.Str("from")} {run.Str("to")}: {Said(run["load"])} by {(run["limit"].IsNull ? "" : run.Str("limit"))}, lacks {run.Long("lacks_minor")}, {Said(run["cost_minor"])}, {Said(run["left_minor"])}, {Said(run["hour_minor"])}, refined {run.Long("refined_more_minor")}"),
                Runs(trade).Select(run => $"{run.Good} {run.From} {run.To}: {Said(run.Load)} by {TacSimSpreads.LimitWord(run.Limit)}, lacks {run.LacksMinor}, {Said(run.CostMinor)}, {Said(run.LeftMinor)}, {Said(run.HourMinor)}, refined {run.RefinedMoreMinor}"));
            CollectionAssert.AreEquivalent(
                it["loops"].AsArray().Select(trip => $"{trip.Str("out")} {trip.Str("to")} {trip.Str("back")}: {trip.Long("out_load")} and {trip.Long("back_load")}, {trip.Long("out_minor")} and {trip.Long("back_minor")}, share {trip.Long("share_minor")}"),
                TacSimSpreads.Loops(trade, null).Select(trip => $"{trip.Out.Good} {trip.Out.To} {trip.Back.Good}: {trip.Out.Load} and {trip.BackLoad}, {trip.OutMinor} and {trip.BackMinor}, share {trip.ShareMinor}"));
        }

        [Test]
        public void OnACharterTheWayHomeIsBoughtWithWhatThePlayerGets_AndTheSentenceSaysWhatItLeavesOut()
        {
            // 85 t at 200 cr, of which a quarter over 100 cr is the Co-op's: 2,125 of the 24,300 cr that would be there. 22,175 cr buy 42 t at 520 cr.
            var trade = Trade(Frame(Ship(hold: EmptyHold.Replace("{", @"{""charter_locked"":true,")), credits: 1_580_000));
            var trip = TacSimSpreads.Loops(trade, "fittings").Single(one => one.Out.Good == "volatiles");
            Assert.AreEqual((85, 42), (trip.Out.Load, trip.BackLoad));
            Assert.AreEqual("Out with 85 t of water ice, back with 42 t of yard fittings, crated: +8,500 and +3,360, 11,860 cr before fuel and the Co-op's share. The way back has no flight time yet.", TacSimSpreads.TripWords(trip));
            CollectionAssert.Contains(TacSimSpreads.Orders(trade, new TacSimPlanAhead(HullsFeed.Read("running")), trip), "+ship/order buy industrial_parts 42 max=546 short=hold");
            // With the player at another port it is the same ship.
            var away = Trade(Frame(Ship(hold: EmptyHold.Replace("{", @"{""charter_locked"":true,")), venue: "stickney", credits: 1_580_000));
            Assert.AreEqual(42, TacSimSpreads.Loops(away, "fittings").Single(one => one.Out.Good == "volatiles").BackLoad);
        }

        [Test]
        public void AFlightHasAReasonWhenItHasNoFigures()
        {
            var trade = Trade(Frame(Ship()), charted: false);
            TacSimFlightState Of(string to, string from = "ceres") => Runs(trade).First(run => run.From == from && run.To == to).Flight;
            Assert.AreEqual(TacSimFlightState.NotRead, Of("stickney"));
            trade.ObserveSkyChart(Chart("ceres", "Dray", ("stickney", "null"), ("luna", @"{""total_s"":86400,""burn_t"":1,""crew_days"":1}")));
            Assert.AreEqual((TacSimFlightState.NotPlanned, TacSimFlightState.Known, TacSimFlightState.NoRoute, TacSimFlightState.FromElsewhere), (Of("stickney"), Of("luna"), Of("deimos"), Of("luna", "titan")));
            // The chart of another port tells nothing of this one.
            trade.ObserveSkyChart(Chart("stickney", "Dray", ("ceres", @"{""total_s"":86400,""burn_t"":1,""crew_days"":1}")));
            Assert.AreEqual(TacSimFlightState.NotRead, Of("stickney"));
        }

        // ---- Where she lies -------------------------------------------------------------------------------------

        [Test]
        public void HereIsWhereTheShipLies_AlsoWhileThePlayerStandsElsewhere()
        {
            var trade = Trade(Frame(Ship("stickney_port")), charted: false);
            trade.ObserveSkyChart(Chart("stickney", "Dray", ("ceres", @"{""total_s"":345600,""burn_t"":10,""crew_days"":4}")));
            Assert.AreEqual("stickney", TacSimSpreads.Here(trade));
            CollectionAssert.AreEquivalent(new[] { "industrial_parts", "structural_alloys" }, Runs(trade, fromHere: true).Select(run => run.Good).Distinct());
            var run = Run(trade, "industrial_parts", "stickney", "ceres");
            // 25,000 cr buy 48 t at 520 cr. 10 t of fuel at 60 cr and 4 crew-days at 10 cr, as Stickney sells them. The flight takes 4 real hours.
            Assert.AreEqual((48, TacSimLoadLimit.Cash, 64_000L, 48 * 8_000L - 64_000L, 80_000L), (run.Load.Value, run.Limit, run.CostMinor.Value, run.LeftMinor.Value, run.HourMinor.Value));
            CollectionAssert.AreEqual(new[] { "+ship/order buy industrial_parts 48 max=546 short=hold", "+ship/order depart ceres", "+ship/order sell industrial_parts 48 min=540 short=partial" },
                TacSimSpreads.Orders(trade, new TacSimPlanAhead(HullsFeed.Read("running")), run));
            Assert.AreEqual(TacSimFlightState.FromElsewhere, Run(trade, "metals", "ceres", "stickney").Flight);
            Assert.IsFalse(TacSimSpreads.CanBePlanned(trade, Run(trade, "metals", "ceres", "stickney")), "she would have to fly there first");
        }

        [Test]
        public void AboardAtABerthTheRunsStartHere()
        {
            // No venue, and the port by its name, as the server writes it for a player aboard.
            var trade = Trade(Frame(Ship(), venue: null, aboardAt: "Ceres Freeport"));
            var run = Run(trade, "metals", "ceres", "stickney");
            Assert.AreEqual((true, TacSimFlightState.Known, 100), (run.StartsHere, run.Flight, run.Load));
            Assert.IsTrue(TacSimSpreads.CanBePlanned(trade, run));
        }

        [Test]
        public void AtSeaAndOnAPadNoRunStarts()
        {
            // Ashore too: a run would be filed for a ship that is on her way.
            foreach (string venue in new[] { null, "ceres" })
            {
                var sea = Trade(Frame(Ship(null), venue));
                Assert.IsTrue(Runs(sea).All(run => !run.StartsHere && run.Flight == TacSimFlightState.AtSea && run.CostMinor == null && !TacSimSpreads.CanBePlanned(sea, run)));
                CollectionAssert.IsEmpty(TacSimSpreads.Loops(sea, null));
                StringAssert.EndsWith("Flights are known at a berth.", TacSimSpreads.BulletinLine(sea, null));
            }
            var pad = Trade(Frame(Ship("ahuna_port", state: "settled"), venue: null, aboardAt: "Ahuna Flank"));
            Assert.AreEqual(16, Runs(pad).Count, "the bulletin helps to choose a buyer there too");
            Assert.IsTrue(Runs(pad).All(run => run.Flight == TacSimFlightState.FromElsewhere));
        }

        [Test]
        public void WithoutAShipThereAreFlightsAndNoLoad()
        {
            var trade = Trade(Frame("null"));
            var run = Run(trade, "metals", "ceres", "stickney");
            Assert.AreEqual((true, (int?)null, TacSimFlightState.Known, 230_000L, (long?)null), (run.StartsHere, run.Load, run.Flight, run.CostMinor, run.LeftMinor));
            CollectionAssert.IsEmpty(TacSimSpreads.Loops(trade, null));
            Assert.IsFalse(Runs(trade).Exists(one => TacSimSpreads.CanBePlanned(trade, one)));
            StringAssert.EndsWith("Flight and fuel: for a Dray-class bulk hauler with a full hold, at the soonest arrival. Without a ship there is no load to work out.", TacSimSpreads.BulletinLine(trade, null));
        }

        // ---- The plan -------------------------------------------------------------------------------------------

        [Test]
        public void ALoadPlanIsOnlyForAPortThatSheCanClearFor_AndAGoodThatAnOrderTakes()
        {
            var trade = Trade(Frame(Ship()));
            var run = Run(trade, "metals", "ceres", "stickney");
            Assert.IsTrue(TacSimSpreads.CanBePlanned(trade, run));
            Assert.IsFalse(TacSimSpreads.CanBePlanned(trade, Run(trade, "volatiles", "ceres", "deimos")), "the chart has no route");
            PassageFeed.ClearsOnlyFor("luna");
            trade = Trade(Frame(Ship()));
            Assert.IsFalse(TacSimSpreads.CanBePlanned(trade, run), "the passages have none");

            // A part passes by its own lot, and no order buys one.
            var frame = Frame(Ship());
            frame["market_bulletins"]["by_good"]["tacsim.part.sensor.visual_mk1"] = JsonNode.Parse(@"[{""port_id"":""ceres"",""port_name"":""Ceres Freeport"",""best_ask_minor"":1000,""best_ask_qty"":4},{""port_id"":""luna"",""port_name"":""Aitken Highport"",""best_bid_minor"":2000,""best_bid_qty"":4}]");
            trade = Trade(frame);
            var part = Run(trade, "tacsim.part.sensor.visual_mk1", "ceres", "luna");
            StringAssert.DoesNotContain("tacsim", part.GoodName);
            Assert.IsFalse(TacSimSpreads.CanBePlanned(trade, part));
        }

        [Test]
        public void ThePassagesOfTheLastBerthSayNothingOfThisOne()
        {
            // They still list the ports of Stickney: Ceres, and no other.
            var stale = JsonNode.Parse(@"{""from"":{""venue"":""stickney""},""refused_text"":null,""ask_again_utc"":null,""passage"":null,""destinations"":[{""venue"":""ceres"",""port_name"":""Ceres Freeport"",""is_site"":false,""via_options"":[]}]}");
            TacSimPassages.AnswersForTests = (_, _) => stale;
            var trade = Trade(Frame(Ship()));
            Assert.IsTrue(TacSimSpreads.CanBePlanned(trade, Run(trade, "metals", "ceres", "stickney")), "the chart is of this port, and has the route");
        }

        [Test]
        public void ARunGoesBehindTheFiledPlan()
        {
            var trade = Trade(Frame(Ship()));
            var away = new TacSimPlanAhead(HullsFeed.Read("running", HullsFeed.Step(1, "", HullsFeed.Depart("luna"), "ceres")));
            Assert.AreEqual("+ship/order depart ceres", TacSimSpreads.Orders(trade, away, Run(trade, "metals", "ceres", "stickney"))[0]);
            var trip = TacSimSpreads.Loops(trade, null)[0];
            var orders = TacSimSpreads.Orders(trade, away, trip);
            Assert.AreEqual((7, "+ship/order depart ceres", "+ship/order buy metals 100 max=210 short=hold", "+ship/order buy structural_alloys 73 max=473 short=hold"), (orders.Count, orders[0], orders[1], orders.Single(one => one.Contains("buy structural_alloys"))));
        }

        [Test]
        public void ARunSellsItsOwnLoad_AndLeavesWhatWasAboardBefore()
        {
            // 20 t for a quest that sells them at another port.
            string hold = EmptyHold.Replace(@"""cargo_kg"":0", @"""cargo_kg"":20000").Replace(@"""items"":[]", @"""items"":[{""good"":""metals"",""label"":""metal concentrate"",""unit"":""t"",""qty"":20,""movable_qty"":20}]");
            var trade = Trade(Frame(Ship(hold: hold)));
            var run = Run(trade, "metals", "ceres", "stickney");
            Assert.AreEqual((80, "+ship/order sell metals 80 min=252 short=partial"), (run.Load, TacSimSpreads.Orders(trade, new TacSimPlanAhead(HullsFeed.Read("running")), run).Last()));
        }

        [Test]
        public void TheMoneyForWhatTheFlightLacksBuysNoCargo_AndTheRowSaysSo()
        {
            string Low(int fuel, int days) => EmptyHold.Replace(@"""tank_kg"":60000", $@"""tank_kg"":{fuel}000").Replace(@"""stores_days"":40", $@"""stores_days"":{days}");
            // The flight takes 56 t at 40 cr and 6 crew-days at 10 cr, and 1 t more stays aboard. 47 t and 4 days are missing: 1,920 cr of the 15,800 cr, and 69 t at 200 cr for the rest.
            var trade = Trade(Frame(Ship(hold: Low(10, 2)), credits: 1_580_000));
            var run = Run(trade, "metals", "ceres", "stickney");
            Assert.AreEqual((69, TacSimLoadLimit.Cash, 192_000L), (run.Load, run.Limit, run.LacksMinor));
            const string kept = "Keeps 1,920 cr for the fuel and stores still to buy.";
            Assert.AreEqual($"{kept} {TacSimSpreads.RefinedWords(run, "Stickney")}", TacSimSpreads.Under(run, "Stickney"));
            // The hold, and not the money, limits it: nothing to say.
            var rich = Trade(Frame(Ship(hold: Low(10, 2))));
            Assert.IsNull(TacSimSpreads.KeptWords(Run(rich, "metals", "ceres", "stickney")));
            Assert.IsNull(TacSimSpreads.KeptWords(Run(Trade(Frame(Ship(), credits: 1_580_000)), "metals", "ceres", "stickney")), "she lacks nothing");
            // Nobody has said how much is aboard.
            string unsaid = EmptyHold.Replace(@"""tank_kg"":60000,", "").Replace(@"""stores_days"":40,", "");
            Assert.AreEqual(0L, Run(Trade(Frame(Ship(hold: unsaid), credits: 1_580_000)), "metals", "ceres", "stickney").LacksMinor);
        }

        // ---- The order and the search ---------------------------------------------------------------------------

        [Test]
        public void ByGoodGoesByNameAndFlight_AndByHourByTheFigureOfThatColumn()
        {
            var trade = Trade(Frame(Ship()));
            string[] Listed(TacSimSpreadOrder order) => Runs(trade, order: order).Select(run => $"{run.GoodName}: {run.From} {run.To}").ToArray();
            var byGood = Listed(TacSimSpreadOrder.ByGood);
            CollectionAssert.AreEqual(new[]
            {
                "metal concentrate: ceres luna", "metal concentrate: ceres stickney",
                // The one without a route comes after those with a flight, and what starts elsewhere comes last, by the names of the ports.
                "water ice: ceres luna", "water ice: ceres stickney", "water ice: ceres deimos", "water ice: titan luna", "water ice: titan stickney", "water ice: titan deimos",
                "structural alloy stock: luna ceres", "structural alloy stock: luna titan", "structural alloy stock: luna stickney", "structural alloy stock: luna deimos",
                "structural alloy stock: stickney ceres", "structural alloy stock: stickney titan", "structural alloy stock: stickney deimos",
                "yard fittings, crated: stickney ceres",
            }, byGood);
            var byHour = Listed(TacSimSpreadOrder.ByHour);
            CollectionAssert.AreEqual(new[] { "water ice: ceres luna", "water ice: ceres stickney", "water ice: ceres deimos" }, byHour.Take(3));
            CollectionAssert.AreEqual(new[] { "metal concentrate: ceres luna", "metal concentrate: ceres stickney" }, byHour.Skip(6).Take(2));
            CollectionAssert.AreEquivalent(byGood, byHour, "none is hidden");
        }

        [TestCase("ICE", 6)]
        [TestCase("aitken", 7)]
        [TestCase("luna", 7)]
        [TestCase("moonbeams", 0)]
        public void TheSearchFindsAGoodOrAPort(string search, int found) => Assert.AreEqual(found, Runs(Trade(Frame(Ship())), search).Count);

        [Test]
        public void ARoundTripIsFoundByWhatItCarriesHome()
        {
            var trade = Trade(Frame(Ship()));
            Assert.AreEqual((4, 2, 4, 0), (TacSimSpreads.Loops(trade, null).Count, TacSimSpreads.Loops(trade, "fittings").Count, TacSimSpreads.Loops(trade, "stickney").Count, TacSimSpreads.Loops(trade, "aitken").Count));
        }

        // ---- The words ------------------------------------------------------------------------------------------

        [Test]
        public void TheBulletinSaysHowOldItIs_AndGetsOlderByTheClockOfTheGame()
        {
            var trade = Trade(Frame(Ship()));
            const double published = 864_000.0;
            string Line(double? ic) => TacSimSpreads.BulletinLine(trade, ic);
            Assert.AreEqual("From the free bulletin, 35 minutes old. A new one comes each game day, once a real hour. Flight and fuel: with a full hold, at the soonest arrival.", Line(published + 35 * 60 * 24));
            StringAssert.StartsWith("From the free bulletin, less than a minute old.", Line(published + 59 * 24));
            StringAssert.StartsWith("From the free bulletin, less than a minute old.", Line(published - 5_000.0), "the clock was set back");
            StringAssert.StartsWith("From the free bulletin, 1 minute old.", Line(published + 60 * 24));
            StringAssert.StartsWith("From the free bulletin, 1 hour old.", Line(published + 3_600 * 24));
            StringAssert.StartsWith("From the free bulletin, 5 minutes old.", Line(null), "two hours of the game when the answer came");
            TacSimIcRate.Read(JsonNode.FromLong(12));
            try
            {
                StringAssert.Contains("A new one comes each game day, every 2 real hours.", Line(published));
                Assert.AreEqual("2 h 00 min", TacSimSpreads.FlightWords(86_400.0));
            }
            finally
            {
                TacSimIcRate.Clear();
            }
        }

        [TestCase(462_258.0, "5 h 21 min")]
        [TestCase(3_600.0 * 24 * 44 / 60, "44 min")]
        [TestCase(529_920.0, "6 h 08 min")]
        [TestCase(1.0, "1 min")]
        [TestCase(3_600.0 * 24 * 28, "1 d 4 h")]
        public void AFlightIsToldInRealTime(double secs, string words) => Assert.AreEqual(words, TacSimSpreads.FlightWords(secs));

        [Test]
        public void ARefinedGoodAndARoundTripHaveASentence()
        {
            var trade = Trade(Frame(Ship()));
            Assert.AreEqual("Refined first, as structural alloy stock, Stickney pays +79 cr a tonne more, before the works fee. It takes 10 t.", TacSimSpreads.RefinedWords(Run(trade, "metals", "ceres", "stickney"), "Stickney"));
            Assert.IsNull(TacSimSpreads.RefinedWords(Run(trade, "metals", "ceres", "luna"), "Aitken"), "Aitken buys no alloy");
            Assert.AreEqual("Out with 85 t of water ice, back with 52 t of yard fittings, crated: +8,500 and +4,160, 12,660 cr before fuel. The way back has no flight time yet.",
                TacSimSpreads.TripWords(TacSimSpreads.Loops(trade, null).Single(trip => (trip.Out.Good, trip.Back.Good) == ("volatiles", "industrial_parts"))));
        }
    }
}
