using System;
using NUnit.Framework;
using TacSim.World;

namespace TacSim.Tests
{
    [TestFixture]
    internal sealed class TacSimHelmWordsTests
    {
        /// <summary>2026-06-04, 05:12 UTC: 22:12 on the day before for a player seven hours behind.</summary>
        private const long Now = 1_780_549_920L;

        [SetUp]
        public void SetUp() => TacSimOwnTime.ZoneMinutesForTests = -420;

        [TearDown]
        public void TearDown() => TacSimOwnTime.ZoneMinutesForTests = 0;

        [TestCase(null, "unknown", "arrival time unknown")]
        [TestCase(-1L, "due now", "due now")]
        [TestCase(0L, "due now", "due now")]
        [TestCase(1L, "0:01", "arrives in 0:01")]
        [TestCase(492L, "8:12", "arrives in 8:12")]
        [TestCase(2_000L, "33:20", "arrives in 33:20")]
        [TestCase(3_599L, "59:59", "arrives in 59:59")]
        [TestCase(3_600L, "1 h 00 min", "arrives in 1 h 00 min")]
        [TestCase(27_660L, "7 h 41 min", "arrives in 7 h 41 min")]
        [TestCase(86_399L, "23 h 59 min", "arrives in 23 h 59 min")]
        [TestCase(205_200L, "2 d 9 h", "arrives in 2 d 9 h")]
        public void TheTimeThatIsLeft(object seconds, string left, string arrives)
        {
            long? secs = seconds == null ? (long?)null : Convert.ToInt64(seconds);
            Assert.AreEqual((left, arrives), (TacSimHelmWords.TimeLeft(secs), TacSimHelmWords.Arrives(secs)));
        }

        [TestCase(null, "arrival time unknown")]
        // The day is that of the player: 27,660 s on it is the next morning for them, and still the same day in UTC.
        [TestCase(27_660L, "about 05:53 (12:53 UTC) tomorrow (7.7 game days)")]
        [TestCase(60L, "about 22:13 (05:13 UTC) today (0.0 game days)")]
        [TestCase(205_200L, "about 07:12 (14:12 UTC) in 3 days (57.0 game days)")]
        [TestCase(0L, "was due about 22:12 (05:12 UTC) today")]
        [TestCase(-600L, "was due about 22:02 (05:02 UTC) today")]
        [TestCase(-82_800L, "was due about 23:12 (06:12 UTC) yesterday")]
        [TestCase(-205_200L, "was due about 13:12 (20:12 UTC) 2 days ago")]
        public void TheHourUnderIt(object seconds, string says) => Assert.AreEqual(says, TacSimHelmWords.UnderTime(seconds == null ? (long?)null : Convert.ToInt64(seconds), Now));

        /// <summary>While the clock of the game stands nobody can say a real hour, and the server still tells the game days.</summary>
        [Test]
        public void WithoutARealTime_TheGameDaysStandThere()
        {
            const string days = "3.2 game days";
            Assert.AreEqual((days, "hour of arrival unknown", "arrives in 3.2 game days"), (TacSimHelmWords.TimeLeft(null, days), TacSimHelmWords.UnderTime(null, Now, days), TacSimHelmWords.Arrives(null, days)));
            Assert.AreEqual(("8:12", "arrives in 8:12", "due now"), (TacSimHelmWords.TimeLeft(492L, days), TacSimHelmWords.Arrives(492L, days), TacSimHelmWords.Arrives(0L, days)));
        }

        [TestCase(0f, "")]
        [TestCase(0.4f, "")]
        [TestCase(1f, "1 m/s")]
        [TestCase(3_047.4f, "3,047 m/s")]
        [TestCase(9_999f, "9,999 m/s")]
        [TestCase(10_000f, "10.0 km/s")]
        [TestCase(559_900f, "559.9 km/s")]
        [TestCase(1_234_500f, "1,234.5 km/s")]
        public void TheSpeed(float mps, string says) => Assert.AreEqual(says, TacSimHelmWords.Speed(mps));

        [TestCase("command", "Command")]
        [TestCase("helm", "Helm")]
        [TestCase("tactical", "Tactical")]
        [TestCase("ew", "Electronic warfare")]
        [TestCase("engineering", "Engineering")]
        [TestCase("flight_ops", "Flight ops")]
        [TestCase("none", "No station")]
        [TestCase("", "No station")]
        [TestCase(null, "No station")]
        [TestCase("cargo_master", "Cargo master")]
        public void TheSeats(string slug, string says) => Assert.AreEqual(says, TacSimHelmWords.SeatName(slug));

        [TestCase("radiator", "radiator")]
        [TestCase("drive", "drive")]
        [TestCase("pdc", "point defense")]
        [TestCase("sensor", "sensors")]
        [TestCase("aft_tank", "aft tank")]
        public void TheParts(string slug, string says) => Assert.AreEqual(says, TacSimHelmWords.SystemName(slug));

        [TestCase("ghost", "Ghost")]
        [TestCase("standard", "Standard")]
        [TestCase("std", "Standard")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void TheEmissions(string slug, string says) => Assert.AreEqual(says, TacSimHelmWords.Emissions(slug));
    }
}
