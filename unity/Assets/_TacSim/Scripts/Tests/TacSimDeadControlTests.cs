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
