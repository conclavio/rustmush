using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The posture of the ship and the captives as a section of the works, in a whole client beside the recorded server. On the page of the dossier the two cards are tested in <see cref="TacSimShipPageTests"/>.</summary>
    [TestFixture]
    internal sealed class TacSimPostureViewTests
    {
        private static void With(Action<ScreenStage> check, Action<ScreenStage> before = null)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "posture", Before = before });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.OpenWorks(TacSimWorksSection.Posture);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            TacSimOperationsViewTests.Wait();
            check(stage);
        }

        private static JsonNode Ship(ScreenStage stage) => stage.Server.Frames["port.fleet"]["hulls"]["rows"][0];
        private static string Words(ScreenStage stage) => stage.Hud.PosturePage.Words;
        private static Button Segment(ScreenStage stage, string posture) => stage.Hud.Works.Body.GetComponentsInChildren<Button>().Single(button => button.name == $"{TacSimPostureCard.SegmentsName}_{posture}");
        private static void Shuts(ScreenStage stage, string why)
        {
            Ship(stage)["may_set_posture"] = JsonNode.FromBool(false);
            Ship(stage)["set_posture_blocked_text"] = JsonNode.FromString(why);
        }

        [Test]
        public void AnOrderGoesOutOnOnePress_AndOnce() => With(stage =>
        {
            StringAssert.Contains($"Posture of the {Ship(stage).Str("hull_name")}", Words(stage));
            StringAssert.Contains("While the crew has no link, a mind flies the ship on Guard.", Words(stage));
            Segment(stage, "guard").onClick.Invoke();
            CollectionAssert.IsEmpty(stage.Server.Commands, "it is in force");
            Segment(stage, "hold").onClick.Invoke();
            StringAssert.Contains("Sent. The ship has not answered yet.", Words(stage));
            Assert.IsFalse(Segment(stage, "return").interactable);
            stage.Pass(50);
            CollectionAssert.AreEqual(new[] { "+ship/posture hold" }, stage.Server.Commands);
            stage.Pass(ScreenStage.SettleMs);
            TacSimOperationsViewTests.Wait();
            Segment(stage, "return").onClick.Invoke();
            stage.Pass(50);
            CollectionAssert.AreEqual(new[] { "+ship/posture hold", "+ship/posture return" }, stage.Server.Commands);
        }, stage => Ship(stage)["posture"] = JsonNode.FromString("guard"));

        [Test]
        public void WhileNothingCanBeOrdered_TheServerSaysWhy_AndTheOneInForceStaysMarked() => With(stage =>
        {
            StringAssert.Contains("Set the ship's from aboard.", Words(stage));
            Assert.IsFalse(Segment(stage, "hold").interactable);
            Segment(stage, "hold").onClick.Invoke();
            CollectionAssert.IsEmpty(stage.Server.Commands);
        }, stage => Shuts(stage, "Set the ship's from aboard."));

        [TestCase("null", "The posture is not told to you.")]
        [TestCase(null, "The posture is unknown.")]
        public void APostureThatNobodyTold_IsNotGuessed(string posture, string says) => With(stage => StringAssert.Contains(says, Words(stage)), stage =>
        {
            if (posture == null) Ship(stage).AsObject().Remove("posture");
            else Ship(stage)["posture"] = JsonNode.Null;
        });

        [Test]
        public void WithoutAShip_TheServersWordsStand() => With(stage =>
        {
            StringAssert.Contains("You have no ship here.", Words(stage));
            Assert.IsFalse(stage.Hud.Works.Body.GetComponentsInChildren<Button>().Any(button => button.name.StartsWith(TacSimPostureCard.SegmentsName)));
        }, stage =>
        {
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = JsonNode.Null;
            stage.Server.Frames["port.fleet"]["no_ship_text"] = JsonNode.FromString("You have no ship here.");
        });

        // ---- Captives ---------------------------------------------------------------------------------------------------

        private static void Holds(ScreenStage stage) => stage.Take("port.fleet", "port_fleet_captives.json", "captives");

        [Test]
        public void WhoHoldsNobody_ReadsThat() => With(stage => StringAssert.Contains("You hold nobody aboard.", Words(stage)));

        [Test]
        public void EachCaptiveHasARow_AndTheEndOfTheSentenceIsWhereTheyAreLeft() => With(stage =>
        {
            var table = stage.Hud.PosturePage.List.Table;
            // A head for each of the two ships, and by name in each.
            CollectionAssert.AreEqual(new[] { "Passenger Moth", "Ash", "Cedar", "Red Moth", "Birch", "Yara" }, table.Shown.Select(row => row.Split('|')[0].Trim()));
            StringAssert.StartsWith("Ash | fit · held aboard the Passenger Moth for ", table.Shown[1]);
            StringAssert.Contains("Yara has no way off this ground; hand them over at a port.", table.Shown[5]);
            Assert.AreEqual(TacSimKitState.Off, table.ButtonOf("release:#898").State);
            stage.PressAct("release:#893");
            CollectionAssert.IsEmpty(stage.Server.Commands);
            StringAssert.Contains("Press again to send: releases Birch, who stays aboard the Red Moth as a passenger.", Words(stage));
            StringAssert.Contains("Confirm release", Words(stage));
            TacSimOperationsViewTests.Wait();
            stage.PressAct("release:#893");
            stage.Pass(50);
            CollectionAssert.AreEqual(new[] { "+ship/release #893" }, stage.Server.Commands);
        }, Holds);

        [Test]
        public void NobodyIsReleasedWithoutKnowingWhereTo()
        {
            var row = RecordedPortServer.Sample("port_fleet_captives.json")["captives"]["rows"][0].Clone();
            TacSimAct Act() => TacSimHeldCard.RowOf(row, null, 0).Acts[0];
            Assert.AreEqual(("+ship/release #892", "releases Ash to the arrivals of Stickney Yards.", TacSimKitKind.Destructive), (Act().Command, Act().Names, Act().Kind));
            StringAssert.EndsWith("for an unknown time", TacSimHeldCard.RowOf(row, null, 0).Cells[0].Second);
            long since = row.Long("since_ic");
            StringAssert.EndsWith("for 5 min (2.0 game hours)", TacSimHeldCard.RowOf(row, since, 7_200).Cells[0].Second);
            row["released_to"] = JsonNode.Null;
            Assert.AreEqual((false, "The server did not say where it leaves them."), (Act().IsOn, Act().Reason));
            row.AsObject().Remove("person_id");
            Assert.AreEqual((false, "The server did not say which one it is."), (Act().IsOn, Act().Reason));
        }

        // Where a captive is set down goes by where the ship lies, and only the hint of `hulls` tells of that.
        [Test]
        public void TheCaptivesAreAskedForAgain_WhenTheShipHasChanged_AndNotWhileTheSectionIsClosed() => With(stage =>
        {
            stage.Hud.Works.Follow();
            stage.Server.Asked.Clear();
            stage.Server.Change("port.fleet/hulls");
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Follow();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(1, stage.Server.Asked.Count(asked => asked.Contains(@"""captives""")));
            stage.Hud.OpenWorks(TacSimWorksSection.Refining);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Asked.Clear();
            stage.Server.Change("port.fleet/hulls", "port.fleet/captives");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Asked.Where(asked => asked.Contains(@"""captives""")));
        }, Holds);

        [Test]
        public void NoWordOfThisDeskIsHer() => With(stage => Assert.IsFalse(Regex.IsMatch(Words(stage), @"\b(her|she|his|he|IC)\b"), Words(stage)), Holds);
    }
}
