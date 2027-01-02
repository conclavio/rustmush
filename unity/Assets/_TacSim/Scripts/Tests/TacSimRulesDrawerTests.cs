#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The drawer: the two switches, the percent, each rule whole with its own button, and the mind with its profile and its posture.</summary>
    public sealed class TacSimRulesDrawerTests : TacSimFightCommandSeat
    {
        private static string Mind(string change = "") => $@"{{ ""posture"": ""return"", ""mind"": {{ ""name"": ""Standard Doctrine"", ""profiles"": [""Line"", ""Hunter"", ""Anchor""], ""active"": 0, ""class"": ""II"", ""core"": ""II"", ""off"": false, ""next_switch_ms"": null{change} }} }}";

        private void Opened(JsonNode frame)
        {
            Sit(frame);
            Fight.DrawerIsOpen = true;
            Tick();
        }

        private static JsonNode With(int rules, string mind = null) => Lead($@"{{ ""rules"": [{ScreenPictures.Rules(rules)}] }}").With(mind ?? Mind());
        private string[] Said => Lines(Drawer.Words);

        [Test]
        public void EachRuleHasTheSentenceOfTheServerWhole()
        {
            var frame = With(3);
            Opened(frame);
            foreach (var rule in frame["rules"].AsArray()) CollectionAssert.Contains(Said, $"{rule.Str("text")} | Remove");
            CollectionAssert.IsSubsetOf(new[] { "3 of 4 slots", "Standard Doctrine", "Line | 1 of 3", "(return) guard hold", "L Lock by rule", "Shift F Remove 3 fire rules", "Remove all" }, Said);
            Drawer.RemoveOf(2).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "MIND RULE 2 OFF" }, Sent);
            Assert.IsNotNull(Drawer.RemoveOf(2), "it is there until a frame comes without it");
            Push(With(1));
            Assert.IsNull(Drawer.RemoveOf(2));
        }

        [Test]
        public void TheSwitchesSetAndTakeAway()
        {
            Opened(With(0));
            CollectionAssert.Contains(Said, "No rules");
            Assert.IsNull(Drawer.Clear.Id, "there is nothing to remove");
            Drawer.LockSwitch.Button.onClick.Invoke();
            Drawer.FireSwitch.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "LOCK nearest WHEN nolock", "FIRE ALL WHEN odds >= 60 AND target = best_hostile" }, Sent, "and never FIRE FREE");
            Sent.Clear();
            Push(With(4));
            Drawer.FireSwitch.Button.onClick.Invoke();
            Drawer.LockSwitch.Button.onClick.Invoke();
            Drawer.Clear.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "FIRE ALL OFF", "MIND RULE 4 OFF", "FIRE ALL OFF", "MIND RULE 4 OFF" }, Sent);
        }

        [Test]
        public void SixRulesGoWithTwoLines()
        {
            Opened(With(6, Mind().Replace(@"""core"": ""II""", @"""core"": ""III""")));
            Drawer.Clear.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "FIRE ALL OFF", "MIND RULE 4 OFF" }, Sent);
        }

        [Test]
        public void TheHeadAndTheSwitchesStandAndTheRulesScroll()
        {
            Opened(With(6, Mind().Replace(@"""core"": ""II""", @"""core"": ""III""")));
            var view = Drawer.Scroll.viewport;
            Assert.Greater(Drawer.Scroll.content.sizeDelta.y, view.sizeDelta.y);
            Assert.GreaterOrEqual(view.sizeDelta.y, 50f);
            Assert.IsFalse(Drawer.FireSwitch.Root.IsChildOf(Drawer.Scroll.transform));
            Assert.IsTrue(Drawer.RemoveOf(6).Root.IsChildOf(Drawer.Scroll.transform));
        }

        [Test]
        public void ASwitchThatHasNoRoomSaysHowMuchIsMissing()
        {
            Opened(With(3));
            Push(Lead($@"{{ ""rules"": [{string.Join(",", Enumerable.Range(1, 3).Select(slot => $@"{{ ""slot"": {slot}, ""text"": ""a rule"", ""rule"": {{ ""action"": ""hold"" }} }}"))}] }}").With(Mind()));
            CollectionAssert.IsSubsetOf(new[] { "Shift F Fire by rule at 60% (off)", "Needs 3 free slots, 1 is free." }, Said);
            Drawer.FireSwitch.Button.onClick.Invoke();
            CollectionAssert.IsEmpty(Sent);
        }

        [Test]
        public void ThePercentIsThePlayersAndHasNoneUnderTheFloor()
        {
            Opened(With(0).With(@"{ ""odds_floor_permille"": 250 }"));
            Drawer.Percent.Button.onClick.Invoke();
            Tick();
            CollectionAssert.AreEqual(new[] { "30%", "40%", "50%", "✓ 60%", "70%", "80%", "90%" }, Lines(Drawer.Percents.Shown));
            Drawer.Percents.Root.GetComponentsInChildren<UnityEngine.UI.Button>(true).First(button => button.name.EndsWith("_80")).onClick.Invoke();
            Tick();
            Assert.AreEqual("80%", Drawer.Percent.Shown);
            Drawer.FireSwitch.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "FIRE ALL WHEN odds >= 80 AND target = best_hostile" }, Sent);
            Push(With(1));
            Assert.IsFalse(Drawer.Percent.Root.gameObject.activeSelf, "the rule that stands has its own figure");
        }

        [Test]
        public void TheProfileWaitsForItsTime()
        {
            Opened(With(0, Mind().Replace(@"""next_switch_ms"": null", @"""next_switch_ms"": 8100")).With(@"{ ""t_ms"": 0 }"));
            Assert.AreEqual("Line | next switch in 7 s", Drawer.Profile.Shown);
            Assert.IsFalse(Drawer.Profile.Button.interactable);
            Tick(3f);
            Assert.AreEqual("Line | next switch in 4 s", Drawer.Profile.Shown);
            Tick(4.1f);
            Assert.AreEqual("Line | 1 of 3", Drawer.Profile.Shown);
            Drawer.Profile.Button.onClick.Invoke();
            Tick();
            Assert.AreEqual("✓ Line\nHunter\nAnchor", Drawer.Profiles.Shown);
            Drawer.Profiles.Root.GetComponentsInChildren<UnityEngine.UI.Button>(true).First(button => button.name.EndsWith("_Hunter")).onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "MIND PROFILE Hunter" }, Sent);
        }

        [Test]
        public void ThePostureIsAPress()
        {
            Opened(With(0));
            Drawer.PostureOf("return").onClick.Invoke();
            CollectionAssert.IsEmpty(Sent, "it has that one");
            Drawer.PostureOf("guard").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "MIND POSTURE guard" }, Sent);
        }

        [TestCase(@"""class"": ""0""")]
        [TestCase(@"""off"": true")]
        public void TheBuiltInMindHasOneReasonForBoth(string change)
        {
            string key = change.Split(':')[0];
            Opened(With(0, Mind().Replace(key == @"""class""" ? @"""class"": ""II""" : @"""off"": false", change)));
            Assert.AreEqual(1, Said.Count(line => line == "This machine flies its built-in mind."));
            CollectionAssert.Contains(Said, "(return) guard hold (off)");
            Assert.AreEqual("Line | off", Drawer.Profile.Shown);
            Drawer.PostureOf("guard").onClick.Invoke();
            CollectionAssert.IsEmpty(Sent);
        }

        [Test]
        public void WhatIsNotSentIsNotThere()
        {
            Opened(Lead(@"{ ""mind"": null, ""rules"": [] }"));
            CollectionAssert.Contains(Said, "0 rules");
            StringAssert.DoesNotContain("Mind\n", Drawer.Words + "\n");
            StringAssert.DoesNotContain("return", Drawer.Words);
            Assert.IsFalse(Drawer.Profile.Root.gameObject.activeSelf);
            Push(With(0, Mind().Replace(@"[""Line"", ""Hunter"", ""Anchor""]", @"[""Line""]")));
            Assert.IsFalse(Drawer.Profile.Root.gameObject.activeSelf, "there is nothing to choose");
        }

        [Test]
        public void CloseAndEscCloseIt()
        {
            Opened(With(0));
            Drawer.Percent.Button.onClick.Invoke();
            Tick();
            Assert.IsTrue(Fight.Leaves());
            Assert.IsTrue(!Drawer.Percents.IsOpen && Fight.DrawerIsOpen, "first the list");
            Drawer.Close.Button.onClick.Invoke();
            Assert.IsFalse(Fight.DrawerIsOpen);
        }
    }
}
#endif
