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
    /// <summary>The room of the lists in the tab Jobs &amp; crew, which has a box for the words of the server at its foot.</summary>
    internal sealed partial class TacSimTerminalTabsTests
    {
        // ---- The room -----------------------------------------------------------------------------------------

        [TestCase("trade-jobs-passengers")]
        [TestCase("trade-jobs-salvage")]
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
                    var (from, to) = Place(stage, "JobsViewport");
                    Assert.AreEqual((lines == 0 ? 56f : Mathf.Floor(body * 0.2f), body), (to - from, to), $"the words at {screen}, {lines} lines");
                    var lists = parts.Where(part => part.name == "JobCardsPanel").ToList();
                    Assert.AreEqual(from - 4f, lists.Max(part => Place(stage, part).Foot), 0.01f, "a list reaches down to the words");
                    if (lines == 0)
                        foreach (var list in lists) Assert.Greater(High(stage, list.name), 175f, $"{list.name} at {screen}");
                    Body(stage).GetComponentsInChildren<ScrollRect>().ToList().ForEach(scroll => scroll.content.anchoredPosition = Vector2.zero);
                    stage.Hud.SwitchTradeTerminalTab(stage.Hud.ActiveTradeTab, autoQuery: false);
                    stage.Hud.AppendModalResponseLine(string.Empty, resetPreviousResponses: true);
                }
        });

        [Test]
        public void TheWordsGrowOverTheLowerEndOfTheLastList_AndMoveNoRow() => With("trade-jobs-passengers", stage =>
        {
            float From(string name) => Place(stage, name).Top;
            var before = From("JobCardsPanel");
            Assert.AreEqual(56f, High(stage, "JobsViewport"));
            Answers(stage, 2);
            Assert.AreEqual(56f, High(stage, "JobsViewport"), "two lines have room");
            Answers(stage, 3);
            Assert.AreEqual(5 * 13f * TacSimFonts.BuiltInLine + 8f, High(stage, "JobsViewport"), 0.01f);
            Assert.AreEqual(before, From("JobCardsPanel"));
            Answers(stage, 60);
            Assert.AreEqual(132f, High(stage, "JobsViewport"), "from there on it scrolls");
            Assert.AreEqual(before, From("JobCardsPanel"));
            Assert.Greater(High(stage, "JobCardsPanel"), 100f);
        });

        [Test]
        public void TheWordsGiveTheirRoomBack_ButNotWhereRowsWouldMoveDownForIt() => With("trade-jobs-passengers", stage =>
        {
            var content = Body(stage).transform.Find("JobCardsPanel").GetComponent<ScrollRect>().content;
            Answers(stage, 64);
            // The next command begins with an empty log. The list is scrolled to its end, and a higher one would pull its rows down.
            content.anchoredPosition = new Vector2(0f, 120f);
            stage.Hud.AppendModalResponseLine("+market/post", resetPreviousResponses: true);
            Assert.AreEqual(132f, High(stage, "JobsViewport"));
            // The player looks at the upper end again.
            content.anchoredPosition = Vector2.zero;
            stage.Hud.AppendModalResponseLine("Done.");
            Assert.AreEqual(56f, High(stage, "JobsViewport"));
            Answers(stage, 64);
            content.anchoredPosition = new Vector2(0f, 120f);
            stage.Hud.AppendModalResponseLine("+market/post", resetPreviousResponses: true);
            stage.PressNamed("TradeTab_Prices");
            stage.PressNamed("TradeTab_Jobs");
            Assert.AreEqual(56f, High(stage, "JobsViewport"), "nothing was under the mouse while the tab was away");
        });
    }
}
