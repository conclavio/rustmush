using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>Each test presses the real button and reads the line that leaves the client (unit CL.2c).</summary>
    public sealed class TacSimDeadControlTests
    {
        [SetUp]
        public void Rest()
        {
            TacSimSecondPress.DropWaiting();
            Time.unscaledTime = 100f;
        }

        [TearDown]
        public void PutBack()
        {
            TacSimSecondPress.DropWaiting();
            Time.unscaledTime = 0f;
        }

        // The parse of `+tv` in crates/tacsim/src/port/tv.rs, for the words this panel can send, and the two
        // other commands on it (`+claim/stake`, `+ship/plan`).
        private static readonly Regex RigGrammar = new Regex(
            @"^(?:\+tv/[1-4] (?:(?:launch|recover|dump|scan|sound|sound quiet|mine|unload|tow|release|load|pickup|scrap) go" +
            @"|mine stop|plan show|plan clear|plan [A-Z0-9-]+(?:,[A-Z0-9-]+)*(?: family=(?:metals|volatiles|carbon|strategic))? go" +
            @"|posture (?:return|guard|hold))|\+claim/stake [1-4] go|\+ship/plan [a-z]+)$");

        private static string SiteFrame(string rigs, string readings) => @"{
            ""width"": 10, ""height"": 10, ""rows"": ["".........."", ""..........""],
            ""site"": {
                ""site"": ""Occator Ridge"", ""family"": ""strategic"", ""addressed"": 1,
                ""grid"": { ""x0"": 0, ""y0"": 0, ""span"": 10, ""cell_cm"": 1000 },
                ""hold"": { ""room_t"": 80 }, ""rigs"": [" + rigs + @"], ""readings"": [" + readings + @"] } }";

        [Test]
        public void EveryButtonOfTheRigPanel_SendsACommandTheServerKnows()
        {
            // The server's own list of the words after `+tv/<n>`.
            string tv = File.ReadAllText(RepoPath("crates/tacsim/src/port/tv.rs"));
            string acts = Regex.Match(tv, @"const ACT_WORDS: \[&str; \d+\] = \[(.*?)\];", RegexOptions.Singleline).Groups[1].Value;
            StringAssert.Contains("\"tow\"", acts);

            // These act on the client alone. The four families ask the server for a panel, not with a line.
            var quiet = new Regex("^(?:VOLATILES|METALS|STRATEGIC|CARBON|POCKETS: .*|DRIVE .*|AT .*|PLANET CHART \\[G\\]|CAB / CHASE CAM|RIG \\d.*)$");
            var sentBy = new Dictionary<string, string>();
            foreach (string frame in new[]
            {
                SiteFrame(@"{ ""slot"": 1, ""mark"": ""#1"", ""cell"": null, ""charge_pct"": 100, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 1 in bay"" }", ""),
                SiteFrame(@"{ ""slot"": 1, ""mark"": ""#1"", ""cell"": [3, 3], ""charge_pct"": 80, ""hopper"": ""4 of 6 t"", ""line"": ""Rig 1"" },
                            { ""slot"": 2, ""mark"": ""#2"", ""cell"": null, ""charge_pct"": 90, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 2"" }",
                          @"{ ""target"": ""B"", ""cell"": [4, 4], ""m"": 30, ""dir"": ""E"", ""line"": ""B 30m E strategic_ore rich pocket"" }"),
                SiteFrame(@"{ ""slot"": 1, ""mark"": ""#1"", ""cell"": [3, 3], ""charge_pct"": 80, ""hopper"": ""4 of 6 t"", ""line"": ""Rig 1"",
                              ""run"": { ""k"": 2, ""cycles"": 5 }, ""plan"": { ""state"": ""live"", ""step"": 3, ""steps"": 9 } }", "")
            })
            {
                var root = new GameObject("RigPanelRoot");
                try
                {
                    var coord = root.AddComponent<TacSimGameCoordinator>();
                    coord.EnsureSubsystems();
                    coord.Hud.ShowLoginOverlay(false);
                    var sent = new List<string>();
                    coord.OnCommandDispatched += sent.Add;
                    coord.SurfaceStage.EnterSurfaceMode();
                    coord.SurfaceStage.ApplySiteMapFrame(JsonNode.Parse(frame));
                    var panel = Part(coord.Hud.gameObject, "SurfaceMiningHud");
                    Assert.IsTrue(panel.activeSelf);
                    var buttons = panel.GetComponentsInChildren<Button>(true).Where(b => b.gameObject.activeSelf && b.interactable).ToList();
                    Assert.Greater(buttons.Count, 20);
                    foreach (var button in buttons)
                    {
                        // A rig pill or a family pill moves the panel on: put it back.
                        coord.SurfaceStage.SetOreFamilyFilter("strategic");
                        coord.SurfaceStage.ApplySiteMapFrame(JsonNode.Parse(frame));
                        string label = Label(button);
                        sent.Clear();
                        button.onClick.Invoke();
                        if (sent.Count == 0) button.onClick.Invoke();
                        if (quiet.IsMatch(label))
                        {
                            CollectionAssert.IsEmpty(sent, label);
                            continue;
                        }
                        if (label == "RETURN TO BAY" && sent.Count == 0) continue;
                        Assert.AreEqual(1, sent.Count, $"'{label}' sent nothing");
                        StringAssert.IsMatch(RigGrammar.ToString(), sent[0], label);
                        var act = Regex.Match(sent[0], @"^\+tv/\d (\w+)");
                        if (act.Success) StringAssert.Contains($"\"{act.Groups[1].Value}\"", acts);
                        sentBy[label] = sent[0];
                    }
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }

            Assert.AreEqual("+tv/1 tow go", sentBy["TOW"], "B-008");
            Assert.AreEqual("+tv/1 load go", sentBy["LOAD"]);
            Assert.AreEqual("+tv/1 pickup go", sentBy["PICKUP"]);
            Assert.AreEqual("+tv/1 plan show", sentBy["PLAN"]);
            Assert.AreEqual("+tv/1 sound quiet go", sentBy["QUIET SND"]);
            Assert.AreEqual("+tv/1 posture guard", sentBy["POST"]);
            Assert.AreEqual("+tv/1 scrap go", sentBy["SCRAP"]);
            Assert.AreEqual("+tv/1 launch go", sentBy["LAUNCH RIG 1"]);
            Assert.AreEqual("+tv/1 dump go", sentBy["DUMP SPOIL (4t)"]);
            Assert.AreEqual("+tv/1 plan B family=strategic go", sentBy["AUTO-FILL (B)"]);
            Assert.AreEqual("+tv/1 plan clear", sentBy["CLEAR PLAN (3/9)"]);
            Assert.AreEqual("+tv/1 mine stop", sentBy["STOP RUN (2/5)"]);
        }

        [Test]
        public void ThePostureButton_ShowsWhatTheServerSaysEachRigHolds()
        {
            // The answers of posture/order.rs, filled as `tv()` fills them.
            string source = File.ReadAllText(RepoPath("crates/tacsim/src/posture/order.rs"));
            string Said(string name, int rig, string posture)
            {
                string text = Regex.Match(source, $@"pub const {name}: &str =\s*""([^""]+)""").Groups[1].Value;
                Assert.IsNotEmpty(text, name);
                return text.Replace("{unit}", $"Rig {rig}").Replace("{posture}", posture);
            }
            var root = new GameObject("PostureRoot");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var sent = new List<string>();
                coord.OnCommandDispatched += sent.Add;
                coord.SurfaceStage.EnterSurfaceMode();
                string Rigs(string mark) => SiteFrame(@"{ ""slot"": 1, ""mark"": """ + mark + @""", ""cell"": [3, 3], ""charge_pct"": 80, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 1"" },
                    { ""slot"": 2, ""mark"": ""#2"", ""cell"": null, ""charge_pct"": 90, ""hopper"": ""0 of 6 t"", ""line"": ""Rig 2"" }", "");
                coord.SurfaceStage.ApplySiteMapFrame(JsonNode.Parse(Rigs("#1")));
                var panel = Part(coord.Hud.gameObject, "SurfaceMiningHud");
                string Shown() => Label(panel.GetComponentsInChildren<Button>(true).Single(b => Label(b).StartsWith("POST")));
                void Press(string label, string sends)
                {
                    sent.Clear();
                    Click(panel, label);
                    CollectionAssert.AreEqual(new[] { sends }, sent);
                }

                Press("POST", "+tv/1 posture guard");
                Assert.AreEqual("POST", Shown(), "B-008: no rig took it yet");
                coord.SimulateServerSystemLineForTests(Said("POSTURE_JAMMED", 1, "RETURN"), isError: true);
                Assert.AreEqual("POST: RETURN", Shown());
                Press("POST: RETURN", "+tv/1 posture guard");
                coord.SimulateServerSystemLineForTests(Said("POSTURE_NO_PATH", 1, "GUARD"), isError: true);
                Assert.AreEqual("POST: RETURN", Shown());
                coord.SimulateServerSystemLineForTests(Said("POSTURE_RELAYED", 1, "GUARD"));
                Assert.AreEqual("POST: GUARD", Shown());

                coord.SurfaceStage.SelectRigSlot(2);
                Assert.AreEqual("POST", Shown(), "B-008: the other rig has its own");
                coord.SimulateServerSystemLineForTests(Said("POSTURE_KEPT", 2, "HOLD"));
                Press("POST: HOLD", "+tv/2 posture return");
                coord.SimulateServerSystemLineForTests(Said("POSTURE_SET", 2, "RETURN"));
                Assert.AreEqual("POST: RETURN", Shown());
                coord.SurfaceStage.SelectRigSlot(1);
                Press("POST: GUARD", "+tv/1 posture hold");

                coord.SurfaceStage.ApplySiteMapFrame(JsonNode.Parse(Rigs("#9")));
                coord.SurfaceStage.SelectRigSlot(1);
                Assert.AreEqual("POST", Shown(), "another rig in the same slot");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ARigActionTheClientDoesNotKnow_StaysInTheClient()
        {
            var root = new GameObject("RigWordRoot");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var sent = new List<string>();
                coord.OnCommandDispatched += sent.Add;
                coord.ExecutePlayerCommand("surface:fly");
                coord.ExecutePlayerCommand("surface:family:quartz");
                CollectionAssert.IsEmpty(sent, "B-008");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>The whole client with the trade window open on a tab, and every line that leaves it.</summary>
        private static TacSimGameCoordinator OpenTrade(GameObject root, TradeTerminalTab tab, List<string> sent)
        {
            var coord = root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            coord.Hud.ShowLoginOverlay(false);
            coord.Hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
            coord.Hud.SwitchTradeTerminalTab(tab, autoQuery: false);
            coord.OnCommandDispatched += sent.Add;
            return coord;
        }

        [Test]
        public void AFixedButton_ClearsTheTabForItsPreview()
        {
            var root = new GameObject("FixedRoot");
            try
            {
                var sent = new List<string>();
                var coord = OpenTrade(root, TradeTerminalTab.Jobs, sent);
                var hud = coord.Hud.gameObject;
                coord.Hud.AppendModalResponseLine("The Salt Moth docks at Ceres.");
                coord.Hud.EconomyPanels.SetEscortModeForTests("haul", haulJobId: "7");
                Click(hud, "Post Escort");
                const string terms = "Post an escort of haul #7 for 250.00cr.";
                coord.Hud.AppendModalResponseLine(terms);
                string box = Part(hud, "JobsViewport").GetComponentInChildren<Text>().text;
                StringAssert.DoesNotContain("Salt Moth", box);
                StringAssert.Contains(terms, box);
                Click(hud, "CONFIRM ESCRT");
                CollectionAssert.AreEqual(new[] { "+escort/post haul=#7 fee=250", "+escort/post haul=#7 fee=250 go" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TypedWordsStayInTheirBoxes_AndTheConfirmSendsThem()
        {
            var root = new GameObject("TypedRoot");
            try
            {
                var sent = new List<string>();
                var coord = OpenTrade(root, TradeTerminalTab.Jobs, sent);
                var hud = coord.Hud.gameObject;
                InputField Box(string name) => Part(hud, "Input_" + name).GetComponent<InputField>();
                BookFeed.Give(coord.Hud.EconomyPanels, TradeTerminalTab.Jobs);
                Box("#hull / site/blk").text = "#77";
                Box("Who / Port").text = "ceres";
                Part(hud, "SalvageActionComposerRow").transform.Find("Input_Fee cr").GetComponent<InputField>().text = "400";
                BookFeed.Give(coord.Hud.EconomyPanels, TradeTerminalTab.Jobs);
                Assert.AreEqual("#77", Box("#hull / site/blk").text, "B-100: each answer draws the boxes again");

                Click(hud, "RETRIEVE");
                coord.Hud.AppendModalResponseLine("Post a retrieval of Wren to Ceres for 400.00cr. +salvage/retrieve #77=ceres fee=400 go");
                Click(hud, "CONFIRM RET");
                CollectionAssert.AreEqual(new[] { "+salvage/retrieve #77=ceres fee=400", "+salvage/retrieve #77=ceres fee=400 go" }, sent, "B-100");

                Box("Who / Port").text = "Maren";
                sent.Clear();
                Click(hud, "AUTHORIZE");
                coord.Hud.AppendModalResponseLine("You would authorize Maren to recover the Wren and load her. +salvage/authorize #77=Maren go");
                Click(hud, "CONFIRM AUTH");
                CollectionAssert.AreEqual(new[] { "+salvage/authorize #77=Maren", "+salvage/authorize #77=Maren go" }, sent, "B-100");

                // Nothing of it is left for the next character.
                coord.Hud.EconomyPanels.ResetSessionState();
                BookFeed.Give(coord.Hud.EconomyPanels, TradeTerminalTab.Jobs);
                Assert.AreEqual(string.Empty, Box("Who / Port").text);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static int Count(GameObject root, string label) =>
            root.GetComponentsInChildren<Button>(true).Count(b => Label(b) == label);

        private static void Click(GameObject root, string label)
        {
            var button = root.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.interactable && Label(b) == label);
            Assert.IsNotNull(button, $"no button '{label}'");
            button.onClick.Invoke();
        }

        private static string Label(Button button)
        {
            var text = button.GetComponentInChildren<Text>(true);
            return text != null ? text.text : string.Empty;
        }

        private static GameObject Part(GameObject root, string name)
        {
            foreach (var part in root.GetComponentsInChildren<Transform>(true))
                if (part.gameObject.name == name) return part.gameObject;
            Assert.Fail($"no part '{name}'");
            return null;
        }

        internal static string RepoPath(string relative)
        {
            for (string dir = Directory.GetCurrentDirectory(); !string.IsNullOrEmpty(dir); dir = Directory.GetParent(dir)?.FullName)
                if (File.Exists(Path.Combine(dir, relative))) return Path.Combine(dir, relative);
            throw new FileNotFoundException(relative);
        }
    }
}
