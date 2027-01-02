using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.JobsStage;

namespace TacSim.Tests
{
    /// <summary>The rows of the job board by themselves: what each says, its act with its command byte for byte, and who goes with an escort.</summary>
    [TestFixture]
    internal sealed class TacSimJobRowsTests
    {
        private const string Bond = " The bond comes back with the pay. It goes to whoever posted the job when it is not done.";

        [SetUp]
        public void Zone() => TacSimOwnTime.ZoneMinutesForTests = -360;

        [TearDown]
        public void Forget()
        {
            TacSimOwnTime.ZoneMinutesForTests = null;
            TacSimIcRate.Clear();
        }

        private static List<TacSimKitTableRow> Of(TacSimJobsLook look, params JsonNode[] jobs) => TacSimJobRows.Board(jobs, jobs, look);
        private static List<TacSimKitTableRow> Of(params JsonNode[] jobs) => Of(Look(), jobs);
        private static TacSimAct ActOf(JsonNode job, TacSimJobsLook look = null) => Of(look ?? Look(), job)[0].Acts.Single();
        private static JsonNode Board(string job, string fields = "{}") => Job("board", job, fields);

        // ---- What a row says --------------------------------------------------------------------------------------------

        [TestCase("19", "Haul · 3 t of metal concentrate to Stickney Yards | from Shipper · loads at Ceres Freeport, 3 t and 1.2 m³ | 200 cr | 66.66 cr a tonne | 150 cr | 1 d 4 h | (28 game days) | Take | after taking it")]
        [TestCase("#585", "Retrieval · OWP-TV-08 to Ceres Freeport | from Second · lies elsewhere | 20,000 cr | 4,000 cr | 1 d 4 h | (28 game days) | Take | after taking it")]
        [TestCase("#836", "Crew · Hand, a rating for mining and technician | to be agreed | asks 10 cr | you pay it, by the hour | Write to Hand")]
        [TestCase("kerwan-f", "Survey · block F of Kerwan Floor, 256 pockets | from Occator Water & Propellant | 500 cr | none | 1 d 4 h | (28 game days) | Take: Your account already has an unfinished survey commission. | after taking it")]
        [TestCase("#805", "Passage · Nadia Okafor-Sato to Stickney Yards | 300 cr | to be agreed | none | paid on arrival | Ask for a fare: No passenger service is available here.")]
        public void EachRow_HasAllThatTheServerSays(string job, string says) => Assert.AreEqual(says, Says(Of(Board(job))[0]));

        [Test]
        public void AnEscort_HasARowUnderIt_ForEachShipAndRig()
        {
            var rows = Of(Board("20")).ConvertAll(Says);
            Assert.AreEqual("Escort · whoever takes the haul, Ceres Freeport to Stickney Yards | from Shipper | 300 cr | none | 1 d 4 h | (28 game days) | Take | after taking it", rows[0]);
            Assert.AreEqual("with the Sentry", rows[1].Trim());
            Assert.AreEqual("with the OWP-TV-02 | The escort could not be taken: a passage escort takes a ship hull.", rows[2].Trim());
            Assert.AreEqual(3, rows.Count);
        }

        [TestCase(@"{""kind"":""from_acceptance"",""term_ic_secs"":90000}", "1 h 02 min | (1.0 game days)", "after taking it")]
        [TestCase(@"{""kind"":""by"",""deadline_ic"":188234}", "2 h 10 min | (2.2 game days)", "left")]
        [TestCase(@"{""kind"":""by"",""deadline_ic"":434}", "Its time is over.", null)]
        [TestCase(@"{""kind"":""by"",""deadline_ic"":null}", "unknown", null)]
        [TestCase(@"{""kind"":""on_performance""}", "paid on arrival", null)]
        [TestCase(@"{""kind"":""daily""}", null, null)]
        [TestCase(@"{""kind"":""tide""}", "unknown", null)]
        [TestCase("{}", "unknown", null)]
        public void EachTerm_HasItsWords(string term, string says, string unit)
        {
            var cell = Of(Board("19", $@"{{""term"":{term}}}"))[0].Cells[3];
            Assert.AreEqual((says, unit), (cell == null ? null : string.Join(" | ", new[] { cell.Words, cell.Second }.Where(words => words != null)), cell?.Unit));
        }

