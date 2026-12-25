using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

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
