#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The frame of the ground: where its parts stand, that it is never there together with the older screen, its acts, keys and the step of the quest.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimGround NewGround => _coord.Hud.Ground;
        private Dictionary<TacSimGroundPlace, GroundStandIn> _standIns;

        /// <summary>One frame of the client.</summary>
        private void Frame(float seconds = 0.02f)
        {
            Time.unscaledTime += seconds;
            ScreenStage.AMoment();
            _coord.FollowGround();
            _coord.SyncMmorpgHudFramesForTests();
            _coord.Hud.LayOutChat();
            _coord.Hud.FollowHelm();
            _coord.Hud.FollowGround();
        }

        /// <param name="all">Boxes in every place, for the tests of the frame. Without it the parts that are there stand in theirs.</param>
        private void TheNewGround(JsonNode frame = null, double nowIc = 7_978, float width = 1600f, float height = 900f, bool all = true)
        {
            OnSiteWithTwoRigs(opens: false);
            _standIns = GroundStandIn.Fill(_coord.Hud, all);
            _coord.Hud.HudSizeForTests = new Vector2(width, height);
            Trade.Rigs.Clock.Clear();
            Trade.Rigs.Clock.Read(nowIc, 0);
            Gets("site.map", frame ?? TacSimGroundFrames.Site("rest"));
            Frame();
            Assert.IsTrue(NewGround.IsShown);
            _sent.Clear();
        }

        private bool IsOldGroundThere => Ground.IsSurfaceActionBarActive;

        // ---- Which of the two stands -------------------------------------------------------------------------

        /// <summary>While one part is missing the older screen stands whole. In no frame do both stand, or none.</summary>
        [Test]
        public void TheOlderScreenAndTheNewOne_AreNeverThereTogether()
        {
            OnSiteWithTwoRigs();
            void Check(bool isNew, string when)
            {
                Frame();
                Assert.AreEqual((isNew, !isNew), (NewGround.IsShown, IsOldGroundThere), when);
                Assert.AreEqual(isNew, _coord.Hud.TacticalOverview.StepsBack && _coord.Hud.TacticalBrackets.StepsBack && _coord.Hud.RigProgress.StepsBack, when);
                Assert.AreEqual("Surface Rig", _coord.Hud.ActiveActionBarContext, when);
            }
            Assert.AreEqual(12, System.Enum.GetValues(typeof(TacSimGroundPlace)).Length);
            Check(false, "no part");
            _standIns = GroundStandIn.Fill(_coord.Hud, all: true);
            Check(true, "all parts");
            for (int i = 0; i < 5; i++)
            {
                Gets("site.map", TacSimGroundFrames.Site(i % 2 == 0 ? "run" : "rest"));
                Assert.IsFalse(NewGround.IsShown && IsOldGroundThere);
                Check(true, $"frame {i}");
            }
            _coord.ExecutePlayerCommand("ui:leave_ground");
            Frame();
            Assert.IsFalse(NewGround.IsShown || IsOldGroundThere);
            Assert.IsFalse(_coord.Hud.TacticalOverview.StepsBack || _coord.Hud.RigProgress.StepsBack);
            Assert.IsTrue(_standIns.Values.All(part => !part.IsShown));
        }

        [Test]
        public void APartMissing_KeepsTheOlderScreen()
        {
            OnSiteWithTwoRigs();
            GroundStandIn.Fill(_coord.Hud, all: true);
            var parts = (Dictionary<TacSimGroundPlace, ITacSimGroundPart>)typeof(TacSimGround).GetField("_parts", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(NewGround);
            parts.Remove(TacSimGroundPlace.Hopper);
            Assert.IsFalse(NewGround.Stands);
            Frame();
            Assert.IsTrue(IsOldGroundThere && !NewGround.IsShown);
        }

        [Test]
        public void TheCleanView_AndANewSignIn_TakeAllOfItAway()
        {
            TheNewGround();
            _coord.Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Cinematic, save: false);
            try
            {
                Frame();
                Assert.IsFalse(NewGround.IsShown || IsOldGroundThere, "nor does the older one come back");
            }
            finally
            {
                _coord.Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Standard, save: false);
            }
            Frame();
            Assert.IsTrue(NewGround.IsShown);
            NewGround.Plans = true;
            _coord.ResetSessionState();
            _coord.Hud.ResetSessionState();
            Assert.IsFalse(NewGround.IsShown || NewGround.Plans || NewGround.Site != null);
            Assert.IsTrue(_standIns.Values.All(part => part.Resets == 1 && !part.IsShown));
        }

        // ---- The places --------------------------------------------------------------------------------------

        [TestCase(1600f, 900f)]
        [TestCase(2133f, 900f)]
        [TestCase(1810f, 1018f)]
        public void ThePlaces_AreThoseOfTheFrame(float width, float height)
        {
            TheNewGround(width: width, height: height);
            Assert.AreEqual(new Rect(24f, 99f, 420f, 110f), NewGround.PlaceOf(TacSimGround.CardBox));
            Assert.AreEqual(new Rect(24f, 217f, 420f, height - 326f - 217f), NewGround.PlaceOf(TacSimGround.MapBox), "down to the log");
            Assert.AreEqual(new Rect(width - 404f, 124f, 380f, height - 144f), NewGround.PlaceOf(TacSimGround.ColumnBox));
            var foot = NewGround.PlaceOf(TacSimGround.FootBox);
            Assert.AreEqual((TacSimSlotBar.LeftOn(width), 720f, height - 20f), (foot.x, foot.width, foot.yMax));
            Assert.AreEqual(56f + 8f + TacSimGoesOnLine.WithSentence, foot.height);
            Assert.Less(foot.xMax, width - 404f - 15f, "nothing lies on the column");
            Assert.GreaterOrEqual(foot.xMin, TacSimFrameLayout.RightAreaLeft);
            Assert.AreEqual(56f, _standIns[TacSimGroundPlace.Slots].At.height);
            Assert.AreEqual(foot.height - 56f, _standIns[TacSimGroundPlace.Slots].At.y, "the slots are at the foot");
            Assert.AreEqual(0f, _standIns[TacSimGroundPlace.GoesOn].At.y);
        }

        [Test]
        public void WithTheLogOpen_TheMapIsLower()
        {
            TheNewGround();
            Assert.AreEqual(357f, NewGround.PlaceOf(TacSimGround.MapBox).height);
            _coord.Hud.ToggleCommsExpanded();
            Frame();
            Assert.AreEqual(900f - _coord.Hud.LogTop - 6f - 217f, NewGround.PlaceOf(TacSimGround.MapBox).height);
            Assert.AreEqual(227f, NewGround.PlaceOf(TacSimGround.MapBox).height);
        }

        /// <summary>The readings give up their room first, then the hopper, and then the column scrolls. What is left goes to the readings.</summary>
        [Test]
        public void TheColumn_TakesFromTheReadingsFirst()
        {
            TheNewGround();
            GroundStandIn Part(TacSimGroundPlace where) => _standIns[where];
            void Draws() { NewGround.Touch(); Frame(); }
            float Foot() => Part(TacSimGroundPlace.Hopper).At.yMax;
            Assert.AreEqual(756f, Foot(), "50, 68, 130, the readings and 162 with 8 between them");
            Assert.AreEqual(756f - 50f - 68f - 130f - 162f - 32f, Part(TacSimGroundPlace.Readings).At.height);

            // Four chips and a high card.
            Part(TacSimGroundPlace.Chips).HighNow = () => 142f;
            Part(TacSimGroundPlace.Card).HighNow = () => 230f;
            Draws();
            Assert.AreEqual((190f, 756f), (Part(TacSimGroundPlace.Readings).At.height, Foot()));
            Assert.AreEqual(756f - 50f - 142f - 230f - 190f - 32f, Part(TacSimGroundPlace.Hopper).At.height, "then the hopper");
            Part(TacSimGroundPlace.Card).HighNow = () => 400f;
            Draws();
            Assert.AreEqual((190f, 66f), (Part(TacSimGroundPlace.Readings).At.height, Part(TacSimGroundPlace.Hopper).At.height));
            Assert.Greater(Foot(), 756f, "and then it scrolls whole");

            // A part with nothing to say is not there, and leaves no gap.
            Part(TacSimGroundPlace.Chips).HighNow = () => 0f;
            Part(TacSimGroundPlace.Card).HighNow = () => 130f;
            Draws();
            Assert.IsFalse(Part(TacSimGroundPlace.Chips).IsShown);
            Assert.AreEqual(58f, Part(TacSimGroundPlace.Card).At.y);
        }

        [Test]
        public void TheFormOfAPlan_StandsInPlaceOfReadingsAndHopper_AndEscClosesIt()
        {
            TheNewGround();
            Assert.IsFalse(_standIns[TacSimGroundPlace.Plan].IsShown);
            NewGround.Plans = true;
            Frame();
            Assert.IsTrue(_standIns[TacSimGroundPlace.Plan].IsShown && _standIns[TacSimGroundPlace.Chips].IsShown && _standIns[TacSimGroundPlace.Card].IsShown);
            Assert.IsFalse(_standIns[TacSimGroundPlace.Readings].IsShown || _standIns[TacSimGroundPlace.Hopper].IsShown);
            Assert.AreEqual(756f, _standIns[TacSimGroundPlace.Plan].At.yMax, "it grows");
            var card = (TacSimRigCard)NewGround.PartOf(TacSimGroundPlace.RigCard);
            card.PressPosture();
            StringAssert.StartsWith("WITH NOBODY AT THE CONTROLS", card.Shown);
            _coord.Hud.HandleEscape();
            Assert.IsTrue(NewGround.Plans && card.Shown.Length == 0, "a list that is open comes first");
            _coord.Hud.HandleEscape();
            Assert.IsFalse(NewGround.Plans);
            Frame();
            Assert.IsTrue(_standIns[TacSimGroundPlace.Readings].IsShown);
        }

        /// <summary>The rig and its map are seen beside a window of the right area. The column and the foot would be covered, so they go whole.</summary>
        [Test]
        public void AWindowOfTheRightArea_TakesColumnAndFoot_AndNeverTheLeft()
        {
            TheNewGround();
            var hud = _coord.Hud;
            bool IsSeen(string box) => hud.Room.Named(box).GetComponent<CanvasGroup>() is not { } group || group == null || group.alpha > 0f;
            void Check(bool seen, string when)
            {
                hud.Room.Arrange(new Vector2(1600f, 900f), writes: false);
                CollectionAssert.AreEqual(new[] { true, true, seen, seen }, new[] { TacSimGround.CardBox, TacSimGround.MapBox, TacSimGround.ColumnBox, TacSimGround.FootBox }.Select(IsSeen), when);
            }
            Check(true, "no window");
            hud.QuestJournal.ToggleOpen();
            Check(false, "the Journal");
            NewGround.Plans = true;
            hud.HandleEscape();
            Assert.IsTrue(NewGround.Plans && !hud.QuestJournal.IsOpen, "the window in front closes first");
            Check(true, "after it");
        }

        // ---- Keys --------------------------------------------------------------------------------------------

        [Test]
        public void TheNumberKeys_GoToTheSlotsAlone()
        {
            TheNewGround();
            for (int key = 0; key < 9; key++) Assert.AreEqual(key < 6, _coord.Hud.TriggerContextActionSlot(key), $"{key + 1}");
            CollectionAssert.AreEqual(Enumerable.Range(1, 9), _standIns[TacSimGroundPlace.Slots].Keys);
            CollectionAssert.IsEmpty(_sent, "7 is no flight and 8 no way to the bay any more");
        }

        // ---- The acts ----------------------------------------------------------------------------------------

        private static JsonNode RigWith(JsonNode frame, string key, string value)
        {
            frame.Rig()[key] = JsonNode.Parse(value);
            return frame;
        }

        private void Maps2(JsonNode frame)
        {
            Gets("site.map", frame);
            Frame();
        }

        [Test]
        public void EachAct_SendsItsLine()
        {
            TheNewGround();
            var row = NewGround.Site.RowOf("M167");
            var acts = new (TacSimAct Act, string Line)[]
            {
                (NewGround.Scan, "+tv/1 scan go"), (NewGround.Sound, "+tv/1 sound go"), (NewGround.SoundQuietly, "+tv/1 sound quiet go"), (NewGround.Mine, "+tv/1 mine metals go"), (NewGround.Home, "+tv/1 recover go"),
                (NewGround.DriveTo(row), "+tv/1 drive M167 go"), (NewGround.Posture("guard"), "+tv/1 posture guard"),
            };
            foreach (var (act, line) in acts) Assert.AreEqual((line, (string)null), (act.Command, act.Reason), act.Id);
            Assert.AreEqual("Mine metal ore", NewGround.Mine.Label);
            Assert.IsNull(NewGround.DriveTo(NewGround.Site.RowOf("M165")), "the rig stands there");
            Assert.AreEqual(((string)null, "in the bay"), (NewGround.Unload.Command, NewGround.Unload.Reason));
            Assert.AreEqual(((string)null, "the hopper is empty"), (NewGround.Dump.Command, NewGround.Dump.Reason));
            Assert.IsNull(NewGround.Deeper);
            CollectionAssert.AllItemsAreUnique(acts.Select(one => one.Act.Id).ToList());

            NewGround.Acts.Press(NewGround.Scan);
            CollectionAssert.AreEqual(new[] { "+tv/1 scan go" }, _sent);
            Assert.IsTrue(NewGround.Acts.IsOut(NewGround.Scan));
            Status(1, "out");
            Assert.IsFalse(NewGround.Acts.IsOut(NewGround.Scan), "the server has said something of this rig");
        }

        [Test]
        public void TheDump_TakesASecondPress_AndFallsBackWhenTheLoadIsAnother()
        {
            var frame = RigWith(TacSimGroundFrames.Site("ended"), "hopper_kg", "5000");
            TheNewGround(frame);
            Assert.AreEqual("empties 5 t onto the site. It cannot be taken back.", NewGround.Dump.Names, "nobody told a worth");
            NewGround.Acts.Press(NewGround.Dump);
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(NewGround.Acts.IsArmed(NewGround.Dump));
            Maps2(RigWith(frame, "hopper_kg", "7000"));
            Assert.IsFalse(NewGround.Acts.IsArmed(NewGround.Dump));
            NewGround.Acts.Press(NewGround.Dump);
            NewGround.Acts.Press(NewGround.Dump);
            CollectionAssert.AreEqual(new[] { "+tv/1 dump go" }, _sent);
            Maps2(TacSimGroundFrames.Trial("ask"));
            Assert.AreEqual("5 t, about 855 cr. It cannot be taken back.", NewGround.Dump.Names);
            Maps2(RigWith(TacSimGroundFrames.Trial("ask"), "hopper_kg", "null"));
            StringAssert.DoesNotContain("0", NewGround.Dump.Names, "unknown is not 0");
        }

        /// <summary>What takes the drill away is the rule of the server: a claim does not, and 1 or 2 t of room do not for a run.</summary>
        [Test]
        public void Mine_IsOffForItsReason_AndNeverByAClaim()
        {
            TheNewGround();
            string Why(JsonNode frame)
            {
                Maps2(frame);
                return NewGround.Mine.Reason;
            }
            JsonNode Rest() => TacSimGroundFrames.Site("rest");
            var claimed = Rest();
            claimed["site"]["claims"] = JsonNode.Parse(@"[{ ""letter"": ""M"", ""state"": ""held"", ""holder"": ""Aster"", ""yours"": false }]");
            Assert.IsNull(Why(claimed));
            Assert.IsNull(Why(RigWith(Rest(), "hopper_kg", "10000")));
            Assert.AreEqual(2, NewGround.LittleRoomT);
            StringAssert.StartsWith("The hopper has less than 1 t", Why(RigWith(Rest(), "hopper_kg", "11500")));
            var noHold = Rest();
            noHold["site"]["hold"] = JsonNode.Parse(@"{ ""room_t"": 0 }");
            Assert.AreEqual(TacSimGroundWords.HoldHasNoRoom(NewGround.ShipName), Why(noHold));
            Assert.AreEqual("The charge is 0%. The drill needs some.", Why(RigWith(Rest(), "charge_pct", "0")));
            Assert.IsNull(Why(RigWith(Rest(), "charge_pct", "null")), "unknown takes nothing away");
            Assert.AreEqual("M165 is worked out.", Why(TacSimGroundFrames.Site("ended")));
            StringAssert.Contains("is barren: nothing to mine here.", Why(RigWith(Rest(), "ores", "[]")));
            Assert.AreEqual("Pick an ore.", Why(RigWith(Rest(), "ores", @"[""carbon"", ""volatiles""]")));
            Assert.AreEqual("Mine", NewGround.Mine.Label);
            NewGround.PickOre("carbon");
            Assert.AreEqual(("Mine carbon ore", "+tv/1 mine carbon go"), (NewGround.Mine.Label, NewGround.Mine.Command));
            Assert.IsNull(Why(RigWith(Rest(), "ores", @"[""carbon""]")));
            Assert.AreEqual("+tv/1 mine carbon go", NewGround.Mine.Command, "its only ore");
            // A pocket that nobody of this player has read is cored, with the ore of the open tab.
            Assert.IsNull(Why(RigWith(Rest(), "ores", "null")));
            Assert.AreEqual(("Core", "+tv/1 mine metals go"), (NewGround.Mine.Label, NewGround.Mine.Command));
            var little = RigWith(Rest(), "ores", "null");
            StringAssert.StartsWith("3 t of room needed to core an unread pocket", Why(RigWith(little, "hopper_kg", "10000")));
        }

        [Test]
        public void GoDeeper_IsTheLineOfTheServer_WithOnePress_AndHasNoPercentWhenNoneHolds()
        {
            TheNewGround(TacSimGroundFrames.Trial("ask"), 2_000_000);
            Assert.IsTrue(NewGround.AsksNow);
            Assert.AreEqual(("+tv/1 mine metals at=N241:5 go", (string)null, "82%"), (NewGround.Deeper.Command, NewGround.Deeper.Names, NewGround.Risk));
            NewGround.Acts.Press(NewGround.Deeper);
            CollectionAssert.AreEqual(new[] { "+tv/1 mine metals at=N241:5 go" }, _sent);
            var frame = TacSimGroundFrames.Trial("ask");
            frame["site"]["hold"] = JsonNode.Parse(@"{ ""room_t"": 2 }");
            Maps2(frame);
            Assert.AreEqual(((string)null, TacSimGroundWords.HoldHasNoRoom(NewGround.ShipName)), (NewGround.Deeper.Command, NewGround.Deeper.Reason));
            var since = TacSimGroundFrames.Trial("ask");
            (since.Rig()["ask"]["yes"], since.Rig()["ask"]["question"]) = (JsonNode.Null, JsonNode.FromString("Someone else has drilled here since."));
            Maps2(since);
            Assert.AreEqual(((string)null, "Someone else has drilled here since.", (string)null), (NewGround.Deeper.Command, NewGround.Deeper.Reason, NewGround.Risk));
        }

        /// <summary>The question that was put aside comes back with the next core, and by the press.</summary>
        [Test]
        public void LeaveIt_HoldsForThisQuestionAlone()
        {
            TheNewGround(TacSimGroundFrames.Trial("ask"), 2_000_000);
            _coord.Hud.HandleEscape();
            Assert.IsTrue(NewGround.AsksNow, "Esc is no answer");
            _coord.Hud.PanelBar.Menu.SetOpen(false);
            NewGround.Acts.Press(NewGround.LeaveIt);
            Assert.AreEqual((false, true), (NewGround.AsksNow, NewGround.HasLeft));
            Maps2(TacSimGroundFrames.Trial("ask"));
            Assert.IsFalse(NewGround.AsksNow);
            NewGround.Acts.Press(NewGround.ShowTheQuestion);
            Assert.IsTrue(NewGround.AsksNow);
            NewGround.Leave();
            var next = TacSimGroundFrames.Trial("ask");
            next.Rig()["ask"]["yes"] = JsonNode.FromString("+tv/1 mine metals at=N241:8 go");
            Maps2(next);
            Assert.IsTrue(NewGround.AsksNow, "the next core asks anew");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void WhatTheRigDoes_TakesActsAway_ByTheRuleOfTheServer()
        {
            TheNewGround(TacSimGroundFrames.Site("run"));
            Assert.AreEqual((TacSimGroundWords.RunHolds, TacSimGroundWords.RunHolds, (string)null, (string)null, (string)null), (NewGround.Home.Reason, NewGround.DriveTo(NewGround.Site.RowOf("M167")).Reason, NewGround.Scan.Reason, NewGround.Sound.Reason, NewGround.Stop.Reason));
            Assert.AreEqual("+tv/1 mine stop", NewGround.Stop.Command);
            Maps2(TacSimGroundFrames.Site("plan"));
            foreach (var act in new[] { NewGround.Scan, NewGround.Mine, NewGround.Stop, NewGround.Dump, NewGround.PlanForm }) Assert.AreEqual(TacSimGroundWords.PlanHolds, act.Reason, act.Id);
            Assert.AreEqual(("+tv/1 plan clear", "Clear the plan"), (NewGround.ClearPlan.Command, NewGround.ClearPlan.Label));
        }

        /// <summary>What the server says against an act stands whole until the next press.</summary>
        [Test]
        public void ARefusal_IsKeptForItsAct()
        {
            TheNewGround();
            NewGround.Acts.Press(NewGround.Mine);
            _server.Deliver("sys", @"[{ ""text"": ""That block is under claim."", ""tag"": ""error"" }]");
            _server.Client.PumpMainThread();
            Assert.AreEqual("That block is under claim.", NewGround.Refusals.Of(TacSimGround.MineId));
            NewGround.Acts.Press(NewGround.Scan);
            Assert.IsNull(NewGround.Refusals.Of(TacSimGround.MineId));
        }

        // ---- The step of the quest --------------------------------------------------------------------------

        private void Quest(int met) => _coord.Hud.QuestJournal.ApplyQuestsPanel(TacSimPreflightAndPadTests.PanelOf(TacSimPreflightAndPadTests.Mining, met));

        /// <summary>One act has the diamond, or the step stands as the one amber button, and never both.</summary>
        [Test]
        public void TheStepOfTheQuest_IsInSight_OrStandsByItself()
        {
            TheNewGround();
            Quest(0);
            Frame();
            Assert.AreEqual(TacSimGround.ScanId, NewGround.StepId);
            Assert.IsTrue(NewGround.Scan.IsOfQuest && !NewGround.Sound.IsOfQuest && NewGround.StepAct == null);
            // The step is about carbon, and the tab shows metals.
            Quest(2);
            Gets("site.map", Carbon());
            Stage.SetOreFamilyFilter("metals");
            Gets("site.map", TacSimGroundFrames.Site("rest"));
            Frame();
            Assert.AreEqual(TacSimPadStep.Drive, NewGround.Step.Value.Step);
            Assert.IsNull(NewGround.StepId);
            Assert.AreEqual((TacSimKitKind.Quest, "+tv/1 drive M169 go"), (NewGround.StepAct.Kind, NewGround.StepAct.Command));
            Stage.SetOreFamilyFilter("carbon");
            Gets("site.map", Carbon());
            Frame();
            Assert.AreEqual(TacSimGround.DriveId + "M169", NewGround.StepId);
            Assert.IsNull(NewGround.StepAct);
            Assert.IsTrue(NewGround.DriveTo(NewGround.Site.RowOf("M169")).IsOfQuest);
            // A rig that asks holds the player, and no step leads away.
            var asks = Carbon();
            asks.Rig()["ask"] = TacSimGroundFrames.Trial("ask").Rig()["ask"];
            Maps2(asks);
            Assert.IsTrue(NewGround.AsksNow && NewGround.Step == null && NewGround.StepAct == null);

            JsonNode Carbon()
            {
                var frame = TacSimGroundFrames.Site("rest");
                frame["site"]["family_word"] = JsonNode.FromString("carbon");
                frame["site"]["readings"] = JsonNode.Parse(@"[{ ""target"": ""M169"", ""cell"": [26, 22], ""m"": 80, ""dir"": ""E"", ""family"": ""carbon"", ""grade"": ""fair"", ""grade_low"": ""fair"", ""text"": ""M169 fair carbon feedstock"" }]");
                return frame;
            }
        }

        /// <summary>
        /// The step, the row and slot 3 say the same of a pocket that is worked out: no step leads to it, and none stands on an act that is off.
        /// </summary>
        [Test]
        public void TheStepOfTheQuest_PassesAPocketThatIsWorkedOut()
        {
            TheNewGround();
            Quest(2);
            JsonNode Ended(bool isBeside, bool isAllOut = false)
            {
                var frame = TacSimGroundFrames.Site("ended");
                frame["site"]["family_word"] = JsonNode.FromString("carbon");
                if (isBeside) frame.Rig()["cell"] = JsonNode.Parse("[30, 22]");
                foreach (var row in frame["site"]["readings"].AsArray().Where(_ => isAllOut)) row["worked_out"] = JsonNode.FromBool(true);
                return frame;
            }
            Stage.SetOreFamilyFilter("carbon");
            foreach (bool isBeside in new[] { false, true })
            {
                Gets("site.map", Ended(isBeside));
                Frame();
                Assert.IsTrue(NewGround.Site.RowOf("M165").IsWorkedOut);
                Assert.AreEqual(("+tv/1 drive M167 go", TacSimGround.DriveId + "M167"), (NewGround.Step.Value.Command, NewGround.StepId));
                Assert.IsNotNull(NewGround.DriveTo(NewGround.Site.RowOf("M167")).Command, "the act with the diamond is on");
            }
            Gets("site.map", Ended(false, isAllOut: true));
            Frame();
            Assert.AreEqual(("Drive On and Sound", "+tv/1 drive ne 300 go"), (NewGround.Step.Value.Label, NewGround.StepAct.Command));
        }

        /// <summary>Posture and place come from a section of their own, and its answer draws the screen.</summary>
        [Test]
        public void ThePosture_IsDrawnWhenItsAnswerComes()
        {
            TheNewGround();
            var card = _standIns[TacSimGroundPlace.Card];
            (string, int) After(System.Action then)
            {
                int was = card.Draws;
                then();
                Follow();
                Frame();
                return (NewGround.PostureOf(1), card.Draws - was);
            }
            void Says(string posture)
            {
                _server.Frames["port.operations"]["rigs"] = ClaimsFeed.RigsAt(("OWP-TV-01", "ground"));
                _server.Frames["port.operations"]["rigs"]["rows"][0]["posture"] = JsonNode.FromString(posture);
                _coord.Hud.Overlays.AskForRigsAgain();
            }
            After(() => Says("return"));
            Assert.AreEqual(("return", 0), After(() => { }));
            Assert.AreEqual(("hold", 1), After(() => Says("hold")));
            Assert.AreEqual(("hold", 0), After(() => { }), "once");
        }

        [Test]
        public void AFindOnItsCard_HasNoBannerOverTheScreen()
        {
            TheNewGround(TacSimGroundFrames.Trial("ask"), 2_000_000);
            Assert.IsTrue(NewGround.ShowsFind("SEALED CRATE"));
            Assert.IsFalse(NewGround.ShowsFind("FLIGHT RECORDER"), "that of another rig");
            NewGround.Leave();
            Assert.IsFalse(NewGround.ShowsFind("SEALED CRATE"));
        }

        /// <summary>The rows of the tab before cannot be driven to while the new ones are on their way.</summary>
        [Test]
        public void OldRows_TakeNoDrive()
        {
            TheNewGround();
            _coord.ExecutePlayerCommand("surface:family:carbon");
            Frame();
            Assert.IsTrue(NewGround.IsOfAnotherPick);
            Assert.AreEqual("The map is being read.", NewGround.DriveTo(NewGround.Site.RowOf("M167")).Reason);
        }

        [Test]
        public void TheWholeSite_IsAskedForWhileItIsShown()
        {
            TheNewGround();
            Asks();
            NewGround.ShowsWhole = true;
            CollectionAssert.AreEqual(new[] { "site 1 metals" }, Asks());
            Status(1, "out");
            CollectionAssert.AreEquivalent(new[] { "drive 1 metals", "site 1 metals" }, Asks());
            NewGround.ShowsWhole = false;
            Status(1, "out");
            CollectionAssert.AreEqual(new[] { "drive 1 metals" }, Asks());
        }
    }
}
#endif
