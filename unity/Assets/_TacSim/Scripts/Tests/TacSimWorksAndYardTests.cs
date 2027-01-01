using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The works, the yard and the bay (review 53a). The words come from the server's own source, so a sentence
    /// that changes there fails here. The web's twin is `web/src/lib/tacsim/worksAndYard.test.ts`.
    /// </summary>
    public sealed class TacSimWorksAndYardTests
    {
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private static string Rust(string path) => File.ReadAllText(TacSimDeadControlTests.RepoPath("crates/" + path));

        private static string One(string source, string pattern)
        {
            var found = Regex.Match(source, pattern);
            Assert.IsTrue(found.Success, $"the server no longer says {pattern}");
            return found.Groups[1].Value;
        }

        private TacSimHudController Hud()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = new GameObject("WorksAndYardRoot");
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            return hud;
        }

        /// <summary>The industry tab with the lines in its log, and the commands that its buttons send.</summary>
        private GameObject Desk(List<string> sent, params string[] lines)
        {
            var hud = Hud();
            hud.OnCommandSubmitted += sent.Add;
            hud.EconomyPanels.ShowTabLog(TradeTerminalTab.Industry, lines);
            return hud.EconomyPanels.IndustryTabBody;
        }

        private static Button Find(GameObject root, string label) =>
            root.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.GetComponentInChildren<Text>(true)?.text == label);

        private static TacSimTradeAndShipState Ship(string hullId, string unit, string cls, params string[] hold)
        {
            string items = string.Join(",", hold.Select(good => $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""qty"": 1, ""unit"": ""each"" }}"));
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": ""ceres"", ""listings"": [],
                ""ship"": {{ ""hull_id"": ""{hullId}"", ""hull_name"": ""Vanguard"", ""class"": ""{cls}"", ""unit"": ""{unit}"", ""docked"": true, ""port"": ""ceres_port"",
                    ""stowage"": {{ ""items"": [{items}] }} }}
            }}"));
            return trade;
        }

        [Test]
        public void ADrayPIsKnownByHerUnitId()
        {
            string word = One(Rust("tacsim/src/port/ship.rs"), @"const HULL_CLASS_PROSPECTOR: &str = ""([^""]+)""");
            foreach (var drayP in new[] { Ship("#77", "tacsim.unit.dray_p", word), Ship("#77", string.Empty, word) })
                Assert.AreEqual("dray_p", TacSimEconomyParsers.ShipUnitKey(drayP), "B-062");
        }

        [Test]
        public void EachFixedWorksOrYardCommandNamesAShippedRecipe()
        {
            var has = new Dictionary<string, string>
            {
                ["works"] = Rust("tacsim/content/industry/recipes-v2.json"),
                ["yard"] = Rust("tacsim/content/industry/hulls-v2.json")
            };
            string ui = Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs"));
            foreach (string file in Directory.GetFiles(ui, "*.cs"))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\+(works|yard)/(?:quote|order) ([a-z][a-z0-9_]*)"))
                    StringAssert.IsMatch($@"\n    ""{m.Groups[2].Value}"": \{{", has[m.Groups[1].Value], $"B-064 {Path.GetFileName(file)}: {m.Value}");
        }

    }
}