        [Test]
        public void ATimeThatRuns_IsShorterAfterAWhile_AndIsInNoSecondPress()
        {
            var job = Board("19", @"{""term"":{""kind"":""by"",""deadline_ic"":188234}}");
            Assert.AreEqual("1 h 10 min", Of(Look(passed: 3_600d), job)[0].Cells[3].Words);
            Assert.AreEqual(ActOf(job).Names, ActOf(job, Look(passed: 3_600d)).Names);
        }

        [Test]
        public void AnotherRateOfTheClock_SaysNoHour()
        {
            TacSimIcRate.Read(JsonNode.FromLong(48));
            StringAssert.Contains("you pay it, by the game day", Says(Of(Board("#836"))[0]));
            StringAssert.Contains("14 h 00 min | (28 game days)", Says(Of(Board("19"))[0]));
            TacSimIcRate.Read(JsonNode.FromLong(0));
            StringAssert.Contains("28 game days after taking it", Says(Of(Board("19"))[0]), "nobody knows how long that is for the player");
        }

        [Test]
        public void WhatIsNotTold_IsUnknown_AndNeverNone()
        {
            var job = Board("19");
            foreach (string key in new[] { "pay_minor", "bond_minor" }) job.AsObject().Remove(key);
            With(job, "haul", @"{""mass_kg"":null}");
            string says = Says(Of(job)[0]);
            StringAssert.Contains("an unknown mass and 1.2 m³", says);
            StringAssert.Contains("| unknown | unknown |", says);
            StringAssert.DoesNotContain("none", says);
            StringAssert.Contains($"Take: {TacSimJobRows.NotAllTerms}", says);
        }

        [Test]
        public void AKindThatThisClientDoesNotKnow_HasItsSubject_AndNoAct() =>
            Assert.AreEqual("Job · watch the gate | from Shipper | 200 cr | 150 cr | unknown", Says(Of(Board("19", @"{""kind"":""night_watch"",""subject"":""watch the gate"",""term"":{}}"))[0]));

        // ---- The order, and what is only said -----------------------------------------------------------------------------

        /// <summary>The server sorts, and nothing that pays more or lies on the way comes before.</summary>
        [Test]
        public void TheRowsKeepTheOrderOfTheServer()
        {
            var look = Look();
            look.PlanPorts = new[] { "stickney" };
            var rows = Of(look, Board("#585"), Board("19", @"{""pay_minor"":1}"), Board("17"), Board("19", @"{""job"":""44"",""pay_minor"":99999900}"));
            CollectionAssert.AreEqual(new[] { "job:retrieval:#585", "job:haul:19", "job:escort:17", "job:haul:44" }, rows.Where(row => row.Set == 0).Select(row => row.Key));
            Assert.IsTrue(rows.All(row => !row.IsOfQuest && !row.IsPicked));
        }

        [Test]
        public void TheEndOfTheWay_AndTheIsidisOperation_AreQuietWords()
        {
            var look = Look();
            look.PlanPorts = new[] { "stickney" };
            string SecondOf(JsonNode job) => Of(look, job)[0].Cells[0].Second;
            StringAssert.EndsWith($" · {TacSimJobRows.PlanPort}", SecondOf(Board("19")));
            StringAssert.EndsWith($" · {TacSimJobRows.PlanPort}", SecondOf(Board("20")));
            Assert.AreEqual(TacSimJobRows.PlanPort, SecondOf(Board("#805")));
            StringAssert.DoesNotContain("plan", SecondOf(Board("#585")));
            StringAssert.DoesNotContain("plan", SecondOf(Board("17")));
            StringAssert.EndsWith($" · {TacSimJobRows.ForIsidis}", SecondOf(Board("#585", @"{""for_operation"":3}")));
        }

