using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>Past prices, the order book, the player's own listings, orders and sales, asks and bids, and the lots, in a whole client that talks to the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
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

        // ---- The lots -----------------------------------------------------------------------------------

        [Test]
        public void ALotIsSplitAndMergedOnOnePress_AndDissolvedOnTheSecond()
        {
            var lots = Section(Finance, "lots")["rows"];
            string one = lots[0].Str("lot"), two = lots[1].Str("lot");
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.finance {""sections"":[""lots""]}" }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
            Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
            Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@inv/merge {one},{two}" }, _sent, "it goes out once");
            Follow();
            _sent.Clear();
            Desk.LotButtons($"SPLIT OFF {lots[0].Long("quantity") / 2}")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@inv/split {one}={lots[0].Long("quantity") / 2}" }, _sent);
            Follow();
            _sent.Clear();
            Desk.LotButtons("DISSOLVE")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Desk.LotButtons("CONFIRM DISSOLVE")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@inv/dissolve {one}" }, _sent);
            Desk.LotButtons("POST ASK")[0].onClick.Invoke();
            Assert.IsTrue(Desk.IsPersonalPostOpen);
        }

        [Test]
        public void ADoublePressOnALotGoesOutOnce_AlsoWhenAnEarlierReadHadFailed()
        {
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            _server.Refusal = "Busy.";
            Hint("lots");
            void Twice()
            {
                Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
                Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
            }
            Twice();
            Assert.AreEqual(1, _sent.Count);
            // The read that belongs to it fails too. Nobody waits any more.
            Follow();
            Twice();
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void ALotThatIsDissolvedOnTheSecondPressGoesOut_AlsoWhileTheListIsReadAgain()
        {
            string one = Section(Finance, "lots")["rows"][0].Str("lot");
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            Desk.LotButtons("DISSOLVE")[0].onClick.Invoke();
            _server.Change($"{Finance}/lots");
            Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent, "an act of one press waits for the list");
            Desk.LotButtons("CONFIRM DISSOLVE")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@inv/dissolve {one}" }, _sent);
            Assert.IsNotEmpty(Desk.LotButtons("SENT"));
        }

        [Test]
        public void ADoublePressOnCrystallizeMakesOneLot()
        {
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            Desk.TriggerCrystallizeForTests("metals", 6);
            Desk.TriggerCrystallizeForTests("metals", 6);
            Assert.AreEqual(1, _sent.Count(command => command.StartsWith("@inv/crystallize")));
            Follow();
            Desk.TriggerCrystallizeForTests("metals", 6);
            Assert.AreEqual(2, _sent.Count(command => command.StartsWith("@inv/crystallize")));
        }

        [Test]
        public void ALotThatAListingHoldsSaysWhyNothingCanBeDoneWithIt()
        {
            var held = RowWith("lots", "is_listed", true);
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            StringAssert.Contains("A listing that sells it holds it.", Desk.LotsShown);
            StringAssert.Contains(held.Str("dissolve_blocked_text"), Desk.LotsShown);
            held.RemoveKey("is_listed");
            Hint("lots");
            StringAssert.Contains("Whether a listing holds it is unknown.", Desk.LotsShown);
        }

        // ---- Lists to choose from -----------------------------------------------------------------------

        [Test]
        public void ALotToSellIsChosen_AndOneThatAListingHoldsIsNoChoice()
        {
            var lots = Section(Finance, "lots")["rows"].AsArray();
            var free = lots.First(row => !row.Bool("is_listed"));
            Set(Row(Finance, "assets", 0), @"{""kind"":""ship"",""is_personal"":true}");
            var ship = Row(Finance, "assets", 0);
            OpenTrade(TradeTerminalTab.History);
            Press("Post Ask");
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.finance {""sections"":[""lots"",""assets""]}" }, _server.Asked);
            Assert.AreEqual(lots.Count(row => !row.Bool("is_listed")) + 1, Desk.PostTarget.Buttons.Count);
            Desk.PostTarget.Buttons[0].onClick.Invoke();
            Assert.AreEqual($"{What(free)}, in {free.Str("vault_name")}", Desk.PostTarget.Shown);
            // The helper presses past the button that asks with its own words, and the way out asks then.
            Desk.TriggerPersonalPostSubmitForTests();
            CollectionAssert.IsEmpty(_sent);
            Desk.TriggerPersonalPostSubmitForTests();
            CollectionAssert.AreEqual(new[] { $"+market/post {free.Str("lot")} price=25000 days=7" }, _sent);
            Desk.PostTarget.Buttons[Desk.PostTarget.Buttons.Count - 1].onClick.Invoke();
            Assert.AreEqual((ship.Str("object_id"), $"{ship.Str("object_name")} ({ship.Str("object_id")})"), (Desk.PostTarget.Value, Desk.PostTarget.Shown));
        }

        [Test]
        public void NoShipThatIsLentGivenUpOrFrozenIsOffered_AndNothingWhoseOwnerIsNotKnown()
        {
            JsonNode Changed(JsonNode row, string changes)
            {
                var copy = row.Clone();
                Set(copy, changes);
                return copy;
            }
            const string Kestrel = @"""is_personal"":false,""owner"":{""kind"":""organization"",""id"":4,""name"":""Kestrel""}";
            var own = Changed(Row(Finance, "assets", 0), @"{""kind"":""ship"",""is_personal"":true}");
            var lot = Row(Finance, "lots", 0);
            PortSectionView View(params JsonNode[] rows) => new PortSectionView(PortSectionState.Data, BookFeed.List(rows));
            var none = TacSimLotActs.SaleChoices(
                View(Changed(lot, @"{""is_personal"":null}"), Changed(lot, @"{""is_personal"":false,""organization_id"":null}")),
                View(
                    Changed(own, @"{""object_id"":""#91"",""is_personal"":false,""encumbrances"":null}"),
                    Changed(own, $@"{{""object_id"":""#92"",{Kestrel},""encumbrances"":null}}"),
                    Changed(own, @"{""object_id"":""#93"",""lifecycle"":""abandoned""}"),
                    Changed(own, @"{""object_id"":""#94"",""is_frozen"":true}")));
            CollectionAssert.IsEmpty(none.Rows.Select(row => row.Value));
            Assert.AreEqual("You have nothing to sell", none.Hint);
            var theirs = TacSimLotActs.SaleChoices(View(), View(Changed(own, $"{{{Kestrel}}}"))).Rows.Single();
            Assert.AreEqual((own.Str("object_id"), "#4", $"{own.Str("object_name")} ({own.Str("object_id")}), of Kestrel"), (theirs.Value, theirs.Seller, theirs.Label));
        }

        [Test]
        public void AnOrganizationsLotIsSoldInItsName_AndTheFirstPressSaysWhat()
        {
            LoseAShip();
            Set(Cargo, @"{""is_personal"":false,""organization_id"":4,""organization_name"":""Kestrel"",""is_listed"":false}");
            OpenTrade(TradeTerminalTab.History);
            Press("Post Ask");
            Follow();
            Assert.IsFalse(Button("PostAskInputsRow", "Post Ask").interactable, "nothing is chosen");
            Desk.PostTarget.Choose(Cargo.Str("lot"));
            Button("PostAskInputsRow", "Post Ask").onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"it sells {What(Cargo)}, in {Cargo.Str("vault_name")}, of Kestrel, and pays a listing fee of ", Words("HistoryViewport"));
            Button("PostAskInputsRow", "CONFIRM POST").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"+market/post {Cargo.Str("lot")} price=25000 days=7 as=#4" }, _sent);
        }

        [Test]
        public void ThePriceHelpIsAboutTheGoodOfTheChosenLot_AlsoAfterThePanelWasHidden()
        {
            // The good of the History tab is another one than that of the lot.
            Assert.AreNotEqual("metals", Desk.SelectedHistoryGood);
            var lot = Row(Finance, "lots", 0);
            Set(lot, @"{""good"":""metals"",""is_listed"":false,""is_personal"":true}");
            OpenTrade(TradeTerminalTab.History);
            Press("Post Ask");
            Follow();
            string before = Desk.PersonalPostPricingHintSnapshot;
            Desk.PostTarget.Choose(lot.Str("lot"));
            string hint = Desk.PersonalPostPricingHintSnapshot;
            Assert.AreNotEqual(before, hint);
            Desk.SetPersonalPostOpen(false);
            Follow();
            Desk.SetPersonalPostOpen(true);
            Follow();
            Assert.AreEqual((lot.Str("lot"), hint), (Desk.PostTarget.Value, Desk.PersonalPostPricingHintSnapshot));
        }

        /// <summary>The form for an ask and the desk of the vaults read the lots each with a pane of its own. One question serves both.</summary>
        [Test]
        public void TheAskAndTheVaults_ReadTheLotsApart_WithOneQuestion()
        {
            OpenTrade(TradeTerminalTab.History);
            _server.Asked.Clear();
            Press("Post Ask");
            Desk.SetVaultsOpen(true);
            Follow();
            Assert.AreEqual(1, AskedFor("lots"), string.Join("\n", _server.Asked));
            Assert.AreEqual(1, AskedFor("assets"));
            string chosen = Row(Finance, "lots", 0).Str("lot");
            Desk.PostTarget.Choose(chosen);
            Desk.SetVaultsOpen(false);
            Follow();
            Assert.AreEqual(chosen, Desk.PostTarget.Value, "the form keeps its lots when the vaults close");
            _server.Asked.Clear();
            _server.Change("port.finance/lots");
            Follow();
            Assert.AreEqual(1, AskedFor("lots"));
        }

        [Test]
        public void TheChoicesOfWhatToSell_HaveRoomForTheirWords() =>
            Assert.AreEqual(1, Card("PostAskTargetRow").GetComponentsInChildren<Button>(true).Length);
    }
}
