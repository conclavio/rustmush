using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.TacSimSpreadsTests;

namespace TacSim.Tests
{
    /// <summary>The table of the ports and sites on the solar chart, and the cards of what is picked. The sky is the recorded one of Ceres Freeport.</summary>
    [TestFixture]
    internal sealed class TacSimChartPlacesTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimTradeAndShipState _trade;
        private readonly List<string> _sent = new List<string>();

        private TacSimSolarSystemMap Map => _hud.SolarMap;
        private string Card => Map.Places.Card.Shown;
        private List<string> Keys => Map.Places.List.Table.Standing.Select(row => row.Key).ToList();
        private string Row(string venue) => ChartRig.Row(Map, venue);

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("ChartPlaces");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _hud.ShowLoginOverlay(false);
            _trade = ChartRig.AtCeres(_hud);
            _sent.Clear();
            Map.OnCommandRequested += _sent.Add;
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            TacSimRecoverRig.Slot = null;
            UnityEngine.Object.DestroyImmediate(_root);
        }

        /// <summary>The recorded chart for the ship of the player with an empty hold.</summary>
        internal static TacSimSolarChartFrame Own(Action<JsonNode> change = null)
        {
            var frame = ScreenStage.Fixture("chart/sky_chart.json");
            var chart = frame["chart"];
            chart["vantage"]["load"] = JsonNode.FromString("aboard");
            chart["vantage"]["hull"] = JsonNode.FromString("Salt Moth");
            foreach (var route in chart["routes"].AsArray()) route["loaded"] = route["empty"].Clone();
            change?.Invoke(chart);
            return TacSimSolarChartFrame.FromJson(frame);
        }

        private static JsonNode RouteOf(JsonNode chart, string venue) => chart["routes"].AsArray().First(route => route.Str("venue") == venue);

        private void Show(TacSimSolarChartFrame frame, string pick = null)
        {
            Map.SetOpen(true);
            Map.ApplyChartFrame(frame);
            if (pick != null) Map.Pick(one => one.PickPort(pick));
        }

        /// <summary>The ship has this in its hold.</summary>
        private void Holds(params JsonNode[] lots)
        {
            var frame = Frame(Ship());
            FullHoldFeed.Load(frame, 100, lots);
            _trade.ApplyPortTradeFeed(frame);
        }

        private static JsonNode Bought(string good, int quantity, long costMinor) => FullHoldFeed.Held(good, quantity, costMinor);

        // ---- The rows ---------------------------------------------------------------------------------------

        [Test]
        public void ThePortsStandByTheirFlightTime_ThenThoseWithoutARoute_ThenTheSitesOfEachBodyByName()
        {
            Show(Own());
            CollectionAssert.AreEqual(new[]
            {
                "luna", "stickney", "isidis", "titan", "deimos", "group:ceres", "ahuna", "commons", "juling", "kerwan", "occator", "urvara", "group:vesta", "rheasilvia",
            }, Keys);
            Assert.AreEqual("PORTS, BY FLIGHT TIME\nLOAD NOW\nFULL HOLD\nTRADE THERE", string.Join("\n", Map.Places.List.Shown.Split('\n').Take(4)));
            StringAssert.StartsWith("Aitken Highport | Orbital port over the Moon | 3 h 35 min | 44 t | 4 h 35 min | 49 t | ", Row("luna"));
            StringAssert.StartsWith("Stickney Yards | Shipyard on Phobos, Mars | 4 h 08 min | 50 t | 5 h 21 min | 56 t | ", Row("stickney"));
            // Without a flight the server says what a port is, and no figure.
            foreach (var (venue, name, kind) in new[] { ("isidis", "Isidis Concession", "Treaty enclave on Mars"), ("titan", "Ligeia Terminal", "Company port over Titan, Saturn"), ("deimos", "Voltaire Anchorage", "Bonded anchorage on Deimos, Mars") }) Assert.AreEqual($"{name} | No route from here | – | {kind}", Row(venue));
            Assert.AreEqual("Landing sites on Ceres | by name · the way out alone", Row("group:ceres"));
            Assert.AreEqual("Ahuna Flank | 3 min · 1 t | 4 min · 1 t | no market", Row("ahuna"));
            Assert.AreEqual("Rheasilvia Commons | Mining ground, Vesta | 4 h 41 min | 55 t | 6 h 08 min | 75 t | no market", Row("rheasilvia"));
        }

        [Test]
        public void TheOrderGoesByTheFirstLoad_AndWhatNobodyCanPlanAtItStandsBehind()
        {
            Show(Own(chart => RouteOf(chart, "stickney")["loaded"]["total_s"] = JsonNode.FromLong(1_000)));
            CollectionAssert.AreEqual(new[] { "stickney", "luna", "isidis" }, Keys.Take(3), "with a full hold that flight is the longer one");
            // Nobody can plan the other one at the load now.
            Show(Own(chart =>
            {
                RouteOf(chart, "stickney")["loaded"]["total_s"] = JsonNode.FromLong(1_000);
                RouteOf(chart, "luna")["loaded"] = JsonNode.Null;
            }));
            CollectionAssert.AreEqual(new[] { "stickney", "luna", "isidis" }, Keys.Take(3));
            StringAssert.StartsWith("Aitken Highport | Orbital port over the Moon | not plannable | 4 h 35 min | 49 t | ", Row("luna"));
        }

        [Test]
        public void WithoutAShipHereThereIsOneLoad()
        {
            Show(TacSimChartDataTests.Recorded());
            StringAssert.StartsWith("Stickney Yards | Shipyard on Phobos, Mars | 5 h 21 min | 56 t | ", Row("stickney"));
            Assert.AreEqual("Isidis Concession | No route from here | – | Treaty enclave on Mars", Row("isidis"));
            Assert.AreEqual("PORTS, BY FLIGHT TIME\nFULL HOLD\nTRADE THERE", string.Join("\n", Map.Places.List.Shown.Split('\n').Take(3)));
            StringAssert.EndsWith("DRAY-CLASS BULK HAULER · FULL HOLD", Map.Chart.Shown);
        }

        [Test]
        public void APickMovesNoRow_AndOneFromThePictureBringsItsRowIntoSight()
        {
            Show(Own());
            var before = Map.Places.List.Table.Standing.ToList();
            float card = Map.Places.Card.Frame.Root.anchoredPosition.y;
            Map.SelectBody("phobos");
            CollectionAssert.AreEqual(before, Map.Places.List.Table.Standing);
            Assert.AreEqual(card, Map.Places.Card.Frame.Root.anchoredPosition.y);
            Assert.AreEqual(0f, Map.Places.List.Down, "its row was in sight");
            Map.SelectBody("vesta");
            float down = Map.Places.List.Down;
            var (top, high) = Map.Places.List.Table.PlaceOf("rheasilvia").Value;
            Assert.Greater(down, 0f);
            Assert.LessOrEqual(top + high, down + 248f);
            // A press on a row leaves the rows where they are, also one that is half in sight.
            string half = Map.Places.List.Table.Standing.First(row => row.Top < down && row.Top + row.Height > down).Key;
            ChartRig.Wait();
            Map.Places.List.Table.OpenOf(half).onClick.Invoke();
            Assert.AreEqual((half, down), (Map.SelectedPortId, Map.Places.List.Down));
        }

        [Test]
        public void OnAPadThereIsOneRow_AndItsCardStandsOpen()
        {
            var home = Own(chart => FromAhuna(chart));
            _trade.ApplyPortTradeFeed(Frame(Ship("ahuna_port", state: "settled"), venue: null));
            Show(home);
            CollectionAssert.AreEqual(new[] { "ceres" }, Keys);
            // Nothing is sold on a pad, so an empty hold has no goods to count.
            Assert.AreEqual("Ceres Freeport | Belt trading port, Ceres | 3 min | 1 t | 4 min | 1 t | –", Row("ceres"));
            StringAssert.StartsWith("HOME PORT\n", Map.Places.List.Shown);
            StringAssert.EndsWith("A PAD CLEARS FOR ITS HOME PORT ALONE", Map.Chart.Shown);
            StringAssert.StartsWith("Belt trading port, Ceres\nCeres Freeport\nOn the same body: no distance, no signal delay\n", Card);
            StringAssert.Contains("\nA pad has no market.", Card);
            StringAssert.Contains("Launch window\nThe same every day: 4 min, 1 t.\n", Card);
        }

        internal static void FromAhuna(JsonNode chart)
        {
            var site = RouteOf(chart, "ahuna");
            var home = site.Clone();
            (home["to"], home["venue"], home["about"]) = (JsonNode.FromString("Ceres Freeport"), JsonNode.FromString("ceres"), chart["vantage"]["about"].Clone());
            chart["vantage"]["port"] = JsonNode.FromString("Ahuna Flank");
            chart["vantage"]["about"] = site["about"].Clone();
            chart["routes"] = JsonNode.NewArray();
            chart["routes"].Add(home);
            foreach (var window in chart["window"].AsArray())
                if (window.Str("to") == "Ahuna Flank") window["to"] = JsonNode.FromString("Ceres Freeport");
        }

        [Test]
        public void UnderWayThereIsOneLoad_NoTrade_AndTheFiguresSayWhereTheyStart()
        {
            Show(Own(), "stickney");
            var frame = Frame(Ship(null), venue: null);
            frame["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}");
            _trade.ApplyPortTradeFeed(frame);
            Map.SelectBody("phobos");
            Assert.AreEqual("Stickney Yards | Shipyard on Phobos, Mars | 5 h 21 min | 56 t", Row("stickney"));
            Assert.AreEqual("Isidis Concession | no route | Treaty enclave on Mars", Row("isidis"));
            StringAssert.StartsWith("Figures from Ceres Freeport, with a full hold.\n", Map.DossierSnapshot);
            StringAssert.EndsWith("From Ceres Freeport\n", Map.Chart.Shown);
            Assert.AreEqual(-27f, _root.GetComponentsInChildren<RectTransform>(true).First(one => one.name == "PlaceTable").offsetMax.y);
            StringAssert.Contains("\nFuel for this trip is already spent.\n", Card);
            StringAssert.DoesNotContain("short", Card);
            StringAssert.DoesNotContain("Trade there", Card);
            StringAssert.EndsWith("\nUnder way\nOpen the plan", Card);
            Map.Pick(pick => pick.PickHere());
            StringAssert.StartsWith("The chart starts here · Belt trading port, Ceres\nCeres Freeport\n", Card);

            frame["ship"]["voyage"] = JsonNode.Null;
            frame["ship"]["berth_state"] = JsonNode.FromString("free_flight");
            _trade.ApplyPortTradeFeed(frame);
            StringAssert.StartsWith("The ship is in free flight. Figures from Ceres Freeport, with a full hold.\n", Map.DossierSnapshot);
        }

        [Test]
        public void TheLineBesideTheTabsHasTheShipAndItsHold()
        {
            Show(Own());
            string Line() => Map.Chart.Shown.Split('\n').Last();
            // In CI a letter is 8 wide, so the port in the title is the first to go.
            Assert.AreEqual("DRAY · HOLD EMPTY", Line());
            Holds(Bought("metals", 67, 20_000));
            Assert.AreEqual("DRAY · HOLD 67/100 T", Line());
            _trade.ApplyPortTradeFeed(Frame(Ship(hold: "{}").Replace(@"""class"":""Dray""", @"""class"":""Dray-P"",""unit"":""tacsim.unit.dray_p""")));
            Assert.AreEqual("DRAY-P · HOLD UNKNOWN", Line());
            var letters = new FontFile("IBMPlexSansCondensed-SemiBold");
            Assert.Less(letters.Width("FROM CERES FREEPORT · DRAY-P · HOLD EMPTY", 11), 285, "at the smallest window it has room whole");
        }

        // ---- What trades there ------------------------------------------------------------------------------

        [Test]
        public void AnEmptyHoldGetsACountAndNoName_AndTheLinkShowsExactlyThoseGoods()
        {
            Show(Own(), "stickney");
            var goods = TacSimSpreads.Runs(_trade, true, null, TacSimSpreadOrder.ByGood).Where(run => run.To == "stickney").Select(run => run.Good).Distinct().ToList();
            Assert.Greater(goods.Count, 1);
            StringAssert.EndsWith($"| {goods.Count} goods gain there", Row("stickney"));
            StringAssert.Contains($"Trade there\n{goods.Count} goods gain there\n", Card);
            foreach (string good in goods) StringAssert.DoesNotContain(TacSimTradeWords.NameOf(_trade, good, null, false), Map.Places.List.Shown);
            // A press on the count leads there, and does not pick the row of another port.
            ChartRig.Wait();
            Map.Places.List.Table.LinkOf("stickney", $"{goods.Count} goods gain there").onClick.Invoke();
            Assert.IsFalse(Map.IsOpen);
            Assert.AreEqual("stickney", Map.SelectedPortId);
            CollectionAssert.AreEquivalent(goods, _hud.Spreads.Runs.Select(run => run.Good).Distinct());
            foreach (var run in _hud.Spreads.Runs) Assert.AreEqual(("ceres", "stickney"), (run.From, run.To));
        }

        [Test]
        public void OneGoodAndNoneHaveTheirWords()
        {
            // Two flights more: to Voltaire, where one good gains, and to a port without a price.
            Show(Own(chart =>
            {
                foreach (var (to, venue) in new[] { ("Voltaire Anchorage", "deimos"), ("Isidis Concession", "isidis") })
                {
                    var route = RouteOf(chart, "stickney").Clone();
                    (route["to"], route["venue"]) = (JsonNode.FromString(to), JsonNode.FromString(venue));
                    chart["routes"].Add(route);
                }
            }), "isidis");
            int Goods(string port) => TacSimSpreads.Runs(_trade, true, null, TacSimSpreadOrder.ByGood).Where(run => run.To == port).Select(run => run.Good).Distinct().Count();
            foreach (string port in new[] { "luna", "stickney", "deimos", "isidis" }) StringAssert.EndsWith($"| {TacSimChartWords.Gains(Goods(port))}", Row(port));
            CollectionAssert.Contains(new[] { Goods("luna"), Goods("stickney"), Goods("deimos") }, 1, "one of them has one good");
            Assert.AreEqual(0, Goods("isidis"));
            StringAssert.Contains("Trade there\nno gain there\n", Card);
            Assert.IsNull(Map.Places.List.Table.LinkOf("isidis", "no gain there"));
        }

        [Test]
        public void CargoSaysWhatItBrings_AndTheGainOnlyWhenAllOfItWasBought()
        {
            Show(Own(), "stickney");
            long bid = Bid("stickney", "metals"), moon = Bid("luna", "metals");
            Assert.AreNotEqual(bid, moon);
            long cost = (bid + moon) / 2L;
            Holds(Bought("metals", 10, cost));
            string Whole(long minor) => TacSimKitWords.Credits(100L * TacSimTradeAndShipState.RoundHalfUp(minor / 100.0));
            string Gain(long minor) => TacSimTradeWords.Signed(100L * TacSimTradeAndShipState.RoundHalfUp(minor / 100.0));
            StringAssert.EndsWith($"| {Gain(10 * (bid - cost))} | about {Whole(10 * bid)}", Row("stickney"));
            StringAssert.EndsWith($"| {Gain(10 * (moon - cost))} | about {Whole(10 * moon)}", Row("luna"));
            Assert.AreEqual((TacSimKitInk.Gain, TacSimKitInk.Loss), bid > moon ? (InkOf("stickney"), InkOf("luna")) : (InkOf("luna"), InkOf("stickney")), "the sign says it, and the color too");
            StringAssert.Contains($"Your cargo there about {Whole(10 * bid)} {Gain(10 * (bid - cost))}\n{(bid > cost ? "over" : "under")} cost, before fuel · 10 t of metal concentrate, at {TacSimKitWords.Credits(bid)} a tonne\n", Card);
            StringAssert.DoesNotContain("gain there", Map.DossierSnapshot);

            // A part of it has a price that nobody knows, and then it was mined: only the sum.
            foreach (var lot in new[] { FullHoldFeed.Held("metals", 10, null), FullHoldFeed.Held("metals", 10, 0, source: "mined"), FullHoldFeed.Held("metals", 10, cost, source: "mixed") })
            {
                Holds(lot);
                StringAssert.EndsWith($"| about | {Whole(10 * bid)}", Row("stickney"));
                StringAssert.Contains($"Your cargo there about {Whole(10 * bid)}\n10 t of metal concentrate", Card);
                StringAssert.DoesNotContain("before fuel", Card);
            }
            // Bought and mined together.
            Holds(Bought("metals", 10, cost), FullHoldFeed.Held("volatiles", 5, null));
            StringAssert.Contains("| about | ", Row("stickney"));

            // Ore that was partly bought and partly mined has an average cost that is right, and still no gain over what was paid.
            var ore = Frame(Ship());
            ore["market_bulletins"]["by_good"]["metal_ore"] = JsonNode.Parse(@"[{""venue"":""stickney"",""port_id"":""stickney"",""port_name"":""Stickney Yards"",""best_bid_minor"":7000,""best_bid_qty"":240,""is_current_port"":false}]");
            FullHoldFeed.Load(ore, 100, FullHoldFeed.Held("metal_ore", 10, 3_000, source: "mixed"));
            _trade.ApplyPortTradeFeed(ore);
            StringAssert.EndsWith("| about | 700 cr", Row("stickney"));

            Holds(Bought("ammo_ball_762", 5, 100));
            StringAssert.EndsWith("| no buyer there", Row("stickney"));
            StringAssert.Contains("\nYour cargo there no buyer\n", Card);
        }

        private TacSimKitInk InkOf(string venue) => TacSimChartRows.Of(StateNow(), false, new TacSimChartTrades(StateNow()).Of, _ => { }, _ => { }).First(row => row.Key == venue).Cells.Last().Ink;
        private TacSimChartState StateNow() => new TacSimChartState { View = PortSectionView.Loading, Frame = Map.CurrentFrame, Pick = Map.Picked, Surveys = Map.Surveys, Desk = Map.Desk, Trade = _trade, Hud = _hud, Journal = _hud.QuestJournal };

        private static long Bid(string port, string good) => Bulletin("ceres")["by_good"][good].AsArray().First(row => row.Str("venue") == port).Long("best_bid_minor");

        [Test]
        public void MoreThanThePortTakesIsSoldInPart_AndTheCardSaysSo()
        {
            Show(Own(), "stickney");
            long takes = Bulletin("ceres")["by_good"]["metals"].AsArray().First(row => row.Str("venue") == "stickney").Long("best_bid_qty");
            var frame = Frame(Ship());
            FullHoldFeed.Load(frame, 100_000, Bought("metals", (int)takes + 7, 100));
            _trade.ApplyPortTradeFeed(frame);
            StringAssert.Contains($"{TacSimTradeWords.Count(takes)} t of metal concentrate, all that the port takes, at ", Card);
        }

        [Test]
        public void WithoutABulletinThereAreNoPrices_AndTheChartOfAnotherPortTellsNoTrade()
        {
            var frame = Frame(Ship());
            frame["market_bulletins"] = JsonNode.Null;
            var trade = new TacSimTradeAndShipState();
            _hud.BindTradeState(trade);
            trade.ApplyPortTradeFeed(frame);
            Show(Own(), "stickney");
            StringAssert.EndsWith("| no prices yet", Row("stickney"));
            StringAssert.EndsWith("| no market", Row("ahuna"));
            StringAssert.DoesNotContain("Trade there", Card);
            trade.ApplyPortTradeFeed(Frame(Ship("stickney_port")));
            StringAssert.EndsWith("| –", Row("luna"));
        }

        // ---- The cards --------------------------------------------------------------------------------------

        [Test]
        public void TheCardOfAPort_FromTheTop()
        {
            PassageFeed.Need("stickney", 50, 5, 356_451);
            Show(Own(), "stickney");
            StringAssert.StartsWith(string.Join("\n", "Shipyard on Phobos, Mars", "Stickney Yards", "3.70 AU · signal 1 min 17 s one way (30 min 46 s of game time)", "Fuel 60 of 50 t", "Provisions 40 of 5 crew-days Hold 0/100 t",
                "Launch window, with a full hold", "Now 5 h 21 min · 56 t", "Fastest 3 h 16 min · 36 t in 11 d 6 h (270 game days)", "Slowest today", "Trade there"), Card);
            var about = Map.CurrentFrame.FindPlace("stickney").About;
            StringAssert.Contains($"\n{about.About}\n{about.Why}\n", Card);
        }

        [Test]
        public void UntilThePassageIsHereTheChartSaysWhatTheFlightTakes_AndNeverForASite()
        {
            // The server clears the ship, and its answer for the flight has not come.
            var ports = TacSimPassages.AnswersForTests;
            TacSimPassages.AnswersForTests = (trade, query) =>
            {
                var answer = ports(trade, query);
                if (query.ContainsKey("to")) answer["passage"] = JsonNode.Parse(@"{""plan_blocked_text"":""Rig 1 is out."",""can_depart"":false}");
                return answer;
            };
            _trade.ApplyPortTradeFeed(Frame(Ship(hold: EmptyHold.Replace(@"""tank_kg"":60000", @"""tank_kg"":5000"))));
            Show(Own(), "stickney");
            StringAssert.Contains("\nFuel 5 of 50 t · 45 t short\nProvisions 40 of 5 crew-days Hold 0/100 t\n", Card);
            Map.Pick(pick => pick.PickPort("rheasilvia"));
            StringAssert.DoesNotContain("Fuel", Card);
            StringAssert.DoesNotContain("Provisions", Card);
            StringAssert.Contains("\nRig 1 is out.\n", Card);
        }

        [Test]
        public void ThreeRowsOfTheWindow_AndTheLeastFuelOnlyOnADayOfItsOwn()
        {
            Show(Own(), "luna");
            StringAssert.Contains("Now 4 h 35 min · 49 t\nFastest 3 h 52 min · 42 t in 3 d 13 h (85 game days)\nSlowest 5 h 32 min · 58 t in 12 d 19 h (307 game days)\n", Card);
            StringAssert.DoesNotContain("Least fuel", Card);
            Map.ApplyChartFrame(Own(chart => chart["window"].AsArray().First(one => one.Str("to") == "Aitken Highport")["cheapest"] = JsonNode.Parse(@"{""offset_days"":120,""total_s"":400000,""burn_t"":38}")));
            StringAssert.Contains("\nLeast fuel: 38 t in 5 d 0 h (120 game days), 4 h 38 min.\n", Card);
            // The sky stands still, or a site on this body.
            Map.Pick(pick => pick.PickPort("ahuna"));
            StringAssert.Contains("\nLaunch window\nThe same every day: 4 min, 1 t.\n", Card);
            Assert.AreEqual("Mining ground, ice volcano\nAhuna Flank", string.Join("\n", Card.Split('\n').Take(2)));
            StringAssert.DoesNotContain("AU", Card);
        }

        [Test]
        public void APortWithoutARouteSaysSo_AndHasNoFoot()
        {
            Show(Own(), "isidis");
            StringAssert.StartsWith("Treaty enclave on Mars\nIsidis Concession\n3.70 AU · signal 1 min 17 s one way (30 min 46 s of game time)\nA landing field on the plains of Isidis", Card);
            StringAssert.Contains("\nThe tank farm buys reaction mass.", Card);
            StringAssert.EndsWith("\nNo route from here.", Card);
            Assert.AreEqual("No route from here", Map.DepartButtonLabelSnapshot);

            // A server of before does not say what it is.
            Show(Own(chart => chart.AsObject().Remove("other_ports")), "isidis");
            Assert.AreEqual("Mars\nIsidis Concession\n3.70 AU · signal 1 min 17 s one way (30 min 46 s of game time)\nNo route from here.", Card);
        }

        [Test]
        public void ABodyListsItsPlaces_AndALinkPicksOne()
        {
            Show(Own());
            Map.Pick(pick => pick.PickBody("mars", whole: true));
            StringAssert.StartsWith("A body with 3 places\nMars\n3.70 AU · signal 1 min 17 s one way (30 min 46 s of game time)\nIsidis Concession port · no route\nStickney Yards port\nVoltaire Anchorage port · no route\n", Card);
            StringAssert.Contains("\nOne orbit in 28 d 15 h (687 game days). Moons: Deimos and Phobos.", Card);
            StringAssert.DoesNotContain("No route from here.", Card);
            ChartRig.Wait();
            Map.Places.Card.Frame.LinkOf("Stickney Yards").onClick.Invoke();
            Assert.AreEqual("stickney", Map.SelectedPortId);
            Map.SelectBody("juno");
            Assert.AreEqual("A body with no port\nJuno\n4.54 AU · signal 1 min 34 s one way (37 min 45 s of game time)\n2.15 AU from the Sun · longitude 113.7 · latitude -10.0\nOne orbit in 66 d 12 h (1,596 game days).\nNo route from here.", Card);
        }

        [Test]
        public void TheChartOpensOnThePlaceWhereItIsOf()
        {
            Show(Own());
            var here = Map.CurrentFrame.Vantage.About;
            Assert.AreEqual($"You are here · Belt trading port, Ceres\nCeres Freeport\n{here.About}\n{here.Why}", Card);
            // The player stands at Stickney, and the chart is of the port where the ship lies.
            _trade.ApplyPortTradeFeed(Frame(Ship(), venue: "stickney"));
            StringAssert.StartsWith("The ship lies here · Belt trading port, Ceres\n", Card);
        }

        [Test]
        public void SeveralLegsAndTheStraightWayHaveALine_AndTheDutyToo()
        {
            var answers = TacSimPassages.AnswersForTests;
            TacSimPassages.AnswersForTests = (trade, query) =>
            {
                var answer = answers(trade, query);
                if (query.ContainsKey("to")) answer["passage"]["duty_estimate_text"] = JsonNode.FromString("20.00cr");
                return answer;
            };
            Show(Own(chart => RouteOf(chart, "stickney")["legs"] = JsonNode.Parse(@"[{""from"":""ceres"",""to"":""vesta""},{""from"":""vesta"",""to"":""deimos""},{""from"":""deimos"",""to"":""phobos""}]")), "stickney");
            StringAssert.Contains("\nDuty about 20.00cr.\nBy Vesta and Deimos, 3 legs. The straight way: 5 h 20 min, 65 t.\n", Card);
            Map.Pick(pick => pick.PickPort("luna"));
            StringAssert.DoesNotContain("straight way", Card);
        }

        // ---- The ground of a site ---------------------------------------------------------------------------

        private static JsonNode Ground(string body, string venue, string survey)
        {
            var frame = ScreenStage.Fixture("site/body_ground.json");
            var site = frame["ground"]["sites"][0].Clone();
            (site["venue"], site["survey"]) = (JsonNode.FromString(venue), JsonNode.FromString(survey));
            frame["ground"]["body"] = JsonNode.FromString(body);
            frame["ground"]["sites"] = JsonNode.NewArray();
            frame["ground"]["sites"].Add(site);
            return frame;
        }

        [Test]
        public void TheGroundOfASiteOnAnotherBodyIsAskedForByItsBody_AndAnswersStandWhole()
        {
            var asked = new List<string>();
            Map.Surveys.Ask = body =>
            {
                asked.Add(body);
                return true;
            };
            Show(Own());
            CollectionAssert.IsEmpty(asked, "nobody asks for a row");
            Map.Pick(pick => pick.PickPort("rheasilvia"));
            CollectionAssert.AreEqual(new[] { "vesta" }, asked);
            StringAssert.DoesNotContain("Ground\n", Card);
            Map.Surveys.Take(Ground("vesta", "rheasilvia", "metals fair"), null);
            StringAssert.Contains("\nGround\nmetals fair\n16 open · Your readings: none.\n", Card);
            var about = Map.CurrentFrame.FindPlace("rheasilvia").About;
            StringAssert.Contains($"\nSlowest today\n{about.About}\n{about.Why}\nGround\n", Card);

            (string Body, string Venue)? opened = null;
            Map.OnOpenGroundChartRequested += (body, venue) => opened = (body, venue);
            ChartRig.Press(Map, TacSimChartActs.GroundId);
            Assert.AreEqual(("vesta", "rheasilvia"), opened);
            Assert.IsFalse(Map.IsOpen);
        }

        [Test]
        public void ARefusedSurveyStandsWhole_AndItsGroundHasNoChart()
        {
            Map.Surveys.Ask = _ => true;
            Show(Own(), "rheasilvia");
            Assert.IsNotNull(Map.ButtonOf(TacSimChartActs.GroundId));
            Map.Surveys.Take(RecordedPortServer.Object(("title", JsonNode.FromString("The Registry has no survey of vesta."))), null);
            StringAssert.Contains("\nGround\nThe Registry has no survey of vesta.\n", Card);
            Assert.IsNull(Map.ButtonOf(TacSimChartActs.GroundId));
        }

        // ---- The quest --------------------------------------------------------------------------------------

        private void Quest(string entry, params string[] met) =>
            _hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, entry, met.Length) })));

        [Test]
        public void ThePlaceOfTheQuestIsMarkedInItsRowAndItsCard_AndLeadsToTheDeparture()
        {
            Quest(QuestFrames.Mining);
            Show(Own(), "ahuna");
            Assert.AreEqual("ahuna", Map.QuestDestinationPortId);
            StringAssert.StartsWith("Mining ground, ice volcano · the quest's place\n◆ Ahuna Flank\n", Card);
            StringAssert.Contains("\n◆ Prep: ", Card);
            Assert.AreEqual(TacSimKitKind.Way, Map.ButtonOf(TacSimChartActs.DepartureId).Kind);
            Map.Pick(pick => pick.PickPort("stickney"));
            StringAssert.DoesNotContain("◆", Card);
            Assert.AreEqual(TacSimKitKind.Normal, Map.ButtonOf(TacSimChartActs.DepartureId).Kind);
            var rows = TacSimChartRows.Of(QuestState("ahuna"), false, _ => default, _ => { }, _ => { });
            CollectionAssert.AreEqual(new[] { "ahuna" }, rows.Where(row => row.IsOfQuest).Select(row => row.Key));
            Assert.AreEqual(TacSimKitInk.Quest, rows.First(row => row.Key == "ahuna").Cells[0].Ink);
        }

        private TacSimChartState QuestState(string port)
        {
            var state = StateNow();
            state.QuestPort = port;
            return state;
        }

        [Test]
        public void AQuestWithoutARowHasALineOverTheTable()
        {
            Quest(QuestFrames.Metals, "buy_metals");
            _trade.ApplyPortTradeFeed(Frame(Ship("ahuna_port", state: "settled"), venue: null));
            Show(Own(chart => FromAhuna(chart)));
            Assert.AreEqual("stickney", Map.QuestDestinationPortId);
            StringAssert.StartsWith("The quest goes on at Stickney Yards. No route goes there from here.\n", Map.DossierSnapshot);
            // At its own port it has a row or the card.
            _trade.ApplyPortTradeFeed(Frame(Ship()));
            Map.ApplyChartFrame(Own());
            StringAssert.DoesNotContain("The quest goes on at", Map.DossierSnapshot);
        }

        // ---- Without a chart, and the words -----------------------------------------------------------------

        [Test]
        public void WithoutAChartTheTableSaysWhy_AndThereIsNoCard()
        {
            Map.SetOpen(true);
            int asked = 0;
            Map.OnRefreshChartRequested += () => asked++;
            foreach (var (state, words, again) in new[] { (PortSectionState.Loading, null, false), (PortSectionState.NoAnswer, TacSimSolarSystemMap.NoAnswer, true), (PortSectionState.Refused, "No lane is loaded on this server, so there is no sky to chart.", true) })
            {
                Map.Tell(state, words);
                if (words != null) StringAssert.Contains(words, Map.DossierSnapshot);
                Assert.AreEqual(string.Empty, Card);
                Assert.AreEqual(again, Map.DossierSnapshot.Contains(TacSimKitList.TryAgain));
            }
            ChartRig.Wait();
            Map.GetComponentsInChildren<Button>(true).First(button => button.name == "ListTryAgain" && button.gameObject.activeInHierarchy).onClick.Invoke();
            Assert.AreEqual(1, asked);
        }

        [Test]
        public void NoWordOfTheClientPraisesAPortOrGivesTheShipASex()
        {
            Quest(QuestFrames.Metals);
            Show(Own());
            var words = new List<string>();
            foreach (string port in new[] { null, "stickney", "luna", "isidis", "ahuna", "rheasilvia" })
            {
                if (port != null) Map.Pick(pick => pick.PickPort(port));
                words.AddRange(Map.DossierSnapshot.Split('\n').Concat(Map.Chart.Shown.Split('\n')));
            }
            var said = Map.CurrentFrame.Places.Where(place => place.About != null).SelectMany(place => new[] { place.About.About, place.About.Why }).ToList();
            foreach (string line in words.Except(said))
                foreach (string word in new[] { "best", "her", "she", "rtt", "cheapest", "worst", "weapon" })
                    Assert.IsFalse(line.ToLowerInvariant().Split(' ', '.', ',', '(', ')').Contains(word), $"\"{word}\" in \"{line}\"");
        }
    }
}