        [Test]
        public void TwoJobsThatReadTheSame_HaveTheirNumbers_AlsoInTheSentence()
        {
            var rows = Of(Board("19"), Board("19", @"{""job"":""22"",""pay_minor"":30000}"), Board("#585"));
            CollectionAssert.AreEqual(new[] { "· 3 t of metal concentrate to Stickney Yards (#19)", "· 3 t of metal concentrate to Stickney Yards (#22)", "· OWP-TV-08 to Ceres Freeport" }, rows.Select(row => row.Cells[0].Words));
            StringAssert.Contains("to Stickney Yards (#22) for 300 cr", rows[1].Acts[0].Names);
            // The other one is there, and only not shown.
            StringAssert.Contains("(#19)", TacSimJobRows.Board(new[] { Board("19") }, new[] { Board("19"), Board("19", @"{""job"":""22""}") }, Look())[0].Cells[0].Words);
        }

        // ---- One reason over several rows ---------------------------------------------------------------------------------

        [Test]
        public void AReasonOfRowsThatFollowEachOther_IsSaidOnce()
        {
            const string why = "Your account already has an unfinished survey commission.";
            var rows = Of(Board("19"), Board("juling-k"), Board("kerwan-f"), Board("occator-p"), Board("#805"));
            Assert.AreEqual($"{why}\nIt holds up the 3 jobs under it.", rows[1].Says);
            Assert.AreEqual(1, rows.Count(row => Says(row).Contains(why)));
            Assert.IsTrue(rows.Skip(2).Take(3).All(row => !row.Acts[0].IsOn && row.Acts[0].Reason == null));
            StringAssert.Contains("No passenger service", rows[5].Acts[0].Reason);
            // With another row between them each has it, and no row is moved.
            rows = Of(Board("juling-k"), Board("#805"), Board("kerwan-f"), Board("19"), Board("occator-p"));
            Assert.AreEqual(3, rows.Count(row => Says(row).Contains(why)));
            Assert.IsTrue(rows.All(row => row.Says == null));
            rows = Of(Board("juling-k"), Board("kerwan-f", @"{""take_blocked_text"":""Your account already has an unfinished survey commission""}"));
            Assert.IsTrue(rows.All(row => row.Says == null), "letter for letter the same");
        }

        /// <summary>A reason of the client is about one row alone.</summary>
        [Test]
        public void WhatThePlayerStillHasToPick_IsSaidUnderEachRow()
        {
            var rows = Of(Board("17"), Board("17", @"{""job"":""23""}"));
            Assert.AreEqual(2, rows.Count(row => row.Acts?.FirstOrDefault()?.Reason == TacSimJobRows.PickGuard));
        }

        // ---- The acts -----------------------------------------------------------------------------------------------------

        [Test]
        public void EachKind_HasItsCommand_AndNamesAllOfIt()
        {
            void Takes(JsonNode job, string id, string command, string names)
            {
                var act = ActOf(job);
                Assert.AreEqual((id, command, names, "Take"), (act.Id, act.Command, act.Names, act.Label));
            }
            Takes(Board("19"), "job:haul:19:take", "+haul/accept 19 go", "takes the haul of 3 t of metal concentrate to Stickney Yards for 200 cr, and leaves a bond of 150 cr. The goods go into the hold now." + Bond);
            Takes(Board("#585"), "job:retrieval:#585:take", "+salvage/accept #585 go", "takes the retrieval of OWP-TV-08 to Ceres Freeport for 20,000 cr, and leaves a bond of 4,000 cr." + Bond);
            Takes(Board("kerwan-f", @"{""can_take"":true}"), "job:survey:kerwan-f:take", "+survey/accept kerwan-f go", "takes the survey of block F of Kerwan Floor, 256 pockets, for 500 cr.");
            Takes(Board("20"), "job:escort:20:take", "+escort/accept 20 with=#468 go", "takes the escort of whoever takes the haul from Ceres Freeport to Stickney Yards with the Sentry for 300 cr.");
            var asks = ActOf(Board("#805", @"{""can_take"":true}"));
            Assert.AreEqual(("job:passage:#805:ask", "+passage/offer #805", (string)null, true), (asks.Id, asks.Command, asks.Names, asks.GoesOnce));
        }

