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
    public sealed partial class TacSimTradeHelpAndIndustryRedrawTests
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
                var hud = OpenIndustry(root, emitted, new TacSimTradeAndShipState());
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
