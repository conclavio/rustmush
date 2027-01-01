using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The lists of the works.</summary>
    public sealed partial class TacSimBoardsAndDesksTests
    {
        [Test]
        public void TheListsOfTheWorksScrollInAllTheHeightThatIsLeft()
        {
            var hud = Hud(new List<string>(), At("ceres"));
            var panel = (RectTransform)_root.GetComponentsInChildren<Transform>(true).First(t => t.name == "IndustryOrderCardsPanel");
            var replies = (RectTransform)_root.GetComponentsInChildren<Transform>(true).First(t => t.name == "IndustryViewport");
            foreach (var scroll in hud.EconomyPanels.IndustryTabBody.GetComponentsInChildren<ScrollRect>(true))
                Assert.AreEqual(28f, scroll.scrollSensitivity, $"B-099: {scroll.name}");
            foreach (string name in new[] { "IndustryOrderCardsPanel", "IndustryCatalogPanel" })
                Assert.IsTrue(_root.GetComponentsInChildren<Transform>(true).First(t => t.name == name)
                    .GetComponentInChildren<VerticalLayoutGroup>(true).childControlHeight, $"B-099: {name}");

            var catalog = (RectTransform)panel.parent.Find("IndustryCatalogPanel");
            void TheLowerListHasTheHeight()
            {
                Assert.AreEqual((0f, 1f), (catalog.anchorMin.y, catalog.anchorMax.y), "B-099");
                Assert.AreEqual((0f, 0f), (replies.anchorMin.y, replies.anchorMax.y), "the server's words keep a strip below");
                Assert.Greater(catalog.offsetMin.y, replies.offsetMax.y);
            }
            hud.EconomyPanels.SetBenchOpen(true);
            hud.EconomyPanels.ShowWorks();
            Assert.IsTrue(catalog.gameObject.activeSelf && panel.gameObject.activeSelf);
            Assert.AreEqual((1f, 1f), (panel.anchorMin.y, panel.anchorMax.y), "the desks hang from the top");
            Assert.Greater(panel.offsetMin.y, catalog.offsetMax.y, "the desks stand over the catalog");
            TheLowerListHasTheHeight();
            hud.EconomyPanels.SetBenchOpen(false);
            hud.EconomyPanels.ShowWorks();
            Assert.IsTrue(catalog.gameObject.activeSelf && !panel.gameObject.activeSelf);
            TheLowerListHasTheHeight();
        }
    }
}