        [Test]
        public void TheBondOfAnEscort_IsNamed_AndNobodyIsSaidToGetIt()
        {
            var big = With(Board("20", @"{""pay_minor"":1200000,""bond_minor"":240000}"), "poster", @"{""name"":""Shipper""}");
            StringAssert.EndsWith(" with the Sentry for 12,000 cr, and leaves a bond of 2,400 cr." + Bond, ActOf(big).Names);
            StringAssert.DoesNotContain("bond", ActOf(Board("20", @"{""pay_minor"":10000}")).Names);
            foreach (string job in new[] { "19", "#585" }) StringAssert.DoesNotMatch("Shipper|Second", ActOf(Board(job)).Names);
        }

        [TestCase("19", "haul", @"{""qty"":null}")]
        [TestCase("#585", "retrieval", @"{""to"":{}}")]
        [TestCase("20", "escort", @"{""journey"":{""kind"":""tide""}}")]
        [TestCase("kerwan-f", "survey", @"{""pocket_count"":null}")]
        public void WithoutAllOfItsTerms_NoJobCanBeTaken(string job, string part, string fields)
        {
            var act = ActOf(With(Board(job, @"{""can_take"":true}"), part, fields));
            Assert.AreEqual(((string)null, TacSimJobRows.NotAllTerms), (act.Command, act.Reason));
            Assert.IsFalse(ActOf(Board(job, @"{""can_take"":true,""term"":{""kind"":""tide""}}")).IsOn);
        }

        [Test]
        public void SomebodyWhoOffersToWork_IsWrittenTo_AndOneWithoutANameIsNot()
        {
            string to = null;
            var look = Look();
            look.Write = name => to = name;
            var act = ActOf(Board("#836"), look);
            Assert.AreEqual(("Write to Hand", (string)null), (act.Label, act.Command));
            act.Local();
            Assert.AreEqual("Hand", to);
            CollectionAssert.IsEmpty(Of(With(Board("#836"), "poster", @"{""name"":null}"))[0].Acts);
        }

        // ---- Who goes with an escort ---------------------------------------------------------------------------------------

