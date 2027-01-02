using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>Where the windows and the parts around them stand, on the smallest board and on a large one. For the windows beside the log see <see cref="TacSimWindowDockTests"/>.</summary>
    [TestFixture]
    internal sealed class TacSimWindowRoomTests
    {
        private static readonly Vector2 Small = new Vector2(1600f, 900f);
        private static readonly Vector2 Large = new Vector2(1920f, 1080f);

        private static void With(string id, Action<ScreenStage, TacSimWindowRoom> check)
        {
            var picture = ScreenPictures.Of(id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage, stage.Hud.Room);
        }

        private static bool Seen(RectTransform part) =>
            part != null && part.gameObject.activeInHierarchy && (part.GetComponent<CanvasGroup>() == null || part.GetComponent<CanvasGroup>().alpha > 0f);

        /// <summary>Where a window stands after <see cref="TacSimWindowRoom.Arrange(Vector2, bool, RectTransform[])"/>.</summary>
        private static Rect Shown(RectTransform window, Vector2 made, Vector2 screen)
        {
            var size = made * window.localScale.x;
            return new Rect(screen * 0.5f + window.anchoredPosition - size * 0.5f, size);
        }

        [TestCase("trade-exchange")]
        [TestCase("cargo-hold")]
        [TestCase("simulator-lobby")]
        [TestCase("directory-decks")]
        [TestCase("quests-offer")]
        [TestCase("mail-inbox")]
        public void AWindowIsWholeOnTheScreen_AndCoversNoPartInHalf(string id) => With(id, (stage, room) =>
        {
            foreach (var screen in new[] { Large, Small })
            {
                var window = room.Windows.Single(one => one.gameObject.activeSelf);
                room.Arrange(screen, false);
                var place = window.anchorMin != window.anchorMax ? room.Place(window, screen) : Shown(window, room.MadeSize(window), screen);
                Assert.GreaterOrEqual(place.yMin, 0f, id);
                Assert.LessOrEqual(place.yMax, screen.y - TacSimWindowRoom.BelowTopStrip + 0.01f, "the strip at the top stays whole");
                foreach (string name in TacSimWindowRoom.PartNames.Where(name => Seen(room.Named(name))))
                    Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), screen)), $"{id} covers a piece of {name} at {screen.x}");
            }
        });

        [Test]
        public void TheWindowsStandAboveTheScene_TheQuestAndTheChat() => With("main-log", (_, room) =>
        {
            int highest = TacSimWindowRoom.PartNames.Select(room.Named).Where(part => part != null && part.parent == room.Windows.First().parent).Max(part => part.GetSiblingIndex());
            foreach (var window in room.Windows) Assert.Greater(window.GetSiblingIndex(), highest, window.name);
        });

        [Test]
        public void TheChatStepsBackUnderTheBugReport_ButNotFromOneWhoWrites() => With("bug-report", (stage, room) =>
        {
            var chat = room.Named("CommsDrawer");
            var report = stage.Hud.BugReportModal.Window;
            room.Arrange(Small, false, null, report);
            Assert.IsFalse(Seen(chat));
            room.Arrange(Small, true, null, report);
            Assert.IsTrue(Seen(chat));
            room.Arrange(Small, false, null, report);
            Assert.IsFalse(Seen(chat));
        });

        [Test]
        public void APressOnSendTakesTheFocus_ButTheChatStaysUntilTheMouseIsLetGo() => With("bug-report", (stage, room) =>
        {
            var chat = room.Named("CommsDrawer");
            void Arrange(bool focused, bool pressed) => room.Arrange(Small, room.Writes(focused, pressed), null, stage.Hud.BugReportModal.Window);
            Arrange(focused: false, pressed: true);
            Assert.IsFalse(Seen(chat), "a press in the window is no writing");
            Arrange(focused: true, pressed: false);
            Arrange(focused: false, pressed: true);
            Assert.IsTrue(Seen(chat));
            Assert.IsTrue(chat.GetComponent<CanvasGroup>().blocksRaycasts, "the button gets the press");
            Arrange(focused: false, pressed: false);
            Assert.IsFalse(Seen(chat));
        });

        [Test]
        public void TheBugReportCoversTheChat_AndLeavesAStripForTheAnswer() => With("bug-report", (stage, room) =>
        {
            var report = stage.Hud.BugReportModal.Window;
            var strip = room.Named(TacSimWindowRoom.AnswerStrip);
            room.Arrange(Small, false, null, report);
            Assert.AreEqual(Small * 0.5f, Shown(report, room.MadeSize(report), Small).center, "it keeps its place in the middle");
            Assert.IsFalse(Seen(strip), "nothing was asked");
            stage.Hud.AppendModalResponseLine("The server's answer");
            room.Arrange(Small, false, null, report);
            Assert.IsTrue(Seen(strip));
            Assert.AreEqual(strip.parent.childCount - 1, strip.GetSiblingIndex());
            StringAssert.Contains("The server's answer", strip.GetComponentInChildren<Text>().text);
            var place = room.Place(strip, Small);
            Assert.IsFalse(Shown(report, room.MadeSize(report), Small).Overlaps(place), "the strip covers no button");
            foreach (string name in TacSimWindowRoom.PartNames.Where(name => Seen(room.Named(name))))
                Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), Small)), name);
            room.Arrange(Small, false);
            Assert.IsFalse(Seen(strip), "the chat says it where it can be seen");
        });

        [Test]
        public void ANoteOfTheClientStandsFirstInTheStrip_AfterALongAnswer() => With("main-key-help", (stage, room) =>
        {
            stage.Press("RUN");
            for (int line = 0; line < 70; line++) stage.Hud.AppendModalResponseLine($"Line {line} of the answer");
            var report = stage.Hud.BugReportModal.Window;
            report.gameObject.SetActive(true);
            room.Arrange(Small, false, null, report);
            var answer = room.Named(TacSimWindowRoom.AnswerStrip).GetComponentInChildren<Text>();
            StringAssert.Contains("Line 69 of the answer", answer.text, "the newest line is kept");
            answer.rectTransform.anchoredPosition = new Vector2(0f, 200f);

            stage.Hud.KeybindHelp.SetMacroSlot(0, "Scrap", "+bay/scrap 3", persist: false);
            Assert.IsTrue(stage.Hud.KeybindHelp.TriggerMacroSlot(0));
            room.Arrange(Small, false, null, report);
            Assert.IsTrue(Seen(room.Named(TacSimWindowRoom.AnswerStrip)));
            StringAssert.Contains("Press again to send", answer.text.Split('\n')[0]);
            Assert.AreEqual(Vector2.zero, answer.rectTransform.anchoredPosition, "scrolled back to the top");
        });

        private static void LateUpdate(ScreenStage stage) =>
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);

        [Test]
        public void EachFrameSetsTheHeightOfTheContacts()
        {
            With(ScreenPictures.OldSeat, (stage, room) =>
            {
                Assert.Greater(stage.Hud.Overlays.ShownContactRows, 0);
                room.NoContacts = true;
                LateUpdate(stage);
                Assert.IsFalse(room.NoContacts);
            });
        }

        [Test]
        public void ContactsWithoutARowAreOnlyAHeader_AndTheGroundShowsThrough() => With(ScreenPictures.OldSeat, (stage, room) =>
        {
            var contacts = room.Named("ArenaContactsPanel");
            room.NoContacts = true;
            room.Arrange(Large, false);
            Assert.AreEqual(TacSimWindowRoom.NoContactsHeight, room.Place(contacts, Large).height, 0.01f);
            room.NoContacts = false;
            room.Arrange(Large, false);
            Assert.Greater(room.Place(contacts, Large).height, 300f);
            foreach (string name in new[] { "ArenaContactsPanel", "TacticalOverviewDrawer" })
                Assert.Less(room.Named(name).GetComponent<Image>().color.a, 0.5f, name);

            var overview = stage.Hud.TacticalOverview;
            var drawer = room.Named("TacticalOverviewDrawer");
            float Height() => drawer.offsetMax.y - drawer.offsetMin.y;
            overview.BindControllers(null, null);
            overview.SyncOverview(TacSimActiveStage.SimulatorArena, forceImmediate: true);
            Assert.AreEqual(24f, Height(), 0.01f, "nothing in range");
            overview.SetFilter(TacticalOverviewFilter.Primary);
            Assert.Greater(Height(), 200f, "the player can take the filter off again");
        });

        [Test]
        public void TheCardOfTheTargetHasRoomAt125Percent() => With(ScreenPictures.OldSeat, (stage, room) =>
        {
            var target = room.Named("ArenaTargetInspectCard");
            target.gameObject.SetActive(true);
            var screen = new Vector2(1536f, 864f);
            room.Arrange(screen, false);
            Assert.IsTrue(Seen(target));
            foreach (string name in new[] { "OwnPlatformCard", "ArenaContactsPanel" })
                Assert.IsFalse(room.Place(target, screen).Overlaps(room.Place(room.Named(name), screen)), name);
        });

        [Test]
        public void TheSceneIsAPillInTheMiddleOfTheView_AndIsNotThereAtTheHelm()
        {
            With("main-log", (_, room) =>
            {
                room.Arrange(Small, false);
                var scene = room.Named("ActiveRpSceneBanner");
                Assert.IsTrue(Seen(scene));
                Assert.AreEqual(TacSimFrameLayout.MiddleOf(Small.x), room.Place(scene, Small).center.x, 1f);
                Assert.IsNull(room.Named("RoomQuestActionBanner"));
            });
            foreach (string id in new[] { "space-bridge", ScreenPictures.OldSeat })
                With(id, (_, room) => Assert.IsFalse(room.Named("ActiveRpSceneBanner").gameObject.activeSelf, id));
        }

        [Test]
        public void TheWayfinderHasARowOfItsOwn_BetweenTheColumnAndTheTracker() => With("main-log", (stage, room) =>
        {
            var way = room.Named(TacSimWindowRoom.Wayfinder);
            way.gameObject.SetActive(true);
            foreach (var screen in new[] { Large, Small, new Vector2(1600f, 900f), new Vector2(2133f, 900f) })
                foreach (float side in new[] { TacSimFrameLayout.TrackerWidth, TacSimFrameLayout.PanelWidth })
                {
                    room.SideWidth = side;
                    room.Arrange(screen, false);
                    var place = room.Place(way, screen);
                    Assert.AreEqual(114f, screen.y - place.yMax, 0.01f);
                    Assert.GreaterOrEqual(place.xMin, TacSimFrameLayout.RightAreaLeft - 0.01f);
                    Assert.LessOrEqual(place.xMax, screen.x - 24f - side - 16f + 0.01f);
                    foreach (string name in new[] { "ActiveRpSceneBanner", "StatusStrip", "PinnedObjectiveTracker", "DeckMap", "CommsDrawer" })
                        if (Seen(room.Named(name))) Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), screen)), $"{name} at {screen.x}");
                }
        });

        [Test]
        public void TheBannersAndTheNewsStandUnderTheFrameOfTheTarget() => With("main-log", (stage, room) =>
        {
            stage.Game.Player.SelectTarget(stage.Game.StationWorld.GetActiveRoomTargetables().First(one => one.kind == InteractableKind.NpcActor));
            var frame = room.Named(TacSimTargetFrame.ObjectName);
            var banners = new[] { TacSimWindowRoom.Wayfinder, "ActiveRpSceneBanner" }.Select(room.Named).ToArray();
            foreach (var one in banners) one.gameObject.SetActive(true);
            foreach (var screen in new[] { Small, new Vector2(2133f, 900f) })
            {
                room.Arrange(screen, false);
                Assert.IsTrue(Seen(frame));
                var place = room.Place(frame, screen);
                Assert.AreEqual((TacSimFrameLayout.MiddleOf(screen.x), screen.y - 125f), (place.center.x, place.yMax));
                float foot = place.yMin;
                foreach (var one in banners)
                {
                    var at = room.Place(one, screen);
                    Assert.Less(at.yMax, foot, one.name);
                    Assert.Greater(at.yMax, foot - 12f, $"{one.name} is the next row");
                    foot = at.yMin;
                }
                Assert.AreEqual(screen.y - foot, room.MiddleFoot, 0.01f);
                foreach (string name in new[] { "StatusStrip", TacSimPanelBar.BarName, "PinnedObjectiveTracker", "CommsDrawer", TacSimTalkPrompt.ObjectName, "QuickActionStrip" })
                    if (Seen(room.Named(name))) Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), screen)), $"{name} at {screen.x}");
            }
            stage.Game.Player.ClearSelectedTarget();
            room.Arrange(Small, false);
            Assert.AreEqual(114f, 900f - room.Place(banners[0], Small).yMax, 0.01f, "and they go back up");
        });

        private static List<float> LinesOf(ScreenStage stage, string begin) => stage.Hud.FloatingCallouts.GetComponentsInChildren<Text>()
            .Where(text => text.text.StartsWith(begin, StringComparison.Ordinal)).OrderBy(text => text.text, StringComparer.Ordinal)
            .Select(text => Small.y * 0.5f + text.rectTransform.anchoredPosition.y).ToList();

        private static void FollowPeople(ScreenStage stage) => typeof(TacSimHudController).GetMethod("FollowPeople", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);

        [Test]
        public void OnFootTheLinesOfNewsStandOverThePlaceOfThePrompt() => With("main-prompt-two-keys", (stage, room) =>
        {
            room.Arrange(Small, false);
            FollowPeople(stage);
            var prompt = room.Place(room.Named(TacSimTalkPrompt.ObjectName), Small);
            Assert.IsTrue(stage.Hud.Prompt.IsShown);
            var callouts = stage.Hud.FloatingCallouts;
            callouts.ResetSessionState();
            callouts.ShowCallout("NEWS 1", Color.white, 9f);
            Assert.AreEqual(prompt.yMax + 18f, LinesOf(stage, "NEWS").Single(), 0.01f, "just above it");
            callouts.StepAnimation(0.2f);
            callouts.ShowCallout("NEWS 2", Color.white, 9f);
            var at = LinesOf(stage, "NEWS");
            Assert.AreEqual(prompt.yMax + 18f, at[1], 0.01f, "the newest is the lowest");
            Assert.GreaterOrEqual(at[0] - at[1], 26f, "and the older one makes room");
            for (int frame = 0; frame < 100; frame++) callouts.StepAnimation(0.05f);
            at = LinesOf(stage, "NEWS");
            Assert.AreEqual(prompt.yMax + 18f + 40f, at[1], 0.01f);
            Assert.AreEqual(26f, at[0] - at[1], 0.01f);
            Assert.AreEqual(prompt.center.x, Small.x * 0.5f + callouts.GetComponentsInChildren<Text>().First(text => text.text == "NEWS 1").rectTransform.anchoredPosition.x, 1f);

            // Without a prompt they stand in the same place, and at the helm where they always were.
            stage.Hud.SetFocusedInteractable(null);
            FollowPeople(stage);
            Assert.AreEqual(at, LinesOf(stage, "NEWS"));
        });

        [Test]
        public void AtTheHelmTheLinesOfNewsBeginInTheMiddle() => With("space-bridge", (stage, room) =>
        {
            room.Arrange(Small, false);
            FollowPeople(stage);
            stage.Hud.FloatingCallouts.ResetSessionState();
            stage.Hud.FloatingCallouts.ShowCallout("NEWS", Color.white, 9f);
            Assert.AreEqual(450f + 128f, LinesOf(stage, "NEWS").Single(), 0.01f);
            // One who gets up takes the line along, and one who sits down again too.
            stage.Hud.FloatingCallouts.StandOverPrompt(-200f);
            Assert.AreEqual(250f, LinesOf(stage, "NEWS").Single(), 0.01f);
            stage.Hud.FloatingCallouts.StandOverPrompt(null);
            Assert.AreEqual(450f + 128f, LinesOf(stage, "NEWS").Single(), 0.01f);
        });

        [Test]
        public void TheMilestoneStandsUnderTheFrameOfTheTarget_AndUnderThePillOfALetter() => With("main-target-crew", (stage, room) =>
        {
            stage.Hud.FloatingCallouts.ShowMilestoneBanner("DEPARTED FOR STICKNEY YARDS", Color.green, 60f);
            Rect Milestone() => room.Place(stage.Hud.FloatingCallouts.Milestone, Small);
            room.Arrange(Small, false);
            var frame = room.Place(room.Named(TacSimTargetFrame.ObjectName), Small);
            Assert.Less(frame.yMin, 900f - 227f, "it reaches down over the old place");
            Assert.LessOrEqual(Milestone().yMax, frame.yMin);
            foreach (string name in new[] { "ActiveRpSceneBanner" })
            {
                Assert.IsTrue(Seen(room.Named(name)));
                Assert.IsFalse(Milestone().Overlaps(room.Place(room.Named(name), Small)), name);
            }
            stage.Hud.ShowMailNotice(2);
            stage.Hud.StepNotices(1f);
            room.Arrange(Small, false);
            Assert.IsTrue(stage.Hud.MailNotice.IsShown);
            Assert.LessOrEqual(Milestone().yMax, room.Place(stage.Hud.MailNotice.Root, Small).yMin);
            stage.Hud.StepNotices(9f);
            stage.Game.Player.ClearSelectedTarget();
            foreach (string name in new[] { TacSimTargetFrame.ObjectName, "ActiveRpSceneBanner" }) room.Named(name).gameObject.SetActive(false);
            room.Arrange(Small, false);
            Assert.AreEqual(450f + 205f, Milestone().center.y, 0.01f, "and then it goes back up");
        });

        [Test]
        public void InAFightTheNewsStaysUnderThePillOfALetter_AndElseWhereItWas() => With(ScreenPictures.OldSeat, (stage, room) =>
        {
            stage.Hud.ShowMailNotice(2);
            stage.Hud.StepNotices(1f);
            stage.Hud.FloatingCallouts.ResetSessionState();
            stage.Hud.FloatingCallouts.ShowCallout("NEWS", Color.white, 60f);
            float Settles()
            {
                room.Arrange(Small, false);
                for (int frame = 0; frame < 60; frame++) stage.Hud.FloatingCallouts.StepAnimation(0.05f);
                return LinesOf(stage, "NEWS").Single();
            }
            float foot = room.Place(stage.Hud.MailNotice.Root, Small).yMin;
            Assert.AreEqual(foot - 20f, Settles(), 0.01f);
            // The milestone has that place while it is there, and the line keeps out of it.
            stage.Hud.FloatingCallouts.ShowMilestoneBanner("FIRST BLOOD", Color.red, 60f);
            Rect Milestone() => room.Place(stage.Hud.FloatingCallouts.Milestone, Small);
            Assert.LessOrEqual(Settles() + 18f, Milestone().yMin + 0.01f, "the milestone lies over the line");
            Assert.LessOrEqual(Milestone().yMax, foot);
            stage.Hud.StepNotices(9f);
            Assert.LessOrEqual(Settles() + 18f, Milestone().yMin + 0.01f);
            Assert.AreEqual(450f + 205f, Milestone().center.y, 0.01f);
            stage.Hud.FloatingCallouts.ShowMilestoneBanner("FIRST BLOOD", Color.red, 0.6f);
            Assert.AreEqual(900f - 226f, Settles(), 0.01f, "and then the line goes back up");
        });

        [Test]
        public void ALetterThatSendsTheLinesOfAFightDownLeavesThemUnderEachOther() => With(ScreenPictures.OldSeat, (stage, room) =>
        {
            var callouts = stage.Hud.FloatingCallouts;
            callouts.ResetSessionState();
            for (int line = 1; line <= 3; line++) callouts.ShowCallout($"NEWS {line}", Color.white, 60f);
            void Check(string when)
            {
                room.Arrange(Small, false);
                callouts.StepAnimation(0.05f);
                var at = LinesOf(stage, "NEWS");
                Assert.GreaterOrEqual(at[0] - at[1], 25.99f, when);
                Assert.GreaterOrEqual(at[1] - at[2], 25.99f, when);
            }
            room.Arrange(Small, false);
            for (int frame = 0; frame < 100; frame++) callouts.StepAnimation(0.05f);
            Check("at rest");
            stage.Hud.ShowMailNotice(2);
            stage.Hud.StepNotices(1f);
            Check("with a letter");
            callouts.ShowMilestoneBanner("FIRST BLOOD", Color.red, 60f);
            Check("with a milestone");
        });

        [TestCase(ScreenPictures.OldSeat)]
        [TestCase("replay-match")]
        [TestCase("space-bridge")]
        [TestCase("space-docking")]
        [TestCase("quarry-site")]
        public void InAFightNoCardLiesOverAnother(string id) => With(id, (stage, room) =>
        {
            foreach (var screen in new[] { Large, Small })
            {
                room.Arrange(screen, false);
                if (room.Named("CommsDrawer") is { } chat) chat.offsetMax = new Vector2(TacSimFrameLayout.ColumnRight, room.ChatTop(screen.y));
                string[] names = TacSimWindowRoom.MiddleNames.Concat(TacSimWindowRoom.RightCards).Concat(new[]
                {
                    "PlayerUnitFrame", "TargetUnitFrame", "StatusStrip", "ActiveRpSceneBanner", "PinnedObjectiveTracker", "CommsDrawer",
                    "ArenaCombatFeedPanel", "OwnPlatformCard", "ArenaTargetInspectCard", "ArenaArmorSchematic", "ArenaSquadOrderBar",
                    TacSimGround.HeaderBox, TacSimGround.CardBox, TacSimGround.MapBox, TacSimGround.ColumnBox, TacSimGround.FootBox,
                }).Distinct().Where(name => Seen(room.Named(name))).ToArray();
                Assert.Greater(names.Length, 2);
                for (int a = 0; a < names.Length; a++)
                    for (int b = 0; b < a; b++)
                        // A line of news passes over the tape of the compass and is gone again.
                        if (names[a] != "ArenaBannerLine" && names[b] != "ArenaBannerLine")
                            Assert.IsFalse(room.Place(room.Named(names[a]), screen).Overlaps(room.Place(room.Named(names[b]), screen)), $"{names[a]} and {names[b]} at {screen.x}");
            }
        });

        /// <summary>Whatever a side panel would cover a piece of steps back whole, or it stands in the room that is left.</summary>
        [TestCase(ScreenPictures.OldSeat)]
        [TestCase("quarry-site")]
        public void NothingLooksOutFromUnderASidePanel(string id) => With(id, (stage, room) =>
        {
            foreach (string name in new[] { "ArenaTargetInspectCard", "ArenaMobilityBar", "ArenaMindStrip", "ArenaCriticalAlertBar" }) room.Named(name)?.gameObject.SetActive(true);
            foreach (var screen in new[] { Small, Large, new Vector2(1600f, 900f), new Vector2(2133f, 900f) })
            {
                RectTransform[] Parts() => room.Named("ArenaSquadOrderBar") is { } bar && id == ScreenPictures.OldSeat
                    ? bar.parent.Cast<Transform>().Select(one => (RectTransform)one).Where(one => one.gameObject.activeInHierarchy && one.GetComponentInChildren<Graphic>() != null).ToArray()
                    : new[] { TacSimGround.CardBox, TacSimGround.MapBox, TacSimGround.ColumnBox, TacSimGround.FootBox }.Select(room.Named).ToArray();
                stage.Hud.QuestJournal.SetOpen(false);
                room.SidePanel = null;
                room.Arrange(screen, false);
                var were = Parts().Where(Seen).ToArray();
                Assert.Greater(were.Length, 1);
                stage.Hud.QuestJournal.SetOpen(true);
                room.SidePanel = stage.Hud.Panels.Shown.Root;
                room.Arrange(screen, false);
                var panel = room.Place(room.SidePanel, screen);
                foreach (var part in were.Where(Seen))
                {
                    var place = room.Place(part, screen);
                    // The whole screen lies behind everything.
                    if (place.width >= screen.x - 1f) continue;
                    Assert.IsFalse(place.Overlaps(panel), $"{part.name} at {screen.x}: {place} under {panel}");
                    Assert.Greater(place.width, 199f, part.name);
                }
                stage.Hud.QuestJournal.SetOpen(false);
                room.SidePanel = null;
                room.Arrange(screen, false);
                foreach (var part in were) Assert.IsTrue(Seen(part), $"{part.name} comes back at {screen.x}");
            }
        });

        [Test]
        public void TheLinesOfNewsStandBelowOneAnother_AndBelowTheMatchLine() => With(ScreenPictures.OldSeat, (stage, room) =>
        {
            room.Arrange(Small, false);
            stage.Hud.FloatingCallouts.ResetSessionState();
            for (int line = 0; line < 3; line++) stage.Hud.FloatingCallouts.ShowCallout($"NEWS {line}", Color.white, 9f);
            for (int frame = 0; frame < 120; frame++) stage.Hud.FloatingCallouts.StepAnimation(0.05f);
            var at = stage.Hud.FloatingCallouts.GetComponentsInChildren<Text>().Where(text => text.text.StartsWith("NEWS", StringComparison.Ordinal))
                .Select(text => text.rectTransform.anchoredPosition.y).OrderByDescending(y => y).ToList();
            Assert.AreEqual(3, at.Count);
            Assert.LessOrEqual(at[0] + 18f, Small.y * 0.5f - 206f, "the line of the arena ends there");
            Assert.GreaterOrEqual(at[0] - at[1], 36f);
            Assert.GreaterOrEqual(at[1] - at[2], 36f);
        });

        [Test]
        public void TheLinesOfNewsDoNotRiseIntoTheScene_NorShowThroughAWindow()
        {
            With("main-log", (stage, room) =>
            {
                room.Arrange(Small, false);
                stage.Hud.FloatingCallouts.ShowCallout("NEWS", Color.white, 9f);
                for (int frame = 0; frame < 120; frame++) stage.Hud.FloatingCallouts.StepAnimation(0.05f);
                var line = stage.Hud.FloatingCallouts.GetComponentsInChildren<Text>().Single(text => text.text == "NEWS").rectTransform;
                Assert.LessOrEqual(Small.y * 0.5f + line.anchoredPosition.y + 18f, room.Place(room.Named("ActiveRpSceneBanner"), Small).yMin);
            });
            With("mail-inbox", (stage, room) =>
            {
                room.Arrange(Small, false);
                Assert.IsFalse(Seen((RectTransform)stage.Hud.GetComponentsInChildren<Transform>(true).First(part => part.name == "FloatingCombatCallouts")));
            });
        }

        [Test]
        public void ThePortWindowKeepsItsHeightWithAPaneOpen()
        {
            foreach (string id in new[] { "coop-treasury", "coop-vaults", "coop-assets", "trade-listings" })
                With(id, (stage, _) =>
                {
                    var body = stage.Hud.EconomyPanels.HistoryTabBody;
                    var panes = body.transform.Cast<Transform>().Select(pane => (RectTransform)pane).Where(Seen).ToList();
                    foreach (var pane in panes.Where(pane => pane.anchorMin.y == 1f))
                        Assert.GreaterOrEqual(pane.offsetMin.y, -stage.Hud.Terminal.BodyHeight - 0.01f, $"{id}: {pane.name}");
                    // What the server answers to a button of the pane stands below it.
                    var log = panes.Single(pane => pane.name == "HistoryViewport");
                    float height = (log.anchorMax.y - log.anchorMin.y) * stage.Hud.Terminal.BodyHeight + log.offsetMax.y - log.offsetMin.y;
                    Assert.GreaterOrEqual(height, 40f, id);
                });
        }

        [Test]
        public void TheButtonOfADeskBringsItToTheFront_AndClosesItThere() => With("coop-vaults", (stage, _) =>
        {
            var panels = stage.Hud.EconomyPanels;
            stage.Press("Assets");
            Assert.IsTrue(panels.IsAssetsOpen, "it was behind the vaults");
            stage.Press("Assets");
            Assert.IsFalse(panels.IsAssetsOpen);
        });

        // ---- Words ------------------------------------------------------------------------------------------

        [Test]
        public void ALabelShrinksUntilEachWordFits()
        {
            // Every letter is as wide as half its height, and a line is as high as its letters.
            Vector2 Measure(string words, int size, float width)
            {
                if (width <= 0f) return new Vector2(words.Length * size * 0.5f, size);
                int lines = 1;
                float at = 0f;
                foreach (string word in words.Split(' '))
                {
                    float wide = (word.Length + 1) * size * 0.5f;
                    if (at > 0f && at + wide > width) { lines++; at = 0f; }
                    at += wide;
                }
                return new Vector2(width, lines * size);
            }
            Assert.AreEqual(12, TacSimButtonWords.SizeFor("Metals", 12, new Vector2(40f, 20f), Measure));
            Assert.AreEqual(8, TacSimButtonWords.SizeFor("Volatiles", 12, new Vector2(40f, 20f), Measure), "the word would break");
            Assert.AreEqual(10, TacSimButtonWords.SizeFor("RECOVER RAMP", 12, new Vector2(40f, 20f), Measure), "two lines of 10");
            Assert.AreEqual(TacSimButtonWords.Smallest, TacSimButtonWords.SizeFor("Withdrawal", 12, new Vector2(10f, 20f), Measure));
            Assert.AreEqual(7, TacSimButtonWords.SizeFor("GO", 7, new Vector2(40f, 20f), Measure), "no larger than it was made");
        }

        [Test]
        public void EveryButtonOfTheClientKeepsItsWordsWhole() => With(ScreenPictures.OldSeat, (stage, _) =>
        {
            // A row of a list and a bracket around a unit are buttons too, but none with a word in its middle.
            var made = stage.Hud.GetComponentsInChildren<Button>(true).Where(button => button.name.StartsWith("Btn_", StringComparison.Ordinal)).ToList();
            Assert.Greater(made.Count, 300);
            CollectionAssert.IsEmpty(made.Where(button => button.GetComponent<TacSimButtonWords>() == null).Select(button => button.name));
        });

        [Test]
        public void ButtonsGoOnSeveralLinesWhenTheirLabelsAreLong()
        {
            Assert.AreEqual(4, TacSimActRows.OnOneLine(new[] { "BOARD CAB", "POST: RETURN", "HAND BACK" }, 70));
            Assert.AreEqual(1, TacSimActRows.OnOneLine(new[] { new string('A', 90) }, 70));
        }

        [TestCase("say", "<b>Carol</b> says, \"hello\"")]
        [TestCase("pose", "<b>Carol</b> hello")]
        [TestCase("semi_pose", "<b>Carol</b>hello")]
        [TestCase("page", "<b>Carol</b> pages: hello")]
        [TestCase("whisper", "<b>Carol</b> whispers, \"hello\"")]
        [TestCase("emit", "hello")]
        public void TheLogNamesTheSpeakerAsTheWebDoes(string kind, string line) => Assert.AreEqual(line, MushProtocol.NarrativeLine(kind, "Carol", "hello"));

        [Test]
        public void TheLogSaysAPoseOnce() => With("main-log", (stage, _) =>
        {
            StringAssert.Contains("Carol slides a chit across", stage.Words);
            StringAssert.DoesNotContain("Carol Carol", stage.Words);
        });

        [Test]
        public void AHelpPageHasNoMarks_AndItsParagraphsAreWhole()
        {
            string page = "First line\nof two (`help ports`).\n\n**Now** <port>\n\n- one\n  and more\n- two\n\n## Next\n\n| Key | Act |\n|--|--|\n| `w` | walk |\n\n```\n+ship 3 * 4 * 5\n```";
            var sections = TacSimHelpText.Sections(page).ToList();
            Assert.AreEqual("First line of two (<color=#A5E3FF>help ports</color>).\n\n<b>Now</b> ‹port›\n\n• one and more\n• two", sections[0]);
            Assert.AreEqual("<color=#6BE8FF><b>Next</b></color>\n\n• Key — Act\n• <color=#A5E3FF>w</color> — walk\n\n<color=#A5E3FF>    +ship 3 * 4 * 5</color>", sections[1]);
        }

        [Test]
        public void ALetterThatWasSentShowsWhereItWent() => With("mail-sent", (stage, _) =>
        {
            StringAssert.Contains("Re: Lunch — #3: delivered; #4: delivered", stage.Words);
            StringAssert.DoesNotContain("Alice:", stage.Words, "the sender is the player");
        });

        [Test]
        public void WhatIsUnknownIsLeftOut() => With("main-bridge", (stage, _) =>
        {
            StringAssert.DoesNotContain("()", stage.Words);
            stage.Game.TradeState.Rigs.Clock.Clear();
            stage.Tell("room", stage.Parts["rooms"]["bridge"]);
            stage.Pass(20);
            StringAssert.Contains("your time · bridge", stage.Hud.PlaceWords);
            StringAssert.DoesNotContain("ship time", stage.Hud.PlaceWords, "nobody told the time of the game");
        });

        [Test]
        public void AShipOfThePlayerHasItsNameOnTheStation() => With("sheet-ship", (stage, _) =>
        {
            StringAssert.DoesNotContain("NO CHARTER", stage.Words);
            StringAssert.Contains("ACTIVE HULL: Salt Moth", stage.Words);
            StringAssert.Contains("BERTH / PORT: Ceres Freeport", stage.Words);
        });

        [Test]
        public void TheWorksNameTheGoods() => With("trade-works", (stage, _) =>
        {
            StringAssert.Contains("5 carbon ore, run-of-mine → 4 carbon billet, pressed", stage.Words);
            StringAssert.DoesNotContain("5 carbon_ore", stage.Words);
        });

        [TestCase("quests-offer")]
        [TestCase("directory-operations")]
        [TestCase("unit-sections")]
        public void NoWindowShowsAnEntityOfHtml(string id) => With(id, (stage, _) => StringAssert.DoesNotContain("&amp;", stage.Words));

        [Test]
        public void TheSignInFormStartsEmpty() => With("login", (stage, _) =>
            Assert.AreEqual(string.Empty, stage.Hud.GetComponentsInChildren<InputField>().Single(field => ((Text)field.placeholder).text == "Account Name").text));

        // ---- The world --------------------------------------------------------------------------------------

        [Test]
        public void TheModelTakesThePlaceOfTheFigureOfSimpleShapes()
        {
            var root = new GameObject("Turntable");
            var model = new GameObject("TheModel");
            try
            {
                var spawner = root.AddComponent<TacSim.Character.CharacterVisualSpawner>();
                var profile = TacSimAvatarProfile.CreateDefault(PlayerAvatarPreset.StellarTrooperFemale);
                // The sheet draws the figure once before it has the catalog.
                spawner.BuildAvatarVisual(null, profile);
                var catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
                catalog.stellarTrooperFemaleModular = model;
                spawner.BuildAvatarVisual(catalog, profile);
                Assert.IsFalse(root.GetComponentsInChildren<Transform>(true).Any(part => part.name == "FallbackSuitRig"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(model);
            }
        }

        [Test]
        public void OneWhoComesToTheBridgeStandsBesideTheTank() => With("main-bridge", (stage, _) =>
        {
            var tank = stage.Game.ShipInterior.GetComponentsInChildren<Transform>(true).First(one => one.name == "HoloTankPedestal");
            var stands = stage.Game.ShipInterior.GetCompartmentSpawnWorldPos("bridge") - tank.parent.position;
            Assert.Greater(Mathf.Max(Mathf.Abs(stands.x - tank.localPosition.x), Mathf.Abs(stands.z - tank.localPosition.z)), 1.3f);
        });
    }
}
