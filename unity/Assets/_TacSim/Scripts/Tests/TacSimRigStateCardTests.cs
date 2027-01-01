#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The card of the picked rig: what it says in each state, which acts it has, and the plan that has ended under it.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimRigStateCard StateCard => (TacSimRigStateCard)NewGround.PartOf(TacSimGroundPlace.Card);
        private string[] CardSays => StateCard.Words.Split('\n');

        /// <summary>The ground with the real cards of this lane. The places without a part have boxes.</summary>
        private void TheCards(JsonNode frame = null, double nowIc = 7_978) => TheNewGround(frame, nowIc, all: false);

        private static JsonNode RestWith(params (string Key, string Value)[] of)
        {
            var frame = TacSimGroundFrames.Site("rest");
            foreach (var (key, value) in of) frame.Rig()[key] = JsonNode.Parse(value);
            return frame;
        }

        private const string EndedPlanOne = @"{""no"":1,""state"":""ended"",""step"":4,""steps"":4,""text"":""Plan 1 ended: hold full"",""next"":[],""deadline_ic"":1051984,""end"":""hold_full""}";
        private static string PlanNow(int no, string state) => $@"{{""no"":{no},""state"":""{state}"",""step"":1,""steps"":2,""text"":""Plan {no}: step 1 of 2, mine M165"",""next"":[""mine M165"",""mine M167""],""deadline_ic"":1051984,""end"":null}}";
        private static string DoesNow(string kind, string more = "") => $@"{{""kind"":""{kind}"",""started_ic"":7978,""due_ic"":8938{more}}}";

        private void PressCard(string id)
        {
            ScreenStage.AMoment();
            var button = StateCard.ButtonOf(id);
            Assert.IsTrue(button != null && button.Button.interactable, $"{id} is off in\n{StateCard.Words}");
            button.Button.onClick.Invoke();
            Frame();
        }

        [Test]
        public void TheCard_OfARigAtRest()
        {
            TheCards(RestWith(("hopper_kg", "5000")), 7_960);
            CollectionAssert.AreEqual(new[] { "On the ground", "At M165, fair metals", "With no order the rig comes home by itself in 1 h (1 game day), at " }, CardSays.Take(3).Select((line, i) => i == 2 ? line.Substring(0, 67) : line));
            CollectionAssert.AreEqual(new[] { "Plan", "Dump the hopper", "More" }, CardSays.Skip(3));
        }

        /// <summary>A button that is off says why, unless the line over the slots has said it already.</summary>
        [Test]
        public void AnActThatIsOff_SaysWhyOnce()
        {
            TheCards();
            CollectionAssert.AreEqual(new[] { "Plan", "Dump the hopper (off)", "More", "The hopper is empty." }, CardSays.Skip(3));
            Maps2(TacSimGroundFrames.Site("run"));
            StringAssert.Contains("Dump the hopper (off)", StateCard.Words);
            StringAssert.DoesNotContain(TacSimGroundWords.RunHolds, StateCard.Words);
            var little = TacSimGroundFrames.Site("rest");
            little["site"]["hold"] = JsonNode.Parse(@"{ ""room_t"": 2 }");
            Maps2(little);
            StringAssert.Contains("Plan (off)", StateCard.Words);
            StringAssert.Contains("has no unreserved room for another cycle; a plan would only park.", StateCard.Words);
        }

        [Test]
        public void TheCard_OfARun_AndOfAPlan()
        {
            TheCards(TacSimGroundFrames.Site("run"));
            CollectionAssert.AreEqual(new[] { "The run", "1:15 left", "Metal ore at M165 · cycle 1 of 4", "When the run is over the rig waits here. Bring it in to unload.", "Stop the run", "Plan", "Dump the hopper (off)", "More" }, CardSays);
            PressCard(TacSimGroundState.StopAct);
            CollectionAssert.AreEqual(new[] { "+tv/1 mine stop" }, _sent, "one press");
            StringAssert.Contains("Sent", StateCard.Words);
            var stopping = TacSimGroundFrames.Site("run");
            stopping.Rig()["run"]["stop"] = JsonNode.FromBool(true);
            Status(1, "out", DoesNow("mine", @", ""k"": 1, ""cycles"": 4, ""ore"": ""metal ore"""));
            Maps2(stopping);
            StringAssert.Contains("Stop the run (off)", StateCard.Words);
            Assert.AreEqual(1, CardSays.Count(line => line == "It stops after this cycle."), "the state says it, and the button not again");

            var plan = TacSimGroundFrames.Site("plan");
            Maps2(plan);
            CollectionAssert.AreEqual(new[] { "The plan works the rig", "Plan 1: step 1 of 6, mine M167" }, CardSays.Where(line => !line.StartsWith("until ") && !line.StartsWith("Until ")).Take(2));
            CollectionAssert.AreEqual(new[] { "then sound N-SW", "Clear the plan", "Stop the run (off)", "Dump the hopper (off)", "More" }, CardSays.Skip(CardSays.Length - 5));
            StringAssert.DoesNotContain(TacSimGroundWords.PlanHolds, StateCard.Words);
            plan.Rig()["plan"]["state"] = JsonNode.FromString("parking");
            Maps2(plan);
            StringAssert.DoesNotContain("then", StateCard.Words, "a plan that comes home has no next step");
            _sent.Clear();
            PressCard(TacSimGroundState.ClearAct);
            CollectionAssert.AreEqual(new[] { "+tv/1 plan clear" }, _sent, "one press");
        }

        /// <summary>A plan that has ended hides no state: the ores, the hour, the bay and a parked rig stand over it.</summary>
        [Test]
        public void AnEndedPlan_StandsUnderEachState()
        {
            TheCards(RestWith(("plan", EndedPlanOne), ("ores", @"[""metals"",""carbon""]"), ("hopper_kg", "5000")));
            StringAssert.Contains("With no order the rig comes home by itself", StateCard.Words);
            StringAssert.Contains("this pocket has\n(metal ore)\ncarbon ore", StateCard.Words);
            CollectionAssert.AreEqual(new[] { "Plan 1 ended: hold full", "Close" }, CardSays.Skip(CardSays.Length - 2));
            PressCard(TacSimRigStateCard.CloseName);
            CollectionAssert.AreEqual(new[] { "+tv/1 plan clear" }, _sent);

            Maps2(RestWith(("plan", EndedPlanOne), ("hopper_kg", "12000")));
            Assert.AreEqual(("The hopper is full", "Plan 1 ended: hold full"), (CardSays[1], CardSays[^2]));
            Status(1, "parked");
            Maps2(RestWith(("plan", EndedPlanOne.Replace("hold full", "stranded"))));
            Assert.AreEqual(("Rig 1 cannot come in by itself.", "Plan 1 ended: stranded"), (CardSays[1], CardSays[^2]));
            Status(1, "out");

            Asks();
            PickRigTwo();
            var bay = PickedRigTwo();
            bay.Rig(2)["plan"] = JsonNode.Parse(EndedPlanOne);
            Maps2(bay);
            CollectionAssert.AreEqual(new[] { "In the bay", "Ready to launch", "Charge 100%" }, CardSays.Take(3));
            CollectionAssert.AreEqual(new[] { "Plan", "More", "Plan 1 ended: hold full", "Close" }, CardSays.Skip(CardSays.Length - 4));
            _sent.Clear();
            PressCard(TacSimRigStateCard.CloseName);
            CollectionAssert.AreEqual(new[] { "+tv/2 plan clear" }, _sent);
        }

        /// <summary>A pill picks what slot 3 mines, for this pocket, and the order always has the ore by name.</summary>
        [Test]
        public void ThePills_PickTheOre()
        {
            TheCards(RestWith(("ores", @"[""volatiles"",""carbon""]")));
            Assert.AreEqual("Pick an ore.", NewGround.Mine.Reason);
            StringAssert.Contains("this pocket has\nice ore\ncarbon ore", StateCard.Words, "none is picked for the player");
            StateCard.PillOf("carbon").onClick.Invoke();
            Frame();
            StringAssert.Contains("ice ore\n(carbon ore)", StateCard.Words);
            Assert.AreEqual("+tv/1 mine carbon go", NewGround.Mine.Command);
        }

        /// <summary>The place for the sentence is there before the press, so nothing moves under the mouse.</summary>
        [Test]
        public void TheDump_AsksOnTheCard_AndMovesNothing()
        {
            TheCards(RestWith(("hopper_kg", "5000"), ("hopper_worth_cr", "236")));
            float high = StateCard.High(380f);
            PressCard(TacSimGroundState.DumpAct);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm dump", StateCard.Words);
            StringAssert.Contains("Press again to send: 5 t, about 236 cr. It cannot be taken back.", StateCard.Words);
            Assert.AreEqual(high, StateCard.High(380f));
            Maps2(RestWith(("hopper_kg", "7000"), ("hopper_worth_cr", "300")));
            StringAssert.DoesNotContain("Press again", StateCard.Words, "it is another load now");
            PressCard(TacSimGroundState.DumpAct);
            PressCard(TacSimGroundState.DumpAct);
            CollectionAssert.AreEqual(new[] { "+tv/1 dump go" }, _sent);
            Status(1, "out");
            Maps2(RestWith(("hopper_kg", "400")));
            PressCard(TacSimGroundState.DumpAct);
            StringAssert.Contains("Press again to send: empties 0.4 t onto the site. It cannot be taken back.", StateCard.Words);
        }

        [Test]
        public void ARefusedMap_LeavesTheCardAsItWas()
        {
            TheCards();
            Maps2(TacSimGroundFrames.Refused);
            StringAssert.Contains("At M165, fair metals", StateCard.Words, "the older map stays, and its acts with it");
            Assert.IsNotNull(StateCard.ButtonOf(TacSimGroundState.PlanAct));
        }

        [Test]
        public void BeforeTheFirstMap_TheCardSaysWhatItWaitsFor()
        {
            OnSiteWithTwoRigs(opens: false);
            _standIns = GroundStandIn.Fill(_coord.Hud);
            Status(1, "out");
            _coord.ExecutePlayerCommand("ui:show_rig");
            Frame();
            Assert.IsTrue(NewGround.IsShown);
            CollectionAssert.AreEqual(new[] { "The ground", TacSimGroundState.AskingForMap }, CardSays);
            Maps2(TacSimGroundFrames.Refused);
            CollectionAssert.AreEqual(new[] { "The ground", "Your Dray-P is not settled on a site; +tv/map shows a site's ground." }, CardSays);
        }

        /// <summary>Nothing of a rig that nobody told reads 0.</summary>
        [Test]
        public void WhatNobodySaid_IsUnknown()
        {
            TheCards();
            Asks();
            PickRigTwo();
            var bay = PickedRigTwo();
            foreach (string key in new[] { "charge_pct", "hopper_kg", "hopper_capacity_kg" }) bay.Rig(2)[key] = JsonNode.Null;
            Maps2(bay);
            CollectionAssert.AreEqual(new[] { "Charge unknown", "Hopper unknown" }, CardSays.Skip(2).Take(2));
            StringAssert.DoesNotContain("0", StateCard.Words);
        }
    }
}
#endif
