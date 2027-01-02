#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The card of a practice detachment, of the squads of a lead, and of a pod pair: who is ordered, what goes out, and what came of it.</summary>
    public sealed class TacSimSquadCardTests : TacSimFightCommandSeat
    {
        private const string HoldBoth = "Ordered red-1 and red-2 to hold: it stops where it stands and fires nothing. It stands for 10 minutes or until your next order to it.";
        private const string SentLine = "Order sent; delivery and acknowledgement are reported separately.";

        private void Press(string what) => Squad.ButtonOf(what).Button.onClick.Invoke();
        private string[] Said => Lines(Squad.Words);
        /// <summary>What stands under the buttons.</summary>
        private string[] Answer => Said.SkipWhile(line => !line.StartsWith("Release")).Skip(1).ToArray();

        // ---- When it is there --------------------------------------------------------------------------------

        [Test]
        public void TheCardIsThereOnlyForWhoMayOrderSomebody()
        {
            Sit(Lead());
            Assert.Greater(Squad.High(380f), 0f);
            Push(Lead(@"{ ""command"": null }"));
            Assert.AreEqual(0f, Squad.High(380f), "a lead whose side is people alone");
            Push(Lead(@"{ ""command"": null }").With(FightFrames.Ship));
            Assert.AreEqual(0f, Squad.High(380f), "nobody orders aboard a ship");
            Push(FightFrames.Field);
            Assert.AreEqual(0f, Squad.High(380f));
            Push(Practice());
            Assert.AreEqual("Practice detachment | you lead", Said[0]);
        }

        [Test]
        public void OneSquadHasItsNameAndTwoCanBePicked()
        {
            Sit(Lead(@"{ ""command"": { ""squads"": [{ ""id"": ""red-1"", ""units"": [""RB"", ""RC""] }], ""wingman"": null } }"));
            CollectionAssert.AreEqual(new[] { "Squad red-1", "to all: RB, RC", "[ ] They hold fire" }, Said.Take(3));
            Push(Lead());
            CollectionAssert.AreEqual(new[] { "Squads", "(all) red-1 red-2", "to all: RB, RC, RD" }, Said.Take(3));
            Hud.Fight.Into(TacSimFightPlace.Squad).GetComponentsInChildren<UnityEngine.UI.Button>(true).First(button => button.name == $"{TacSimSquadCard.SegmentsName}_red-2").onClick.Invoke();
            Tick();
            CollectionAssert.AreEqual(new[] { "all red-1 (red-2)", "to red-2: RD" }, Said.Skip(1).Take(2));
            Press("hold");
            CollectionAssert.AreEqual(new[] { "ORDER red-2 HOLD" }, Sent);
        }

        [Test]
        public void APodPairOrdersTheOneMachineBesideIt()
        {
            Sit(Lead(@"{ ""leads"": false, ""command"": { ""squads"": [], ""wingman"": ""RB"" } }"));
            CollectionAssert.AreEqual(new[] { "The machine of your pod pair", "to RB" }, Said.Take(2));
            Press("withdraw");
            CollectionAssert.AreEqual(new[] { "ORDER ALL WITHDRAW" }, Sent);
        }

        // ---- What goes out -----------------------------------------------------------------------------------

        [Test]
        public void EachButtonSendsItsOrder()
        {
            Sit(Lead(@"{ ""heading_mdeg"": 90000 }"));
            foreach (string what in new[] { "engage", "hold", "screen", "withdraw", "release" }) Press(what);
            CollectionAssert.AreEqual(new[] { "ORDER ALL ENGAGE BA", "ORDER ALL HOLD", "ORDER ALL SCREEN 90", "ORDER ALL WITHDRAW", "ORDER ALL RELEASE" }, Sent);
            CollectionAssert.IsSubsetOf(new[] { "Engage | BA", "Advance to | no fire on the way", "Hold | fires nothing", "Screen 090°" }, Said);
            Push(Lead(@"{ ""lock"": null }"));
            CollectionAssert.Contains(Said, "Engage | what they find");
        }

        [Test]
        public void TheListsGiveThePlaceAndTheUnit()
        {
            Sit(Lead());
            Press("advance");
            Tick();
            StringAssert.Contains("B  The Crossroads", Squad.Places.Shown);
            Squad.Places.Root.GetComponentsInChildren<UnityEngine.UI.Button>(true).First(button => button.name == $"{TacSimSquadCard.PlacesName}_B").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "ORDER ALL ADVANCE B" }, Sent);
            Assert.IsFalse(Squad.Places.IsOpen);
            Press("support");
            Tick();
            CollectionAssert.AreEqual(new[] { "me | RA", "RB | a machine", "RC | a machine", "RD | a machine" }, Lines(Squad.Units.Shown).Take(4));
            Squad.Units.Root.GetComponentsInChildren<UnityEngine.UI.Button>(true).First(button => button.name == $"{TacSimSquadCard.UnitsName}_RA").onClick.Invoke();
            Assert.AreEqual("ORDER ALL SUPPORT RA", Sent.Last());
        }

        /// <summary>A fight goes on under an open list: nothing lies beside it that takes a press, and Esc closes it before all else.</summary>
        [Test]
        public void AnOpenListLeavesTheRestOfTheScreenAlone()
        {
            Sit(Lead());
            Press("advance");
            Tick();
            var beside = (RectTransform)Squad.Places.Root.Find($"{TacSimSquadCard.PlacesName}_Beside");
            Assert.AreEqual((Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), (beside.anchorMin, beside.anchorMax, beside.offsetMin, beside.offsetMax), "it is as large as the list");
            Press("support");
            Tick();
            Assert.IsTrue(!Squad.Places.IsOpen && Squad.Units.IsOpen);
            Fight.DrawerIsOpen = false;
            Assert.IsTrue(Fight.Leaves());
            Assert.IsFalse(Squad.Units.IsOpen);
            Assert.IsFalse(Fight.Leaves());
        }

        [Test]
        public void AFriendOnTheSensorsCanBeSupportedButNoWreck()
        {
            var frame = Lead();
            var contacts = frame["contacts"].AsArray();
            var one = contacts[0].Clone();
            contacts.Add(one.Clone().With(@"{ ""id"": ""f1"", ""designator"": ""RG"", ""relation"": ""friend"" }"));
            contacts.Add(one.Clone().With(@"{ ""id"": ""f2"", ""designator"": ""RH"", ""relation"": ""friend"", ""reads_dead"": true }"));
            Sit(frame);
            CollectionAssert.AreEqual(new[] { "RA", "RB", "RC", "RD", "RG" }, TacSimSquadWords.Support(Fight).Select(choice => choice.Id));
        }

        /// <summary>The server makes an order to support oneself into one to engage, so a machine would be sent to fight.</summary>
        [Test]
        public void NobodyIsOfferedToSupportItself()
        {
            string[] Offered() => TacSimSquadWords.Support(Fight).Select(choice => choice.Id).ToArray();
            Sit(Lead());
            Fight.SquadPicked = "red-1";
            CollectionAssert.AreEqual(new[] { "RA", "RD" }, Offered());
            Fight.SquadPicked = "red-2";
            CollectionAssert.AreEqual(new[] { "RA", "RB", "RC" }, Offered());
            Fight.SquadPicked = null;
            CollectionAssert.AreEqual(new[] { "RA", "RB", "RC", "RD" }, Offered(), "one of them for the others");
            var pair = Lead(@"{ ""match"": 9, ""command"": { ""squads"": [], ""wingman"": ""RF"" } }");
            var contacts = pair["contacts"].AsArray();
            contacts.RemoveAll(one => one.Str("relation") is "own" or "friend");
            foreach (string friend in new[] { "RF", "RG" }) contacts.Add(contacts[0].Clone().With($@"{{ ""id"": ""{friend}"", ""designator"": ""{friend}"", ""relation"": ""friend"" }}"));
            Sit(pair);
            CollectionAssert.AreEqual(new[] { "RA", "RG" }, Offered(), "also not as a friend on the sensors");
            pair["match"] = JsonNode.FromLong(10);
            Sit(pair.With(@"{ ""command"": { ""squads"": [{ ""id"": ""red-1"", ""units"": [""RF""] }], ""wingman"": null } }"));
            CollectionAssert.AreEqual(new[] { "RA", "RG" }, Offered());
        }

        [Test]
        public void TheTickGoesWithFourOrdersAndIsDimOverTheOthers()
        {
            Sit(Lead());
            Squad.TickButton.onClick.Invoke();
            Tick();
            Assert.AreEqual(TacSimTick.On, Squad.Tick.State);
            foreach (string what in new[] { "engage", "screen", "withdraw", "hold", "release" }) Press(what);
            CollectionAssert.AreEqual(new[] { true, true, true, false, false }, Sent.Select(line => line.EndsWith(" HOLD FIRE")));
            foreach (string what in new[] { "hold", "advance", "release" })
            {
                Squad.Point(what);
                Tick();
                Assert.AreEqual(TacSimTick.Cannot, Squad.Tick.State, what);
            }
            Squad.Point("engage");
            Tick();
            Assert.AreEqual(TacSimTick.On, Squad.Tick.State);
        }

        // ---- A detachment ------------------------------------------------------------------------------------

        [Test]
        public void NoLineInADetachmentIsAnOrderToASquad()
        {
            Sit(Practice(change: @"{ ""command"": { ""squads"": [{ ""id"": ""red-1"", ""units"": [""RB""] }], ""wingman"": null } }"));
            Fight.SquadPicked = "red-1";
            Tick();
            foreach (string what in new[] { "engage", "hold", "screen", "withdraw", "release" }) Press(what);
            Squad.Chip(2).Press();
            Tick();
            Press("hold");
            Assert.AreEqual(Prefix + "2 HOLD", Sent.Last());
            Assert.IsTrue(Sent.Take(5).All(line => line.StartsWith(Prefix + "ALL ")), string.Join("\n", Sent));
            StringAssert.DoesNotContain("red-1", Squad.Words);
        }

        [Test]
        public void APressPicksASlotAndASecondOneGivesItUp()
        {
            Sit(Practice());
            CollectionAssert.Contains(Said, "to all");
            CollectionAssert.AreEqual(new[] { "RA you", "RB a machine", "RC Margit Søndergaard-Achebe", "RD a machine" }, Said.Skip(1).Take(4));
            Squad.Chip(3).Press();
            Tick();
            CollectionAssert.Contains(Said, "to RC · Margit Søndergaard-Achebe", "the name stands whole there");
            Assert.IsTrue(Squad.Chip(3).IsPicked && !Squad.Chip(2).IsPicked);
            Squad.Chip(3).Press();
            Tick();
            CollectionAssert.Contains(Said, "to all");
            Assert.IsFalse(Squad.Chip(1).Root.GetComponent<UnityEngine.UI.Button>().interactable, "nobody orders the own machine");
        }

        [Test]
        public void ASlotThatHasGoneIsNotPickedAnyMore()
        {
            Sit(Practice());
            Squad.Chip(4).Press();
            Tick();
            var frame = Practice();
            frame["detachment"]["slots"].AsArray().RemoveAt(3);
            Push(frame);
            CollectionAssert.Contains(Said, "to all");
            Assert.IsNull(Squad.Chip(4));
        }

        [Test]
        public void OnlyTheLeaderHasTheButtons()
        {
            Sit(Practice(leader: 3));
            Assert.AreEqual("Practice detachment | Margit Søndergaard-Achebe leads", Said[0]);
            CollectionAssert.AreEqual(new[] { "RA you", "RB a machine", "RC leader", "RD a machine" }, Said.Skip(1));
            Assert.IsNull(Squad.ButtonOf("hold"));
            Assert.IsFalse(Squad.TickButton.gameObject.activeInHierarchy);
            Push(Practice(leader: null));
            Assert.AreEqual("Practice detachment | nobody leads", Said[0]);
        }

        [Test]
        public void OneThatCannotBeReadHasAllOff()
        {
            Sit(Practice(change: "{}"));
            var broken = Practice();
            broken["detachment"]["term"] = JsonNode.FromString("x");
            Push(broken);
            Assert.AreEqual("Practice detachment | cannot be read", Said[0]);
            Assert.AreEqual("The squad cannot be read, so no order can be given.", Said.Last());
            foreach (string what in new[] { "engage", "advance", "hold", "screen", "withdraw", "support", "release" }) Assert.AreEqual(TacSimKitState.Off, Squad.ButtonOf(what).State, what);
            Press("hold");
            Press("advance");
            CollectionAssert.IsEmpty(Sent);
            Assert.IsFalse(Squad.Places.IsOpen);
        }

        // ---- What came of it ---------------------------------------------------------------------------------

        [Test]
        public void TheAnswerIsKnownByItsBeginningAndNeverByBeingNext()
        {
            Sit(Lead());
            Assert.AreEqual("Nothing ordered from here yet.", Answer.Single());
            Assert.IsTrue(Fight.PressKey(KeyCode.Space, false));
            Press("hold");
            Says("Firing cannon.");
            CollectionAssert.AreEqual(new[] { "Nothing ordered from here yet." }, Answer);
            Says(HoldBoth);
            CollectionAssert.AreEqual(new[] { "Ordered red-1 and red-2 to hold.", "It stands for 10 minutes or until your next order to it." }, Answer);
            Says("Locking BA.");
            Assert.AreEqual(2, Answer.Length);
            Says("Squad red-1: your hold order has run out; back on their minds.");
            CollectionAssert.AreEqual(new[] { "Squad red-1: your hold order has run out; back on their minds." }, Answer);
            Says("Released red-1 and red-2 to their minds: they fight on their own until they are ordered again.");
            CollectionAssert.AreEqual(new[] { "Released red-1 and red-2 to their minds." }, Answer);
        }

        [Test]
        public void EachSquadHasItsOwnAnswer()
        {
            Sit(Lead());
            Says("Ordered red-1 to hold: it stops where it stands and fires nothing. It stands for 10 minutes or until your next order to it.");
            Says("Ordered red-2 to engage: it closes and fires on what it finds. It stands for 10 minutes or until your next order to it.");
            Assert.AreEqual("Ordered red-2 to engage.", Answer[0], "the newest for all");
            Fight.SquadPicked = "red-1";
            Tick();
            Assert.AreEqual("Ordered red-1 to hold.", Answer[0]);
            Says("Squad red-2: your engage order has run out; back on their minds.");
            Assert.AreEqual("Ordered red-1 to hold.", Answer[0]);
            Says("Squad blue-1: blue lance leader 1's hold order has run out; back on their minds.");
            Fight.SquadPicked = null;
            Tick();
            Assert.AreEqual("Squad red-2: your engage order has run out; back on their minds.", Answer[0], "the one of another squad is not ours");
        }

        /// <summary>A line that a player says looks the same and has another source.</summary>
        [Test]
        public void WhatAPlayerSaysIsNoAnswer()
        {
            Sit(Lead());
            Fight.HearLine(TacSimLogLine.Narrative("say", "Bob", HoldBoth, HoldBoth));
            Says(HoldBoth, "tacsim.space");
            Assert.AreEqual("Nothing ordered from here yet.", Answer.Single());
        }

        [Test]
        public void ASlotSaysWhatWasOrderedOnlyWhenTheServerTookIt()
        {
            Sit(Practice());
            Squad.Chip(2).Press();
            Tick();
            Press("hold");
            Says("Detachment changed; refresh the roster before ordering.", "error");
            CollectionAssert.Contains(Said, "RB a machine (picked)");
            Says(SentLine, "tacsim.detachment");
            Assert.AreEqual("Order sent.", Answer.Single(), "it is about an order that was typed, and not about the refused one");
            Press("hold");
            Says(SentLine, "tacsim.detachment");
            CollectionAssert.Contains(Said, "RB hold (picked)");
            Assert.AreEqual("Order sent to RB: hold.", Answer.Single());
            Squad.Chip(2).Press();
            Tick();
            Press("withdraw");
            Says(SentLine, "tacsim.detachment");
            CollectionAssert.AreEqual(new[] { "RA you", "RB withdraw", "RC withdraw", "RD withdraw" }, Said.Skip(1).Take(4));
            Squad.Chip(4).Press();
            Tick();
            Press("release");
            Says(SentLine, "tacsim.detachment");
            CollectionAssert.IsSubsetOf(new[] { "RB withdraw", "RD a machine (picked)" }, Said);
        }

        /// <summary>A slot is one line of its own width, so its words go from the longest that have room.</summary>
        [Test]
        public void TheWordsOfASlotFromTheLongest()
        {
            var slot = new TacSim.Arena.ArenaDetachmentSlot { Slot = 2, Callsign = "RB" };
            CollectionAssert.AreEqual(new[] { "ordered: hold", "hold" }, TacSimSquadWords.Slot(slot, false, false, "hold"));
            CollectionAssert.AreEqual(new[] { "a machine" }, TacSimSquadWords.Slot(slot, false, false, null));
            CollectionAssert.AreEqual(new[] { "you" }, TacSimSquadWords.Slot(slot, true, true, "hold"));
        }

        [TestCase("ENGAGE BA HOLD FIRE", "engage BA, holding fire")]
        [TestCase("SCREEN 9", "screen 009°")]
        [TestCase("ADVANCE B", "advance B")]
        [TestCase("HOLD", "hold")]
        public void AnOrderInPlainWords(string line, string words) => Assert.AreEqual(words, TacSimSquadAnswers.Plainly(line));

        /// <summary>The buttons may not move under the mouse for what one of them did.</summary>
        [Test]
        public void TheCardIsAsHighBeforeAndAfterAnAnswer()
        {
            Sit(Lead());
            float high = Squad.High(380f);
            // The letters of the tests are wider than the real ones, in which the sentence of the server has one line.
            Says("Ordered red-1 to hold: it stops. It stands for 10 minutes.");
            Assert.AreEqual(high, Squad.High(380f));
            Assert.LessOrEqual(high, 218f);
            Push(Practice());
            high = Squad.High(380f);
            Press("hold");
            Says(SentLine, "tacsim.detachment");
            Assert.AreEqual(high, Squad.High(380f));
        }

        [Test]
        public void AnotherMatchForgetsWhatWasAnswered()
        {
            Sit(Lead());
            Says(HoldBoth);
            Assert.AreEqual(2, Answer.Length);
            Push(Lead(@"{ ""match"": 991 }"));
            Assert.AreEqual("Nothing ordered from here yet.", Answer.Single());
            Says(HoldBoth);
            Push(Practice(change: @"{ ""match"": 991 }"));
            Assert.AreEqual("Nothing ordered from here yet.", Answer.Single(), "the machines are of a detachment now");
        }

        /// <summary>The crowded case: six slots, an answer, a target and eleven contacts. All of it stands in the column without scrolling.</summary>
        [Test]
        public void SixSlotsAnAnswerAndElevenContactsFit()
        {
            Sit(ScreenPictures.SixSlots());
            Assert.LessOrEqual(Squad.High(380f), 224f);
            RectTransform Of(TacSimFightPlace where, string name) => (RectTransform)Fight.Into(where).Find(name);
            Assert.LessOrEqual(Fight.Into(TacSimFightPlace.Body).sizeDelta.y, 756f, "it does not scroll");
            Assert.GreaterOrEqual(Of(TacSimFightPlace.Contacts, TacSimContactList.Name).sizeDelta.y, 120f, "the head and three rows");
            Assert.AreEqual(TacSimBodyCard.Folded, Of(TacSimFightPlace.Body, TacSimBodyCard.Name).sizeDelta.y, "the own machine is one line then");
        }
    }
}
#endif
