#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The form of a plan: ticks in the order to work, whole blocks, one ore, and the one line that it files.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimRigPlanForm PlanForm => (TacSimRigPlanForm)NewGround.PartOf(TacSimGroundPlace.Plan);
        private string FileLine => PlanForm.File.Command;

        private static JsonNode Many(int slot = 1, string family = "metals")
        {
            var frame = slot == 2 ? PickedRigTwo() : TacSimGroundFrames.Site("rest");
            ScreenPictures.ManyReadings(frame["site"]);
            frame["site"]["family_word"] = JsonNode.FromString(family);
            return frame;
        }

        private void OpensThePlan(JsonNode frame = null)
        {
            TheCards(frame ?? Many());
            PressCard(TacSimGroundState.PlanAct);
            Assert.IsTrue(NewGround.Plans);
        }

        private void TicksOf(params string[] targets)
        {
            foreach (string target in targets)
            {
                var button = PlanForm.BlockOf(target) ?? PlanForm.Table.OpenOf(target);
                Assert.IsTrue(button != null && button.interactable, $"{target} cannot be ticked in\n{PlanForm.Words}");
                button.onClick.Invoke();
                Frame();
            }
        }

        private string RowOf(string target) => PlanForm.Table.Shown.Single(row => row.Contains(target));

        private void FilesThePlan()
        {
            ScreenStage.AMoment();
            PlanForm.FileButton.Button.onClick.Invoke();
            Frame();
        }

        private void Refuses(string words)
        {
            _server.Deliver("sys", $@"[{{ ""text"": ""{words}"", ""tag"": ""error"" }}]");
            _server.Client.PumpMainThread();
            Frame();
        }

        [Test]
        public void TheForm_OpensWithoutATick_AndSendsThemInTheOrderOfTheTicks()
        {
            OpensThePlan();
            StringAssert.Contains("Plan for rig 1 · tick in the order to work", PlanForm.Words);
            StringAssert.Contains("0 of 16 ticked", PlanForm.Words);
            Assert.IsFalse(PlanForm.Table.Shown.Any(row => row.Contains("[x]")));
            StringAssert.Contains(TacSimRigPlan.TickFirst, PlanForm.Words);
            CollectionAssert.IsEmpty(_sent);
            // Far before near, and lean before rich.
            TicksOf("J52", "K34", "C");
            StringAssert.Contains("1st", RowOf("J52"));
            StringAssert.Contains("2nd", RowOf("K34"));
            StringAssert.Contains("C 3rd", PlanForm.Words);
            Assert.AreEqual("+tv/1 plan J52,K34,C family=metals go", FileLine);
            TicksOf("J52");
            StringAssert.Contains("1st", RowOf("K34"), "the others move up");
            FilesThePlan();
            CollectionAssert.AreEqual(new[] { "+tv/1 plan K34,C family=metals go" }, _sent, "one press");
        }

        /// <summary>A field cannot be ticked, nor what is worked out. The rows stand nearest first, whatever they read.</summary>
        [Test]
        public void TheRows_StandNearestFirst_AndFieldsHaveNoTick()
        {
            OpensThePlan();
            var keys = PlanForm.Table.Standing.Select(row => row.Key).ToArray();
            CollectionAssert.AreEqual(new[] { "M165", "K34", "K50", "J45", "K67", "J52", "J61", "K12", "J70", "fields", "K-NW", "K-SW", "K-W" }, keys);
            Assert.IsNull(PlanForm.Table.OpenOf("K-NW"));
            Assert.IsNull(PlanForm.Table.OpenOf("J70"));
            StringAssert.Contains("worked out", RowOf("J70"));
            StringAssert.DoesNotContain("[", RowOf("K-NW"));
            Assert.AreEqual(1, PlanForm.Words.Split("Sound it first, or take its block.").Length - 1, "once");
        }

        [Test]
        public void ABlock_ShutsOutItsOwnPockets()
        {
            OpensThePlan();
            TicksOf("K34", "J45", "K67", "K");
            Assert.AreEqual("+tv/1 plan J45,K family=metals go", FileLine);
            Assert.IsNull(PlanForm.Table.OpenOf("K34"));
            StringAssert.Contains("in block K", RowOf("K34"));
            TicksOf("K");
            Assert.IsNotNull(PlanForm.Table.OpenOf("K34"));
            Assert.AreEqual("+tv/1 plan J45 family=metals go", FileLine, "and do not come back by themselves");
        }

        [Test]
        public void AtSixteen_TheRestIsOff()
        {
            OpensThePlan();
            TicksOf("M165", "K34", "K50", "J45", "K67", "J52", "J61", "K12", "A", "B", "C", "D", "E", "F", "G");
            StringAssert.DoesNotContain(TacSimRigPlan.AtMost, PlanForm.Words);
            TicksOf("H");
            StringAssert.Contains(TacSimRigPlan.AtMost, PlanForm.Words);
            StringAssert.Contains("16 of 16 ticked", PlanForm.Words);
            Assert.IsFalse(PlanForm.BlockOf("J").interactable);
            Assert.IsNotNull(PlanForm.Table.OpenOf("K12"), "a tick can go");
            StringAssert.Contains("16th", PlanForm.Words);
            TicksOf("K12");
            StringAssert.DoesNotContain(TacSimRigPlan.AtMost, PlanForm.Words);
            TicksOf("J");
            StringAssert.StartsWith("+tv/1 plan M165,K34,K50,K67,A,B,C,D,E,F,G,H,J family=metals go", FileLine);
            CollectionAssert.AreEqual(new[] { "1st", "2nd", "3rd", "4th", "11th", "12th", "13th", "21st", "22nd" }, new[] { 1, 2, 3, 4, 11, 12, 13, 21, 22 }.Select(TacSimRigPlan.Ordinal));
        }

        /// <summary>There is one ore for the whole plan, and it is that of the open tab. What it does not show goes out of the plan, and a line says so.</summary>
        [Test]
        public void AnotherOre_TakesTheTicksAwayThatItDoesNotShow()
        {
            OpensThePlan();
            TicksOf("J45", "K34", "K67", "C");
            _coord.ExecutePlayerCommand("surface:family:carbon");
            Frame();
            Assert.IsNull(FileLine, "the rows are still those of the ore before");
            Assert.IsNull(PlanForm.Table.OpenOf("J45"));
            var carbon = Many(family: "carbon");
            foreach (string gone in new[] { "J45", "K67" }) carbon["site"]["readings"].AsArray().Remove(carbon["site"]["readings"].AsArray().Single(row => row.Str("target") == gone));
            Maps2(carbon);
            StringAssert.Contains("2 pockets without carbon ore are out of the plan.", PlanForm.Words);
            StringAssert.Contains("of carbon ore", PlanForm.Words);
            Assert.AreEqual("+tv/1 plan K34,C family=carbon go", FileLine);
            TicksOf("K12");
            StringAssert.DoesNotContain("out of the plan", PlanForm.Words);
        }

        /// <summary>The player has turned back to the first ore, and the answer for the other one comes late. It takes nothing away.</summary>
        [Test]
        public void ALateAnswerForAnotherOre_TakesNoTick()
        {
            OpensThePlan();
            TicksOf("J45");
            _coord.ExecutePlayerCommand("surface:family:carbon");
            _coord.ExecutePlayerCommand("surface:family:metals");
            var late = Many(family: "carbon");
            late["site"]["readings"] = JsonNode.Parse("[]");
            var plan = new TacSimRigPlan();
            plan.See(1, NewGround.Site, false);
            plan.Toggle("J45");
            plan.See(1, TacSimSiteView.Read(late), isOfAnotherPick: true);
            CollectionAssert.AreEqual(new[] { "J45" }, plan.Ticks);
            Maps2(late);
            Maps2(Many());
            Assert.AreEqual("+tv/1 plan J45 family=metals go", FileLine);
        }

        [Test]
        public void AReadingThatLeavesTheList_KeepsItsTick()
        {
            OpensThePlan();
            TicksOf("J45", "K67");
            var less = Many();
            less["site"]["readings"].AsArray().Remove(less["site"]["readings"].AsArray().Single(row => row.Str("target") == "J45"));
            Maps2(less);
            StringAssert.Contains("no longer in the list", RowOf("J45"));
            Assert.AreEqual("+tv/1 plan J45,K67 family=metals go", FileLine);
            TicksOf("J45");
            Assert.AreEqual("+tv/1 plan K67 family=metals go", FileLine);
        }

        /// <summary>The server's sentence stands whole in the form, and the ticks stay. It goes with the ticks that it was about.</summary>
        [TestCase("A plan names at most 16 pockets and blocks.")]
        [TestCase("J45 is named twice.")]
        [TestCase("J45 reads barren in metals; strike it from the list.")]
        [TestCase("J45: That block is under claim.")]
        [TestCase("J45: a full charge cannot work it and bring rig 1 home.")]
        [TestCase("That list makes more than 64 steps; name fewer blocks.")]
        [TestCase("The Salt Moth's hold has no unreserved room for another cycle; a plan would only park.")]
        [TestCase("That list has nothing left to mine in metals: no pocket you read there is fair or better and unworked, and nothing is left to sound; a plan would end at once.")]
        [TestCase("That list needs at least 300 IC h; a plan works at most 288.")]
        [TestCase("Rig 1 is already working plan 2: +tv/1 plan show reads it; +tv/1 plan clear ends it.")]
        [TestCase("Rig 1's lease from Occator has ended; it mines nothing until it goes back to the counter in Ceres. +tv/1 recover brings it home.")]
        public void ARefusal_StandsWhole_AndTheTicksStay(string words)
        {
            OpensThePlan();
            TicksOf("J45", "K67");
            FilesThePlan();
            Refuses(words);
            StringAssert.Contains(words, PlanForm.Words);
            Assert.IsTrue(NewGround.Plans && PlanForm.FileButton.Button.interactable, "it can be filed again at once");
            Assert.AreEqual("+tv/1 plan J45,K67 family=metals go", FileLine);
            TicksOf("J45");
            StringAssert.DoesNotContain(words, string.Join("\n", PlanForm.Words.Split('\n').Except(new[] { TacSimRigPlan.AtMost })));
        }

        /// <summary>The form closes when the rig works another plan than at the press. An old one that has ended is none.</summary>
        [Test]
        public void TheForm_ClosesWhenThePlanWorks()
        {
            var old = Many();
            old.Rig()["plan"] = JsonNode.Parse(EndedPlanOne);
            OpensThePlan(old);
            TicksOf("J45");
            FilesThePlan();
            Maps2(old);
            Assert.IsTrue(NewGround.Plans, "the map still has the plan before");
            var live = Many();
            live.Rig()["plan"] = JsonNode.Parse(PlanNow(2, "live"));
            Maps2(live);
            Assert.IsFalse(NewGround.Plans);
            Maps2(old);
            PressCard(TacSimGroundState.PlanAct);
            StringAssert.Contains("0 of 16 ticked", PlanForm.Words, "its ticks are done with");
        }

        /// <summary>Closed by hand it keeps its ticks. Another rig begins anew, and its plan starts in the bay too.</summary>
        [Test]
        public void TheTicks_AreOfOneRig()
        {
            OpensThePlan();
            TicksOf("J45");
            PlanForm.CloseButton.Button.onClick.Invoke();
            Frame();
            Assert.IsFalse(NewGround.Plans);
            PressCard(TacSimGroundState.PlanAct);
            StringAssert.Contains("1 of 16 ticked", PlanForm.Words);
            Stage.SelectRigSlot(2);
            Maps2(Many(2));
            StringAssert.Contains("Plan for rig 2", PlanForm.Words);
            StringAssert.Contains("0 of 16 ticked", PlanForm.Words);
            TicksOf("K67", "J45", "C");
            Assert.AreEqual("+tv/2 plan K67,J45,C family=metals go", FileLine);
            _coord.ResetSessionState();
            _coord.Hud.ResetSessionState();
            Assert.IsFalse(NewGround.Plans);
        }

        /// <summary>What a plan does stands in the form, with the hours at the rate that the server told. At the trial site it says what a plan loses there.</summary>
        [Test]
        public void WhatAPlanDoes_StandsInTheForm()
        {
            OpensThePlan();
            StringAssert.Contains("stops after 12 h (288 game hours) at most.", PlanForm.Words);
            StringAssert.DoesNotContain("crushes", PlanForm.Words);
            Assert.AreEqual("The rig works in this order, comes home when its hopper is full, and stops after 12 h (288 game hours) at most. A plan digs plain ore. It crushes what it passes.", TacSimRigPlan.WhatItDoes(isTrial: true));
            // An older server does not say which blocks a plan takes.
            var older = Many();
            older["site"].RemoveKey("read_blocks");
            Maps2(older);
            CollectionAssert.AreEqual(new[] { "J", "K", "M" }, new TacSimRigPlan().Blocks(NewGround.Site));
        }
    }
}
#endif
