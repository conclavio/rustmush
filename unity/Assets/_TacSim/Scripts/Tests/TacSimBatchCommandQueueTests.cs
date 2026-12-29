using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// Several acts, sent one by one (doc 53 unit CL.41). A run goes by what the section of each act shows, and by no line.
    /// The twin of `batchRun.test.ts` of the web.
    /// </summary>
    public sealed class TacSimBatchCommandQueueTests
    {
        private const double AnsweredMs = Net.PortFeedStore.GatherMs + RecordedPortServer.UsualLatencyMs + 5;
        private RecordedPortServer _server;
        private TacSimBatchCommandQueue _queue;
        private List<string> _sent;
        private List<string> _stops;
        private int _ends;
        private float _now;

        [SetUp]
        public void Begin()
        {
            _server = new RecordedPortServer();
            _sent = new List<string>();
            _stops = new List<string>();
            _ends = 0;
            _now = 0f;
            _queue = new TacSimBatchCommandQueue { Feeds = _server.Client.PortFeeds, OnStopped = _stops.Add };
        }

        [TearDown]
        public void End() => _server.Dispose();

        private void Pass(float seconds = 0f)
        {
            _server.Pass(AnsweredMs);
            _queue.Tick(_now);
            _now += seconds;
            _queue.Tick(_now);
        }

        private void Start(params string[] commands)
        {
            _queue.Enqueue(commands, _sent.Add, _ => _ends++);
            Pass();
        }

        private void Rows(string feed, string section, params string[] rows) =>
            _server.Frames[feed][section]["rows"] = JsonNode.Parse($"[{string.Join(",", rows)}]");
        private void Listings(params int[] ids) =>
            Rows("port.finance", "my_listings", ids.Select(id => $@"{{""id"":{id},""can_withdraw"":true}}").ToArray());

        [Test]
        public void TheNextActGoesOut_WhenTheSectionShowsThatTheLastOneIsDone()
        {
            Listings(1, 2);
            Start("+market/withdraw 1", "+market/withdraw 2");
            Pass();
            CollectionAssert.AreEqual(new[] { "+market/withdraw 1" }, _sent, "the answer does not show it yet");
            // It ends in a later tick, and the hint of the section says so.
            Listings(2);
            _server.Change("port.finance/my_listings");
            Pass();
            CollectionAssert.AreEqual(new[] { "+market/withdraw 1", "+market/withdraw 2" }, _sent);
            Listings();
            Pass();
            Assert.AreEqual((1, 0, false), (_ends, _stops.Count, _queue.IsInFlight));
        }

        [Test]
        public void AnActThatDoesNotShowStopsTheRun_AndThePlayerReadsWhatWasNotSent()
        {
            Listings(1, 2, 3);
            Start("+market/withdraw 1", "+market/withdraw 2", "+market/withdraw 3");
            Listings(2, 3);
            Pass();
            Pass(9f);
            CollectionAssert.AreEqual(new[] { "The game does not show that the last one was done. 2 of 3 went out. Not sent: +market/withdraw 3." }, _stops);
            // Nothing of it goes out later.
            Listings();
            _server.Change("port.finance/my_listings");
            Pass(9f);
            Assert.AreEqual((2, 1), (_sent.Count, _ends));
        }

        [Test]
        public void AnActWhoseGateHasClosedIsNotSent()
        {
            Listings(1, 2);
            Start("+market/withdraw 1", "+market/withdraw 2");
            Rows("port.finance", "my_listings", @"{""id"":2,""can_withdraw"":false,""withdraw_blocked_text"":""It is held.""}");
            Pass();
            Assert.AreEqual(1, _sent.Count);
            CollectionAssert.AreEqual(new[] { "It is held. 1 of 2 went out. Not sent: +market/withdraw 2." }, _stops);
        }

        [Test]
        public void ARunWaitsForTheAnswer_WhenItsSectionHasChanged()
        {
            Listings(1, 2);
            _server.Client.PortFeeds.Show("port.finance", new[] { "my_listings" });
            Pass();
            Listings();
            _server.Change("port.finance/my_listings");
            _queue.Enqueue(new[] { "+market/withdraw 1", "+market/withdraw 2" }, _sent.Add);
            Pass();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.StartsWith("It is no longer on the list. 0 of 2 went out.", _stops.Single());
        }

        [Test]
        public void AnOrderWhoseGoodsAreOnTheirWayIsNotCollectedYet()
        {
            const string Second = @"{""id"":6,""can_collect"":true}";
            Rows("port.industry", "orders", @"{""id"":5,""can_collect"":true}", Second);
            Start("+works/collect 5", "+yard/collect 6");
            Rows("port.industry", "orders", @"{""id"":5,""can_collect"":false,""settling"":true}", Second);
            Pass();
            Assert.AreEqual(1, _sent.Count);
            Rows("port.industry", "orders", @"{""id"":5,""can_collect"":false,""settling"":false}", Second);
            _server.Change("port.industry/orders");
            Pass();
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void APurchaseIsDoneWhenItsOrderIsPaid_AndNotWhenThePriceHasMoved()
        {
            Rows("port.finance", "my_orders");
            Start("+market/buy #7=1 go max=5", "+market/buy #8=1 go max=5");
            Rows("port.finance", "my_orders", @"{""id"":21,""state"":""open""}");
            _server.Change("port.finance/my_orders");
            Pass();
            Assert.AreEqual(1, _sent.Count);
            Rows("port.finance", "my_orders", @"{""id"":21,""state"":""paid""}");
            _server.Change("port.finance/my_orders");
            Pass();
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void APurchaseIsNotDoneWhenAnOldOrderLeavesTheList()
        {
            var settled = Enumerable.Range(0, 48).Select(n => $@"{{""id"":{60 - n},""state"":""settled""}}").ToArray();
            void Orders(IEnumerable<string> rows, params string[] first)
            {
                Rows("port.finance", "my_orders", first.Concat(rows).ToArray());
                _server.Change("port.finance/my_orders");
                Pass();
            }
            const string Open = @"{""id"":61,""state"":""open""}";
            Orders(settled);
            Start("+market/buy #7=1 go max=5", "+market/buy #8=1 go max=5");
            // The refused one leaves an open order, which pushes the oldest off the end of the list.
            Orders(settled.Take(47), Open);
            Assert.AreEqual(1, _sent.Count);
            // The trades of others push out one more, and then the newest.
            Orders(settled.Take(46), Open);
            Orders(settled.Take(46).Skip(1), Open);
            Assert.AreEqual(1, _sent.Count);
            Orders(settled.Take(46).Skip(1), @"{""id"":62,""state"":""paid""}", Open);
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void ASaleAndAMoveGoByTheHold_AndARenewalByTheEndOfTheTerm()
        {
            var metals = _server.Frames["port.trade"]["ship"]["stowage"]["items"][0];
            Start("+market/sell 801=all", "@inv/move 167/metals:1=77");
            metals["qty"] = JsonNode.FromLong(2);
            Pass();
            Assert.AreEqual(2, _sent.Count);
            metals["qty"] = JsonNode.FromLong(1);
            Pass();
            Assert.AreEqual(1, _ends);

            string Claim(string block, long end) => $@"{{""site"":""ahuna_port"",""block"":""{block}"",""can_renew"":true,""claim"":{{""term_end_ic"":{end}}}}}";
            Rows("port.operations", "claims", Claim("C", 5), Claim("D", 5));
            Start("+claim/renew ahuna_port C go", "+claim/renew ahuna_port D go");
            Rows("port.operations", "claims", Claim("C", 9), Claim("D", 5));
            Pass();
            Assert.AreEqual("+claim/renew ahuna_port D go", _sent.Last());
            Assert.AreEqual(4, _sent.Count);
        }

        // ---- The sale of a whole hold --------------------------------------------------------------------------------

        private const string Soon = @"""can_sell"":false,""sell_waits"":true,""sell_blocked_text"":""Too many sales, so nothing was sold.""";
        private const string Never = @"""can_sell"":false,""sell_waits"":false,""sell_blocked_text"":""That house has no money.""";

        /// <summary>One good in the hold and the bid that takes it, 0 for none. What is sold has not left yet.</summary>
        private static string Lot(string good, int qty, int listing, string gate = @"""can_sell"":true", int sold = 0) =>
            $@"{{""good"":""{good}"",""label"":""{good}"",""qty"":{qty},""handing_over_qty"":{sold},""bid_here"":{(listing == 0 ? "null" : $@"{{""listing"":{listing},{gate}}}")}}}";

        private void Holds(params string[] lots) =>
            _server.Frames["port.trade"]["ship"]["stowage"]["items"] = JsonNode.Parse($"[{string.Join(",", lots)}]");

        private void Changes(params string[] lots)
        {
            Holds(lots);
            _server.Change("port.trade/ship");
            Pass();
        }

        private void SellsAll(params (string Good, int Listing)[] lots)
        {
            var sales = lots.ToDictionary(lot => $"+market/sell {lot.Listing}={(TacSimTradeAndShipState.IsPartGood(lot.Good) ? "1" : "all")}", lot => new TacSimBatchCommandQueue.HoldSale { Good = lot.Good, Label = lot.Good });
            _queue.Enqueue(sales.Keys.ToArray(), _sent.Add, _ => _ends++, sales);
            Pass();
        }

        private string[] Sent()
        {
            var sent = _sent.Select(command => command.Split(' ', '=')[1]).ToArray();
            _sent.Clear();
            return sent;
        }

        [Test]
        public void TheWholeHoldIsSold_WithoutASaleThatDoesNotShowOrThatNoBidTakes()
        {
            Holds(Lot("carbon_ore", 5, 8), Lot("metal_ore", 40, 5), Lot("ice_ore", 10, 7));
            SellsAll(("carbon_ore", 8), ("metal_ore", 5), ("ice_ore", 7));
            CollectionAssert.AreEqual(new[] { "8" }, Sent());
            // The server may have been busy, so it goes out once more.
            Pass(9f);
            CollectionAssert.AreEqual(new[] { "8" }, Sent());
            // Another bid than the one that the player agreed to gets nothing.
            Changes(Lot("carbon_ore", 5, 8), Lot("metal_ore", 40, 6), Lot("ice_ore", 10, 7));
            Pass(9f);
            CollectionAssert.AreEqual(new[] { "7" }, Sent());
            Changes(Lot("carbon_ore", 5, 8), Lot("metal_ore", 40, 6));
            CollectionAssert.IsEmpty(Sent());
            Assert.AreEqual((1, false), (_ends, _queue.IsInFlight));
            CollectionAssert.AreEqual(new[]
            {
                "The sale of the hold is over. 2 of 3 went out. Not sold: carbon_ore. The game does not show that it was sold. Not sold: metal_ore. Its bid takes no more of it."
            }, _stops);
        }

        [Test]
        public void GoodsThatAreSoldAndHaveNotLeftYetHoldNothingUp()
        {
            Holds(Lot("metal_ore", 40, 5), Lot("ice_ore", 10, 7));
            SellsAll(("metal_ore", 5), ("ice_ore", 7));
            Sent();
            Changes(Lot("metal_ore", 40, 0, sold: 40), Lot("ice_ore", 10, 7));
            CollectionAssert.IsEmpty(Sent(), "they may leave at any moment");
            Pass(TacSimBatchCommandQueue.HandOverSeconds);
            CollectionAssert.AreEqual(new[] { "7" }, Sent());
            Changes(Lot("metal_ore", 40, 0, sold: 40));
            Assert.AreEqual(1, _ends);
            StringAssert.StartsWith("All 2 lots are sold. Sold, but still in the hold: metal_ore.", _stops.Single());
        }

        [Test]
        public void ASaleThatHasToWaitGoesOutAfterTheOthers()
        {
            Holds(Lot("carbon_ore", 5, 8), Lot("metal_ore", 40, 5), Lot("ice_ore", 10, 7));
            SellsAll(("carbon_ore", 8), ("metal_ore", 5), ("ice_ore", 7));
            Sent();
            Changes(Lot("metal_ore", 40, 5, Soon), Lot("ice_ore", 10, 7));
            CollectionAssert.AreEqual(new[] { "7" }, Sent());
            Changes(Lot("metal_ore", 40, 5, Soon));
            Pass(TacSimBatchCommandQueue.AskEverySeconds + 1f);
            Pass(TacSimBatchCommandQueue.AskEverySeconds + 1f);
            CollectionAssert.IsEmpty(Sent());
            CollectionAssert.AreEqual(new[] { "2 of 3 lots are sold so far. " + Waits }, _stops);
            // Nothing tells that it takes more again, so the run asks.
            Holds(Lot("metal_ore", 40, 5));
            Pass(TacSimBatchCommandQueue.AskEverySeconds + 1f);
            Pass();
            CollectionAssert.AreEqual(new[] { "5" }, Sent());
            Changes();
            Assert.AreEqual((1, "All 3 lots are sold."), (_ends, _stops.Last()));

            _stops.Clear();
            Holds(Lot("carbon_ore", 5, 8), Lot("metal_ore", 40, 5), Lot("ice_ore", 10, 7));
            _server.Change("port.trade/ship");
            SellsAll(("carbon_ore", 8), ("metal_ore", 5), ("ice_ore", 7));
            Changes(Lot("metal_ore", 40, 5, Soon), Lot("ice_ore", 10, 7, Never));
            Pass(TacSimBatchCommandQueue.RoomSeconds + 1f);
            Assert.AreEqual("The buyers did not settle the last sales in time. 1 of 3 went out. Not sold: ice_ore. That house has no money. Not sold: metal_ore. It did not go out.", _stops.Last());
            Assert.IsFalse(_queue.IsInFlight);
        }

        [Test]
        public void ABuyerThatTookOnlyAPartGetsTheRest_AndThePlayerReadsWhatStays()
        {
            Holds(Lot("metal_ore", 40, 5), Lot("ice_ore", 10, 7));
            SellsAll(("metal_ore", 5), ("ice_ore", 7));
            CollectionAssert.AreEqual(new[] { "5" }, Sent());
            Changes(Lot("metal_ore", 25, 5), Lot("ice_ore", 10, 7));
            CollectionAssert.AreEqual(new[] { "5" }, Sent());
            Changes(Lot("metal_ore", 15, 0), Lot("ice_ore", 10, 7));
            CollectionAssert.AreEqual(new[] { "7" }, Sent());
            Changes(Lot("metal_ore", 15, 0));
            CollectionAssert.AreEqual(new[] { "The sale of the hold is over. 3 of 4 went out. Not sold: the rest of metal_ore. Its bid takes no more of it." }, _stops);
        }

        [Test]
        public void OnePartOfSeveralIsSold_ForThePlayerAgreedToOne()
        {
            const string Plant = "tacsim.part.plant.light_mk1";
            Holds(Lot(Plant, 4, 14), Lot("ice_ore", 10, 7));
            SellsAll((Plant, 14), ("ice_ore", 7));
            CollectionAssert.AreEqual(new[] { "14" }, Sent());
            Changes(Lot(Plant, 3, 14), Lot("ice_ore", 10, 7));
            CollectionAssert.AreEqual(new[] { "7" }, Sent());
            Changes(Lot(Plant, 3, 14));
            CollectionAssert.IsEmpty(Sent());
            Assert.AreEqual((1, false), (_ends, _queue.IsInFlight));
            CollectionAssert.AreEqual(new[] { $"1 of 2 lots are sold whole. Still aboard, for a part is sold by itself: 3 × {Plant}." }, _stops);

            // The parts that stay are not counted as sold while the run waits either.
            _stops.Clear();
            Changes(Lot(Plant, 4, 14), Lot("ice_ore", 10, 7));
            SellsAll((Plant, 14), ("ice_ore", 7));
            Changes(Lot(Plant, 3, 14), Lot("ice_ore", 10, 7, Soon));
            CollectionAssert.AreEqual(new[] { "0 of 2 lots are sold so far. " + Waits }, _stops);
            _queue.Stop(null);

            Changes(Lot(Plant, 2, 14));
            SellsAll((Plant, 14));
            Changes(Lot(Plant, 1, 14));
            Assert.AreEqual($"Only some of the lot is sold. Still aboard, for a part is sold by itself: 1 × {Plant}.", _stops.Last());
        }

        private const string Waits = "The buyers are still settling the last sales, and the rest goes out by itself in a minute or two.";

        /// <summary>What the server says that the sales out of the hold bring.</summary>
        private void Brings(params (int Id, int Net)[] sales) =>
            _server.Frames["port.trade"]["ship"]["stowage"]["sales"] = JsonNode.Parse($"[{string.Join(",", sales.Select(sale => $@"{{""id"":{sale.Id},""net_minor"":{sale.Net}}}"))}]");

        [Test]
        public void TheEndSaysHowManyLotsAreSoldAndWhatTheyBringByTheServer_AndThatAFindStays()
        {
            string find = Lot("flight_recorder", 1, 13);
            Brings((40, 900));
            Holds(Lot("metal_ore", 40, 5), Lot("ice_ore", 10, 7), find);
            SellsAll(("metal_ore", 5), ("ice_ore", 7));
            Brings((40, 900), (41, 280000));
            Changes(Lot("ice_ore", 10, 7), find);
            // The rest of a lot is no lot more.
            Brings((40, 900), (41, 280000), (42, 50000));
            Changes(Lot("ice_ore", 4, 7, Soon), find);
            CollectionAssert.AreEqual(new[] { "1 of 2 lots are sold so far. " + Waits }, _stops);
            Holds(Lot("ice_ore", 4, 7), find);
            Pass(TacSimBatchCommandQueue.AskEverySeconds + 1f);
            Pass(TacSimBatchCommandQueue.AskEverySeconds + 1f);
            Pass();
            Brings((40, 900), (41, 280000), (42, 50000), (43, 39));
            Changes(find);
            Assert.AreEqual((1, "All 2 lots are sold. They bring you 3,300.39cr. Still aboard, for a find is sold by itself: flight_recorder."), (_ends, _stops.Last()));
        }

        [Test]
        public void WhatWasLeftOutIsTold_WhenTheWindowClosesWhileTheLastSaleIsOut()
        {
            Holds(Lot("carbon_ore", 5, 8), Lot("metal_ore", 40, 5), Lot("ice_ore", 10, 7));
            SellsAll(("carbon_ore", 8), ("metal_ore", 5), ("ice_ore", 7));
            Changes(Lot("metal_ore", 40, 0), Lot("ice_ore", 10, 7));
            CollectionAssert.AreEqual(new[] { "8", "7" }, Sent());
            _queue.Stop("The window closed.");
            CollectionAssert.AreEqual(new[] { "The window closed. 2 of 3 went out. Not sold: metal_ore. Its bid takes no more of it." }, _stops);
        }

        [Test]
        public void ARunThatEndsWithItsWindowSaysWhatWasNotSent_AndIsSilentWhenAllWentOut()
        {
            Listings(1, 2);
            Start("+market/withdraw 1", "+market/withdraw 2");
            _queue.Stop("The window closed.");
            CollectionAssert.AreEqual(new[] { "The window closed. 1 of 2 went out. Not sent: +market/withdraw 2." }, _stops);
            Start("+market/withdraw 1");
            _queue.Stop("The window closed.");
            Assert.AreEqual((1, 2), (_stops.Count, _ends));
        }
    }
}
