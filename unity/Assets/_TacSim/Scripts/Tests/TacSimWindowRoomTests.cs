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
    /// <summary>Where the windows and the parts around them stand, on a screen with the letters at 150 percent and at 100.</summary>
    [TestFixture]
    internal sealed class TacSimWindowRoomTests
    {
        private static readonly Vector2 Small = new Vector2(1280f, 720f);
        private static readonly Vector2 Large = new Vector2(1920f, 1080f);

        private static void With(string id, Action<ScreenStage, TacSimWindowRoom> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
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
        [TestCase("main-ask-confirm")]
        public void AWindowIsWholeOnTheScreen_AndCoversNoPartInHalf(string id) => With(id, (stage, room) =>
        {
            foreach (var screen in new[] { Large, Small })
            {
                var window = room.Windows.Single(one => one.gameObject.activeSelf);
                room.Arrange(screen, false);
                var made = stage.Hud.Room.MadeSize(window);
                var place = Shown(window, made, screen);
                Assert.GreaterOrEqual(place.yMin, 0f, id);
                Assert.LessOrEqual(place.yMax, screen.y - TacSimWindowRoom.BelowTopStrip + 0.01f, "the strip at the top stays whole");
                foreach (string name in TacSimWindowRoom.PartNames.Where(name => Seen(room.Named(name))))
                    Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), screen)), $"{id} covers a piece of {name} at {screen.x}");
            }
        });

        [Test]
        public void TheWindowsStandAboveTheScene_TheQuestAndTheChat() => With("main-log", (_, room) =>
        {
            int highest = TacSimWindowRoom.PartNames.Select(room.Named).Where(part => part.parent == room.Windows.First().parent).Max(part => part.GetSiblingIndex());
            foreach (var window in room.Windows) Assert.Greater(window.GetSiblingIndex(), highest, window.name);
        });

        [Test]
        public void TheChatStepsBackUnderAWindow_ButNotFromOneWhoWrites() => With("trade-exchange", (_, room) =>
        {
            var chat = room.Named("CommsDrawer");
            bool Below() => room.Windows.All(window => window.GetSiblingIndex() > chat.GetSiblingIndex());
            room.Arrange(Small, false);
            Assert.IsFalse(Seen(chat));
            Assert.IsTrue(Below());
            room.Arrange(Small, true);
            Assert.IsTrue(Seen(chat));
            Assert.AreEqual(chat.parent.childCount - 1, chat.GetSiblingIndex(), "the player sees the whole line, and SEND");
            room.Arrange(Small, false);
            Assert.IsTrue(Below());
        });

        [Test]
        public void APressOnSendTakesTheFocus_ButTheChatStaysUntilTheMouseIsLetGo() => With("trade-exchange", (_, room) =>
        {
            var chat = room.Named("CommsDrawer");
            room.Arrange(Small, room.Writes(focused: false, pressed: true));
            Assert.IsFalse(Seen(chat), "a press in the window is no writing");
            room.Arrange(Small, room.Writes(focused: true, pressed: false));
            room.Arrange(Small, room.Writes(focused: false, pressed: true));
            Assert.IsTrue(Seen(chat));
            Assert.IsTrue(chat.GetComponent<CanvasGroup>().blocksRaycasts, "the button gets the press");
            room.Arrange(Small, room.Writes(focused: false, pressed: false));
            Assert.IsFalse(Seen(chat));
        });

        [TestCase("sheet-ship", "SHIP STATUS (+ship)", "> +ship")]
        [TestCase("directory-operations", "JOBS (+jobs)", "> +jobs")]
        [TestCase("main-key-help", "RUN", "> +ship")]
        [TestCase("simulator-lobby", null, "The server's answer")]
        [TestCase("chart-sky", null, "The server's answer")]
        public void AWindowThatCoversTheChatHasAStripWithTheAnswer(string id, string button, string says) => With(id, (stage, room) =>
        {
            stage.Hud.Room.Answered = false;
            room.Arrange(Small, false);
            var strip = room.Named(TacSimWindowRoom.AnswerStrip);
            Assert.IsFalse(Seen(strip), "nothing was asked");
            if (button != null) stage.Press(button);
            stage.Hud.AppendModalResponseLine("The server's answer");
            room.Arrange(Small, false);
            Assert.IsTrue(Seen(strip), id);
            Assert.AreEqual(strip.parent.childCount - 1, strip.GetSiblingIndex(), "no chart dims it");
            StringAssert.Contains(says, stage.Words);
            StringAssert.Contains("The server's answer", strip.GetComponentInChildren<Text>().text);
            var place = room.Place(strip, Small);
            foreach (var window in room.Windows.Where(one => one.gameObject.activeSelf && one.anchorMin == one.anchorMax))
                Assert.IsFalse(Shown(window, room.MadeSize(window), Small).Overlaps(place), "the strip covers no button");
            foreach (string name in TacSimWindowRoom.PartNames.Where(name => Seen(room.Named(name))))
                Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), Small)), name);
            if (button == null) return;
            room.Arrange(Large, false);
            Assert.AreEqual(!Seen(room.Named("CommsDrawer")), Seen(strip), "the chat says it where it can be seen");
        });

        [Test]
        public void AQuestionBeforeASecondPressIsSeenOverTheTradeWindowToo() => With("sailing-route", (stage, room) =>
        {
            var strip = room.Named(TacSimWindowRoom.AnswerStrip);
            stage.Hud.AppendModalResponseLine("The server's answer");
            room.Arrange(Small, false);
            Assert.IsFalse(Seen(strip), "the trade window shows an answer itself");
            stage.Game.ExecutePlayerCommand("+ship/undock ceres");
            room.Arrange(Small, false);
            Assert.IsTrue(Seen(strip));
            StringAssert.Contains("Press again to send", strip.GetComponentInChildren<Text>().text);
            string Button()
            {
                typeof(TacSimHudController).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(stage.Hud, null);
                return stage.Hud.SailingUndockLabelSnapshot;
            }
            Assert.AreEqual("Press Again to Leave", Button());
            TacSimSecondPress.DropWaiting();
            Assert.AreEqual("Clear & Undock", Button());
            Assert.AreEqual(strip.parent.childCount - 1, strip.GetSiblingIndex(), "over the window");
            room.AsksUntil = 0f;
            room.Arrange(Small, false);
            Assert.IsFalse(Seen(strip), "the time for the second press is over");
        });

        [Test]
        public void ANoteOfTheClientStandsFirstInTheStrip_AfterALongAnswer() => With("main-key-help", (stage, room) =>
        {
            stage.Press("RUN");
            for (int line = 0; line < 70; line++) stage.Hud.AppendModalResponseLine($"Line {line} of the answer");
            room.Arrange(Small, false);
            var answer = room.Named(TacSimWindowRoom.AnswerStrip).GetComponentInChildren<Text>();
            StringAssert.Contains("Line 69 of the answer", answer.text, "the newest line is kept");
            answer.rectTransform.anchoredPosition = new Vector2(0f, 200f);

            stage.Hud.KeybindHelp.SetMacroSlot(0, "Scrap", "+bay/scrap 3", persist: false);
            Assert.IsTrue(stage.Hud.KeybindHelp.TriggerMacroSlot(0));
            room.Arrange(Small, false);
            Assert.IsTrue(Seen(room.Named(TacSimWindowRoom.AnswerStrip)));
            StringAssert.Contains("Press again to send", answer.text.Split('\n')[0]);
            Assert.AreEqual(Vector2.zero, answer.rectTransform.anchoredPosition, "scrolled back to the top");
        });

        [TestCase("chart-sky")]
        [TestCase("quarry-ground")]
        [TestCase("options-display")]
        public void ABugCanBeReportedWhileTheScreenIsDimmed(string id) => With(id, (stage, room) =>
        {
            var chip = stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "BugReportChip");
            var place = (RectTransform)chip.transform;
            RectTransform Card(string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);
            foreach (var screen in new[] { Large, Small })
            {
                room.Arrange(screen, false);
                stage.Hud.SyncBugReportChip();
                Assert.IsTrue(chip.gameObject.activeInHierarchy);
                Assert.AreEqual(place.parent.childCount - 1, place.GetSiblingIndex(), "nothing dims it");
                Assert.AreEqual(Vector2.right, place.anchorMin, "in the corner at the bottom right");
                Assert.AreEqual(Vector2.right, place.anchorMax);
                var at = Rect.MinMaxRect(screen.x + place.offsetMin.x, place.offsetMin.y, screen.x + place.offsetMax.x, place.offsetMax.y);
                var window = id == "chart-sky" ? Shown(Card("SolarSystemMapCard"), room.MadeSize(Card("SolarSystemMapCard")), screen)
                    : id == "quarry-ground" ? room.Place(Card("GroundChartCard"), screen)
                    : TacSimWindowRoom.Fit(new Rect(-372f, -346f, 744f, 692f), screen, 8f, 8f, out _);
                Assert.IsFalse(at.Overlaps(window), $"on no window at {screen.x}");
                Assert.IsFalse(at.Overlaps(room.Place(room.Named(TacSimWindowRoom.AnswerStrip), screen)), "beside the answer");
            }

            int asked = 0;
            stage.Hud.OnBugReportRequested += () => asked++;
            chip.onClick.Invoke();
            Assert.AreEqual(1, asked);
            stage.Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Cinematic, save: false);
            stage.Hud.SyncBugReportChip();
            Assert.IsFalse(chip.gameObject.activeSelf, "the clean view has no buttons");
            stage.Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Standard, save: false);
        });

        private static void LateUpdate(ScreenStage stage) =>
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);

        [Test]
        public void EachFrameSetsTheSecondBugButton_AndTheHeightOfTheContacts()
        {
            With("options-display", (stage, _) =>
            {
                LateUpdate(stage);
                Assert.IsTrue(stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "BugReportChip").gameObject.activeSelf);
            });
            With("cockpit-seat", (stage, room) =>
            {
                Assert.Greater(stage.Hud.Overlays.ShownContactRows, 0);
                room.NoContacts = true;
                LateUpdate(stage);
                Assert.IsFalse(room.NoContacts);
            });
        }

        [Test]
        public void TheButtonAtTheTopIsEnoughBelowAWindow() => With("sheet-pilot", (stage, room) =>
        {
            room.Arrange(Small, false);
            stage.Hud.SyncBugReportChip();
            Assert.IsFalse(stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "BugReportChip").gameObject.activeSelf);
        });

        [Test]
        public void ContactsWithoutARowAreOnlyAHeader_AndTheGroundShowsThrough() => With("cockpit-seat", (stage, room) =>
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
            overview.BindControllers(null, null, null);
            overview.SyncOverview(TacSimActiveStage.SimulatorArena, forceImmediate: true);
            Assert.AreEqual(24f, Height(), 0.01f, "nothing in range");
            overview.SetFilter(TacticalOverviewFilter.Primary);
            Assert.Greater(Height(), 200f, "the player can take the filter off again");
        });

        [Test]
        public void TheCardOfTheTargetHasRoomAt125Percent() => With("cockpit-seat", (stage, room) =>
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
        public void TheSceneStandsBelowTheQuestOffer_AndStepsBackAtTheHelm()
        {
            With("main-log", (_, room) =>
            {
                room.Arrange(Small, false);
                var scene = room.Named("ActiveRpSceneBanner");
                Assert.IsTrue(Seen(scene));
                Assert.IsTrue(Seen(room.Named("RoomQuestActionBanner")));
                Assert.IsFalse(room.Place(scene, Small).Overlaps(room.Place(room.Named("RoomQuestActionBanner"), Small)));
            });
            foreach (string id in new[] { "space-bridge", "cockpit-seat" })
                With(id, (_, room) => Assert.IsFalse(room.Named("ActiveRpSceneBanner").gameObject.activeSelf, id));
        }

        [Test]
        public void TheWayfinderHasARowOfItsOwn_BesideTheCardOfTheTarget() => With("main-log", (stage, room) =>
        {
            var way = room.Named(TacSimWindowRoom.Wayfinder);
            way.gameObject.SetActive(true);
            room.Named("TargetUnitFrame").gameObject.SetActive(true);
            foreach (var screen in new[] { Large, Small })
            {
                foreach (bool offer in new[] { true, false })
                {
                    room.Named("RoomQuestActionBanner").gameObject.SetActive(offer);
                    room.Arrange(screen, false);
                    var place = room.Place(way, screen);
                    Assert.AreEqual(offer ? 154f : 114f, screen.y - place.yMax, 0.01f);
                    foreach (string name in new[] { "RoomQuestActionBanner", "ActiveRpSceneBanner", "TargetUnitFrame", "PlayerUnitFrame", "TopRightClockPill", "TopStrip" })
                        if (Seen(room.Named(name))) Assert.IsFalse(place.Overlaps(room.Place(room.Named(name), screen)), $"{name} at {screen.x}");
                }
            }
        });

        [TestCase("cockpit-seat")]
        [TestCase("replay-match")]
        [TestCase("space-bridge")]
        [TestCase("space-docking")]
        [TestCase("quarry-site")]
        public void InAFightNoCardLiesOverAnother(string id) => With(id, (stage, room) =>
        {
            foreach (var screen in new[] { Large, Small })
            {
                room.Arrange(screen, false);
                if (room.Named("CommsDrawer") is { } chat) chat.offsetMax = new Vector2(436f, room.ChatTop(screen.y));
                string[] names = TacSimWindowRoom.MiddleNames.Concat(TacSimWindowRoom.RightCards).Concat(new[]
                {
                    "PlayerUnitFrame", "TargetUnitFrame", "TopRightClockPill", "RoomQuestActionBanner", "ActiveRpSceneBanner", "CommsDrawer",
                    "ArenaCombatFeedPanel", "OwnPlatformCard", "ArenaTargetInspectCard", "ArenaArmorSchematic", "ArenaSquadOrderBar",
                }).Distinct().Where(name => Seen(room.Named(name))).ToArray();
                Assert.Greater(names.Length, 2);
                for (int a = 0; a < names.Length; a++)
                    for (int b = 0; b < a; b++)
                        // A line of news passes over the tape of the compass and is gone again.
                        if (names[a] != "ArenaBannerLine" && names[b] != "ArenaBannerLine")
                            Assert.IsFalse(room.Place(room.Named(names[a]), screen).Overlaps(room.Place(room.Named(names[b]), screen)), $"{names[a]} and {names[b]} at {screen.x}");
            }
        });

        [Test]
        public void TheLinesOfNewsStandBelowOneAnother_AndBelowTheMatchLine() => With("cockpit-seat", (stage, room) =>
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
            foreach (string id in new[] { "coop-treasury", "coop-vaults", "coop-assets", "trade-listings", "trade-atlas", "trade-posture", "trade-operations", "trade-bench" })
                With(id, (stage, _) =>
                {
                    var body = new[] { stage.Hud.EconomyPanels.HistoryTabBody, stage.Hud.EconomyPanels.IndustryTabBody }.Single(tab => tab.activeSelf);
                    var panes = body.transform.Cast<Transform>().Select(pane => (RectTransform)pane).Where(Seen).ToList();
                    foreach (var pane in panes.Where(pane => pane.anchorMin.y == 1f))
                        Assert.GreaterOrEqual(pane.offsetMin.y, -TacSimEconomyPanels.BodyHeight - 0.01f, $"{id}: {pane.name}");
                    // What the server answers to a button of the pane stands below it.
                    var log = panes.Single(pane => pane.name == "HistoryViewport" || pane.name == "IndustryViewport");
                    float height = (log.anchorMax.y - log.anchorMin.y) * TacSimEconomyPanels.BodyHeight + log.offsetMax.y - log.offsetMin.y;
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
        public void EveryButtonOfTheClientKeepsItsWordsWhole() => With("cockpit-seat", (stage, _) =>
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
            StringAssert.DoesNotContain("08:15", stage.Words, "no room told the time");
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
            StringAssert.Contains("5 carbon ore, run-of-mine -> 4 carbon billet, pressed", stage.Words);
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
