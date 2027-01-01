#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The quest in one line on the ground, and its next step as the one amber button where nothing in sight does it.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimQuestLine QuestLine => (TacSimQuestLine)NewGround.PartOf(TacSimGroundPlace.QuestLine);
        private TacSimQuestJournal Tracked => _coord.Hud.QuestJournal;

        /// <summary>The ground with its real right column. The places of other lanes have boxes.</summary>
        private void TheColumnOf(JsonNode frame = null, double nowIc = 7_978) => TheNewGround(frame, nowIc, all: false);

        private void HasQuest(JsonNode quest, string tab = null)
        {
            Gets("tacsim.quests", QuestFrames.Frame(quest == null ? null : new[] { quest }, null, QuestFrames.TourUpTo(4)));
            // The quest opens its own tab once.
            _coord.SyncMmorpgHudFramesForTests();
            if (tab != null) Stage.SetOreFamilyFilter(tab);
            Frame();
        }

        private static JsonNode Mines(int recorded, int ready = 0) => QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, recorded, ready);

        private static JsonNode CarbonHere(string here = null)
        {
            var frame = TacSimGroundFrames.Site("rest");
            (frame["site"]["family"], frame["site"]["family_word"]) = (JsonNode.FromString("carbon feedstock"), JsonNode.FromString("carbon"));
            string cell = here == null ? "[26, 22]" : "[18, 22]";
            frame["site"]["readings"] = JsonNode.Parse($@"[{{ ""target"": ""M169"", ""cell"": {cell}, ""m"": {(here == null ? 80 : 0)}, ""dir"": ""E"", ""family"": ""carbon"", ""grade"": ""fair"", ""grade_low"": ""fair"", ""text"": ""M169 fair carbon feedstock"" }}]");
            if (here != null) frame.Rig()["ores"] = JsonNode.Parse(@"[""carbon""]");
            return frame;
        }

        [Test]
        public void TheLine_SaysTheQuestItsStepAndTheCount_AndOpensItsPage()
        {
            TheColumnOf();
            Assert.IsFalse(NewGround.IsShown && QuestLine.Words.Length > 0, "no quest, no line");
            var quest = Mines(2);
            quest["checkpoints"].AsArray()[2]["progress"] = JsonNode.Parse(@"{ ""have"": 0, ""need"": 1, ""pending"": 0, ""left"": 1 }");
            HasQuest(quest, "carbon");
            var step = quest["checkpoints"].AsArray()[2];
            quest["title"] = JsonNode.FromString("Ore");
            HasQuest(quest, "carbon");
            (string, string, string)? line = Tracked.GroundLine;
            Assert.AreEqual(("Ore", quest.Str("next_step"), "0 of 1 t mined"), line);
            Assert.AreEqual($"Ore · {quest.Str("next_step")} · 0 of 1 t mined", QuestLine.Words.Split('\n')[0]);
            Assert.AreEqual(step.Str("title"), quest.Str("next_step"));
            CollectionAssert.IsEmpty(_sent);
            QuestLine.Line.onClick.Invoke();
            Assert.IsTrue(Tracked.IsQuestDialogOpen && Tracked.DialogQuestKey == quest.Str("key"));
            CollectionAssert.IsEmpty(_sent);
        }

        /// <summary>It is high for two lines. The step gives way, and the count never does.</summary>
        [Test]
        public void ALongStep_IsCut_AndTheCountStands()
        {
            TheColumnOf();
            var quest = Mines(2);
            quest["next_step"] = JsonNode.FromString("Mine at least one tonne of carbon ore on the surface of Ceres with the rig in the bay of your own ship and bring all of it home again");
            quest["checkpoints"].AsArray()[2]["progress"] = JsonNode.Parse(@"{ ""have"": 0, ""need"": 1, ""pending"": 0, ""left"": 1 }");
            HasQuest(quest, "carbon");
            for (int letters = 1; letters < 12; letters++)
            {
                quest["title"] = JsonNode.FromString(new string('A', letters));
                HasQuest(quest, "carbon");
                string line = QuestLine.Words.Split('\n')[0];
                StringAssert.StartsWith($"{quest.Str("title")} · Mine at least", line);
                StringAssert.EndsWith("… · 0 of 1 t mined", line);
                StringAssert.Contains(line.Substring(letters + 3, line.IndexOf('…') - letters - 3) + " ", quest.Str("next_step"), "between two words");
            }
            Assert.AreEqual(0f, QuestLine.High(380f) % 1f);
            Assert.LessOrEqual(QuestLine.High(380f), TacSimQuestLine.LineHigh + TacSimQuestLine.StepHigh);
        }

        [Test]
        public void WithoutACard_ThereIsNoLine_AndTheColumnMovesUp()
        {
            TheColumnOf();
            HasQuest(Mines(0));
            var chips = (RectTransform)_coord.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == TacSimRigChips.Name);
            Assert.AreEqual(-58f, chips.offsetMax.y, "the line, and 8 under it");
            Tracked.PutTrackerAway();
            Frame();
            Assert.AreEqual(0f, chips.offsetMax.y);
            Tracked.TrackQuest(Mines(0).Str("key"));
            Frame();
            Assert.AreEqual(-58f, chips.offsetMax.y);
            Assert.IsFalse(Tracked.IsTrackerVisible, "the full card stays away");
            _coord.ResetSessionState();
            _coord.Hud.ResetSessionState();
            Assert.AreEqual(string.Empty, QuestLine.Words);
        }

        /// <summary>The step is about carbon, and the open tab shows metals. Its button goes as soon as a row in sight does it.</summary>
        [Test]
        public void AStepThatNothingInSightDoes_StandsUnderTheLine()
        {
            TheColumnOf();
            HasQuest(Mines(2));
            Gets("site.map", CarbonHere());
            Stage.SetOreFamilyFilter("metals");
            Gets("site.map", TacSimGroundFrames.Site("rest"));
            Frame();
            StringAssert.Contains("[Drive to M169]", QuestLine.Words);
            Assert.AreEqual(TacSimQuestLine.LineHigh + TacSimQuestLine.StepHigh, QuestLine.High(380f));
            Assert.AreEqual(1, AmberButtons);
            QuestLine.StepButtonForTests.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+tv/1 drive M169 go" }, _sent);
            Frame();
            StringAssert.Contains("[Sent]", QuestLine.Words);
            // The next order of the quest is another one, and is not on its way.
            Gets("site.map", FartherCarbon());
            Frame();
            StringAssert.Contains("[Drive to M200]", QuestLine.Words);
            Stage.SetOreFamilyFilter("carbon");
            Gets("site.map", CarbonHere());
            Frame();
            StringAssert.DoesNotContain("[", QuestLine.Words);
            Assert.AreEqual(0, AmberButtons);
        }

        private static JsonNode FartherCarbon() => JsonNode.Parse(CarbonHere().ToJson().Replace("M169", "M200"));

        [Test]
        public void AStepOfAnotherRig_SaysOfWhich()
        {
            TheRigsAre((1, "out"), (2, "out"));
            var frame = WithRigs(TacSimGroundFrames.Site("rest"), 2);
            frame.Rig()["doing"] = JsonNode.Null;
            Maps2(frame);
            HasQuest(Mines(0), "metals");
            Assert.AreEqual(TacSimGround.ScanId, NewGround.StepId);
            StringAssert.DoesNotContain("[", QuestLine.Words, "slot 1 has the diamond");
            // The rig of the step is the one on the map that it was read for. The player looks at the other one.
            NewGround.Acts.Press(NewGround.Pick(2));
            Frame();
            Assert.IsNull(NewGround.StepId);
            CollectionAssert.AreEqual(new[] { "[Scan site]", "for rig 1" }, QuestLine.Words.Split('\n').Skip(1));
            QuestLine.StepButtonForTests.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+tv/1 scan go" }, _sent);
        }

        private static readonly (string Pack, string Entry)[] EveryQuest = QuestFrames.All.ToArray();

        /// <summary>How many buttons of the screen are filled or lined in amber.</summary>
        private int AmberButtons
        {
            get
            {
                int count = QuestLine.StepButtonForTests.Says.Length > 0 && QuestLine.StepButtonForTests.Kind is TacSimKitKind.Quest or TacSimKitKind.Way ? 1 : 0;
                var acts = new List<TacSimAct> { NewGround.Scan, NewGround.Sound, NewGround.SoundQuietly, NewGround.Mine, NewGround.Deeper, NewGround.Home, NewGround.Launch, NewGround.Unload, NewGround.Dump, NewGround.Stop, NewGround.PlanForm, NewGround.ClearPlan };
                acts.AddRange((TacSimReadings.Of(NewGround)?.Rows ?? new List<TacSimReadings.Row>()).Select(row => row.Act));
                return count + acts.Count(act => act != null && act.Kind is TacSimKitKind.Quest or TacSimKitKind.Way);
            }
        }

        private int Diamonds => new[] { NewGround.Scan, NewGround.Sound, NewGround.Mine, NewGround.Home }.Concat(TacSimReadings.Of(NewGround).Rows.Select(row => row.Act)).Count(act => act?.IsOfQuest == true);

        /// <summary>Every quest at each of its steps, on both sites, with a question and without one.</summary>
        [Test]
        public void OneAmberButtonAtMost_ForEveryQuestAtEveryStep()
        {
            TheColumnOf();
            int buttons = 0, diamonds = 0;
            foreach (var (pack, entry) in EveryQuest)
            {
                int steps = QuestFrames.InHand(pack, entry, 0)["checkpoints"].AsArray().Count;
                for (int recorded = 0; recorded <= steps; recorded++)
                    foreach (int ready in new[] { 0, 1 }.Where(ready => recorded + ready <= steps))
                        foreach (string map in new[] { "rest", "here", "ask", "left" })
                        {
                            var frame = map == "rest" ? TacSimGroundFrames.Site("rest") : map == "here" ? CarbonHere("M169") : TacSimGroundFrames.Trial("ask");
                            HasQuest(QuestFrames.InHand(pack, entry, recorded, ready));
                            Stage.SetOreFamilyFilter(frame["site"].Str("family_word"));
                            Gets("site.map", frame);
                            if (map == "ask") NewGround.ShowQuestion();
                            if (map == "left") NewGround.Leave();
                            Frame();
                            string at = $"{entry} {recorded}+{ready} {map}";
                            Assert.AreEqual(map == "ask", NewGround.AsksNow, at);
                            Assert.LessOrEqual(AmberButtons, 1, at);
                            Assert.LessOrEqual(Diamonds, 1, at);
                            if (map == "ask") Assert.AreEqual((0, 0), (AmberButtons, Diamonds), at);
                            buttons += AmberButtons;
                            diamonds += Diamonds;
                        }
            }
            Assert.Greater(buttons, 0);
            Assert.Greater(diamonds, 0, "both ways were met");
        }

        /// <summary>`Turn in` and `Verify` of the full card stand here too, in their own look, and come before the order of a rig.</summary>
        [Test]
        public void VerifyAndTurnIn_KeepTheirOwnKind()
        {
            TheColumnOf();
            int steps = Mines(0)["checkpoints"].AsArray().Count;
            HasQuest(Mines(steps - 1, ready: 1), "metals");
            Assert.AreEqual(("Verify", TacSimKitKind.Ready), (Tracked.ShownCard.Main.Label, Tracked.ShownCard.Main.Kind), "the last step: it only has to be recorded and handed in");
            StringAssert.Contains("[Verify]", QuestLine.Words);
            Assert.AreEqual((TacSimKitKind.Ready, 0), (QuestLine.StepButtonForTests.Kind, AmberButtons));
            // The rig that is still out is another one than the picked one, so its way home would stand here as a button of its own.
            Maps2(WithRigs(TacSimGroundFrames.Site("rest"), 2));
            NewGround.Acts.Press(NewGround.Pick(2));
            Frame();
            Assert.AreEqual("+tv/1 recover go", NewGround.StepAct?.Command);
            StringAssert.Contains("[Verify]", QuestLine.Words, "as on the full card");
            NewGround.Acts.Press(NewGround.Pick(1));
            // In the middle of a quest it is the way on, and amber. Then it waits for an answer to the drill.
            var middle = QuestFrames.InHand(QuestFrames.Port, QuestFrames.Movers, 0, 1);
            middle["can_check_now"] = JsonNode.FromBool(true);
            HasQuest(middle, "metals");
            Assert.AreEqual(("Verify", TacSimKitKind.Way), (Tracked.ShownCard.Main.Label, Tracked.ShownCard.Main.Kind));
            StringAssert.Contains("[Verify]", QuestLine.Words);
            Assert.AreEqual(1, AmberButtons);
            Maps2(TacSimGroundFrames.Trial("ask"));
            StringAssert.DoesNotContain("[", QuestLine.Words);
            HasQuest(QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, steps, isTakerHere: true), "metals");
            StringAssert.Contains("[Turn in]", QuestLine.Words);
            Assert.AreEqual((TacSimKitKind.Ready, 0), (QuestLine.StepButtonForTests.Kind, AmberButtons));
        }

        /// <summary>While a rig works the rule has no act, and the line stands alone.</summary>
        [Test]
        public void WhileARigWorks_NoStepStandsThere()
        {
            TheColumnOf(TacSimGroundFrames.Site("run"));
            HasQuest(Mines(2), "metals");
            Assert.IsNull(NewGround.Step);
            StringAssert.DoesNotContain("[", QuestLine.Words);
            Assert.AreEqual(TacSimQuestLine.LineHigh, QuestLine.High(380f));
        }
    }
}
#endif
