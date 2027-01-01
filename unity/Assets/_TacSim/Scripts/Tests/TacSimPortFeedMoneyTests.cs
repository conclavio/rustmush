using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The accounts, signatures, debts and contracts on the feeds, in a whole client that talks to the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string TreasuryAsk = @"port.finance {""sections"":[""obligations"",""accounts"",""approvals"",""holds"",""contracts""]}";

        private void OpenTreasury()
        {
            OpenTrade(TradeTerminalTab.History);
            Press("Treasury");
            Follow();
        }

        private void PressDesk(string label, int index = 0) => Desk.TreasuryButtons(label).ElementAt(index).onClick.Invoke();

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
        public void APaymentAndAHoldAreInMinorUnits()
        {
            Assert.AreEqual(25050L, TacSimEconomyParsers.CreditsToMinorInt(250.5m));
            Assert.AreEqual("@econ/pay #12=#34 10000 asset=#801", TacSimEconomyParsers.FormatEconPayCommand("#12", "34", 100m, "#801"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatEconPayCommand("12", "34", 0m));
            Assert.AreEqual("@hold/place #12=50000 for=org:house_kestrel expires=ic:86400 dock retainer",
                TacSimEconomyParsers.FormatHoldPlaceCommand("12", 500m, "org:house_kestrel", "ic:86400", "dock retainer"));
        }

        [Test]
        public void ADebtNamesItsAmount_AndACommandGoesOutOnlyWhereTheServerTakesOne()
        {
            var forThem = BookFeed.Debt(61, 5000, "Ceres Freeport");
            forThem["is_personal"] = JsonNode.FromBool(false);
            var toMe = BookFeed.Debt(62, 5000, "Ceres Freeport");
            toMe["role"] = JsonNode.FromString("creditor");
            var unsaid = BookFeed.Debt(63, 5000, "Ceres Freeport");
            unsaid.RemoveKey("amount_text");
            foreach (var debt in new[] { BookFeed.Debt(14, 25000, "Ceres Freeport", "delinquent"), forThem, toMe, unsaid })
                Section("port.finance", "obligations")["rows"].Add(debt);
            OpenTrade(TradeTerminalTab.History);
            Assert.AreEqual(3, Desk.ParsedDebtCount);
            // The berth's rent is taken by itself, and the server says so.
            string rent = Section("port.finance", "obligations")["rows"].AsArray()[0].Str("id");
            StringAssert.Contains($"[DUE] Debt #{rent} · 5.00cr to Stickney Yards — #{rent} is taken from your account when it falls due.", Words($"DebtCard_{rent}"));
            Assert.IsFalse(Button($"DebtCard_{rent}", "PAY NOW").interactable);
            StringAssert.Contains("unknown to Ceres Freeport — The server did not say how much it is.", Words("DebtCard_63"));
            Assert.IsFalse(Button("DebtCard_63", "PAY NOW").interactable);
            StringAssert.Contains("[DELINQUENT] Debt #14 · 250.00cr", Words("DebtCard_14"));
            Button("DebtCard_14", "PAY NOW").onClick.Invoke();
            StringAssert.Contains("Press again to pay 250.00cr for debt #14.", Words("HistoryViewport"));
            Button("DebtCard_14", "CONFIRM PAY").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+debts/pay 14" }, _sent);
            Assert.IsFalse(Button("DebtCard_14", "SENT").interactable);
        }
    }
}
