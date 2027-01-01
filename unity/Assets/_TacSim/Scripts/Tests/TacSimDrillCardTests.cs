#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The card of the drill: every word of the server whole and in its place, two answers that look the same, and how long the rig waits.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimDrillCard DrillCard => (TacSimDrillCard)NewGround.PartOf(TacSimGroundPlace.Drill);
        private bool IsDrillCardThere => _coord.Hud.GetComponentsInChildren<Transform>(true).Any(one => one.name == TacSimDrillCard.Name && one.gameObject.activeInHierarchy);

        private static JsonNode Asks(System.Action<JsonNode> change)
        {
            var frame = TacSimGroundFrames.Trial("ask");
            change(frame.Rig());
            return frame;
        }

        /// <summary>The quest needs carbon ore.</summary>
        private void OnTheTrialSite(System.Action<JsonNode> change = null)
        {
            TacSimOwnTime.ZoneMinutesForTests = -480;
            TheFoot(Asks(change ?? (_ => { })), 9_984);
            Quest(2);
            NewGround.Touch();
            Frame();
        }

        [TearDown]
        public void TimesBack()
        {
            TacSimOwnTime.ZoneMinutesForTests = null;
            TacSimIcRate.Clear();
        }

        private static JsonNode Text(string words) => words == null ? JsonNode.Null : JsonNode.FromString(words);

        [Test]
        public void TheCard_SaysAllThatTheServerSays_EachInItsPlace()
        {
            OnTheTrialSite();
            string words = DrillCard.Words;
            foreach (string line in new[]
            {
                "Hole N241", "hot", "drilled to 5 t", "Rig 1 cored N241: SEALED CRATE, 3 cases penny copper, 5 star iron, 1 rust cake, 1 t metal ore, about 642 cr.",
                "SEALED CRATE", "The seal is wax, with a thumb pressed in it where a stamp should be.", "The address says only: YOU WILL KNOW.",
                "About the same below, if the core holds: 82 in 100 come up crushed.", "The hole gives metal ore. The step needs carbon ore.", "Go deeper · 82%", "Leave it",
            }) CollectionAssert.Contains(words.Split('\n'), line);
            StringAssert.Contains("It waits until ", words);
            StringAssert.Contains(" A scan or a sounding shortens that to 1 h (1 game day).", words);
            Assert.AreEqual(1, words.Split("82 in 100").Length - 1);
            CollectionAssert.IsEmpty(GoesOn, "nothing of it is said again on the line");
            Assert.AreEqual((TacSimKitKind.Normal, TacSimKitKind.Normal, DrillCard.GoButton.Height), (DrillCard.GoButton.Kind, DrillCard.LeaveButton.Kind, DrillCard.LeaveButton.Height), "both answers look the same");
            Assert.IsNull(NewGround.Step, "no step leads away meanwhile");
        }

        /// <summary>The three parts of the question stand apart. An older server has one text, which is printed whole.</summary>
        [Test]
        public void TheFirstQuestion_AndTheWordsOfAnOlderServer()
        {
            const string sign = "No clear sign from below. 53 in 100 full cores come up crushed here. Whatever made that echo is still below you.";
            const string advice = "You may also leave: the ore counts for your job. At Ceres, Matthias Kalu at the Registry & Co-op Desk buys the cases.";
            OnTheTrialSite(rig =>
            {
                var ask = rig["ask"];
                (ask["sign"], ask["crush_pct"], ask["question"], ask["advice"], ask["text"]) = (Text("none"), JsonNode.FromLong(53), Text(sign), Text(advice), Text($"{sign} {advice}"));
            });
            var lines = DrillCard.Words.Split('\n');
            CollectionAssert.IsSubsetOf(new[] { sign, advice, "Go deeper · up to 53%" }, lines);
            CollectionAssert.DoesNotContain(lines, $"{sign} {advice}");

            Maps2(Asks(rig =>
            {
                foreach (string key in new[] { "question", "advice", "full", "depth_t" }) rig["ask"].AsObject().Remove(key);
                rig["ask"]["text"] = Text($"{sign} {advice}");
                foreach (string key in new[] { "core", "home_ic" }) rig.AsObject().Remove(key);
            }));
            lines = DrillCard.Words.Split('\n');
            CollectionAssert.Contains(lines, $"{sign} {advice}", "the client cuts nothing by its words");
            CollectionAssert.Contains(lines, "drilled to 5 t", "by the reading in the open tab");
            CollectionAssert.Contains(lines, "Rig 1 cored N241: SEALED CRATE, 3 cases penny copper, 5 star iron, 1 rust cake, 1 t metal ore, about 642 cr. About the same below.", "by the log");
            StringAssert.DoesNotContain("It waits", DrillCard.Words, "without the hour nothing is said of it");
        }

        [Test]
        public void GoDeeper_OffForEachReason_KeepsItsNameAndSaysWhyOnce()
        {
            const string full = "The hopper has less than 3 t of room: bring the rig in first (+tv/1 recover go).", since = "Someone else has drilled here since.";
            OnTheTrialSite(rig => (rig["ask"]["yes"], rig["ask"]["full"]) = (JsonNode.Null, Text(full)));
            Assert.AreEqual((TacSimKitState.Off, "Go deeper · 82%", TacSimKitState.Rest), (DrillCard.GoButton.State, DrillCard.GoButton.Says, DrillCard.LeaveButton.State));
            Assert.AreEqual(1, DrillCard.Words.Split(full).Length - 1);
            CollectionAssert.IsEmpty(GoesOn);
            // Put aside, the card does not say it any more, so the line does.
            NewGround.Acts.Press(NewGround.LeaveIt);
            Frame();
            Assert.IsFalse(IsDrillCardThere);
            CollectionAssert.AreEqual(new[] { $"Rig 1 | {full}" }, GoesOn);
            Assert.AreEqual("3 Go deeper | 82% (off)", Slots[2]);

            Maps2(Asks(rig => (rig["ask"]["yes"], rig["ask"]["question"], rig["ask"]["text"]) = (JsonNode.Null, Text(since), Text(since))));
            Assert.IsTrue(IsDrillCardThere, "that is another question");
            Assert.AreEqual((TacSimKitState.Off, "Go deeper", "3 Go deeper (off)"), (DrillCard.GoButton.State, DrillCard.GoButton.Says, Slots[2]), "and no percent holds");
            Assert.AreEqual(1, DrillCard.Words.Split(since).Length - 1);

            var noHold = Asks(_ => { });
            noHold["site"]["hold"] = JsonNode.Parse(@"{ ""room_t"": 2 }");
            Maps2(noHold);
            StringAssert.Contains(TacSimGroundWords.HoldHasNoRoom(NewGround.ShipName), DrillCard.Words);
            Assert.AreEqual("Go deeper · 82%", DrillCard.GoButton.Says);
        }

        /// <summary>No percent is ever 0: then there is none to say.</summary>
        [Test]
        public void ACoolDrill_HasNoPercent()
        {
            OnTheTrialSite(rig => rig["ask"]["crush_pct"] = JsonNode.FromLong(0));
            Assert.AreEqual(("Go deeper", "3 Go deeper"), (DrillCard.GoButton.Says, Slots[2]));
            StringAssert.DoesNotContain("0%", DrillCard.Words + NewGround.PartOf(TacSimGroundPlace.Slots).Words);
        }

        [Test]
        public void TooLateAPress_HasTheAnswerOfTheServerInTheCard_UntilTheNextFrame()
        {
            OnTheTrialSite();
            float high = NewGround.PlaceOf(TacSimGround.FootBox).height;
            DrillCard.GoButton.Button.onClick.Invoke();
            _server.Deliver("sys", @"[{ ""text"": ""That hole has changed; look again."", ""tag"": ""error"" }]");
            _server.Client.PumpMainThread();
            Frame();
            CollectionAssert.Contains(DrillCard.Words.Split('\n'), "That hole has changed; look again.");
            Assert.AreEqual(high, NewGround.PlaceOf(TacSimGround.FootBox).height, "its place was free, so no button moved");
            CollectionAssert.IsEmpty(GoesOn);
            Assert.AreEqual((TacSimKitState.Rest, "Go deeper · 82%"), (DrillCard.GoButton.State, DrillCard.GoButton.Says), "the order is not on its way any more");
            Maps2(Asks(rig => (rig["ask"]["yes"], rig["ask"]["question"]) = (JsonNode.Null, Text("Someone else has drilled here since."))));
            StringAssert.DoesNotContain("look again", DrillCard.Words + string.Join("\n", GoesOn));
        }

        /// <summary>The ore of the hole is that of the order of the server. The open tab can show another one of the same pocket.</summary>
        [Test]
        public void TheWrongOre_IsSaidByTheHole_AndNotByTheTab()
        {
            OnTheTrialSite();
            const string wrong = "The hole gives metal ore. The step needs carbon ore.";
            StringAssert.Contains(wrong, DrillCard.Words);
            Stage.SetOreFamilyFilter("carbon");
            var carbon = TacSimGroundFrames.Trial("ask");
            carbon["site"]["family_word"] = Text("carbon");
            Maps2(carbon);
            StringAssert.Contains(wrong, DrillCard.Words);
            Maps2(Asks(rig => rig["ask"]["yes"] = Text("+tv/1 mine carbon at=N241:5 go")));
            StringAssert.DoesNotContain("The hole gives", DrillCard.Words, "it is the right one");
            // Without an order it is the only ore of the pocket. With two nobody can say, and after somebody else has drilled there is no next core.
            string Without(string full, string ores)
            {
                Maps2(Asks(rig => (rig["ask"]["yes"], rig["ask"]["full"], rig["ores"]) = (JsonNode.Null, Text(full), JsonNode.Parse(ores))));
                return DrillCard.Words;
            }
            StringAssert.Contains(wrong, Without("The hopper is full.", @"[""metals""]"));
            StringAssert.DoesNotContain("The hole gives", Without("The hopper is full.", @"[""metals"", ""strategic""]"));
            StringAssert.DoesNotContain("The hole gives", Without(null, @"[""metals""]"));
        }

        [Test]
        public void LeaveIt_AndEachWayBack()
        {
            OnTheTrialSite();
            _coord.Hud.HandleEscape();
            _coord.Hud.PanelBar.Menu.SetOpen(false);
            Frame();
            Assert.IsTrue(IsDrillCardThere, "Esc is no answer");
            DrillCard.LeaveButton.Button.onClick.Invoke();
            Frame();
            Assert.AreEqual((false, "3 Go deeper | 82%"), (IsDrillCardThere, Slots[2]), "slot 3 still answers");
            NewGround.Acts.Press(NewGround.ShowTheQuestion);
            Frame();
            Assert.IsTrue(IsDrillCardThere);
            ScreenStage.AMoment();
            DrillCard.LeaveButton.Button.onClick.Invoke();
            Maps2(Asks(rig => (rig["ask"]["yes"], rig["ask"]["depth_t"]) = (Text("+tv/1 mine metals at=N241:8 go"), JsonNode.FromLong(8))));
            Assert.IsTrue(IsDrillCardThere, "the next core asks anew");
            CollectionAssert.IsEmpty(_sent);
        }

        /// <summary>The last core of a pocket asks nothing. What it found is told all the same, once.</summary>
        [Test]
        public void AFindWithoutAQuestion_HasTheCardWithClose()
        {
            OnTheTrialSite(rig => rig["ask"] = JsonNode.Null);
            Assert.IsTrue(IsDrillCardThere && !NewGround.AsksNow);
            CollectionAssert.IsSubsetOf(new[] { "Hole N241", "SEALED CRATE", "The address says only: YOU WILL KNOW.", "Close" }, DrillCard.Words.Split('\n'));
            Assert.IsFalse(DrillCard.GoButton.Root.gameObject.activeSelf);
            DrillCard.LeaveButton.Button.onClick.Invoke();
            Frame();
            Assert.IsFalse(IsDrillCardThere);
        }

        /// <summary>One rig asks and the other is looked at: its question is on its chip, and no card stands over the slots of another rig.</summary>
        [Test]
        public void TheQuestionOfAnotherRig_IsNotThatOfThePickedOne()
        {
            TheFoot();
            var two = TacSimGroundFrames.Site("rest");
            two.Rig(2)["cell"] = JsonNode.Parse("[30, 22]");
            two.Rig(2)["ask"] = TacSimGroundFrames.Trial("ask").Rig()["ask"];
            two.Rig(2)["ask"]["yes"] = Text("+tv/2 mine metals at=N241:5 go");
            Maps2(two);
            Assert.AreEqual((false, "3 Mine metal ore | as many as fit"), (IsDrillCardThere, Slots[2]));
            _coord.Hud.TriggerContextActionSlot(2);
            CollectionAssert.AreEqual(new[] { "+tv/1 mine metals go" }, _sent);
            Status(1, "out");
            Stage.SelectRigSlot(2);
            two["site"]["addressed"] = JsonNode.FromLong(2);
            Maps2(two);
            Assert.AreEqual((true, "3 Go deeper | 82%"), (IsDrillCardThere, Slots[2]));
            _sent.Clear();
            _coord.Hud.TriggerContextActionSlot(2);
            CollectionAssert.AreEqual(new[] { "+tv/2 mine metals at=N241:5 go" }, _sent);
        }

        /// <summary>All lines of a find stand, and when there are more than the card can hold, they alone scroll: the question and both buttons stay.</summary>
        [Test]
        public void TheCard_GrowsWithTheFind_AndThenOnlyItsWordsScroll()
        {
            JsonNode Find(int lines) => JsonNode.Parse($@"{{ ""id"": ""f-{lines}"", ""title"": ""FLIGHT RECORDER"", ""lines"": [{string.Join(",", Enumerable.Range(1, lines).Select(line => $@"""Line {line}."""))}] }}");
            // Here each letter is 8 wide, so the line over the find is left out.
            OnTheTrialSite(rig => (rig["find"], rig["core"]["line"]) = (Find(3), Text(string.Empty)));
            Assert.AreEqual((54f, 54f), DrillCard.FindHigh);
            float High() => ((RectTransform)_coord.Hud.GetComponentsInChildren<Transform>(true).Single(one => one.name == TacSimDrillCard.Name)).sizeDelta.y;
            Assert.LessOrEqual(High(), TacSimDrillCard.Most);
            Maps2(Asks(rig => rig["find"] = Find(30)));
            Assert.AreEqual(540f, DrillCard.FindHigh.Whole);
            Assert.Less(DrillCard.FindHigh.Seen, 540f);
            Assert.AreEqual(TacSimDrillCard.Most, High(), 1f);
            CollectionAssert.IsSubsetOf(new[] { "Line 1.", "Line 30.", "Go deeper · 82%", "Leave it" }, DrillCard.Words.Split('\n'));
        }

        /// <summary>The camera aims lower for as long as the card covers the rig, and no longer.</summary>
        [Test]
        public void TheCard_TellsWhenItCoversTheRig()
        {
            TheFoot();
            var told = new List<bool>();
            NewGround.Put(TacSimGroundPlace.Drill, new TacSimDrillCard(NewGround, TacSimFonts.Base, told.Add));
            Maps2(TacSimGroundFrames.Trial("ask"));
            Maps2(TacSimGroundFrames.Trial("ask"));
            CollectionAssert.AreEqual(new[] { true }, told);
            NewGround.Leave();
            Frame();
            NewGround.ShowQuestion();
            Frame();
            _coord.ExecutePlayerCommand("ui:leave_ground");
            Frame();
            CollectionAssert.AreEqual(new[] { true, false, true, false }, told);
        }

        /// <summary>It looks lower and stands farther off, comes back, and waits while the player turns the view.</summary>
        [Test]
        public void TheCamera_AimsLowerWhileTheCardIsThere()
        {
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var root = new GameObject("AimRoot");
            try
            {
                var at = new GameObject("Rig").transform;
                at.SetParent(root.transform, false);
                var made = new GameObject("Camera", typeof(Camera));
                made.transform.SetParent(root.transform, false);
                var rig = made.AddComponent<TacSim.Character.TacSimCameraRig>();
                (rig.ControlledCamera, rig.GroundVehicleTarget) = (made.GetComponent<Camera>(), at);
                rig.SetMode(TacSim.Character.CameraRigMode.GroundVehicleChase);
                (float Aim, float Far) After(int frames)
                {
                    for (int i = 0; i < frames; i++) typeof(TacSim.Character.TacSimCameraRig).GetMethod("UpdateGroundVehicleChase", hidden).Invoke(rig, new object[] { 0.1f });
                    return (((Vector3)typeof(TacSim.Character.TacSimCameraRig).GetMethod("Under", hidden).Invoke(rig, new object[] { Vector3.zero, Quaternion.identity, 100f })).y, (made.transform.position - at.position - Vector3.up * 3.1f).magnitude);
                }
                var rest = After(60);
                rig.AimLower = true;
                var low = After(60);
                Assert.AreEqual(rest.Far * 1.2f, low.Far, 0.1f);
                Assert.AreEqual((0f, -9f), (rest.Aim, Mathf.Round(low.Aim)), "it aims under the rig, by the distance");
                typeof(TacSim.Character.TacSimCameraRig).GetField("_rmbOrbitDragging", hidden).SetValue(rig, true);
                rig.AimLower = false;
                typeof(TacSim.Character.TacSimCameraRig).GetMethod("StepAim", hidden).Invoke(rig, new object[] { 10f });
                Assert.AreEqual(1f, (float)typeof(TacSim.Character.TacSimCameraRig).GetField("_lower", hidden).GetValue(rig), 0.01f, "it waits while the player turns the view");
                var back = After(60);
                Assert.AreEqual(0f, back.Aim, 0.1f);
                Assert.AreEqual(rest.Far, back.Far, 0.1f);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
#endif
