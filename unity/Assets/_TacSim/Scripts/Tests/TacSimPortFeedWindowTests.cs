using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// The World and the Squad window on the feeds (doc 53c unit CL.40), in a whole client that talks to the recorded
    /// server. A moved desk asks for its sections once when it opens and sends no command.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private List<string> _sent;

        private TacSimSceneAndIntelModal World => _coord.Hud.SceneIntelModal;
        private TacSimSocialAndMailModal Squad => _coord.Hud.SocialModal;

        /// <summary>What a request gets beside the sample files of every section.</summary>
        private void OpenClient()
        {
            Time.unscaledTime += 60f;
            _server.Frames["port.network faction"] = Sample("port_network_faction.json");
            _server.Frames["port.operations ticket_id"] = Sample("port_operations_ticket.json");
            _server.Frames["scenes"] = JsonNode.Parse("null");
            _server.Frames["intel"] = Sample("intel.json");
            _server.Frames["tactics.contacts"] = Sample("tactics_contacts.json");
            _server.Frames["build proposal_id"] = Sample("build.json");
            _server.Frames["build"] = ListOfProposals();

            _root = new GameObject("FeedWindowsRoot");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            typeof(TacSimGameCoordinator).GetField("_ws", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_coord, _server.Client);
            _coord.EnsureSubsystems();
            _coord.Hud.ShowLoginOverlay(false);
            _sent = new List<string>();
            _coord.OnCommandDispatched += _sent.Add;
            _server.Pass(AnsweredMs);
            _server.Asked.Clear();
        }

        [TearDown]
        public void CloseClient()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = null;
        }

        private void Open(SceneIntelTab tab)
        {
            World.SetOpen(true);
            World.SelectTab(tab);
            _sent.Clear();
            _server.Pass(AnsweredMs);
            _server.Asked.Clear();
        }

        private void Open(SocialModalTab tab)
        {
            Squad.SetOpen(true, tab);
            _sent.Clear();
            _server.Pass(AnsweredMs);
            _server.Asked.Clear();
        }

        private void Press(string label) =>
            _coord.Hud.GetComponentsInChildren<Button>(true).First(b => b.gameObject.activeInHierarchy && Label(b) == label).onClick.Invoke();

        private static string Label(Component button) => button.GetComponentInChildren<Text>(true)?.text;

        /// <summary>A line that the server prints, as an answer to a command.</summary>
        private void Say(string line) => _server.Deliver("sys", Line(line));

        private static string Line(string text)
        {
            var spans = JsonNode.NewArray();
            spans.Add(RecordedPortServer.Object(("text", JsonNode.FromString(text))));
            return spans.ToJson();
        }

        private JsonNode Row(string feed, string section, int index) => _server.Frames[feed][section]["rows"][index];

        // ---- Opening ----------------------------------------------------------------------------------------

        [TestCase(SceneIntelTab.RpScene, "scenes {}")]
        [TestCase(SceneIntelTab.SignalContacts, "tactics.contacts {}")]
        [TestCase(SceneIntelTab.FactionsClocks, @"port.network {""sections"":[""factions"",""my_memberships"",""regions"",""stances""]}")]
        [TestCase(SceneIntelTab.TerritoryChronicle, @"port.network {""sections"":[""regions"",""isidis_operation""]}")]
        [TestCase(SceneIntelTab.RecordTickets, @"port.finance {""sections"":[""obligations""]}|port.operations {""sections"":[""end_user""]}|port.operations {""include_closed_tickets"":true,""sections"":[""tickets""]}")]
        [TestCase(SceneIntelTab.NpcIntel, "intel {}")]
        [TestCase(SceneIntelTab.FieldRigs, @"port.operations {""sections"":[""active_fields"",""open_fields"",""rigs""]}")]
        [TestCase(SceneIntelTab.SiteBuilder, @"build {""sections"":[""proposals"",""standing"",""places""]}")]
        public void AWorldTabAsksOnceWhenItOpens_AndSendsNoCommand(SceneIntelTab tab, string asks)
        {
            OpenClient();
            World.SelectTab(tab);
            World.SetOpen(true);
            _server.Pass(60_000);
            CollectionAssert.AreEqual(asks.Split('|'), _server.Asked);
            CollectionAssert.IsEmpty(_sent);

            World.SetOpen(false);
            _server.Asked.Clear();
            Feeds.Refresh("port.network", "factions", "my_memberships", "regions", "stances");
            Feeds.Refresh("port.finance", "obligations");
            Feeds.Refresh("port.operations", "tickets", "rigs", "active_fields");
            Feeds.Refresh("build", "proposals", "standing", "places");
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked, "a window that closed asks for nothing");
        }

        [TestCase(SocialModalTab.PartySquad, @"party {""sections"":[""parties"",""invitations""]}")]
        [TestCase(SocialModalTab.QuartersRelay, @"home {""sections"":[""homes"",""guest_of""]}|port.network {""sections"":[""relays"",""relay_foundry"",""relay_fleet""]}|port.operations {""sections"":[""stations""]}")]
        [TestCase(SocialModalTab.LogAndLaw, @"port.network {""sections"":[""law_receipts""]}|port.operations {""sections"":[""notes""]}")]
        [TestCase(SocialModalTab.TravelWatch, @"atlas.travel {""sections"":[""journey"",""watch""]}")]
        [TestCase(SocialModalTab.SeatsOrders, @"port.network {""include_terminal_envelopes"":true,""sections"":[""envelopes""]}|campaign {""sections"":[""operations"",""seats""]}|port.fleet {""sections"":[""hulls""]}")]
        public void ASquadTabAsksOnceWhenItOpens_AndSendsNoCommand(SocialModalTab tab, string asks)
        {
            OpenClient();
            Squad.SetOpen(true, tab);
            _server.Pass(60_000);
            CollectionAssert.AreEqual(asks.Split('|'), _server.Asked);
            CollectionAssert.IsEmpty(_sent);

            Squad.SetOpen(false);
            _server.Asked.Clear();
            Feeds.Refresh("port.network", "relays", "relay_foundry", "relay_fleet", "envelopes", "law_receipts");
            Feeds.Refresh("port.operations", "notes", "stations");
            Feeds.Refresh("party", "parties", "invitations");
            Feeds.Refresh("home", "homes", "guest_of");
            Feeds.Refresh("atlas.travel", "journey", "watch");
            Feeds.Refresh("campaign", "operations", "seats");
            Feeds.Refresh("port.fleet", "hulls");
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked, "a window that closed asks for nothing");
        }

        [Test]
        public void AHintAsksForWhatIsOnTheScreenAlone()
        {
            OpenClient();
            Open(SceneIntelTab.TerritoryChronicle);
            _server.Change("port.network/regions", "port.network/factions", "port.operations/tickets");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.network {""sections"":[""regions""]}" }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void NoAnswerAndARefusalAreNoEmptyList()
        {
            OpenClient();
            _server.Silent = true;
            World.SetOpen(true);
            World.SelectTab(SceneIntelTab.TerritoryChronicle);
            StringAssert.Contains("Loading...", World.TerritorySnapshot);
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.AreEqual("<i>No answer from the game.</i>", World.TerritorySnapshot);

            _server.Silent = false;
            _server.Refusal = TooFast;
            foreach (SceneIntelTab tab in new[] { SceneIntelTab.SignalContacts, SceneIntelTab.RecordTickets, SceneIntelTab.NpcIntel, SceneIntelTab.FactionsClocks })
            {
                World.SelectTab(tab);
                _server.Pass(AnsweredMs);
                string shown = string.Join("\n", _coord.Hud.GetComponentsInChildren<Text>(true).Where(t => t.gameObject.activeInHierarchy).Select(t => t.text));
                StringAssert.Contains(TooFast, shown, tab.ToString());
                foreach (string empty in new[] { "You hold no contacts", "You owe no fine", "You have opened no ticket", "You have no intel", "No factions are known" })
                    StringAssert.DoesNotContain(empty, shown, tab.ToString());
            }
            CollectionAssert.IsEmpty(_sent);
        }

        // ---- Factions and territory -------------------------------------------------------------------------

        [Test]
        public void TheFactionsShowEveryRow_AndTheDossierWhatTheCommandPrints()
        {
            OpenClient();
            Open(SceneIntelTab.FactionsClocks);
            Assert.AreEqual(15, World.VisibleFactionRowCount);
            StringAssert.Contains("<b>Dock Guild</b> <color=#66EEAA>[Agent]</color>", World.FactionRowSnapshot(0));
            StringAssert.Contains("Neutral (+6)", World.FactionRowSnapshot(0));
            StringAssert.Contains("Neutral (+0)", World.FactionRowSnapshot(1));

            World.ClickFactionRowForTests(0);
            StringAssert.Contains("Loading...", World.FactionDossierSnapshot);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.network {""faction"":""Dock Guild"",""sections"":[""factions""]}" }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
            CollectionAssert.AreEqual(new[]
            {
                "<color=#66EECC><b>DOCK GUILD — DOSSIER</b></color>",
                "Dock Guild  (also known as guild)",
                "The crews of the crater berths.",
                "Contracted to Freeport.",
                "Known members (1):",
                "  Captain, Agent [level 2]",
                "Voice of the faction: Old Marrow",
                "Resource: influence.docks = 4",
                "Your membership: level 2, Agent",
                "Stance toward Night Lines: hostile.",
                "<color=#FFCC66><b>RECENT STANDING RECEIPTS:</b></color>",
                "  <color=#66EEAA><b>+6</b></color> A haul delivered. <color=#88AABB>[haul:4001]</color>"
            }, World.FactionDossierSnapshot.Split('\n'));
        }

        [Test]
        public void TheDossierNamesNothingThatIsNotForThePlayer_AndSaysUnknownForWhatIsMissing()
        {
            OpenClient();
            var faction = _server.Frames["port.network faction"]["factions"]["rows"][0];
            faction["voices"] = JsonNode.Null;
            faction["resources"] = JsonNode.Null;
            faction["members"]["rows"][0]["level"] = JsonNode.Null;
            faction["standing"]["receipts"]["rows"][0]["is_voided"] = JsonNode.FromBool(true);
            Open(SceneIntelTab.FactionsClocks);
            World.ClickFactionRowForTests(0);
            _server.Pass(AnsweredMs);
            string dossier = World.FactionDossierSnapshot;
            StringAssert.Contains("\n  Captain, Agent\n", dossier);
            StringAssert.Contains("(voided)", dossier);
            foreach (string word in new[] { "Voice", "Resource", TacSimFeedWords.Unknown }) StringAssert.DoesNotContain(word, dossier);

            foreach (string key in new[] { "voices", "resources", "members" }) faction.RemoveKey(key);
            faction["standing"]["receipts"]["rows"][0].RemoveKey("delta");
            Row("port.network", "factions", 1).RemoveKey("is_member");
            Row("port.network", "factions", 1)["standing"] = JsonNode.Null;
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            dossier = World.FactionDossierSnapshot;
            foreach (string line in new[] { "Voice of the faction: unknown", "Resource: unknown", "Known members: unknown", "<b>unknown</b></color> A haul" })
                StringAssert.Contains(line, dossier);
            StringAssert.Contains("[Member: unknown]", World.FactionRowSnapshot(1));
            Assert.AreEqual("<b>Belt Carriers' Cooperative</b> <color=#88A0B8>[Member: unknown]</color>", World.FactionRowSnapshot(1), "a hidden one has no public standing");

            foreach (string key in new[] { "charter", "standing" }) faction.RemoveKey(key);
            Row("port.network", "factions", 1).RemoveKey("standing");
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("\nCharter: unknown\n", World.FactionDossierSnapshot);
            StringAssert.EndsWith("RECENT STANDING RECEIPTS:</b></color>\n  unknown", World.FactionDossierSnapshot);
            StringAssert.Contains("Standing unknown", World.FactionRowSnapshot(1));
            faction["standing"] = JsonNode.Null;
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            StringAssert.DoesNotContain("RECEIPTS", World.FactionDossierSnapshot);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AFactionsHoldingsComeFromTheRegions_AndAMutualStanceIsSaidOnce()
        {
            OpenClient();
            var stances = _server.Frames["port.network"]["stances"]["rows"];
            var back = stances[0].Clone();
            back["from"] = stances[0]["to"].Clone();
            back["to"] = stances[0]["from"].Clone();
            stances.Add(back);
            _server.Frames["port.network faction"]["factions"]["rows"][0]["name"] = JsonNode.FromString("Freeport");
            Open(SceneIntelTab.FactionsClocks);
            World.ClickFactionRowForTests(7);
            _server.Pass(AnsweredMs);
            StringAssert.Contains("\nHolds Ceres station (de jure).\nHolds Ceres station (de facto).\n", World.FactionDossierSnapshot);
            StringAssert.DoesNotContain("Stance", World.FactionDossierSnapshot);

            _server.Frames["port.network faction"] = Sample("port_network_faction.json");
            World.ClickFactionRowForTests(0);
            _server.Pass(AnsweredMs);
            StringAssert.Contains("Stance toward Night Lines: hostile (mutual).", World.FactionDossierSnapshot);
            StringAssert.DoesNotContain("stands", World.FactionDossierSnapshot);
        }

        [Test]
        public void WhatTheFeedLeavesOutOfAFactionIsReadInTheServersWords_UntilTheNextPress()
        {
            OpenClient();
            var mine = _server.Frames["port.network"]["my_memberships"]["rows"][0];
            mine["visibility"] = JsonNode.FromString("covert");
            Open(SceneIntelTab.FactionsClocks);
            World.ClickFactionRowForTests(0);
            _server.Pass(AnsweredMs);
            StringAssert.Contains("Your membership: level 2, Agent  (covert — only you and staff know)", World.FactionDossierSnapshot);

            Press("READ CHARTER & ACCOUNTS");
            CollectionAssert.AreEqual(new[] { "+faction Dock Guild" }, _sent);
            Say("Dock Guild  (also known as guild)\n  Treasury: 40.00cr");
            // A hint draws the desk again, and the answer stays.
            _server.Change("port.network/factions");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("Treasury: 40.00cr", World.FactionDossierSnapshot);
            StringAssert.DoesNotContain("DOSSIER", World.FactionDossierSnapshot);
            Press("BACK TO THE DOSSIER");
            StringAssert.StartsWith("<color=#66EECC><b>DOCK GUILD — DOSSIER", World.FactionDossierSnapshot);

            Press("READ CHARTER & ACCOUNTS");
            Say("Dock Guild");
            World.ClickFactionRowForTests(1);
            _server.Pass(AnsweredMs);
            StringAssert.StartsWith("<color=#66EECC><b>BELT CARRIERS", World.FactionDossierSnapshot);
        }

        [Test]
        public void TheTerritoryShowsWhoHoldsIt_AndWhereItLies()
        {
            OpenClient();
            Row("port.network", "regions", 3)["control"] = JsonNode.NewArray();
            Open(SceneIntelTab.TerritoryChronicle);
            string shown = World.TerritorySnapshot;
            StringAssert.Contains("<b>Ceres station</b> — Freeport (de jure since January 1, 0); Freeport (de facto since January 1, 0);", shown);
            StringAssert.Contains("neighborhood OOC Area, 120 m × 90 m at (20, 20)", shown);
            StringAssert.Contains("Belt Carriers' Cooperative (de facto since January 1, 0) <color=#FFAA55><b>[CONTESTED: Republic]</b></color>", shown);
            StringAssert.Contains("<b>Phobos and Stickney Yards</b> — <color=#889EB2>Unclaimed</color>", shown);
            Assert.AreEqual(1, shown.Split('×').Length - 1, "a region that is on no map says no place");

            Row("port.network", "regions", 3).RemoveKey("control");
            Row("port.network", "regions", 3).RemoveKey("footprint");
            Row("port.network", "regions", 2)["control"][1].RemoveKey("contested_by");
            _server.Frames["port.network"]["regions"]["truncated"] = JsonNode.FromBool(true);
            _server.Frames["port.network"]["regions"]["total"] = JsonNode.FromLong(6);
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("<b>Phobos and Stickney Yards</b> — unknown\n   Map: unknown", World.TerritorySnapshot);
            StringAssert.Contains("Cooperative (de facto since January 1, 0) [Contested: unknown]", World.TerritorySnapshot);
            StringAssert.EndsWith("<i>2 more not shown.</i>", World.TerritorySnapshot);

            _server.Frames["port.network"]["regions"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("<i>No territory is mapped.</i>", World.TerritorySnapshot);
        }

        // ---- Fines ------------------------------------------------------------------------------------------

        /// <summary>A debt of the player's own, as `port.finance` sends one.</summary>
        private JsonNode Debt(int id, string cause, bool canPay)
        {
            var debt = Sample("port_finance.json")["obligations"]["rows"][0].Clone();
            debt["id"] = JsonNode.FromLong(id);
            debt["repeats"] = JsonNode.FromBool(false);
            debt["cause"] = JsonNode.FromString(cause);
            debt["amount_text"] = JsonNode.FromString("500.00cr");
            debt["can_pay"] = JsonNode.FromBool(canPay);
            debt["pay_blocked_text"] = canPay ? JsonNode.Null : JsonNode.FromString("Your account is <b>short</b> of 500.00cr.");
            return debt;
        }

        [Test]
        public void AFineIsPaidOnTheSecondPress_ByItsNumber_AndTheServersReasonShowsWhenItCannotBe()
        {
            OpenClient();
            var debts = _server.Frames["port.finance"]["obligations"]["rows"];
            debts.Add(Debt(44, "charge", canPay: true));
            debts.Add(Debt(45, "fine", canPay: false));
            var orgs = Debt(46, "charge", canPay: true);
            orgs["is_personal"] = JsonNode.FromBool(false);
            debts.Add(orgs);
            var due = Debt(47, "charge", canPay: true);
            due["role"] = JsonNode.FromString("creditor");
            debts.Add(due);
            // It is taken from the account by itself.
            var rent = Debt(48, "charge", canPay: false);
            rent["repeats"] = JsonNode.FromBool(true);
            debts.Add(rent);
            var untold = Debt(49, "fine", canPay: true);
            untold.RemoveKey("amount_text");
            debts.Add(untold);
            debts.Add(Debt(50, "port_fine", canPay: true));
            debts.Add(Debt(51, "release_fee", canPay: true));
            Open(SceneIntelTab.RecordTickets);

            var shown = _coord.Hud.GetComponentsInChildren<Button>(true)
                .Where(b => b.gameObject.activeInHierarchy && Label(b).StartsWith("PAY ", StringComparison.Ordinal)).ToList();
            CollectionAssert.AreEqual(new[]
            {
                "PAY CHARGE #44 (500.00cr)",
                "PAY FINE #45 (500.00cr) — <color=#FFCC66>Your account is ‹b›short‹/b› of 500.00cr.</color>",
                "PAY FINE #49 (unknown) — <color=#FFCC66>The server did not say how much it is.</color>",
                "PAY PORT FINE #50 (500.00cr)",
                "PAY RELEASE FEE #51 (500.00cr)"
            }, shown.Select(Label));
            CollectionAssert.AreEqual(new[] { true, false, false, true, true }, shown.Select(b => b.interactable));

            Press("PAY CHARGE #44 (500.00cr)");
            CollectionAssert.IsEmpty(_sent);
            // The desk is drawn again while the press waits.
            _server.Change("port.finance/obligations");
            _server.Pass(AnsweredMs);
            Press("CONFIRM PAY #44 (500.00cr)");
            CollectionAssert.AreEqual(new[] { "+debts/pay #44" }, _sent);
            _server.Asked.Clear();
            _server.Frames["port.finance"]["obligations"] = Sample("port_finance.json")["obligations"];
            Say("You pay 500.00cr.");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("You pay 500.00cr.", World.AnswerSnapshot);
            CollectionAssert.AreEqual(new[] { @"port.finance {""sections"":[""obligations""]}" }, _server.Asked);
            Assert.IsNull(World.PayFirstFineButtonForTests);
            Assert.IsTrue(_coord.Hud.GetComponentsInChildren<Text>(true).Any(t => t.gameObject.activeInHierarchy && t.text == "You owe no fine and no charge. What an organization owes stands under Money, in the trade terminal."));
        }

        // ---- What the client sends by itself -----------------------------------------------------------------

        /// <summary>The first frame of a new connection, for a player with no change yet: so there is no void offer.</summary>
        internal static void SayNothingChanged(MushWsClient client) => client.PortFeeds.Changed(JsonNode.Parse(
            @"{""schema"":{""id"":""panel.changed"",""version"":1},""started_utc"":1797967200,""revisions"":{}}"));

        [Test]
        public void ALostLinkLeavesAVoidOfferOpen()
        {
            OpenClient();
            Offer();
            _server.Commands.Clear();
            _server.Deliver("resumed", @"{""replayed"":false}");
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Commands, "the server shows the room by itself");
            Assert.IsTrue(World.HoldsVoidOffer);
        }

        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        [TestCase(false, true)]
        public void AtALoginTheLookAndTheStepOutOfLimboWaitUntilNoVoidOfferIsOpen(bool offered, bool hadTheTabOpen)
        {
            OpenClient();
            if (hadTheTabOpen)
            {
                // The store keeps the section of a closed tab, and nobody asks for it.
                Open(SceneIntelTab.FieldRigs);
                World.SetOpen(false);
            }
            var client = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(TacSimGameCoordinator).GetField("_simulateConnectedForTests", client).SetValue(_coord, true);
            var update = typeof(TacSimGameCoordinator).GetMethod("Update", client);
            var astra = TacSimAvatarProfile.CreateDefault(PlayerAvatarPreset.StellarGirlAstra);
            _coord.Hud.CharacterSheet.SetAvatarProfile(astra, markSynced: false);
            // The room is the first thing that a connection brings, and the word of an offer comes long after it.
            _coord.ResetSessionState();
            Feeds.Clear();
            _sent.Clear();
            _server.Deliver("room", @"{""id"":""#0"",""name"":""Limbo"",""exits"":[{""name"":""Ceres Freeport"",""aliases"":[""ceres""]}]}");
            _server.Login("#7");
            _coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{""self_id"":""#7"",""self_avatar"":null,""avatars"":{}}"));
            _server.Pass(AnsweredMs);
            update.Invoke(_coord, null);
            CollectionAssert.IsEmpty(_sent, "the server has not said yet whether there is an offer");

            if (offered)
            {
                Holds("port_operations_field.json", "active_fields");
                _server.Change("port.operations/active_fields");
                update.Invoke(_coord, null);
                CollectionAssert.IsEmpty(_sent, "the answer is on the way");
                _server.Pass(AnsweredMs);
                update.Invoke(_coord, null);
                CollectionAssert.IsEmpty(_sent);
                Assert.IsTrue(World.HoldsVoidOffer);

                _server.Frames["port.operations"]["active_fields"] = Sample("port_operations.json")["active_fields"];
                World.CloseVoidOffer();
                _server.Pass(AnsweredMs);
            }
            else
            {
                _server.Change();
            }
            update.Invoke(_coord, null);
            update.Invoke(_coord, null);
            CollectionAssert.AreEqual(new[] { "+avatar/set " + astra.ToWireSpec(), "goto ceres" }, _sent);
        }

        [Test]
        public void TheAnswerToAnEarlierPressIsNotTheAnswerToTheNextOne()
        {
            OpenClient();
            _server.Frames["port.finance"]["obligations"]["rows"].Add(Debt(44, "charge", canPay: true));
            Open(SceneIntelTab.RecordTickets);
            string intro = World.AnswerSnapshot;
            Press("PAY CHARGE #44 (500.00cr)");
            Press("CONFIRM PAY #44 (500.00cr)");
            Say("You pay 500.00cr.");
            _server.Pass(AnsweredMs);

            // A window that reads its feeds again sends nothing.
            _sent.Clear();
            _coord.Hud.GetComponentsInChildren<Button>(true).Last(b => b.gameObject.activeInHierarchy && Label(b) == "REFRESH").onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("You pay 500.00cr.", World.AnswerSnapshot);

            _coord.ExecutePlayerCommand("+where");
            Say("You stand in the Berth Gallery.");
            _server.Pass(0);
            Assert.AreEqual(intro, World.AnswerSnapshot);

            // The strip of the Squad window goes by the same rule.
            Open(SocialModalTab.SeatsOrders);
            intro = Squad.AnswerSnapshot;
            Squad.IssueOrderForTests("Phoenix", "Hold orbit");
            Say("The link is full.");
            _server.Pass(0);
            StringAssert.Contains("The link is full.", Squad.AnswerSnapshot);
            TacSimSecondPress.LetGo("+seat/leave");
            _coord.ExecutePlayerCommand("+seat/leave");
            Assert.AreEqual(intro, Squad.AnswerSnapshot);
        }

        [Test]
        public void NothingInTheRecordMakesAButton()
        {
            OpenClient();
            Open(SceneIntelTab.RecordTickets);
            Press("READ RECORD");
            Say("Restrictions in force:\n  Martian Republic: trade refused. It lifts on paying fine #44.");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("fine #44", World.RecordSummarySnapshot);
            Assert.IsNull(World.PayFirstFineButtonForTests);
        }

        // ---- Tickets ----------------------------------------------------------------------------------------

        [Test]
        public void APlayerReadsTheirOwnRequestAfterStaffHaveReplied_AndAnswers()
        {
            OpenClient();
            var comments = _server.Frames["port.operations ticket_id"]["tickets"]["rows"][0]["comments"]["rows"];
            comments[1]["at_utc"] = JsonNode.FromLong(5122 - 120);
            comments.Add(comments[0].Clone());
            comments[2]["text"] = JsonNode.FromString("To buy: +core/accept #99");
            comments[2]["at_utc"] = JsonNode.FromLong(5122 - 7200);
            var ticket = _server.Frames["port.operations ticket_id"]["tickets"]["rows"][0];
            ticket["comments"]["total"] = JsonNode.FromLong(6);
            ticket["comments"]["truncated"] = JsonNode.FromBool(true);
            ticket["tags"] = JsonNode.Parse(@"[""dock"",""<b>lamp</b>""]");
            Open(SceneIntelTab.RecordTickets);
            Assert.AreEqual(1, World.VisibleTicketRowCount);
            Assert.AreEqual("Select a support ticket on the left to inspect its comment trail.", World.TicketDetailSnapshot);

            World.ClickTicketRowForTests(0);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.operations {""ticket_id"":1,""sections"":[""tickets""]}" }, _server.Asked);
            CollectionAssert.AreEqual(new[]
            {
                "<color=#66EECC><b>TICKET #1 [REQ]</b></color> — <b>Rig lamp</b>",
                "Status: <b>Open</b> · Opener: Digger · Assignee: (none)",
                "Opened: 30s ago · Updated: 12s ago",
                "Tags: dock, ‹b›lamp‹/b›",
                "1. <b>Digger</b> (30s ago): The mast lamp is out.",
                "<i>3 more not shown.</i>",
                "5. <b>Digger</b> (2h ago): To buy: +core/accept #99",
                "6. <b>God</b> (2m ago): Swap it at the Ceres yard."
            }, World.TicketDetailSnapshot.Split('\n'));
            Assert.IsEmpty(_coord.Hud.ChatOffersForTests);

            _server.Asked.Clear();
            World.ReplyToTicketForTests("Thank you");
            CollectionAssert.AreEqual(new[] { "+job/comment #1=Thank you" }, _sent);
            Say("Comment added to job 1.");
            comments.Add(comments[0].Clone());
            comments[3]["text"] = JsonNode.FromString("Thank you");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("Comment added to job 1.", World.AnswerSnapshot);
            Assert.AreEqual(2, _server.Asked.Count, "the list and the thread");
            Assert.AreEqual(string.Empty, Box("Reply to selected ticket...").text);
            Assert.IsTrue(ReplyButton.interactable);
        }

        // The line goes out with a space for the tab, and so the thread has it.
        [Test]
        public void AReplyWithATab_IsKnownInTheThread_AndEmptiesItsBox()
        {
            OpenClient();
            var comments = _server.Frames["port.operations ticket_id"]["tickets"]["rows"][0]["comments"]["rows"];
            Open(SceneIntelTab.RecordTickets);
            World.ClickTicketRowForTests(0);
            _server.Pass(AnsweredMs);
            World.ReplyToTicketForTests("Thank\tyou");
            var reply = comments[0].Clone();
            reply["text"] = JsonNode.FromString("Thank you");
            comments.Add(reply);
            _server.Pass(AnsweredMs);
            Assert.AreEqual(string.Empty, Box("Reply to selected ticket...").text);
        }

        private InputField Box(string hint) =>
            _coord.Hud.GetComponentsInChildren<InputField>(true).First(f => (f.placeholder as Text)?.text == hint);

        private Button ReplyButton => _coord.Hud.GetComponentsInChildren<Button>(true).First(b => b.gameObject.activeInHierarchy && Label(b) == "REPLY");

        [Test]
        public void ARefusedReplyKeepsItsWords_AndAClosedTicketTakesNone()
        {
            OpenClient();
            var ticket = _server.Frames["port.operations ticket_id"]["tickets"]["rows"][0];
            Open(SceneIntelTab.RecordTickets);
            World.ClickTicketRowForTests(0);
            _server.Pass(AnsweredMs);
            StringAssert.DoesNotContain("takes no reply", World.TicketDetailSnapshot);

            // Staff close it while the thread is on the screen, and no hint says so.
            ticket["status"] = JsonNode.FromString("resolved");
            World.ReplyToTicketForTests("It broke again");
            Assert.IsFalse(ReplyButton.interactable, "a second press sends nothing");
            Say("job 1 is already closed");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "+job/comment #1=It broke again" }, _sent);
            StringAssert.Contains("already closed", World.AnswerSnapshot);
            Assert.AreEqual("It broke again", Box("Reply to selected ticket...").text);
            Assert.IsFalse(ReplyButton.interactable);
            StringAssert.EndsWith("\n<i>This ticket is closed and takes no reply. File a new request if you need more.</i>", World.TicketDetailSnapshot);

            ticket["status"] = JsonNode.FromString("denied");
            Feeds.Refresh("port.operations", "tickets");
            _server.Pass(AnsweredMs);
            Assert.IsFalse(ReplyButton.interactable);

            // Without a status nobody knows, so the server may say it.
            ticket.RemoveKey("status");
            Feeds.Refresh("port.operations", "tickets");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("Status: <b>unknown</b>", World.TicketDetailSnapshot);
            Assert.IsTrue(ReplyButton.interactable);
        }

        [Test]
        public void AReplyGoesOutOnce_AlsoWhenTheThreadCouldNotBeReadBefore()
        {
            OpenClient();
            Open(SceneIntelTab.RecordTickets);
            World.ClickTicketRowForTests(0);
            _server.Pass(AnsweredMs);
            void Reply()
            {
                if (ReplyButton.interactable) ReplyButton.onClick.Invoke();
            }

            _server.Silent = true;
            Feeds.Refresh("port.operations", "tickets");
            _server.Pass(GatherMs + 2 * AnswerMs);
            StringAssert.Contains("This may be out of date.", World.TicketDetailSnapshot);
            Box("Reply to selected ticket...").text = "Thank you";
            Reply();
            Reply();
            _server.Pass(GatherMs + AnswerMs);
            Reply();
            CollectionAssert.AreEqual(new[] { "+job/comment #1=Thank you" }, _sent);

            // Nobody told whether it came in, so the player may try again.
            _server.Pass(AnswerMs);
            Reply();
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void AnEmptyTicketListSaysWhoseItIs()
        {
            OpenClient();
            _server.Frames["port.operations"]["tickets"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");
            Open(SceneIntelTab.RecordTickets);
            Assert.IsTrue(_coord.Hud.GetComponentsInChildren<Text>(true).Any(t => t.gameObject.activeInHierarchy && t.text == "You have opened no ticket, and none is assigned to you."));

            // Staff work whole queues. They read those in the pane of the thread, until they pick a ticket.
            Press("READ QUEUES");
            CollectionAssert.AreEqual(new[] { "+jobs" }, _sent);
            Say("   3  REQ      open         Stuck airlock                  Kira / -");
            _server.Frames["port.operations"] = Sample("port_operations.json");
            Feeds.Refresh("port.operations", "tickets");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("Stuck airlock", World.TicketDetailSnapshot);
            World.ClickTicketRowForTests(0);
            _server.Pass(AnsweredMs);
            StringAssert.StartsWith("<color=#66EECC><b>TICKET #1 [REQ]", World.TicketDetailSnapshot);
        }

        [Test]
        public void ATicketThatIsNotThePlayersHasNoThreadAndNoReply()
        {
            OpenClient();
            Open(SceneIntelTab.RecordTickets);
            _server.Frames["port.operations ticket_id"]["tickets"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");
            World.ClickTicketRowForTests(0);
            _server.Pass(AnsweredMs);
            Assert.AreEqual("You have no ticket #1.", World.TicketDetailSnapshot);
            World.ReplyToTicketForTests("Thank you");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AFiledRequestShowsInTheListWithoutACommand()
        {
            OpenClient();
            Open(SceneIntelTab.RecordTickets);
            Box("New request title...").text = "Rig lamp";
            Box("Describe support request...").text = "It broke again";
            Press("FILE REQ");
            CollectionAssert.AreEqual(new[] { "+request Rig lamp=It broke again" }, _sent);
            Say("You already have 16 open requests (the cap is 16).");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.operations {""include_closed_tickets"":true,""sections"":[""tickets""]}" }, _server.Asked);
            // The ticket of the same title is an older one, so the server refused this one and its words stay.
            Assert.AreEqual("Rig lamp", Box("New request title...").text);
            Assert.AreEqual("It broke again", Box("Describe support request...").text);

            var filed = Row("port.operations", "tickets", 0).Clone();
            filed["id"] = JsonNode.FromLong(9);
            _server.Frames["port.operations"]["tickets"]["rows"].Add(filed);
            Press("FILE REQ");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(string.Empty, Box("New request title...").text);
            Assert.AreEqual(string.Empty, Box("Describe support request...").text);
        }

        // ---- The scene --------------------------------------------------------------------------------------

        /// <summary>The server's sample of a scene, to its facilitator or to somebody else in it.</summary>
        private static JsonNode Scene(string status = "active", string reason = null, string file = "scenes.json")
        {
            var scene = With(Sample(file), "status", JsonNode.FromString(status));
            return With(scene, "pause_reason", reason == null ? JsonNode.Null : JsonNode.FromString(reason));
        }

        private string Banner() => World.Pill.Words;

        /// <summary>The buttons of the scene that are on.</summary>
        private string SceneActs()
        {
            string[] acts = { "START TIMESTOP", "NEXT TURN", "PAUSE", "RESUME", "REWIND", "LEAVE SCENE", "END SCENE" };
            return string.Join("|", _coord.Hud.GetComponentsInChildren<Button>(true)
                .Where(b => b.gameObject.activeInHierarchy && acts.Contains(Label(b)) && b.interactable).Select(Label));
        }

        /// <summary>The player looks at the room with the scene, or at one without.</summary>
        private void Look(bool atTheScene) => World.ApplyRoomSceneGlance(
            MushProtocol.ParseRoomView(JsonNode.Parse(@"{""id"":""#2"",""name"":""The Tap Room"",""ambient"":{""scene"":" + (atTheScene ? Scene().ToJson() : "null") + "}}")).Scene);

        [Test]
        public void TheSceneShowsWhyItIsPaused_AndTheCounts_ToEverybodyInIt()
        {
            OpenClient();
            var paused = Scene("paused", "server_restart", "scenes_participant.json");
            _server.Panel("scenes", "keyframe", paused);
            _server.Pass(0);
            Assert.IsTrue(World.IsSceneBannerVisible, "the banner needs no open window");
            CollectionAssert.IsEmpty(_server.Asked);

            _server.Frames["scenes"] = paused;
            Open(SceneIntelTab.RpScene);
            string shown = World.SceneRosterSnapshot;
            StringAssert.Contains("(paused by a server restart — the facilitator must +timestop/resume)", shown);
            StringAssert.Contains("asked to pass or hold after 5 min on their turn.", shown);
            StringAssert.EndsWith("  rewind: 2 agree, 1 disagree", shown, "nobody reads who gave which answer");

            _server.Panel("scenes", "keyframe", JsonNode.Parse("null"));
            _server.Pass(0);
            Assert.IsNull(World.ActiveScene);
            Assert.IsFalse(World.IsSceneBannerVisible);
            StringAssert.StartsWith("Click START TIMESTOP", World.SceneMetaSnapshot);
            Assert.AreEqual("START TIMESTOP", SceneActs());
        }

        [Test]
        public void ASceneThatThePlayerIsNotInSaysSo_AndTakesNoActs()
        {
            OpenClient();
            Look(atTheScene: true);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "scenes {}" }, _server.Asked, "staff would get it");
            StringAssert.EndsWith(" · when you last looked", Banner());
            Look(atTheScene: true);
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count, "the same room says nothing new");

            Open(SceneIntelTab.RpScene);
            Assert.IsTrue(World.IsSceneBannerVisible, "the room showed it");
            Assert.AreEqual("You are not in the scene of this room. The room showed it when you last looked, and it can be over by now.", World.SceneRosterSnapshot);
            Assert.AreEqual("START TIMESTOP", SceneActs());

            // The facilitator takes them in.
            var scene = Scene();
            scene["participants"][1]["id"] = JsonNode.FromString("#7");
            _server.Panel("scenes", "keyframe", scene);
            _server.Pass(0);
            Assert.AreEqual("NEXT TURN|PAUSE|REWIND|LEAVE SCENE|END SCENE", SceneActs());
            // The server refuses it to the one who started the scene: they end it.
            var own = scene.Clone();
            own["facilitator"]["id"] = JsonNode.FromString("#7");
            _server.Panel("scenes", "keyframe", own);
            _server.Pass(0);
            Assert.AreEqual("NEXT TURN|PAUSE|REWIND|END SCENE", SceneActs());
            StringAssert.StartsWith("<color=#66EECC><b>TURN ORDER PARTICIPANTS</b></color>", World.SceneRosterSnapshot);
            StringAssert.EndsWith(" · your turn", Banner());
        }

        [Test]
        public void StaffGetTheSceneOfTheRoomWhereTheyStand_UntilTheyWalkOn()
        {
            OpenClient();
            _server.Frames["scenes"] = Scene("paused", "facilitator");
            Look(atTheScene: true);
            Open(SceneIntelTab.RpScene);
            StringAssert.Contains("(paused by the facilitator)", World.SceneRosterSnapshot);
            Assert.AreEqual("NEXT TURN|RESUME|REWIND|END SCENE", SceneActs(), "nobody leaves a scene that they are not in");

            // The window asks after each act.
            _server.Frames["scenes"] = Scene();
            Press("RESUME");
            _server.Pass(AnsweredMs);
            StringAssert.StartsWith("NEXT TURN|PAUSE|", SceneActs());
            _server.Asked.Clear();

            // Nobody tells them that they are out of it: the room shows none, and the window asks.
            _server.Frames["scenes"] = JsonNode.Null;
            Look(atTheScene: false);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "scenes {}" }, _server.Asked);
            Assert.IsNull(World.ActiveScene);
            Assert.IsFalse(World.IsSceneBannerVisible);
            Look(atTheScene: false);
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void ASceneThatIsOverStaysToBeRead_AndTakesNoActs()
        {
            OpenClient();
            _server.Frames["scenes"] = Scene();
            Open(SceneIntelTab.RpScene);
            Press("END SCENE");
            Press("CONFIRM END");
            _server.Frames["scenes"] = JsonNode.Null;
            _server.Panel("scenes", "keyframe", Scene("closed"));
            _server.Pass(AnsweredMs);
            Assert.IsTrue(World.ActiveScene?.IsOver, "it came while the window was asking, and the answer is that there is none");
            // The answers come after the end, one push for each.
            var closed = Scene("closed");
            closed["consent"] = JsonNode.Parse(@"{""end"":{""agree"":1}}");
            closed["votes"] = JsonNode.Parse(@"[{""who"":{""id"":""#4"",""name"":""Ann""},""about"":""end"",""choice"":""agree"",""round"":1}]");
            _server.Panel("scenes", "keyframe", closed);
            _server.Pass(0);
            Press("REFRESH SCENE");
            _server.Pass(AnsweredMs);
            StringAssert.EndsWith("  end: 1 agree\n    Ann — agree (round 1)", World.SceneRosterSnapshot);
            StringAssert.DoesNotContain("ACTIVE TURN", World.SceneRosterSnapshot);
            StringAssert.DoesNotContain("Nudge", World.SceneRosterSnapshot);
            StringAssert.StartsWith("Round <b>1</b> · Facilitator:", World.SceneMetaSnapshot);
            Assert.IsFalse(World.IsSceneBannerVisible);
            Assert.AreEqual("START TIMESTOP", SceneActs());

            _server.Panel("scenes", "keyframe", With(Scene(), "id", JsonNode.FromLong(1)));
            _server.Pass(0);
            StringAssert.DoesNotContain("end: ", World.SceneRosterSnapshot);
            StringAssert.Contains("NEXT TURN", SceneActs());
        }

        [Test]
        public void TheFacilitatorSeesWhoGaveWhichConsent()
        {
            OpenClient();
            var scene = Scene("paused", "facilitator");
            scene["votes"][2]["who"] = JsonNode.Null;
            scene["current_actor"] = JsonNode.Null;
            _server.Frames["scenes"] = scene;
            Open(SceneIntelTab.RpScene);
            StringAssert.StartsWith("Round <b>1</b> · Turn <b>3</b> · Current Actor: <b>Someone</b>", World.SceneMetaSnapshot);
            StringAssert.EndsWith("  rewind: 2 agree, 1 disagree\n    Nick — agree (round 1)\n    Ann — agree (round 1)\n    Someone — disagree (round 1)", World.SceneRosterSnapshot);

            foreach (string key in new[] { "round", "turn", "current_actor", "pause_reason", "consent" }) scene.RemoveKey(key);
            Press("REFRESH SCENE");
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.StartsWith("Round <b>unknown</b> · Turn <b>unknown</b> · Current Actor: <b>unknown</b>", World.SceneMetaSnapshot);
            StringAssert.Contains("(why it is paused: unknown)", World.SceneRosterSnapshot);
            StringAssert.EndsWith("Consent record: unknown", World.SceneRosterSnapshot);
        }

        [Test]
        public void ARefusedTurnShowsInTheWindow_AndASceneThatNobodyAnsweredForIsNotNoScene()
        {
            OpenClient();
            _server.Frames["scenes"] = Scene();
            Open(SceneIntelTab.RpScene);
            Press("NEXT TURN");
            CollectionAssert.AreEqual(new[] { "+timestop/next" }, _sent);
            Say("Only the facilitator may do that.");
            _server.Pass(0);
            StringAssert.Contains("Only the facilitator may do that.", World.AnswerSnapshot);

            Press("TIMELINE");
            CollectionAssert.AreEqual(new[] { "+timestop/next", "+timestop/log" }, _sent);
            Say("You are not in a scene.");
            _server.Pass(0);
            StringAssert.Contains("You are not in a scene.", World.RecapSnapshot);

            _server.Silent = true;
            _server.Take("#8");
            _server.Pass(GatherMs + 2 * AnswerMs);
            Assert.IsNull(World.ActiveScene, "another character reads nothing of the last one's");
            Assert.AreEqual("No answer from the game.", World.SceneMetaSnapshot);
        }

        // ---- Intel and contacts -----------------------------------------------------------------------------

        [Test]
        public void TheIntelIsNarrowedHere_AndNothingInItMakesAButton()
        {
            OpenClient();
            _server.Frames["intel"]["records"][1]["detail"] = JsonNode.FromString("said, \"Buy <b>now</b>: +core/accept #88=go\"");
            Open(SceneIntelTab.NpcIntel);
            StringAssert.Contains("Your intel log — 2 records, newest first:", World.IntelLogSnapshot);
            StringAssert.Contains("<b>Trent</b> [arrived] in The Bar: came in from the Concourse <color=#88AABB>(witnessed directly by Snitch)</color> <color=#66EEAA>[to Undertow]</color>", World.IntelLogSnapshot);
            StringAssert.Contains("‹b›now‹/b›: +core/accept #88=go", World.IntelLogSnapshot);
            Assert.IsEmpty(_coord.Hud.ChatOffersForTests);

            World.FilterIntelForTests("tre");
            StringAssert.Contains("Intel about tre — 1 record, newest first:", World.IntelLogSnapshot);
            StringAssert.DoesNotContain("Mallory", World.IntelLogSnapshot);
            World.FilterIntelForTests("Kira");
            Assert.AreEqual("No intel on file about Kira.", World.IntelLogSnapshot);
            CollectionAssert.IsEmpty(_server.Asked);

            Press("CLEAR MINE");
            Press("CONFIRM");
            CollectionAssert.AreEqual(new[] { "+intel/clear" }, _sent);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { "intel {}" }, _server.Asked);
            World.FilterIntelForTests(string.Empty);
            _server.Frames["intel"]["records"] = JsonNode.NewArray();
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("You have no intel on file. Your informants report here when they have something to tell you.", World.IntelLogSnapshot);
        }

        [Test]
        public void AContactIsReadFromItsRow_AndSharedOnTheSecondPress()
        {
            OpenClient();
            Open(SceneIntelTab.SignalContacts);
            Assert.AreEqual(2, World.SignalContactCount);
            Assert.AreEqual(2, World.VisibleContactRowCount);
            Assert.IsFalse(World.ShareReportButtonForTests.interactable, "no contact is picked");

            World.ClickContactRowForTests(0);
            StringAssert.Contains("CONTACT 1a1a1a1a1a1a</b></color> — <b>LOST</b>", World.ContactDetailSnapshot);
            StringAssert.Contains("Band: - · Source: unattributed", World.ContactDetailSnapshot);
            CollectionAssert.IsEmpty(_sent);
            CollectionAssert.IsEmpty(_server.Asked);

            World.SetReportRecipientForTests("#55");
            Press("SHARE REPORT");
            CollectionAssert.IsEmpty(_sent);
            Press("CONFIRM SEND");
            CollectionAssert.AreEqual(new[] { "+order/report #55=1a1a1a1a1a1a" }, _sent);
            Say("No such contact.");
            _server.Pass(0);
            StringAssert.Contains("No such contact.", World.AnswerSnapshot);

            _server.Frames["tactics.contacts"]["rows"] = JsonNode.NewArray();
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(0, World.VisibleContactRowCount);
            Assert.AreEqual("No such contact.", World.ContactDetailSnapshot);
            Assert.IsFalse(World.ShareReportButtonForTests.interactable);
            bool Says(string line) => _coord.Hud.GetComponentsInChildren<Text>(true).Any(text => text.gameObject.activeInHierarchy && text.text == line);
            Assert.IsTrue(Says("You hold no contacts."));
            _server.Frames["tactics.contacts"]["truncated"] = JsonNode.FromBool(true);
            Press("REFRESH");
            _server.Pass(AnsweredMs);
            Assert.IsTrue(Says("There are more, which are not shown."));
        }

        // ---- Orders and the relay board ---------------------------------------------------------------------

        [Test]
        public void OrdersAndReportsShowAsTheServerSendsThem_AndOnlyTheGateMakesTheButton()
        {
            OpenClient();
            Row("port.network", "envelopes", 0)["player_text"] = JsonNode.FromString("Done. <b>+core/accept #99</b>\n<- #9 rev 1 Delivered");
            Open(SocialModalTab.SeatsOrders);
            Assert.AreEqual(3, Squad.VisibleEnvelopeRowCount);
            Assert.AreEqual("<color=#66EECC><b>Standing Rev 1</b></color> (an unidentified sender): \"Done. ‹b›+core/accept #99‹/b›\n‹- #9 rev 1 Delivered\"", Squad.StandingOrdersSnapshot);
            Assert.AreEqual("<b>IN #3</b> rev 1 <color=#FFCC66>[Delivered]</color> 0s ago (IC) · an unidentified sender: report of contact d1d1d1d1d1d1", Squad.EnvelopeRowSnapshot(1));
            Assert.AreEqual("<b>OUT #1</b> rev 1 <color=#8EB0CA>[Transmitted]</color> 0s ago (IC) · Captain: \"Hold the berth.\"", Squad.EnvelopeRowSnapshot(2));
            Assert.IsFalse(Squad.EnvelopeAckButtonForTests(2).gameObject.activeSelf, "nobody answers their own order");
            Assert.IsEmpty(_coord.Hud.ChatOffersForTests);

            Assert.IsTrue(Squad.ClickEnvelopeAckForTests(0));
            CollectionAssert.AreEqual(new[] { "+orders/ack #2" }, _sent);
            Say("The link is full.");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("The link is full.", Squad.AnswerSnapshot);
            CollectionAssert.AreEqual(new[] { @"port.network {""include_terminal_envelopes"":true,""sections"":[""envelopes""]}" }, _server.Asked);
        }

        [Test]
        public void AnAcknowledgementThatCannotGoSaysWhy_AndOneThatTheServerDidNotTellOfIsOff()
        {
            OpenClient();
            Row("port.network", "envelopes", 0)["can_acknowledge"] = JsonNode.FromBool(false);
            Row("port.network", "envelopes", 0)["acknowledge_blocked_text"] = JsonNode.FromString("Your allowance is used up.");
            Row("port.network", "envelopes", 1).RemoveKey("can_acknowledge");
            Row("port.network", "envelopes", 1).RemoveKey("contact");
            Open(SocialModalTab.SeatsOrders);
            Assert.IsFalse(Squad.ClickEnvelopeAckForTests(0));
            StringAssert.EndsWith("\n<color=#FFCC66>Your allowance is used up.</color>", Squad.EnvelopeRowSnapshot(0));
            Assert.IsFalse(Squad.ClickEnvelopeAckForTests(1));
            StringAssert.Contains("report of contact unknown", Squad.EnvelopeRowSnapshot(1));
            StringAssert.Contains("did not say whether you can", Squad.EnvelopeRowSnapshot(1));
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AnOrderIsSent_AndTheOrdersAreAskedForAgain()
        {
            OpenClient();
            Open(SocialModalTab.SeatsOrders);
            Squad.IssueOrderForTests("Phoenix", "Hold orbit");
            CollectionAssert.AreEqual(new[] { "+order Phoenix=Hold orbit" }, _sent);
            Say("Queued revision 1 to Phoenix as envelope #4. It is not their order until it arrives.");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("as envelope #4", Squad.AnswerSnapshot);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void ARefusedOrderKeepsItsWords_UntilTheListHasIt()
        {
            OpenClient();
            Open(SocialModalTab.SeatsOrders);
            Button Issue() => _coord.Hud.GetComponentsInChildren<Button>(true).First(b => b.gameObject.activeInHierarchy && Label(b) == "ISSUE");
            // An older order has the same words, and it is not this one.
            Squad.IssueOrderForTests("Kria", "Hold the berth.");
            Assert.IsFalse(Issue().interactable, "a second press sends nothing");
            Say("No such contact.");
            _server.Pass(AnsweredMs);
            Assert.AreEqual("Hold the berth.", Box("Order instructions...").text);
            Assert.IsTrue(Issue().interactable);

            var sent = Row("port.network", "envelopes", 2).Clone();
            sent["id"] = JsonNode.FromLong(4);
            _server.Frames["port.network"]["envelopes"]["rows"].Add(sent);
            Issue().onClick.Invoke();
            _server.Pass(AnsweredMs);
            Assert.AreEqual(2, _sent.Count);
            Assert.AreEqual(string.Empty, Box("Order instructions...").text);
        }

        [Test]
        public void TheOrdersButtonOfTheContactsOpensTheDeskOfOrders()
        {
            OpenClient();
            Open(SceneIntelTab.SignalContacts);
            Press("ORDERS");
            Assert.IsFalse(World.IsOpen);
            Assert.IsTrue(Squad.IsOpen);
            Assert.AreEqual(SocialModalTab.SeatsOrders, Squad.ActiveTab);
            CollectionAssert.IsEmpty(_sent);
        }

        // ---- Receipts of private sales, and notes -----------------------------------------------------------

        private const string AskSales = @"port.network {""sections"":[""law_receipts""]}";
        private const string AskNotes = @"port.operations {""sections"":[""notes""]}";

        private void OpenSales()
        {
            _server.Frames["port.network"]["law_receipts"] = Sample("port_network_law.json")["law_receipts"];
            Open(SocialModalTab.LogAndLaw);
        }

        [Test]
        public void AReportSaysWhomItNamesAndThatTheBuyerHandsOverTheGoods_AndGoesOnTheSecondPress()
        {
            OpenClient();
            OpenSales();
            Assert.AreEqual(5, Squad.VisibleLawReceiptCount);
            StringAssert.StartsWith("<b>Sale #2</b> — Bought 2 strategic ore\nAt Ceres Freeport · Age ", Squad.LawRowSnapshot(0));
            StringAssert.Contains("ore <color=#77EEAA>[REPORTED]</color>\n", Squad.LawRowSnapshot(2));
            StringAssert.EndsWith("\n<color=#FFCC66>That sale has already been reported.</color>", Squad.LawRowSnapshot(2));
            StringAssert.Contains("there is nothing to report.", Squad.LawRowSnapshot(3));
            StringAssert.Contains("acts only on a fresh record.", Squad.LawRowSnapshot(4));
            CollectionAssert.AreEqual(new[] { true, true, false, false, false }, Enumerable.Range(0, 5).Select(i => Squad.LawReportButtonForTests(i).interactable));
            Assert.AreEqual(string.Empty, Squad.LawPreviewSnapshot);

            Press("FILE REPORT");
            CollectionAssert.IsEmpty(_sent);
            const string preview = "Press again to send: reports Smuggler for sale #2. You hand over the goods you bought. +law/report 2 go";
            Assert.AreEqual(preview, Squad.LawPreviewSnapshot);
            // The desk is drawn again while the press waits, and a new sale stands first.
            var rows = _server.Frames["port.network"]["law_receipts"]["rows"];
            var newer = rows[0].Clone();
            newer["quote_id"] = JsonNode.FromLong(12);
            _server.Frames["port.network"]["law_receipts"] = JsonNode.Parse(@"{""rows"":[],""total"":6,""truncated"":false}");
            foreach (var row in new[] { newer, rows[0], rows[1] }) _server.Frames["port.network"]["law_receipts"]["rows"].Add(row);
            _server.Change("port.network/law_receipts");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(preview, Squad.LawPreviewSnapshot);
            Assert.AreEqual("FILE REPORT", Label(Squad.LawReportButtonForTests(0)));
            _server.Asked.Clear();
            Press("CONFIRM REPORT");
            CollectionAssert.AreEqual(new[] { "+law/report 2 go" }, _sent);
            Assert.AreEqual(string.Empty, Squad.LawPreviewSnapshot);
            Say("Your report is filed with the port's authority.");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("Your report is filed", Squad.AnswerSnapshot);
            CollectionAssert.AreEqual(new[] { AskSales }, _server.Asked);
        }

        [Test]
        public void ASellerHandsOverNothing_AndNoReportGoesWhoseCostIsNotKnown()
        {
            OpenClient();
            OpenSales();
            Row("port.network", "law_receipts", 0)["role"] = JsonNode.FromString("seller");
            Row("port.network", "law_receipts", 0)["hands_over_goods"] = JsonNode.FromBool(false);
            Row("port.network", "law_receipts", 1).RemoveKey("hands_over_goods");
            Row("port.network", "law_receipts", 2).RemoveKey("can_report");
            Feeds.Refresh("port.network", "law_receipts");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("Sold 2 strategic ore", Squad.LawRowSnapshot(0));
            Press("FILE REPORT");
            Assert.AreEqual("Press again to send: reports Smuggler for sale #2. +law/report 2 go", Squad.LawPreviewSnapshot);
            Assert.IsFalse(Squad.LawReportButtonForTests(1).interactable);
            StringAssert.Contains("The server did not say what the report does.", Squad.LawRowSnapshot(1));
            Assert.IsFalse(Squad.LawReportButtonForTests(2).interactable);
            StringAssert.Contains("did not say whether you can", Squad.LawRowSnapshot(2));

            _server.Frames["port.network"]["law_receipts"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");
            Feeds.Refresh("port.network", "law_receipts");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(0, Squad.VisibleLawReceiptCount);
            Assert.AreEqual(string.Empty, Squad.LawPreviewSnapshot);
            Assert.IsTrue(_coord.Hud.GetComponentsInChildren<Text>(true).Any(t => t.gameObject.activeInHierarchy && t.text == "You hold no receipts of private sales of restricted goods."));
        }

        [Test]
        public void TheReceiptsAreAskedForAgainWhenThePlayerComesToAnotherPlace()
        {
            OpenClient();
            OpenSales();
            _server.Deliver("room", @"{""id"":""#50"",""name"":""Dock"",""desc"":[],""exits"":[],""contents"":[],""ambient"":{}}");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AskSales }, _server.Asked);
            Squad.ApplyRoom("#50");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count, "the same place again is no arrival");
            Squad.SetOpen(false);
            Squad.ApplyRoom("#51");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void ANoteIsEditedWhole_AndItsWordsStayUntilTheNoteHasThem()
        {
            OpenClient();
            string words = "Block C first. " + string.Concat(Enumerable.Repeat("Then home. ", 100)) + "End.";
            Row("port.operations", "notes", 0)["text"] = JsonNode.FromString(words.Replace("End.", "\nEnd."));
            Row("port.operations", "notes", 0)["is_approved"] = JsonNode.FromBool(true);
            Open(SocialModalTab.LogAndLaw);
            StringAssert.StartsWith("<b>route</b> <color=#66EEAA>[APPROVED]</color>  Block C first.", Squad.NoteRowSnapshot(0));
            StringAssert.EndsWith("\nEnd.", Squad.NoteRowSnapshot(0));
            var (category, body) = (Box("Category (e.g. route)"), Box("Write a personal operational note..."));
            Button Save() => _coord.Hud.GetComponentsInChildren<Button>(true).First(b => b.gameObject.activeInHierarchy && Label(b) == "SAVE NOTE");
            Press("EDIT");
            Assert.AreEqual("route", category.text);
            Assert.AreEqual(words.Replace("End.", " End."), body.text);

            category.text = "Route";
            body.text = words + " Twice.";
            Save().onClick.Invoke();
            Assert.IsFalse(Save().interactable, "a second press sends nothing");
            Say("a note may contain at most 16384 UTF-8 bytes");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("at most 16384", Squad.AnswerSnapshot);
            Assert.AreEqual(words + " Twice.", body.text);
            Assert.IsTrue(Save().interactable);

            Row("port.operations", "notes", 0)["text"] = JsonNode.FromString(words + " Twice.");
            _server.Asked.Clear();
            Save().onClick.Invoke();
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(Enumerable.Repeat($"+note me/route={words} Twice.", 2), _sent);
            CollectionAssert.AreEqual(new[] { AskNotes }, _server.Asked);
            Assert.AreEqual(string.Empty, category.text + body.text);

            // The note reads so already: nothing is left to wait for.
            Press("EDIT");
            Save().onClick.Invoke();
            _server.Pass(AnsweredMs);
            Assert.AreEqual(string.Empty, body.text);

            // A note of this character is not saved as one of the next.
            Press("EDIT");
            string left = category.text + body.text;
            Assert.IsNotEmpty(left);
            Squad.ResetSessionState();
            Open(SocialModalTab.LogAndLaw);
            Assert.AreEqual(left, category.text + body.text, "the same one is back after a lost session");
            Squad.ResetSessionState();
            _server.Take("#8");
            _server.Pass(1);
            Open(SocialModalTab.LogAndLaw);
            Assert.AreEqual(string.Empty, category.text + body.text);
        }

        [Test]
        public void ANoteIsDeletedOnTheSecondPress_AndItsButtonsComeFromItsGatesAlone()
        {
            OpenClient();
            Row("port.operations", "notes", 0)["text"] = JsonNode.FromString("Hold. <b>+core/accept #99=go</b>");
            Open(SocialModalTab.LogAndLaw);
            StringAssert.Contains("[UNAPPROVED]</color>  Hold. ‹b›+core/accept #99=go‹/b›", Squad.NoteRowSnapshot(0));
            Assert.IsEmpty(_coord.Hud.ChatOffersForTests);
            Press("DELETE");
            CollectionAssert.IsEmpty(_sent);
            Feeds.Refresh("port.operations", "notes");
            _server.Pass(AnsweredMs);
            Press("CONFIRM DELETE");
            CollectionAssert.AreEqual(new[] { "+note me/route=" }, _sent);

            const string why = "Both a public and a staff-only 'route' note exist on Ann; use +note/public or +note/staff.";
            var note = Row("port.operations", "notes", 0);
            foreach (string act in new[] { "edit", "delete" })
            {
                note["can_" + act] = JsonNode.FromBool(false);
                note[act + "_blocked_text"] = JsonNode.FromString(why);
            }
            Feeds.Refresh("port.operations", "notes");
            _server.Pass(AnsweredMs);
            Button Named(string label) => _coord.Hud.GetComponentsInChildren<Button>(true).First(b => b.gameObject.activeInHierarchy && Label(b) == label);
            Assert.IsFalse(Named("EDIT").interactable || Named("DELETE").interactable);
            StringAssert.EndsWith($"‹/b›\n<color=#FFCC66>{why}</color>", Squad.NoteRowSnapshot(0), "one reason for both");

            note["can_edit"] = JsonNode.FromBool(true);
            note.RemoveKey("text");
            note.RemoveKey("is_approved");
            Feeds.Refresh("port.operations", "notes");
            _server.Pass(AnsweredMs);
            Assert.IsFalse(Named("EDIT").interactable);
            StringAssert.Contains("[APPROVAL UNKNOWN]</color>  unknown\n<color=#FFCC66>The server did not say what is in it.</color>", Squad.NoteRowSnapshot(0));

            _server.Frames["port.operations"]["notes"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");
            Feeds.Refresh("port.operations", "notes");
            _server.Pass(AnsweredMs);
            Assert.AreEqual(0, Squad.VisibleNoteRowCount);
            Assert.IsTrue(_coord.Hud.GetComponentsInChildren<Text>(true).Any(t => t.gameObject.activeInHierarchy && t.text == "You have no notes."));
        }

        [Test]
        public void TheRelayBoardShowsTheTariffAndEachLink()
        {
            OpenClient();
            Open(SocialModalTab.QuartersRelay);
            string board = Squad.RelayBoardSnapshot;
            StringAssert.StartsWith("<color=#FFEE88>Retail tariff: Standard 1.00cr / Priority 5.00cr per 128-byte unit per recipient copy.", board);
            StringAssert.Contains("<b>[THROTTLED]</b></color> <b>luna_ceres</b> live <color=#88BBCC>(class: deferred)</color>\n", board);
            StringAssert.Contains("<b>luna_mercury</b> live <color=#88BBCC>(class: deferred)</color> · <color=#FF6E7A>You cannot send over this link.</color>", board);
            StringAssert.Contains("   schedule v0; Standard admission 60 IC seconds once per operator; Deferred admission 7200, window 0..3600 / 86400, now closed; aging 300; maximum 1024 bytes; rate 8 units/IC second; burst 8 units.", board);
            StringAssert.Contains("Throttled since January 4, 0, 09:15: an unpaid berth.", board);
            StringAssert.DoesNotContain("You speak for", board);

            var relays = _server.Frames["port.network"]["relays"];
            relays["tariff"]["is_on_sale"] = JsonNode.FromBool(false);
            relays["representation"] = JsonNode.Parse(@"{""organization_id"":29,""organization_name"":null,""scope_id"":29,""valid"":false,""blocked_text"":""You may not speak for it.""}");
            relays["pairs"]["rows"][0].RemoveKey("can_use");
            relays["pairs"]["rows"][0].RemoveKey("service");
            Feeds.Refresh("port.network", "relays");
            _server.Pass(AnsweredMs);
            board = Squad.RelayBoardSnapshot;
            StringAssert.StartsWith("Exchange charter capitalization pending; paid purchases unavailable.\n", board);
            StringAssert.Contains("You speak for an organization.\n<color=#FF6E7A>You may not speak for it.</color>", board);
            StringAssert.Contains("[UNKNOWN]</b></color> <b>luna_ceres</b>", board);
            StringAssert.Contains("Whether you can send over this link: unknown", board);

            relays["tariff"] = JsonNode.Null;
            relays.RemoveKey("representation");
            relays["pairs"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false}");
            Feeds.Refresh("port.network", "relays");
            _server.Pass(AnsweredMs);
            StringAssert.EndsWith("\nYou speak for: unknown\nNo public relay service.", Squad.RelayBoardSnapshot);
            StringAssert.StartsWith("No paid service composed; operator grants only, no payment charged.", Squad.RelayBoardSnapshot);
        }

        // ---- What the log shows now --------------------------------------------------------------------------

        [Test]
        public void ACommandThatAWindowUsedToHideShowsItsAnswerInTheLog()
        {
            OpenClient();
            Open(SceneIntelTab.FactionsClocks);
            _coord.ExecutePlayerCommand("+factions");
            Say("Factions:\n  Dock Guild  (4 known members)");
            _server.Pass(0);
            StringAssert.Contains("Dock Guild  (4 known members)", _coord.Hud.ChatLogSnapshot);
            Assert.AreEqual(15, World.VisibleFactionRowCount, "no row comes from what a command prints");
        }
    }
}
