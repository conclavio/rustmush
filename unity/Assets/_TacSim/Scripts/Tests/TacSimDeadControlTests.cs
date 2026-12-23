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

        /// <summary>
        /// Lists, presses, takes the server's preview and one more line, and presses the same card again. Only
        /// then may the act leave the client.
        /// </summary>
        private static void PressTwice(TradeTerminalTab tab, string list, string row, string card, string button,
            string confirm, string preview, string reply, string act)
        {
            var root = new GameObject("PressTwiceRoot");
            try
            {
                var sent = new List<string>();
                var coord = OpenTrade(root, tab, sent);
                coord.ExecutePlayerCommand(list);
                coord.Hud.AppendModalResponseLine(row);
                sent.Clear();
                Click(Part(coord.Hud.gameObject, card), button);
                CollectionAssert.AreEqual(new[] { preview }, sent, button);
                var box = Part(coord.Hud.gameObject, tab == TradeTerminalTab.Jobs ? "JobsViewport" : "IndustryViewport").GetComponent<ScrollRect>();
                box.verticalNormalizedPosition = 1f;
                coord.Hud.AppendModalResponseLine(reply);
                Assert.AreEqual(0f, box.verticalNormalizedPosition, "the preview is the last line, and the box shows its end");
                // More lines than the tab keeps.
                for (int n = 0; n < 70; n++) coord.Hud.AppendModalResponseLine($"07:{n % 60:00} UTC Lark docked at Ceres, Berth Gallery.");
                Click(Part(coord.Hud.gameObject, card), confirm);
                CollectionAssert.AreEqual(new[] { preview, act }, sent, button);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ACardStillAsksForItsSecondPress_AfterTheServersPreview()
        {
            // The sentences of port/house_sale.rs, surface/claim.rs, hardware/counter.rs and hardware/sale/resale.rs.
            PressTwice(TradeTerminalTab.Jobs, "+salvage/forsale", "  #12  Salt Moth, restored by Tycho Recovery at Stickney: 9,000.00cr.",
                "SalvageForSale_12", "BUY HULL", "CONFIRM BUY", "+salvage/buy #12",
                "Tycho Recovery sells the Salt Moth, berthed in its workshop at Stickney, for 9,000.00cr. Her title passes to you at the next settlement; she stays berthed until you stow her. Add go to buy her.",
                "+salvage/buy #12 go");
            PressTwice(TradeTerminalTab.Jobs, "+salvage", "#31 the Wren — recovered at Occator Rim, in the Starling's bay; a claim owed; custodian.",
                "SalvageClaim_31", "FILE CLAIM", "CONFIRM CLAIM", "+salvage/claim #31",
                "You would file a salvage claim on the Wren at the Registry: a contest window of 28 IC days, the world clock's outages excluded. +salvage/claim #31 go",
                "+salvage/claim #31 go");
            PressTwice(TradeTerminalTab.Jobs, "+salvage", "#32 the Teal — recovered at Occator Rim, in the Starling's bay; filed as contract #7, its window closing in 12 days, 0 contest(s); answers for the title.",
                "SalvageClaim_32", "CONTEST", "CONFIRM CONTEST", "+salvage/contest #32",
                "You would contest the claim on the Teal on your bare title. Bare title never defeats a lawful claim; only evidence of an unlawful recovery does. +salvage/contest #32 go",
                "+salvage/contest #32 go");
            PressTwice(TradeTerminalTab.Industry, "+core", "In your hands: core #55, a governed Class I core.",
                "CoreHand_0", "FIT HULL", "CONFIRM FIT", "+core/fit #55=ship",
                "Fitting core #55 to the Starling: 120.00cr, 6 IC hours. Add go to fit it.", "+core/fit #55=ship go");
            PressTwice(TradeTerminalTab.Industry, "+core/offers", "Core #56: Maren to Nadia, 900.00cr; 20 days left to accept it.",
                "CoreOffer_56", "ACCEPT", "CONFIRM BUY", "+core/accept #56",
                "Your money leaves your account only as it passes to you. To buy it, type: +core/accept #56=go", "+core/accept #56=go");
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
                coord.Hud.AppendModalResponseLine("  #12  Salt Moth, restored by Tycho Recovery at Stickney: 9,000.00cr.");
                Part(hud, "Input_Job #").GetComponent<InputField>().text = "7";
                Click(hud, "Accept Haul");
                const string terms = "Haul #7: fee 250.00cr, declared value 900.00cr, bond 90.00cr to escrow.";
                coord.Hud.AppendModalResponseLine(terms);
                string box = Part(hud, "JobsViewport").GetComponentInChildren<Text>().text;
                StringAssert.DoesNotContain("Salt Moth", box);
                StringAssert.Contains(terms, box);
                Click(hud, "CONFIRM HAUL");
                CollectionAssert.AreEqual(new[] { "+haul/accept 7", "+haul/accept 7 go" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private const string NoPart = "The workshop has no visual sight, mark 1 in its stores; +market/list the yard, or bring one in the hold.";

        [Test]
        public void TheBayDesk_KeepsThePicksAndTheTypedPart_WhenALineArrives()
        {
            var root = new GameObject("BayPicksRoot");
            try
            {
                var sent = new List<string>();
                var coord = OpenTrade(root, TradeTerminalTab.Industry, sent);
                var hud = coord.Hud.gameObject;
                InputField Box(string name) => Part(hud, "Input_" + name).GetComponent<InputField>();
                coord.Hud.AppendModalResponseLine("Phoenix (#77) stands in a workshop.\n  Condition: damaged.\n" +
                    "  mend reactor                           650.00cr  3h30\n  unjam autocannon                       150.00cr  0h30");
                Box("Slot").text = "plant";
                Box("Part/Lot").text = "0123456789abcdef";
                Click(Part(hud, "BayJob_1"), "[ ] ADD");
                coord.Hud.AppendModalResponseLine("The Lark docks at Ceres.");
                Assert.AreEqual("[x] SEL", Label(Part(hud, "BayJob_1").GetComponentInChildren<Button>()), "B-100: the pick is lost");
                sent.Clear();
                Click(hud, "FIT PART");
                Click(hud, "CONFIRM");
                CollectionAssert.AreEqual(new[] { "+bay/fit #77=plant 0123456789abcdef" }, sent, "B-100: the boxes are empty");

                coord.Hud.AppendModalResponseLine("Phoenix (#77) stands in a workshop.\n  mend reactor                           650.00cr  3h30\n  unjam autocannon                       150.00cr  0h30");
                Click(Part(hud, "BayJob_1"), "[ ] ADD");
                coord.Hud.AppendModalResponseLine("The Lark docks at Ceres.");
                sent.Clear();
                Click(hud, "ORDER SELECTED (1)");
                Click(hud, "CONFIRM ORDER");
                CollectionAssert.AreEqual(new[] { "+bay/order #77=autocannon" }, sent);

                coord.Hud.AppendModalResponseLine("Heron (#78) stands in a workshop.\n  unjam autocannon                       150.00cr  0h30");
                Assert.AreEqual(1, Count(hud, "ORDER SELECTED (0)"), "the picks were for another hull");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheBayDesk_OrdersWhatOneOrderCanTake_AndSaysWhatItLeavesOut()
        {
            const string head = "Phoenix (#77) stands in a workshop.\n  Condition: damaged.\n  replace turret.sight                   400.00cr  4h00\n    " + NoPart;
            const string rest = "\n  replace radar                          400.00cr  4h00\n    the part                             200.00cr  from the workshop's stores" +
                "\n  rearm hull.cannon (4 rounds, 4 shells)  30.00cr  0h30\n  all                                    1,030.00cr  9h00";
            var root = new GameObject("BayOrderRoot");
            try
            {
                var sent = new List<string>();
                var coord = OpenTrade(root, TradeTerminalTab.Industry, sent);
                var hud = coord.Hud.gameObject;
                Part(hud, "Input_Ship").GetComponent<InputField>().text = "#77";
                coord.Hud.AppendModalResponseLine(head + rest);
                Click(hud, "ALL (2)");
                StringAssert.Contains("leaves out 1 without a part in the stores", coord.Hud.EconomyPanels.BayTriageBudgetSnapshot);
                sent.Clear();
                Click(hud, "Full Repair");
                StringAssert.Contains("Price: est. 630cr (4h30). It leaves out 1 without a part in the stores.", Part(hud, "IndustryViewport").GetComponentInChildren<Text>().text);
                Click(hud, "CONFIRM REPAIR");
                CollectionAssert.AreEqual(new[] { "+bay/order #77=radar,hull.cannon" }, sent, "B-104");

                coord.Hud.AppendModalResponseLine(head + rest);
                StringAssert.Contains("Full service est. 630cr (4h30), leaves out 1 without a part in the stores", Part(hud, "BaySummaryCard").GetComponentInChildren<Text>().text);
                sent.Clear();
                Click(hud, "FULL SVC");
                Click(hud, "CONFIRM");
                CollectionAssert.AreEqual(new[] { "+bay/order #77=radar,hull.cannon" }, sent, "B-104");

                // Every part is missing: there is nothing to order.
                coord.Hud.AppendModalResponseLine(head);
                StringAssert.Contains("Full service leaves out 1 without a part in the stores", Part(hud, "BaySummaryCard").GetComponentInChildren<Text>().text);
                foreach (string label in new[] { "FULL SVC", "FLIGHT (0)", "COMBAT (0)", "ALL (0)" })
                    Assert.IsFalse(Part(hud, "IndustryOrderCardsPanel").GetComponentsInChildren<Button>(true).Single(b => Label(b) == label).interactable, label);
                sent.Clear();
                Click(hud, "Full Repair");
                StringAssert.Contains("No repair to order", Part(hud, "IndustryViewport").GetComponentInChildren<Text>().text);
                CollectionAssert.IsEmpty(sent);

                // Nothing is left out: the price is the server's own total.
                Click(hud, "Bay Status");
                coord.Hud.AppendModalResponseLine("Phoenix (#77) stands in a workshop.\n  mend reactor                           650.00cr  3h30\n  all                                    650.00cr  3h30");
                Click(hud, "Full Repair");
                StringAssert.Contains("Price: 650.00cr (3h30).", Part(hud, "IndustryViewport").GetComponentInChildren<Text>().text);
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
                coord.Hud.AppendModalResponseLine("No recovery house has a hull for sale.");
                Box("#hull / site/blk").text = "#77";
                Box("Who / Port").text = "ceres";
                Part(hud, "SalvageActionComposerRow").transform.Find("Input_Fee cr").GetComponent<InputField>().text = "400";
                coord.Hud.AppendModalResponseLine("The Lark docks at Ceres.");
                Assert.AreEqual("#77", Box("#hull / site/blk").text, "B-100: any line drew the boxes again");

                Click(hud, "RETRIEVE");
                coord.Hud.AppendModalResponseLine("Post a retrieval of Wren to Ceres for 400.00cr. +salvage/retrieve #77=ceres fee=400 go");
                Click(hud, "CONFIRM RET");
                CollectionAssert.AreEqual(new[] { "+salvage/retrieve #77=ceres fee=400", "+salvage/retrieve #77=ceres fee=400 go" }, sent, "B-100");

                // Its reply can come after a desk that drew no boxes at all.
                coord.Hud.AppendModalResponseLine("You stand in no salvage claim.");
                Box("Who / Port").text = "Maren";
                sent.Clear();
                Click(hud, "AUTHORIZE");
                coord.Hud.AppendModalResponseLine("You would authorize Maren to recover the Wren and load her. +salvage/authorize #77=Maren go");
                Click(hud, "CONFIRM AUTH");
                CollectionAssert.AreEqual(new[] { "+salvage/authorize #77=Maren", "+salvage/authorize #77=Maren go" }, sent, "B-100");

                coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: false);
                coord.Hud.AppendModalResponseLine("In your hands: core #55, a governed Class I core.");
                Assert.AreEqual("#55", Box("#core/#hull").text);
                Box("Buyer").text = "Maren";
                Part(hud, "CoreOfferComposerCard").transform.Find("Input_Price cr").GetComponent<InputField>().text = "900";
                coord.Hud.AppendModalResponseLine("The Lark docks at Ceres.");
                sent.Clear();
                Click(hud, "POST OFFER");
                Click(hud, "CONFIRM OFFER");
                CollectionAssert.AreEqual(new[] { "+core/offer #55=Maren price=90000" }, sent, "B-100: the core offer row");

                // Nothing of it is left for the next character.
                coord.Hud.EconomyPanels.ResetSessionState();
                coord.Hud.AppendModalResponseLine("In your hands: core #55, a governed Class I core.");
                Assert.AreEqual(string.Empty, Box("Buyer").text);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TakeAsk_BuysAtTheFrontThatHoldsTheOrder()
        {
            foreach (var (front, good) in new[] { ("yard", "tacsim.part.plant.hauler_mk1"), ("works", "metals") })
            {
                var root = new GameObject("TakeAskRoot");
                try
                {
                    var sent = new List<string>();
                    var coord = OpenTrade(root, TradeTerminalTab.Industry, sent);
                    coord.ExecutePlayerCommand($"+{front}/buy 12");
                    // LISTED_TO_YOU in port/works.rs. The list of orders is gone: the command cleared it.
                    coord.Hud.AppendModalResponseLine($"Ceres Yard Supply lists you 1 {good} at 700.00cr each for order 12; buy again to take it.");
                    sent.Clear();
                    Click(coord.Hud.gameObject, "TAKE ASK");
                    Click(coord.Hud.gameObject, "CONFIRM");
                    CollectionAssert.AreEqual(new[] { $"+{front}/buy 12={good}" }, sent, "B-101");
                }
                finally
                {
                    Object.DestroyImmediate(root);
                }
            }
        }

        [Test]
        public void FundOrg_ShowsThatItWaitsWhenDrawnAgain_AndForgetsItInTime()
        {
            var root = new GameObject("FundOrgRoot");
            try
            {
                var sent = new List<string>();
                var coord = OpenTrade(root, TradeTerminalTab.Industry, sent);
                var hud = coord.Hud;
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""stickney"", ""port_name"": ""Stickney Yards"", ""credits_minor"": 5000000,
                    ""ship"": { ""hull_id"": ""#99"", ""hull_name"": ""Starling"", ""docked"": true,
                        ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 0, ""tank_limit_kg"": 80000, ""stores_days"": 0, ""stores_limit_days"": 120, ""items"": [] } } }"));
                hud.EconomyPanels.SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory.LightYard);
                hud.EconomyPanels.SetIndustryOrgForTests("House Kestrel");
                sent.Clear();
                Click(hud.gameObject, "FUND ORG");
                hud.EconomyPanels.RebuildIndustryCatalogCards();
                Assert.AreEqual(1, Count(hud.gameObject, "CONFIRM?"), "B-102: drawn again, it still says that it waits");
                Time.unscaledTime += TacSimSecondPress.WindowSeconds + 0.1f;
                TacSimSecondPress.Tick();
                Assert.AreEqual(0, Count(hud.gameObject, "CONFIRM?"), "B-102");
                Click(hud.gameObject, "FUND ORG");
                CollectionAssert.IsEmpty(sent, "B-102: one press never sends");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheCoreShop_OrdersTheCoreItQuotes()
        {
            var root = new GameObject("CoreShopRoot");
            try
            {
                var sent = new List<string>();
                var coord = OpenTrade(root, TradeTerminalTab.Industry, sent);
                var hud = coord.Hud.gameObject;
                coord.Hud.AppendModalResponseLine("The Occator Fitting Shop takes orders by wire; it fits nothing until it stands at a berth.");
                Assert.AreEqual(0, Count(hud, "ORDER CORE"));
                sent.Clear();
                Click(hud, "CLASS II");
                // CORE_BUY_PREVIEW in hardware/counter.rs.
                coord.Hud.AppendModalResponseLine("A governed Class II core: 2,400.00cr, made in 48 IC hours from a certified die.\nIt is delivered into your hands, titled to you. Add go to order it.");
                Click(hud, "ORDER CORE");
                Click(hud, "PAY 2,400.00cr");
                CollectionAssert.AreEqual(new[] { "+core/buy II", "+core/buy II go" }, sent, "B-103");
                coord.Hud.AppendModalResponseLine("The counter takes your order for a Class II core, 2,400.00cr. +core reads where it stands.");
                Assert.AreEqual(0, Count(hud, "ORDER CORE"));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheBayDesk_ReadsTheServersOwnWordsForAMissingPart_AndOrdersOneStorePartAtATime()
        {
            string source = File.ReadAllText(RepoPath("crates/tacsim/src/port/bay_work/mod.rs"));
            string noPart = Regex.Match(source, @"NO_PART: &str =\s*""([^""]+)""").Groups[1].Value.Replace("{part}", "visual sight, mark 1");
            string noStores = Regex.Match(source, @"stores_of\(ctx\.w, facility\)\.ok_or\(""([^""]+)""\)").Groups[1].Value;
            StringAssert.Contains("has no visual sight", noPart);
            StringAssert.Contains("keeps no stores", noStores);
            foreach (string sentence in new[] { noPart, noStores })
            {
                var bay = TacSimEconomyParsers.ParseBayLines(new[]
                {
                    "Phoenix (#77) stands in a workshop.",
                    "  replace sight                          400.00cr  4h00",
                    "    " + sentence,
                    "  replace radar                          400.00cr  4h00",
                    "    the part                         9,000.00cr  from the workshop's stores",
                    "  replace pdc                            400.00cr  4h00",
                    "    the part                         7,000.00cr  from the workshop's stores",
                    "  unjam autocannon                       150.00cr  0h30"
                });
                Assert.AreEqual(sentence, bay.QuotedJobs[0].StorePartUnavailable, "B-104");
                Assert.AreEqual(string.Empty, bay.QuotedJobs[1].StorePartUnavailable);
                var plan = TacSimEconomyParsers.BuildBayTriagePlan(bay, 5_000_000L, new[] { "sight", "radar", "pdc" });
                Assert.AreEqual("+bay/order #77=radar,autocannon", plan.FullOverhaul.OrderCommand);
                Assert.AreEqual(1, plan.Selected.MissingStorePartsCount);
                Assert.AreEqual(1, plan.Selected.LaterStorePartsCount);
                var steps = TacSimEconomyParsers.BuildRefitCashflowSequencer(bay, 5_000_000L, "#77");
                Assert.AreEqual("+bay/order #77=autocannon,pdc", steps.MaxAffordableOrderCommand);
                Assert.AreEqual(2, steps.BlockedByPartCount);

                // The refusal of an order is the same sentence, with no replace job above it.
                var refused = TacSimEconomyParsers.ParseBayLines(new[]
                {
                    "Phoenix (#77) stands in a workshop.",
                    "  replace sight                          400.00cr  4h00",
                    "    " + sentence,
                    "  rearm pdc                              150.00cr  0h30",
                    sentence
                });
                Assert.AreEqual(string.Empty, refused.QuotedJobs[1].StorePartUnavailable);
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
