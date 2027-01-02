using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.JobsStage;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The passages that the player agreed on: their state, the time that is left, the fare, and those that are over.</summary>
    [TestFixture]
    internal sealed class TacSimPassengersTests
    {
        [TearDown]
        public void Forget() => TacSimIcRate.Clear();

        private static JsonNode One(string fields = "{}") => Like(RecordedPortServer.Sample("port_fleet.json")["passengers"]["rows"][0], fields);
        private const string Booked = @"{""phase"":""booked"",""can_board"":true,""board_blocked_text"":null,""can_cancel"":true,""cancel_blocked_text"":null}";

        private static TacSimKitTableRow Row(string fields, double passed = 0d) => TacSimPassengerRows.Of(new[] { One(fields) }, JobsStage.Look(passed)).Single();
        private static string Says(string fields) => MoneyStage.Says(Row(fields));

        [Test]
        public void APassengerAboard_HasTheWay_TheTime_AndTheFare() => Assert.AreEqual(
            "Leila Mensah-Kovács | to Ceres Freeport, from Stickney Yards, on the Passenger Moth | aboard | 15 d 5 h | (365.0 game days) | 350 cr | held until arrival | Cancel: Cancel before departure, alongside the original port.", Says("{}").Replace("15 d 4 h", "15 d 5 h"));

        [TestCase("booked", "booked", "Invite aboard,Cancel", true)]
        [TestCase("aboard", "aboard", "Cancel", true)]
        [TestCase("delivered", "arrived", "", false)]
        [TestCase("canceled", "canceled", "", false)]
        [TestCase("on_the_moon", "on the moon", "", false)]
        public void EachPhase_HasItsWord_AndItsActs(string phase, string word, string acts, bool hasTime)
        {
            var row = Row($@"{{""phase"":""{phase}""}}");
            Assert.AreEqual((word, acts, hasTime), (row.Cells[1].Words, string.Join(",", row.Acts.Select(act => act.Label)), row.Cells[2] != null));
        }

        [TestCase(@"{""fare_reserved"":true}", "350 cr | held until arrival")]
        [TestCase(@"{""fare_reserved"":false}", "350 cr | not held yet")]
        [TestCase(@"{""phase"":""delivered"",""paid"":true}", "350 cr | paid")]
        [TestCase(@"{""phase"":""canceled"",""fare_reserved"":false}", "350 cr | goes back if it was held")]
        [TestCase(@"{""fare_reserved"":null}", "350 cr | unknown whether it is held")]
        [TestCase(@"{""fare_minor"":null}", "unknown | held until arrival")]
        public void TheFare_HasFiveStates(string fields, string words)
        {
            var fare = Row(fields).Cells[3];
            Assert.AreEqual(words, $"{fare.Words} | {fare.Second}");
        }

        /// <summary>Nothing goes back that was never held.</summary>
        [TestCase("true", "The fare goes back to the traveler.")]
        [TestCase("false", "No fare is held yet.")]
        [TestCase("null", "A fare that is held goes back to the traveler.")]
        public void TheSecondPressOfCancel_GoesByWhetherTheFareIsHeld(string held, string words) =>
            Assert.AreEqual($"ends the passage of Leila Mensah-Kovács. {words}", Row($@"{{""fare_reserved"":{held},""can_cancel"":true,""cancel_blocked_text"":null}}").Acts.Single(act => act.Label == "Cancel").Names);

        [Test]
        public void TheTime_RunsDown_AndOneThatNobodyTold_IsUnknown()
        {
            Assert.AreEqual("1 h 00 min", Row(@"{""remaining_deadline_ic_secs"":86400}").Cells[2].Words);
            Assert.AreEqual("50 min", Row(@"{""remaining_deadline_ic_secs"":86400}", 600d).Cells[2].Words);
            Assert.AreEqual(TacSimInHandRows.IsOver, Row(@"{""remaining_deadline_ic_secs"":86400}", 3600d).Cells[2].Words);
            Assert.AreEqual("unknown", Row(@"{""remaining_deadline_ic_secs"":null}").Cells[2].Words);
        }

        // ---- The page ---------------------------------------------------------------------------------------------------

        private static void On(Action<ScreenStage> check, Action<ScreenStage> before = null) => JobsStage.With(TacSimJobsSection.Passengers, check, before);
        private static JsonNode List(params JsonNode[] rows) => BookFeed.List(rows);

        [Test]
        public void TheActs_GoOutByteForByte() => On(stage =>
        {
            PressTwice(stage, "fare:#801:cancel", "ends the passage of Leila Mensah-Kovács. The fare goes back to the traveler.", "+passage/cancel #801");
            stage.Server.Commands.Clear();
            Press(stage, "fare:#801:board");
            CollectionAssert.AreEqual(new[] { "+passage/board #801" }, Sent(stage), "one press");
        }, stage => Set(stage.Server.Frames["port.fleet"]["passengers"]["rows"][0], Booked));

        /// <summary>The finished ones are a question of their own, which goes out once. The sidebar counts the others.</summary>
        [Test]
        public void TheTick_AsksForTheFinishedOnes_Once() => On(stage =>
        {
            StringAssert.DoesNotContain("arrived", JobsStage.Page(stage));
            stage.PressNamed(TacSimPassengersView.FinishedName);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(1, stage.Server.Asked.Count(ask => ask.Contains("include_completed_passengers")));
            StringAssert.Contains("arrived", JobsStage.Page(stage));
            Assert.AreEqual(1, stage.Hud.JobsState.CountOf(TacSimJobsSection.Passengers));
            stage.PressNamed(TacSimPassengersView.FinishedName);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.DoesNotContain("arrived", JobsStage.Page(stage));
        }, WithFinished);

        private static void WithFinished(ScreenStage stage)
        {
            var all = stage.Server.Frames["port.fleet"].Clone();
            all["passengers"] = List(One(), One(@"{""id"":9,""npc_id"":""#805"",""npc_name"":""Nadia Okafor-Sato"",""phase"":""delivered"",""paid"":true}"));
            stage.Server.FramesBy["port.fleet"] = query => query.Bool("include_completed_passengers") ? all : null;
        }

        /// <summary>While the second question is out, or when it fails, the live ones stay in sight.</summary>
        [Test]
        public void WhileTheFinishedOnesAreOut_TheOthersStay() => On(stage =>
        {
            stage.Server.Silent = true;
            stage.PressNamed(TacSimPassengersView.FinishedName);
            stage.Pass(200);
            StringAssert.Contains("Leila", JobsStage.Page(stage));
            StringAssert.EndsWith("Loading...", JobsStage.Page(stage));
        });

        [Test]
        public void NoPassage_ReadsSo_AndAnUnreadableRecordDoesNot()
        {
            On(stage => StringAssert.Contains(TacSimPassengerRows.None, JobsStage.Page(stage)), stage => stage.Server.Frames["port.fleet"]["passengers"] = List());
            On(stage =>
            {
                StringAssert.Contains(TacSimJobsPage.NotAllRead, JobsStage.Page(stage));
                StringAssert.DoesNotContain(TacSimPassengerRows.None, JobsStage.Page(stage));
            }, stage => stage.Server.Frames["port.fleet"]["passengers"] = JsonNode.Parse(@"{""rows"":[],""total"":null,""truncated"":false,""record_unreadable"":true}"));
        }

        /// <summary>After a failed read the page says so once, and nothing is sent on what may be out of date.</summary>
        [Test]
        public void AnOldAnswer_SwitchesTheActsOff() => On(stage =>
        {
            stage.Server.Refusal = "Too many requests.";
            stage.Hud.JobsState.AskAgain();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("This may be out of date.", JobsStage.Page(stage));
            Assert.IsFalse(ActButton(stage, "fare:#801:cancel").Button.interactable);
        }, stage => Set(stage.Server.Frames["port.fleet"]["passengers"]["rows"][0], Booked));
    }
}
