using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// History, Jobs, Works and Sailing in the window of the trade terminal: their lists have the height, the box for the server's words has
    /// what the words need, and no row moves under the mouse for it. And the help page, which stands in place of the open tab.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimTerminalTabsTests
    {
        private static readonly Vector2 Board = new Vector2(1600f, 900f), Wide = new Vector2(2133f, 900f), Large = new Vector2(1920f, 1080f);
        private static readonly string[] Lists =
        {
            "BookCardsPanel", "VaultLotInspectorPanel", "TreasuryGovernancePanel", "AssetsPanel", "VaultsPanel", "JobCardsPanel", "IndustryOrderCardsPanel", "IndustryCatalogPanel", "OperationsPanel",
        };

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            check(stage);
        }

        private static void Frame(ScreenStage stage, Vector2? screen = null)
        {
            ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = screen ?? Board;
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
        }

        /// <summary>The clock of a picture counts the frames.</summary>
        private static void Later(float seconds) =>
            typeof(UnityEngine.Time).GetProperty(nameof(UnityEngine.Time.frameCount)).GetSetMethod(true).Invoke(null, new object[] { UnityEngine.Time.frameCount + Mathf.RoundToInt(seconds * 60f) });

        private static GameObject Body(ScreenStage stage) => stage.Hud.Terminal.Root.transform.Cast<Transform>().Single(one => one.name.EndsWith("TabBody") && one.gameObject.activeSelf).gameObject;

        private static bool Seen(RectTransform part) => part.gameObject.activeSelf && !(part.GetComponent<CanvasGroup>() is { } group && group != null && group.alpha <= 0f);

        /// <summary>From where to where a part of the body stands, down from its upper end.</summary>
        private static (float Top, float Foot) Place(ScreenStage stage, RectTransform part)
        {
            float high = stage.Hud.Terminal.BodyHeight;
            return ((1f - part.anchorMax.y) * high - part.offsetMax.y, (1f - part.anchorMin.y) * high - part.offsetMin.y);
        }

        private static (float Top, float Foot) Place(ScreenStage stage, string name) => Place(stage, (RectTransform)Body(stage).transform.Find(name));

        private static float High(ScreenStage stage, string name)
        {
            var (top, foot) = Place(stage, name);
            return foot - top;
        }

        private static string BoxOf(ScreenStage stage) => Body(stage).name switch { "HistoryTabBody" => "HistoryViewport", "JobsTabBody" => "JobsViewport", _ => "IndustryViewport" };

        private static void Answers(ScreenStage stage, int lines)
        {
            for (int i = 0; i < lines; i++) stage.Game.SimulateServerSystemLineForTests($"Line {i} of the answer.");
        }

        // ---- The room -----------------------------------------------------------------------------------------

        [TestCase("trade-history")]
        [TestCase("trade-listings")]
        [TestCase("trade-listings-refused")]
        [TestCase("coop-treasury")]
        [TestCase("coop-vaults")]
        [TestCase("coop-assets")]
        [TestCase("trade-jobs")]
        [TestCase("trade-jobs-salvage")]
        [TestCase("trade-works")]
        [TestCase("trade-bay")]
        [TestCase("trade-atlas")]
        [TestCase("trade-posture")]
        [TestCase("trade-bench")]
        [TestCase("trade-operations")]
        [TestCase("trade-advisors")]
        public void TheListsHaveTheHeight_AndNothingStandsOnAnotherPart(string id) => With(id, stage =>
        {
            foreach (var screen in new[] { Board, Wide, Large })
                foreach (int lines in new[] { 0, 64 })
                {
                    Frame(stage, screen);
                    Answers(stage, lines);
                    float body = stage.Hud.Terminal.BodyHeight;
                    var parts = Body(stage).transform.Cast<RectTransform>().Where(Seen).ToList();
                    foreach (var part in parts)
                    {
                        var (top, foot) = Place(stage, part);
                        Assert.IsTrue(top >= -0.01f && foot <= body + 0.01f && foot > top, $"{part.name} from {top} to {foot} of {body} at {screen}");
                        foreach (var other in parts.Where(other => other != part))
                            Assert.IsTrue(Place(stage, other).Foot <= top + 0.01f || Place(stage, other).Top >= foot - 0.01f, $"{part.name} and {other.name} at {screen}, {lines} lines");
                    }
                    var (from, to) = Place(stage, BoxOf(stage));
                    float least = Body(stage).name == "JobsTabBody" ? 56f : 40f;
                    Assert.AreEqual((lines == 0 ? least : Mathf.Floor(body * 0.2f), body), (to - from, to), $"the words at {screen}, {lines} lines");
                    var lists = parts.Where(part => Lists.Contains(part.name)).ToList();
                    Assert.AreEqual(from - 4f, lists.Max(part => Place(stage, part).Foot), 0.01f, "a list reaches down to the words");
                    // Before this cut 158 for each list of the works, and 132 for the books.
                    if (lines == 0 && id != "trade-listings" && id != "trade-advisors")
                        foreach (var list in lists) Assert.Greater(High(stage, list.name), 175f, $"{list.name} at {screen}");
                    if (id == "trade-advisors") Assert.Greater(High(stage, "IndustryOrderCardsPanel"), High(stage, "IndustryCatalogPanel"), "hundreds of cards");
                    Body(stage).GetComponentsInChildren<ScrollRect>().ToList().ForEach(scroll => scroll.content.anchoredPosition = Vector2.zero);
                    stage.Hud.SwitchTradeTerminalTab(stage.Hud.ActiveTradeTab, autoQuery: false);
                    stage.Hud.AppendModalResponseLine(string.Empty, resetPreviousResponses: true);
                }
        });

        [Test]
        public void TheWordsGrowOverTheLowerEndOfTheLastList_AndMoveNoRow() => With("trade-works", stage =>
        {
            float From(string name) => Place(stage, name).Top;
            var before = (Place(stage, "IndustryOrderCardsPanel"), From("IndustryCatalogPanel"));
            Assert.AreEqual(40f, High(stage, "IndustryViewport"));
            Answers(stage, 2);
            Assert.AreEqual(40f, High(stage, "IndustryViewport"), "two lines have room");
            Answers(stage, 3);
            Assert.AreEqual(5 * 13f * TacSimFonts.BuiltInLine + 8f, High(stage, "IndustryViewport"), 0.01f);
            Assert.AreEqual(before, (Place(stage, "IndustryOrderCardsPanel"), From("IndustryCatalogPanel")));
            Answers(stage, 60);
            Assert.AreEqual(132f, High(stage, "IndustryViewport"), "from there on it scrolls");
            Assert.AreEqual(before, (Place(stage, "IndustryOrderCardsPanel"), From("IndustryCatalogPanel")));
            Assert.Greater(High(stage, "IndustryCatalogPanel"), 100f);
        });

        [Test]
        public void TheWordsGiveTheirRoomBack_ButNotWhereRowsWouldMoveDownForIt() => With("trade-works", stage =>
        {
            var content = Body(stage).transform.Find("IndustryCatalogPanel").GetComponent<ScrollRect>().content;
            Answers(stage, 64);
            // The next command begins with an empty log. The list is scrolled to its end, and a higher one would pull its rows down.
            content.anchoredPosition = new Vector2(0f, 120f);
            stage.Hud.AppendModalResponseLine("+works/order", resetPreviousResponses: true);
            Assert.AreEqual(132f, High(stage, "IndustryViewport"));
            // The player looks at the upper end again.
            content.anchoredPosition = Vector2.zero;
            stage.Hud.AppendModalResponseLine("Done.");
            Assert.AreEqual(40f, High(stage, "IndustryViewport"));
            Answers(stage, 64);
            content.anchoredPosition = new Vector2(0f, 120f);
            stage.Hud.AppendModalResponseLine("+works/order", resetPreviousResponses: true);
            stage.PressNamed("TradeTab_Jobs");
            stage.PressNamed("TradeTab_Industry");
            Assert.AreEqual(40f, High(stage, "IndustryViewport"), "nothing was under the mouse while the tab was away");
        });

        [Test]
        public void TheWordsKeepTheirHeight_WhileAFirstPressWaits() => With("trade-listings-confirm", stage =>
        {
            Assert.IsTrue(stage.Hud.EconomyPanels.WaitsForSecondPress);
            float before = High(stage, "HistoryViewport");
            Answers(stage, 30);
            Assert.AreEqual(before, High(stage, "HistoryViewport"), "the button can be in the last row");
            stage.Hud.EconomyPanels.DisarmConfirm();
            Answers(stage, 1);
            Assert.AreEqual(132f, High(stage, "HistoryViewport"));
        });

        [Test]
        public void ALongLineCountsWithEveryLineThatItTakes_AlsoAtAnotherWidth() => With("trade-works", stage =>
        {
            // A letter is 8 wide in the tests, and the words have 1042: 130 letters.
            stage.Hud.AppendModalResponseLine(string.Join(" ", Enumerable.Repeat("seventy", 80)), resetPreviousResponses: true);
            float narrow = High(stage, "IndustryViewport");
            Assert.AreEqual(5 * 13f * TacSimFonts.BuiltInLine + 8f, narrow, 0.01f);
            Frame(stage, Wide);
            Assert.AreEqual(4 * 13f * TacSimFonts.BuiltInLine + 8f, High(stage, "IndustryViewport"), 0.01f);
        });

        [TestCase("sailing-plan")]
        [TestCase("sailing-plan-held")]
        [TestCase("sailing-draft-refused")]
        public void ThePlanHasRoom_AndTheAnswersUnderItToo(string id) => With(id, stage =>
        {
            foreach (var screen in new[] { Board, Wide, Large })
            {
                Frame(stage, screen);
                var box = (RectTransform)Body(stage).transform.Find("SailingOutputViewport");
                var (top, foot) = Place(stage, box);
                Assert.AreEqual(stage.Hud.Terminal.BodyHeight, foot);
                RectTransform Part(string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).First(part => part.name == name);
                var plan = Part("SailingOrdersCardsPanel");
                var answers = Part("SailingTextScrollViewport");
                Assert.Greater(plan.offsetMax.y - plan.offsetMin.y, 180f, $"the plan at {screen}");
                Assert.LessOrEqual(-plan.offsetMin.y, -answers.offsetMax.y, "the answers begin under it");
                Assert.GreaterOrEqual(foot - top + answers.offsetMax.y, 80f, $"the answers at {screen}");
            }
        });

        // ---- The help page ------------------------------------------------------------------------------------

        private static readonly TradeTerminalTab[] Tabs = (TradeTerminalTab[])Enum.GetValues(typeof(TradeTerminalTab));

        private static GameObject Page(ScreenStage stage) => stage.Hud.Terminal.Root.transform.Find(TacSimTerminalHelp.Name).gameObject;
        private static string Reads(ScreenStage stage) => string.Join("\n", Page(stage).GetComponentsInChildren<Text>().Select(text => text.text).Where(text => text.Length > 0));
        private static string[] Bodies(ScreenStage stage) =>
            stage.Hud.Terminal.Root.transform.Cast<Transform>().Where(one => one.name.EndsWith("TabBody") && one.gameObject.activeSelf).Select(one => one.name).ToArray();

        private static void Answer(ScreenStage stage, string title = "Trading", string page = "One.\n## Two\nThree.")
        {
            stage.Game.SimulateServerSystemLineForTests(title);
            stage.Game.SimulateServerSystemLineForTests(page);
        }

        /// <summary>On the board, with a server that says nothing about help by itself.</summary>
        private static void WithHelp(Action<ScreenStage, List<string>> check) => With("trade-exchange", stage =>
        {
            stage.Server.Other = null;
            var asked = new List<string>();
            stage.Game.OnCommandDispatched += asked.Add;
            Later(1f);
            check(stage, asked);
        });

        [Test]
        public void NothingOfATabIsOnTheScreen_WhileItsHelpIs() => WithHelp((stage, asked) =>
        {
            foreach (var tab in Tabs)
            {
                stage.PressNamed(TacSimTerminal.TabName + tab);
                string[] was = Bodies(stage);
                Assert.AreEqual(1, was.Length, $"{tab}");
                stage.PressNamed(TacSimTerminal.HelpName);
                Assert.IsTrue(Page(stage).activeSelf);
                CollectionAssert.IsEmpty(Bodies(stage), $"{tab}: it waits for the page");
                Answer(stage);
                CollectionAssert.IsEmpty(Bodies(stage), $"{tab}");
                stage.Hud.DrawTerminal();
                stage.Hud.RefreshTradeTerminal();
                CollectionAssert.IsEmpty(Bodies(stage), $"{tab}: a feed came");
                stage.PressNamed(TacSimTerminalHelp.CloseName);
                Assert.IsFalse(Page(stage).activeSelf);
                CollectionAssert.AreEqual(was, Bodies(stage), $"{tab}");
                Later(10f);
            }
        });

        [Test]
        public void HelpWaits_SaysThatNoAnswerCame_AndAsksAgain() => WithHelp((stage, asked) =>
        {
            var line = stage.Hud.Terminal.Root.GetComponentsInChildren<Transform>().Single(one => one.name == TacSimTerminal.HelpName).Find("OpenLine").gameObject;
            Assert.IsFalse(line.activeSelf);
            stage.PressNamed(TacSimTerminal.HelpName);
            Assert.IsTrue(line.activeSelf, "the word wears its open look");
            CollectionAssert.AreEqual(new[] { "help trade" }, asked);
            StringAssert.Contains("Loading...", Reads(stage));
            Later(4.9f);
            Frame(stage);
            StringAssert.Contains("Loading...", Reads(stage));
            StringAssert.DoesNotContain("Try again", Reads(stage));
            Later(0.2f);
            Frame(stage);
            StringAssert.Contains("No answer from the game.", Reads(stage));
            StringAssert.DoesNotContain("Loading...", Reads(stage));
            stage.PressNamed(TacSimTerminalHelp.AgainName);
            CollectionAssert.AreEqual(new[] { "help trade", "help trade" }, asked);
            StringAssert.Contains("Loading...", Reads(stage));
            Answer(stage);
            StringAssert.StartsWith("Trading\n", Reads(stage));
            StringAssert.Contains("Three.", Reads(stage));
            StringAssert.DoesNotContain("Loading...", Reads(stage));
            StringAssert.DoesNotContain("Try again", Reads(stage));
            Later(60f);
            Frame(stage);
            StringAssert.Contains("Three.", Reads(stage), "the page stays");
        });

        [Test]
        public void ASecondPressCloses_ButNotTheOneOfADoubleClick() => WithHelp((stage, asked) =>
        {
            stage.PressNamed(TacSimTerminal.HelpName);
            Later(0.2f);
            stage.PressNamed(TacSimTerminal.HelpName);
            Assert.IsTrue(Page(stage).activeSelf);
            Assert.AreEqual(1, asked.Count);
            Later(0.3f);
            stage.PressNamed(TacSimTerminal.HelpName);
            Assert.IsFalse(Page(stage).activeSelf);
            // Open again before the answer: the first question is enough.
            stage.PressNamed(TacSimTerminal.HelpName);
            Assert.AreEqual((true, 1), (Page(stage).activeSelf, asked.Count));
            Answer(stage);
            StringAssert.Contains("Three.", Reads(stage));
        });

        [Test]
        public void ALateAnswerDoesNotOpenOverWhatThePlayerDoesNow_AndATypedPageDoes() => WithHelp((stage, asked) =>
        {
            stage.PressNamed(TacSimTerminal.HelpName);
            stage.PressNamed("TradeTab_Industry");
            Assert.IsFalse(Page(stage).activeSelf, "another tab closes it");
            Answer(stage);
            Assert.IsFalse(Page(stage).activeSelf);
            StringAssert.DoesNotContain("Trading", stage.Hud.EconomyPanels.IndustryTabBody.transform.Find("IndustryViewport").GetComponentInChildren<Text>().text);
            Answer(stage, "Works", "The works.\n## Orders\nThey take slots.");
            Assert.IsTrue(Page(stage).activeSelf, "this one was typed");
            StringAssert.StartsWith("Works\n", Reads(stage));

            // An answer that never came does not eat a page that is typed much later.
            stage.PressNamed(TacSimTerminalHelp.CloseName);
            stage.PressNamed(TacSimTerminal.HelpName);
            stage.PressNamed(TacSimTerminalHelp.CloseName);
            Later(TacSimTerminalHelp.LateSeconds + 1f);
            Answer(stage);
            Assert.IsTrue(Page(stage).activeSelf);
        });

        [Test]
        public void ThePageStartsAtItsTop_AndTheSamePageAgainStaysWhereItIsRead() => WithHelp((stage, asked) =>
        {
            stage.PressNamed(TacSimTerminal.HelpName);
            string page = "Start.\n## A\n" + string.Join("\n\n", Enumerable.Range(0, 80).Select(i => $"Paragraph {i}."));
            Answer(stage, page: page);
            var content = (RectTransform)Page(stage).transform.Find("TradeHelpViewport").Find(TacSimTerminalHelp.ContentName);
            Assert.Greater(content.sizeDelta.y, 80 * 21f, "every line has its height");
            foreach (var text in content.GetComponentsInChildren<Text>()) Assert.LessOrEqual(text.rectTransform.offsetMax.x, TacSimTerminalHelp.Widest + 20f);
            content.anchoredPosition = new Vector2(0f, 300f);
            Answer(stage, page: page);
            Frame(stage, Wide);
            Assert.AreEqual(300f, content.anchoredPosition.y);
            Assert.AreEqual(stage.Hud.Terminal.BodyWidth - 16f, ((RectTransform)Page(stage).transform.Find($"{TacSimTerminalHelp.CloseName}_Box")).offsetMax.x, 0.01f, "the head is as wide as the window");
            foreach (var text in content.GetComponentsInChildren<Text>()) Assert.LessOrEqual(text.rectTransform.offsetMax.x, TacSimTerminalHelp.Widest + 20f, "a line of 1,600 cannot be read");
            Answer(stage, "Works", page.Replace("Paragraph", "Slot"));
            Assert.AreEqual(0f, content.anchoredPosition.y);
            Assert.AreEqual(2, content.GetComponentsInChildren<Text>().Length);
        });

        [Test]
        public void WithoutAConnectionTryAgainSaysWhy_AndCloseHelpStillCloses() => WithHelp((stage, asked) =>
        {
            stage.PressNamed(TacSimTerminal.HelpName);
            stage.SetConnection(MushWsConnectionState.Reconnecting, 3.0);
            Later(6f);
            Frame(stage);
            StringAssert.Contains("Reconnecting. Nothing can be sent now.", Reads(stage));
            var again = Page(stage).GetComponentsInChildren<Button>().Single(one => one.name == TacSimTerminalHelp.AgainName);
            Assert.IsFalse(again.interactable);
            stage.SetConnection(MushWsConnectionState.Online, 0.0);
            Later(1f);
            Frame(stage);
            Assert.IsTrue(again.interactable);
            StringAssert.DoesNotContain("Reconnecting", Reads(stage));
            stage.SetConnection(MushWsConnectionState.Reconnecting, 3.0);
            stage.PressNamed(TacSimTerminalHelp.CloseName);
            Assert.IsFalse(Page(stage).activeSelf);
        });

        [Test]
        public void NoFirstPressAndNoFieldWaitUnderTheHelp() => With("trade-listings-confirm", stage =>
        {
            stage.Server.Other = null;
            Assert.IsTrue(stage.Hud.EconomyPanels.WaitsForSecondPress);
            stage.PressNamed(TacSimTerminal.HelpName);
            Assert.IsFalse(stage.Hud.EconomyPanels.WaitsForSecondPress);
            stage.PressNamed(TacSimTerminalHelp.CloseName);
            Assert.IsFalse(stage.Hud.EconomyPanels.WaitsForSecondPress);
        });

        [Test]
        public void HelpClosesWithTheWindow_AndWithTheCharacter() => WithHelp((stage, asked) =>
        {
            stage.PressNamed(TacSimTerminal.HelpName);
            stage.Hud.CloseTradeTerminal();
            Assert.IsFalse(Page(stage).activeSelf);
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange);
            Assert.IsFalse(Page(stage).activeSelf);
            Assert.AreEqual(1, Bodies(stage).Length);
            // The next character types it, and gets it.
            stage.Hud.ResetSessionState();
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange);
            Answer(stage);
            Assert.IsTrue(Page(stage).activeSelf);
        });

        // ---- Esc in a field -----------------------------------------------------------------------------------

        /// <summary>The keys of CI's stand-in for the engine. The editor has none that a test can press.</summary>
        private static T Keys<T>(Type of, string name) where T : class
        {
            var keys = of.GetField(name)?.GetValue(null) as T;
            if (keys == null) Assert.Ignore("Unity lets no test press a key.");
            return keys;
        }

        private static void WithKeys(string id, Action<ScreenStage> check) => With(id, stage =>
        {
            var before = EventSystem.current;
            var events = new GameObject("Events").AddComponent<EventSystem>();
            EventSystem.current = events;
            try { check(stage); }
            finally
            {
                EventSystem.current = before;
                UnityEngine.Object.DestroyImmediate(events.gameObject);
            }
        });

        /// <summary>The player has written "4" in the field a frame ago, and what stood there is gone.</summary>
        private static void Writes(ScreenStage stage, InputField field)
        {
            field.DeactivateInputField();
            field.SetTextWithoutNotify("before");
            field.ActivateInputField();
            EventSystem.current.SetSelectedGameObject(field.gameObject);
            field.text = "4";
            stage.Hud.NoteWhoHasTheKeys();
        }

        /// <summary>A frame with these letters and then Esc in it. The selected field gets the keys before the client does, as in the engine.</summary>
        private static void Esc(ScreenStage stage, string letters = "")
        {
            var coming = Keys<Queue<Event>>(typeof(Event), "Coming");
            var pressed = Keys<HashSet<KeyCode>>(typeof(Input), "Pressed");
            foreach (char letter in letters) coming.Enqueue(new Event { character = letter });
            coming.Enqueue(new Event { keyCode = KeyCode.Escape });
            pressed.Add(KeyCode.Escape);
            try
            {
                var events = EventSystem.current;
                if (events.currentSelectedGameObject != null) events.currentSelectedGameObject.GetComponent<InputField>().OnUpdateSelected(new BaseEventData(events));
                stage.Hud.HandleEscape();
            }
            finally
            {
                coming.Clear();
                pressed.Clear();
            }
            stage.Hud.NoteWhoHasTheKeys();
        }

        /// <summary>Where a part stands in the window. A desk that is drawn again makes its fields anew.</summary>
        private static string PathOf(ScreenStage stage, Transform part)
        {
            string path = string.Empty;
            for (; part != stage.Hud.Terminal.Root.transform; part = part.parent) path = $"/{part.GetSiblingIndex()} {part.name}{path}";
            return path;
        }

        [TestCase("trade-exchange", 1)]
        [TestCase("trade-history", 20)]
        [TestCase("trade-jobs", 6)]
        [TestCase("trade-jobs-salvage", 9)]
        [TestCase("trade-works", 10)]
        [TestCase("trade-mind-berth", 12)]
        [TestCase("sailing-plan", 4)]
        [TestCase("sailing-draft", 5)]
        [TestCase("sailing-draft-refused", 5)]
        public void TheFirstEscLeavesAnyFieldOfTheTab_AndTheWordsStay(string id, int least) => WithKeys(id, stage =>
        {
            var hud = stage.Hud;
            var tab = hud.ActiveTradeTab;
            List<InputField> Fields() => Body(stage).GetComponentsInChildren<InputField>(true).ToList();
            // The field for the amount of a row goes away when the player leaves it, and has a test of its own.
            var paths = Fields().Where(field => field != hud.Sale.Field.Input).Select(field => PathOf(stage, field.transform)).ToList();
            Assert.GreaterOrEqual(paths.Count, least);
            foreach (string path in paths)
            {
                hud.BatchQueue.Enqueue(new[] { "+market/buy #63=1 go max=20000", "+market/buy #64=1 go max=9700" }, _ => { });
                stage.Server.Pass(1);
                int sent = stage.Server.Commands.Count;
                var field = Fields().Single(one => PathOf(stage, one.transform) == path);
                Writes(stage, field);
                Esc(stage, "2");
                Assert.AreEqual("42", field.textComponent.text, $"{path} shows what was typed");
                stage.Server.Pass(1);
                var now = Fields().SingleOrDefault(field => PathOf(stage, field.transform) == path);
                Assert.IsNotNull(now, path);
                Assert.AreEqual(("42", false, true, true, sent), (now.text, hud.IsTextInputFocused, hud.IsTradePanelOpen, hud.BatchQueue.IsInFlight, stage.Server.Commands.Count), path);
                Assert.IsNull(EventSystem.current.currentSelectedGameObject, "Enter would open the field again");

                Esc(stage);
                Assert.AreEqual((false, false), (hud.IsTradePanelOpen, hud.BatchQueue.IsInFlight), path);
                hud.OpenTerminal(tab);
            }
        });

        [Test]
        public void TheLimitOfADraftIsWhatWasTyped_AlsoWhenThePlanIsDrawnAgain() => WithKeys("sailing-draft", stage =>
        {
            var hud = stage.Hud;
            int at = hud.PlanDraft.Orders.FindIndex(order => order.LimitWord.Length > 0);
            Writes(stage, hud.SailingPlanRowsForTests.Boxes.First());
            Esc(stage, "2");
            Assert.AreEqual("42", hud.PlanDraft.Orders[at].Limit);
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs);
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("42", hud.SailingPlanRowsForTests.Boxes.First().text);
        });

        [Test]
        public void EscInAFieldDropsAFirstPress() => WithKeys("trade-listings-confirm", stage =>
        {
            Assert.IsTrue(stage.Hud.EconomyPanels.WaitsForSecondPress);
            Writes(stage, Body(stage).GetComponentsInChildren<InputField>().First());
            Esc(stage);
            Assert.AreEqual((false, true), (stage.Hud.EconomyPanels.WaitsForSecondPress, stage.Hud.IsTradePanelOpen));
        });

        /// <summary>The field under another window can still have the keys, and a window over it has fields of its own.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AWindowOverTheTerminalClosesAtOnce(bool typesThere) => WithKeys("sailing-plan", stage =>
        {
            var hud = stage.Hud;
            if (!typesThere) Writes(stage, Body(stage).GetComponentsInChildren<InputField>().First());
            hud.CommandPalette.SetOpen(true);
            var search = hud.WindowStack.TopWindow.GetComponentsInChildren<InputField>().First();
            if (typesThere) Writes(stage, search);
            Esc(stage, "2");
            Assert.AreEqual((false, true), (hud.CommandPalette.IsOpen, hud.IsTradePanelOpen));
        });

        [Test]
        public void OutsideOfTheTerminalEscTakesTheWordsBack()
        {
            var go = new GameObject("Plain");
            try
            {
                var field = TacSimTextFields.AddTo(go);
                field.text = "before";
                field.ActivateInputField();
                field.text = "after";
                var pressed = Keys<HashSet<KeyCode>>(typeof(Input), "Pressed");
                pressed.Add(KeyCode.Escape);
                Keys<Queue<Event>>(typeof(Event), "Coming").Enqueue(new Event { keyCode = KeyCode.Escape });
                try { field.OnUpdateSelected(new BaseEventData(null)); }
                finally { pressed.Clear(); }
                Assert.AreEqual(("before", false), (field.text, field.isFocused));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
