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
    /// Unit CL.5: each trade tab links to the help page that owns its rules (Q-53-3), and a line that changes
    /// nothing on the Industry tab leaves its cards alone (53a B-107).
    /// </summary>
    public sealed class TacSimTradeHelpAndIndustryRedrawTests
    {
        private static readonly string[] BayReport =
        {
            "Salt Moth (#99) stands in a workshop.",
            "Condition: operational.",
            "  hull           damaged   42/100",
            "  armor hull                           120.00cr  2h30",
            "  replace laser_mount                  600.00cr  4h00",
            "  all                                  720.00cr  6h30",
            "  Your right: title (everything).",
        };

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
                var hud = OpenIndustry(root, emitted, new TacSimTradeAndShipState());
                foreach (TradeTerminalTab tab in Enum.GetValues(typeof(TradeTerminalTab)))
                {
                    string page = TacSimEconomyPanels.HelpPageFor(tab);
                    Assert.IsTrue(File.Exists(Path.Combine(HelpFolder(), page + ".md")), page);

                    hud.SwitchTradeTerminalTab(tab, autoQuery: false);
                    emitted.Clear();
                    Button help = FindButton(root, "TradeHelpBtn");
                    Assert.AreEqual($"HELP: {page.ToUpperInvariant()}", help.GetComponentInChildren<Text>().text);
                    help.onClick.Invoke();
                    CollectionAssert.AreEqual(new[] { $"help {page}" }, emitted);
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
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
                        coord.SimulateServerSystemLineForTests("  #12  Salt Moth, restored by Tycho Recovery at Stickney: 9,000.00cr.");
                    if (tab == TradeTerminalTab.Industry)
                    {
                        foreach (string line in BayReport) coord.SimulateServerSystemLineForTests(line);
                        Assert.IsTrue(panels.ToggleBayQuotedJobForTests(0));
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
                    Assert.AreEqual(NoBlankLines(body), NoBlankLines(string.Join("\n", shown)), $"{tab}");

                    if (tab == TradeTerminalTab.Jobs)
                    {
                        Assert.IsNotNull(FindPart(hud, "SalvageForSale_12"), "the job card stays");
                        StringAssert.DoesNotContain(title, FindPart(hud, "JobsViewport").GetComponentInChildren<Text>().text);
                    }
                    if (tab == TradeTerminalTab.Industry)
                    {
                        Assert.AreEqual(drawn, panels.IndustryDrawCount);
                        Assert.IsTrue(panels.LatestBayReport.HasReport);
                        Assert.IsTrue(panels.TriggerBayOrderSelectedForTests(), "the ticked bay work stays");
                        Assert.IsTrue(panels.TriggerBayOrderSelectedForTests(), "the ticked bay work stays");
                        Assert.AreEqual("+bay/order #99=hull", asked);
                    }
                }
                FindButton(hud, "Btn_CLOSE HELP").onClick.Invoke();
                Assert.IsFalse(FindPart(hud, "TradeHelpView").activeSelf);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static string NoBlankLines(string text) =>
            string.Join("\n", text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries));

        private static GameObject FindPart(GameObject root, string name)
        {
            foreach (var part in root.GetComponentsInChildren<Transform>(true))
                if (part.gameObject.name == name) return part.gameObject;
            return null;
        }

        [Test]
        public void IndustryTab_LeavesItsCardsAlone_WhenALineChangesNothingOnThem()
        {
            var root = new GameObject("IndustryRedraw");
            try
            {
                var emitted = new List<string>();
                var trade = new TacSimTradeAndShipState();
                var hud = OpenIndustry(root, emitted, trade);
                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                var lines = new List<string>(BayReport);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
                int drawn = panels.IndustryDrawCount;
                Assert.IsTrue(panels.ToggleBayQuotedJobForTests(0));
                var slot = FindInput(root, "Slot");
                slot.text = "turret";

                // A pose and an equal feed: the picks, the typed text and the very boxes stay.
                lines.Add("Mara leans on the rail and watches the cradle turn.");
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
                trade.ApplyPortTradeFeed(Feed(500000));
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
                Assert.AreEqual(drawn, panels.IndustryDrawCount);
                Assert.AreSame(slot, FindInput(root, "Slot"));
                Assert.AreEqual("turret", slot.text);
                Assert.IsTrue(panels.TriggerBayOrderSelectedForTests());
                Assert.IsTrue(panels.TriggerBayOrderSelectedForTests());
                Assert.AreEqual("+bay/order #99=hull", emitted[emitted.Count - 1]);

                // A line that the desk reads draws it again.
                lines.Add("  Rounds from her hold: 2 torpedo.");
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
                Assert.AreEqual(drawn + 1, panels.IndustryDrawCount);

                // So does a feed with other figures, at the next line.
                trade.ApplyPortTradeFeed(Feed(900));
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
                Assert.AreEqual(drawn + 2, panels.IndustryDrawCount);

                // After a reset the same lines are drawn again, on an empty desk.
                panels.SetProfitAdvisorOpen(false);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
                panels.ResetSessionState();
                Assert.IsNull(FindInput(root, "Slot"));
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
                Assert.IsNotNull(FindInput(root, "Slot"));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private sealed class Sample
        {
            public string Name = "hull";
            public List<int> Counts = new List<int> { 1, 2 };
            public Dictionary<string, long?> Prices = new Dictionary<string, long?> { ["metals"] = 200, ["ice"] = null };
            public Sample Next;
            public float CapturedAtSeconds;
        }

        [Test]
        public void DrawnData_ChangesWithAnyValue_AndOnlyThen()
        {
            Sample Make() => new Sample { Next = new Sample { Name = "deck" } };
            ulong same = TacSimDrawnData.Digest(Make(), 1, null);
            Assert.AreEqual(same, TacSimDrawnData.Digest(Make(), 1, null));

            var changes = new Action<Sample>[]
            {
                s => s.Name = "hulk",
                s => s.Counts.Add(0),
                s => s.Counts.Reverse(),
                s => s.Prices["ice"] = 0,
                s => s.Next.Name = "keel",
                s => s.Next = null,
            };
            foreach (var change in changes)
            {
                Sample other = Make();
                change(other);
                Assert.AreNotEqual(same, TacSimDrawnData.Digest(other, 1, null));
            }
            Sample later = Make();
            later.CapturedAtSeconds = 9f;
            Assert.AreEqual(same, TacSimDrawnData.Digest(later, 1, null));
            Assert.AreNotEqual(TacSimDrawnData.Digest("ab", "c"), TacSimDrawnData.Digest("a", "bc"));
        }

        private static InputField FindInput(GameObject root, string placeholder)
        {
            foreach (var input in root.GetComponentsInChildren<InputField>(true))
                foreach (var text in input.GetComponentsInChildren<Text>(true))
                    if (text.text == placeholder) return input;
            return null;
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
