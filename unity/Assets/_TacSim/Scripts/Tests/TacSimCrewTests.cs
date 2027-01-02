using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.JobsStage;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The people for hire and the player's own crew: what a row says, who can be called, asked out of a rig and let go, and what is owed.</summary>
    [TestFixture]
    internal sealed class TacSimCrewTests
    {
        [TearDown]
        public void Forget() => TacSimIcRate.Clear();

        private static JsonNode Recorded => RecordedPortServer.Sample("port_jobs_crew.json");
        private static JsonNode Hand(string fields = "{}", int at = 1) => Like(Recorded["crew_for_hire"]["rows"][at], fields);
        private static JsonNode Mate(string fields = "{}") => Like(Recorded["crew"]["rows"][0], fields);

        private static List<TacSimKitTableRow> Of(JsonNode[] forHire, JsonNode[] crew, (int, bool)? offered = null, Action board = null, Action debts = null) =>
            TacSimCrewRows.Of(BookFeed.List(forHire), BookFeed.List(crew), JobsStage.Look(), offered, board, debts);
        private static TacSimKitTableRow ForHire(string fields, int at = 1) => Of(new[] { Hand(fields, at) }, new JsonNode[0]).Single(row => row.Key.StartsWith("hire:"));
        private static TacSimKitTableRow Hired(string fields) => Of(new JsonNode[0], new[] { Mate(fields) }).Single(row => row.Key == "crew:#802");
        private static string[] Acts(TacSimKitTableRow row) => row.Acts.Select(act => act.Label).ToArray();

        // ---- For hire ---------------------------------------------------------------------------------------------------

        [Test]
        public void SomebodyForHire_HasTheWageByTheHour_AndByTheRealDay()
        {
            Assert.AreEqual("Sana Okonkwo | officer · mining and recovery | for hire | 20 cr an hour (game day) | 480 cr a real day | Hire", MoneyStage.Says(ForHire("{}")));
            Assert.AreEqual("hires Sana Okonkwo for 20 cr an hour (game day), paid to Freeport Registry.", ForHire("{}").Acts.Single().Names);
            StringAssert.Contains("10 cr an hour (game day) | 240 cr a real day", MoneyStage.Says(ForHire("{}", 0)));
            TacSimIcRate.Read(JsonNode.FromDouble(48.0));
            StringAssert.Contains("| 20 cr a game day | Hire", MoneyStage.Says(ForHire("{}")));
            Assert.AreEqual("a wage is by the game day", TacSimCrewRows.Line);
        }

        [Test]
        public void WithoutAPayee_ThereIsNoWage()
        {
            var row = ForHire(@"{""payee"":null}");
            StringAssert.Contains("| no wage | Hire", MoneyStage.Says(row));
            Assert.AreEqual("hires Sana Okonkwo for no wage.", row.Acts.Single().Names);
        }

        [Test]
        public void TermsThatAreMissing_SwitchTheHireOff()
        {
            foreach (string fields in new[] { @"{""terms_hash"":null}", @"{""daily_wage_minor"":""?""}", @"{""payee"":{""id"":6}}" })
            {
                var act = ForHire(fields).Acts.Single();
                Assert.AreEqual((false, fields.Contains("hash") ? TacSimCrewRows.NoTerms : TacSimJobRows.NotAllTerms), (act.IsOn, act.Reason), fields);
            }
            Assert.AreEqual("They want no work.", ForHire(@"{""can_hire"":false,""hire_blocked_text"":""They want no work."",""terms_hash"":null}").Acts.Single().Reason, "the reason of the server stands first");
        }

        // ---- The crew ---------------------------------------------------------------------------------------------------

        [Test]
        public void AHireInPort_IsCalledAboard_AndIsNotAskedOutOfARig()
        {
            var row = Hired("{}");
            Assert.AreEqual("Ilya Mendes | rating · mining and recovery · hired at Ceres Freeport | in port at Ceres Freeport | 10 cr an hour (game day) | 240 cr a real day | Call aboard | Discharge", MoneyStage.Says(row));
            Assert.AreEqual("+sortie/board #802", row.Acts[0].Command);
            StringAssert.DoesNotContain("not inside a unit", MoneyStage.Says(row));
        }

        [TestCase(@"{""kind"":""ship"",""hull_id"":""#412"",""hull_name"":""Salt Moth""}", "aboard the Salt Moth", "Discharge")]
        [TestCase(@"{""kind"":""unit"",""unit_id"":""#564"",""unit_name"":""OWP-TV-01""}", "in OWP-TV-01", "Call aboard,Ask to leave the rig,Discharge")]
        [TestCase(@"{""kind"":""elsewhere""}", "elsewhere", "Call aboard,Discharge")]
        [TestCase(@"{""kind"":""captured""}", "captured", "Discharge")]
        [TestCase(@"{""kind"":""moon""}", "unknown", "Call aboard,Discharge")]
        public void EachPlace_HasItsWords_AndItsActs(string place, string words, string acts)
        {
            var row = Hired($@"{{""location"":{place},""can_unseat"":true,""unseat_blocked_text"":null}}");
            Assert.AreEqual((words, acts), (row.Cells[1].Words, string.Join(",", Acts(row))));
        }

        /// <summary>Where a captive is, and where they signed on, nobody is told here.</summary>
        [Test]
        public void ACaptive_HasNoPlace_AndTheWholeReasonOfTheServer()
        {
            string says = MoneyStage.Says(Hired(@"{""location"":{""kind"":""captured""},""can_discharge"":false,""discharge_blocked_text"":""Ilya Mendes is in custody: a hire another party holds cannot be discharged.""}"));
            Assert.AreEqual("Ilya Mendes | rating · mining and recovery | captured | 10 cr an hour (game day) | 240 cr a real day | Discharge: Ilya Mendes is in custody: a hire another party holds cannot be discharged.", says);
        }

        [Test]
        public void WagesThatAreOwed_StandUnderTheRow_WithAWayToTheDebts()
        {
            bool opened = false;
            var rows = Of(new JsonNode[0], new[] { Mate(@"{""arrears_minor"":2000}") }, debts: () => opened = true);
            var owed = rows.Single(row => row.Key == "crew:#802:owed");
            Assert.AreEqual("You owe 20 cr of wages. Debts", string.Concat(owed.Cells[1].Parts.Select(part => part.Words)));
            Assert.AreEqual(("owed", TacSimKitTone.Bad, TacSimKitInk.Loss), (owed.Cells[0].Tag.Value.Words, owed.Cells[0].Tag.Value.Tone, owed.Cells[1].Ink), "by word and shape, and not by color alone");
            owed.Cells[1].Parts[1].Open();
            Assert.IsTrue(opened);
            CollectionAssert.DoesNotContain(Of(new JsonNode[0], new[] { Mate() }).Select(row => row.Key), "crew:#802:owed");
            Assert.AreEqual(TacSimCrewRows.ArrearsUnknown, Of(new JsonNode[0], new[] { Mate(@"{""arrears_minor"":null}") }).Single(row => row.Key == "crew:#802:owed").Says, "unknown is not 0");
        }

        [Test]
        public void TwoOfOneName_HaveTheirNumbers()
        {
            var rows = Of(new JsonNode[0], new[] { Mate(), Mate(@"{""person"":{""id"":""#810"",""name"":""Ilya Mendes""}}") });
            CollectionAssert.AreEqual(new[] { "Ilya Mendes (#802)", "Ilya Mendes (#810)" }, rows.Where(row => row.Cells != null).Select(row => row.Cells[0].Words));
        }

        [Test]
        public void AnEmptyList_AnUnreadableOne_AndOneThatDidNotCome_ReadOtherwise()
        {
            CollectionAssert.AreEqual(new[] { "For hire in this room", TacSimCrewRows.NobodyForHire, "Your crew", TacSimCrewRows.NobodyHired }, Of(new JsonNode[0], new JsonNode[0]).Select(row => row.Group ?? row.Says));
            var dark = BookFeed.List();
            dark["record_unreadable"] = JsonNode.FromBool(true);
            CollectionAssert.AreEqual(new[] { "Your crew", TacSimJobsPage.NotAllRead }, TacSimCrewRows.Of(BookFeed.List(), dark, JobsStage.Look(), null, null, null).Skip(2).Select(row => row.Group ?? row.Says));
            CollectionAssert.AreEqual(new[] { "Your crew", TacSimFeedWords.UnknownList }, TacSimCrewRows.Of(BookFeed.List(), null, JobsStage.Look(), null, null, null).Skip(2).Select(row => row.Group ?? row.Says));
        }

        // ---- The page ---------------------------------------------------------------------------------------------------

        private static void On(Action<ScreenStage> check, Action<ScreenStage> before = null) => JobsStage.With(TacSimJobsSection.Crew, check, stage =>
        {
            stage.Take("port.jobs", "port_jobs_crew.json", "crew_for_hire", "crew");
            before?.Invoke(stage);
        });

        [Test]
        public void EachAct_GoesOutByteForByte() => On(stage =>
        {
            string hash = Hand()["terms_hash"].AsString();
            PressTwice(stage, "crew:#804:hire", "hires Sana Okonkwo for 20 cr an hour (game day), paid to Freeport Registry.", $"+sortie/hire #804={hash}");
            string asked = string.Join("\n", Asked(stage));
            StringAssert.Contains("crew_for_hire", asked);
            StringAssert.Contains("board", asked);
            PressTwice(stage, "crew:#802:discharge", "ends the hire of Ilya Mendes and settles the last wage.", "+sortie/discharge #802");
            stage.Server.Commands.Clear();
            Press(stage, "crew:#802:board");
            CollectionAssert.AreEqual(new[] { "+sortie/board #802" }, Sent(stage), "one press");
        });

        [Test]
        public void SomebodyInARig_IsAskedToLeaveIt_OnOnePress() => On(stage =>
        {
            Press(stage, "crew:#802:unseat");
            CollectionAssert.AreEqual(new[] { "+sortie/unseat #802" }, Sent(stage));
        }, stage => Set(Frame(stage)["crew"]["rows"][0], @"{""location"":{""kind"":""unit"",""unit_id"":""#564"",""unit_name"":""OWP-TV-01""},""can_unseat"":true,""unseat_blocked_text"":null}"));

        /// <summary>A player who offers to work is on the board. The link is there only for the board of this port, and only when there is one.</summary>
        [Test]
        public void TheLinkToTheBoard_IsForThePlayersOnTheBoardOfThisPort()
        {
            On(stage =>
            {
                StringAssert.Contains("1 player offers to work, on the board", JobsStage.Page(stage));
                stage.Hud.JobsCrew.List.Table.LinkOf("offered", "1 player offers to work, on the board").onClick.Invoke();
                stage.Pass(ScreenStage.SettleMs);
                Assert.AreEqual(("Board", "crew"), (stage.Hud.Jobs.OpenSection, stage.Hud.JobsState.Kind));
                stage.Hud.JobsBoard.Turn("stickney", null);
                stage.Pass(ScreenStage.SettleMs);
                stage.Hud.OpenJobs(TacSimJobsSection.Crew);
                stage.Pass(ScreenStage.SettleMs);
                StringAssert.DoesNotContain("on the board", JobsStage.Page(stage), "that is the board of another port");
            }, stage => stage.Server.FramesBy["port.jobs"] = query =>
            {
                if (query.Str("venue") != "stickney") return null;
                var other = Frame(stage).Clone();
                other["board"]["venue"] = JsonNode.FromString("stickney");
                return other;
            });
            On(stage => StringAssert.DoesNotContain("on the board", JobsStage.Page(stage)), stage =>
            {
                var board = Frame(stage)["board"];
                board["rows"] = ListOf(board["rows"].AsArray().Where(row => row.Str("kind") != "crew"));
            });
            On(stage => StringAssert.Contains("Players offer to work, on the board", JobsStage.Page(stage)), stage => Frame(stage)["board"]["more_posted"] = JsonNode.FromBool(true));
        }

        [Test]
        public void TheLinkToTheDebts_OpensThem() => On(stage =>
        {
            stage.Hud.JobsCrew.List.Table.LinkOf("crew:#802:owed", "Debts").onClick.Invoke();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((TradeTerminalTab.Money, "Debts"), (stage.Hud.ActiveTradeTab, stage.Hud.Money.OpenSection));
        }, stage => Set(Frame(stage)["crew"]["rows"][0], @"{""arrears_minor"":2000}"));

        [Test]
        public void ARefusal_StandsUnderItsRow() => On(stage =>
        {
            stage.PressAct("crew:#802:board");
            stage.Hud.Jobs.Hear(TacSimLogLine.OfServer("error", "Ilya is busy.", "Ilya is busy."));
            StringAssert.Contains("Ilya is busy.", stage.Hud.JobsCrew.List.Table.Shown.Single(row => row.Contains("Ilya Mendes")));
        });
    }
}
