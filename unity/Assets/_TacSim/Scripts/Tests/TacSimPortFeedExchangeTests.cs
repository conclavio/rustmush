using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The exchange, the history tab, the gauges, the credit line and the proving bench on the feeds (doc 53c unit CL.31), in a
    /// whole client that talks to the recorded server. The game runs <see cref="TacSimGameCoordinator.FollowPortFeeds"/> in
    /// every frame, and a test does it by hand after it opens or closes a window.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Bar = @"port.trade {""sections"":[""ship"",""listings"",""market_bulletins""]}";
        private const string Books = @"port.finance {""sections"":[""obligations"",""my_listings"",""my_orders"",""my_sales""]}";

        private TacSimTradeAndShipState Trade => _coord.TradeState;
        private TacSimEconomyPanels Desk => _coord.Hud.EconomyPanels;

        private void Follow(double ms = AnsweredMs)
        {
            _coord.FollowPortFeeds();
            _server.Pass(ms);
        }

        /// <summary>The voyage takes 50 t and 5 d, and she has nothing aboard.</summary>
        private void HasEmptyTanks()
        {
            var passage = _server.Frames[PortFeedStore.PassageFeed]["passage"];
            foreach (var (key, value) in new[] { ("tank_t", 0), ("tank_needed_t", 50), ("tank_short_t", 50), ("stores_crew_days", 0), ("stores_needed_crew_days", 5), ("stores_short_crew_days", 5) })
                passage[key] = JsonNode.FromLong(value);
        }

        /// <summary>The solar chart with one route, for which the ship has neither the fuel nor the stores.</summary>
        private void ReadChart() => _coord.Hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{""chart"":{""vantage"":{""body"":""ceres"",""port"":""Ceres Freeport""},
                ""bodies"":[{""id"":""ceres"",""label"":""Ceres"",""r_au"":2.77,""here"":true},{""id"":""phobos"",""label"":""Phobos"",""r_au"":1.52}],
                ""routes"":[{""to"":""stickney"",""venue"":""stickney"",""body"":""phobos"",""loaded"":{""total_s"":356451,""burn_t"":50,""crew_days"":5}}]}}")));

        /// <summary>The client reads these lines and draws the next frame. No answer of a feed comes in that time.</summary>
        private void Hears(params string[] lines)
        {
            foreach (string line in lines) Say(line);
            _server.Pass(0);
            Follow(0);
        }

        /// <summary>The tab Sailing plan on one of its pages.</summary>
        private void OpenTrade(TacSimSailingPage page)
        {
            OpenTrade(TradeTerminalTab.Exchange);
            _coord.Hud.OpenSailing(page);
            Follow();
            _server.Asked.Clear();
        }

        private void OpenTrade(TradeTerminalTab tab)
        {
            OpenClient();
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _coord.Hud.SwitchTradeTerminalTab(tab);
            _sent.Clear();
            Follow();
            _server.Asked.Clear();
        }

        /// <summary>The open board has no more to read by itself.</summary>
        private void HasOnePageOfTheBoard() => _server.Frames["port.trade"]["next_after"] = JsonNode.Null;

        private void CloseTrade()
        {
            _coord.Hud.TryCloseTopmostModal();
            Follow(0);
        }

        private Button Button(string name, string label) => Card(name).GetComponentsInChildren<Button>(true).First(b => Label(b) == label);

        private Transform Card(string name) => _coord.Hud.GetComponentsInChildren<Transform>(true).First(t => t.name == name);

        private string Words(string card) => string.Join("\n", Card(card).GetComponentsInChildren<Text>(true).Select(t => t.text));

        /// <summary>What stands on the button of a row of the board, and whether it can be pressed.</summary>
        private (string Says, bool IsOn) Reads(ulong listing) => SaleRig.Reads(_coord.Hud, listing);
        private void Presses(ulong listing) => SaleRig.Press(_coord.Hud, listing);

        private JsonNode Section(string feed, string section) => _server.Frames[feed][section];

        /// <summary>An order of the player's is paid and its goods are in, and the hint of the orders says so.</summary>
        private void Settles(long id)
        {
            var orders = Section("port.finance", "my_orders")["rows"];
            var order = orders.AsArray().Find(row => row.Long("id") == id);
            if (order == null) orders.Add(order = BookFeed.Order(id, "open", 1, "propellant", 100));
            order["state"] = JsonNode.FromString("settled");
            _server.Change("port.finance/my_orders");
            Follow();
        }

        private void Rows(string section, params JsonNode[] rows) => _server.Frames["port.finance"][section] = BookFeed.List(rows);

        // ---- Asking -----------------------------------------------------------------------------------------

        [Test]
        public void TheBarsAskOnce_AndAHintBringsWhatChangedAndNoMore()
        {
            OpenClient();
            Follow(60_000);
            CollectionAssert.AreEqual(new[] { Bar }, _server.Asked);
            Assert.AreEqual(("25000.00cr", 100, 3), (Trade.CreditsText, Trade.HoldMassLimitTonnes, Trade.GetHoldCommodityQuantity("metals")));
            Assert.AreEqual("ceres", Trade.ActiveVenue);

            // A purchase that lands in a later tick fills the gauge with no press.
            _server.Asked.Clear();
            Section("port.trade", "ship")["stowage"]["tank_kg"] = JsonNode.FromLong(42_000);
            _server.Change("port.trade/ship", "port.trade/locker", "port.trade/berth");
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.trade {""sections"":[""ship""]}" }, _server.Asked);
            Assert.AreEqual(42, Trade.TankTonnes);
            Assert.AreEqual(20, Trade.Listings.Count, "the board stays");

            // The money is in the header of every answer, so a request for it names no section.
            _server.Asked.Clear();
            _server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(1_234_500);
            _server.Frames["port.trade"]["balance_text"] = JsonNode.FromString("12345.00cr");
            _server.Change("port.trade/balance");
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.trade {""sections"":[]}" }, _server.Asked);
            Assert.AreEqual((1_234_500L, "12345.00cr", 42), (Trade.CreditsMinor, Trade.CreditsText, Trade.TankTonnes));
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheFirstWordOfAShipIsNoCargoThatCameAboard()
        {
            var trade = new TacSimTradeAndShipState();
            var said = new List<string>();
            trade.OnTradeDeltasDetected += deltas => said.AddRange(deltas.Select(delta => delta.FormattedText));
            string Frame(string money, string ship) => $@"{{""enabled"":true,""venue"":""ceres"",""balance_minor"":{money}{ship}}}";
            const string aboard = @",""ship"":{""hull_id"":""#4"",""stowage"":{""tank_kg"":30000,""tank_limit_kg"":80000,""items"":[{""good"":""metals"",""label"":""metals"",""qty"":3,""unit"":""t""}]}}";
            trade.ApplyPortTradeFeed(JsonNode.Parse(Frame("100", "")));
            trade.ApplyPortTradeFeed(JsonNode.Parse(Frame("300", aboard)));
            CollectionAssert.AreEqual(new[] { "+2.00cr" }, said);
            trade.ApplyPortTradeFeed(JsonNode.Parse(Frame("300", aboard.Replace("30000", "35000"))));
            CollectionAssert.AreEqual(new[] { "+2.00cr", "+5t Propellant" }, said);
        }

        [Test]
        public void ALineOfTheGameAsksForNothing_AndChangesNoGauge()
        {
            HasOnePageOfTheBoard();
            OpenTrade(TradeTerminalTab.Exchange);
            foreach (string line in new[]
            {
                "Agreed. Contract #12 carries it; your payment is escrowed and the goods arrive in a moment.",
                "Your locker at ceres is open. Goods you buy here with no hold docked go into it.",
                "Hold: cargo 29/100 t · 11.6/120 m³ · tank 42/80 t · locker 20/120 crew-days.",
                "Credit: 500.00cr posted, 125.00cr held, 9999.00cr available.",
                "#5 water ice — 120 × 1.00cr [ceres] at Occator Water", "Nothing is for sale."
            })
                Say(line);
            _server.Deliver("narrative", @"{""kind"":""say"",""actor"":{""id"":""#9"",""name"":""Bo"",""kind"":""player""},""text"":[{""text"":""Fine day.""}]}");
            Follow();
            CollectionAssert.IsEmpty(_server.Asked);
            Assert.AreEqual((0, 20, "25000.00cr"), (Trade.TankTonnes, Trade.Listings.Count, Trade.CreditsText));
        }

        [Test]
        public void ALaunchAndAnArrivalMoveThePlayerWithTheShip_ThoughTheHintNamesNoMore()
        {
            HasOnePageOfTheBoard();
            var trade = _server.Frames["port.trade"];
            void Aboard(string dockedAt, string ship)
            {
                trade["venue"] = trade["port_name"] = JsonNode.Null;
                trade["aboard_docked_port"] = dockedAt == null ? JsonNode.Null : JsonNode.FromString(dockedAt);
                trade["listings"] = JsonNode.NewArray();
                foreach (var key in JsonNode.Parse(ship).AsObject()) trade["ship"][key.Key] = key.Value;
            }
            Aboard("Ceres Freeport", "{}");
            OpenTrade(TradeTerminalTab.Exchange);
            string InHold() => _coord.Hud.HoldView.Words;
            StringAssert.Contains("You are aboard. [Step ashore to trade]", InHold());
            _coord.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Assert.AreEqual("You are aboard. | Step ashore to trade", _coord.Hud.Sale.Words);
            void ShipAlone()
            {
                _server.Asked.Clear();
                _server.Change("port.trade/ship");
                Follow();
                CollectionAssert.AreEqual(new[] { @"port.trade {""sections"":[""ship""]}" }, _server.Asked);
            }
            Aboard(null, @"{""docked"":false, ""berth_state"": ""under_way"",""port"":null,""voyage"":{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}}");
            ShipAlone();
            Assert.AreEqual((string.Empty, true), (Trade.AboardDockedPortHint, Trade.HasActiveVoyage));
            _coord.Hud.Exchange.Pick(TacSimTradeView.InHold);
            StringAssert.Contains("Sold only in a port.", InHold());
            _coord.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Assert.AreEqual("There is no market here.", _coord.Hud.Sale.Words);
            Aboard("Stickney Yards", @"{""docked"":true,""port"":""stickney_yards"",""voyage"":null}");
            ShipAlone();
            Assert.AreEqual(("Stickney Yards", false), (Trade.AboardDockedPortHint, Trade.HasActiveVoyage));
            _coord.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            Assert.AreEqual("You are aboard. | Step ashore to trade", _coord.Hud.Sale.Words);
            _coord.Hud.Exchange.Pick(TacSimTradeView.InHold);
            StringAssert.Contains("You are aboard. [Step ashore to trade]", InHold());

            // A section that is not for the player says where they stand all the same.
            trade["ship"] = JsonNode.Null;
            trade["aboard_docked_port"] = JsonNode.Null;
            ShipAlone();
            Assert.AreEqual(string.Empty, Trade.AboardDockedPortHint);
        }

        [Test]
        public void ALockerThatWasOpened_IsReadAgain()
        {
            Section("port.trade", "locker")["open"] = JsonNode.FromBool(false);
            OpenTrade(TradeTerminalTab.History);
            Assert.IsFalse(Trade.PortLockerOpen);
            Section("port.trade", "locker")["open"] = JsonNode.FromBool(true);
            Press("Open Locker");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "+locker/open" }, _sent);
            CollectionAssert.AreEqual(new[] { @"port.trade {""sections"":[""locker""]}" }, _server.Asked);
            Assert.IsTrue(Trade.PortLockerOpen);
        }

        /// <summary>The recorded ship is on the charter, and the share of a sale stands in the papers.</summary>
        private const string CharterPapers = "|port.finance {\"sections\":[\"coop\"]}";

        [TestCase(TradeTerminalTab.Exchange, "", "port.trade {\"sections\":[\"listings\",\"market_bulletins\",\"locker\"]}|port.fleet {\"sections\":[\"hulls\"]}" + CharterPapers)]
        [TestCase(TradeTerminalTab.History, "", "port.trade {\"sections\":[\"listings\",\"market_bulletins\",\"locker\"]}|" + Books + "|port.finance {\"good\":\"volatiles\",\"sections\":[\"market_history\",\"order_depth\"]}")]
        [TestCase(TradeTerminalTab.Sailing, "", "port.trade {\"sections\":[\"listings\",\"market_bulletins\",\"locker\"]}|port.fleet {\"sections\":[\"hulls\"]}" + CharterPapers)]
        public void ATradeTabAsksOnceWhenItOpens_AndTheMovedOnesSendNoCommand(TradeTerminalTab tab, string stillText, string asks)
        {
            OpenClient();
            Follow();
            _server.Asked.Clear();
            _sent.Clear();
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _coord.Hud.SwitchTradeTerminalTab(tab);
            Follow(60_000);
            CollectionAssert.AreEquivalent(asks.Split('|'), _server.Asked);
            Assert.AreEqual(stillText, string.Join("|", _sent));

            CloseTrade();
            _server.Asked.Clear();
            _server.Change("port.trade/locker", "port.finance/my_listings", "port.finance/my_orders", "port.finance/obligations");
            Follow();
            CollectionAssert.IsEmpty(_server.Asked, "a window that closed asks for nothing");
        }

        [Test]
        public void NoAnswerAndARefusalAreNoEmptyBoardAndNoEmptyBooks()
        {
            OpenClient();
            _server.Silent = true;
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.History);
            Follow(GatherMs + 2 * AnswerMs);
            foreach (string card in new[] { "DebtLine", "ListingsLine", "OrdersLine", "HistoryMarketDepthCard" })
                StringAssert.Contains("No answer from the game.", Words(card), card);
            StringAssert.Contains("No answer from the game.", Desk.HistorySparkSummarySnapshot);
            Assert.AreEqual("hold unknown · tank unknown · stores unknown", ShipLine);
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
            StringAssert.Contains("No answer from the game.\nTry again", _coord.Hud.Sale.Words);
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.History);

            _server.Silent = false;
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("All clear — no open debts or arrears.", Rowless("obligations", "DebtLine"));
            Assert.AreEqual("You have nothing listed.", Rowless("my_listings", "ListingsLine"));
            Assert.AreEqual("You have no orders.", Rowless("my_orders", "OrdersLine"));
        }

        private string Rowless(string section, string line)
        {
            Rows(section);
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            return Words(line);
        }

        // ---- The board --------------------------------------------------------------------------------------

        [Test]
        public void AFurtherPageStandsUnderTheFirst_UntilTheBoardChanges()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            var more = _server.Frames["port.trade"].Clone();
            var row = more["listings"][0].Clone();
            row["id"] = JsonNode.FromLong(8);
            more["listings"] = JsonNode.NewArray();
            more["listings"].Add(row);
            more["next_after"] = JsonNode.Null;
            _server.Frames["port.trade after"] = more;
            Assert.AreEqual(9UL, Trade.NextAfterListingId);
            // The client reads on by itself, and has no button for that.
            StringAssert.Contains("Reading the rest of the board...", _coord.Hud.Sale.Words);
            StringAssert.DoesNotContain("Load more", _coord.Hud.Sale.Words);
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.trade {""after"":9,""sections"":[""listings""]}" }, _server.Asked);
            Assert.AreEqual((21, 8UL, (ulong?)null), (Trade.Listings.Count, Trade.Listings.Last().ListingId, Trade.NextAfterListingId));

            // A refresh brings both pages anew, and nothing stands there twice.
            Press("Refresh");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(21, Trade.Listings.Select(l => l.ListingId).Distinct().Count());
            Assert.AreEqual(21, Trade.Listings.Count);

            // The first page now ends elsewhere, so there may be rows between the two.
            _server.Frames["port.trade"]["next_after"] = JsonNode.FromLong(11);
            _server.Frames["port.trade"]["listings"].AsArray().RemoveAt(19);
            Press("Refresh");
            _server.Pass(AnsweredMs);
            Assert.AreEqual((19, (ulong?)11), (Trade.Listings.Count, Trade.NextAfterListingId));
            _server.Asked.Clear();
            Press("Refresh");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(0, _server.Asked.Count(ask => ask.Contains("after")), "a page that went is not asked for");
        }

        [TestCase(false, "No more board.")]
        [TestCase(true, "No answer from the game.")]
        public void AFurtherPageThatFailsSaysSo_AndTheButtonStays(bool silent, string says)
        {
            // There is a second page now, and nobody has read it.
            HasOnePageOfTheBoard();
            OpenTrade(TradeTerminalTab.Exchange);
            _server.Frames["port.trade"]["next_after"] = JsonNode.FromLong(9);
            Press("Refresh");
            _server.Pass(AnsweredMs);
            var sale = _coord.Hud.Sale;
            if (silent) _server.Silent = true;
            else _server.Refusal = "No more board.";
            Follow(1);
            StringAssert.DoesNotContain("Loading...", sale.Words, "the board stands there meanwhile");
            StringAssert.Contains("Reading the rest of the board...", sale.Words);
            Assert.IsEmpty(sale.LoadMore.Says);
            _server.Pass(silent ? AnsweredMs + 2 * AnswerMs : AnsweredMs);
            Follow(0);
            StringAssert.Contains($"{says}\nLoad more\n20 rows of this board are read. More can be loaded.", sale.Words);
            Assert.AreEqual((20, (ulong?)9), (Trade.Listings.Count, Trade.NextAfterListingId));

            // A second press asks for the page again, and the words go when it comes.
            _server.Silent = false;
            _server.Refusal = null;
            var more = _server.Frames["port.trade"].Clone();
            var row = more["listings"][0].Clone();
            row["id"] = JsonNode.FromLong(8);
            more["listings"] = JsonNode.NewArray();
            more["listings"].Add(row);
            more["next_after"] = JsonNode.Null;
            _server.Frames["port.trade after"] = more;
            Time.unscaledTime += 0.6f;
            Press("Load more");
            _server.Pass(AnsweredMs);
            Assert.IsEmpty(sale.LoadMore.Says);
            Assert.IsNull(Trade.FurtherPageNotice);
            Assert.AreEqual(21, Trade.Listings.Count);

            // When a page that stands there cannot be read again, its rows may be old. The top of the board says that.
            more["schema"]["version"] = JsonNode.FromLong(99);
            Press("Refresh");
            _server.Pass(AnsweredMs);
            Assert.IsNull(Trade.FurtherPageNotice);
            StringAssert.StartsWith("This may be out of date.", sale.Words.Split('\n').First(line => line.Contains("out of date")));
            StringAssert.Contains(" | Try again\n", sale.Words);
            Assert.AreEqual(21, Trade.Listings.Count);
        }

        [Test]
        public void APurchaseShowsItsTotal_AsksAgain_AndGoesOutOnce()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            Assert.AreEqual(("Buy 1 200 cr", true), Reads(63));
            Presses(63);
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual("Confirm 200 cr", Reads(63).Says);
            StringAssert.EndsWith(" | Press again to send: buys 1 t of metal concentrate from Freeport Exchange for 200 cr", SaleRig.Row(_coord.Hud, 63));
            // A hint in between draws the cards again, and the wait stays.
            Section("port.trade", "ship")["stowage"]["tank_kg"] = JsonNode.FromLong(5_000);
            _server.Change("port.trade/ship");
            Follow();
            Assert.AreEqual("Confirm 200 cr", Reads(63).Says);
            Presses(63);
            CollectionAssert.AreEqual(new[] { "+market/buy #63=1 go max=20000" }, _sent);
            Assert.AreEqual(("Sent", false), Reads(63));
            Presses(63);
            Presses(63);
            Assert.AreEqual(1, _sent.Count);
            _server.Pass(AnsweredMs);
            Assert.AreEqual(("Buy 1 200 cr", true), Reads(63));
        }

        [Test]
        public void AButtonThatNowBuysMore_KeepsItsOwnLabelWhenTheFirstPressRunsOut()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            void RunOut()
            {
                Time.unscaledTime += TacSimSecondPress.WindowSeconds + 1f;
                TacSimSecondPress.Tick();
                _coord.Hud.Sale.Desk.Tick();
            }
            Presses(63);
            Assert.AreEqual("Confirm 200 cr", Reads(63).Says);
            _coord.Hud.StepListingQuantityForTests(63, +1);
            Assert.AreEqual("Buy 2 400 cr", Reads(63).Says);
            RunOut();
            Assert.AreEqual("Buy 2 400 cr", Reads(63).Says);

            // The row that waited goes with a search, and another one stands in its place.
            Presses(63);
            _coord.Hud.SetExchangeSearchQuery("reaction mass");
            Assert.AreEqual(((string)null, "Buy 1 40 cr"), (Reads(63).Says, Reads(65).Says));
            RunOut();
            Assert.AreEqual("Buy 1 40 cr", Reads(65).Says);

            // One that was not drawn again goes back to its label.
            Presses(65);
            Assert.AreEqual("Confirm 40 cr", Reads(65).Says);
            RunOut();
            Assert.AreEqual("Buy 1 40 cr", Reads(65).Says);
        }

        [Test]
        public void SuppliesSayThatTheyAreOnTheirWay_AndTwoPurchasesGoOutInTurn()
        {
            OpenClient();
            Follow();
            var hold = _coord.Hud.InventoryModal;
            hold.SetOpen(true);
            Follow();
            _sent.Clear();
            Button Of(string field) => (Button)typeof(TacSimInventoryModal).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(hold);
            Button fuel = Of("_turnaroundFuelBtn"), stores = Of("_turnaroundStoresBtn"), all = Of("_turnaroundAllBtn");
            string[] rest = { Label(fuel), Label(stores), Label(all) };
            fuel.onClick.Invoke();
            StringAssert.StartsWith("CONFIRM", Label(fuel));
            fuel.onClick.Invoke();
            Assert.AreEqual(("SENT", false), (Label(fuel), fuel.interactable));
            Assert.AreEqual(("SENT", false), (Label(all), all.interactable), "it buys the fuel too");
            Assert.AreEqual((rest[1], true), (Label(stores), stores.interactable));
            stores.onClick.Invoke();
            stores.onClick.Invoke();
            Assert.AreEqual(("SENT", false), (Label(stores), stores.interactable));
            Follow();
            Assert.AreEqual(1, _sent.Count, "the second one waits for the first");
            Settles(101);
            Assert.AreEqual((2, "SENT"), (_sent.Count, Label(fuel)));
            StringAssert.StartsWith("+market/buy #65=", _sent[0]);
            StringAssert.StartsWith("+market/buy #66=", _sent[1]);
            Settles(102);
            foreach (var button in new[] { fuel, stores, all })
                Assert.AreEqual(("SENT", false), (Label(button), button.interactable), "the board was not read again yet");
            Follow();
            CollectionAssert.AreEqual(rest, new[] { fuel, stores, all }.Select(Label));
            Assert.IsTrue(fuel.interactable && stores.interactable && all.interactable);

            // A run that stops sends nothing more, and the log says what.
            all.onClick.Invoke();
            all.onClick.Invoke();
            Follow();
            Assert.AreEqual(("SENT", false), (Label(all), all.interactable));
            _coord.CoordinatorBatchQueueForTests.Stop("You have not enough credits.");
            Follow();
            Follow();
            Assert.AreEqual((3, rest[2]), (_sent.Count, Label(all)));
            StringAssert.Contains("You have not enough credits. 1 of 2 went out. Not sent: +market/buy #66=", string.Join("\n", _coord.Hud.GetRecentCommsLogLines()));

            // A press does not outlive the window.
            fuel.onClick.Invoke();
            hold.SetOpen(false);
            hold.SetOpen(true);
            Assert.AreEqual(rest[0], Label(fuel));
            fuel.onClick.Invoke();
            Assert.AreEqual(3, _sent.Count);
        }

        [Test]
        public void TheSolarMapBuysSuppliesOnce_AndSaysSo()
        {
            HasEmptyTanks();
            FullHoldFeed.ClearsFor(_server, "stickney");
            OpenClient();
            Follow();
            var map = _coord.Hud.SolarMap;
            map.SetOpen(true);
            ReadChart();
            map.SelectBody("phobos", "stickney");
            Follow();
            Follow();
            _sent.Clear();
            string rest = map.InlineFixButtonLabelSnapshot;
            StringAssert.StartsWith("Top up ", rest);
            ChartRig.Wait();
            map.TriggerInlineTurnaroundFix();
            map.SetOpen(false);
            map.SetOpen(true);
            Assert.AreEqual(rest, map.InlineFixButtonLabelSnapshot, "a press does not outlive the window");
            ChartRig.Wait();
            map.TriggerInlineTurnaroundFix();
            CollectionAssert.IsEmpty(_sent);
            map.TriggerInlineTurnaroundFix();
            Assert.AreEqual("Sent", map.InlineFixButtonLabelSnapshot);
            Assert.IsFalse(map.TriggerInlineTurnaroundFix());
            Follow();
            foreach (int landed in new[] { 1, 2 })
            {
                Assert.AreEqual((landed, "Sent"), (_sent.Count, map.InlineFixButtonLabelSnapshot));
                Settles(100 + landed);
            }
            Follow();
            Time.unscaledTime += TacSimKitDesk.SentSeconds + 1f;
            map.Desk.Tick();
            Assert.AreEqual((2, rest), (_sent.Count, map.InlineFixButtonLabelSnapshot));
        }

        [Test]
        public void ASaleGoesOutOnOnePress_AndOnce()
        {
            var trade = _server.Frames["port.trade"];
            trade["listings"][10]["good"] = JsonNode.FromString("metals");
            OpenTrade(TradeTerminalTab.Exchange);
            _coord.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            Assert.AreEqual(("Sell 1 +500 cr", true), Reads(18));
            Presses(18);
            Assert.AreEqual(("Sent", false), Reads(18));
            _coord.Hud.Exchange.Pick(TacSimTradeView.InHold);
            Card("HoldRow_metals").GetComponentsInChildren<Button>(true)[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/sell 18=1" }, _sent);
            _coord.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            _server.Pass(AnsweredMs);
            Assert.IsTrue(Reads(18).IsOn);
        }

        [Test]
        public void TheBooksAskOnceMoreWhenATimeOnTheScreenHasPassed()
        {
            var finance = _server.Frames["port.finance"];
            double run = Row("port.finance", "my_orders", 0).Long("expires_utc") - finance.Long("now_utc");
            Rows("obligations");
            OpenTrade(TradeTerminalTab.History);
            Time.unscaledTime += (float)run - 1f;
            Follow();
            CollectionAssert.IsEmpty(_server.Asked);
            finance["now_utc"] = JsonNode.FromLong(finance.Long("now_utc") + (long)run + 2);
            Rows("my_orders");
            Time.unscaledTime += 4f;
            _server.LatencyMs = 2000;
            for (int i = 0; i < 12; i++) Follow();
            Assert.AreEqual(1, _server.Asked.Count(ask => ask.Contains("my_orders")));
            Assert.AreEqual(0, Desk.ParsedOpenQuoteCount);
            Time.unscaledTime += 3600f;
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(ask => ask.Contains("my_orders")), "once, and not on a timer");

            // A charge that repeats is taken without a hint, on the clock of the game.
            var frame = JsonNode.Parse(@"{""now_ic"":1000,""now_utc"":50}");
            var charge = JsonNode.Parse(@"{""rows"":[{""due"":{""clock"":""ic"",""at"":3400}},{""due"":{""clock"":""manual"",""at"":3}},{""due"":null}]}");
            Assert.AreEqual(161.0, TacSimMarketBooks.NextTimeIn(charge, frame));
            Assert.IsNull(TacSimMarketBooks.NextTimeIn(null, frame));
        }

        [Test]
        public void ADebtThatAHintBroughtAlone_SetsItsOwnTime_AndLeavesThatOfTheOrders()
        {
            const string debtsAlone = @"port.finance {""sections"":[""obligations""]}";
            var finance = _server.Frames["port.finance"];
            float run = Row("port.finance", "my_orders", 0).Long("expires_utc") - finance.Long("now_utc");
            Rows("obligations");
            OpenTrade(TradeTerminalTab.History);
            var rent = BookFeed.Debt(70, 500, "Ceres Freeport", canPay: false);
            rent["due"] = JsonNode.Parse($@"{{""clock"":""utc"",""at"":{finance.Long("now_utc") + 60}}}");
            Rows("obligations", rent);
            _server.Change("port.finance/obligations");
            Follow();
            CollectionAssert.AreEqual(new[] { debtsAlone }, _server.Asked);
            _server.Asked.Clear();
            Time.unscaledTime += 119f;
            Follow();
            CollectionAssert.IsEmpty(_server.Asked);
            Time.unscaledTime += 3f;
            Follow();
            CollectionAssert.AreEqual(new[] { debtsAlone }, _server.Asked);
            Time.unscaledTime += run - 120f;
            Rows("obligations");
            Follow();
            StringAssert.Contains("my_orders", string.Join("|", _server.Asked));
        }

        [Test]
        public void WhatTheServerLeftOutOfARowIsUnknown_AndNotSoldOut()
        {
            OpenClient();
            _server.Frames["port.trade"]["listings"][9].RemoveKey("available_qty");
            _server.Frames["port.trade"]["listings"][8].RemoveKey("unit_price_minor");
            _server.Frames["port.trade"]["listings"][8].RemoveKey("price_text");
            Section("port.trade", "ship")["stowage"].RemoveKey("tank_kg");
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            Follow();
            foreach (int id in new[] { 63, 64 })
            {
                Assert.AreEqual(("Unknown", false), Reads((ulong)id), id.ToString());
                StringAssert.Contains($" | {TacSimFeedWords.Unknown} | ", SaleRig.Row(_coord.Hud, (ulong)id));
            }
            Assert.AreEqual("hold 0/100 t · 0/120 m³ · tank unknown · stores 0 d", ShipLine);
            _server.Frames["port.trade"]["ship"] = JsonNode.Null;
            _server.Change("port.trade/ship");
            Follow();
            Assert.AreEqual("No ship of yours is here", ShipLine);
        }

        [Test]
        public void AHoldWithLessThanATonneIsNotEmpty_OnTheGaugesAndInTheInventory()
        {
            var stowage = Section("port.trade", "ship")["stowage"];
            stowage["cargo_kg"] = JsonNode.FromLong(300);
            stowage["tank_kg"] = JsonNode.FromLong(1_900);
            OpenTrade(TradeTerminalTab.Exchange);
            StringAssert.StartsWith("hold 0.3/100 t · ", ShipLine);
            StringAssert.Contains(" · tank 1/80 t · ", ShipLine);
            _coord.Hud.InventoryModal.SetOpen(true);
            Follow();
            StringAssert.Contains(" 0.3/100t (", _coord.Hud.InventoryModal.HoldCrateBarSnapshot);
        }

        /// <summary>What the head of the Trade window says of the ship.</summary>
        private string ShipLine => string.Join(" ", Enumerable.Range(0, 3).Select(part => Card($"TerminalShipLine_{part}").GetComponent<Text>().text).Where(words => words.Length > 0));

        [Test]
        public void TheNextPortAsksForTheSkyChartAgain()
        {
            _server.Deliver("hello", @"{""proto"":1,""server"":""test"",""features"":[],""panels"":[""sky.chart"",""port.trade""]}");
            string ChartOf(string venue) => $@"{{""chart"":{{""bodies"":[],""vantage"":{{""port"":""{ShippedLane.Ports[venue].Name}""}},""routes"":[{string.Join(",",
                ShippedLane.Ports[venue].Clears.Select(to => $@"{{""to"":""{ShippedLane.Ports[to].Name}"",""venue"":""{to}""}}"))}]}}}}";
            void Dock(string venue)
            {
                _server.Frames["port.trade"]["venue"] = JsonNode.FromString(venue);
                Section("port.trade", "ship")["port"] = JsonNode.FromString(ShippedLane.Ports[venue].Entry);
                _server.Change("port.trade/ship", "port.trade/balance");
                _server.Asked.Clear();
                Follow();
            }
            int Charts() => _server.Asked.Count(ask => ask.StartsWith("sky.chart"));
            OpenClient();
            Dock("ceres");
            _server.Panel("sky.chart", "keyframe", JsonNode.Parse(ChartOf("ceres")));
            _server.Pass(1);
            Assert.IsTrue(Trade.ClearsFor("stickney"));
            Dock("luna");
            Assert.IsFalse(Trade.ClearsFor("stickney"), "B-063");
            Assert.AreEqual(1, Charts(), "B-063");
            Dock("luna");
            Assert.AreEqual(0, Charts(), "one question for each port and room");
            _server.Panel("sky.chart", "keyframe", JsonNode.Parse(ChartOf("luna")));
            _server.Pass(1);
            Assert.IsTrue(Trade.ClearsFor("titan"), "B-063");
        }

        [Test]
        public void TheGalleryAsksForItsBerths_AndNamesTheHullsInTheirCradles()
        {
            OpenClient();
            Follow();
            _server.Asked.Clear();
            _server.Deliver("room", @"{""id"":""#40"",""name"":""Berth Gallery"",""desc"":""Berth board:\nForged Hull / FPC-X / here"",""exits"":[],""contents"":[],
                ""ambient"":{""atlas"":{""pack"":""neighborhood.ceres_freeport"",""entry"":""room.c01_berth_gallery""},""tacsim"":{""mode"":""berth_gallery""}}}");
            _server.Pass(0);
            Follow();
            StringAssert.Contains(@"""berth""", string.Join("|", _server.Asked));
            Assert.AreEqual("Salt Moth", Trade.BerthDockedHulls[0].Name);
            Assert.AreEqual(11, Trade.BerthDockedHulls.Count);

            _server.Asked.Clear();
            _server.Change("port.trade/berth");
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.trade {""sections"":[""berth""]}" }, _server.Asked);
        }

        // ---- Past prices and the order book -----------------------------------------------------------------

        [Test]
        public void AGoodWhoseBidsStoppedShowsNone_AndNotLastMonthsPrice()
        {
            var frame = _server.Frames["port.finance"];
            long week = frame.Long("history_period_ic_secs"), now = frame.Long("now_ic") / week;
            frame["market_history"] = BookFeed.List(JsonNode.Parse($@"{{""good"":""volatiles"",""good_label"":""water ice"",""venue"":""stickney"",""latest_ask_minor"":11000,""latest_bid_minor"":null,
                ""periods"":[{{""start_ic"":{(now - 3) * week},""ask_minor"":10000,""bid_minor"":9000}},{{""start_ic"":{(now - 1) * week},""ask_minor"":10000}},{{""start_ic"":{now * week},""ask_minor"":10000,""bid_minor"":null}}]}}"));
            OpenTrade(TradeTerminalTab.History);
            var history = Desk.LatestHistory;
            Assert.AreEqual(("110.00cr", "none"), (history.LatestAsk, history.LatestBid));
            CollectionAssert.AreEqual(new[] { "this IC week", "last IC week", "3 IC weeks ago" }, history.RowsNewestFirst.Select(r => r.When));
            CollectionAssert.AreEqual(new[] { "none", TacSimFeedWords.Unknown, "90.00cr" }, history.RowsNewestFirst.Select(r => r.BidText));
            StringAssert.Contains("Latest: <b>none</b>", Desk.HistorySparkSummarySnapshot);
            StringAssert.Contains("water ice at Stickney Yards", Desk.HistorySparkSummarySnapshot);
            Assert.AreEqual(4, Desk.RenderedChartBarCount);

            // Another good asks for itself alone, and keeps nothing of this one.
            _server.Asked.Clear();
            Desk.SelectHistoryGoodForTests("metals");
            Assert.AreEqual(0, Desk.LatestHistory.RowsNewestFirst.Count);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.finance {""good"":""metals"",""sections"":[""market_history"",""order_depth""]}" }, _server.Asked);
            StringAssert.Contains("No price history is kept here for <b>metals</b>.", Desk.HistorySparkSummarySnapshot);
            StringAssert.Contains("280.00cr</b></color> ×2149", Desk.HistoryDepthSummarySnapshot);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AGoodThatACutListLeavesOutIsUnknown_AndSoIsAQuantityThatWasNotSent()
        {
            var depth = Section("port.finance", "order_depth");
            string good = depth["rows"][0].Str("good");
            Assert.IsTrue(TacSimMarketBooks.DepthOf(depth, "no_such_good", "stickney").HasData, "nobody trades it");
            depth["truncated"] = JsonNode.FromBool(true);
            Assert.IsFalse(TacSimMarketBooks.DepthOf(depth, "no_such_good", "stickney").HasData);
            Assert.IsTrue(TacSimMarketBooks.DepthOf(depth, good, "stickney").HasData);

            var metals = BookFeed.Depth("metals", new[] { (28000L, 50), (30000L, 100) }, new[] { (20000L, 5) });
            metals["rows"][0]["asks"]["rows"][0].RemoveKey("qty");
            metals["rows"][0]["bids"]["rows"][0].RemoveKey("funded_qty");
            var book = TacSimMarketBooks.DepthOf(metals, "metals", "stickney");
            CollectionAssert.AreEqual(new int?[] { null, 100 }, book.Levels.Select(level => level.Quantity));
            Assert.AreEqual((0, 0L, (int?)null), (book.TotalDepthQty, book.WeightedAvgMinor, book.Bids.Single().Quantity));
            _server.Frames["port.finance"]["order_depth"] = metals;
            OpenTrade(TradeTerminalTab.History);
            Desk.SelectHistoryGoodForTests("metals");
            _server.Pass(AnsweredMs);
            StringAssert.Contains(" · Depth: unknown", Desk.HistoryDepthSummarySnapshot);
            StringAssert.Contains("280.00cr</b></color> ×unknown", Desk.HistoryDepthSummarySnapshot);
        }

        [Test]
        public void EverySampleRowOfTheBookIsRead()
        {
            var depth = Section("port.finance", "order_depth");
            foreach (var row in depth["rows"].AsArray())
            {
                var book = TacSimMarketBooks.DepthOf(depth, row.Str("good"), "stickney");
                Assert.AreEqual(row["asks"]["rows"].AsArray().Count, book.Levels.Count, row.Str("good"));
                Assert.AreEqual(row["best_ask_minor"].IsNull ? (long?)null : row.Long("best_ask_minor"), book.Levels.FirstOrDefault()?.PriceMinor);
                Assert.AreEqual(row["best_bid_minor"].IsNull ? (long?)null : row.Long("best_bid_minor"), book.Bids.FirstOrDefault()?.PriceMinor);
            }
            var frame = _server.Frames["port.finance"];
            foreach (var row in frame["market_history"]["rows"].AsArray())
                Assert.AreEqual(row.Int("period_count"), TacSimMarketBooks.HistoryOf(frame["market_history"], frame, row.Str("good")).RowsNewestFirst.Count);
        }

        // ---- Listings, orders and debts ---------------------------------------------------------------------

        [Test]
        public void MyListingsAtAnotherPortShowHere_WithTheServersReasonOnAButtonThatIsOff()
        {
            var held = BookFeed.Listing(90, "ask", "metals", "metal concentrate", 5, 20000);
            held["can_withdraw"] = JsonNode.FromBool(false);
            held["withdraw_blocked_text"] = JsonNode.FromString("The goods of #90 are on their way to a buyer.");
            Section("port.finance", "my_listings")["rows"].Add(held);
            var silent = BookFeed.Listing(89, "bid", "metals", "metal concentrate", 5, 20000);
            silent.RemoveKey("can_withdraw");
            silent.RemoveKey("quantity");
            Section("port.finance", "my_listings")["rows"].Add(silent);
            OpenTrade(TradeTerminalTab.History);
            StringAssert.Contains("[MY ASK #88] structural alloy stock · 20 x 300.00cr [Stickney Yards]", Words("MyListingCard_88"));
            StringAssert.Contains("The goods of #90 are on their way to a buyer.", Words("MyListingCard_90"));
            Assert.IsFalse(Button("MyListingCard_90", "WITHDRAW").interactable);
            StringAssert.Contains("unknown x 200.00cr", Words("MyListingCard_89"));
            StringAssert.Contains("The server did not say whether you can.", Words("MyListingCard_89"));
            Assert.IsFalse(Button("MyListingCard_89", "WITHDRAW").interactable);

            Button("MyListingCard_88", "WITHDRAW").onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("it ends the listing and forfeits its fee.", Words("HistoryViewport"));
            Button("MyListingCard_88", "CONFIRM WITHDRAW").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/withdraw 88" }, _sent);
            Assert.IsFalse(Button("MyListingCard_88", "SENT").interactable);
            // The server refused, so the row is there still, and it can be pressed again.
            _server.Pass(AnsweredMs);
            Assert.IsTrue(Button("MyListingCard_88", "WITHDRAW").interactable);
            Section("port.finance", "my_listings")["rows"].AsArray().RemoveAt(0);
            _server.Change("port.finance/my_listings");
            Follow();
            Assert.AreEqual(2, Desk.ParsedPersonalListingCount);
        }

        // No hint tells that a listing has run out.
        [Test]
        public void AListingSaysHowLongItStands_AndIsReadAgainWhenItHasRunOut()
        {
            var row = Section("port.finance", "my_listings")["rows"][0];
            long now = _server.Frames["port.finance"].Long("now_utc");
            row["expires_utc"] = JsonNode.FromLong(now + 7200);
            var silent = BookFeed.Listing(89, "bid", "metals", "metal concentrate", 5, 20000);
            silent.RemoveKey("is_open");
            Section("port.finance", "my_listings")["rows"].Add(silent);
            Rows("my_orders");
            Rows("obligations");
            OpenTrade(TradeTerminalTab.History);
            StringAssert.Contains("[Stickney Yards] · open for 2h", Words("MyListingCard_88"));
            StringAssert.Contains(" · unknown", Words("MyListingCard_89"));
            Time.unscaledTime += 7190;
            Follow();
            CollectionAssert.IsEmpty(_server.Asked);
            row["is_open"] = JsonNode.FromBool(false);
            Time.unscaledTime += 12;
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.finance {""sections"":[""my_listings""]}" }, _server.Asked);
            StringAssert.Contains("[Stickney Yards] · run out or sold", Words("MyListingCard_88"));
            Time.unscaledTime += 7200;
            Follow();
            Assert.AreEqual(1, _server.Asked.Count, "it asks once");
        }

        [Test]
        public void ARowWithoutItsNumberHasNoLiveButton()
        {
            var listing = BookFeed.Listing(89, "bid", "metals", "metal concentrate", 5, 20000);
            var order = BookFeed.Order(9, "open", 5, "metal concentrate", 100);
            var debt = BookFeed.Debt(14, 25000, "Ceres Freeport");
            bool[] Live() => new[]
            {
                TacSimMarketBooks.ListingsOf(BookFeed.List(listing), JsonNode.Null).Single().Withdraw.Interactable,
                TacSimMarketBooks.OrdersOf(BookFeed.List(order)).Single().IsOpen,
                TacSimMarketBooks.DebtsOf(BookFeed.List(debt)).Single().Pay.Interactable
            };
            CollectionAssert.AreEqual(new[] { true, true, true }, Live());
            foreach (var row in new[] { listing, order, debt }) row.RemoveKey("id");
            CollectionAssert.AreEqual(new[] { false, false, false }, Live());
        }

        private InputField[] OpenBid()
        {
            Section("port.trade", "locker")["open"] = JsonNode.FromBool(true);
            Section("port.trade", "locker")["vault_id"] = JsonNode.FromLong(77);
            OpenTrade(TradeTerminalTab.History);
            Desk.SetPersonalBidOpen(true);
            return Card("PostBidInputsRow").GetComponentsInChildren<InputField>(true);
        }

        /// <summary>The server multiplies the price of one unit that it was sent.</summary>
        [TestCase("1.005", "101", "1010.00cr", "10.10cr")]
        [TestCase("1.004", "100", "1000.00cr", "10.00cr")]
        public void ABidNamesWhatItsCommandCosts(string typed, string price, string held, string fee)
        {
            var boxes = OpenBid();
            boxes[0].text = "1000";
            boxes[1].text = typed;
            StringAssert.Contains($"ESCROW: {held} into vault#77 · LISTING FEE: {fee}", Desk.BidEscrowHintSnapshot);
            var post = Button("PostBidInputsRow", "Post Bid");
            post.onClick.Invoke();
            StringAssert.Contains($"it holds {held} for the bid, and pays a listing fee of {fee}.", Words("HistoryViewport"));
            post.onClick.Invoke();
            StringAssert.Contains($" qty=1000 price={price} ", _sent.Single());
        }

        [TestCase("1000", "99999999999999999999999999")]
        [TestCase("2000000000", "200000000")]
        public void ABidBeyondEveryNumberIsOff_AndTheLineBelowItFollows(string quantity, string price)
        {
            var boxes = OpenBid();
            boxes[0].text = "1000";
            boxes[1].text = "1";
            StringAssert.Contains("ESCROW: 1000.00cr", Desk.BidEscrowHintSnapshot);
            boxes[0].text = quantity;
            boxes[1].text = price;
            StringAssert.DoesNotContain("ESCROW", Desk.BidEscrowHintSnapshot);
            Assert.IsFalse(Button("PostBidInputsRow", "Post Bid").interactable);
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalBidCommand("metals", int.Parse(quantity), decimal.Parse(price), 77UL));
        }

        [Test]
        public void ABidThatTheBalanceCoversOnlyByItsTypedPriceIsOff()
        {
            // 1000 x 1.01 and the fee are 1020.10cr. The typed price alone would make 1015.05cr.
            _server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(102_009);
            var boxes = OpenBid();
            boxes[0].text = "1000";
            boxes[1].text = "1.005";
            StringAssert.Contains("INSUFFICIENT CREDITS", Desk.BidEscrowHintSnapshot);
            Assert.IsFalse(Button("PostBidInputsRow", "Post Bid").interactable);
        }

        [Test]
        public void APriceUnderHalfACentHasNoLiveButton()
        {
            Set(Row("port.finance", "assets", 0), @"{""kind"":""ship"",""is_personal"":true}");
            var boxes = OpenBid();
            boxes[0].text = "1000";
            boxes[1].text = "0.004";
            Assert.IsFalse(Button("PostBidInputsRow", "Post Bid").interactable);
            Desk.SetPersonalPostOpen(true);
            Follow();
            var ask = Card("PostAskInputsRow").GetComponentsInChildren<InputField>(true);
            var post = Button("PostAskInputsRow", "Post Ask");
            Assert.IsFalse(post.interactable, "nothing is chosen to sell");
            Desk.PostTarget.Choose(Row("port.finance", "assets", 0).Str("object_id"));
            Assert.IsTrue(post.interactable);
            ask[0].text = "0.004";
            Assert.IsFalse(post.interactable);
            StringAssert.Contains("Enter a price of 0.01cr or more.", Desk.PersonalPostPricingHintSnapshot);
        }

        [Test]
        public void AnAskNamesItsListingFee_AndAsksAgainWhenTheFeeChanges()
        {
            var ship = Row("port.finance", "assets", 0);
            Set(ship, @"{""kind"":""ship"",""is_personal"":true}");
            var lot = Section("port.finance", "lots")["rows"].AsArray().First(row => !row.Bool("is_listed") && row.Bool("is_personal"));
            lot.RemoveKey("quantity");
            OpenTrade(TradeTerminalTab.History);
            Desk.SetPersonalPostOpen(true);
            Follow();
            var ask = Card("PostAskInputsRow").GetComponentsInChildren<InputField>(true);
            var post = Button("PostAskInputsRow", "Post Ask");
            void Asks(string fee)
            {
                post.onClick.Invoke();
                StringAssert.Contains($"it sells {Desk.PostTarget.Shown}, and pays a listing fee of {fee}.", Words("HistoryViewport"));
                StringAssert.Contains($"LISTING FEE: {fee}", Desk.PersonalPostPricingHintSnapshot);
                CollectionAssert.IsEmpty(_sent);
            }
            // A ship is one piece.
            Desk.PostTarget.Choose(ship.Str("object_id"));
            Asks("10.00cr");
            ask[0].text = "4000.5";
            Asks("40.00cr");
            // The feed does not say the size of this lot. Then it does, and the command stays the same.
            Desk.PostTarget.Choose(lot.Str("lot"));
            Asks("1%, at least 10.00cr");
            lot["quantity"] = JsonNode.FromLong(10);
            _server.Change("port.finance/lots");
            Follow();
            Asks("400.05cr");
            post.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"+market/post {lot.Str("lot")} price=400050 days=7" }, _sent);
        }

        [TestCase("WITHDRAW", "+market/withdraw 88")]
        [TestCase("ACCEPT QUOTE", "+market/accept #6")]
        [TestCase("Post Ask", "+market/post lot#")]
        [TestCase("Post Bid", "+market/bid tacsim:")]
        public void WhatThePlayerChangesOnTheBoard_StandsOnTheExchangeTabToo(string act, string sends)
        {
            Section("port.trade", "locker")["open"] = JsonNode.FromBool(true);
            Section("port.trade", "locker")["vault_id"] = JsonNode.FromLong(77);
            OpenTrade(TradeTerminalTab.History);
            Button button = act == "WITHDRAW" ? Button("MyListingCard_88", act)
                : act == "ACCEPT QUOTE" ? Button("OpenQuoteCard_6", act)
                : Button(act == "Post Ask" ? "PostAskInputsRow" : "PostBidInputsRow", act);
            if (act == "Post Ask")
            {
                Desk.SetPersonalPostOpen(true);
                Follow();
                Desk.PostTarget.Buttons[0].onClick.Invoke();
                _server.Asked.Clear();
            }
            button.onClick.Invoke();
            Follow();
            Assert.AreEqual(0, _server.Asked.Count(ask => ask.StartsWith("port.trade")), "the first press changes nothing");
            _server.Frames["port.trade"]["listings"].AsArray().RemoveAt(0);
            button.onClick.Invoke();
            StringAssert.StartsWith(sends, _sent.Single());
            Follow();
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
            Assert.AreEqual(19, Trade.Listings.Count);
        }

        [Test]
        public void ManyQuotesAcceptedAtOnce_AskForTheBoardAgainWhenTheLastIsOver()
        {
            var orders = Section("port.finance", "my_orders")["rows"];
            orders.Add(BookFeed.Order(7, "open", 1, "metal concentrate", 100));
            OpenTrade(TradeTerminalTab.History);
            Assert.IsTrue(Desk.TriggerAcceptAllOpenQuotesForTests() || Desk.TriggerAcceptAllOpenQuotesForTests());
            Settles(6);
            Assert.AreEqual(2, _sent.Count);
            _server.Asked.Clear();
            _server.Frames["port.trade"]["listings"].AsArray().RemoveAt(0);
            Settles(7);
            Follow();
            Assert.AreEqual((1, 19), (_server.Asked.Count(ask => ask.StartsWith("port.trade")), Trade.Listings.Count));
        }

        // The server takes one act of a player at a time.
        [Test]
        public void NoOtherTradeGoesOutBesideARun_OfWhicheverWindow()
        {
            Section("port.finance", "my_orders")["rows"].Add(BookFeed.Order(7, "open", 1, "metal concentrate", 100));
            OpenTrade(TradeTerminalTab.History);
            void Withdraw()
            {
                foreach (string label in new[] { "WITHDRAW", "CONFIRM WITHDRAW" })
                    Card("MyListingCard_88").GetComponentsInChildren<Button>(true).FirstOrDefault(b => Label(b) == label)?.onClick.Invoke();
            }
            Assert.IsTrue(Desk.TriggerAcceptAllOpenQuotesForTests() || Desk.TriggerAcceptAllOpenQuotesForTests());
            Withdraw();
            Assert.AreEqual(1, _sent.Count);
            StringAssert.Contains("Not sent: the commands before this one are still on their way.", Words("HistoryViewport"));
            Assert.IsTrue(Trade.IsTradeOut("+market/buy 73=1"));
            Assert.IsFalse(Desk.TriggerAcceptAllOpenQuotesForTests() || Desk.TriggerAcceptAllOpenQuotesForTests());
            // What the game says does not end it. What the section shows does.
            Hears("Queued.", "Done.", "Queued.", "Done.");
            Follow();
            Assert.AreEqual(1, _sent.Count);
            Settles(6);
            Assert.AreEqual(2, _sent.Count);
            Settles(7);
            Follow();
            Assert.IsFalse(Trade.IsTradeOut("+market/buy 73=1"));

            _coord.CoordinatorBatchQueueForTests.Enqueue(new[] { "+market/buy 1=1", "+market/buy 2=1" }, _ => { });
            Withdraw();
            Assert.AreEqual(2, _sent.Count);
            _coord.CoordinatorBatchQueueForTests.Stop(null);
            Withdraw();
            Assert.AreEqual("+market/withdraw 88", _sent.Last());
        }

        [Test]
        public void AnOrderIsAcceptedOnTheSecondPress_AndStaysOnTheDeskUntilItsGoodsLand()
        {
            var nameless = BookFeed.Order(9, "open", 5, "metal concentrate", 1);
            nameless.RemoveKey("total_minor");
            nameless.RemoveKey("total_text");
            Section("port.finance", "my_orders")["rows"].Add(nameless);
            OpenTrade(TradeTerminalTab.History);
            StringAssert.Contains("[QUOTE #6] 1 × structural alloy stock = 450.00cr at Stickney Yards · open until 10:15 UTC", Words("OpenQuoteCard_6"));
            StringAssert.Contains("= unknown at", Words("OpenQuoteCard_9"));
            Assert.AreEqual(0, Card("OpenQuoteCard_9").GetComponentsInChildren<Button>(true).Length, "nobody pays what they were not told");
            // The money goes and comes back, and the card goes by what there is now.
            foreach (var (minor, words) in new[] { (0L, "[SHORT 450.00cr]"), (2_500_000L, "[AFFORDABLE]") })
            {
                _server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(minor);
                _server.Change("port.trade/balance");
                Follow();
                StringAssert.Contains(words, Words("OpenQuoteCard_6"));
            }
            Button("OpenQuoteCard_6", "ACCEPT QUOTE").onClick.Invoke();
            StringAssert.Contains("Press again to pay 450.00cr for quote #6.", Words("HistoryViewport"));
            Button("OpenQuoteCard_6", "CONFIRM ACCEPT").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/accept #6" }, _sent);
            Assert.IsFalse(Button("OpenQuoteCard_6", "SENT").interactable);

            var order = Row("port.finance", "my_orders", 0);
            order["state"] = JsonNode.FromString("paid");
            order["expires_utc"] = JsonNode.Null;
            _server.Pass(AnsweredMs);
            StringAssert.Contains("paid, the goods are on their way", Words("OpenQuoteCard_6"));
            Assert.AreEqual(0, Card("OpenQuoteCard_6").GetComponentsInChildren<Button>(true).Length);
            // A price that has run out is told by no hint, so the desk asks once when the time is there.
            order["state"] = JsonNode.FromString("settled");
            _server.Change("port.finance/my_orders");
            Follow();
            StringAssert.Contains("settled", Words("OpenQuoteCard_6"));
        }

        /// <summary>Unit OE: the goods of a sale can be asked for again, while the server says so.</summary>
        [Test]
        public void TheGoodsOfASaleAreAskedForAgain_OnTheSecondPress()
        {
            OpenTrade(TradeTerminalTab.History);
            StringAssert.Contains("[SALE #7] 1 × metal concentrate for 280.00cr at Stickney Yards · waits for its goods", Words("SaleCard_7"));
            Button("SaleCard_7", "ASK AGAIN").onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to ask again for the hand-over of sale #7. It pays nothing.", Words("HistoryViewport"));
            Button("SaleCard_7", "CONFIRM ASK").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/accept 7" }, _sent);
            Assert.IsFalse(Button("SaleCard_7", "SENT").interactable);

            var sale = Row("port.finance", "my_sales", 0);
            sale["can_ask_again"] = JsonNode.FromBool(false);
            sale["ask_again_blocked_text"] = JsonNode.FromString("Those goods are already in.");
            _server.Change("port.finance/my_sales");
            Follow();
            StringAssert.Contains("— Those goods are already in.", Words("SaleCard_7"));
            Assert.IsFalse(Button("SaleCard_7", "ASK AGAIN").interactable);
            Rows("my_sales");
            _server.Change("port.finance/my_sales");
            Follow();
            StringAssert.Contains("No sale of yours waits for its goods.", Words("SalesLine"));
        }

        [Test]
        public void ADebtNamesItsAmount_AndACommandGoesOutOnlyWhereTheServerTakesOne()
        {
            var forThem = BookFeed.Debt(61, 5000, "Ceres Freeport");
            forThem["is_personal"] = JsonNode.FromBool(false);
            var toMe = BookFeed.Debt(62, 5000, "Ceres Freeport");
            toMe["role"] = JsonNode.FromString("creditor");
            var unsaid = BookFeed.Debt(63, 5000, "Ceres Freeport");
            unsaid.RemoveKey("amount_text");
            foreach (var debt in new[] { BookFeed.Debt(14, 25000, "Ceres Freeport", "delinquent"), forThem, toMe, unsaid })
                Section("port.finance", "obligations")["rows"].Add(debt);
            OpenTrade(TradeTerminalTab.History);
            Assert.AreEqual(3, Desk.ParsedDebtCount);
            // The berth's rent is taken by itself, and the server says so.
            string rent = Section("port.finance", "obligations")["rows"].AsArray()[0].Str("id");
            StringAssert.Contains($"[DUE] Debt #{rent} · 5.00cr to Stickney Yards — #{rent} is taken from your account when it falls due.", Words($"DebtCard_{rent}"));
            Assert.IsFalse(Button($"DebtCard_{rent}", "PAY NOW").interactable);
            StringAssert.Contains("unknown to Ceres Freeport — The server did not say how much it is.", Words("DebtCard_63"));
            Assert.IsFalse(Button("DebtCard_63", "PAY NOW").interactable);
            StringAssert.Contains("[DELINQUENT] Debt #14 · 250.00cr", Words("DebtCard_14"));
            Button("DebtCard_14", "PAY NOW").onClick.Invoke();
            StringAssert.Contains("Press again to pay 250.00cr for debt #14.", Words("HistoryViewport"));
            Button("DebtCard_14", "CONFIRM PAY").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+debts/pay 14" }, _sent);
            Assert.IsFalse(Button("DebtCard_14", "SENT").interactable);
        }

        // ---- The credit line --------------------------------------------------------------------------------

        [Test]
        public void TheSheetShowsTheCreditLine_ThatThereIsNone_AndWhatIsUnknown()
        {
            OpenClient();
            Follow();
            _server.Asked.Clear();
            _coord.Hud.CharacterSheet.SetOpen(true);
            Follow();
            CollectionAssert.Contains(_server.Asked, @"port.finance {""sections"":[""credit"",""coop""]}");
            CollectionAssert.DoesNotContain(_sent, "+credit");
            string Line()
            {
                _coord.Hud.CharacterSheet.RefreshContents();
                return _coord.Hud.CharacterSheet.PilotSummarySnapshot.Split('\n').Single(l => l.Contains("CREDIT LINE:"));
            }
            string Sum(string name) => Section("port.finance", "credit").Str(name);
            StringAssert.EndsWith($"Posted {Sum("posted_text")} · Held {Sum("held_text")} · Available <b>{Sum("available_text")}</b>", Line());
            Section("port.finance", "credit").RemoveKey("held_text");
            _server.Change("port.finance/credit");
            Follow();
            StringAssert.Contains("Held unknown", Line());
            _server.Frames["port.finance"]["credit"] = JsonNode.Null;
            _server.Change("port.finance/credit");
            Follow();
            StringAssert.EndsWith("No credit account open", Line());
            _coord.Hud.CharacterSheet.SetOpen(false);
            Follow(0);
            _server.Asked.Clear();
            _server.Change("port.finance/credit");
            Follow();
            CollectionAssert.IsEmpty(_server.Asked.Where(ask => ask.StartsWith("port.finance")));
        }

        // ---- The proving bench ------------------------------------------------------------------------------

        [Test]
        public void TheProvingBenchReadsItsFeed_AndTheReportPageByPage()
        {
            _server.Frames["mind.bulk"] = JsonNode.Parse(@"{""schema"":{""id"":""mind.bulk"",""version"":1},""report"":null,""runs"":[
                {""run"":11,""state"":""cancel_requested"",""games"":20,""charged_unit_ms"":0,""can_cancel"":true,""can_forget"":false},
                {""run"":10,""state"":""running"",""games"":20,""charged_unit_ms"":66000,""can_cancel"":true,""can_forget"":false},
                {""run"":9,""state"":""complete"",""games"":30,""can_cancel"":false,""can_forget"":true}]}");
            _server.Frames["mind.bulk run"] = JsonNode.Parse(@"{""schema"":{""id"":""mind.bulk"",""version"":1},""runs"":[],""report"":{""run"":9,""page"":1,""pages"":2,""lines"":[""Win rate: 63.3% (19-11)"",""Seeds: 15""]}}");
            OpenTrade(TradeTerminalTab.Industry);
            Desk.SetBenchOpen(true);
            _sent.Clear();
            Follow();
            CollectionAssert.Contains(_server.Asked, "mind.bulk {}");
            StringAssert.Contains("[PROVE #10] running · 20 games · 1.1 unit-min", Words("ProvingRunCard_10"));
            StringAssert.Contains("30 games · unknown unit-min", Words("ProvingRunCard_9"));
            CollectionAssert.AreEqual(new[] { "CANCEL" }, Card("ProvingRunCard_10").GetComponentsInChildren<Button>(true).Select(Label));
            CollectionAssert.AreEqual(new[] { "REPORT", "FORGET" }, Card("ProvingRunCard_9").GetComponentsInChildren<Button>(true).Select(Label));
            Assert.AreEqual(0, Card("ProvingRunCard_11").GetComponentsInChildren<Button>(true).Length);

            _server.Asked.Clear();
            Button("ProvingRunCard_9", "REPORT").onClick.Invoke();
            StringAssert.Contains("Loading...", Words("ProvingReportCard"));
            _server.Pass(AnsweredMs);
            StringAssert.Contains("[REPORT #9 P1/2] Win rate: 63.3% (19-11)\nSeeds: 15", Words("ProvingReportCard"));
            Button("ProvingReportCard", "NEXT P").onClick.Invoke();
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"mind.bulk {""run"":9,""page"":1}", @"mind.bulk {""run"":9,""page"":2}" }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
            Button("ProvingRunCard_10", "CANCEL").onClick.Invoke();
            Button("ProvingRunCard_10", "CONFIRM").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "@mind/cancel 10" }, _sent);
            _server.Pass(AnsweredMs);

            // No hint tells of a run, so the bench reads its list again after the act.
            _sent.Clear();
            var started = _server.Frames["mind.bulk"].Clone();
            started["runs"].Add(JsonNode.Parse(@"{""run"":12,""state"":""queued"",""games"":20,""can_cancel"":true,""can_forget"":false}"));
            _server.Frames["mind.bulk"] = started;
            _coord.Hud.GetComponentsInChildren<InputField>(true).First(input => input.GetComponentsInChildren<Text>(true).Any(t => t.text == "Your mind")).text = "scout";
            Press("Prove");
            Press("CONFIRM RUN");
            StringAssert.StartsWith("@mind/prove ", _sent.Single());
            _server.Pass(AnsweredMs);
            StringAssert.Contains("[PROVE #12] queued", Words("ProvingRunCard_12"));
        }

        [Test]
        public void AnAnswerThatChangesNothingOnTheIndustryTab_LeavesItsCardsAndThePicksAlone()
        {
            Bay(TacSimBayRows.Row(string.Empty, TacSimBayRows.Job("armor:hull", 120), TacSimBayRows.Job("mend:drive", 600)));
            OpenTrade(TradeTerminalTab.Industry);
            Desk.BayPickForTests("armor:hull").onClick.Invoke();
            int drawn = Desk.IndustryDrawCount;
            _server.Change("port.trade/ship", "port.trade/locker", "port.trade/balance", "port.fleet/hulls");
            Follow();
            _server.Panel("scenes", "keyframe", JsonNode.Parse("null"));
            Follow();
            Desk.RefreshIndustryCards();
            Assert.AreEqual(drawn, Desk.IndustryDrawCount);
            Section("port.trade", "ship")["stowage"]["tank_kg"] = JsonNode.FromLong(9_000);
            _server.Change("port.trade/ship");
            Follow();
            Assert.AreEqual(drawn, Desk.IndustryDrawCount, "no row of the works has the tank");
            Bay(TacSimBayRows.Row(string.Empty, TacSimBayRows.Job("armor:hull", 130), TacSimBayRows.Job("mend:drive", 600)));
            _server.Change("port.industry/bay");
            Follow();
            Assert.Greater(Desk.IndustryDrawCount, drawn);
        }
    }
}
