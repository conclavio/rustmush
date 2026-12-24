using System.Collections.Generic;
using System.IO;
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
    /// <summary>The second press for an act that spends or ends something (ruling Q-53-7).</summary>
    public sealed class TacSimSecondPressTests
    {
        private const string VoidOffer =
            "Party B was a friend of yours: +field/void cancels the standing your party's fire on it cost, until your next command or ten IC minutes.";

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
            TacSimFeatureSwitches.SetTradeLoopsForTests(false);
            Time.unscaledTime = 0f;
        }

        /// <summary>Answers each order of a run as the server does when it files it.</summary>
        internal static void FileOrders(TacSimBatchCommandQueue queue)
        {
            for (int n = 1; queue.IsInFlight && n <= ParsedSailingPlan.MaxOrders; n++)
                queue.ObserveServerLine($"Order {n} filed: done. It is due when the orders before it are.");
            Assert.IsFalse(queue.IsInFlight);
        }

        /// <summary>The server says that no plan is filed, so a run knows where the hull starts.</summary>
        internal static void ReadEmptyPlan(TacSimTradeAndShipState trade) =>
            trade.IngestServerLine("No sailing plan is filed for the Starling.", 1f, out _);

        [Test]
        public void SendsOnlyTheCommandThatWaited_WithTheWordsItWasShownWith()
        {
            var twice = new TacSimSecondPress();
            Assert.IsFalse(twice.Press("@econ/pay 1/12=5", "pays 5cr"));
            Assert.IsTrue(twice.IsArmed("@econ/pay 1/12=5", "pays 5cr"));

            // Another destination, and then another price, are each a new act.
            Assert.IsFalse(twice.IsArmed("@econ/pay 1/13=5", "pays 5cr"));
            Assert.IsFalse(twice.Press("@econ/pay 1/13=5", "pays 5cr"));
            Assert.IsFalse(twice.Press("@econ/pay 1/13=5", "pays 6cr"));
            Assert.IsTrue(twice.Press("@econ/pay 1/13=5", "pays 6cr"));
            Assert.IsFalse(twice.Waits);
            Assert.IsFalse(twice.Press(string.Empty));
            Assert.IsFalse(twice.Waits);
        }

        [Test]
        public void OneActWaitsAtATime_AndTheOtherButtonGoesBackToRest()
        {
            var trade = new TacSimSecondPress();
            var law = new TacSimSecondPress();
            bool shown = false;
            trade.Press("+coop/release", "Salt Moth", waits => shown = waits);
            Assert.IsTrue(shown);
            law.Press("+debts/pay 12");
            Assert.IsFalse(shown);
            Assert.IsFalse(trade.Press("+coop/release", "Salt Moth"));
        }

        [Test]
        public void ForgetsTheActWhenItsTimeEnds_WhenTheWindowCloses_AndOnAnotherCharacter()
        {
            var root = new GameObject("SecondPressRoot");
            try
            {
                bool shown = false;
                bool open = true;
                var twice = new TacSimSecondPress(() => open);
                twice.Press("+coop/release", string.Empty, waits => shown = waits);
                Time.unscaledTime += TacSimSecondPress.WindowSeconds + 0.1f;
                Assert.IsFalse(twice.IsArmed("+coop/release"));
                TacSimSecondPress.Tick();
                Assert.IsFalse(shown);

                twice.Press("+coop/release", string.Empty, waits => shown = waits);
                open = false;
                Assert.IsFalse(twice.Press("+coop/release"));

                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                twice.Disarm();
                twice.Press("+coop/release", string.Empty, waits => shown = waits);
                Assert.IsTrue(shown);
                hud.ResetSessionState();
                Assert.IsFalse(shown);
                Assert.IsFalse(twice.Waits);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void NoDeskKeepsAnArmedFlagOfItsOwn()
        {
            // These are states of the ship or of the server's own quote, and the typing focus.
            var allowed = new Regex("AutoLock|EndUserPreview|chatFocus|Unarmed|ArmedSlot|ArmedMount|AutoTarget|FireRule");
            var field = new Regex(@"^\s*private\s+(?:static\s+)?(?:bool|string|float|int|Text|Button)\s+(_\w*[aA]rmed\w*|_\w*(?:ConfirmKey|ConfirmUntil))\b");
            var bad = new List<string>();
            var files = Directory.GetFiles(Path.GetDirectoryName(Path.GetDirectoryName(ScriptPath("Runtime/UI/TacSimSecondPress.cs"))), "*.cs", SearchOption.AllDirectories);
            Assert.Greater(files.Length, 50);
            foreach (string file in files)
            {
                string name = Path.GetFileName(file);
                // The Content Studio edits a draft on this computer, with an Undo, and sends no order. Two of its
                // screens do not say Studio in their names.
                if (name.Contains("Studio") || name.Contains("Audit") ||
                    name == "TacSimQuestNpcView.cs" || name == "TacSimStationLayoutView.cs") continue;
                foreach (string line in File.ReadLines(file))
                {
                    var m = field.Match(line);
                    if (m.Success && !allowed.IsMatch(m.Groups[1].Value)) bad.Add($"{name}: {m.Groups[1].Value}");
                }
            }
            CollectionAssert.IsEmpty(bad);
        }

        [Test]
        public void MoveOut_AsksWhichOfTwoHomes_AndNamesIt()
        {
            var root = new GameObject("TwoHomesRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var sent = new List<string>();
                hud.SocialModal.SetOpen(true, SocialModalTab.QuartersRelay);
                hud.SocialModal.OnCommandRequested += sent.Add;
                hud.SocialModal.IngestMailReadOutput(
                    "Tenancy #14 — Berth Suite 4B (property #3) · active\n  tenants: Nadia\n" +
                    "Tenancy #15 — Ring Loft (property #4) · active\n  tenants: Nadia",
                    string.Empty);

                hud.SocialModal.TriggerHomeLeaveClickForTests();
                hud.SocialModal.TriggerHomeLeaveClickForTests();
                Assert.AreEqual(0, sent.Count, "B-029: nobody chose a home yet");

                Click(root, "CHOOSE A HOME (2)");
                hud.SocialModal.TriggerHomeLeaveClickForTests();
                Assert.IsTrue(Shows(root, "CONFIRM: LEAVE Berth Suite 4B #14"));
                Click(root, "Berth Suite 4B #14");
                hud.SocialModal.TriggerHomeLeaveClickForTests();
                Assert.AreEqual(0, sent.Count, "another home is another act");
                Assert.IsTrue(Shows(root, "CONFIRM: LEAVE Ring Loft #15"));
                hud.SocialModal.TriggerHomeLeaveClickForTests();
                Assert.AreEqual("+home/leave #15", sent[0]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void OpenFire_AsksAgainForAnotherBearing()
        {
            var root = new GameObject("FieldFireRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.SceneIntelModal.SetOpen(true);
                hud.SceneIntelModal.SelectTab(SceneIntelTab.FieldRigs);
                var sent = new List<string>();
                hud.SceneIntelModal.OnCommandRequested += sent.Add;
                var fire = hud.SceneIntelModal.FieldOpenFireButtonForTests;
                fire.onClick.Invoke();
                foreach (var row in root.GetComponentsInChildren<Transform>(true))
                    if (row.gameObject.name == "BearingRow") Click(row.gameObject, "E");
                fire.onClick.Invoke();
                Assert.AreEqual(0, sent.Count);
                Assert.IsTrue(Shows(root, "CONFIRM FIRE E"));
                fire.onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+field/fire e" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AnOrderIsFiledOnlyWhenTheServerSaysSo_AndItsErrorMarkStopsTheRest()
        {
            var sent = new List<string>();
            string stopped = null;
            var queue = new TacSimBatchCommandQueue();
            var orders = new[] { "+ship/order buy metals 5", "+ship/order depart ceres", "+ship/order sell metals all" };
            queue.Enqueue(orders, sent.Add, onAbort: (reason, dropped) => stopped = $"{reason} ({dropped})");
            queue.ObserveServerLine("The Lark docks at Ceres.");
            Assert.AreEqual(1, sent.Count, "another line files no order");
            queue.ObserveServerLine("Order 4 filed: buy metals, 5 t. It is due next.");
            Assert.AreEqual(2, sent.Count);

            // No word of this refusal is known to the client. The mark on it is.
            const string Refusal = "There is a gate across that lane today.";
            Assert.IsFalse(TacSimBatchCommandQueue.IsServerRefusalLine(Refusal));
            queue.ObserveServerLine(Refusal, isError: true);
            Assert.AreEqual(2, sent.Count);
            StringAssert.StartsWith(Refusal, stopped);
            Assert.IsFalse(queue.IsInFlight);

            Assert.IsTrue(MushProtocol.IsErrorText(JsonNode.Parse(@"[{ ""text"": ""No."", ""tag"": ""error"" }]")));
            Assert.IsFalse(MushProtocol.IsErrorText(JsonNode.Parse(@"[{ ""text"": ""Yes."", ""tag"": ""tacsim"" }]")));
        }

        private static JsonNode PortFeed(string hull = "Starling") => JsonNode.Parse(@"{
            ""enabled"": true, ""venue"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""credits_minor"": 5000000,
            ""market_bulletins"": { ""by_good"": {
                ""metals"": [
                    { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_ask_minor"": 20000, ""best_ask_qty"": 25, ""is_current_port"": true },
                    { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 30000, ""best_bid_qty"": 25, ""is_current_port"": false }
                ] } },
            ""ship"": { ""hull_id"": ""#99"", ""hull_name"": """ + hull + @""", ""docked"": true,
                ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 60000, ""tank_limit_kg"": 80000,
                    ""stores_days"": 40, ""stores_limit_days"": 120, ""items"": [] } }
        }");

        [Test]
        public void LoadPlan_ShowsThatItWaits_StartsWhereTheFiledPlanEnds_AndDoesNotOutliveTheWindow()
        {
            TacSimFeatureSwitches.SetTradeLoopsForTests(true);
            var root = new GameObject("LoadPlanRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var sent = new List<string>();
                hud.OnCommandSubmitted += sent.Add;
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(PortFeed());
                void OpenSpreads()
                {
                    hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                    hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.Spreads);
                    sent.Clear();
                }

                // Nobody read the plan since login: it can end at another port, so the run waits for it.
                OpenSpreads();
                hud.TriggerBulletinSpreadLoadPlanForTests(0);
                hud.TriggerBulletinSpreadLoadPlanForTests(0);
                CollectionAssert.AreEqual(new[] { "+ship/orders", "+ship/orders" }, sent, "B-133");
                Assert.IsFalse(Shows(root, "CONFIRM PLAN"));
                trade.IngestServerLine("The sailing plan from order 2, as it stands now:", 1f, out _);
                Assert.IsFalse(trade.SailingPlanRead, "this header leaves out the orders before it");
                ReadEmptyPlan(trade);
                Assert.IsTrue(trade.SailingPlanRead);

                OpenSpreads();
                Assert.IsTrue(hud.TriggerBulletinSpreadLoadPlanForTests(0));
                Assert.IsTrue(Shows(root, "CONFIRM PLAN"), "B-132");
                Click(root, "CLOSE [ESC]");
                OpenSpreads();
                Assert.IsFalse(Shows(root, "CONFIRM PLAN"));
                Assert.IsTrue(hud.TriggerBulletinSpreadLoadPlanForTests(0));
                Assert.AreEqual(0, sent.Count, "B-132: the first press ended with the window");
                Time.unscaledTime += TacSimSecondPress.WindowSeconds + 0.1f;
                hud.TriggerBulletinSpreadLoadPlanForTests(0);
                Assert.AreEqual(0, sent.Count, "B-132: the first press ended with its time");
                hud.TriggerBulletinSpreadLoadPlanForTests(0);
                CollectionAssert.AreEqual(new[] { "+ship/order buy metals 25 max=210 short=hold" }, sent, "B-032: one order at a time");

                // A second run waits until the first is filed, and then buys where that one ends.
                hud.TriggerBulletinSpreadLoadPlanForTests(0);
                hud.TriggerBulletinSpreadLoadPlanForTests(0);
                Assert.AreEqual(1, sent.Count);
                string[] filed = { "buy metals, 25 t", "depart for Stickney Yards now", "sell metals, all" };
                for (int i = 0; i < filed.Length; i++)
                {
                    string line = $"Order {i + 1} filed: {filed[i]}.";
                    trade.IngestServerLine(line, 1f, out _);
                    hud.BatchQueue.ObserveServerLine(line);
                }
                sent.Clear();
                hud.TriggerBulletinSpreadLoadPlanForTests(0);
                hud.TriggerBulletinSpreadLoadPlanForTests(0);
                FileOrders(hud.BatchQueue);
                Assert.AreEqual("+ship/order depart ceres", sent[0], "B-133");
                Assert.AreEqual("+ship/order buy metals 25 max=210 short=hold", sent[1]);
                Assert.AreEqual("+ship/orders", sent[sent.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ARunSailsToItsFirstPortOnlyWhenTheFiledPlanEndsElsewhere()
        {
            var plan = TacSimEconomyParsers.ParseSailingPlanLines(new[]
            {
                "Sailing plan for Starling (rev 2, active):",
                "  1. depart stickney — next"
            });
            Assert.AreEqual("ceres", TacSimEconomyParsers.DepartureToBuyPort(plan, "ceres", "ceres"));
            Assert.IsNull(TacSimEconomyParsers.DepartureToBuyPort(plan, "ceres", "stickney"));
            Assert.IsNull(TacSimEconomyParsers.DepartureToBuyPort(new ParsedSailingPlan(), "ceres", "ceres"));
        }

        [Test]
        public void SortieConsent_BelongsToTheDraftItFollows()
        {
            string[] offered =
            {
                "Draft 1, revision 2, organizer #42 — +sortie/plan 42:1",
                "Work point: cell 120,88. An NPC commander advances the detachment there if the cell is on the site.",
                "Discard: +sortie/discard 1:2",
                "+sortie/accept 42:1:2:abcdef1234"
            };
            var desk = TacSimEconomyParsers.ParseSortiePlanningAndStationLines(offered);
            Assert.AreEqual("+sortie/accept 42:1:2:abcdef1234", desk.AcceptFenceCommand);
            Assert.AreEqual("Plan #1, revision 2, organizer #42", desk.ConsentDraftLabel);

            var next = new List<string>(offered) { "Draft 7, revision 1, organizer #43 — +sortie/plan 43:7" };
            desk = TacSimEconomyParsers.ParseSortiePlanningAndStationLines(next);
            Assert.AreEqual(2, desk.Drafts.Count);
            foreach (string left in new[] { desk.AcceptFenceCommand, desk.EditableDraftRev, desk.WorkPointText, desk.ConsentDraftLabel })
                Assert.AreEqual(string.Empty, left, "B-036");
        }

        [Test]
        public void AVoidOffer_HoldsTheClientsOwnQueries_UntilACommandOrItsTimeEndsIt()
        {
            var root = new GameObject("VoidOfferRoot");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var sent = new List<string>();
                coord.OnCommandDispatched += sent.Add;
                void Offer() => coord.Hud.SceneIntelModal.IngestServerOutputScoped(VoidOffer, null, false, false, false, true, false);

                Offer();
                coord.Hud.SocialModal.SetOpen(true, SocialModalTab.PartySquad);
                coord.ExecutePlayerCommand("+party");
                CollectionAssert.IsEmpty(sent, "B-037");
                coord.ExecutePlayerCommand("+field/void");
                coord.ExecutePlayerCommand("+party");
                CollectionAssert.AreEqual(new[] { "+field/void", "+party" }, sent);

                // The trade window asks the server for its own rows when it opens.
                typeof(TacSimGameCoordinator).GetField("_simulateConnectedForTests", Private).SetValue(coord, true);
                var ws = (MushWsClient)typeof(TacSimGameCoordinator).GetField("_ws", Private).GetValue(coord);
                var wire = new List<string>();
                ws.OnLineSent += wire.Add;
                var open = typeof(TacSimGameCoordinator).GetMethod("OpenVisualTradeTerminal", Private);
                Offer();
                open.Invoke(coord, new object[] { "SAILING PLAN", true });
                open.Invoke(coord, new object[] { "EXCHANGE", false });
                CollectionAssert.IsEmpty(wire, "B-037");
                Assert.IsTrue(coord.Hud.SceneIntelModal.HoldsVoidOffer);
                coord.Hud.SceneIntelModal.CloseVoidOffer();
                open.Invoke(coord, new object[] { "SAILING PLAN", true });
                CollectionAssert.AreEqual(new[] { "+credit", "+ship", "+ship/orders" }, wire);

                Offer();
                Time.unscaledTime += 26f;
                coord.ExecutePlayerCommand("+party");
                Assert.AreEqual(3, sent.Count);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheLaunchBoard_ActsOnThePlayersOwnDraftOnly_AndAsksAgain()
        {
            var root = new GameObject("LaunchBoardRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var sent = new List<string>();
                hud.OnCommandSubmitted += sent.Add;
                hud.OpenTradeAndSailingModal("JOBS", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                // An invitation that bears the same numbers as the player's own draft.
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
                {
                    "Draft 1, revision 2, organizer #7 — +sortie/plan 7:1",
                    "Discard: +sortie/discard 1:2",
                    "Draft 1, revision 2, organizer #42 — +sortie/plan 42:1"
                });
                sent.Clear();
                Assert.AreEqual(2, hud.EconomyPanels.LatestSortieBoard.Drafts.Count, "B-035");
                Assert.AreEqual(1, hud.EconomyPanels.LatestSortieBoard.Drafts.FindAll(d => d.ActivateMiningCommand.Length > 0).Count);
                var invitation = Part(root, "SortieDraft_42_1");
                Assert.AreEqual(1, invitation.GetComponentsInChildren<Button>(true).Length);
                Click(invitation, "INSPECT");
                CollectionAssert.AreEqual(new[] { "+sortie/plan 42:1" }, sent);
                sent.Clear();
                var own = Part(root, "SortieDraft_7_1");
                Click(own, "COMBAT");
                CollectionAssert.IsEmpty(sent);
                Click(own, "CONFIRM");
                CollectionAssert.AreEqual(new[] { "+sortie/activate 1:2=combat" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void APlansReply_LeadsToTheDuties_OfThePlayersOwnDraft()
        {
            var root = new GameObject("PlansReplyRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var sent = new List<string>();
                hud.OnCommandSubmitted += sent.Add;
                hud.OpenTradeAndSailingModal("JOBS", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                sent.Clear();
                // The list holds each draft's own row, and no line that says whose it is.
                hud.AppendModalResponseLine("> +sortie/plans", resetPreviousResponses: true);
                hud.AppendModalResponseLine("Draft 1, revision 2, organizer #7 — +sortie/plan 7:1");
                Click(Part(root, "SortieDraft_7_1"), "INSPECT");
                CollectionAssert.AreEqual(new[] { "+sortie/plan 7:1" }, sent);

                hud.AppendModalResponseLine("> +sortie/plan 7:1", resetPreviousResponses: true);
                hud.AppendModalResponseLine("Draft 1, revision 2, organizer #7 — +sortie/plan 7:1");
                hud.AppendModalResponseLine("Work point: none named. An NPC commander takes the default.");
                hud.AppendModalResponseLine("Discard: +sortie/discard 1:2");
                Click(Part(root, "SortieDraft_7_1"), "MINING");
                Click(Part(root, "SortieDraft_7_1"), "CONFIRM");
                CollectionAssert.AreEqual(new[] { "+sortie/plan 7:1", "+sortie/activate 1:2=mining" }, sent);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AnotherOrganizersRoster_WithThePlayersOwnNumbers_OffersNoAct()
        {
            var root = new GameObject("OtherRosterRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var sent = new List<string>();
                hud.OnCommandSubmitted += sent.Add;
                hud.OpenTradeAndSailingModal("JOBS", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                const string head = "Prepared detachment for draft 1, activation revision 1 (source draft revision 1, duty Mining).";
                var own = new List<string>
                {
                    "Draft 1, revision 1, organizer #7 — +sortie/plan 7:1",
                    "Discard: +sortie/discard 1:1",
                    head,
                    "Slot 1: unit #88 — NPC #501.",
                    "Arrange NPC station: +sortie/seat 1:1=1",
                    "Release: +sortie/deactivate 1:1"
                };
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, own);
                Assert.AreEqual(2, Part(root, "SortieActiveCard").GetComponentsInChildren<Button>(true).Length);
                Assert.AreEqual(2, Part(root, "SortieSlot_1").GetComponentsInChildren<Button>(true).Length);

                // What the server prints to a slot holder who is not the organizer.
                var both = new List<string>(own) { head, "Slot 1: unit #99 — NPC #502.", "Detachment IC chat: +sortie/chat 42:1:1" };
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, both);
                Assert.AreEqual(0, Part(root, "SortieActiveCard").GetComponentsInChildren<Button>(true).Length);
                Assert.AreEqual(0, Part(root, "SortieSlot_1").GetComponentsInChildren<Button>(true).Length);

                // An operation names its organizer, and so does each command on it.
                both.Add("Open operation 42:1:1; accepted draft revision 1.");
                both.Add("Slot 1: unit #99 — last confirmed field; history: +sortie/history #99:1.");
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, both);
                sent.Clear();
                Click(Part(root, "SortieSlot_1"), "RECOVER");
                CollectionAssert.AreEqual(new[] { "+sortie/recover 42:1:1=1" }, sent);
                Assert.IsEmpty(hud.EconomyPanels.LatestSortieBoard.EndOperationCommand);

                // The planning desk takes no reference from a roster that is not the player's own.
                hud.EconomyPanels.SetSortiePlanningOpen(true);
                hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { head, "Slot 1: unit #99 — NPC #502." });
                sent.Clear();
                hud.EconomyPanels.TriggerSortiePlanningActionForTests("end_op");
                hud.EconomyPanels.TriggerSortiePlanningActionForTests("end_op");
                CollectionAssert.IsEmpty(sent);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AFine_IsPaidOnTheSecondPress_WithItsAmountOnTheButton()
        {
            var root = new GameObject("FineRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.SceneIntelModal.SetOpen(true);
                var sent = new List<string>();
                hud.SceneIntelModal.OnCommandRequested += sent.Add;
                const string restriction = "Restrictions in force:\n  Martian Republic: trade refused. It lifts on paying fine #44.";
                hud.SceneIntelModal.IngestServerOutput("Your record:\n" + restriction, string.Empty);
                // No amount was read: the button asks for the record again and pays nothing.
                Click(root, "READ FINE #44");
                CollectionAssert.Contains(sent, "+record");
                Assert.IsFalse(sent.Exists(c => c.StartsWith("+debts/pay")));

                sent.Clear();
                hud.SceneIntelModal.IngestServerOutput(
                    "Your record:\nProven offenses:\n" +
                    "  Martian Republic: a sale of restricted goods, proven by a port audit, Day 12 08:30 IC; fine #44 of 500.00cr, past its grace: it holds your hull at its ports until paid (+debts/pay 44).\n" +
                    restriction, string.Empty);
                Click(root, "PAY FINE #44 (500.00cr)");
                CollectionAssert.IsEmpty(sent);
                Click(root, "CONFIRM PAY #44 (500.00cr)");
                CollectionAssert.Contains(sent, "+debts/pay #44");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheSimulator_AsksAgainBeforeTheMatchIsGivenUp()
        {
            var root = new GameObject("GiveUpRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var sent = new List<string>();
                hud.Overlays.OnCommandRequested += sent.Add;
                hud.Overlays.ShowArenaLobbyModal(true);
                sent.Clear();
                var row = Part(root, "SimMgmtRow");
                foreach (string act in new[] { "CONCEDE", "ABORT" })
                {
                    Click(row, act);
                    CollectionAssert.IsEmpty(sent);
                    Click(row, "CONFIRM " + act);
                    CollectionAssert.AreEqual(new[] { "sim " + act.ToLowerInvariant() }, sent);
                    sent.Clear();
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TradeFields_StartFreshForTheNextCharacter()
        {
            var root = new GameObject("TradeFieldsRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var fields = new List<InputField>();
                var starts = new List<string>();
                foreach (var body in new[] { hud.EconomyPanels.HistoryTabBody, hud.EconomyPanels.JobsTabBody, hud.EconomyPanels.IndustryTabBody,
                    Part(root, "SailingTabBody"), Part(root, "ExchangeTabBody") })
                    foreach (var f in body.GetComponentsInChildren<InputField>(true))
                    {
                        fields.Add(f);
                        starts.Add(f.text);
                    }
                Assert.Greater(fields.Count, 100);
                string leg = hud.SailingLegPreviewCommandSnapshot;
                foreach (var f in fields) f.text = "Old Name";
                hud.EconomyPanels.SetEscortModeForTests("field", "ahuna_mons");
                Assert.IsTrue(hud.EconomyPanels.SetJobsVenueForTests("stickney", "haul"));
                Click(root, "Cryst: Hold");
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                hud.AppendModalResponseLine("No recovery house has a hull for sale.");
                Click(root, "Ground: Auto");
                Assert.IsTrue(Shows(root, "Ground: recovery"));
                // The leg builder: a departure at the next preset hour and throttle, then a wait for the next rig.
                Click(root, "Sched Depart");
                Click(root, "At: Now");
                Click(root, "Thr: 100%");
                Click(root, "LEG: DEPART");
                Click(root, "Good: metals");
                Click(root, "LEG: BUY");
                Click(root, "Mode: Qty");
                Click(root, "LEG: SELL");
                Click(root, "All Rigs");
                Assert.AreNotEqual(leg, hud.SailingLegPreviewCommandSnapshot);
                hud.SelectExchangeListingFilter(TacSimHudController.ExchangeListingFilter.SellBids);
                hud.SetExchangeOnlyInHold(true);
                hud.SetExchangeOnlyProfitable(true);
                hud.SetExchangeSpreadsFromHereOnly(true);

                hud.ResetSessionState();

                for (int i = 0; i < fields.Count; i++)
                    Assert.AreEqual(starts[i], fields[i].text, fields[i].gameObject.name);
                Assert.AreEqual("passage", hud.EconomyPanels.SelectedEscortMode);
                Assert.AreEqual(string.Empty, hud.EconomyPanels.SelectedJobsVenue);
                Assert.IsTrue(Shows(root, "Board: Here"));
                Assert.IsTrue(Shows(root, "Cryst: Hold"));
                Assert.AreEqual(leg, hud.SailingLegPreviewCommandSnapshot);
                Click(root, "Sched Depart");
                Assert.IsTrue(Shows(root, "Thr: 100%"));
                Click(root, "At: Now");
                Assert.IsTrue(Shows(root, "At: +15m"));
                Click(root, "LEG: DEPART");
                Click(root, "LEG: BUY");
                Click(root, "LEG: SELL");
                Assert.IsTrue(Shows(root, "All Rigs"));
                Assert.AreEqual(TacSimHudController.ExchangeListingFilter.All, hud.ActiveExchangeListingFilter);
                Assert.AreEqual(string.Empty, hud.ActiveExchangeSearchQuery);
                Assert.IsFalse(hud.ExchangeOnlyInHold || hud.ExchangeOnlyProfitable || hud.ExchangeSpreadsFromHereOnly);
                hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: false);
                hud.AppendModalResponseLine("No recovery house has a hull for sale.");
                Assert.IsTrue(Shows(root, "Ground: Auto"));
                var sent = new List<string>();
                hud.OnCommandSubmitted += sent.Add;
                hud.EconomyPanels.SetJobsVenueForTests("stickney");
                StringAssert.DoesNotContain("haul", sent[0]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AnotherShipsNews_MovesNothingHere()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(PortFeed("Kestrel"));
            trade.IngestServerLine("Kestrel (Dray): under way for Ceres, leg 1 of 2; arrives in 3.0 IC days.", 1f, out _);
            Assert.IsTrue(trade.HasActiveVoyage);
            foreach (string line in new[]
            {
                "Lark docks at Ceres.",
                "07:55 UTC Lark docked at Ceres, Berth Gallery.",
                "Lark (Dray): docked Ceres, Berth Gallery.",
                "Aboard the Lark (FPC-D-0402), docked at Ceres.",
                "Lark (Dray): under way for Stickney, leg 1 of 1; arrives in 9.0 IC days.",
                "Clearance granted. 4 t reaction mass and 9 crew-days committed; the Lark is under way for Stickney, arrival in 9.0 IC days.",
                "Lark (Dray): cleared for Stickney; the lock is sealing."
            })
            {
                trade.IngestServerLine(line, 2f, out _);
                Assert.AreEqual("Ceres", trade.VoyageDestination, line);
                Assert.AreEqual("3.0", trade.VoyageEtaIcDays, line);
                Assert.IsFalse(TacSimTradeAndShipState.IsHullAtPortLine(line, trade.ShipHullName), line);
            }
            trade.IngestServerLine("Kestrel docks at Ceres.", 3f, out _);
            Assert.IsFalse(trade.HasActiveVoyage);
        }

        private const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

        private static bool Shows(GameObject root, string label)
        {
            foreach (var text in root.GetComponentsInChildren<Text>(true))
                if (text.text == label) return true;
            return false;
        }

        private static GameObject Part(GameObject root, string name)
        {
            foreach (var part in root.GetComponentsInChildren<Transform>(true))
                if (part.gameObject.name == name) return part.gameObject;
            Assert.Fail($"no part '{name}'");
            return null;
        }

        private static void Click(GameObject root, string label)
        {
            foreach (var button in root.GetComponentsInChildren<Button>(true))
            {
                var text = button.GetComponentInChildren<Text>(true);
                if (text == null || text.text != label || !button.interactable) continue;
                button.onClick.Invoke();
                return;
            }
            Assert.Fail($"no button '{label}'");
        }

        private static string ScriptPath(string relative)
        {
            for (string dir = Directory.GetCurrentDirectory(); !string.IsNullOrEmpty(dir); dir = Directory.GetParent(dir)?.FullName)
                foreach (string assets in new[] { "Assets", Path.Combine("unity", "Assets") })
                {
                    string path = Path.Combine(dir, assets, "_TacSim", "Scripts", relative);
                    if (File.Exists(path)) return path;
                }
            throw new FileNotFoundException(relative);
        }
    }
}
