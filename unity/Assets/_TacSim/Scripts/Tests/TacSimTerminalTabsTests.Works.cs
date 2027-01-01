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
    /// <summary>The room of the lists, which the works shares with the other old tabs.</summary>
    internal sealed partial class TacSimTerminalTabsTests
    {
        private static readonly string[] Lists =
        {
            "BookCardsPanel", "VaultLotInspectorPanel", "TreasuryGovernancePanel", "AssetsPanel", "VaultsPanel", "JobCardsPanel", "IndustryOrderCardsPanel", "IndustryCatalogPanel", "OperationsPanel",
        };

        // ---- The room -----------------------------------------------------------------------------------------

        [TestCase("trade-history")]
        [TestCase("trade-listings")]
        [TestCase("trade-listings-refused")]
        [TestCase("coop-treasury")]
        [TestCase("coop-vaults")]
        [TestCase("coop-assets")]
        [TestCase("trade-jobs")]
        [TestCase("trade-jobs-salvage")]
        [TestCase("works-older")]
        [TestCase("trade-bay")]
        [TestCase("trade-atlas")]
        [TestCase("trade-posture")]
        [TestCase("trade-bench")]
        [TestCase("trade-operations")]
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
                    if (lines == 0 && id != "trade-listings")
                        foreach (var list in lists) Assert.Greater(High(stage, list.name), 175f, $"{list.name} at {screen}");
                    Body(stage).GetComponentsInChildren<ScrollRect>().ToList().ForEach(scroll => scroll.content.anchoredPosition = Vector2.zero);
                    stage.Hud.SwitchTradeTerminalTab(stage.Hud.ActiveTradeTab, autoQuery: false);
                    stage.Hud.AppendModalResponseLine(string.Empty, resetPreviousResponses: true);
                }
        });

        [Test]
        public void TheWordsGrowOverTheLowerEndOfTheLastList_AndMoveNoRow() => With(OlderWorks.Id, stage =>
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
        public void TheWordsGiveTheirRoomBack_ButNotWhereRowsWouldMoveDownForIt() => With(OlderWorks.Id, stage =>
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
    }
}
