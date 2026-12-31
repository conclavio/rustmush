using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The Co-op's desk, the license, the treasury and the lots on the feeds (doc 53c unit CL.39), in a whole client that talks
    /// to the recorded server. Numbers and amounts are read from the sample, because it is written anew.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Finance = "port.finance";
        private const string TreasuryAsk = @"port.finance {""sections"":[""obligations"",""accounts"",""approvals"",""holds"",""contracts""]}";

        private JsonNode Coop => Section(Finance, "coop");
        private TacSimCharacterSheet Sheet => _coord.Hud.CharacterSheet;

        private static void Set(JsonNode row, string values)
        {
            foreach (var value in JsonNode.Parse(values).AsObject()) row[value.Key] = value.Value;
        }

        /// <summary>The first row for which the server said yes, or no, under this key.</summary>
        private JsonNode RowWith(string section, string key, bool value) =>
            Section(Finance, section)["rows"].AsArray().First(row => row[key].Kind == JsonKind.Bool && row.Bool(key) == value);

        private void Hint(string section, string feed = Finance)
        {
            _server.Change($"{feed}/{section}");
            Follow();
        }

        private void OpenTreasury()
        {
            OpenTrade(TradeTerminalTab.History);
            Press("Treasury");
            Follow();
        }

        private void PressDesk(string label, int index = 0) => Desk.TreasuryButtons(label).ElementAt(index).onClick.Invoke();

        private void OpenSheet(CharacterSheetTab tab)
        {
            OpenClient();
            Follow();
            Sheet.SetOpen(true);
            Sheet.SelectTab(tab);
            Follow();
            Sheet.RefreshContents();
            _sent.Clear();
        }

        // ---- The Co-op ----------------------------------------------------------------------------------

        [Test]
        public void TheSheetShowsTheCharter_AndGivesTheReasonsOfTheGatesThatAreShut()
        {
            OpenSheet(CharacterSheetTab.ShipCargo);
            string shown = Sheet.CoopSnapshot;
            StringAssert.Contains($"{Coop.Str("hull_name")} ({Coop.Str("mark")}) — in force", shown);
            foreach (string key in new[] { "buyout_text", "share_words", "buyout_gap_text", "shares_text" }) StringAssert.Contains(Coop.Str(key), shown);
            StringAssert.Contains($"BUY HER OUT: {Coop.Str("buy_out_blocked_text")}", shown);
            StringAssert.Contains($"HAND HER BACK: {Coop.Str("release_blocked_text")}", shown);
            Assert.IsFalse(Sheet.PressBuyOut());
            Assert.IsFalse(Sheet.PressHandBack());
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheBuyoutAsksTwice_AsksAnewForAnotherPrice_AndGoesOutOnce()
        {
            Set(Coop, @"{""can_buy_out"":true,""buy_out_blocked_text"":null}");
            OpenSheet(CharacterSheetTab.ShipCargo);
            Assert.IsFalse(Sheet.PressBuyOut());
            StringAssert.Contains($"Press again to send: pays {Coop.Str("buyout_text")} and takes the ship's title", Sheet.CoopSnapshot);
            Set(Coop, @"{""buyout_text"":""7.00cr""}");
            Hint("coop");
            Sheet.RefreshContents();
            Assert.IsFalse(Sheet.PressBuyOut(), "the figures are not those of the first press");
            StringAssert.Contains("pays 7.00cr", Sheet.CoopSnapshot);
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(Sheet.PressBuyOut());
            for (int press = 0; press < 3; press++) Assert.IsFalse(Sheet.PressBuyOut(), "it waits for the feed");
            CollectionAssert.AreEqual(new[] { "+coop/buyout" }, _sent);
        }

        [Test]
        public void HandingHerBackNamesWhatIsGivenUp_AndIsOffWhereNobodyCanReadIt()
        {
            Set(Coop, @"{""can_release"":true,""release_blocked_text"":null}");
            var left = Coop["release_forfeits"];
            OpenSheet(CharacterSheetTab.ShipCargo);
            Sheet.PressHandBack();
            StringAssert.Contains($"with {left.Str("reaction_mass_t")} t of reaction mass and {left.Str("crew_days")} crew-days of stores", Sheet.CoopSnapshot);
            Set(left, @"{""crew_days"":null}");
            Hint("coop");
            Sheet.RefreshContents();
            Assert.IsFalse(Sheet.PressHandBack());
            Assert.IsFalse(Sheet.PressHandBack());
            StringAssert.Contains("The server did not say all of its terms.", Sheet.CoopSnapshot);
            CollectionAssert.IsEmpty(_sent);
        }

        [TestCase(@"{""in_force"":false}", " — not in force")]
        [TestCase(@"{""status"":""graduated"",""in_force"":false,""title_is_own"":true}", " — bought out, and the ship is yours")]
        [TestCase(@"{""status"":""graduated"",""in_force"":false,""title_is_own"":false}", " — bought out, and the ship is not yours any more")]
        [TestCase(@"{""record_unreadable"":true}", "Your charter cannot be read.")]
        public void ACharterIsCalledWhatItIs(string changes, string words)
        {
            Set(Coop, changes);
            OpenSheet(CharacterSheetTab.ShipCargo);
            StringAssert.Contains(words, Sheet.CoopSnapshot);
        }

        [Test]
        public void ACharterWithoutAField_SaysThatItIsUnknown()
        {
            Coop.RemoveKey("in_force");
            Coop.RemoveKey("buyout_gap_minor");
            Coop.RemoveKey("buyout_gap_text");
            Coop.RemoveKey("can_release");
            OpenSheet(CharacterSheetTab.ShipCargo);
            StringAssert.Contains(" — unknown", Sheet.CoopSnapshot);
            StringAssert.Contains("You still have to save unknown.", Sheet.CoopSnapshot);
            StringAssert.Contains("HAND HER BACK: The server did not say whether you can.", Sheet.CoopSnapshot);
        }

        [Test]
        public void TheDeskOfTheCoopSignsOnWithTheServersTerms_AndEnterInTheBoxIsAPress()
        {
            var offer = Section(Finance, "coop_offer");
            OpenClient();
            Follow();
            _coord.ExecutePlayerCommand("ui:open_coop_enrol");
            _sent.Clear();
            Follow();
            string Shown() => _coord.Hud.DetailModalBodySnapshot;
            StringAssert.Contains($"Free ships: {offer.Str("free_ship_count")} of {offer.Str("ship_count")}.", Shown());
            StringAssert.Contains($"SIGN ON: {offer.Str("enroll_blocked_text")}", Shown());
            CollectionAssert.IsEmpty(_sent);

            Set(offer, @"{""can_enroll"":true,""enroll_blocked_text"":null}");
            Hint("coop_offer");
            _coord.Hud.SetModalInputValue(string.Empty);
            _coord.Hud.CoopOffer.Draw();
            StringAssert.Contains("Give the ship a name first.", Shown());
            _coord.Hud.SetModalInputValue("Lark");
            _coord.Hud.SubmitNpcInput();
            StringAssert.Contains($"signs on with the Lark: the Co-op takes {offer.Str("share_words")} of the trading margin, the buyout is {offer.Str("buyout_text")}", Shown());
            CollectionAssert.DoesNotContain(_sent, "+coop/enroll Lark");
            Assert.IsTrue(_coord.Hud.TriggerDetailModalButtonContaining("CONFIRM SIGN ON"));
            Assert.AreEqual(1, _sent.Count(line => line == "+coop/enroll Lark"));
        }

        // ---- The license --------------------------------------------------------------------------------

        [Test]
        public void TheSheetBuysATermOfTheLicenseWithTheServersPrice()
        {
            var license = Section("port.operations", "license");
            OpenSheet(CharacterSheetTab.Pilot);
            StringAssert.Contains("in force, ", Sheet.PilotSummarySnapshot);
            Assert.IsFalse(Sheet.PressLicense());
            StringAssert.Contains($"Press again to send: pays {license.Str("fee_text")} for {license.Str("term_ic_days")} IC days of the prospecting license", Sheet.PilotSummarySnapshot);
            Assert.IsTrue(Sheet.PressLicense());
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, _sent);
            license.RemoveKey("fee_text");
            Hint("license", "port.operations");
            Sheet.RefreshContents();
            Assert.IsFalse(Sheet.PressLicense());
            StringAssert.Contains("The server did not say all of its terms.", Sheet.PilotSummarySnapshot);
        }

        [Test]
        public void TheVehicleBaySellsATermOfTheLicenseWithTheServersPrice_AndOnce()
        {
            var license = Section("port.operations", "license");
            OpenClient();
            Follow();
            OpenVehicleBay();
            var hud = _coord.Hud;
            StringAssert.Contains("License: not read yet", hud.DetailModalBodySnapshot);
            Follow();
            StringAssert.Contains("License: in force, ", hud.DetailModalBodySnapshot);
            hud.AppendModalResponseLine("The clerk looks up.");
            _sent.Clear();
            Assert.IsTrue(hud.TriggerDetailModalButtonContaining("EXTEND LICENSE"));
            StringAssert.Contains($"Press again to send: pays {license.Str("fee_text")} for {license.Str("term_ic_days")} IC days of the prospecting license", hud.DetailModalBodySnapshot);
            StringAssert.Contains("The clerk looks up.", hud.DetailModalBodySnapshot);
            Set(license, @"{""fee_text"":""7.00cr""}");
            Hint("license", "port.operations");
            Assert.IsFalse(hud.DetailLicense.Press(), "the figures are not those of the first press");
            StringAssert.Contains("pays 7.00cr", hud.DetailModalBodySnapshot);
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(hud.DetailLicense.Press());
            for (int press = 0; press < 3; press++) Assert.IsFalse(hud.DetailLicense.Press(), "it waits for the feed");
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, _sent);
            Set(license, @"{""can_buy"":false,""buy_blocked_text"":""The Registry has suspended it.""}");
            Hint("license", "port.operations");
            StringAssert.Contains("EXTEND LICENSE: The Registry has suspended it.", hud.DetailModalBodySnapshot);
            // Another window has no license, and its words are its own.
            hud.ShowDetailModal("PLAQUE", "In memory of the first crew.");
            Hint("license", "port.operations");
            Assert.AreEqual("In memory of the first crew.", hud.DetailModalBodySnapshot);
        }

        [Test]
        public void ThePlayersMoneyChanged_SoTheLicenseIsAskedForAgain()
        {
            var license = Section("port.operations", "license");
            Set(license, @"{""can_buy"":false,""buy_blocked_text"":""You hold no credit account to pay from.""}");
            _server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(0);
            OpenClient();
            Follow();
            OpenVehicleBay();
            Follow();
            StringAssert.Contains("You hold no credit account", _coord.Hud.DetailModalBodySnapshot);
            // They sign on with the Co-op, and no hint of the license says so.
            Set(license, @"{""can_buy"":true,""buy_blocked_text"":null}");
            _server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(2_500_000);
            Hint("balance", "port.trade");
            Follow();
            StringAssert.DoesNotContain("You hold no credit account", _coord.Hud.DetailModalBodySnapshot);
        }

        private void OpenVehicleBay()
        {
            var bay = new GameObject("Bay").AddComponent<TacSim.World.WorldInteractable>();
            bay.kind = TacSim.World.InteractableKind.VehicleBayRig;
            _coord.TriggerWorldInteractableForTests(bay);
            Object.DestroyImmediate(bay.gameObject);
        }

        [Test]
        public void ADetailWindowThatOpensAgainFindsItsOwnButtons_WhileTheOldOnesAreStillThere()
        {
            OpenClient();
            Follow();
            var hud = _coord.Hud;
            var old = new List<Object>();
            hud.DestroysModalButton = old.Add;
            // The first button is hidden, because nothing was read yet.
            OpenVehicleBay();
            var first = hud.DetailModalButton(TacSimDetailLicense.Buy);
            Assert.IsFalse(first.gameObject.activeSelf);
            OpenVehicleBay();
            Assert.IsNotNull(hud.DetailModalButton(TacSimDetailLicense.Buy));
            Assert.AreNotSame(first, hud.DetailModalButton(TacSimDetailLicense.Buy));
            foreach (var button in old) Object.DestroyImmediate(button);
            Follow();
            _sent.Clear();
            Assert.IsFalse(hud.DetailLicense.Press());
            StringAssert.Contains("Press again to send: ", hud.DetailModalBodySnapshot);
            // The press still waits when another window opens, whose words stay its own.
            old.Clear();
            hud.ShowDetailModal("PLAQUE", "In memory of the first crew.");
            Assert.AreEqual("In memory of the first crew.", hud.DetailModalBodySnapshot);
            Assert.IsFalse(hud.DetailLicense.IsOpen);
            foreach (var button in old) Object.DestroyImmediate(button);
            OpenVehicleBay();
            Assert.IsFalse(hud.DetailLicense.Press(), "the first press was for the other window");
            Assert.IsTrue(hud.DetailLicense.Press());
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, _sent);
        }

        [Test]
        public void ALicenseThatDoesNotReadIsNoMissingOne()
        {
            Set(Section("port.operations", "license"), @"{""record_unreadable"":true,""status"":null,""authorized"":null}");
            OpenSheet(CharacterSheetTab.Pilot);
            StringAssert.Contains("cannot be read", Sheet.PilotSummarySnapshot);
            Assert.IsNull(TacSimTreasury.LicenseStands(Trade.Charter.License).Valid);
        }

        // ---- The treasury -------------------------------------------------------------------------------

        [Test]
        public void TheTreasuryAsksOnceWhenItOpens_AndSendsNoCommand()
        {
            OpenTrade(TradeTerminalTab.History);
            Press("Treasury");
            Follow();
            CollectionAssert.AreEqual(new[] { TreasuryAsk }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
            foreach (string list in TacSimTreasury.Lists)
                Section(Finance, list)["rows"] = JsonNode.NewArray();
            _server.Change(TacSimTreasury.Lists.Select(list => $"{Finance}/{list}").ToArray());
            Follow();
            foreach (string list in TacSimTreasury.Lists) StringAssert.Contains(TacSimTreasury.WordsOf(list).Empty, Desk.TreasuryShown);
        }

        [Test]
        public void AnApproverSeesTheAmountAndThePayee_AndSignsOnTheSecondPress()
        {
            var request = Row(Finance, "approvals", 0);
            var account = request["accounts"][0];
            var payee = request["payees"][0];
            OpenTreasury();
            StringAssert.Contains($"Account #{account.Str("id")} is to pay {account.Str("amount_text")}: {account.Str("approved_count")} of {account.Str("needed_count")} signatures.", Desk.TreasuryShown);
            StringAssert.Contains($"Who is paid: {payee.Str("name")} (account #{payee.Str("id")})", Desk.TreasuryShown);
            PressDesk("APPROVE");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"signs for {account.Str("amount_text")} from account #{account.Str("id")} to {payee.Str("name")}", Desk.TreasuryShown);
            PressDesk("CONFIRM APPROVE");
            CollectionAssert.AreEqual(new[] { $"@econ/approve #{request.Str("id")}" }, _sent);
        }

        [Test]
        public void NobodySignsForWhatWasNotKept()
        {
            var request = Row(Finance, "approvals", 0);
            Set(request["accounts"][0], @"{""amount_text"":null}");
            request["payees"] = JsonNode.NewArray();
            OpenTreasury();
            Assert.IsFalse(Desk.TreasuryButtons("APPROVE").Single().interactable);
            StringAssert.Contains("an amount that was not kept", Desk.TreasuryShown);
            Assert.IsTrue(Desk.TreasuryButtons("DENY").Single().interactable);
        }

        [Test]
        public void AHoldIsReleasedWithItsAmount_AndAnEscrowHasNoButton()
        {
            var hold = RowWith("holds", "can_release", true);
            var escrow = hold.Clone();
            Set(escrow, @"{""id"":901,""purpose"":""contract"",""contract_id"":14,""reason"":null,""beneficiary"":null}");
            OpenTreasury();
            int before = Desk.TreasuryButtons("RELEASE").Count();
            Section(Finance, "holds")["rows"].Add(escrow);
            Hint("holds");
            StringAssert.Contains("It is the escrow of contract #14, which alone pays it out or gives it back.", Desk.TreasuryShown);
            Assert.AreEqual(before, Desk.TreasuryButtons("RELEASE").Count());
            Desk.TreasuryButtons("RELEASE").First(button => button.interactable).onClick.Invoke();
            StringAssert.Contains($"gives {hold.Str("amount_text")} back to account #{hold.Str("account_id")}", Desk.TreasuryShown);
            PressDesk("CONFIRM RELEASE");
            CollectionAssert.AreEqual(new[] { $"@hold/release #{hold.Str("id")}" }, _sent);
        }

        [Test]
        public void AHoldForThePlayerIsTakenWholeIntoAnAccountOfTheirOwn()
        {
            string own = RowWith("accounts", "is_personal", true).Str("id");
            var hold = Row(Finance, "holds", 0);
            Set(hold, @"{""id"":902,""role"":""payee"",""account_id"":null,""can_capture"":true,""capture_blocked_text"":null}");
            OpenTreasury();
            PressDesk($"TAKE IT INTO #{own}");
            StringAssert.Contains($"takes {hold.Str("amount_text")} into account #{own}", Desk.TreasuryShown);
            PressDesk($"CONFIRM TAKE IT INTO #{own}");
            CollectionAssert.AreEqual(new[] { $"@hold/capture #902=#{own} {hold.Str("amount_minor")}" }, _sent);
        }

        [Test]
        public void TheActsOnADebtAreForTheOneWhoIsOwed()
        {
            OpenTreasury();
            CollectionAssert.IsEmpty(Desk.TreasuryButtons("FORGIVE"));
            var debt = Row(Finance, "obligations", 0).Clone();
            Set(debt, @"{""id"":903,""role"":""creditor"",""can_cancel"":true,""cancel_blocked_text"":null}");
            Section(Finance, "obligations")["rows"].Add(debt);
            Hint("obligations");
            Assert.IsFalse(Desk.TreasuryButtons("ADVANCE").Single().interactable);
            PressDesk("FORGIVE");
            StringAssert.Contains($"forgives the debt of {debt.Str("amount_text")}", Desk.TreasuryShown);
            PressDesk("CONFIRM FORGIVE");
            CollectionAssert.AreEqual(new[] { "@obligation/cancel #903" }, _sent);
        }

        [Test]
        public void AContractIsAcceptedWithWhatItCosts_AndItsFirstConditionIsAttested()
        {
            var contract = RowWith("contracts", "can_accept", true);
            var first = contract["conditions"][0];
            OpenTreasury();
            StringAssert.Contains($"you get {contract["outcomes"][0].Str("you_get_text")}", Desk.TreasuryShown);
            Desk.TreasuryButtons("ACCEPT").First(button => button.interactable).onClick.Invoke();
            StringAssert.Contains($"accepts contract #{contract.Str("id")} for yourself and puts in {contract.Str("you_pay_text")}", Desk.TreasuryShown);
            Assert.AreEqual(0, first.Long("number"));
            Set(first, @"{""can_attest"":true,""attest_blocked_text"":null}");
            Hint("contracts");
            Desk.TreasuryButtons("ATTEST 0").First(button => button.interactable).onClick.Invoke();
            PressDesk("CONFIRM ATTEST 0");
            CollectionAssert.AreEqual(new[] { $"@contract/attest #{contract.Str("id")}=0" }, _sent);
            Set(contract, @"{""you_pay_text"":null}");
            Hint("contracts");
            Assert.IsFalse(Desk.TreasuryButtons("ACCEPT").Any(button => button.interactable), "the terms of a draft may not add up");
        }

        [Test]
        public void AContractIsAcceptedForThePartyThatThePressNames()
        {
            var contract = RowWith("contracts", "can_accept", true);
            string id = contract.Str("id"), own = contract.Str("accept_as");
            var rows = JsonNode.NewArray();
            rows.Add(contract);
            Section(Finance, "contracts")["rows"] = rows;
            OpenTreasury();
            PressDesk("ACCEPT");
            // Their own side is done, and the row is of the organization that they speak for too.
            Set(contract, @"{""is_personal"":false,""organization_id"":5,""organization_name"":""Blue Line"",""accept_as"":""org:5""}");
            Hint("contracts");
            PressDesk("ACCEPT");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"accepts contract #{id} for Blue Line and puts in {contract.Str("you_pay_text")}", Desk.TreasuryShown);
            PressDesk("CONFIRM ACCEPT");
            CollectionAssert.AreEqual(new[] { $"@contract/accept #{id} as=org:5" }, _sent);
            foreach (string unsaid in new[] { @"{""accept_as"":null}", @"{""accept_as"":""org:5"",""organization_name"":null}" })
            {
                Set(contract, unsaid);
                Hint("contracts");
                Assert.IsFalse(Desk.TreasuryButtons("ACCEPT").Single().interactable, unsaid);
            }
            contract.RemoveKey("accept_as");
            Set(contract, @"{""is_personal"":true}");
            Hint("contracts");
            Assert.IsFalse(Desk.TreasuryButtons("ACCEPT").Single().interactable, "a row that does not say who accepts");
            Set(contract, $@"{{""accept_as"":""{own}""}}");
            Hint("contracts");
            PressDesk("ACCEPT");
            PressDesk("CONFIRM ACCEPT");
            Assert.AreEqual($"@contract/accept #{id} as={own}", _sent.Last());
        }

        [Test]
        public void AContractHasOnlyTheActsOfItsState()
        {
            var live = Section(Finance, "contracts")["rows"].AsArray().First(row => row.Str("state") == "active").Clone();
            void Only()
            {
                var rows = JsonNode.NewArray();
                rows.Add(live);
                Section(Finance, "contracts")["rows"] = rows;
            }
            Only();
            OpenTreasury();
            Assert.AreEqual(1, Desk.TreasuryButtons("DISPUTE").Count());
            foreach (string label in new[] { "ACCEPT", "AGREE TO SETTLE", "AGREE TO REFUND" }) CollectionAssert.IsEmpty(Desk.TreasuryButtons(label), label);
            Set(live, @"{""state"":""disputed"",""can_dispute"":false,""can_agree"":true}");
            Only();
            Hint("contracts");
            CollectionAssert.IsEmpty(Desk.TreasuryButtons("DISPUTE"));
            Assert.AreEqual(1, Desk.TreasuryButtons("AGREE TO REFUND").Count());
            PressDesk("AGREE TO SETTLE");
            PressDesk("CONFIRM AGREE TO SETTLE");
            CollectionAssert.AreEqual(new[] { $"@contract/agree #{live.Str("id")}=settle" }, _sent);
        }

        [Test]
        public void APaymentNamesBothAccounts_AndIsOffForOneThatThePlayerMayNotUse()
        {
            string own = RowWith("accounts", "may_spend", true).Str("id"), other = RowWith("accounts", "may_spend", false).Str("id");
            OpenTreasury();
            StringAssert.Contains("PAY: Give an account to pay from, one to pay into, and an amount.", Desk.TreasuryShown);
            Desk.SetTreasuryComposerInputsForTests($"#{own}", "77", "100");
            PressDesk("PAY");
            StringAssert.Contains($"pays 100.00cr from account #{own} into account #77", Desk.TreasuryShown);
            // Another payment is another act, and it asks again.
            Desk.SetTreasuryComposerInputsForTests($"#{own}", "78", "100");
            PressDesk("PAY");
            CollectionAssert.IsEmpty(_sent);
            PressDesk("CONFIRM PAY");
            CollectionAssert.AreEqual(new[] { $"@econ/pay #{own}=#78 10000" }, _sent);
            Desk.SetTreasuryComposerInputsForTests(other, "77", "100");
            Assert.IsFalse(Desk.TreasuryButtons("PAY").Single().interactable);
            StringAssert.Contains($"You may not pay from account #{other}.", Desk.TreasuryShown);
        }

        [Test]
        public void AListThatWasCutSaysSo_AndALostAnswerIsNoEmptyList()
        {
            Set(Section(Finance, "approvals"), @"{""total"":5,""truncated"":true}");
            Section(Finance, "holds").RemoveKey("rows");
            OpenTreasury();
            StringAssert.Contains("4 more not shown.", Desk.TreasuryShown);
            StringAssert.Contains(TacSimFeedWords.UnknownList, Desk.TreasuryShown);
            _server.Refusal = "You're doing that too fast.";
            Hint("accounts");
            StringAssert.Contains("This may be out of date. You're doing that too fast.", Desk.TreasuryShown);
        }

        [Test]
        public void ATimeThatPassedIsAskedAboutOnce()
        {
            foreach (string list in TacSimTreasury.Lists.Where(list => list != "approvals")) Section(Finance, list)["rows"] = JsonNode.NewArray();
            Row(Finance, "approvals", 0)["expires_utc"] = JsonNode.FromLong(_server.Frames[Finance].Long("now_utc") + 100);
            OpenTreasury();
            Follow(0);
            _server.Asked.Clear();
            Time.unscaledTime += 100f;
            Follow();
            CollectionAssert.DoesNotContain(_server.Asked, TreasuryAsk);
            Time.unscaledTime += 61f;
            Follow();
            CollectionAssert.Contains(_server.Asked, TreasuryAsk);
        }

        [Test]
        public void TheAdvisorTakesTheActOfTheDesk_WithTheSameSecondPress()
        {
            OpenTrade(TradeTerminalTab.Industry);
            Desk.SetProfitAdvisorOpen(true);
            Follow();
            var advice = Desk.LatestTreasuryLiquidity;
            Assert.AreEqual("approval_waiting", advice.Status);
            Assert.AreEqual(Section(Finance, "accounts")["rows"].AsArray().Sum(row => row.Long("posted_minor")), advice.PostedMinor);
            _sent.Clear();
            Assert.IsTrue(Desk.TriggerProfitAdvisorActionForTests("treasury_liq_priority", string.Empty));
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(Desk.TriggerProfitAdvisorActionForTests("treasury_liq_priority", string.Empty));
            CollectionAssert.AreEqual(new[] { $"@econ/approve #{Row(Finance, "approvals", 0).Str("id")}" }, _sent);
            Assert.IsTrue(Desk.TriggerProfitAdvisorActionForTests("treasury_liq_open", string.Empty));
            Assert.IsTrue(Desk.IsTreasuryDeskOpen);
        }

        [Test]
        public void AnActOfTheAdvisorThatTheGameRefused_CanGoOutAgain()
        {
            OpenTrade(TradeTerminalTab.Industry);
            Desk.SetProfitAdvisorOpen(true);
            Follow();
            _sent.Clear();
            bool Press() => Desk.TriggerProfitAdvisorActionForTests("treasury_liq_priority", string.Empty);
            Assert.IsTrue(Press() && Press());
            Assert.IsFalse(Press(), "it waits for the treasury");
            string approve = $"@econ/approve #{Row(Finance, "approvals", 0).Str("id")}";
            CollectionAssert.AreEqual(new[] { approve }, _sent);
            // The same treasury comes back.
            Follow();
            Assert.IsTrue(Press() && Press(), "the button is off for good");
            CollectionAssert.AreEqual(new[] { approve, approve }, _sent);
        }

        // ---- The lots -----------------------------------------------------------------------------------

        [Test]
        public void ALotIsSplitAndMergedOnOnePress_AndDissolvedOnTheSecond()
        {
            var lots = Section(Finance, "lots")["rows"];
            string one = lots[0].Str("lot"), two = lots[1].Str("lot");
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.finance {""sections"":[""lots""]}" }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
            Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
            Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@inv/merge {one},{two}" }, _sent, "it goes out once");
            Follow();
            _sent.Clear();
            Desk.LotButtons($"SPLIT OFF {lots[0].Long("quantity") / 2}")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@inv/split {one}={lots[0].Long("quantity") / 2}" }, _sent);
            Follow();
            _sent.Clear();
            Desk.LotButtons("DISSOLVE")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Desk.LotButtons("CONFIRM DISSOLVE")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@inv/dissolve {one}" }, _sent);
            Desk.LotButtons("POST ASK")[0].onClick.Invoke();
            Assert.IsTrue(Desk.IsPersonalPostOpen);
        }

        [Test]
        public void ADoublePressOnALotGoesOutOnce_AlsoWhenAnEarlierReadHadFailed()
        {
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            _server.Refusal = "Busy.";
            Hint("lots");
            void Twice()
            {
                Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
                Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
            }
            Twice();
            Assert.AreEqual(1, _sent.Count);
            // The read that belongs to it fails too. Nobody waits any more.
            Follow();
            Twice();
            Assert.AreEqual(2, _sent.Count);
        }

        [Test]
        public void ALotThatIsDissolvedOnTheSecondPressGoesOut_AlsoWhileTheListIsReadAgain()
        {
            string one = Section(Finance, "lots")["rows"][0].Str("lot");
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            Desk.LotButtons("DISSOLVE")[0].onClick.Invoke();
            _server.Change($"{Finance}/lots");
            Desk.LotButtons("MERGE WITH 1 ALIKE")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent, "an act of one press waits for the list");
            Desk.LotButtons("CONFIRM DISSOLVE")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@inv/dissolve {one}" }, _sent);
            Assert.IsNotEmpty(Desk.LotButtons("SENT"));
        }

        [Test]
        public void ADoublePressOnCrystallizeMakesOneLot()
        {
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            Desk.TriggerCrystallizeForTests("metals", 6);
            Desk.TriggerCrystallizeForTests("metals", 6);
            Assert.AreEqual(1, _sent.Count(command => command.StartsWith("@inv/crystallize")));
            Follow();
            Desk.TriggerCrystallizeForTests("metals", 6);
            Assert.AreEqual(2, _sent.Count(command => command.StartsWith("@inv/crystallize")));
        }

        [Test]
        public void ALotThatAListingHoldsSaysWhyNothingCanBeDoneWithIt()
        {
            var held = RowWith("lots", "is_listed", true);
            OpenTrade(TradeTerminalTab.History);
            Press("Lots");
            Follow();
            StringAssert.Contains("A listing that sells it holds it.", Desk.LotsShown);
            StringAssert.Contains(held.Str("dissolve_blocked_text"), Desk.LotsShown);
            held.RemoveKey("is_listed");
            Hint("lots");
            StringAssert.Contains("Whether a listing holds it is unknown.", Desk.LotsShown);
        }

        [Test]
        public void APaymentAndAHoldAreInMinorUnits()
        {
            Assert.AreEqual(25050L, TacSimEconomyParsers.CreditsToMinorInt(250.5m));
            Assert.AreEqual("@econ/pay #12=#34 10000 asset=#801", TacSimEconomyParsers.FormatEconPayCommand("#12", "34", 100m, "#801"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatEconPayCommand("12", "34", 0m));
            Assert.AreEqual("@hold/place #12=50000 for=org:house_kestrel expires=ic:86400 dock retainer",
                TacSimEconomyParsers.FormatHoldPlaceCommand("12", 500m, "org:house_kestrel", "ic:86400", "dock retainer"));
        }
    }
}
