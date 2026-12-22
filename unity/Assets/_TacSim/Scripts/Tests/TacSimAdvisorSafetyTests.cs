using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Unit CL.1: the trade loops are hidden (53a B-002), the preflight clears nothing (B-027), and
    /// nothing named for a check can write (B-028).
    /// </summary>
    public sealed class TacSimAdvisorSafetyTests
    {
        /// <summary>
        /// Commands the server answers without writing. Read off each handler in `crates/`: a bare
        /// verb is its status or list, and the forms with an argument print a price, a book or a plan.
        /// </summary>
        private static readonly Regex Reads = new Regex(
            "^(?:" + string.Join("|", new[]
            {
                "@account/list",
                @"\+(?:chart(?:/ground)?|claim(?:/list)?|coop(?:/statement)?|core(?:/offers)?|credit|debts|enduser/show)",
                @"\+(?:law|license|locker|market(?:/(?:list|mine|orders|jobs|vendors))?|minds|passage|quest)",
                @"\+(?:relayfleet|relaypair|salvage|ship(?:/(?:mind|orders))?|survey|territory|tv|works|yard)",
                @"\+sortie/(?:condition|contract|crew|plans)",
                @"\+bay(?:/quote)? \S+",
                @"\+ship/plan \S+",
                @"\+market/depth \S+",
                @"\+(?:works|yard)/quote \S+",
            }) + ")$");

        // Full tanks and stores, and quotes at three ports that every loop finder turns into a
        // paying loop. The old preflight card cleared this ship to depart.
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
                        ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 80000, ""tank_limit_kg"": 80000,
                        ""stores_days"": 120, ""stores_limit_days"": 120, ""items"": []
                    }
                }
            }"));
            return trade;
        }

        private static TacSimHudController OpenAdvisor(GameObject root, List<string> emitted)
        {
            var hud = root.AddComponent<TacSimHudController>();
            hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
            hud.BuildHud();
            hud.BindTradeState(BuildTrade());
            hud.EconomyPanels.SetProfitAdvisorOpen(true);
            emitted.Clear();
            return hud;
        }

        private static List<string> LoopCards(GameObject root)
        {
            var found = new List<string>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (Regex.IsMatch(t.gameObject.name, "^(?:RoundTripCircuitCard_|TriangleLoopCard_|LoopAutopilotSequencerCard)"))
                    found.Add(t.gameObject.name.Split('_')[0]);
            return found;
        }

        [TearDown]
        public void TurnTradeLoopsOff() => TacSimFeatureSwitches.SetTradeLoopsForTests(false);

        [Test]
        public void TradeLoops_AreHiddenAsShipped_AndTheSamePortDataShowsThemWhenSwitchedOn()
        {
            // The constant, not the live value: another test's teardown may already have reset that.
            Assert.IsFalse(TacSimFeatureSwitches.TradeLoopsAsShipped);
            foreach (bool on in new[] { false, true })
            {
                TacSimFeatureSwitches.SetTradeLoopsForTests(on);
                var root = new GameObject("AdvisorSafetyLoops");
                try
                {
                    var hud = OpenAdvisor(root, new List<string>());
                    var panels = hud.EconomyPanels;
                    var cards = LoopCards(root);
                    Assert.AreEqual(on, cards.Contains("RoundTripCircuitCard"));
                    Assert.AreEqual(on, cards.Contains("TriangleLoopCard"));
                    Assert.AreEqual(on, cards.Contains("LoopAutopilotSequencerCard"));
                    Assert.AreEqual(on, panels.LatestLoopAutopilotSequence != null);
                    Assert.AreEqual(on, panels.TriggerProfitAdvisorActionForTests("loop_autopilot_queue", string.Empty));

                    // The refit is permanent, so it is not advised against freight nobody priced.
                    Assert.AreEqual(on, panels.LatestHullVariantRefit.BestFreightLoopNetMinor.HasValue);
                    if (!on) Assert.AreEqual("keep", panels.LatestHullVariantRefit.RecommendedVariant);

                    hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                    hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
                    Assert.AreEqual(on, hud.IsBulletinRoundTripVisible);
                    if (!on) Assert.IsFalse(hud.TriggerQueueBulletinRoundTripForTests());
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        [Test]
        public void TradeRuns_AreQueuedFromNoTab_AndTheSamePortDataQueuesThemWhenSwitchedOn()
        {
            foreach (bool on in new[] { false, true })
            {
                TacSimFeatureSwitches.SetTradeLoopsForTests(on);
                var root = new GameObject("AdvisorSafetyRuns");
                try
                {
                    var emitted = new List<string>();
                    var hud = root.AddComponent<TacSimHudController>();
                    hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                    hud.BuildHud();
                    var trade = BuildTrade();
                    // Luna has no route to Ceres, and the brief prefers a sale back at Ceres.
                    trade.SelectedDestinationPort = "luna";
                    TacSimSecondPressTests.ReadEmptyPlan(trade);
                    hud.BindTradeState(trade);

                    hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: true);
                    StringAssert.Contains("TOP BIDS", hud.SailingBackhaulSummarySnapshot);
                    Assert.AreEqual(on, hud.SailingBackhaulSummarySnapshot.Contains("BACKHAUL"));
                    Assert.AreEqual(on, hud.IsSailingBackhaulButtonVisible);
                    Assert.AreEqual(on, hud.IsTopBulletinLoopInteractable);
                    emitted.Clear();
                    Assert.AreEqual(on, hud.TriggerQueueDestinationBackhaulForTests());
                    Assert.AreEqual(on, hud.TriggerQueueTopBulletinLoopForTests());
                    TacSimSecondPressTests.FileOrders(hud.BatchQueue);
                    Assert.AreEqual(on, emitted.Exists(c => c.StartsWith("+ship/order")));

                    hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                    Assert.AreEqual(on, ButtonIsShown(root, "QUEUE LOOP"));
                    // The run can still be plotted, which lets the server answer about the route.
                    Assert.IsTrue(hud.TriggerExchangeProfitLoadPlotForTests());
                    hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                    emitted.Clear();
                    Assert.AreEqual(on, hud.TriggerExchangeProfitLoadQueueLoopForTests());
                    Assert.AreEqual(on, emitted.Exists(c => c.StartsWith("+ship/order ")));

                    hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                    hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
                    Assert.AreEqual(on, ButtonIsShown(root, "LOAD PLAN"));
                    if (!on) Assert.IsFalse(hud.TriggerBulletinSpreadLoadPlanForTests(0));
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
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
            Assert.AreEqual("[RUN +SHIP/PLAN]", TacSimQuestJournal.PreflightTag(true));
            Assert.AreEqual("[CHECK BEFORE UNDOCK]", TacSimQuestJournal.PreflightTag(false));
            Assert.AreEqual("#FFD166", TacSimQuestJournal.PreflightColorHex("[RUN +SHIP/PLAN] Fuel 80t"));
            Assert.AreEqual("#55EE99", TacSimQuestJournal.PreflightColorHex("[IN TRANSIT] → Stickney Yards"));

            string runtime = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(ScriptPath("Runtime/UI/TacSimQuestJournal.cs")));
            var files = System.IO.Directory.GetFiles(runtime, "*.cs", System.IO.SearchOption.AllDirectories);
            Assert.Greater(files.Length, 50);
            var clearing = new List<string>();
            // The chart plans the port's empty hull (`port/chart.rs`), so no screen may tick its figures off.
            const string Clears = "(?i:PRE-FLIGHT OK|Cleared to Depart|Pad Return Ready)|SHIP READY|Ready to Board →|Corridor Ready|" +
                "Ready →|READY →|Round-Trip Fuel OK|One-Way Only|Ready to Hop|1-Way OK|Board Ship \\(Ready\\)|✓ (?:FUEL|STORES) \\{|(?:Need|need)(?:Fuel|Stores)[A-Z]?\\}[td] \\[OK\\]|" +
                "Preflight(?:Fuel|Stores)Ready \\? okBg";
            foreach (string file in files)
                if (Regex.IsMatch(System.IO.File.ReadAllText(file), Clears))
                    clearing.Add(System.IO.Path.GetFileName(file));
            CollectionAssert.IsEmpty(clearing);
        }

        [Test]
        public void Preflight_PointsAFullySuppliedShipAtShipPlanAndShowsNoGreenCard()
        {
            var root = new GameObject("AdvisorSafetyPreflight");
            try
            {
                var emitted = new List<string>();
                var hud = OpenAdvisor(root, emitted);
                Transform card = null;
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.gameObject.name == "VoyagePreflightCard") card = t;
                Assert.IsNotNull(card);

                string text = card.GetComponentInChildren<Text>().text;
                StringAssert.Contains("[PREFLIGHT: Run +ship/plan]", text);
                StringAssert.Contains("Run +ship/plan stickney for the true burn", text);
                StringAssert.DoesNotContain("Cleared", text);
                var color = card.GetComponent<Image>().color;
                Assert.Greater(color.r, color.g, "The card must not be green.");

                Assert.IsTrue(hud.EconomyPanels.TriggerProfitAdvisorActionForTests("preflight_plot", string.Empty));
                CollectionAssert.AreEqual(new[] { "+ship/plan stickney" }, emitted);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RelayStockButtons_SendTheBareRead()
        {
            var root = new GameObject("AdvisorSafetyStock");
            try
            {
                var emitted = new List<string>();
                var panels = OpenAdvisor(root, emitted).EconomyPanels;
                var actions = new[] { "relay_tariff_stock", "relay_chain_stock", "relay_loss_stock", "rly_fnd_stock", "rly_cnt_stock", "sim_rly_stock" };
                foreach (string action in actions)
                    Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests(action, string.Empty), action);
                Assert.AreEqual(actions.Length, emitted.Count);
                Assert.IsTrue(emitted.TrueForAll(c => c == "+relaypair"), string.Join(", ", emitted));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void EveryCheckAndStockField_HoldsAReadingCommand()
        {
            foreach (string cmd in new[] { "+relaypair/stock", "+relayfleet/fund", "+claim/renew a B go", "+coop/buyout", "+license/buy go" })
                Assert.IsFalse(Reads.IsMatch(cmd), cmd);

            string src = ReadScript("Runtime/UI/TacSimEconomyParsers.cs");
            var bad = new List<string>();
            int seen = 0;
            foreach (Match m in Regex.Matches(src, @"\b(Check\w*Command|\w*StockCommand) = ([^,;\r\n]+)"))
            {
                seen++;
                string value = m.Groups[2].Value.Trim();
                if (value == "TacSimRelayFoundryAndMusterState.RelayStockReadCommand")
                    value = $"\"{TacSimRelayFoundryAndMusterState.RelayStockReadCommand}\"";
                var texts = Regex.Matches(value, "\"([^\"]*)\"");
                if (texts.Count == 0 && !value.EndsWith("string.Empty")) bad.Add(m.Value);
                foreach (Match t in texts)
                {
                    // A template counts by its fixed part.
                    string cmd = Regex.Replace(t.Groups[1].Value, @"\{[^}]*\}", "x");
                    if (!Reads.IsMatch(cmd)) bad.Add(m.Value);
                }
            }
            CollectionAssert.IsEmpty(bad);
            Assert.Greater(seen, 2000);
        }

        private static string ReadScript(string relative) => System.IO.File.ReadAllText(ScriptPath(relative));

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
