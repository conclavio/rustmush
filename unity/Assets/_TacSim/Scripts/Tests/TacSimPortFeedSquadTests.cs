using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The parties, the billets, the fields and the rigs on their feeds (doc 53c unit CL.38a), in a whole client that talks
    /// to the recorded server. The twins are `TacsimSquadDesks.test.ts` and the terminal's `squad_desk/unit_tests.rs`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private string Parties => Squad.PartyRowsForTests.Shown;
        private string Billets => Squad.BilletRowsForTests.Shown;
        private string Fields => World.FieldRowsForTests.Shown;
        private string Rigs => World.RigRowsForTests.Shown;

        /// <summary>Takes sections from another sample of `port.operations`.</summary>
        private void Holds(string file, params string[] sections)
        {
            var other = Sample(file);
            foreach (string section in sections.Concat(new[] { "now_ic", "now_utc" })) _server.Frames["port.operations"][section] = other[section];
        }

        private static void Set(JsonNode row, string key, string json) => row[key] = JsonNode.Parse(json);

        private void Answered()
        {
            _server.Pass(AnsweredMs);
            _server.Asked.Clear();
        }

        // ---- Parties ----------------------------------------------------------------------------------------

        [Test]
        public void ThePartiesShowTheirPeople_AndWhyAButtonIsOff()
        {
            OpenClient();
            Open(SocialModalTab.PartySquad);
            StringAssert.Contains("INVITE #2</b></color> <b>Long Haul</b> · from Eve, runs out in 7d", Parties);
            StringAssert.Contains("ACCEPT: That party is full (8 members).", Parties);
            StringAssert.Contains("#0 Wrecking Crew</b>  <color=#66EEAA>[FORMING]</color> · Lead: <b>Ann</b>", Parties);
            StringAssert.Contains("Bob <color=#66EECC>[face]</color>", Parties);
            StringAssert.Contains("Invited:</color> Cid, runs out in 7d", Parties);
            StringAssert.Contains("[LOCKED TO A JOB]</color> · Lead: <b>Dee</b>", Parties);
            StringAssert.Contains("DISBAND, INVITE, SET ROLE: You do not lead that party.", Parties);
            CollectionAssert.AreEqual(new[] { true, false }, Squad.PartyRowsForTests.Buttons("ACCEPT").Select(b => b.interactable));
            Press("ACCEPT");
            CollectionAssert.AreEqual(new[] { "+party/accept 2" }, _sent);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"party {""sections"":[""parties"",""invitations""]}" }, _server.Asked);
        }

        [Test]
        public void ALeaveAndARemovalTakeASecondPress_AndGoOutOnce()
        {
            OpenClient();
            Open(SocialModalTab.PartySquad);
            Press("LEAVE");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: leaves the party. +party/leave 0", Parties);
            Press("CONFIRM LEAVE");
            CollectionAssert.AreEqual(new[] { "+party/leave 0" }, _sent);
            Assert.IsFalse(Squad.PartyRowsForTests.Buttons("SENT").Single().interactable);
            Squad.PartyRowsForTests.Buttons("DISBAND")[0].onClick.Invoke();
            StringAssert.DoesNotContain("Press again", Parties, "one at a time");
            Answered();
            CollectionAssert.IsEmpty(Squad.PartyRowsForTests.Buttons("SENT"));

            _sent.Clear();
            Squad.PartyRowsForTests.Buttons("REMOVE").First(b => b.interactable).onClick.Invoke();
            StringAssert.Contains("Press again to send: removes Bob from the party. +party/kick 0 #3", Parties);
            Press("CONFIRM REMOVE");
            Answered();
            Press("UNINVITE");
            CollectionAssert.AreEqual(new[] { "+party/kick 0 #3", "+party/uninvite 0 #4" }, _sent);
        }

        [Test]
        public void TheBoxesActOnTheChosenParty_AndKeepWhatWasRefused()
        {
            OpenClient();
            var second = Row("party", "parties", 1);
            foreach (string gate in new[] { "can_invite", "can_set_role" }) Set(second, gate, "true");
            Open(SocialModalTab.PartySquad);
            Press("SELECT");
            Assert.AreEqual(1, Squad.PartyRowsForTests.Buttons("TARGET").Count);
            Squad.SetPartyInputsForTests("Gil", "Dee", "lead", "Night Shift");
            Squad.PartyInviteButtonForTests.onClick.Invoke();
            Squad.PartyInviteButtonForTests.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+party/invite 1 Gil" }, _sent);
            Say("No such person.");
            Answered();
            Assert.AreEqual("Night Shift|Gil|Dee|lead", Squad.PartyInputsForTests);

            Set(second, "invited", @"[{""id"":""#9"",""name"":""gil"",""expires_utc"":605800}]");
            Set(second["members"][0], "role", @"""lead""");
            Squad.PartyInviteButtonForTests.onClick.Invoke();
            Squad.PartyRoleButtonForTests.onClick.Invoke();
            Squad.PartyCreateButtonForTests.onClick.Invoke();
            Answered();
            // There was a party of that name before.
            Assert.AreEqual("Night Shift|||", Squad.PartyInputsForTests);
            CollectionAssert.AreEqual(new[] { "+party/invite 1 Gil", "+party/invite 1 Gil", "+party/role 1 Dee=lead", "+party/create Night Shift" }, _sent);
        }

        [Test]
        public void AnInvitationThatRunsOutIsAskedForOnce_AndNoPartyIsMadeWhenTheServerSaysNo()
        {
            OpenClient();
            Set(_server.Frames["party"], "can_create", "false");
            Set(_server.Frames["party"], "create_blocked_text", @"""You already lead 5 parties.""");
            Set(Row("party", "invitations", 0), "expires_utc", "1010");
            Open(SocialModalTab.PartySquad);
            Assert.IsFalse(Squad.PartyCreateButtonForTests.interactable);
            StringAssert.Contains("Form Party: You already lead 5 parties.", Parties);
            Squad.Update();
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked);
            Time.unscaledTime += 12f;
            for (int i = 0; i < 3; i++)
            {
                Squad.Update();
                _server.Pass(AnsweredMs);
            }
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void WhatSomebodyWroteMakesNoButton_AndWhatIsNotThereIsUnknown()
        {
            OpenClient();
            const string forged = "+core/accept #99=go";
            Set(Row("party", "parties", 0), "name", $@"""{forged}""");
            Set(Row("party", "parties", 0)["members"][1], "role", $@"""{forged}""");
            Open(SocialModalTab.PartySquad);
            Assert.AreEqual(3, Parties.Split(new[] { forged }, StringSplitOptions.None).Length);
            Assert.AreEqual(0, _coord.Hud.ActiveChatOfferCount);

            _server.Frames["party"]["invitations"] = JsonNode.NewObject();
            _server.Frames["party"]["parties"] = JsonNode.Parse(@"{""rows"":[{""members"":[{}]}]}");
            _server.Frames["party"].RemoveKey("can_create");
            Press("REFRESH");
            Answered();
            StringAssert.Contains("Invitations: What is in this list is unknown.", Parties);
            StringAssert.Contains("#unknown unknown</b>  <color=#66EEAA>[UNKNOWN]</color> · Lead: <b>unknown</b>\nPending invites: unknown", Parties);
            StringAssert.Contains("LEAVE, DISBAND, INVITE, SET ROLE: The server did not say whether you can.", Parties);
            Assert.IsFalse(Squad.PartyCreateButtonForTests.interactable);
            // A gate that is open does not make up for a party without its number.
            _server.Frames["party"]["parties"] = JsonNode.Parse(@"{""rows"":[{""can_leave"":true,""members"":[],""invited"":[]}]}");
            Press("REFRESH");
            Answered();
            StringAssert.Contains("LEAVE: The server did not say which one it is.", Parties);
            _sent.Clear();
            foreach (var button in Squad.PartyRowsForTests.Buttons("LEAVE")) button.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
        }

        // ---- The void ---------------------------------------------------------------------------------------

        private void Offer()
        {
            Holds("port_operations_field.json", "active_fields");
            _server.Change("port.operations/active_fields");
            _server.Pass(AnsweredMs);
        }

        [Test]
        public void AVoidOfferStaysOpenThroughEveryTab_UntilTheNextCommand()
        {
            OpenClient();
            _server.Change("port.operations/license");
            _server.Pass(AnsweredMs);
            CollectionAssert.IsEmpty(_server.Asked, "nobody asks before a hint names it");
            Offer();
            Assert.IsTrue(World.HoldsVoidOffer);
            foreach (SocialModalTab tab in Enum.GetValues(typeof(SocialModalTab))) Squad.SetOpen(true, tab);
            Squad.SetOpen(false);
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Sailing);
            CloseTrade();
            World.ToggleOpen();
            Assert.AreEqual(SceneIntelTab.FieldRigs, World.ActiveTab, "the window opens on the offer");
            foreach (SceneIntelTab tab in Enum.GetValues(typeof(SceneIntelTab))) World.SelectTab(tab);
            World.SelectTab(SceneIntelTab.FieldRigs);
            _server.Pass(AnsweredMs);
            _coord.DispatchCommandForTests("+ship/captives");
            CollectionAssert.IsEmpty(_sent, "the list of captives is still text, and its query waits");
            Assert.IsTrue(World.HoldsVoidOffer);
            StringAssert.Contains("A void cancels 1 change of standing. Yours:</color>\nField #1 on Occator Rim, party B: Skulk Syndicate -4\nYour next command ends this offer, whatever it is.", Fields);

            _server.Frames["port.operations"]["active_fields"] = Sample("port_operations.json")["active_fields"];
            Press("VOID FRIENDLY FIRE");
            CollectionAssert.AreEqual(new[] { "+field/void" }, _sent);
            Assert.IsFalse(World.HoldsVoidOffer);
            CollectionAssert.IsEmpty(World.FieldRowsForTests.Buttons("VOID FRIENDLY FIRE"));
            _coord.DispatchCommandForTests("+ship/captives");
            CollectionAssert.AreEqual(new[] { "+field/void", "+ship/captives" }, _sent, "nothing waits any more");
        }

        [Test]
        public void AVoidOfferRunsOutByTheClockOfTheGame_AndIsAskedForOnce()
        {
            OpenClient();
            Offer();
            _server.Asked.Clear();
            World.Update();
            Assert.IsTrue(World.HoldsVoidOffer);
            // 600 IC seconds are 25 real ones.
            Time.unscaledTime += 26f;
            Assert.IsFalse(World.HoldsVoidOffer);
            _server.Frames["port.operations"]["active_fields"] = Sample("port_operations.json")["active_fields"];
            for (int i = 0; i < 3; i++)
            {
                World.Update();
                _server.Pass(AnsweredMs);
            }
            Assert.AreEqual(1, _server.Asked.Count);

            Offer();
            _server.Client.SendLine("HEADING 90");
            Assert.IsFalse(World.HoldsVoidOffer, "an order from the picture is a command too");
            Offer();
            _server.Take("#8");
            _server.Pass(0);
            Assert.IsFalse(World.HoldsVoidOffer, "it is not another character's");
        }

        // ---- Fields -----------------------------------------------------------------------------------------

        [Test]
        public void TheLeaderMarksTheOthersFromTheirGates_AndOpensNoFieldFromInsideOne()
        {
            OpenClient();
            Holds("port_operations_field.json", "active_fields");
            Set(_server.Frames["port.operations"]["active_fields"], "void_offer", "null");
            Open(SceneIntelTab.FieldRigs);
            StringAssert.Contains("Field #1 is open on Occator Rim</b></color>\nYour party is <b>A</b>; 2 parties are on the ground.\nSalt Moth (you are aboard)", Fields);
            StringAssert.Contains("Party B: <color=#FF6E7A><b>hostile</b></color>", Fields);
            StringAssert.Contains("Open fields: Occator Rim (field #1)", Fields);
            Assert.IsFalse(World.FieldMarkHostileButtonForTests.interactable);
            Assert.IsFalse(World.FieldOpenFireButtonForTests.interactable);
            Press("FRIENDLY");
            CollectionAssert.AreEqual(new[] { "+field/mark occator_port#1/B=friendly" }, _sent);

            var other = Row("port.operations", "active_fields", 0)["parties"][1];
            Set(other, "can_mark", "false");
            Set(other, "mark_blocked_text", @"""+field/mark reaches the field on Ahuna Flank.""");
            Set(other, "mark", "null");
            Answered();
            StringAssert.Contains("Party B: <color=#8EB0CA><b>no mark</b></color>", Fields);
            StringAssert.Contains("HOSTILE, FRIENDLY, CLEAR MARK: +field/mark reaches the field on Ahuna Flank.", Fields);
            Set(Row("port.operations", "active_fields", 0), "parties", "null");
            _server.Change("port.operations/active_fields");
            Answered();
            StringAssert.Contains("The leader of your party marks the others.", Fields);
        }

        [Test]
        public void AFieldWithoutItsSiteOrItsNumberMarksNobody([Values("site", "ordinal")] string key)
        {
            OpenClient();
            Holds("port_operations_field.json", "active_fields");
            Row("port.operations", "active_fields", 0).RemoveKey(key);
            Open(SceneIntelTab.FieldRigs);
            StringAssert.Contains("HOSTILE, FRIENDLY, CLEAR MARK: The server did not say which one it is.", Fields);
        }

        [Test]
        public void AnOldOrARefusedListOfTheFieldsMarksNobody([Values] bool isRefused)
        {
            const string old = "HOSTILE, FRIENDLY, CLEAR MARK: This list may be out of date, and the letters go with the field.";
            OpenClient();
            Holds("port_operations_field.json", "active_fields");
            var list = _server.Frames["port.operations"]["active_fields"];
            Set(list, "void_offer", "null");
            var field = list["rows"];
            Open(SceneIntelTab.FieldRigs);
            StringAssert.DoesNotContain(old, Fields);

            // The field settled, and the next answer has not come, or the server refused it.
            void Changed(JsonNode rows)
            {
                list["rows"] = rows;
                _server.Refusal = isRefused ? "You're doing that too fast." : null;
                _server.Change("port.operations/active_fields");
                if (isRefused) Answered();
            }
            void Heard()
            {
                _server.Refusal = null;
                _server.Change("port.operations/active_fields");
                Answered();
            }
            Changed(JsonNode.NewArray());
            StringAssert.Contains(old, Fields);
            Press("FRIENDLY");
            Heard();
            StringAssert.Contains("No field holds a party of yours.", Fields);

            // The next field opens, and the old list still says that there is none.
            Press("E");
            World.FieldMarkHostileButtonForTests.onClick.Invoke();
            Changed(field);
            Assert.IsFalse(World.FieldMarkHostileButtonForTests.interactable);
            Assert.IsFalse(World.FieldOpenFireButtonForTests.interactable);
            World.FieldMarkHostileButtonForTests.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Heard();
            Press("FRIENDLY");
            CollectionAssert.AreEqual(new[] { "+field/mark occator_port#1/B=friendly" }, _sent);
        }

        [Test]
        public void AContactIsMarkedByItsBearingOnOpenGround()
        {
            OpenClient();
            Open(SceneIntelTab.FieldRigs);
            Press("E");
            World.FieldMarkHostileButtonForTests.onClick.Invoke();
            World.FieldMarkHostileButtonForTests.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+field/mark bearing e=hostile" }, _sent);
        }

        [Test]
        public void AContactIsFiredOnOutsideAFieldAlone_AndEachBearingAsksAgain()
        {
            OpenClient();
            Open(SceneIntelTab.FieldRigs);
            StringAssert.Contains("No field holds a party of yours.", Fields);
            World.FieldOpenFireButtonForTests.onClick.Invoke();
            Press("E");
            World.FieldOpenFireButtonForTests.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual("CONFIRM FIRE E", Label(World.FieldOpenFireButtonForTests));
            World.FieldOpenFireButtonForTests.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+field/fire e" }, _sent);
            Answered();
            foreach (string unknown in new[] { "{}", @"{""rows"":[],""record_unreadable"":true}" })
            {
                Set(_server.Frames["port.operations"], "active_fields", unknown);
                _server.Change("port.operations/active_fields");
                Answered();
                Assert.IsFalse(World.FieldOpenFireButtonForTests.interactable, unknown);
                StringAssert.DoesNotContain("No field holds", Fields);
            }
            StringAssert.Contains("A record cannot be read, so there can be more.", Fields);
        }

        // ---- Rigs -------------------------------------------------------------------------------------------

        private JsonNode Rig => Row("port.operations", "rigs", 0);

        private string RigAfter(string key, string json)
        {
            var was = Rig[key];
            if (json == null) Rig.RemoveKey(key);
            else Set(Rig, key, json);
            _server.Change("port.operations/rigs");
            Answered();
            Rig[key] = was;
            return Rigs;
        }

        [Test]
        public void ARigShowsWhatTvPrints_AndGuessesNoLease()
        {
            OpenClient();
            Open(SceneIntelTab.FieldRigs);
            StringAssert.Contains("The bay of the Salt Moth: 1 OWP-TV-01, yours; 2 empty.", Rigs);
            StringAssert.Contains("<b>Rig 1: OWP-TV-01</b>, of the Salt Moth <color=#66EEAA>[100% charge]</color> · <color=#66EEAA>leased for 167d more (IC)</color>\non the ground at the stern ramp on Ahuna Flank · hopper 0 of 12 t · posture: return", Rigs);
            StringAssert.Contains("BOARD CAB: Unit must be in the selected carrier's actual vehicle bay.", Rigs);
            foreach (var (key, json, says) in new[]
            {
                ("standing", @"""title""", "yours by title, no lease"),
                ("lease_ended", "true", "its lease has ended: hand it back"),
                ("status", @"""forfeit""", "its deposit is forfeit: hand it back"),
                ("past_term", "true", "past its term: you owe 0.00cr at your next lease or return"),
                ("past_term", null, "lease: unknown"),
                ("remaining_term_ic_secs", null, "lease: unknown"),
                ("charge_pct", null, "[unknown% charge]"),
                ("hopper_kg", null, "hopper unknown"),
                ("is_reached_by_tv", "false", "POST: RETURN, POST: GUARD, POST: HOLD: The command +tv/1 does not reach this rig now, only the rig that you fly or those of the ship that you command."),
                ("is_reached_by_tv", null, "CLEAR PLAN: The server did not say whether you can."),
            }) StringAssert.Contains(says, RigAfter(key, json), $"{key} {json}");
            _server.Change("port.operations/rigs");
            Answered();
            _sent.Clear();
            Press("POST: GUARD");
            Press("MUTE SOUNDINGS");
            CollectionAssert.AreEqual(new[] { "+tv/1 posture guard", "+tv/quiet on" }, _sent);
        }

        [Test]
        public void APlanIsClearedUnlessTheNumberIsAnotherRigs()
        {
            const string taken = "CLEAR PLAN: Another rig has its number (1) now.";
            string reached = @"""is_reached_by_tv"":false";
            string List(string other, string bay) => $@"{{""rows"":[{{""tv_id"":""#1"",""slot"":1,{reached}}}{other}],""bay"":{bay}}}";
            string Bay(string holder, string tv) => $@"{{""slots"":[{{""slot"":1,""holder"":""{holder}"",""tv_id"":{tv}}}]}}";
            string Why(string list) => string.Join("\n", TacSimSquadFeeds.RigCards(JsonNode.Parse(list))[0].WhyOff());
            StringAssert.DoesNotContain("CLEAR PLAN", Why(List("", "null")));
            StringAssert.DoesNotContain("CLEAR PLAN", Why(List("", Bay("own", @"""#1"""))));
            StringAssert.DoesNotContain("CLEAR PLAN", Why(List("", Bay("empty", "null"))));
            StringAssert.DoesNotContain("CLEAR PLAN", Why(List(@",{""tv_id"":""#2"",""slot"":1,""is_reached_by_tv"":null}", "null")));
            StringAssert.Contains(taken, Why(List("", Bay("other", "null"))));
            StringAssert.Contains(taken, Why(List(@",{""tv_id"":""#2"",""slot"":1,""is_reached_by_tv"":true}", "null")));
        }

        [Test]
        public void WhatIsOwedForLateRigsStandsInALeaseAndAReturn()
        {
            const string late = @"{""slot"":1,""mark"":""TV-01"",""past_term"":true,""owed_minor"":140000,""owed_text"":""1400.00cr""}";
            const string rest = @"{""slot"":2,""mark"":""TV-02"",""past_term"":false,""can_return"":true,""return_terms"":{""is_write_off"":false,""restoration_minor"":0,""restoration_text"":""0.00cr"",""deposit_released_text"":""5000.00cr"",""debt_minor"":0,""debt_text"":""0.00cr""}},{""slot"":3,""past_term"":null}";
            const string offers = @"[{""design"":null,""unit"":""x.tv_a"",""fee_minor"":140000,""fee_text"":""1400.00cr"",""term_ic_days"":168,""deposit_minor"":500000,""deposit_text"":""5000.00cr"",""can_lease"":true}]";
            const string settles = " First Occator takes what you owe for rigs past their term: 1400.00cr for rig 1 (TV-01). It keeps the deposit of each that your account cannot pay for.";
            TacSimAct[] Both(string first, string more = "")
            {
                var list = JsonNode.Parse($@"{{""rows"":[{first},{rest}],""lease_offers"":{offers}{more}}}");
                return new[] { TacSimSquadFeeds.LeaseCards(list)[0].Acts[0], TacSimSquadFeeds.RigCards(list)[1].Acts.Find(act => act.Label == "HAND BACK") };
            }
            var known = Both(late);
            // Without the 1400.00cr: the server takes the deposit when the account cannot pay them.
            Assert.AreEqual("takes 6,400cr: 1400.00cr for 168 IC days, and 5000.00cr held as a deposit." + settles, known[0].Names);
            Assert.AreEqual("hands rig 2 (TV-02) back to Occator. 5000.00cr of the deposit comes back." + settles, known[1].Names);
            foreach (var act in Both(late.Replace("owed_text", "x")).Concat(Both(late.Replace("past_term", "x")))
                .Concat(Both(late, @",""truncated"":true")).Concat(Both(late, @",""record_unreadable"":true")))
            {
                Assert.IsNull(act.Command);
                Assert.AreEqual("It is not known what Occator takes first for rigs past their term.", act.Reason);
            }
        }

        [TestCase("BAY IN", "+tv/bay in")]
        [TestCase("BAY OUT", "+tv/bay out")]
        public void TheAnswerOfTheBayShowsInTheWindow_AndTheRigsAreReadAgain(string label, string command)
        {
            OpenClient();
            Open(SceneIntelTab.FieldRigs);
            _server.Asked.Clear();
            _sent.Clear();
            Press(label);
            CollectionAssert.AreEqual(new[] { command }, _sent);
            Say("There is no rig here.");
            _server.Pass(AnsweredMs);
            StringAssert.Contains("There is no rig here.", World.AnswerSnapshot);
            Assert.AreEqual(1, _server.Asked.Count(ask => ask.Contains(@"""rigs""")));
        }

        [Test]
        public void AReturnGoesOnlyWhenItsCostIsKnown()
        {
            OpenClient();
            const string terms = @"{""is_write_off"":false,""restoration_minor"":12000,""restoration_text"":""120.00cr"",""deposit_released_minor"":488000,""deposit_released_text"":""4880.00cr"",""debt_minor"":0,""debt_text"":""0.00cr""}";
            Set(Rig, "can_return", "true");
            Set(Rig, "return_terms", terms);
            Open(SceneIntelTab.FieldRigs);
            Press("HAND BACK");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: hands rig 1 (OWP-TV-01) back to Occator. Its damage costs 120.00cr. 4880.00cr of the deposit comes back. +tv/1 lease return go", Rigs);
            Press("CONFIRM HAND BACK");
            CollectionAssert.AreEqual(new[] { "+tv/1 lease return go" }, _sent);
            Answered();

            string Asks(string changed)
            {
                Set(Rig, "return_terms", changed);
                _server.Change("port.operations/rigs");
                Answered();
                foreach (var button in World.RigRowsForTests.Buttons("HAND BACK")) button.onClick.Invoke();
                return Rigs;
            }
            StringAssert.Contains("It is past repair: Occator keeps the deposit. You still owe 50.00cr.", Asks(terms.Replace("12000", "null").Replace(@"""debt_minor"":0,""debt_text"":""0.00cr""", @"""debt_minor"":5000,""debt_text"":""50.00cr""")));
            StringAssert.Contains("It is a wreck and will not come back", Asks(terms.Replace(@"off"":false", @"off"":true")));
            foreach (string gone in new[] { "is_write_off", "restoration_minor", "deposit_released_text", "debt_minor" })
            {
                string shown = Asks(terms.Replace(gone, "x"));
                StringAssert.Contains("HAND BACK: The server did not say what the return costs.", shown, gone);
                StringAssert.DoesNotContain("Press again", shown, gone);
            }
        }

        /// <summary>Rig 1 can go back, and a prospector can be leased.</summary>
        private JsonNode CounterIsOpen()
        {
            Set(Rig, "can_return", "true");
            Set(Rig, "return_terms", $@"{{""is_write_off"":false,""restoration_minor"":0,""restoration_text"":""0.00cr"",""deposit_released_text"":""{Rig.Str("deposit_text")}"",""debt_minor"":0,""debt_text"":""0.00cr""}}");
            Set(_server.Frames["port.operations"]["rigs"]["lease_offers"][0], "can_lease", "true");
            return _server.Frames["port.operations"];
        }

        /// <summary>One fee of the sample is owed.</summary>
        private string TermIsOver()
        {
            Set(Rig, "past_term", "true");
            Set(Rig, "terms_due", "1");
            Rig["owed_minor"] = Rig["fee_minor"];
            Rig["owed_text"] = Rig["fee_text"];
            return $"First Occator takes what you owe for rigs past their term: {Rig.Str("fee_text")} for rig 1 (OWP-TV-01).";
        }

        private void Later(float seconds)
        {
            Time.unscaledTime += seconds;
            TacSimSecondPress.Tick();
            World.Update();
            _server.Pass(AnsweredMs);
        }

        [Test]
        public void HandBackAndLeaseAreOffWhenATermEnds_UntilTheNewTermsAreThere()
        {
            const string ended = "The term of a rig has ended since this list was read.";
            OpenClient();
            var frame = CounterIsOpen();
            long ends = Rig.Long("term_ends_ic"), term = ends - Rig.Long("leased_at_ic");
            // Ten seconds of the player's.
            Set(frame, "now_ic", $"{ends - 240}");
            Open(SceneIntelTab.FieldRigs);
            bool[] AreOn() => new[] { World.RigRowsForTests.Buttons("HAND BACK")[0].interactable, World.RigRowsForTests.Buttons("LEASE")[0].interactable };
            Later(9f);
            CollectionAssert.AreEqual(new[] { true, true }, AreOn());
            Press("HAND BACK");
            StringAssert.Contains($"Press again to send: hands rig 1 (OWP-TV-01) back to Occator. {Rig.Str("deposit_text")} of the deposit comes back.", Rigs);
            Later(1.1f);
            CollectionAssert.AreEqual(new[] { false, false }, AreOn());
            StringAssert.DoesNotContain("Press again", Rigs);
            StringAssert.Contains("HAND BACK: " + ended, Rigs);
            StringAssert.Contains("LEASE: " + ended, Rigs);
            CollectionAssert.IsEmpty(_server.Asked);

            // Once, also when the read fails. The old terms do not come back, nor with the tab.
            _server.Refusal = "Busy.";
            for (int i = 0; i < 4; i++) Later(1f);
            CollectionAssert.AreEqual(new[] { @"port.operations {""sections"":[""rigs""]}" }, _server.Asked);
            World.SelectTab(SceneIntelTab.NpcIntel);
            World.SelectTab(SceneIntelTab.FieldRigs);
            CollectionAssert.AreEqual(new[] { false, false }, AreOn());

            _server.Refusal = null;
            string settles = TermIsOver();
            Set(frame, "now_ic", $"{ends + 24}");
            _server.Change("port.operations/rigs");
            Answered();
            CollectionAssert.AreEqual(new[] { true, true }, AreOn());
            World.RigRowsForTests.Buttons("LEASE")[0].onClick.Invoke();
            StringAssert.Contains(settles, Rigs);
            Press("HAND BACK");
            StringAssert.Contains($"of the deposit comes back. {settles}", Rigs);
            CollectionAssert.IsEmpty(_sent);

            // It is late by one more whole term, and the sum grows.
            Later(term / 24f - 10f);
            CollectionAssert.AreEqual(new[] { true, true }, AreOn());
            CollectionAssert.IsEmpty(_server.Asked);
            Later(12f);
            Assert.AreEqual(1, _server.Asked.Count);
        }

        [Test]
        public void ALeaseThatIsOverEndsNoTerm()
        {
            OpenClient();
            Open(SceneIntelTab.FieldRigs);
            double? Next() => TacSimSquadFeeds.NextTermEnd(Feeds.View("port.operations", "rigs"));
            Assert.AreEqual((Rig.Long("term_ends_ic") - _server.Frames["port.operations"].Long("now_ic")) / 24.0 + 1, Next().Value, 1e-6);
            foreach (var (key, json) in new[] { ("lease_ended", "true"), ("status", @"""forfeit"""), ("past_term", "null"), ("term_ends_ic", "null") })
            {
                RigAfter(key, json);
                Assert.IsNull(Next(), key);
            }
        }

        [Test]
        public void OtherTermsAskForASecondPressAgain()
        {
            OpenClient();
            CounterIsOpen();
            Open(SceneIntelTab.FieldRigs);
            Press("HAND BACK");
            TermIsOver();
            _server.Change("port.operations/rigs");
            Answered();
            StringAssert.DoesNotContain("Press again", Rigs);
            Press("HAND BACK");
            CollectionAssert.IsEmpty(_sent);
            Press("CONFIRM HAND BACK");
            CollectionAssert.AreEqual(new[] { "+tv/1 lease return go" }, _sent);
        }

        [Test]
        public void AnActWaitsForTheReadThatBelongsToIt_ThroughAChangeOfTheTab()
        {
            OpenClient();
            CounterIsOpen();
            Open(SceneIntelTab.FieldRigs);
            void Lease()
            {
                foreach (string label in new[] { "LEASE", "CONFIRM LEASE" })
                    foreach (var button in World.RigRowsForTests.Buttons(label).Take(1)) button.onClick.Invoke();
            }
            // The list shows the trouble of an earlier read, and another read is on its way that fails too.
            _server.Refusal = "Busy.";
            _server.Change("port.operations/rigs");
            Answered();
            Feeds.Refresh("port.operations", "rigs");
            _server.Pass(GatherMs);
            Lease();
            _server.Refusal = null;
            _server.Pass(_server.LatencyMs);
            Lease();
            World.SelectTab(SceneIntelTab.NpcIntel);
            _server.Pass(AnsweredMs);
            World.SelectTab(SceneIntelTab.FieldRigs);
            Lease();
            CollectionAssert.AreEqual(new[] { "+tv/lease go" }, _sent);
            _server.Pass(AnsweredMs);
            Lease();
            CollectionAssert.AreEqual(new[] { "+tv/lease go", "+tv/lease go" }, _sent);
        }

        [Test]
        public void ALeaseNamesItsWholePrice_AndGoesOutOnce()
        {
            OpenClient();
            var offer = _server.Frames["port.operations"]["rigs"]["lease_offers"][1];
            Set(offer, "can_lease", "true");
            Open(SceneIntelTab.FieldRigs);
            StringAssert.Contains("<b>Escort</b>: 2500.00cr for 168 IC days, and 15000.00cr held as a deposit", Rigs);
            Button Lease() => World.RigRowsForTests.Buttons("LEASE")[1];
            Lease().onClick.Invoke();
            StringAssert.Contains("Press again to send: takes 17,500cr: 2500.00cr for 168 IC days, and 15000.00cr held as a deposit. +tv/lease escort go", Rigs);
            Press("CONFIRM LEASE");
            foreach (var sent in World.RigRowsForTests.Buttons("SENT")) sent.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+tv/lease escort go" }, _sent);
            foreach (string gone in new[] { "fee_minor", "deposit_minor", "design" })
            {
                var was = offer[gone];
                offer.RemoveKey(gone);
                _server.Change("port.operations/rigs");
                Answered();
                Assert.IsFalse(Lease().interactable, gone);
                StringAssert.Contains("LEASE: The server did not say how much it is.", Rigs, gone);
                offer[gone] = was;
            }
        }

        // ---- Billets ----------------------------------------------------------------------------------------

        [Test]
        public void AStationIsTakenHandedOffAndGivenUpFromItsGates()
        {
            OpenClient();
            Open(SocialModalTab.QuartersRelay);
            StringAssert.Contains("<b>Salt Moth</b> · mate\n<color=#8EB0CA>Role: mate</color>\n<color=#FFCC66>TAKE CONTROL: You are not at Salt Moth's console; move there first.</color>", Billets);
            // The server knows these two only for the station that the player drives.
            CollectionAssert.IsEmpty(Squad.BilletRowsForTests.Buttons("REQUEST HANDOFF"));

            Holds("port_operations_cab.json", "stations");
            Feeds.Refresh("port.operations", "stations");
            Answered();
            StringAssert.Contains("[FOCUSED]", Billets);
            Press("REQUEST HANDOFF");
            Press("GIVE UP CONTROL");
            CollectionAssert.AreEqual(new[] { "@station/handoff #564/pilot" }, _sent);
            Press("CONFIRM GIVE UP CONTROL");
            Assert.AreEqual("@station/release #564/pilot", _sent.Last());

            Set(Row("port.operations", "stations", 0), "directs_id", @"""#9""");
            Set(Row("port.operations", "stations", 0), "directs_name", @"""Mitya""");
            Answered();
            StringAssert.Contains("You direct Mitya", Billets);
            Press("LEAVE SEAT");
            StringAssert.Contains("Press again to send: gives up your seat at OWP-TV-01 · pilot for good. +seat/leave", Billets);
            Press("CONFIRM LEAVE SEAT");
            Assert.AreEqual("+seat/leave", _sent.Last());
        }

        [Test]
        public void AnotherRoomAsksAgainForTheRigsTheBilletsAndTheFoundry()
        {
            OpenClient();
            Open(SocialModalTab.QuartersRelay);
            Squad.ApplyRoom("#50");
            Squad.ApplyRoom("#50");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AskFoundry, @"port.operations {""sections"":[""stations""]}" }, _server.Asked);
            Squad.SetOpen(false);
            Open(SceneIntelTab.FieldRigs);
            World.ApplyRoom("#51");
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"port.operations {""sections"":[""rigs""]}" }, _server.Asked);
        }
    }
}
