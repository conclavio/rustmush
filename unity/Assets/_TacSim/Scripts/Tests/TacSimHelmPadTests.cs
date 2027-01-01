using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>The panel of the helm on a landing pad: the rigs, the next step of the quest by the one rule for it, and the way home.</summary>
    [TestFixture]
    internal sealed class TacSimHelmPadTests
    {
        private const string Undock = TacSimDepartureActs.UndockId, Lock = "You are on the pad at Ahuna Flank. The crew stays aboard. Work the rig from the vehicle bay.";

        private static HelmBerthRig OnThePad(params (int, string)[] rigs)
        {
            var rig = new HelmBerthRig("settled", "ahuna", "Ahuna Flank");
            rig.Frame["destinations"] = JsonNode.Parse(@"[{""venue"":""ceres"",""port"":""ceres_port"",""port_name"":""Ceres Freeport"",""is_site"":false,""about"":null,""via_options"":[]}]");
            rig.Passage["to"] = JsonNode.Parse(@"{""venue"":""ceres"",""port"":""ceres_port"",""port_name"":""Ceres Freeport""}");
            rig.Rigs(rigs);
            return rig;
        }

        private static JsonNode Mines(int recorded) => QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, recorded);

        private static string Row(int slot, string cell, string charge, string hopper, string doing = "null") =>
            $@"{{""slot"":{slot},""cell"":{cell},""charge_pct"":{charge}{hopper},""doing"":{doing},""run"":null,""plan"":null,""queued"":null}}";
        private static string Hopper(int kg) => $@",""hopper_kg"":{kg},""hopper_capacity_kg"":12000";

        // ---- The rigs -----------------------------------------------------------------------------------------------------

        [Test]
        public void ARigThatRests_SaysWhatWasTold_AndNoMore()
        {
            using var rig = OnThePad((1, "out"), (2, "bay"));
            Assert.AreEqual(TacSimHelmBoard.Pad, rig.Hud.HelmState.Board);
            StringAssert.StartsWith($"On the pad\nSettled on the pad at Ahuna Flank\n{Lock}\nRig 1: out.\nRig 2: in the bay.\n", rig.Says);

            rig.Map(1_000, Row(1, "[146,178]", "95", Hopper(0)), Row(2, "null", "71", Hopper(12_000)));
            rig.Hud.FollowHelm();
            StringAssert.Contains("Rig 1: out at (146, 178), charge 95%, hopper empty.\nRig 2: in the bay, charge 71%, hopper 12 of 12 t.\n", rig.Says);

            rig.Map(1_001, Row(1, "[146,178]", "null", Hopper(400)), Row(2, "null", "0", string.Empty));
            rig.Hud.FollowHelm();
            StringAssert.Contains("Rig 1: out at (146, 178), charge unknown, hopper 0.4 of 12 t.\nRig 2: in the bay, charge 0%.\n", rig.Says);

            // It has driven on since. The status has its new place and not its charge.
            rig.Map(1_002, Row(1, "[146,178]", "95", Hopper(0)));
            rig.Status(1, "out", more: @",""pose"":{""x_cm"":150999,""y_cm"":178000,""heading_mdeg"":0}");
            rig.Hud.FollowHelm();
            StringAssert.Contains("Rig 1: out at (150, 178), charge 95%, hopper empty.", rig.Says);

            // At the next site nothing of this map holds.
            rig.Trade.Rigs.ForgetSite();
            rig.Hud.FollowHelm();
            StringAssert.Contains("Rig 1: out.\nRig 2: in the bay.\n", rig.Says);
        }

        [Test]
        public void WithoutARig_AndWhileNobodyHasSaid()
        {
            using var rig = OnThePad();
            StringAssert.Contains($"Ahuna Flank\nYou are on the pad at Ahuna Flank. The crew stays aboard.\n{TacSimPadRule.NoRigLine}", rig.Says);
            StringAssert.DoesNotContain("Work the rig", rig.Says, "there is none to work");
            rig.Hud.QuestJournal.ObserveRoomRigs(null, "#200");
            rig.Draw();
            StringAssert.DoesNotContain("rig aboard", rig.Says);
            StringAssert.DoesNotContain("Rig 1", rig.Says);
        }

        [Test]
        public void ARigAtWork_HasItsRowAndItsTime_AndThereIsNothingToPress()
        {
            using var rig = OnThePad((1, "out"), (2, "bay"));
            rig.Quests(Mines(2));
            rig.Map(1_000, Row(1, "[1,2]", "95", Hopper(0), @"{""kind"":""mine"",""started_ic"":1000,""due_ic"":3400,""k"":1,""cycles"":4,""ore"":""ice ore""}"), Row(2, "null", "71", Hopper(0)));
            rig.Hud.FollowHelm();
            StringAssert.Contains("Settled on the pad at Ahuna Flank\nRig 1: Mining ice ore, cycle 1 of 4 1:40 left\nRig 2: in the bay, charge 71%, hopper empty.\nShow the rig\nDepart\n", rig.Says);
            StringAssert.DoesNotContain(Lock, rig.Says);
            Assert.AreEqual(0, rig.QuestMarks);
            float Done() => rig.Panel.GetComponentsInChildren<RectTransform>().Where(one => one.name == TacSimKitWork.DoneName && one.gameObject.activeInHierarchy).Select(one => one.sizeDelta.x).DefaultIfEmpty(0f).Single();
            float before = Done();
            Time.unscaledTime += 30f;
            rig.Hud.FollowHelm();
            StringAssert.Contains("1:10 left", rig.Says);
            float after = Done();
            Assert.Greater(after, before);
            // The server finds that it takes longer. The line does not go back.
            rig.Map(1_100, Row(1, "[1,2]", "95", Hopper(0), @"{""kind"":""mine"",""started_ic"":1000,""due_ic"":9400,""k"":1,""cycles"":4,""ore"":""ice ore""}"));
            rig.Hud.FollowHelm();
            Assert.GreaterOrEqual(Done(), after);
            Time.unscaledTime += 400f;
            rig.Hud.FollowHelm();
            StringAssert.Contains("cycle 1 of 4 finishing", rig.Says);
        }

        /// <summary>Who only wants to look gets to the view of the ground without an order. With every rig in, or none told of, there is nothing to see.</summary>
        [Test]
        public void ShowTheRig_IsThereWhileARigIsOut()
        {
            using var rig = OnThePad((1, "out"), (2, "bay"));
            rig.Map(1_000, Row(1, "[146,178]", "95", Hopper(0)), Row(2, "null", "71", Hopper(0)));
            rig.Hud.FollowHelm();
            Assert.AreEqual("Show the rig", rig.Act(TacSimHelmPad.ShowRigId).Label);
            rig.Map(1_001, Row(1, "null", "95", Hopper(0)), Row(2, "null", "71", Hopper(0)));
            rig.Hud.FollowHelm();
            StringAssert.DoesNotContain("Show the rig", rig.Says);
        }

        // ---- The step -------------------------------------------------------------------------------------------------------

        /// <summary>The words and the orders are those of the rule, whatever it answers.</summary>
        [TestCase(0, "bay", null, "Launch and scan", "+tv/1 scan go")]
        [TestCase(0, "out", null, "Scan site", "+tv/1 scan go")]
        [TestCase(1, "out", "C-N lean 40,C-NW rich 320", "Drive to Carbon", "+tv/1 drive C-NW go")]
        [TestCase(1, "out", "C-NW rich 40", "Sound pockets", "+tv/1 sound go")]
        [TestCase(1, "out", "C-NW barren 0", "Drive on and scan", "+tv/1 drive ne 300 go")]
        [TestCase(2, "out", "C117 lean 20", "Drive to C117", "+tv/1 drive C117 go")]
        [TestCase(2, "out", "C117 lean 10", "Mine Carbon", "+tv/1 mine carbon 1 go")]
        [TestCase(2, "out", "C117 barren 0", "Drive on and sound", "+tv/1 drive ne 300 go")]
        [TestCase(3, "out", null, "Recover rig", "+tv/1 recover go")]
        public void TheStepIsThatOfTheRule_AndGoesOutOnce(int recorded, string state, string map, string label, string command)
        {
            using var rig = OnThePad((1, state));
            rig.Quests(Mines(recorded));
            if (map != null) ReadsTheGround(rig, map);
            Assert.IsTrue(rig.Hud.QuestJournal.TryGetPadStep(out var does, out _));
            string id = $"helm:{does.Step}";
            Assert.AreEqual((label, TacSimKitKind.Quest, 1), (rig.Act(id).Label, rig.Act(id).Kind, rig.QuestMarks), rig.Says);
            Assert.GreaterOrEqual(rig.Act(id).Root.sizeDelta.x, 220f);
            // Of two ways to bring it in only the one of the quest stands there.
            Assert.IsNull(rig.Act(TacSimHelmPad.RecoverId(1)));
            rig.Press(id);
            CollectionAssert.AreEqual(new[] { command }, rig.Sent);
            Assert.AreEqual("Sent", rig.Act(id).Says);
        }

        private static void ReadsTheGround(HelmBerthRig rig, string map)
        {
            rig.Game.SurfaceStage.SetQuestMiningTarget("carbon_ore", "carbon");
            string rows = string.Join(",", map.Split(',').Select(reading => reading.Split(' ')).Select(word => $@"{{""target"":""{word[0]}"",""grade"":""{word[1]}"",""grade_low"":""{word[1]}"",""family"":""carbon"",""m"":{word[2]},""cell"":[100,100]}}"));
            rig.Game.SurfaceStage.TakeQuestReadings(JsonNode.Parse($@"{{""you"":null,""site"":{{""view"":""drive"",""addressed"":1,""family_word"":""carbon"",""readings"":[{rows}]}}}}"));
            rig.Draw();
        }

        /// <summary>A quest that only scans and sounds had no step at the older helm.</summary>
        [Test]
        public void AQuestThatOnlyScans_HasItsStepToo()
        {
            using var rig = OnThePad((1, "bay"));
            var scans = QuestFrames.All.Select(quest => QuestFrames.InHand(quest.Pack, quest.Entry, 0)).First(quest =>
                quest["checkpoints"].AsArray().All(step => step["objective"].Str("kind") != "surface_mine") && quest["checkpoints"][0]["objective"].Str("kind") == "survey");
            rig.Quests(scans);
            Assert.IsFalse(rig.Hud.QuestJournal.TryGetPadAct(out _));
            StringAssert.Contains("Launch and scan\nDepart\n", rig.Says);
        }

        [Test]
        public void TheWayHome_IsPickedAndNotSent_AndANewClientHasItAgain()
        {
            using var rig = OnThePad((1, "bay"));
            (rig.Cargo, rig.Items) = (1, @"{""good"":""carbon_ore"",""label"":""carbon ore"",""unit"":""t"",""qty"":1,""movable_qty"":1,""unit_mass_kg"":1000}");
            rig.Sit();
            rig.Quests(Mines(3));
            const string home = "helm:FlyHome";
            Assert.AreEqual(("Fly home", 1, TacSimKitState.Off), (rig.Act(home).Label, rig.QuestMarks, rig.Act(Undock).State));
            rig.Press(home);
            CollectionAssert.IsEmpty(rig.Sent);
            Assert.AreEqual(("ceres", 1), (rig.Trade.PickedTrip, rig.QuestMarks));
            Assert.IsNull(rig.Act(home));
            StringAssert.Contains("Next trip\nCeres Freeport\n", rig.Says);
            StringAssert.Contains("Fuel 80 t, needs 36 t. Provisions 60 crew-days, needs 4.\nDepart for Ceres Freeport", rig.Says);
            HelmBerthRig.Moment();
            rig.Press(Undock);
            rig.Press(Undock);
            CollectionAssert.AreEqual(new[] { "+ship/undock ceres" }, rig.Sent);
            rig.Hud.PickTripTo(null);
            rig.Hud.FollowHelm();
            Assert.AreEqual("Fly home", rig.Act(home).Label);
        }

        [Test]
        public void WithoutARig_TheWayHomeIsForOne()
        {
            using var rig = OnThePad();
            rig.Quests(Mines(0));
            StringAssert.Contains($"{TacSimPadRule.NoRigLine}\nFly home for a rig\nDepart\n", rig.Says);
            Assert.AreEqual(1, rig.Says.Split(new[] { TacSimPadRule.NoRigLine }, System.StringSplitOptions.None).Length - 1, "once");
        }

        /// <summary>No quest asks for it, and the ship lifts only with every rig in its bay.</summary>
        [Test]
        public void ARigOutside_ComesInByAnOrdinaryButton_AndTheServersLinesStandWhole()
        {
            const string first = "Rig 2 is out on Ahuna Flank; the Salt Moth lifts only with every rig in her bay: +tv/2 recover brings it in.", second = "The ship is 2 t over its rated mass.";
            using var rig = OnThePad((1, "bay"), (2, "out"));
            rig.Blocked($"{first}\n{second}");
            rig.Hud.PickTripTo("ceres");
            rig.Draw();
            Assert.AreEqual(("Recover rig 2", TacSimKitKind.Normal, 0), (rig.Act(TacSimHelmPad.RecoverId(2)).Label, rig.Act(TacSimHelmPad.RecoverId(2)).Kind, rig.QuestMarks));
            StringAssert.EndsWith($"Recover rig 2\nDepart for Ceres Freeport\n{first}\n{second}", rig.Says);
            rig.Press(TacSimHelmPad.RecoverId(2));
            CollectionAssert.AreEqual(new[] { "+tv/2 recover go" }, rig.Sent);
            Assert.AreEqual("Sent", rig.Act(TacSimHelmPad.RecoverId(2)).Says);
            rig.KeepsTheRules(first, second);
        }

        /// <summary>A rig that is at work has its row. A button that is off would say the same once more.</summary>
        [Test]
        public void ARigOutsideThatWorks_HasNoButton()
        {
            using var rig = OnThePad((1, "out"));
            Assert.IsNotNull(rig.Act(TacSimHelmPad.RecoverId(1)));
            rig.Status(1, "out", @"{""kind"":""drive"",""started_ic"":1000,""due_ic"":3400}");
            rig.Hud.FollowHelm();
            Assert.IsNull(rig.Act(TacSimHelmPad.RecoverId(1)));
        }

        /// <summary>The first one works for the quest, and the ship cannot lift without the second one either.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void OfTwoRigsOutside_TheIdleOneHasTheButton(bool isPicked)
        {
            using var rig = OnThePad((1, "out"), (2, "out"));
            rig.Quests(Mines(2));
            if (isPicked) rig.Hud.PickTripTo("ceres");
            rig.Status(1, "out", @"{""kind"":""drive"",""started_ic"":1000,""due_ic"":3400}");
            rig.Draw();
            Assert.IsNull(rig.Act(TacSimHelmPad.RecoverId(1)));
            Assert.AreEqual("Recover rig 2", rig.Act(TacSimHelmPad.RecoverId(2)).Label);
            rig.Press(TacSimHelmPad.RecoverId(2));
            CollectionAssert.AreEqual(new[] { "+tv/2 recover go" }, rig.Sent);
            rig.Status(2, "out", @"{""kind"":""drive"",""started_ic"":1000,""due_ic"":3400}");
            rig.Draw();
            Assert.IsNull(rig.Act(TacSimHelmPad.RecoverId(2)), "both are at work now");
        }

        /// <summary>The second one is not taken for sent, and it does not take a press that was meant for the first.</summary>
        [Test]
        public void OfTwoIdleRigs_EachIsBroughtInByItsOwnPress()
        {
            using var rig = OnThePad((1, "out"), (2, "out"));
            rig.Press(TacSimHelmPad.RecoverId(1));
            rig.Status(1, "out", @"{""kind"":""drive"",""started_ic"":1000,""due_ic"":3400}");
            rig.Hud.FollowHelm();
            Assert.AreEqual("Recover rig 2", rig.Act(TacSimHelmPad.RecoverId(2)).Says);
            rig.Act(TacSimHelmPad.RecoverId(2)).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+tv/1 recover go" }, rig.Sent, "the hand was still on the first one");
            rig.Press(TacSimHelmPad.RecoverId(2));
            CollectionAssert.AreEqual(new[] { "+tv/1 recover go", "+tv/2 recover go" }, rig.Sent);
        }
    }
}
