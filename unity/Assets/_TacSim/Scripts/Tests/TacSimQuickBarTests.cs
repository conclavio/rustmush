using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The acts on the keys 1 to 9 while the player walks, and the strip that has the same words at the helm.</summary>
    [TestFixture]
    internal sealed class TacSimQuickBarTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("QuickBar", typeof(RectTransform));

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private TacSimQuickBar Bar(params TacSimQuickSlot[] slots)
        {
            var bar = new TacSimQuickBar(_root.transform, null);
            foreach (var slot in slots) bar.Add(slot);
            bar.LayOut(1600f);
            return bar;
        }

        private static TacSimQuickSlot Slot(string word, TacSimQuickTone tone = TacSimQuickTone.Plain, bool quest = false) =>
            new TacSimQuickSlot { Word = word, Press = () => { }, Command = "look", Tone = tone, IsQuest = quest };

        private static Rect PlaceOf(RectTransform one) => Rect.MinMaxRect(one.offsetMin.x, one.offsetMin.y, one.offsetMax.x, one.offsetMax.y);
        private static List<Button> Entries(TacSimQuickBar bar) => bar.Root.GetComponentsInChildren<Button>(true).ToList();
        private static Text Word(Button entry) => entry.GetComponentInChildren<Text>(true);
        private static bool Has(Button entry, string part) => entry.GetComponentsInChildren<RectTransform>(true).Any(one => one.name == part);

        private static void With(string id, Action<ScreenStage> check)
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == id));
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            check(stage);
        }

        private static bool OnScreen(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name).gameObject.activeInHierarchy;

        // ---- The bar itself ---------------------------------------------------------------------------------

        [Test]
        public void FourActsStandInOneRow_InTheMiddleAndAsWideAsTheirWords()
        {
            var bar = Bar(Slot("Trade board"), Slot("Credits"), Slot("Ship hold"), Slot("Walk to the Registry", quest: true));
            var place = PlaceOf(bar.Root);
            Assert.AreEqual(44f, place.height, 0.01f);
            Assert.AreEqual(20f, place.yMin, 0.01f);
            Assert.AreEqual(64f, bar.Top, 0.01f);
            Assert.AreEqual(850f, place.center.x, 1f, "between the column and the tracker");
            var entries = Entries(bar).ConvertAll(one => PlaceOf((RectTransform)one.transform));
            Assert.AreEqual(4f, entries[0].xMin, 0.01f);
            Assert.AreEqual(place.width - 4f, entries[3].xMax, 0.01f);
            for (int i = 1; i < entries.Count; i++) Assert.AreEqual(entries[i - 1].xMax + 2f, entries[i].xMin, 0.01f);
        }

        [Test]
        public void BesideAPanelTheBarMayHaveThreeRows_AndStaysBesideIt()
        {
            var bar = Bar(Enumerable.Range(1, 9).Select(n => Slot($"Walk to the far room number {n}", quest: n == 1)).ToArray());
            bar.Follow(1600f, TacSimFrameLayout.PanelWidth);
            var place = PlaceOf(bar.Root);
            Assert.AreEqual(750f, place.center.x, 1f);
            Assert.GreaterOrEqual(place.xMin, TacSimFrameLayout.RightAreaLeft);
            Assert.LessOrEqual(place.xMax, 1600f - 24f - 520f - 16f);
            Assert.AreEqual(3, Entries(bar).Select(one => PlaceOf((RectTransform)one.transform).yMax).Distinct().Count());
            bar.Follow(1600f);
            Assert.AreEqual(82f, PlaceOf(bar.Root).height, 0.01f, "two again without the panel");
        }

        [TestCase(1600f)]
        [TestCase(2133f)]
        public void NineLongActsStandInTwoRows_AndNoneLeavesTheBar(float screen)
        {
            var bar = Bar(Enumerable.Range(1, 9).Select(n => Slot($"Walk to the far room number {n}", quest: n == 1)).ToArray());
            bar.LayOut(screen);
            var place = PlaceOf(bar.Root);
            Assert.GreaterOrEqual(place.xMin, TacSimFrameLayout.RightAreaLeft);
            Assert.AreEqual(TacSimFrameLayout.MiddleOf(screen), place.center.x, 1f);
            Assert.AreEqual(82f, place.height, 0.01f);
            Assert.AreEqual(102f, bar.Top, 0.01f);
            var entries = Entries(bar).ConvertAll(one => PlaceOf((RectTransform)one.transform));
            Assert.AreEqual(2, entries.Select(one => one.yMax).Distinct().Count());
            foreach (var one in entries)
            {
                Assert.GreaterOrEqual(one.xMin, 4f);
                Assert.LessOrEqual(one.xMax, place.width - 4f + 0.01f);
                Assert.IsFalse(entries.Any(other => !other.Equals(one) && other.Overlaps(one)), "two acts lie over one another");
            }
            CollectionAssert.AreEqual(Enumerable.Range(1, 9).Select(n => n.ToString()), Entries(bar).Select(one => one.GetComponentsInChildren<Text>(true)[1].text));
        }

        [Test]
        public void AQuestHasADiamond_AndOnlyWhatIsShortIsRed_AndOnlyWhatIsReadyIsGreen()
        {
            var bar = Bar(Slot("Trade board"), Slot("Sailing plan", TacSimQuickTone.Ready, quest: true), Slot("Sell ashore: ~10,400 cr", TacSimQuickTone.Ready),
                Slot("Ashore: restock", TacSimQuickTone.Warn, quest: true), Slot("Recover rig 1", TacSimQuickTone.Recover));
            var entries = Entries(bar);
            CollectionAssert.AreEqual(new[] { false, true, false, true, false }, entries.Select(one => Has(one, "QuestMark")));
            CollectionAssert.AreEqual(new[] { TacSimPalette.Text, TacSimPalette.Text, TacSimPalette.Green, TacSimPalette.Red, TacSimPalette.Red }, entries.Select(one => Word(one).color));
            CollectionAssert.AreEqual(new[] { TacSimPalette.Text, TacSimPalette.Text, TacSimPalette.Text, TacSimPalette.Red, TacSimPalette.Red },
                entries.Select(one => one.GetComponentsInChildren<Text>(true)[1].color), "the cap says it too");
            foreach (var one in entries) StringAssert.DoesNotContain("[", Word(one).text);
        }

        [Test]
        public void ARigWritesOnItsButton_AndTheBarMakesRoomForIt()
        {
            var rig = Slot("Launch rig");
            rig.RigOrder = "surface:launch";
            var bar = Bar(Slot("Rig status"), rig, Slot("Back to hold"));
            var button = Entries(bar)[1];
            float before = PlaceOf(bar.Root).width;
            Word(button).text = "Waiting for the ground crew, 12:38 left on the clock now";
            button.interactable = false;
            bar.Follow(1600f);
            Assert.AreEqual("Waiting for the ground crew, 12:38 left on the clock now", Word(button).text, "the rig would take a cut word for the button's own");
            Assert.Greater(PlaceOf(bar.Root).width, before + 200f);
            Assert.Greater(PlaceOf((RectTransform)Entries(bar)[2].transform).xMin, PlaceOf((RectTransform)button.transform).xMax);
            Assert.AreEqual(TacSimPalette.TextOff, Word(button).color);
        }

        // ---- In the HUD -------------------------------------------------------------------------------------

        [Test]
        public void AFullHallHasAllItsActs_WithTheirMarksAndInTheirOrder() => With("main-quick-full", stage =>
        {
            var hud = stage.Hud;
            ScreenPictures.ARigIsOut(stage);
            CollectionAssert.AreEqual(new[]
            {
                "[Q] Walk to Co-op Chandlery", "[Q] Turn in: A Load of Assay Samples for Ceres", "[!] Recover rig 1", "Trade board", "Buy license", "Lease rig", "Credits", "Ship hold",
            }, hud.QuickSlots.Select(slot => slot.Mark + slot.Word).ToArray(), string.Join(" | ", hud.QuickSlots.Select(slot => slot.Mark + slot.Word)));
            Assert.LessOrEqual(hud.QuickBarTop, 102f);
        });

        [Test]
        public void OnFootTheBarStands_AndAtTheHelmTheStripWithTheSameWords()
        {
            With("main-bridge", stage =>
            {
                Assert.IsTrue(OnScreen(stage, TacSimQuickBar.Name));
                Assert.IsFalse(OnScreen(stage, "QuickActionStrip"));
                Assert.IsFalse(OnScreen(stage, "ContextFocusStrip"));
                Assert.AreEqual(64f, stage.Hud.QuickBarTop, 0.01f);
                stage.Press("Take helm");
                stage.Pass(ScreenStage.SettleMs);
                Assert.IsFalse(OnScreen(stage, TacSimQuickBar.Name));
                Assert.IsTrue(OnScreen(stage, "QuickActionStrip"));
                Assert.IsTrue(OnScreen(stage, "ContextFocusStrip"));
                Assert.AreEqual(88f, stage.Hud.QuickBarTop, 0.01f);
                CollectionAssert.Contains(stage.Hud.QuickSlots.Select(slot => slot.Word), "Stand up");
                Assert.IsTrue(stage.Hud.TriggerQuickActionSlot(0));
                stage.Pass(ScreenStage.SettleMs);
                Assert.IsTrue(OnScreen(stage, TacSimQuickBar.Name), "she stands up again");
            });
            With("main-log", stage => Assert.IsFalse(OnScreen(stage, "QuickActionStrip")));
        }

        [Test]
        public void AHiddenHudHidesTheBarInEachFrame_AndItsKeysDoNothing() => With("main-log", stage =>
        {
            stage.Hud.DisplayOptions.ToggleCinematicHudMode();
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(OnScreen(stage, TacSimQuickBar.Name));
            Assert.IsFalse(OnScreen(stage, "QuickActionStrip"));
            Assert.IsFalse(stage.Hud.TriggerContextActionSlot(0));
            stage.Hud.DisplayOptions.ToggleCinematicHudMode();
            Assert.IsTrue(OnScreen(stage, TacSimQuickBar.Name));
        });

        [Test]
        public void WithoutAConnectionTheActsThatSendAreOff_AndTheBarSaysWhyOnce() => With("main-log", stage =>
        {
            void Now(bool connected, MushWsConnectionState state)
            {
                typeof(MushWsClient).GetField("_isConnected", Hidden).SetValue(stage.Server.Client, connected);
                typeof(MushWsClient).GetField("_hasAttemptedConnect", Hidden).SetValue(stage.Server.Client, true);
                typeof(MushWsClient).GetProperty("State").SetValue(stage.Server.Client, state);
                stage.Hud.StepQuickBar();
            }
            var bar = stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == TacSimQuickBar.Name);
            string[] On() => bar.GetComponentsInChildren<Button>().Where(one => one.interactable).Select(one => Word(one).text).ToArray();
            int all = On().Length;
            CollectionAssert.Contains(On(), "Credits");
            float top = stage.Hud.QuickBarTop;
            Now(false, MushWsConnectionState.Reconnecting);
            CollectionAssert.AreEqual(new[] { "Trade board" }, On(), "a window opens without the server");
            StringAssert.Contains("Reconnecting. Nothing can be sent now.", stage.Words);
            Assert.Greater(stage.Hud.QuickBarTop, top, "what stands on the bar makes room for the line");
            int credits = stage.Hud.QuickSlots.ToList().FindIndex(slot => slot.Word == "Credits");
            Assert.IsFalse(stage.Hud.TriggerQuickActionSlot(credits));
            // The bar is drawn again while the connection is away.
            stage.Hud.RefreshContextualQuickActions("room.c08_chandlery", isSeatedAtHelm: false);
            CollectionAssert.AreEqual(new[] { "Trade board" }, On());
            Now(true, MushWsConnectionState.Online);
            Assert.GreaterOrEqual(On().Length, all - 1);
            StringAssert.DoesNotContain("Nothing can be sent now.", stage.Words);
        });

        [Test]
        public void AnotherCharacterFindsNoneOfTheActs() => With("main-quick-full", stage =>
        {
            stage.Hud.ResetSessionState();
            Assert.AreEqual(0, stage.Hud.QuickActionSlotCount);
            Assert.AreEqual(string.Empty, stage.Hud.QuestExitBreadcrumbCommand);
            Assert.AreEqual(string.Empty, stage.Hud.QuestDeskRoom);
            Assert.IsFalse(OnScreen(stage, TacSimQuickBar.Name));
        });

        [Test]
        public void TheWayOfTheOldCharacterDoesNotComeBackWithTheFirstRoomOfTheNew()
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            hud.SetQuestExitBreadcrumb("Co-op Chandlery", "ui:walk_to room.c08_chandlery", 1);
            hud.RefreshContextualQuickActions("room.c04_concourse", isSeatedAtHelm: false);
            Assert.AreEqual("Walk to Co-op Chandlery", hud.QuickSlots[0].Word);
            hud.ResetSessionState();
            hud.RefreshContextualQuickActions("room.c04_concourse", isSeatedAtHelm: false);
            Assert.AreEqual("Look around", hud.QuickSlots[0].Word);
        }

        [Test]
        public void ADrillIsNoQuest()
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            var arena = new GameObject("Arena").AddComponent<TacSim.Arena.OocArenaController>();
            arena.transform.SetParent(_root.transform, false);
            hud.Overlays.BindControllers(null, arena, null);
            arena.TournamentDrills.Add(new TacSimTournamentDrill { Id = "gunnery", Title = "Belt Gunnery", MyBestScore = 9850, MyBestRank = 1, MyBestMedal = "Silver" });
            hud.RefreshContextualQuickActions("interior:engineering", isSeatedAtHelm: false);
            StringAssert.StartsWith("Sim bay", hud.QuickSlots[0].Word);
            Assert.AreEqual(0, hud.HighlightedQuestQuickActionCount);
        }

        // ---- The older buttons that wait for a second press -------------------------------------------------

        /// <summary>Every place that writes CONFIRM on a button gives it the look of the kit, or hands its words to one that does.</summary>
        [Test]
        public void EveryOlderButtonThatAsksForASecondPressLooksSo()
        {
            string folder = System.IO.Path.Combine(RecordedPortServer.Root("unity/Assets/_TacSim/Scripts/Runtime/AssemblyInfo.cs"), "unity/Assets/_TacSim/Scripts/Runtime/UI");
            var missing = new List<string>();
            foreach (string file in System.IO.Directory.GetFiles(folder, "*.cs"))
            {
                var lines = System.IO.File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    // Where the label is written, not where it is given to a function that writes it.
                    if (!System.Text.RegularExpressions.Regex.IsMatch(lines[i], @"[?] \$?""CONFIRM|\$""\{\(\w+ [?] ""CONFIRM")) continue;
                    if (lines[i].Contains("string label =") || lines[i].Contains("act.Gate.Interactable ?")) continue;
                    if (!lines.Skip(i).Take(4).Any(line => line.Contains("TacSimKitLook.Dress("))) missing.Add($"{System.IO.Path.GetFileName(file)}:{i + 1}");
                }
            }
            CollectionAssert.IsEmpty(missing);
        }

        [Test]
        public void AQuestThatWaitsToBeAbandonedIsAFilledButton() => With("main-log", stage =>
        {
            var journal = stage.Hud.QuestJournal;
            journal.OpenQuestDialogByKey(journal.LatestPanel.Active[0].Key);
            var button = stage.Hud.GetComponentsInChildren<Button>(true).First(one => one.gameObject.activeInHierarchy && Word(one)?.text == "ABANDON QUEST");
            Color Fill() => button.GetComponent<TacSimChrome>().SkinFor(button.GetComponent<Image>().color, 100f, 30f).Fill;
            Color rest = Fill();
            button.onClick.Invoke();
            Assert.AreEqual("CONFIRM ABANDON", Word(button).text);
            Assert.AreEqual(TacSimPalette.Red, Fill());
            TacSimSecondPress.DropWaiting();
            Assert.AreEqual("ABANDON QUEST", Word(button).text);
            Assert.AreEqual(rest, Fill());
        });
    }
}
