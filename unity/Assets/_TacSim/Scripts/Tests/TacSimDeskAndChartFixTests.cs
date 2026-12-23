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
        public void B323_TheDepartButtonNamesTheAnchorPortOfASelectedBelt()
        {
            var map = BuildHud(out var trade).SolarMap;
            var sent = new List<string>();
            map.OnCommandRequested += sent.Add;
            var depart = Part<Button>(map, "_departBtn");
            // The chart shows a route by itself. Nobody picked it, so no ship leaves for it (B-338).
            Assert.AreEqual("PICK A ROUTE FIRST", map.DepartButtonLabelSnapshot);
            Assert.IsFalse(depart.interactable);
            map.DispatchQueueDepart();
            CollectionAssert.IsEmpty(sent);
            map.SelectBody("phobos");
            Assert.AreEqual("QUEUE DEPART", map.DepartButtonLabelSnapshot);
            // The server's frame names the port "Stickney Yards" and gives its id beside that.
            Assert.IsTrue(depart.interactable);
            depart.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney" }, sent);

            // The belt's anchor is where the ship is. No other port on Ceres stands in for it.
            map.SelectOrbitalCluster("ceres_halo");
            Assert.AreEqual("AT ANCHOR PORT", map.DepartButtonLabelSnapshot);
            Assert.IsFalse(depart.interactable);
            map.DispatchQueueDepart();
            Assert.AreEqual(1, sent.Count);
            map.ApplyChartFrame(ChartFromStickney());
            map.SelectOrbitalCluster("ceres_halo");
            Assert.AreEqual("ANCHOR PORT (CERES)", map.DepartButtonLabelSnapshot);
            depart.onClick.Invoke();
            Assert.AreEqual("+ship/order depart ceres", sent[1]);

            // The player boards. The server's chart then names Ceres, but the ship is still at Stickney.
            ShipFeed(trade, "stickney_port");
            map.ApplyChartFrame(ChartFromCeres());
            Assert.AreEqual("ceres_halo", map.SelectedClusterId);
            Assert.AreEqual("QUEUE DEPART", map.DepartButtonLabelSnapshot);
            Assert.IsFalse(depart.interactable);
        }

        /// <summary>The trade feed while the ship is at a port, or under way when no port is given.</summary>
        private static void ShipFeed(TacSimTradeAndShipState trade, string port) =>
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""hull_id"": ""#411"", " + (port != null
                ? @"""docked"": true, ""voyage"": null, ""port"": """ + port + @""" } }"
                : @"""docked"": false, ""voyage"": { ""status"": ""under_way"" } } }")));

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
            var sent = new List<string>();
            map.OnCommandRequested += sent.Add;
            map.ApplyChartFrame(ChartFromStickney());
            // Both Ahuna Flank and Ceres Freeport are on Ceres, and Ahuna Flank is listed first.
            map.SelectBody("ceres");
            StringAssert.Contains("CERES FREEPORT", map.DossierSnapshot.ToUpperInvariant());
            map.DispatchQueueDepart();
            CollectionAssert.AreEqual(new[] { "+ship/order depart ceres" }, sent);

            // The ship arrives, and the player opens the chart again.
            Sail(trade, "ceres_port");
            map.ApplyChartFrame(ChartFromCeres());
            Assert.AreEqual("PICK A ROUTE FIRST", map.DepartButtonLabelSnapshot);
            // Neither the body that the ship is at nor a quest that leads to this port names another one.
            map.SelectBody("ceres");
            Assert.AreEqual("PICK A ROUTE FIRST", map.DepartButtonLabelSnapshot);
            map.FocusPort("ceres");
            Assert.AreEqual("PICK A ROUTE FIRST", map.DepartButtonLabelSnapshot);
            map.DispatchQueueDepart();
            Assert.AreEqual(1, sent.Count);
            map.SelectBody("vesta");
            map.ApplyChartFrame(ChartFromCeres());
            map.DispatchQueueDepart();
            Assert.AreEqual("+ship/order depart rheasilvia", sent[1]);
            // The chart of a player who boards can name another port, but the ship did not move.
            map.ApplyChartFrame(ChartFromStickney());
            Assert.AreEqual("QUEUE DEPART", map.DepartButtonLabelSnapshot);
            // After the trip a chart that names the same port as before does not bring the pick back.
            Sail(trade, "vesta_port");
            map.ApplyChartFrame(ChartFromStickney());
            Assert.AreEqual("PICK A ROUTE FIRST", map.DepartButtonLabelSnapshot);
            map.ApplyChartFrame(ChartFromCeres());

            // A quest focuses a port while the chart is still the one from before the trip.
            map.FocusPort("stickney");
            map.ApplyChartFrame(ChartFromStickney());
            Assert.AreEqual("PICK A ROUTE FIRST", map.DepartButtonLabelSnapshot);
            map.FocusPort("stickney");
            Assert.AreEqual("PICK A ROUTE FIRST", map.DepartButtonLabelSnapshot);
            map.ApplyChartFrame(ChartFromCeres());
            Assert.AreEqual("QUEUE DEPART", map.DepartButtonLabelSnapshot);
            map.DispatchQueueDepart();
            Assert.AreEqual("+ship/order depart stickney", sent[2]);
        }

        [Test]
        public void B473_ALotThatIsSoldOnlyWholeIsOfferedWholeAndNoPlanTakesAPartOfIt()
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            var trade = new TacSimTradeAndShipState();
            hud.BindTradeState(trade);
            var bought = new List<(ulong, int)>();
            hud.OnMarketBuyRequested += (r, qty, _) => bought.Add((r.ListingId, qty));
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

            Transform Row(int id) => _root.GetComponentsInChildren<Transform>(true).First(t => t.name == $"Listing_{id}");
            Button Part(int id, string text) => Row(id).GetComponentsInChildren<Button>(true)
                .First(b => b.name == text || (b.GetComponentInChildren<Text>(true)?.text ?? string.Empty).StartsWith(text));
            StringAssert.Contains("(sold whole)", Row(90).GetComponentsInChildren<Text>(true).Select(t => t.text).First(t => t.Contains("#90")));
            foreach (string step in new[] { "QtyDecBtn", "QtyIncBtn", "QtyMaxBtn" })
            {
                Assert.IsFalse(Part(90, step).interactable, step);
                Assert.IsTrue(Part(65, step).interactable, step);
            }
            Part(90, "BUY 40").onClick.Invoke();
            Part(65, "BUY 10").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { (90UL, 40), (65UL, 10) }, bought);

            // A plan sets its own amount: the cheaper fuel is no use to it, and a run needs a bid for the whole lot.
            Assert.AreEqual(65UL, trade.ComputeDockedTurnaroundPlan().FuelBuy.Ask.ListingId);
            Assert.IsTrue(trade.TryComputeRouteSupplyTopUps(50, 0, "Stickney", out var topUp));
            Assert.AreEqual(65UL, topUp.Fuel.Ask.ListingId);
            // The cargo load holds back what those 40 t cost at that ask.
            Assert.AreEqual(160_000L, trade.EstimateRouteSupplyReserveMinor(50, 0));
            var vendor = typeof(TacSimGameCoordinator).GetMethod("FindBestVendorAskListing", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.AreEqual(65UL, ((MarketListingRow)vendor.Invoke(null, new object[] { trade.Listings, "propellant", "" })).ListingId);
            Assert.IsFalse(trade.TryFindBestOutboundArbitrageForPort("stickney", out _));
            CollectionAssert.IsEmpty(trade.ComputeBulletinArbitrageOpportunities());
            Feed(50);
            Assert.IsTrue(trade.TryFindBestOutboundArbitrageForPort("stickney", out var run));
            Assert.AreEqual(40, run.LoadableQty);
            Assert.AreEqual(40, trade.ComputeBulletinArbitrageOpportunities().Single().Quantity);
        }

        [Test]
        public void B466_AClosedChartIsDrawnOnceWhenItOpensAndNotOnEachTradeUpdate()
        {
            var map = BuildHud(out var trade).SolarMap;
            map.SelectBody("phobos");
            var list = Part<Transform>(map, "_routeListRoot");
            GameObject[] Rows() => Enumerable.Range(0, list.childCount).Select(i => list.GetChild(i).gameObject).ToArray();
            void Trade(string voyage) => trade.ApplyPortTradeFeed(JsonNode.Parse(
                WebFixture("port", "port_trade.json").Replace(@"""voyage"": null", @"""voyage"": " + voyage)));

            var before = Rows();
            Assert.IsNotEmpty(before);
            Assert.IsFalse(map.IsOpen);
            Trade(@"{ ""status"": ""under_way"", ""destination"": ""stickney"" }");
            CollectionAssert.AreEqual(before, Rows(), "a closed chart keeps its rows");
            map.SetOpen(true);
            CollectionAssert.IsEmpty(before.Intersect(Rows()));
            Assert.AreEqual("UNDER WAY", map.DepartButtonLabelSnapshot);

            // Nothing new: the chart opens as it was. While it is open, it follows the trade.
            map.SetOpen(false);
            before = Rows();
            map.SetOpen(true);
            CollectionAssert.AreEqual(before, Rows());
            Trade("null");
            Assert.AreEqual("PICK A ROUTE FIRST", map.DepartButtonLabelSnapshot);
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

        private static MushServerRequest Prompt(ulong id, string kind = "confirm") => MushProtocol.ParseRequest(JsonNode.Parse(
            $@"{{ ""epoch"": ""ep-1"", ""id"": {id}, ""kind"": ""{kind}"", ""prompt"": ""Prompt {id}?"" }}"));

        [Test]
        public void B476_APromptThatAnotherWindowReplacesIsCanceled()
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            var answers = new List<(ulong, string)>();
            hud.OnRequestChoiceSubmitted += (r, c) => answers.Add((r.Id, c));

            hud.ShowServerRequestModal(Prompt(77));
            hud.ShowServerRequestModal(Prompt(78));
            CollectionAssert.AreEqual(new[] { (77UL, "__cancel__") }, answers);
            Named("Confirm").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { (77UL, "__cancel__"), (78UL, "true") }, answers);

            // The same prompt sent again is still open.
            answers.Clear();
            hud.ShowServerRequestModal(Prompt(79));
            hud.ShowServerRequestModal(Prompt(79));
            CollectionAssert.IsEmpty(answers);
            hud.ShowDetailModal("DOV AKINTOLA", "The chandler looks up.");
            CollectionAssert.AreEqual(new[] { (79UL, "__cancel__") }, answers);
            hud.CloseDetailModal();
            Assert.AreEqual(1, answers.Count);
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

        [Test]
        public void B475_AFurtherMarketPageIsAddedWhateverLandsBeforeItAndHoweverOften()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var ws = Part<MushWsClient>(coord, "_ws");
            var asked = typeof(TacSimGameCoordinator).GetField("_tradePageAskedAfter", Hidden);
            ulong seq = 0;
            void Send(string t, string d)
            {
                ws.InjectSyntheticEnvelope(MushProtocol.ParseEnvelope($@"{{ ""seq"": {++seq}, ""ts"": 1, ""t"": ""{t}"", ""d"": {d} }}"));
                ws.PumpMainThread();
            }
            void Page(string venue, string next, params int[] ids) => Send("panel",
                @"{ ""feed"": ""port.trade"", ""kind"": ""keyframe"", ""data"": { ""enabled"": true, ""venue"": """ + venue +
                @""", ""balance_minor"": 100, ""next_after"": " + next + @", ""listings"": [" +
                string.Join(",", ids.Select(id => $@"{{ ""id"": {id}, ""side"": ""ask"", ""good"": ""metals"", ""available_qty"": 5, ""unit_price_minor"": 100 }}")) + "] } }");
            int[] Listed() => coord.TradeState.Listings.Select(r => (int)r.ListingId).ToArray();
            Send("hello", @"{ ""server"": ""t"", ""panels"": [""port.trade""] }");

            Page("ceres", "30", 50, 40, 30);
            Assert.AreEqual(30UL, coord.TradeState.NextAfterListingId);
            // LOAD MORE asks for the page after 30. The reply to an older refresh lands before it.
            asked.SetValue(coord, 30UL);
            Page("ceres", "30", 60, 40, 30);
            CollectionAssert.AreEqual(new[] { 60, 40, 30 }, Listed());
            // Two quick presses ask for it twice, so it is answered twice.
            Page("ceres", "null", 20, 10);
            Page("ceres", "null", 20, 10);
            CollectionAssert.AreEqual(new[] { 60, 40, 30, 20, 10 }, Listed());
            Page("ceres", "30", 60, 40, 30);
            CollectionAssert.AreEqual(new[] { 60, 40, 30 }, Listed());

            // Another port's list is no further page, although its ids are lower.
            Page("stickney", "null", 9, 8);
            Page("stickney", "null", 8);
            CollectionAssert.AreEqual(new[] { 8 }, Listed());
        }

        [Test]
        public void B349_LockTakesTheOperationInTheBoxAndNamesIt()
        {
            var modal = _root.AddComponent<TacSimSocialAndMailModal>();
            var sent = new List<string>();
            modal.OnCommandRequested += sent.Add;
            modal.BuildModal(_root.transform, null);
            modal.SetOpen(true, SocialModalTab.SeatsOrders);
            modal.IngestMailReadOutput("Muster for operation op5:\n  Raptor `helm` — VACANT", null);
            Assert.AreEqual("op5", modal.RelayFoundryMusterState.MusterOperationId);
            sent.Clear();

            var box = Part<InputField>(modal, "_musterOpInput");
            box.text = "7";
            Named("LOCK").onClick.Invoke();
            CollectionAssert.IsEmpty(sent);
            Named("CONFIRM OP7").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+muster/lock op7" }, sent);

            // Another id in the box is another act. An empty box means the operation that was checked.
            Named("LOCK").onClick.Invoke();
            box.text = "8";
            Named("CONFIRM OP7").onClick.Invoke();
            Assert.AreEqual(1, sent.Count);
            box.text = string.Empty;
            Named("CONFIRM OP8").onClick.Invoke();
            Named("CONFIRM OP5").onClick.Invoke();
            Assert.AreEqual("+muster/lock op5", sent[1]);

            // Only the roster that was read as locked rests the button, not the one that is in the box.
            var locked = Named("LOCK");
            modal.IngestMailReadOutput("Muster for operation op5 (roster locked):\n  Raptor `helm` — VACANT", null);
            Assert.IsFalse(locked.interactable);
            foreach (var (typed, live) in new[] { ("7", true), ("OP5", false), ("", false) })
            {
                box.text = typed;
                // The headless input field raises no event.
                box.onValueChanged.Invoke(typed);
                Assert.AreEqual(live, locked.interactable, typed);
            }
        }

        [Test]
        public void B341_ASeatThatThePlayerAcceptedStaysTheirsInTheNextList()
        {
            const string List = "Seats offered to you:\n" +
                "  seat4 — operation op12, station `helm`{0}\n" +
                "  seat7 — operation op12, station `sensors` (taken)";
            var state = new TacSimTravelSeatsOrdersState();
            bool[] Mine() => state.Snapshot.Seats.Select(s => s.IsAcceptedByMe).ToArray();

            state.IngestOutput(string.Format(List, ""));
            state.IngestOutput("You accept seat seat4 on operation op12. It is dormant: `+seat/activate op12/seat4` when you are ready to drive it.");
            for (int i = 0; i < 2; i++)
            {
                state.IngestOutput(string.Format(List, " (taken)"));
                CollectionAssert.AreEqual(new[] { true, false }, Mine());
            }
            // The seat was given back, and then someone else took it.
            state.IngestOutput(string.Format(List, ""));
            state.IngestOutput(string.Format(List, " (taken)"));
            CollectionAssert.AreEqual(new[] { false, false }, Mine());
        }

        private TacSimSceneAndIntelModal BuildSceneDesk(SceneIntelTab tab, List<string> sent)
        {
            var modal = _root.AddComponent<TacSimSceneAndIntelModal>();
            modal.OnCommandRequested += sent.Add;
            modal.BuildUi(_root.transform, null);
            modal.SetOpen(true);
            modal.SelectTab(tab);
            sent.Clear();
            return modal;
        }

        [Test]
        public void B330_AHyphenInTheAuthorsNameDoesNotHideTheProposal()
        {
            var state = new TacSimWorldgenBuilderState();
            state.IngestOutput("Proposal 14 — ready — by Mary-Ann — $0.10 over 1 call(s) (gemini-2)\n  request 7: a cantina — Noodle bar");
            Assert.AreEqual("14", state.Snapshot.Selected?.Id);
            Assert.AreEqual("ready", state.Snapshot.Selected.Status);
            Assert.AreEqual("Mary-Ann", state.Snapshot.Selected.Author);
            Assert.AreEqual("$0.10 over 1 call(s) (gemini-2)", state.Snapshot.Selected.Meta);
        }

        [Test]
        public void B337_MarkHostileAsksTwiceAndBothContactButtonsRestInsideAField()
        {
            var sent = new List<string>();
            var modal = BuildSceneDesk(SceneIntelTab.FieldRigs, sent);
            var mark = modal.FieldMarkHostileButtonForTests;
            bool[] PartyMarks() => new[] { "HOSTILE", "FRIENDLY", "CLEAR" }.Select(l => Named(l).interactable).ToArray();
            // Outside a field the server reads party E as east, and a hostile mark there opens a field.
            CollectionAssert.AreEqual(new[] { false, false, false }, PartyMarks());
            mark.onClick.Invoke();
            CollectionAssert.IsEmpty(sent);
            Assert.AreEqual("CONFIRM: OPEN FIELD N", mark.GetComponentInChildren<Text>().text);
            mark.onClick.Invoke();
            Assert.AreEqual("+field/mark n=hostile", sent[0]);

            modal.IngestServerOutput("Field 7 is open on Ceres Basin: the ground there is tactical until it settles.", null);
            Assert.IsFalse(mark.interactable);
            Assert.IsFalse(modal.FieldOpenFireButtonForTests.interactable);
            CollectionAssert.AreEqual(new[] { true, true, true }, PartyMarks());
            modal.IngestServerOutput("No field holds a party of yours.", null);
            Assert.IsTrue(mark.interactable);
            Assert.IsTrue(modal.FieldOpenFireButtonForTests.interactable);
        }

        [Test]
        public void B343_WordsForOneProposalDoNotStayForTheNext()
        {
            var modal = BuildSceneDesk(SceneIntelTab.SiteBuilder, new List<string>());
            void Show(int id) => modal.IngestServerOutput(
                $"Proposal {id} — needs answers — by Kira — $0.10 over 1 call(s)\n  questions:\n    1. Who works here? — (unanswered)", null);
            Show(14);
            modal.SetBuildAnswerInputForTests("Two cooks");
            Show(14);
            Assert.AreEqual("Two cooks", Part<InputField>(modal, "_buildAnswerInput").text);
            Show(15);
            Assert.AreEqual(string.Empty, Part<InputField>(modal, "_buildAnswerInput").text);
        }

        [Test]
        public void B344_TheFleetsFundIsPledgedOnTheSecondPress()
        {
            var modal = _root.AddComponent<TacSimSocialAndMailModal>();
            var sent = new List<string>();
            modal.OnCommandRequested += sent.Add;
            modal.BuildModal(_root.transform, null);
            Named("FUND FLEET").onClick.Invoke();
            CollectionAssert.IsEmpty(sent);
            Named("PAY 60,000cr?").onClick.Invoke();
            Assert.AreEqual("+relayfleet/fund", sent[0]);
            Assert.IsNotNull(Named("FUND FLEET"));
        }

        [Test]
        public void B344_ASaleIntoTheOperationsBidAsksTwice()
        {
            var sent = new List<string>();
            var modal = BuildSceneDesk(SceneIntelTab.TerritoryChronicle, sent);
            void Read() => modal.IngestServerOutput(
                "The Isidis operation (operation 7): Marshal Vane, for the Republic, against Ceres Freeport, for the Freeport, defending.\nWork for it:\n" +
                "  The Republic's bid: Republic Customs Office buys up to 40 t of metals at 240.00cr a tonne at Stickney Yards. Sell into it there: +market/sell 91=<qty>", null);
            Read();
            Named("SELL BID #91 (240.00cr)").onClick.Invoke();
            CollectionAssert.IsEmpty(sent);
            Read();
            Named("CONFIRM #91 (240.00cr)").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/sell 91=all" }, sent);
        }
    }
}
