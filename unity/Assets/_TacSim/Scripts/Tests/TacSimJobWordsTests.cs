using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>How the tab Jobs &amp; crew writes a job, a person and a time. The rows are recorded, or made with the fields of `port.jobs`.</summary>
    [TestFixture]
    internal sealed class TacSimJobWordsTests
    {
        private const double Hour = 3_600.0;
        private static readonly JsonNode Frame = Row(@"""now_ic"":24000000,""now_utc"":1609801200");

        private static JsonNode Row(string fields) => JsonNode.Parse("{" + fields + "}");
        private static List<JsonNode> Recorded(string file, string section) => TacSimFeedWords.Rows(RecordedPortServer.Sample(file)[section]);

        /// <summary>It is 17:00 on 4 January 2021 for the player, and 23:00 by UTC.</summary>
        [SetUp]
        public void Zone() => TacSimOwnTime.ZoneMinutesForTests = -360;

        [TearDown]
        public void Forget()
        {
            TacSimOwnTime.ZoneMinutesForTests = null;
            TacSimIcRate.Clear();
        }

        private static void Rate(double rate) => TacSimIcRate.Read(JsonNode.FromDouble(rate));

        // ---- A job ------------------------------------------------------------------------------------------------------

        [Test]
        public void EachKindOfJob_SaysWhatItIsAbout()
        {
            var said = Recorded("port_jobs.json", "board").ToDictionary(TacSimJobWords.Key, row => $"{TacSimJobWords.Kind(row)} · {TacSimJobWords.About(row)}");
            Assert.AreEqual(9, said.Count);
            foreach (var (key, words) in new[]
            {
                ("haul:19", "Haul · 3 t of metal concentrate to Stickney Yards"),
                ("retrieval:#585", "Retrieval · OWP-TV-08 to Ceres Freeport"),
                ("escort:20", "Escort · whoever takes the haul, Ceres Freeport to Stickney Yards"),
                ("escort:17", "Escort in a field · Poster Moth, at Ahuna Flank"),
                ("crew:#836", "Crew · Hand, a rating for mining and technician"),
                ("survey:kerwan-f", "Survey · block F of Kerwan Floor, 256 pockets"),
                ("passage:#805", "Passage · Nadia Okafor-Sato to Stickney Yards"),
            }) Assert.AreEqual(words, said[key]);
            // How far it is has a place of its own there.
            Assert.AreEqual("block A of Ahuna Flank", TacSimJobWords.About(Recorded("port_jobs.json", "work").Single(row => row.Str("kind") == "survey")));
        }

        [TestCase(@"""kind"":""haul"",""haul"":{""qty"":2,""good"":""moon_cheese"",""good_label"":""moon cheese"",""to"":{""port_name"":""Aitken Highport""}}", "Haul", "2 × moon cheese to Aitken Highport")]
        [TestCase(@"""kind"":""haul"",""haul"":{""good"":""metals"",""good_label"":""metal concentrate"",""to"":{""port_name"":null}}", "Haul", "an unknown amount of metal concentrate to unknown")]
        [TestCase(@"""kind"":""escort"",""escort"":{""hull_name"":""Wren"",""journey"":{""kind"":""tide""}}", "Escort", "Wren, on an unknown journey")]
        [TestCase(@"""kind"":""escort"",""escort"":{}", "Escort", "unknown, on an unknown journey")]
        [TestCase(@"""kind"":""survey"",""survey"":{""block"":""C"",""port_name"":""Occator Rim"",""pocket_count"":null}", "Survey", "block C of Occator Rim")]
        [TestCase(@"""kind"":""night_watch"",""subject"":""watch the gate""", "Job", "watch the gate")]
        [TestCase("", "Job", "unknown")]
        public void WhatIsNotTold_IsUnknown(string fields, string kind, string about) => Assert.AreEqual((kind, about), (TacSimJobWords.Kind(Row(fields)), TacSimJobWords.About(Row(fields))));

        [Test]
        public void ThePills_HaveTheSixKinds()
        {
            CollectionAssert.AreEqual(new[] { "Haul", "Escort", "Retrieval", "Survey", "Passage", "Crew" }, TacSimJobWords.AllKinds.Select(TacSimJobWords.NameOf));
            // These are the words that the server takes in `kind`.
            string rust = ShippedLane.Rust("mush-market/src/record.rs");
            foreach (string kind in TacSimJobWords.AllKinds) StringAssert.Contains($"=> \"{kind}\"", rust);
        }

        [TestCase(@"{""kind"":""elsewhere""}", "lies elsewhere")]
        [TestCase(@"{""kind"":""site"",""port_name"":""Ahuna Flank""}", "lies at Ahuna Flank")]
        [TestCase(@"{""kind"":""aboard"",""carrier_name"":""Grey Tern""}", "lies aboard the Grey Tern")]
        [TestCase(@"{""kind"":""aboard"",""carrier_name"":null}", "lies aboard an unknown ship")]
        [TestCase("null", "")]
        [TestCase(@"{""kind"":""tide""}", "where it lies is unknown")]
        public void WhereAHullLies(string lies, string says) => Assert.AreEqual(says, TacSimJobWords.Lies(Row($@"""kind"":""retrieval"",""retrieval"":{{""lies"":{lies}}}")));

        [Test]
        public void WhereAHullLies_IsSaidOfARetrievalAlone()
        {
            Assert.AreEqual("where it lies is unknown", TacSimJobWords.Lies(Row(@"""kind"":""retrieval"",""retrieval"":{}")));
            Assert.IsEmpty(TacSimJobWords.Lies(Recorded("port_jobs.json", "board").First(row => row.Str("kind") == "haul")));
        }

        [Test]
        public void WhoHasAPart_IsThePlayerOrAName()
        {
            var work = Recorded("port_jobs.json", "work");
            Assert.AreEqual(("Shipper", "you"), (TacSimJobWords.Who(work[0], "poster"), TacSimJobWords.Who(work[0], "taker")));
            // The player acts for it, and it has the part all the same.
            var row = Row(@"""roles"":[""poster""],""poster"":{""kind"":""organization"",""id"":0,""name"":""Larkline""},""taker"":null");
            Assert.AreEqual(("Larkline", (string)null), (TacSimJobWords.Who(row, "poster"), TacSimJobWords.Who(row, "taker")));
            Assert.AreEqual("unknown", TacSimJobWords.Who(Row(@"""roles"":null,""poster"":{""kind"":""object"",""id"":""#4"",""name"":null}"), "poster"));
        }

        [Test]
        public void ARow_HasItsNumber_OnlyBesideOneThatReadsTheSame()
        {
            var rows = Recorded("port_jobs.json", "board");
            Assert.IsTrue(rows.All(row => TacSimJobWords.Number(rows, row) == null));
            var twin = rows[0].Clone();
            twin["job"] = JsonNode.FromString("21");
            rows.Add(twin);
            CollectionAssert.AreEqual(new[] { "#19", "#21" }, new[] { rows[0], twin }.Select(row => TacSimJobWords.Number(rows, row)));
            Assert.IsNull(TacSimJobWords.Number(rows, rows[1]));
            var hulls = new[] { Row(@"""id"":""#4"",""name"":""Kite"""), Row(@"""id"":""#9"",""name"":""Kite""") };
            Assert.AreEqual("#9", TacSimJobWords.Number(hulls, hulls[1], one => one.Str("name"), "id"));
        }

        // ---- A person ---------------------------------------------------------------------------------------------------

        [TestCase(@"{""kind"":""port"",""port_name"":""Ceres Freeport""}", "in port at Ceres Freeport")]
        [TestCase(@"{""kind"":""ship"",""hull_id"":""#4"",""hull_name"":""Salt Moth""}", "aboard the Salt Moth")]
        [TestCase(@"{""kind"":""unit"",""unit_id"":""#5"",""unit_name"":""OWP-TV-01""}", "in OWP-TV-01")]
        [TestCase(@"{""kind"":""captured"",""unit_name"":""OWP-TV-01"",""port_name"":""Ceres Freeport""}", "captured")]
        [TestCase(@"{""kind"":""elsewhere""}", "elsewhere")]
        [TestCase(@"{""kind"":""tide""}", "unknown")]
        [TestCase("null", "unknown")]
        public void WhereAHireIs(string location, string says) => Assert.AreEqual(says, TacSimJobWords.Place(JsonNode.Parse(location)));

        [TestCase(@"""rank"":""officer"",""duties"":[""mining""]", "an officer for mining")]
        [TestCase(@"""rank"":""rating"",""duties"":[""mining"",""recovery"",""combat""]", "a rating for mining, recovery and combat")]
        [TestCase(@"""rank"":""chief_mate"",""duties"":[]", "of the rank chief mate for no duty")]
        [TestCase("", "of unknown rank for unknown duties")]
        public void WhatAPersonCanDo(string fields, string says) => Assert.AreEqual(says, TacSimJobWords.Skills(Row(fields)));

        [Test]
        public void TheWage_IsByTheHour_AndAtAnotherRateByTheGameDay()
        {
            var person = Recorded("port_jobs_crew.json", "crew_for_hire")[1];
            Assert.AreEqual(("20 cr an hour (game day)", "480 cr a real day"), TacSimJobWords.Wage(person));
            Rate(12);
            Assert.AreEqual(("20 cr a game day", (string)null), TacSimJobWords.Wage(person));
            Rate(24);
            Rate(0);
            Assert.AreEqual(("20 cr a game day", (string)null), TacSimJobWords.Wage(person), "the clock of the game stands");
            person = person.Clone();
            person["daily_wage_minor"] = JsonNode.FromLong(0);
            Assert.AreEqual("0 cr a game day", TacSimJobWords.Wage(person).Words);
            person.RemoveKey("daily_wage_minor");
            Assert.AreEqual(("unknown", (string)null), TacSimJobWords.Wage(person));
            person["payee"] = JsonNode.Null;
            Assert.AreEqual(("no wage", (string)null), TacSimJobWords.Wage(person));
        }

        // ---- Times ------------------------------------------------------------------------------------------------------

        [TestCase(59 * 60, 0d, "59 min (23.6 game hours)")]
        [TestCase(23 * 3_600 + 59 * 60, 0d, "23 h 59 min (24.0 game days)")]
        [TestCase(28 * 3_600, 0d, "1 d 4 h (28 game days)")]
        [TestCase(28 * 3_600, 60d, "1 d 3 h (28.0 game days)")]
        [TestCase(3_600, 0d, "1 h 00 min (1 game day)")]
        [TestCase(60, 1d, "under 1 min (24 game minutes)")]
        [TestCase(60, 60d, "")]
        [TestCase(-5, 0d, "")]
        public void WhatIsLeft_IsNeverMoreThanThereIs(int realSecs, double passed, string says) => Assert.AreEqual(says, TacSimJobWords.Left(realSecs * 24.0, passed));

        [Test]
        public void ATimeGoesByTheRateOfTheClock()
        {
            Rate(12);
            Assert.AreEqual("2 d 8 h (28 game days)", TacSimJobWords.Left(28 * 86_400.0, 0d));
            Assert.AreEqual("2 d 7 h (28.0 game days)", TacSimJobWords.Left(28 * 86_400.0, 60d));
            Assert.AreEqual(("2 d 8 h", "28 game days"), TacSimJobWords.Term(28 * 86_400.0));
            Rate(0);
            Assert.AreEqual("28 game days", TacSimJobWords.Left(28 * 86_400.0, 60d), "nothing runs off while the clock stands");
            Assert.IsNull(TacSimJobWords.Until(28 * 86_400.0, Frame, 0d));
        }

        /// <summary>It is 17:00 for the player.</summary>
        [TestCase(2, 0d, "until 19:00 (01:00 UTC)")]
        [TestCase(2, 600d, "until 19:00 (01:00 UTC)")]
        [TestCase(8, 0d, "until tomorrow 01:00 (07:00 UTC)")]
        [TestCase(8, 7 * 3_600d, "until 01:00 (07:00 UTC)")]
        [TestCase(28, 0d, "until tomorrow 21:00 (03:00 UTC)")]
        [TestCase(32, 0d, "until Wed 6 Jan, 01:00")]
        [TestCase(0, 0d, null)]
        [TestCase(2, 2 * 3_600d, null)]
        public void TheHourWhenItIsOver_StaysTheSameWhileTimePasses(int realHours, double passed, string says) => Assert.AreEqual(says, TacSimJobWords.Until(realHours * Hour * 24.0, Frame, passed));

        [Test]
        public void ATimeThatNobodyTold_IsUnknown_AndNotOver()
        {
            Assert.AreEqual(86_400.0, TacSimJobWords.SecsTo(JsonNode.FromLong(24_086_400L), Frame));
            Assert.IsNull(TacSimJobWords.SecsTo(JsonNode.Null, Frame));
            Assert.IsNull(TacSimJobWords.SecsTo(JsonNode.FromLong(5L), Row("")));
            Assert.IsNull(TacSimJobWords.SecsTo(JsonNode.FromLong(5L), null));
            Assert.IsNull(TacSimJobWords.Left(null, 0d));
            Assert.IsNull(TacSimJobWords.Until(null, Frame, 0d));
            Assert.IsNull(TacSimJobWords.Until(Hour, Row(""), 0d));
        }

        // ---- All of them ------------------------------------------------------------------------------------------------

        [Test]
        public void NoWordSpeaksOfAShipOrAPersonAsHeOrShe()
        {
            var said = new List<string>();
            foreach (string file in new[] { "port_jobs.json", "port_jobs_passage.json", "port_jobs_crew.json" })
            {
                foreach (string list in new[] { "board", "work" })
                    foreach (var row in Recorded(file, list)) said.AddRange(new[] { TacSimJobWords.Kind(row), TacSimJobWords.About(row), TacSimJobWords.Lies(row), TacSimJobWords.Who(row, "poster") });
                foreach (string list in new[] { "crew", "crew_for_hire" })
                    foreach (var row in Recorded(file, list)) said.AddRange(new[] { TacSimJobWords.Skills(row), TacSimJobWords.Wage(row).Words, TacSimJobWords.Place(row["location"]) });
            }
            Assert.Greater(said.Count, 60);
            StringAssert.DoesNotMatch(@"(?i)\b(she|her|hers|he|his|him)\b|_", string.Join("\n", said));
        }
    }
}
