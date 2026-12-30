using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>How long an offer still stands, in the player's own time.</summary>
    [TestFixture]
    internal sealed class TacSimOfferTimeTests
    {
        private static string Left(string ends, double? utc = 1000, double? ic = 1000, double rate = 24) => TacSimOfferTime.Left(JsonNode.Parse(ends), utc, ic, rate);

        [TestCase(-40, "under 1 min left")]
        [TestCase(0, "under 1 min left")]
        [TestCase(59, "under 1 min left")]
        [TestCase(60, "1 min left")]
        [TestCase(539, "8 min left")]
        [TestCase(3_599, "59 min left")]
        [TestCase(3_600, "1 h 00 min left")]
        [TestCase(3_959, "1 h 05 min left")]
        [TestCase(10_799, "2 h 59 min left")]
        [TestCase(10_800, "3 h left")]
        [TestCase(99_999, "27 h left")]
        [TestCase(172_799, "47 h left")]
        [TestCase(172_800, "2 days left")]
        [TestCase(600_000, "6 days left")]
        public void TheTimeIsInWholeUnits_AndNeverMoreThanThereIs(long seconds, string words) => Assert.AreEqual(words, TacSimOfferTime.Words(seconds));

        [Test]
        public void AnEndByTheClockOfTheGame_IsToldInRealTime()
        {
            Assert.AreEqual("8 min left", Left(@"{""clock"":""utc"",""at"":1500}", ic: null));
            Assert.AreEqual("8 min left", Left(@"{""clock"":""ic"",""at"":13000}", utc: null));
            Assert.AreEqual("16 min left", Left(@"{""clock"":""ic"",""at"":13000}", rate: 12));
        }

        [TestCase("null")]
        [TestCase("{}")]
        [TestCase(@"{""clock"":""utc"",""at"":null}")]
        [TestCase(@"{""clock"":""utc""}")]
        [TestCase(@"{""clock"":""moon"",""at"":1500}")]
        public void AnOfferWithoutAnEnd_SaysNothing(string ends) => Assert.AreEqual(string.Empty, Left(ends));

        [Test]
        public void WithoutAClock_NothingIsSaid()
        {
            Assert.AreEqual(string.Empty, Left(@"{""clock"":""utc"",""at"":1500}", utc: null));
            Assert.AreEqual(string.Empty, Left(@"{""clock"":""ic"",""at"":1500}", ic: null));
            Assert.AreEqual(string.Empty, Left(@"{""clock"":""ic"",""at"":1500}", rate: 0));
            Assert.AreEqual(string.Empty, TacSimOfferTime.Left(null, 1, 1, 24));
        }
    }
}
