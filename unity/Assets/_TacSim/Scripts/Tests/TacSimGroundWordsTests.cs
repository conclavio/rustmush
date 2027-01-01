using NUnit.Framework;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    public sealed class TacSimGroundWordsTests
    {
        [TearDown]
        public void Back()
        {
            TacSimIcRate.Clear();
            TacSimOwnTime.ZoneMinutesForTests = null;
        }

        private static (string, bool) Chip(JsonNode frame, string state = "out", string status = null, string place = "")
        {
            var board = TacSimGroundFrames.Board(frame, 10_000, (1, state));
            if (status != null) board.ReadStatus(JsonNode.Parse(status));
            var said = TacSimGroundWords.Chip(new TacSimGroundWords.RigNow(1, TacSimSiteView.Read(frame), board, place));
            return (said.Words, said.HasSign);
        }

        private static JsonNode With(string key, string value, string sample = "rest")
        {
            var frame = sample == "ask" ? TacSimGroundFrames.Trial("ask") : TacSimGroundFrames.Site(sample);
            if (key != null) frame.Rig()[key] = JsonNode.Parse(value);
            return frame;
        }

        /// <summary>The first that is true counts, and what the player has to see to has a sign and not a color alone.</summary>
        [Test]
        public void AChip_SaysWhereItsRigIsAndWhatItDoes()
        {
            Assert.AreEqual(("away", false), Chip(With("cell", "null")));
            var bay = With("cell", "null");
            Assert.AreEqual(("in the bay", false), Chip(bay, "bay"));
            bay.Rig()["hopper_kg"] = JsonNode.FromLong(5_000);
            Assert.AreEqual(("in the bay, 5 of 12 t", false), Chip(bay, "bay"));
            Assert.AreEqual(("asks: hole N241", true), Chip(With(null, null, "ask")));
            Assert.AreEqual(("parked", true), Chip(With(null, null), status: @"{ ""slot"": 1, ""hull"": 412, ""state"": ""parked"" }"));
            Assert.AreEqual(("held", true), Chip(With(null, null), status: @"{ ""slot"": 1, ""hull"": 412, ""state"": ""held"" }"));
            Assert.AreEqual(("full, waits", true), Chip(With("hopper_kg", "12000")));
            Assert.AreEqual(("unloads next", false), Chip(With("queued", @"""next""")));
            Assert.AreEqual(("out, mining", false), Chip(With(null, null, "run")));
            Assert.AreEqual(("out, coming home", false), Chip(With("doing", @"{ ""kind"": ""recover"", ""started_ic"": 1, ""due_ic"": 2 }")));
            Assert.AreEqual(("on plan 1", false), Chip(With(null, null, "plan")));
            Assert.AreEqual(("out", false), Chip(With(null, null)));
        }

        /// <summary>
        /// The pair that the server sends for a launch: the status has the rig out on this site, and the map has no cell for it until it is half down the ramp.
        /// A scan that begins in the bay goes the same way.
        /// </summary>
        [TestCase("launch", "out, on the ramp")]
        [TestCase("scan", "out, scanning")]
        [TestCase("drive", "out, driving")]
        public void ARigOnTheRamp_IsNotAway(string kind, string words)
        {
            var (frame, status) = (TacSimGroundFrames.Site("ramp"), TacSimGroundFrames.Site("ramp_status")["rig"]);
            frame.Rig()["doing"]["kind"] = status["doing"]["kind"] = JsonNode.FromString(kind);
            var board = TacSimGroundFrames.Board(null, 0, (1, "bay"));
            string Says() => TacSimGroundWords.Chip(new TacSimGroundWords.RigNow(1, TacSimSiteView.Read(frame), board, "bay")).Words;
            board.ReadStatus(status);
            Assert.AreEqual((words, true), (Says(), board.AnyOnSite));
            board.ReadMap(frame["site"], 0);
            Assert.AreEqual((words, true), (Says(), board.AnyOnSite), "after the map too");
            // The same act on the ground where the ship left the rig.
            if (kind == "launch") return;
            status["site"] = JsonNode.FromString("occator_port");
            board.ReadStatus(status);
            board.ReadMap(frame["site"], 0);
            Assert.AreEqual(("away", false), (Says(), board.AnyOnSite));
        }

        /// <summary>A rig that no room and no status has named is known by its row alone.</summary>
        [Test]
        public void ARigOfTheMapAlone_IsOutOnlyWithACell()
        {
            var frame = With(null, null);
            TacSimGroundWords.RigNow Rig() => new TacSimGroundWords.RigNow(1, TacSimSiteView.Read(frame), TacSimGroundFrames.Board(frame, 0));
            Assert.AreEqual("out", TacSimGroundWords.Chip(Rig()).Words);
            frame.Rig()["cell"] = JsonNode.Null;
            Assert.AreEqual(("place unknown", false, false, false), (TacSimGroundWords.Chip(Rig()).Words, Rig().IsOut, Rig().IsInBay, Rig().IsAway));
        }

        [TestCase(null, "charge unknown", false)]
        [TestCase(0, "0% low", true)]
        [TestCase(25, "25% low", true)]
        [TestCase(26, "26%", false)]
        [TestCase(100, "100%", false)]
        public void ACharge_HasItsWord(int? pct, string words, bool sign) => Assert.AreEqual((words, sign), (TacSimGroundWords.Charge(pct).Words, TacSimGroundWords.Charge(pct).HasSign));

        [TestCase(0, "0")]
        [TestCase(40, "0.1")]
        [TestCase(460, "0.4")]
        [TestCase(999, "0.9")]
        [TestCase(1_000, "1")]
        [TestCase(11_999, "11")]
        public void ALoad_IsNeverMoreThanItIs_AndNotNothing(long kg, string words) => Assert.AreEqual(words, TacSimGroundWords.Tonnes(kg));

        [TestCase(24, "1 s (1 game minute)")]
        [TestCase(600, "25 s (10 game minutes)")]
        [TestCase(1_800, "75 s (30 game minutes)")]
        [TestCase(3_569, "2 min (59 game minutes)")]
        [TestCase(3_570, "2 min (1 game hour)")]
        [TestCase(43_200, "30 min (12 game hours)")]
        [TestCase(86_400, "1 h (1 game day)")]
        [TestCase(2_416_320, "27 h 58 min (28 game days)")]
        public void ATime_IsRealFirst(double ic, string words) => Assert.AreEqual(words, TacSimGroundWords.Span(ic));

        [Test]
        public void AnHour_IsTheOwnOneWithUtc_OrNothing()
        {
            TacSimOwnTime.ZoneMinutesForTests = -420;
            Assert.AreEqual("06:00 (13:00 UTC) tomorrow", TacSimGroundWords.Hour(24 * 86_400 + 86_400, 0, 1_797_940_800));
            Assert.IsNull(TacSimGroundWords.Hour(null, 0, 0));
            Assert.IsNull(TacSimGroundWords.Hour(5, null, 0));
            TacSimIcRate.Read(JsonNode.FromLong(0));
            Assert.IsNull(TacSimGroundWords.Hour(5, 0, 0));
        }

        /// <summary>One sentence for all that waits, in the words of the buttons.</summary>
        [Test]
        public void WhatWaits_IsSaidOnce()
        {
            string Holds(JsonNode frame) => TacSimGroundWords.Holds(new TacSimGroundWords.RigNow(1, TacSimSiteView.Read(frame), TacSimGroundFrames.Board(frame, 10_000, (1, "out"))));
            Assert.IsNull(Holds(With(null, null)));
            StringAssert.StartsWith("Mine, Drive, Dump the hopper and Bring the rig in wait", Holds(With(null, null, "run")));
            StringAssert.StartsWith("The plan gives the orders.", Holds(With(null, null, "plan")));
            Assert.AreEqual("The rig takes its next order when this is done.", Holds(With("doing", @"{ ""kind"": ""drive"", ""due_ic"": 2 }")));
            StringAssert.StartsWith("Drive, Core and Bring", Holds(With("doing", @"{ ""kind"": ""mine"", ""due_ic"": 2, ""k"": 1, ""cycles"": 1 }", "ask")));
        }

#if !UNITY_5_3_OR_NEWER
        [Test]
        public void TheClockOfTheGame_CanStand()
        {
            var clock = new TacSimGameClock();
            clock.Read(1_000, 0);
            TacSimIcRate.Read(JsonNode.FromDouble(0));
            Assert.IsTrue(TacSimIcRate.IsStopped);
            clock.Read(1_000, 1);
            float was = UnityEngine.Time.unscaledTime;
            try
            {
                UnityEngine.Time.unscaledTime += 100f;
                Assert.AreEqual(1_000, clock.Now.Value, 0.1, "it stands");
                Assert.IsEmpty(TacSimRigDoing.Read(JsonNode.Parse(@"{ ""doing"": { ""kind"": ""scan"", ""due_ic"": 1600 } }")).TimeLeft(clock.Now));
                TacSimIcRate.Read(JsonNode.FromDouble(12));
                Assert.AreEqual((12.0, false), (TacSimIcRate.Now, TacSimIcRate.IsStopped));
                TacSimIcRate.Read(JsonNode.Null);
                Assert.AreEqual(12.0, TacSimIcRate.Now, "a frame that does not say it changes nothing");
            }
            finally
            {
                UnityEngine.Time.unscaledTime = was;
            }
        }
#endif

        [Test]
        public void TheWordsOfAnOre_AreThoseOfTheServer()
        {
            Assert.AreEqual(("metal ore", "ice ore", "carbon ore", "strategic ore"), (TacSimGroundWords.Ore("metals"), TacSimGroundWords.Ore("volatiles"), TacSimGroundWords.Ore("carbon"), TacSimGroundWords.Ore("strategic")));
            foreach (string family in new[] { "metals", "volatiles", "carbon", "strategic" })
                Assert.IsTrue(TacSimReference.HasGood(TacSimGroundWords.Ore(family).Replace(' ', '_')), family);
        }
    }
}
