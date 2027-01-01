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
    }
}
