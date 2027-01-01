using System.Collections.Generic;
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
    /// Unit CL.1: a run is offered only where she can clear for its first port (53a B-002), and no screen clears a ship
    /// (B-027).
    /// </summary>
    public sealed partial class TacSimAdvisorSafetyTests
    {
        // Full tanks and stores, and quotes at three ports that make a run that pays.
        private static TacSimTradeAndShipState BuildTrade()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true, ""venue"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""credits_minor"": 5000000,
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Metals"", ""available_qty"": 25, ""unit_price_minor"": 20000, ""funded"": true }
                ],
                ""market_bulletins"": {
                    ""published_ic_day"": 39, ""cadence"": ""daily"",
                    ""by_good"": {
                        ""metals"": [
                            { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_qty"": 25, ""is_current_port"": true },
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 90000, ""best_bid_qty"": 25, ""is_current_port"": false }
                        ],
                        ""industrial_parts"": [
                            { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 40000, ""best_ask_qty"": 25, ""is_current_port"": false },
                            { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 155000, ""best_bid_qty"": 25, ""is_current_port"": true },
                            { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Highport"", ""best_bid_minor"": 150000, ""best_bid_qty"": 25, ""is_current_port"": false }
                        ],
                        ""structural_alloys"": [
                            { ""venue"": ""luna"", ""port_id"": ""luna"", ""port_name"": ""Aitken Highport"", ""best_ask_minor"": 30000, ""best_ask_qty"": 25, ""is_current_port"": false },
                            { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": 120000, ""best_bid_qty"": 25, ""is_current_port"": true }
                        ]
                    }
                },
                ""ship"": {
                    ""hull_id"": ""#99"", ""hull_name"": ""Starling"", ""docked"": true,
                    ""stowage"": {
                        ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""cargo_l"": 0, ""cargo_limit_l"": 120000, ""tank_kg"": 80000, ""tank_limit_kg"": 80000,
                        ""stores_days"": 120, ""stores_limit_days"": 120, ""items"": []
                    }
                }
            }"));
            return trade.Charted();
        }

        private static TacSimHudController OpenRuns(GameObject root, List<string> emitted)
        {
            var hud = root.AddComponent<TacSimHudController>();
            hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
            hud.BuildHud();
            hud.BindTradeState(BuildTrade());
            TacSimSecondPressTests.ReadEmptyPlan(hud);
            emitted.Clear();
            return hud;
        }

        /// <summary>A client with a run to offer. The test presses, and `Sends` looks at what went out.</summary>
        private static void WithRuns(System.Action<TacSimHudController, List<string>, System.Action<bool>> presses)
        {
            var root = new GameObject("AdvisorSafetyRuns");
            PassageFeed.Lists(("luna", "ceres"));
            try
            {
                var emitted = new List<string>();
                var hud = root.AddComponent<TacSimHudController>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                var trade = BuildTrade();
                // The brief prefers a sale back at Ceres.
                trade.SelectedDestinationPort = "luna";
                TacSimSecondPressTests.ReadEmptyPlan(hud);
                hud.BindTradeState(trade);

                void Sends(bool pressed)
                {
                    Assert.IsTrue(pressed);
                    Assert.Greater(PassageFeed.Added(hud).Count, 2);
                    Assert.IsFalse(emitted.Exists(c => c.StartsWith("+ship/order ")), "nothing is checked or filed by itself");
                    Assert.AreEqual(TradeTerminalTab.Sailing, hud.ActiveTradeTab);
                    hud.PlanDraft.Close();
                    emitted.Clear();
                }

                presses(hud, emitted, Sends);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static bool ButtonIsShown(GameObject root, string label)
        {
            foreach (var b in root.GetComponentsInChildren<Button>(true))
            {
                var text = b.GetComponentInChildren<Text>(true);
                if (text != null && text.text == label && b.gameObject.activeSelf) return true;
            }
            return false;
        }

        [Test]
        public void DepartureChecks_ClearNothingOnAnyScreen()
        {
            Assert.AreEqual("#FFD166", TacSimQuestJournal.PreflightColorHex("[NOT READY] Fuel 80/50 t"));
            Assert.AreEqual("#55EE99", TacSimQuestJournal.PreflightColorHex("[READY TO LEAVE] Fuel 80/50 t"));
            Assert.AreEqual("#55EE99", TacSimQuestJournal.PreflightColorHex("[IN TRANSIT] → Stickney Yards"));

            string runtime = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(ScriptPath("Runtime/UI/TacSimQuestJournal.cs")));
            var files = System.IO.Directory.GetFiles(runtime, "*.cs", System.IO.SearchOption.AllDirectories);
            Assert.Greater(files.Length, 50);
            var clearing = new List<string>();
            // The chart plans her as she is loaded, or a full hold (`port/chart.rs`), so no screen may tick its figures off. Only the server's
            // `can_depart` clears a ship.
            const string Clears = "(?i:PRE-FLIGHT OK|Cleared to Depart|Pad Return Ready)|SHIP READY|Ready to Board →|Corridor Ready|" +
                "Ready →|READY →|Round-Trip Fuel OK|One-Way Only|Ready to Hop|1-Way OK|Board Ship \\(Ready\\)|✓ (?:FUEL|STORES) \\{|(?:Need|need)(?:Fuel|Stores)[A-Z]?\\}[td] \\[OK\\]|" +
                "Preflight(?:Fuel|Stores)Ready \\? okBg";
            foreach (string file in files)
                if (Regex.IsMatch(System.IO.File.ReadAllText(file), Clears))
                    clearing.Add(System.IO.Path.GetFileName(file));
            CollectionAssert.IsEmpty(clearing);
        }

        private static string ScriptPath(string relative)
        {
            string dir = System.IO.Directory.GetCurrentDirectory();
            for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(dir); depth++)
            {
                foreach (string assets in new[] { "Assets", System.IO.Path.Combine("unity", "Assets") })
                {
                    string path = System.IO.Path.Combine(dir, assets, "_TacSim", "Scripts", relative);
                    if (System.IO.File.Exists(path)) return path;
                }
                dir = System.IO.Directory.GetParent(dir)?.FullName;
            }
            throw new System.IO.FileNotFoundException(relative);
        }
    }
}
