#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The menu `More` of the card of a rig: what lies in reach, the tow, and the whole plan.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private static JsonNode InReach(JsonNode frame = null)
        {
            frame ??= TacSimGroundFrames.Site("rest");
            ScreenPictures.ThingsInReach(frame["site"]);
            return frame;
        }

        private string[] MoreIds => NewGround.More.Select(one => one.Act.Id).ToArray();
        private string MoreLine(string id) => NewGround.More.Single(one => one.Act.Id == id).Act.Command;

        private void PicksMore(string id)
        {
            PressCard(TacSimGroundState.MoreAct);
            Assert.IsNotEmpty(StateCard.MenuShown);
            ScreenStage.AMoment();
            _coord.Hud.transform.GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(button => button.name == $"{TacSimRigStateCard.MenuName}_{id}").onClick.Invoke();
            Frame();
            Assert.IsEmpty(StateCard.MenuShown);
        }

        /// <summary>One entry for each crate and each of the remains in reach, with its own number. What is far or only remembered has none.</summary>
        [Test]
        public void TheMenu_HasWhatIsInReach_ByItsNumber()
        {
            TheCards(InReach());
            CollectionAssert.AreEqual(new[] { "rig:pickup:3", "rig:tow", "rig:release", "rig:load", "rig:scrap:7", "rig:scrap:9" }, MoreIds);
            CollectionAssert.AreEqual(new[] { "+tv/1 pickup 3 go", "+tv/1 tow go", "+tv/1 release go", "+tv/1 load go", "+tv/1 scrap 7 go", "+tv/1 scrap 9 go" }, MoreIds.Select(MoreLine));
            PressCard(TacSimGroundState.MoreAct);
            CollectionAssert.AreEqual(new[]
            {
                "Pick up the crate · here", "Tow the wreck · 10 m E | takes the nearest", "Release the tow", "Load into the bay", "Scrap the remains · 10 m N", "Scrap the remains · 10 m NE",
            }, StateCard.MenuShown.Split('\n'));
            Assert.IsTrue(NewGround.Leaves());
            Assert.IsEmpty(StateCard.MenuShown, "Esc closes the list first");
            PicksMore("rig:pickup:3");
            CollectionAssert.AreEqual(new[] { "+tv/1 pickup 3 go" }, _sent, "one press");
            Maps2(TacSimGroundFrames.Site("rest"));
            CollectionAssert.AreEqual(new[] { "rig:release", "rig:load" }, MoreIds, "nothing in reach");
        }

        /// <summary>A crate without a number has no entry: the server would take the first in its record.</summary>
        [Test]
        public void WithoutANumber_NothingIsPickedUpOrScrapped()
        {
            var frame = InReach();
            foreach (var thing in frame["site"]["ground"].AsArray()) thing["number"] = JsonNode.Null;
            TheCards(frame);
            CollectionAssert.AreEqual(new[] { "rig:tow", "rig:release", "rig:load" }, MoreIds);
        }

        [Test]
        public void Scrap_TakesASecondPress_ForTheRowThatWasPressed()
        {
            TheCards(InReach());
            float Foot() => StateCard.ButtonOf(TacSimGroundState.PlanAct).Root.anchoredPosition.y;
            float foot = Foot();
            PicksMore("rig:scrap:9");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: breaks up the remains 10 m NE where they lie. It cannot be taken back.", StateCard.Words);
            Assert.AreEqual(TacSimKitKind.Destructive, StateCard.ButtonOf("rig:scrap:9").Kind);
            Assert.IsNull(StateCard.ButtonOf(TacSimGroundState.MoreAct), "the button stands in the place of the menu");
            Assert.AreEqual(foot, Foot(), "no button moves");
            // The remains are gone: somebody else has broken them up.
            var gone = InReach();
            gone["site"]["ground"].AsArray().RemoveAt(3);
            Maps2(gone);
            StringAssert.DoesNotContain("Press again", StateCard.Words);
            Assert.IsNotNull(StateCard.ButtonOf(TacSimGroundState.MoreAct));
            Maps2(InReach());
            Assert.IsFalse(NewGround.Acts.IsArmed(NewGround.More.Single(one => one.Act.Id == "rig:scrap:9").Act), "nor does it wait for them to come back");
            Frame(TacSimKitDesk.HoldSeconds);
            PicksMore("rig:scrap:7");
            PressCard("rig:scrap:7");
            CollectionAssert.AreEqual(new[] { "+tv/1 scrap 7 go" }, _sent);
        }

        /// <summary>The first press lets the server look at the load, and the second sends it.</summary>
        [Test]
        public void Load_AsksTheServerFirst()
        {
            TheCards();
            PicksMore(TacSimGround.LoadId);
            CollectionAssert.AreEqual(new[] { "+tv/1 load" }, _sent);
            StringAssert.Contains("Press again to send: loads the tow into the bay. The log has what the server says of it.", StateCard.Words);
            PressCard(TacSimGround.LoadId);
            CollectionAssert.AreEqual(new[] { "+tv/1 load", "+tv/1 load go" }, _sent);
        }

        /// <summary>In the bay the menu has the plan alone, and without a plan it is not there.</summary>
        [Test]
        public void ThePlan_CanBeReadInTheBay_AndWhileItWorks()
        {
            TheCards(TacSimGroundFrames.Site("plan"));
            CollectionAssert.Contains(MoreIds, TacSimGround.ShowPlanId);
            PicksMore(TacSimGround.ShowPlanId);
            CollectionAssert.AreEqual(new[] { "+tv/1 plan show" }, _sent);
            Asks();
            PickRigTwo();
            Maps2(PickedRigTwo());
            Assert.IsNull(StateCard.ButtonOf(TacSimGroundState.MoreAct));
            var bay = PickedRigTwo();
            bay.Rig(2)["plan"] = JsonNode.Parse(EndedPlanOne);
            Maps2(bay);
            CollectionAssert.AreEqual(new[] { TacSimGround.ShowPlanId }, MoreIds);
        }

        /// <summary>What the rules of the server refuse is off in the menu, with a few words. `Release` and `Load` never are: nobody tells what is in tow.</summary>
        [Test]
        public void TheMenu_GoesByTheRulesOfTheServer()
        {
            var busy = InReach();
            busy.Rig()["doing"] = JsonNode.Parse(DoesNow("drive"));
            TheCards(busy);
            PressCard(TacSimGroundState.MoreAct);
            CollectionAssert.AreEqual(new[] { "rig:release", "rig:load" }, NewGround.More.Where(one => one.Act.IsOn).Select(one => one.Act.Id));
            StringAssert.Contains("Pick up the crate · here | Driving, 0:40", StateCard.MenuShown);
            NewGround.Leaves();
            Maps2(InReach());
            Trade.Rigs.ReadField(JsonNode.Parse(@"{ ""rows"": [{ ""port_name"": ""Ahuna Flank"", ""ordinal"": 1 }] }"), JsonNode.Parse(@"{ ""aboard_docked_port_name"": ""Ahuna Flank"" }"));
            Frame();
            PressCard(TacSimGroundState.MoreAct);
            CollectionAssert.AreEqual(new[] { "rig:release", "rig:load" }, NewGround.More.Where(one => one.Act.IsOn).Select(one => one.Act.Id));
            StringAssert.Contains("Scrap the remains · 10 m N | Field 1 is open", StateCard.MenuShown);
        }
    }
}
#endif
