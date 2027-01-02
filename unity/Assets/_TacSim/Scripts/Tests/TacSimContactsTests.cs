using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The one order of the contacts. No chance to hit moves a row.</summary>
    public sealed class TacSimContactsTests
    {
        internal static string Row(string name, string relation, int? range, string more = "") =>
            $@"{{ ""id"": ""id-{name}"", ""designator"": ""{name}"", ""relation"": ""{relation}"", ""range_m"": {(range == null ? "null" : range.ToString())}, ""cell"": [10, 10], ""band"": ""close"", ""aspect"": ""front"", ""age_ms"": 0 {more} }}";

        internal static TacSimFightFrame Frame(string locked, params string[] rows) => TacSimFightFrameTests.With($@"{{ ""lock"": {(locked == null ? "null" : $@"""id-{locked}""")}, ""lock_range_m"": 100, ""contacts"": [{string.Join(",", rows)}] }}");

        private static string[] Names(IEnumerable<TacSimFightFrame.Contact> all) => all.Select(one => one.Name).ToArray();

        private static readonly string[] Eleven =
        {
            Row("RB", "own", 20), Row("BC", "hostile", 300), Row("X4", "unknown", 90), Row("N1", "neutral", 10), Row("BA", "hostile", 100), Row("BW", "hostile", 15, @", ""reads_dead"": true"), Row("BB", "hostile", 200), Row("RC", "friend", 30),
        };

        [Test]
        public void TheLockIsFirstThenSideAndDistance()
        {
            CollectionAssert.AreEqual(new[] { "BB", "BA", "BC", "X4", "RB", "RC", "N1", "BW" }, Names(TacSimContacts.Ordered(Frame("BB", Eleven))));
            CollectionAssert.AreEqual(new[] { "BA", "BB", "BC", "X4", "RB", "RC", "N1", "BW" }, Names(TacSimContacts.Ordered(Frame(null, Eleven))));
        }

        [Test]
        public void TheChancesMoveNoRow()
        {
            string Odds(int percent) => $@", ""odds"": [{{ ""weapon"": ""cannon"", ""percent"": {percent} }}]";
            var one = Frame("BA", Row("BA", "hostile", 100, Odds(10)), Row("BB", "hostile", 200, Odds(90)), Row("BC", "hostile", 300));
            var two = Frame("BA", Row("BA", "hostile", 100, Odds(90)), Row("BB", "hostile", 200), Row("BC", "hostile", 300, Odds(95)));
            CollectionAssert.AreEqual(Names(TacSimContacts.Ordered(one)), Names(TacSimContacts.Ordered(two)));
            Assert.AreEqual(TacSimContacts.Next(one, 1).Name, TacSimContacts.Next(two, 1).Name);
        }

        [Test]
        public void NextGoesThroughAllThatCouldBeTargetsAndComesRound()
        {
            var seen = new List<string>();
            string at = null;
            for (int i = 0; i < 5; i++) seen.Add(at = TacSimContacts.Next(Frame(at, Eleven), 1).Name);
            CollectionAssert.AreEqual(new[] { "BA", "BB", "BC", "X4", "BA" }, seen);
            Assert.AreEqual("X4", TacSimContacts.Next(Frame("BA", Eleven), -1).Name);
            Assert.AreEqual("X4", TacSimContacts.Next(Frame(null, Eleven), -1).Name);
        }

        [Test]
        public void WhyThereIsNoNextOne()
        {
            Assert.AreEqual("no target on sensors", TacSimContacts.WhyNoNext(Frame(null, Row("RB", "own", 20), Row("N1", "neutral", 30))));
            Assert.AreEqual("one target only", TacSimContacts.WhyNoNext(Frame("BA", Row("BA", "hostile", 100), Row("RB", "own", 20))));
            Assert.IsNull(TacSimContacts.WhyNoNext(Frame("RB", Row("BA", "hostile", 100), Row("RB", "own", 20))));
        }

        [Test]
        public void AFriendAndANeutralCanBeLockedAndAWreckCannot()
        {
            var frame = Frame("BA", Eleven);
            bool Can(string name) => TacSimContacts.CanLock(frame, TacSimContacts.Named(frame, name));
            Assert.IsTrue(Can("RB") && Can("N1") && Can("X4") && Can("bb"));
            Assert.IsFalse(Can("BW"), "a wreck");
            Assert.IsFalse(Can("BA"), "the lock has it");
            Assert.IsFalse(Can("ZZ"), "nobody has this name");
        }

        [Test]
        public void AWreckHasNoSensors()
        {
            var json = TacSimFightFrameTests.Json("cockpit_frame");
            json["wreck"] = JsonNode.FromBool(true);
            Assert.IsEmpty(TacSimContacts.Ordered(TacSimFightFrame.Read(json)));
        }
    }
}
