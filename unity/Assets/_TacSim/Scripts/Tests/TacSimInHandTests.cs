using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using static TacSim.Tests.JobsStage;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The jobs in hand: their order, their state, the time that is left, and who can hand over, withdraw and give up.</summary>
    [TestFixture]
    internal sealed class TacSimInHandTests
    {
        private const long Hour = 86_400, Now = 434;

        [SetUp]
        public void Zone() => TacSimOwnTime.ZoneMinutesForTests = -360;

        [TearDown]
        public void Forget()
        {
            TacSimOwnTime.ZoneMinutesForTests = null;
            TacSimIcRate.Clear();
        }

        private static List<TacSimKitTableRow> Of(params JsonNode[] jobs) => TacSimInHandRows.Of(jobs, JobsStage.Look());
        private static JsonNode Work(string job, string fields = "{}") => Job("work", job, fields);
        private static string One(JsonNode job) => JobsStage.Says(Of(job).Single());
        /// <summary>A haul that the player posted and nobody took.</summary>
        private static JsonNode Posted(string fields = "{}")
        {
            var job = Work("18", @"{""job"":""31"",""roles"":[""poster""],""taker"":null,""stage"":""posted"",""stage_text"":""posted, waiting for a hauler"",""bond_minor"":null,""can_withdraw"":true,""withdraw_blocked_text"":null}");
            Set(job, fields);
            return job;
        }

        private static string[] Acts(JsonNode job) => Of(job)[0].Acts.Select(act => act.Label).ToArray();

        // ---- What a row says --------------------------------------------------------------------------------------------

        [Test]
        public void AHaulAboard_HasWhoPays_TheBond_AndTheTimeThatIsLeft() => Assert.AreEqual(
            "Haul · 3 t of metal concentrate to Stickney Yards | from Shipper · pays 200 cr · your bond 150 cr | aboard, held for the job | 1 d 3 h | until Wed 6 Jan, 21:59 | Deliver: Your hull is not docked at Stickney Yards, the haul's destination. | (28.0 game days)"
                .Replace("until Wed 6 Jan, 21:59", Of(Work("18"))[0].Cells[2].Second), One(Work("18")));

        /// <summary>It is 17:00 on 4 January for the player.</summary>
        [Test]
        public void TheHour_IsThatOfThePlayer()
        {
            var cell = Of(Work("18", $@"{{""deadline_ic"":{Now + 10 * Hour}}}"))[0].Cells[2];
            Assert.AreEqual(("10 h 00 min", "(10 game days)", "until tomorrow 03:00 (09:00\u00a0UTC)"), (cell.Words, cell.Unit, cell.Second));
            cell = Of(Posted($@"{{""deadline_ic"":{Now + 10 * Hour}}}"))[0].Cells[2];
            Assert.AreEqual(("10 h 00 min", "waits until tomorrow 03:00 (09:00\u00a0UTC)"), (cell.Words, cell.Second));
        }

        [Test]
        public void WhoeverPostedIt_IsNeverToldThatTheFeeIsTheirs()
        {
            var job = Posted();
            string says = One(job);
            StringAssert.StartsWith("[posted] Haul · 3 t of metal concentrate to Stickney Yards | posted by you · the fee of 200 cr is held · loads at Ceres Freeport, 3 t and 1.2 m³ | posted, waiting for a hauler", says);
            StringAssert.DoesNotContain("your fee", (says + Of(job)[0].Acts[0].Names).ToLowerInvariant());
            string taken = One(Posted(@"{""stage"":""aboard"",""stage_text"":""aboard, held for the job"",""taker"":{""id"":""#840"",""kind"":""object"",""name"":""Guard""},""bond_minor"":15000}"));
            StringAssert.Contains("posted by you · the fee of 200 cr is held · a bond of 150 cr · taken by Guard", taken);
            StringAssert.DoesNotContain("loads at", taken);
            StringAssert.DoesNotContain("[posted]", taken);
        }

        [Test]
        public void ARetrievalOfAnOrganization_HasItsName()
        {
            string says = One(Work("#564", @"{""roles"":[""poster""],""poster"":{""id"":30,""kind"":""organization"",""name"":""Larkline""},""taker"":null,""stage"":""open"",""stage_text"":""posted, waiting for somebody to take it"",""bond_minor"":null}"));
            StringAssert.StartsWith("[posted] Retrieval · OWP-TV-01 to Ceres Freeport | posted by Larkline · the fee of 20,000 cr is held · lies elsewhere | posted, waiting for somebody to take it", says);
            StringAssert.Contains("from Poster · pays 20,000 cr · your bond 4,000 cr", One(Work("#564")));
            CollectionAssert.IsEmpty(Acts(Work("#564")), "no command withdraws one");
        }

        [Test]
        public void AJobThatIsOver_SaysSo_WithTheWordsOfTheServer()
        {
            var row = Of(Work("2", $@"{{""deadline_ic"":{Now}}}"))[0];
            Assert.AreEqual(("over", TacSimInHandRows.IsOver, "taken, waiting for her journey", true), (((TacSimJobStateOf)row.Part).Pill, row.Cells[1].Words, row.Cells[1].Second, row.Cells[2] == null));
            Assert.IsNull(Of(Work("2", $@"{{""deadline_ic"":{Now + 1}}}"))[0].Part);
            StringAssert.StartsWith("[over]", One(Posted($@"{{""deadline_ic"":{Now - 1}}}")));
        }

        /// <summary>One for another port than that of Tycho Mutual stays on the board after its wait, and can still be taken.</summary>
        [Test]
        public void AnOpenRetrieval_IsNeverOver_AndHasNoTimeThen()
        {
            var job = Work("#564", $@"{{""roles"":[""poster""],""taker"":null,""stage"":""open"",""stage_text"":""posted, waiting for somebody to take it"",""deadline_ic"":{Now - 5}}}");
            var row = Of(job)[0];
            Assert.AreEqual(("posted", true), (((TacSimJobStateOf)row.Part).Pill, row.Cells[2] == null));
            CollectionAssert.AreEqual(new[] { "job:haul:18", "job:retrieval:#564" }, Of(job, Work("18")).Select(one => one.Key), "it stands with those without a time");
            StringAssert.StartsWith("[over]", One(Work("#564", $@"{{""deadline_ic"":{Now - 5}}}")), "one that the player took is");
        }

        /// <summary>What the player had to do is done, and the server settles the rest.</summary>
        [Test]
        public void AJobThatIsDone_IsNotOver_ThoughItsTimeHasPassed()
        {
            string says = One(Work("2", $@"{{""stage"":""kept"",""stage_text"":""kept"",""deadline_ic"":{Now - 5}}}"));
            StringAssert.Contains("| kept", says);
            StringAssert.DoesNotContain("over", says);
            StringAssert.DoesNotContain("unknown", says);
        }

        [Test]
        public void ATimeThatIsNotTold_IsUnknown_AndOneThatThereIsNotIsNotThere()
        {
            var job = Work("18");
            job.AsObject().Remove("deadline_ic");
            Assert.AreEqual("unknown", Of(job)[0].Cells[2].Words);
            Assert.IsNull(Of(Work("18", @"{""deadline_ic"":null}"))[0].Cells[2]);
        }

        // ---- A survey ----------------------------------------------------------------------------------------------------

        [TestCase("0", "0 of 256 pockets", 0f)]
        [TestCase("64", "64 of 256 pockets", 0.25f)]
        [TestCase("256", "256 of 256 pockets", 1f)]
        [TestCase("null", "unknown of 256 pockets", null)]
        public void ASurvey_SaysHowManyPocketsAreDone(string done, string says, float? share)
        {
            var row = Of(JobsStage.With(Work("ahuna-a"), "survey", $@"{{""pockets_done"":{done}}}"))[0];
            var state = (TacSimJobStateOf)row.Part;
            Assert.AreEqual((says, share, true), (state.Says, state.Share, row.Cells[1] == null));
            StringAssert.Contains("pays 500 cr · reward escrowed", row.Cells[0].Second);
            var part = new TacSimPocketsPart(new GameObject("into").transform, TacSimFonts.Base);
            part.Show(state);
            Assert.AreEqual((share != null, share > 0f), (Seen(part, TacSimPocketsPart.BarName), Seen(part, TacSimPocketsPart.FillName)), "without the figure there is no bar");
            part.Show(new TacSimJobStateOf("over", TacSimKitTone.Bad));
            Assert.IsFalse(Seen(part, TacSimPocketsPart.BarName) || Seen(part, TacSimPocketsPart.FillName));
            Object.DestroyImmediate(part.Root.parent.gameObject);
        }

        private static bool Seen(TacSimPocketsPart part, string name) => part.Root.Find(name).gameObject.activeSelf;

        [Test]
        public void ASurveyThatHasEnded_HasTheWordsOfTheServer()
        {
            StringAssert.Contains("| canceled; refund pending | 0 of 256 pockets", One(Work("ahuna-a", @"{""stage"":""canceled"",""stage_text"":""canceled; refund pending""}")));
            var over = Of(Work("ahuna-a", $@"{{""deadline_ic"":{Now - 9}}}"))[0];
            Assert.AreEqual(("over", TacSimInHandRows.IsOver, "0 of 256 pockets"), (((TacSimJobStateOf)over.Part).Pill, over.Cells[1].Words, over.Cells[1].Second));
        }

        // ---- The order -----------------------------------------------------------------------------------------------------

        [Test]
        public void TheOrder_IsOver_ThenTheSoonest_ThenWithoutATime_AndByNameForTheSame()
        {
            string At(long ic) => $@"{{""deadline_ic"":{Now + ic}}}";
            var rows = Of(Work("#564", @"{""deadline_ic"":null,""stage"":""house"",""stage_text"":""Tycho Mutual's now""}"), Work("ahuna-a", At(9 * Hour)), JobsStage.With(Work("18", At(9 * Hour)), "haul", @"{""good_label"":""zinc""}"),
                Work("18", At(9 * Hour).Replace("}", @",""job"":""19""}")), Work("2", At(-3)), Work("2", At(9 * Hour).Replace("}", @",""job"":""3""}")), Work("18", At(Hour).Replace("}", @",""job"":""20""}")));
            CollectionAssert.AreEqual(new[] { "job:escort:2", "job:haul:20", "job:escort:3", "job:haul:19", "job:haul:18", "job:survey:ahuna-a", "job:retrieval:#564" }, rows.Select(row => row.Key));
        }

        [Test]
        public void TwoHaulsThatReadTheSame_HaveTheirNumbers() => CollectionAssert.AreEqual(new[] { "· 3 t of metal concentrate to Stickney Yards (#18)", "· 3 t of metal concentrate to Stickney Yards (#22)" },
            Of(Work("18"), Work("18", @"{""job"":""22""}")).Select(row => row.Cells[0].Words));

        // ---- The acts ------------------------------------------------------------------------------------------------------

        [Test]
        public void EachPartInAJob_HasItsActs()
        {
            CollectionAssert.AreEqual(new[] { "Deliver" }, Acts(Work("18")), "whoever carries it withdraws nothing, though the flag is there with a reason");
            CollectionAssert.AreEqual(new[] { "Withdraw" }, Acts(Posted()), "and whoever posted it hands nothing over");
            CollectionAssert.IsEmpty(Acts(Work("2")));
            CollectionAssert.AreEqual(new[] { "Withdraw" }, Acts(Work("2", @"{""roles"":[""poster""]}")));
            CollectionAssert.AreEqual(new[] { "Give up" }, Acts(Work("ahuna-a")));
            CollectionAssert.AreEqual(new[] { "Deliver", "Withdraw" }, Acts(Work("18", @"{""roles"":null}")), "while nobody says which part it is, the flags decide");
            var taken = Of(Posted(@"{""can_withdraw"":false,""withdraw_blocked_text"":""Only the shipper withdraws a haul, and only before it is taken.""}"))[0].Acts[0];
            Assert.AreEqual(((string)null, "Only the shipper withdraws a haul, and only before it is taken."), (taken.Command, taken.Reason));
        }

        [Test]
        public void TheCommands_AndWhatTheSecondPressNames()
        {
            (string, string, string, TacSimKitKind, string) Of(JsonNode job) => TacSimInHandTests.Of(job)[0].Acts.Select(act => (act.Id, act.Command, act.Names, act.Kind, act.Asks)).Last();
            Assert.AreEqual(("job:haul:18:deliver", "+haul/deliver 18 go", (string)null, TacSimKitKind.Normal, "Confirm"), Of(Work("18", @"{""can_deliver"":true}")));
            Assert.AreEqual(("job:haul:31:withdraw", "+haul/withdraw 31 go", "withdraws the haul of 3 t of metal concentrate to Stickney Yards. The fee of 200 cr goes back to the account that it came from.", TacSimKitKind.Destructive, "Confirm withdraw"), Of(Posted()));
            Assert.AreEqual(("job:escort:2:withdraw", "+escort/withdraw 2 go", "withdraws the escort of Wren from Ceres Freeport to Stickney Yards. The fee of 300 cr goes back to the account that it came from.", TacSimKitKind.Destructive, "Confirm withdraw"),
                Of(Work("2", @"{""roles"":[""poster""],""can_withdraw"":true}")));
            Assert.AreEqual(("job:survey:ahuna-a:withdraw", "+survey/cancel ahuna-a go", "gives up the survey of block A of Ahuna Flank. Its pay goes back to Occator Water & Propellant.", TacSimKitKind.Destructive, "Confirm give up"), Of(Work("ahuna-a")));
        }

        // ---- In the client ---------------------------------------------------------------------------------------------------

        [Test]
        public void ThePage_CountsItsJobs_AndHandsOverOnOnePress() => JobsStage.With(TacSimJobsSection.InHand, stage =>
        {
            StringAssert.StartsWith("In hand\n4 jobs\n", Page(stage));
            Assert.AreEqual(4, InHand(stage).Count);
            Press(stage, "job:haul:18:deliver");
            CollectionAssert.AreEqual(new[] { "+haul/deliver 18 go" }, Sent(stage));
            stage.Game.SimulateServerSystemLineForTests("x");
            string asked = string.Join("\n", Asked(stage));
            StringAssert.Contains("board", asked);
            StringAssert.Contains("work", asked);
            PressTwice(stage, "job:survey:ahuna-a:withdraw", "gives up the survey of block A of Ahuna Flank.", "+survey/cancel ahuna-a go");
        }, stage => Set(Frame(stage)["work"]["rows"][0], @"{""can_deliver"":true,""deliver_blocked_text"":null}"));

        private static string Page(ScreenStage stage) => JobsStage.Page(stage);

        [Test]
        public void ARefusal_StandsUnderItsRow_AndGoesWithTheTurn() => JobsStage.With(TacSimJobsSection.InHand, stage =>
        {
            ScreenStage.AMoment();
            stage.PressAct("job:haul:18:deliver");
            stage.Hud.Jobs.Hear(TacSimLogLine.OfServer("error", "The port is closed.", "The port is closed."));
            StringAssert.Contains("The port is closed.", InHand(stage).Single(row => row.StartsWith("Haul")));
            stage.PressNamed("Side_Crew");
            stage.PressNamed("Side_InHand");
            StringAssert.DoesNotContain("The port is closed.", Page(stage));
        }, stage => Set(Frame(stage)["work"]["rows"][0], @"{""can_deliver"":true,""deliver_blocked_text"":null}"));

        /// <summary>No hint tells that a time is over. The page counts down, and asks once when it is.</summary>
        [Test]
        public void AJobThatRunsOut_IsAskedAboutOnce() => JobsStage.With(TacSimJobsSection.InHand, stage =>
        {
            StringAssert.Contains("1 min (", InHand(stage)[0]);
            CollectionAssert.IsEmpty(Asked(stage));
            After(stage, 60f);
            StringAssert.Contains("under 1 min", InHand(stage)[0]);
            CollectionAssert.IsEmpty(Asked(stage));
            After(stage, 40f);
            var asked = Asked(stage);
            Assert.AreEqual(1, asked.Length, string.Join("\n", asked));
            StringAssert.Contains("work", asked[0]);
            CollectionAssert.IsEmpty(Asked(stage));
        }, stage => Set(Frame(stage)["work"]["rows"][0], $@"{{""deadline_ic"":{Frame(stage).Long("now_ic") + 100 * 24}}}"));

        [Test]
        public void WithoutAJob_AndWithARecordThatCannotBeRead()
        {
            JobsStage.With(TacSimJobsSection.InHand, stage => StringAssert.Contains(TacSimInHandRows.None, Page(stage)), stage => Rows(stage, "work"));
            JobsStage.With(TacSimJobsSection.InHand, stage =>
            {
                StringAssert.Contains(TacSimJobsPage.NotAllRead, Page(stage));
                StringAssert.DoesNotContain(TacSimInHandRows.None, Page(stage));
            }, stage =>
            {
                Rows(stage, "work");
                Set(Frame(stage)["work"], @"{""record_unreadable"":true}");
            });
            JobsStage.With(TacSimJobsSection.InHand, stage =>
            {
                StringAssert.StartsWith("In hand\n", Page(stage));
                StringAssert.DoesNotContain("4 jobs", Page(stage));
                Assert.AreEqual(5, InHand(stage).Count);
                StringAssert.Contains(TacSimJobsPage.NotAllRead, InHand(stage)[4]);
            }, stage => Set(Frame(stage)["work"], @"{""record_unreadable"":true}"));
        }

        [Test]
        public void TheClientSaysNothingOfSheOrHer()
        {
            var jobs = new[] { Work("18"), Work("ahuna-a"), Work("#564"), Posted() };
            string all = string.Join("\n", Of(jobs).SelectMany(row => new[] { JobsStage.Says(row) }.Concat(row.Acts.Select(act => act.Names))));
            Assert.IsFalse(Regex.IsMatch(all, @"\b(she|her|he|his|best|weapon|IC)\b", RegexOptions.IgnoreCase), all);
        }
    }
}
