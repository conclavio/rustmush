using System;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The rate of the game's clock, which the server says, and the clock itself when staff let it run ahead.</summary>
    [TestFixture]
    public sealed class TacSimIcRateTests
    {
        private const long Server = 1_790_000_000_000;
        private float _was;

        [SetUp]
        public void SetUp()
        {
            _was = Time.unscaledTime;
            TacSimIcRate.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            TacSimIcRate.Clear();
            Time.unscaledTime = _was;
        }

        private static void Says(string rate) => TacSimIcRate.Read(JsonNode.Parse($@"{{ ""ic_rate"": {rate} }}")["ic_rate"]);

        [TestCase("null")]
        [TestCase("0")]
        [TestCase("-3")]
        [TestCase(@"""fast""")]
        public void ItIs24_UntilTheServerSaysARateThatAClockCanRunAt(string nonsense)
        {
            Says(nonsense);
            Assert.AreEqual(24.0, TacSimIcRate.Now);
            Says("100");
            Says(nonsense);
            Assert.AreEqual(100.0, TacSimIcRate.Now);
        }

        [Test]
        public void EveryRealTimeGoesByIt()
        {
            var frame = JsonNode.Parse(@"{ ""now_ic"": 1000, ""now_utc"": 50 }");
            var charge = JsonNode.Parse(@"{ ""rows"": [{ ""due"": { ""clock"": ""ic"", ""at"": 13000 } }] }");
            var status = JsonNode.Parse(@"{ ""location"": { ""extract_from_ic"": 13000 } }");
            var hulls = JsonNode.Parse(@"{ ""rows"": [{ ""voyage"": { ""legs"": [{ ""due_ic"": 13000 }] } }] }");
            var scan = TacSimRigDoing.Read(JsonNode.Parse(@"{ ""doing"": { ""kind"": ""scan"", ""started_ic"": 1000, ""due_ic"": 13000 } }"));
            (string, double, double, double, double, string, int) All() => (
                TacSimTradeAndShipState.FormatRealTransitDuration(864_000),
                // These ask again a minute after the time has passed, and the first a second later still.
                TacSimMarketBooks.NextTimeIn(charge, frame).Value - 61,
                TacSimTreasury.NextTimeIn(charge, frame).Value - 60,
                TacSimFieldDesk.ExtractsIn(status, frame).Value,
                TacSimVoyageLegs.NextIn(hulls, frame).Value - 60,
                scan.OnButton(1_000),
                // A charter ends after 7 real days.
                TacSimEconomyParsers.BuildCoopDormancyAndReleaseGuard(new TacSimTradeAndShipState(), CharterFeed.Statement(), TacSimBayRows.Of()).DormancyIcDays);
            Assert.AreEqual(("~10h real", 500.0, 500.0, 500.0, 500.0, "Scanning, 8:20", 7 * 24), All());
            Says("100");
            Assert.AreEqual(("~2h 24m real", 120.0, 120.0, 120.0, 120.0, "Scanning, 2:00", 7 * 100), All());
        }

        [Test]
        public void AClockThatRunsAheadIsTakenFromEachFrame_AndNeverGoesBack()
        {
            var clock = new TacSimGameClock();
            double game = 5_000_000, last = 0;
            long server = Server;
            void Check(string when)
            {
                Assert.GreaterOrEqual(clock.Now.Value, last, when);
                last = clock.Now.Value;
            }
            clock.Read(game, server);
            // One hour of the game in each second, and four frames in it: what they say stands still between two steps.
            for (int frame = 1; frame <= 144 * 4; frame++)
            {
                Time.unscaledTime += 0.25f;
                server += 250;
                Check("between two frames");
                if (frame % 4 == 0) game += 3_600;
                clock.Read(game, server);
                Check("at a frame");
                Assert.Less(Math.Abs(clock.Now.Value - game), 24.0);
            }
            // One that was sent before, and waited until now, says nothing.
            clock.Read(game - 40 * 3_600, server - 10_000);
            Check("after a late frame");
            // Then it runs on at the rate, which has not changed.
            Time.unscaledTime += 100f;
            Assert.AreEqual(game + 2_400, clock.Now.Value, 24.0);
        }

        [Test]
        public void ARigWhoseTimeWasSkippedIsFinishing()
        {
            var rigs = new TacSimRigBoard();
            rigs.Clock.Read(10_000, Server);
            rigs.ReadRoom(new[] { (1, "out") });
            rigs.ReadStatus(TacSimRigProgressTests.Status(1, "out", TacSimRigProgressTests.Cycle)["rig"]);
            Assert.AreEqual("Mining, 1:40", rigs.ToRecover.OnButton);
            rigs.Clock.Read(10_000 + 3_600, Server + 1_000);
            Assert.AreEqual("Mining, finishing", rigs.ToRecover.OnButton);
        }

        [TestCase(100)]
        [TestCase(6)]
        public void AnotherRateCountsFromTheFrameThatSaysIt(int rate)
        {
            var clock = new TacSimGameClock();
            clock.Read(5_000_000, Server);
            Time.unscaledTime += 3_600f;
            double game = 5_000_000 + 3_600 * 24;
            Says(rate.ToString());
            Assert.AreEqual(game, clock.Now.Value, 24.0, "the hour before ran at the rate before");
            clock.Read(game, Server + 3_600_000);
            Assert.AreEqual(game, clock.Now.Value, 1.0);
            Time.unscaledTime += 60f;
            Assert.AreEqual(game + 60 * rate, clock.Now.Value, 1.0);
        }

        [Test]
        public void TheMapOfASiteSaysItToo()
        {
            var rigs = new TacSimRigBoard();
            rigs.ReadMap(JsonNode.Parse(@"{ ""clock"": { ""now_ic"": 9000, ""rate"": 100 } }"), Server);
            Time.unscaledTime += 10f;
            Assert.AreEqual((100.0, 10_000.0), (TacSimIcRate.Now, Math.Round(rigs.Clock.Now.Value)));
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void TheHeaderOfAnAnswerSaysTheRateAndTheTime_AndANewSessionForgetsTheRate()
        {
            try
            {
                OpenClient();
                var frame = _server.Frames["port.finance"];
                frame["now_ic"] = JsonNode.FromLong(900_000_000);
                frame["ic_rate"] = JsonNode.FromLong(100);
                Show("port.finance", "credit");
                _server.Pass(AnsweredMs);
                Assert.AreEqual(100.0, TacSimIcRate.Now);
                Assert.AreEqual(900_000_000, _coord.TradeState.Rigs.Clock.Now.Value, 1.0);
                // Without credentials it goes no further than that.
                Assert.ThrowsAsync<InvalidOperationException>(() => _server.Client.ConnectAsync(null, "8"));
                Assert.AreEqual(24.0, TacSimIcRate.Now);
            }
            finally
            {
                TacSimIcRate.Clear();
            }
        }
    }
}
