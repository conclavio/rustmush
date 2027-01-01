using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The client's own sentence of an order has the words of the server's, so that a row reads the same after the check.</summary>
    internal sealed class TacSimOrderWordsTests
    {
        private static string Says(string order, long now = 1_000_000L, string limit = null)
        {
            var it = TacSimDraftOrder.Of("+ship/order " + order, now);
            if (limit != null) it.Limit = limit;
            return TacSimOrderWords.SentenceOf(it, null, now);
        }

        [Test]
        public void EachOrderOfTheRecordedCheckReadsAsTheServerWroteIt()
        {
            var frame = RecordedPortServer.Sample("port_plan.json");
            long now = frame.Long("now_utc");
            // The passages from the port where the ship lies name the places on the way.
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""ceres"",""ship"":{""hull_id"":""#1"",""hull_name"":""Ship"",""docked"":true,""port"":""ceres""}}"));
            foreach (var row in frame["orders"].AsArray())
                Assert.AreEqual(row.Str("summary"), TacSimOrderWords.SentenceOf(TacSimDraftOrder.Of("+ship/order " + row.Str("typed_text"), now), trade, now), row.Str("typed_text"));
        }

        [Test]
        public void EachStepOfTheHeldPlanReadsAsTheServerWroteIt()
        {
            var typed = new[]
            {
                "buy metals 10 max=40", "buy volatiles fill short=hold", "sell metals all min=30 short=skip", "depart stickney at=00:15 throttle=800",
                "depart stickney at=daily 19:30 until=+1h via=luna throttle=800", "await tv 1 until=2h", "stop"
            };
            var steps = RecordedPortServer.Sample("port_fleet_held.json")["hulls"]["rows"][0]["orders_plan"]["steps"]["rows"].AsArray();
            // The sample names the place on the way by its word, and the client writes a place with a capital.
            CollectionAssert.AreEqual(steps.Select(step => step.Str("summary").Replace("via luna", "via Luna")), typed.Select(order => Says(order, 0L)));
        }

        [TestCase("buy provisions 12 max=10", "buy voyage provisions, 12 crew-days, not over 10.00cr/crew-days")]
        [TestCase("buy provisions fill", "buy voyage provisions, fill")]
        [TestCase("await tv all", "await every rig, at most 288 IC h")]
        [TestCase("depart ceres", "depart for Ceres Freeport now")]
        [TestCase("depart ceres arrive=+8h fuel=30", "depart for Ceres Freeport now, to be there in 8 h 0 min, on 30 t of fuel at most")]
        [TestCase("depart ceres at=+15m arrive=+90m", "depart for Ceres Freeport at 14:01 UTC today, to be there in 1 h 30 min")]
        [TestCase("depart ceres at=13:00 arrive=12:00", "depart for Ceres Freeport at 13:00 UTC tomorrow, to be there by 12:00 UTC on 1970-01-14")]
        public void TheOtherPartsStandInTheOrderOfTheServer(string order, string says) => Assert.AreEqual(says, Says(order));

        [Test]
        public void ALimitThatCannotBeSentStandsThereAsItWasTyped() => Assert.AreEqual("buy metal concentrate, 20 t, not over 210.5cr/t", Says("buy metals 20", limit: "210.5"));

        [Test]
        public void HoursAreSaidInThePlayersOwnTime()
        {
            TacSimOwnTime.ZoneMinutesForTests = -420;
            Assert.AreEqual("depart for Stickney Yards at 13:10 (20:10 UTC) today", Says("depart stickney at=20:10"));
            Assert.AreEqual("depart for Stickney Yards daily at 12:30 (19:30 UTC)", Says("depart stickney at=daily 19:30"));
        }
    }
}
