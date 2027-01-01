using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>Faults of the desks, the star chart and the shell from docs/design/53a, by their B number.</summary>
    [TestFixture]
    public sealed class TacSimDeskAndChartFixTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            TacSimSecondPress.DropWaiting();
            _root = new GameObject("DeskFixTests");
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
            var es = Object.FindAnyObjectByType<EventSystem>();
            if (es != null) Object.DestroyImmediate(es.gameObject);
        }

        /// <summary>A file that the web client's tests read too.</summary>
        private static string WebFixture(string folder, string name)
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                string path = Path.Combine(dir, "web", "src", "lib", "fixtures", folder, name);
                if (File.Exists(path)) return File.ReadAllText(path);
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail($"{name} was not found above the test directory");
            return string.Empty;
        }

        private static T Part<T>(object of, string name) where T : class =>
            of.GetType().GetField(name, Hidden)?.GetValue(of) as T;

        private Button Named(string label) => _root.GetComponentsInChildren<Button>(true)
            .FirstOrDefault(b => b.GetComponentInChildren<Text>(true)?.text == label);

        private TacSimHudController BuildHud(out TacSimTradeAndShipState trade)
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            trade = new TacSimTradeAndShipState();
            hud.BindTradeState(trade);
            trade.ApplyPortTradeFeed(JsonNode.Parse(WebFixture("port", "port_trade.json")));
            hud.SolarMap.ApplyChartFrame(TacSimSolarChartFrame.FromJson(JsonNode.Parse(WebFixture("chart", "sky_chart.json"))));
            return hud;
        }

        [Test]
        public void B323_NobodyDepartsForAPortThatNobodyPicked_NorForABelt()
        {
            var map = BuildHud(out var trade).SolarMap;
            var sent = ChartRig.AddedBy(map);
            // Nobody picked a port, so no ship leaves for one (B-338).
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
            Assert.IsNull(map.ButtonOf(TacSimChartActs.DepartId));
            ChartRig.Depart(map);
            CollectionAssert.IsEmpty(sent);
            map.SelectBody("phobos");
            Assert.AreEqual(TacSimRunWords.Add, map.DepartButtonLabelSnapshot);
            // The server's frame names the port "Stickney Yards" and gives its id beside that.
            Assert.IsTrue(map.IsDepartButtonInteractable);
            ChartRig.Press(map, TacSimChartActs.DepartId);
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney" }, sent);

            // A belt is no port: no other place near it stands in for it.
            map.SelectOrbitalCluster("ceres_halo");
            Assert.IsNull(map.SelectedPortId);
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
            Assert.IsFalse(map.IsDepartButtonInteractable);
            ChartRig.Depart(map);
            Assert.AreEqual(1, sent.Count);

            // The player boards. The server's chart then names another port, but the ship did not move.
            map.ApplyChartFrame(ChartFromStickney());
            Assert.AreEqual("ceres_halo", map.SelectedClusterId);
            ChartRig.Depart(map);
            Assert.AreEqual(1, sent.Count);
        }

        /// <summary>The pills show the voyage with the arrival of the sailing desk, so the buttons below them must mean the same one.</summary>
        [Test]
        public void TheButtonsOfTheChartsAskForTheVoyageThatIsPickedOnTheSailingDesk()
        {
            var hud = BuildHud(out var trade);
            var sent = ChartRig.AddedBy(hud.SolarMap);
            hud.GroundChart.OnCommandRequested += sent.Add;
            hud.GroundChart.OnAddToPlanRequested += (order, venue) => sent.Add($"{order} under {venue}");
            trade.SelectedDestinationPort = "stickney";
            trade.Passages.Arrive = "+8h";
            hud.SolarMap.SelectBody("phobos");
            ChartRig.Depart(hud.SolarMap);
            hud.GroundChart.SelectSite("stickney", string.Empty);
            hud.GroundChart.DispatchPlanPassage();
            hud.GroundChart.DispatchQueueDepart();
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney arrive=+8h", "+ship/plan stickney arrive=+8h", "+ship/order depart stickney arrive=+8h under stickney" }, sent);

            // An hour of the clock goes with the next departure alone, and behind another one neither chart adds it.
            var answers = TacSimPassages.AnswersForTests;
            TacSimPassages.AnswersForTests = (of, query) =>
            {
                // The sample server knows spans alone.
                var spans = query.Clone();
                if (query.Str("arrive") == "18:30") spans["arrive"] = JsonNode.FromString("+8h");
                return answers(of, spans);
            };
            trade.Passages.Arrive = "18:30";
            ChartRig.Depart(hud.SolarMap);
            hud.GroundChart.DispatchQueueDepart();
            Assert.AreEqual(5, sent.Count);
            hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, HullsFeed.Step(1, "out", HullsFeed.Depart("luna"), "ceres"))));
            hud.SolarMap.Places.Follow();
            Assert.AreEqual(TacSimHudController.HourOfALaterOne, hud.SolarMap.Places.Acts.Depart.Reason);
            ChartRig.Depart(hud.SolarMap);
            hud.GroundChart.DispatchQueueDepart();
            Assert.AreEqual(5, sent.Count);
        }

        /// <summary>The trade feed while the ship is at a port, or under way when no port is given.</summary>
        private static void ShipFeed(TacSimTradeAndShipState trade, string port) =>
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""hull_id"": ""#411"", " + (port != null
                ? @"""docked"": true, ""voyage"": null, ""port"": """ + port + @""" } }"
                : @"""docked"": false, ""berth_state"": ""under_way"", ""voyage"": { ""status"": ""under_way"" } } }")));

        private static void Sail(TacSimTradeAndShipState trade, string to)
        {
            ShipFeed(trade, null);
            ShipFeed(trade, to);
        }

        private static TacSimSolarChartFrame ChartFromCeres() =>
            TacSimSolarChartFrame.FromJson(JsonNode.Parse(WebFixture("chart", "sky_chart.json")));

        /// <summary>From Stickney the server lists Ceres Freeport too, after the first site on Ceres.</summary>
        private static TacSimSolarChartFrame ChartFromStickney()
        {
            var frame = ChartFromCeres();
            frame.Vantage.Port = "Stickney Yards";
            frame.Vantage.Body = "phobos";
            frame.Routes.RemoveAll(r => r.Venue == "stickney");
            frame.Routes.Add(new SolarChartRoute { To = "Ceres Freeport", Venue = "ceres", Body = "ceres" });
            return frame;
        }

        [Test]
        public void B338_APickMeansThePortItselfAndEndsWithTheTrip()
        {
            var map = BuildHud(out var trade).SolarMap;
            var sent = ChartRig.AddedBy(map);
            ShipFeed(trade, "stickney_port");
            map.ApplyChartFrame(ChartFromStickney());
            // Both Ahuna Flank and Ceres Freeport are on Ceres, and Ahuna Flank is listed first.
            map.SelectBody("ceres");
            StringAssert.Contains("CERES FREEPORT", map.DossierSnapshot.ToUpperInvariant());
            ChartRig.Depart(map);
            CollectionAssert.AreEqual(new[] { "+ship/order depart ceres" }, sent);

            // The ship arrives, and the player opens the chart again.
            Sail(trade, "ceres_port");
            map.ApplyChartFrame(ChartFromCeres());
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
            // Neither the body that the ship is at nor a quest that leads to this port names another one.
            map.SelectBody("ceres");
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
            map.FocusPort("ceres");
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
            ChartRig.Depart(map);
            Assert.AreEqual(1, sent.Count);
            map.SelectBody("vesta");
            map.ApplyChartFrame(ChartFromCeres());
            ChartRig.Depart(map);
            Assert.AreEqual("+ship/order depart rheasilvia", sent[1]);
            // The chart of a player who boards can name another port, but the ship did not move.
            map.ApplyChartFrame(ChartFromStickney());
            Assert.AreEqual(TacSimRunWords.Add, map.DepartButtonLabelSnapshot);
            // After the trip a chart that names the same port as before does not bring the pick back.
            Sail(trade, "vesta_port");
            map.ApplyChartFrame(ChartFromStickney());
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
            map.ApplyChartFrame(ChartFromCeres());

            // A quest focuses a port while the chart is still the one from before the trip.
            map.FocusPort("stickney");
            map.ApplyChartFrame(ChartFromStickney());
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
            map.FocusPort("stickney");
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
            map.ApplyChartFrame(ChartFromCeres());
            Assert.AreEqual(TacSimRunWords.Add, map.DepartButtonLabelSnapshot);
            ChartRig.Depart(map);
            Assert.AreEqual("+ship/order depart stickney", sent[2]);
        }

        /// <summary>The same with a press on a row, with a link of a card and with a name in the sky: none of them comes back after the trip.</summary>
        [Test]
        public void B338_APressInTheChartEndsWithTheTripToo()
        {
            var map = BuildHud(out var trade).SolarMap;
            ShipFeed(trade, "ceres_port");
            map.SetOpen(true);
            foreach (var press in new Action[]
            {
                () => map.Places.List.Table.OpenOf("luna").onClick.Invoke(),
                () =>
                {
                    map.Pick(pick => pick.PickBody("mars", whole: true));
                    ChartRig.Wait();
                    map.Places.Card.Frame.LinkOf("Stickney Yards").onClick.Invoke();
                },
                () =>
                {
                    var sky = (TacSimChartSky)map.SkyView;
                    sky.PressAt(sky.Names.First(name => name.Mark.Key == "earth").Box.center);
                },
            })
            {
                map.ApplyChartFrame(ChartFromCeres());
                ChartRig.Wait();
                press();
                Assert.AreEqual(TacSimRunWords.Add, map.DepartButtonLabelSnapshot);
                Sail(trade, "ceres_port");
                Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
                map.ApplyChartFrame(ChartFromCeres());
                Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
                Assert.AreEqual(TacSimChartPicks.Here, map.Picked.Kind);
            }
        }

        [Test]
        public void B473_ALotThatIsSoldOnlyWholeIsOfferedWholeAndNoPlanTakesAPartOfIt()
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            var trade = new TacSimTradeAndShipState();
            hud.BindTradeState(trade);
            var bought = new List<string>();
            hud.OnCommandSubmitted += bought.Add;
            void Feed(int bidQty) => trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"", ""balance_minor"": 5000000, ""listings"": [
                { ""id"": 90, ""side"": ""ask"", ""good"": ""metals"", ""available_qty"": 40, ""unit_price_minor"": 1500, ""is_exact_lot"": true },
                { ""id"": 80, ""side"": ""ask"", ""good"": ""propellant"", ""available_qty"": 40, ""unit_price_minor"": 3000, ""is_exact_lot"": true },
                { ""id"": 65, ""side"": ""ask"", ""good"": ""propellant"", ""available_qty"": 5000, ""unit_price_minor"": 4000, ""is_exact_lot"": false }],
                ""ship"": { ""hull_id"": ""#411"", ""docked"": true, ""port"": ""ceres_port"", ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                    ""cargo_l"": 0, ""cargo_limit_l"": 120000, ""tank_kg"": 10000, ""tank_limit_kg"": 80000, ""items"": [] } },
                ""market_bulletins"": { ""by_good"": { ""metals"": [{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"",
                    ""best_bid_minor"": 31000, ""best_bid_qty"": " + bidQty + @" }] } } }"));
            Feed(10);
            trade.SelectedTradeQuantity = 10;
            hud.OpenTradeAndSailingModal("EXCHANGE", false);

            StringAssert.Contains(" | sold whole · Stickney 310, takes 10 · #90 | ", SaleRig.Row(hud, 90));
            Assert.IsFalse(SaleRig.Amount(hud, 90)?.IsShown ?? false, "there is no amount to pick");
            Assert.IsTrue(SaleRig.Amount(hud, 65).IsShown);
            Assert.AreEqual("Buy 40 600 cr", SaleRig.Act(hud, 90).Says);
            SaleRig.Press(hud, 90);
            CollectionAssert.IsEmpty(bought, "the first press shows the total");
            Assert.AreEqual("Confirm 600 cr", SaleRig.Act(hud, 90).Says);
            SaleRig.Press(hud, 90);
            Assert.AreEqual("Buy 10 400 cr", SaleRig.Act(hud, 65).Says);
            SaleRig.Press(hud, 65);
            SaleRig.Press(hud, 65);
            CollectionAssert.AreEqual(new[] { "+market/buy #90=40 go max=60000", "+market/buy #65=10 go max=40000" }, bought);

            // A plan sets its own amount: the cheaper fuel is no use to it, and a run needs a bid for the whole lot.
            Assert.AreEqual(65UL, trade.ComputeDockedTurnaroundPlan().FuelBuy.Ask.ListingId);
            Assert.IsTrue(trade.TryComputeRouteSupplyTopUps(50, 0, "Stickney", out var topUp));
            Assert.AreEqual(65UL, topUp.Fuel.Ask.ListingId);
            // What those 40 t cost at that ask.
            Assert.AreEqual(160_000L, trade.EstimateRouteSupplyReserveMinor(50, 0));
            var vendor = typeof(TacSimGameCoordinator).GetMethod("FindBestVendorAskListing", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.AreEqual(65UL, ((MarketListingRow)vendor.Invoke(null, new object[] { trade.Listings, "propellant", "" })).ListingId);
        }

        [Test]
        public void B466_AClosedChartIsDrawnOnceWhenItOpensAndNotOnEachTradeUpdate()
        {
            var map = BuildHud(out var trade).SolarMap;
            map.SelectBody("phobos");
            int Drawn() => map.Drawings;
            void Trade(string voyage) => trade.ApplyPortTradeFeed(JsonNode.Parse(
                WebFixture("port", "port_trade.json").Replace(@"""voyage"": null", @"""voyage"": " + voyage)));

            int before = Drawn();
            Assert.Greater(before, 0);
            Assert.IsFalse(map.IsOpen);
            Trade(@"{ ""status"": ""under_way"", ""destination"": ""stickney"" }");
            Assert.AreEqual(before, Drawn(), "a closed chart is not drawn");
            map.SetOpen(true);
            Assert.AreEqual(before + 1, Drawn());
            Assert.AreEqual("Under way", map.DepartButtonLabelSnapshot);

            // Nothing new: the chart opens as it was. While it is open, it follows the trade.
            map.SetOpen(false);
            before = Drawn();
            map.SetOpen(true);
            Assert.AreEqual(before, Drawn());
            Trade("null");
            Assert.AreEqual("Pick a place first", map.DepartButtonLabelSnapshot);
        }

        [Test]
        public void B474_ThePaletteNamesBidsOnlyWhenABulletinListsThem()
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            var trade = new TacSimTradeAndShipState();
            hud.CommandPalette.BindTradeState(trade);
            hud.CommandPalette.SetActiveStage(TacSimActiveStage.StationWalk);
            string Sale(string bulletins)
            {
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"", ""listings"": []" + bulletins + @",
                    ""ship"": { ""hull_id"": ""#411"", ""docked"": true, ""port"": ""ceres_port"", ""stowage"": { ""cargo_kg"": 10000, ""cargo_limit_kg"": 100000,
                        ""items"": [{ ""good"": ""industrial_parts"", ""label"": ""Yard Fittings"", ""qty"": 10 }] } } }"));
                hud.CommandPalette.SetOpen(false);
                hud.CommandPalette.SetOpen(true);
                hud.CommandPalette.SetQuery("sell cargo");
                return hud.CommandPalette.GetFilteredSubtitlesSnapshot().FirstOrDefault(s => s.Contains("Yard Fittings"));
            }
            Assert.AreEqual("10t Yard Fittings — Reference prices at Ceres Freeport Exchange, no bid was read", Sale(""));
            Assert.AreEqual("10t Yard Fittings — Funded bids in the daily bulletin at Ceres Freeport Exchange", Sale(@",
                ""market_bulletins"": { ""by_good"": { ""industrial_parts"": [{ ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 20000, ""best_bid_qty"": 50 }] } }"));
        }

        [Test]
        public void B477_ADestroyedHudLetsGoOfTheTradeState()
        {
            var hud = BuildHud(out var trade);
            IEnumerable<object> Listeners() => new[] { "OnStateChanged", "OnTradeDeltasDetected" }
                .SelectMany(name => Part<Delegate>(trade, name)?.GetInvocationList() ?? new Delegate[0])
                .Select(d => d.Target);
            Assert.AreEqual(2, Listeners().Count(t => ReferenceEquals(t, hud)));
            // The headless engine calls no OnDestroy, so the test does.
            typeof(TacSimHudController).GetMethod("OnDestroy", Hidden).Invoke(hud, null);
            CollectionAssert.IsEmpty(Listeners().Where(t => ReferenceEquals(t, hud)));
        }
    }
}
