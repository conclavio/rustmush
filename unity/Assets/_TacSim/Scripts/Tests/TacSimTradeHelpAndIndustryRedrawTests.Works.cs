using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>What the works draws anew.</summary>
    public sealed partial class TacSimTradeHelpAndIndustryRedrawTests
    {
        private const string OperationReport = "Operation op4: window 1000-2000, notice 500.";

        private static void GiveBay(TacSimEconomyPanels panels) => BookFeed.Give(panels, TradeTerminalTab.Industry,
            ("bay", BookFeed.List(TacSimBayRows.Row(@"""hull_id"":""#99""", TacSimBayRows.Job("armor:hull", 120), TacSimBayRows.Job("mend:drive", 600)))));

        private static void OrderPicked(TacSimEconomyPanels panels)
        {
            for (int press = 0; press < 2; press++) panels.BayActForTests("+bay/order #99=armor:hull").onClick.Invoke();
        }

        private static TacSimHudController OpenIndustry(GameObject root, List<string> emitted, TacSimTradeAndShipState trade)
        {
            var hud = root.AddComponent<TacSimHudController>();
            hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
            hud.BuildHud();
            trade.ApplyPortTradeFeed(Feed(500000));
            hud.BindTradeState(trade);
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
            emitted.Clear();
            return hud;
        }

        [Test]
        public void HelpPage_IsShownWhole_AndTheTabKeepsItsLines()
        {
            var root = new GameObject("TradeHelpPage");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                coord.Hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                var hud = coord.Hud.gameObject;
                var panels = coord.Hud.EconomyPanels;
                string asked = null;
                coord.OnCommandDispatched += cmd => asked = cmd;
                foreach (TradeTerminalTab tab in Enum.GetValues(typeof(TradeTerminalTab)))
                {
                    coord.Hud.SwitchTradeTerminalTab(tab, autoQuery: false);
                    Assert.IsFalse(FindPart(hud, "TradeHelpView").activeSelf, $"{tab}: another tab closes the page");
                    if (tab == TradeTerminalTab.Jobs)
                        BookFeed.Give(panels, tab, ("board", BookFeed.List(JobRows.Haul("metals", 3_000, 1_200))));
                    if (tab == TradeTerminalTab.Industry)
                    {
                        coord.SimulateServerSystemLineForTests(OperationReport);
                        GiveBay(panels);
                        panels.BayPickForTests("armor:hull").onClick.Invoke();
                    }
                    int drawn = panels.IndustryDrawCount;

                    FindButton(hud, "TradeHelpBtn").onClick.Invoke();
                    // As `help_cmd` answers: the title is one line, and the rest of the file is one more.
                    string[] file = File.ReadAllText(Path.Combine(HelpFolder(), asked.Substring("help ".Length) + ".md"))
                        .Replace("\r", string.Empty).Split(new[] { '\n' }, 2);
                    string title = file[0].Substring("# ".Length), body = file[1].Trim();
                    coord.SimulateServerSystemLineForTests(title);
                    coord.SimulateServerSystemLineForTests(body);

                    GameObject view = FindPart(hud, "TradeHelpView");
                    Assert.IsTrue(view.activeSelf, $"{tab}");
                    Assert.AreEqual(title, view.GetComponentInChildren<Text>().text);
                    var shown = new List<string>();
                    foreach (var text in FindPart(hud, "TradeHelpContent").GetComponentsInChildren<Text>())
                    {
                        Assert.Less(text.text.Length, 16000, "Unity cuts a longer text");
                        shown.Add(text.text);
                    }
                    Assert.AreEqual(Letters(System.Text.RegularExpressions.Regex.Replace(body, "```\\w*", string.Empty)), Letters(System.Text.RegularExpressions.Regex.Replace(string.Join("\n", shown), "<[^<>]*>", string.Empty)), $"{tab}");

                    if (tab == TradeTerminalTab.Jobs)
                    {
                        StringAssert.Contains("Haul 19", panels.JobsTextForTests, "the job card stays");
                        StringAssert.DoesNotContain(title, FindPart(hud, "JobsViewport").GetComponentInChildren<Text>().text);
                    }
                    if (tab == TradeTerminalTab.Industry)
                    {
                        Assert.AreEqual(drawn, panels.IndustryDrawCount);
                        StringAssert.Contains("Picked: armor:hull", panels.BayDeskTextForTests, "the ticked bay work stays");
                    }
                }
                FindButton(hud, TacSimTerminalHelp.CloseName).onClick.Invoke();
                Assert.IsFalse(FindPart(hud, "TradeHelpView").activeSelf);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void IndustryTab_LeavesItsCardsAlone_WhenALineComes()
        {
            var root = new GameObject("IndustryRedraw");
            try
            {
                var emitted = new List<string>();
                var trade = new TacSimTradeAndShipState();
                var hud = OpenIndustry(root, emitted, trade);
                var panels = hud.EconomyPanels;
                var lines = new List<string> { OperationReport };
                panels.ShowTabLog(TradeTerminalTab.Industry, lines);
                GiveBay(panels);
                panels.ShowWorks();
                panels.BayPickForTests("armor:hull").onClick.Invoke();
                int drawn = panels.IndustryDrawCount;
                var pick = panels.BayPickForTests("armor:hull");

                // A pose and an equal feed: the picks and the very buttons stay.
                lines.Add("Mara leans on the rail and watches the cradle turn.");
                panels.ShowTabLog(TradeTerminalTab.Industry, lines);
                trade.ApplyPortTradeFeed(Feed(500000));
                panels.ShowTabLog(TradeTerminalTab.Industry, lines);
                Assert.AreEqual(drawn, panels.IndustryDrawCount);
                Assert.AreSame(pick, panels.BayPickForTests("armor:hull"));
                OrderPicked(panels);
                Assert.AreEqual("+bay/order #99=armor:hull", emitted[emitted.Count - 1]);
                drawn = panels.IndustryDrawCount;

                // Other money is no news for the desks: what they can do comes with their own feeds.
                trade.ApplyPortTradeFeed(Feed(900));
                panels.ShowTabLog(TradeTerminalTab.Industry, lines);
                Assert.AreEqual(drawn, panels.IndustryDrawCount);

                Assert.IsNotNull(FindPart(root, "BayRow"));
                // After a reset nothing of the desk is left.
                panels.ResetSessionState();
                Assert.IsNull(FindPart(root, "BayRow"));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