        private static JsonNode Guard(string id, string name, bool can = true) =>
            JsonNode.Parse($@"{{""hull_id"":""{id}"",""hull_name"":""{name}"",""can_take"":{(can ? "true" : "false")},""take_blocked_text"":{(can ? "null" : "\"It is in the yard.\"")}}}");

        private static JsonNode Escort(params JsonNode[] guards)
        {
            var job = Board("17");
            job["escort"]["with"] = ListOf(guards);
            return job;
        }

        private static (string Command, string Reason, string Marks) Goes(JsonNode job, string pick = null)
        {
            var look = Look();
            look.GuardOf = of => of == "escort:17" ? pick : null;
            var rows = Of(look, job);
            return (rows[0].Acts[0].Command, rows[0].Acts[0].Reason, string.Join(" ", rows.Skip(1).Select(row => row.Radio == null ? "-" : row.Radio == true ? "x" : "o")));
        }

        [Test]
        public void TheMark_IsSetByItself_OnlyWhenOneAloneCanGo()
        {
            var (sentry, rig, hurt) = (Guard("#468", "Sentry"), Guard("#567", "OWP-TV-02"), Guard("#600", "Wren", can: false));
            Assert.AreEqual(((string)null, TacSimJobRows.NoGuard, string.Empty), Goes(Escort()));
            Assert.AreEqual(((string)null, TacSimJobRows.NoGuard, "-"), Goes(Escort(hurt)));
            Assert.AreEqual(("+escort/accept 17 with=#468 go", (string)null, "x"), Goes(Escort(sentry)));
            Assert.AreEqual(("+escort/accept 17 with=#468 go", (string)null, "x -"), Goes(Escort(sentry, hurt)));
            Assert.AreEqual(((string)null, TacSimJobRows.PickGuard, "o o"), Goes(Escort(sentry, rig)));
            Assert.AreEqual(("+escort/accept 17 with=#567 go", (string)null, "o x"), Goes(Escort(sentry, rig), "#567"));
            // One that can go no longer is no pick any more, and neither is one that is gone.
            Assert.AreEqual(((string)null, TacSimJobRows.PickGuard, "o o -"), Goes(Escort(sentry, rig, hurt), "#600"));
            Assert.AreEqual(((string)null, TacSimJobRows.PickGuard, "o o"), Goes(Escort(sentry, rig), "#1"));
            var unknown = Board("17");
            unknown["escort"].AsObject().Remove("with");
            Assert.AreEqual(((string)null, TacSimJobRows.UnknownGuards, string.Empty), Goes(unknown));
        }

        [Test]
        public void ThePickOfOneJob_IsNoneOfAnother_AndThePressTellsWhich()
        {
            (string, string) picked = default;
            var look = Look();
            look.PickGuard = (job, hull) => picked = (job, hull);
            look.GuardOf = job => job == "escort:17" ? "#567" : null;
            var rows = Of(look, Board("17"), Board("17", @"{""job"":""23""}"));
            CollectionAssert.AreEqual(new bool?[] { null, false, true, null, false, false }, rows.Select(row => row.Radio));
            StringAssert.Contains(" with the OWP-TV-02 for 100 cr", rows[0].Acts[0].Names);
            Assert.IsNull(rows[2].Open, "it is picked already");
            rows[4].Open();
            Assert.AreEqual(("escort:23", "#468"), picked);
        }

        [Test]
        public void WhatTheServerHasAgainstAllOfThem_IsSaidOnce()
        {
            const string why = "You hold no account.";
            var job = Escort(Guard("#468", "Sentry", can: false), Guard("#567", "OWP-TV-02", can: false));
            MoneyStage.Set(job, $@"{{""can_take"":false,""take_blocked_text"":""{why}""}}");
            foreach (var guard in job["escort"]["with"].AsArray()) guard["take_blocked_text"] = JsonNode.FromString(why);
            Assert.AreEqual(1, Of(job).Count);
            job["escort"]["with"][1]["take_blocked_text"] = JsonNode.FromString("It is in the yard.");
            CollectionAssert.AreEqual(new[] { why, null }, Of(job).Select(row => row.Acts?[0].Reason));
            StringAssert.Contains("with the OWP-TV-02 | It is in the yard.", Says(Of(job)[1]));
        }

        [Test]
        public void TwoShipsOfOneName_HaveTheirNumbers()
        {
            var rows = Of(Escort(Guard("#468", "Sentry"), Guard("#469", "Sentry")));
            StringAssert.Contains("with the Sentry (#468)", Says(rows[1]));
            StringAssert.Contains("with the Sentry (#469)", Says(rows[2]));
        }

        // ---- Words --------------------------------------------------------------------------------------------------------

        [TestCase("19", true, true)]
        [TestCase("#836", true, true)]
        [TestCase("kerwan-f", true, false)]
        [TestCase("kerwan-f", false, true)]
        public void TheTick_HidesOnlyWhatIsRefused(string job, bool onlyMine, bool stays) => Assert.AreEqual(stays, TacSimJobRows.Stays(Board(job), onlyMine));

        [Test]
        public void TheClientSaysNeither_SheNorWhatIsBest()
        {
            var jobs = RecordedPortServer.Sample("port_jobs.json")["board"]["rows"].AsArray().Select(row => Job("board", row.Str("job"), @"{""can_take"":true,""take_blocked_text"":null}")).ToArray();
            string all = string.Join("\n", Of(jobs).SelectMany(row => new[] { Says(row), row.Acts?.FirstOrDefault()?.Names }).Concat(TacSimJobRows.Columns.Select(column => column.Head)).Concat(TacSimJobWords.AllKinds.Select(TacSimJobRows.NoneOf)));
            Assert.IsFalse(Regex.IsMatch(all, @"\b(she|her|he|his|best|weapon|IC)\b", RegexOptions.IgnoreCase), all);
        }
    }
}
