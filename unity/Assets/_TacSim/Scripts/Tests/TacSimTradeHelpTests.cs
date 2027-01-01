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
    /// <summary>
    /// Unit CL.5: each trade tab links to the help page that owns its rules (Q-53-3), and the page stands over the tab, which keeps
    /// what it had.
    /// </summary>
    public sealed class TacSimTradeHelpTests
    {
        private static JsonNode Feed(int creditsMinor) => JsonNode.Parse($@"{{
            ""enabled"": true, ""venue"": ""ceres"", ""credits_minor"": {creditsMinor}, ""listings"": [],
            ""ship"": {{ ""hull_id"": ""#99"", ""hull_name"": ""Salt Moth"", ""docked"": true }}
        }}");

        private static Button FindButton(GameObject root, string name)
        {
            foreach (var btn in root.GetComponentsInChildren<Button>(true))
                if (btn.gameObject.name == name) return btn;
            return null;
        }

        [Test]
        public void HelpButton_AsksForThePageOfTheOpenTab_AndEveryPageExists()
        {
            var root = new GameObject("TradeHelp");
            try
            {
                var emitted = new List<string>();
                var hud = root.AddComponent<TacSimHudController>();
                hud.OnCommandSubmitted += emitted.Add;
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                trade.ApplyPortTradeFeed(Feed(500000));
                hud.BindTradeState(trade);
                foreach (TradeTerminalTab tab in Enum.GetValues(typeof(TradeTerminalTab)))
                {
                    string page = TacSimEconomyPanels.HelpPageFor(tab);
                    Assert.IsTrue(File.Exists(Path.Combine(HelpFolder(), page + ".md")), page);

                    hud.SwitchTradeTerminalTab(tab, autoQuery: false);
                    emitted.Clear();
                    Button help = FindButton(root, "TradeHelpBtn");
                    Assert.AreEqual("Help", help.GetComponentInChildren<Text>().text);
                    help.onClick.Invoke();
                    CollectionAssert.AreEqual(new[] { $"help {page}" }, emitted);
                    // Two tabs have the same page, and a question that is still on its way is not asked again.
                    Time.unscaledTime += TacSimTerminalHelp.AnswerSeconds + 1f;
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>The page without its marks and its line ends, which the window has in its own way.</summary>
        private static string Letters(string text) => new string(Array.FindAll(text.ToCharArray(), char.IsLetterOrDigit));

        private static GameObject FindPart(GameObject root, string name)
        {
            foreach (var part in root.GetComponentsInChildren<Transform>(true))
                if (part.gameObject.name == name) return part.gameObject;
            return null;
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
                        coord.Hud.OpenWorks(TacSimWorksSection.Munitions);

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
                        Assert.IsFalse(coord.Hud.Works.Body.gameObject.activeSelf);
                        Assert.AreEqual("Munitions", coord.Hud.Works.OpenSection, "the section stays");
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

        private static string HelpFolder()
        {
            for (string dir = Directory.GetCurrentDirectory(); dir != null; dir = Directory.GetParent(dir)?.FullName)
            {
                string help = Path.Combine(dir, "docs", "help");
                if (Directory.Exists(help)) return help;
            }
            throw new DirectoryNotFoundException("docs/help");
        }
    }
}
