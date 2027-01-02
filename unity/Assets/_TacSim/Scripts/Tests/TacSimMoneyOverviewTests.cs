using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>What waits for the player, the card of the own account, the signatures and the debts. Numbers and names come from the sample, which is written anew.</summary>
    [TestFixture]
    internal sealed class TacSimMoneyOverviewTests
    {
        private static JsonNode Debt(string fields) => Like(SampleRow("obligations"), fields);
        private static JsonNode Request(string fields) => Like(SampleRow("approvals"), fields);
        private static bool Needs(JsonNode debt) => TacSimMoneyRows.NeedsPayer(debt, Look(Sample));
        private static TacSimKitTableRow DebtRow(JsonNode debt) => TacSimMoneyRows.Debt(debt, Look(Sample), withKind: false);
        private static TacSimKitTableRow Signature(JsonNode request, Action<TacSimMoneyLook> with = null)
        {
            var look = Look(Sample);
            with?.Invoke(look);
            return TacSimMoneyRows.Signature(request, look, withKind: false);
        }

        // ---- What waits for the player ----------------------------------------------------------------------------------

        [TestCase("{}", false, TestName = "a charge in good order")]
        [TestCase(@"{""missed_total"":3}", false, TestName = "one in good order that was missed before")]
        [TestCase(@"{""can_pay"":true}", true, TestName = "one that can be paid by hand")]
        [TestCase(@"{""status"":""grace""}", true, TestName = "one in grace")]
        [TestCase(@"{""status"":""delinquent"",""due"":null}", true, TestName = "one that is delinquent")]
        [TestCase(@"{""status"":""suspended"",""due"":null}", false, TestName = "one that is suspended")]
        [TestCase(@"{""repeats"":false,""missed_total"":1}", true, TestName = "a fine that was put back")]
        [TestCase(@"{""repeats"":false,""missed_total"":0}", false, TestName = "a single payment that was never missed")]
        [TestCase(@"{""amount_minor"":99900000}", true, TestName = "one that the account does not cover")]
        [TestCase(@"{""amount_minor"":99900000,""due"":null}", false, TestName = "one without a time is not said to be uncovered")]
        [TestCase(@"{""amount_minor"":99900000,""debit_account_id"":null}", false, TestName = "one of an account that is not told")]
        [TestCase(@"{""role"":""creditor"",""status"":""grace""}", false, TestName = "one that is owed to the player")]
        public void ADebt_NeedsThePlayer(string fields, bool needs) => Assert.AreEqual(needs, Needs(Debt(fields)));

        [Test]
        public void ARequest_IsIn_UntilThePlayerHasSigned()
        {
            string Group(string fields) => Says(TacSimMoneyRows.NeedsYou(Look(FrameWith("approvals", Request(fields)))).First(row => row.Group != null));
            StringAssert.StartsWith("Needs you | 2 · signatures, contracts, debts", Group("{}"), "the request and the offer");
            StringAssert.StartsWith("Needs you | 1 · ", Group(@"{""approved_by_you"":true}"));
            StringAssert.StartsWith("Needs you | 1 · ", Group(@"{""requested_by_you"":true}"));
            string Counts(int has) => $@"{{""accounts"":[{{""id"":47,""amount_minor"":1,""amount_text"":""0.01cr"",""approved_count"":{has},""needed_count"":2}}]}}";
            StringAssert.StartsWith("Needs you | 2 · ", Group(Counts(1)));
            StringAssert.StartsWith("Needs you | 1 · ", Group(Counts(2)), "it waits for the one who asked");
        }

        [TestCase("{}", true)]
        [TestCase(@"{""accepted_by_you"":true}", false)]
        [TestCase(@"{""state"":""draft""}", false)]
        [TestCase(@"{""state"":""active""}", false)]
        [TestCase(@"{""state"":""disputed"",""can_agree"":true}", true)]
        [TestCase(@"{""state"":""active"",""conditions"":[{""number"":0,""text"":""x"",""is_met"":false,""can_attest"":true}]}", true)]
        [TestCase(@"{""state"":""active"",""conditions"":[{""number"":0,""text"":""x"",""is_met"":true,""can_attest"":true}]}", false)]
        public void AContract_NeedsThePlayer(string fields, bool needs) => Assert.AreEqual(needs, TacSimContractRows.WantsPlayer(Like(Sample["contracts"]["rows"].AsArray().First(row => row.Str("state") == "offered"), fields)));

        /// <summary>By kind, and within a kind by the time that is left, then by name. Never by the amount.</summary>
        [Test]
        public void WhatWaits_StandsByItsTime_AndNotByItsAmount()
        {
            var frame = Sample;
            long now = frame.Long("now_utc");
            JsonNode One(long id, string name, long? left, long minor) => Request($@"{{""id"":{id},""expires_utc"":{(left == null ? "null" : (now + left).ToString())},""requested_by"":{{""kind"":""object"",""id"":""#9"",""name"":""{name}""}},""accounts"":[{{""id"":47,""amount_minor"":{minor},""amount_text"":""{minor}cr"",""approved_count"":0,""needed_count"":2}}]}}");
            frame["approvals"] = BookFeed.List(One(1, "Vale", 500, 1), One(2, "Zoe", 100, 2), One(3, "Ann", 500, 3), One(4, "Bea", null, 9_000_000));
            frame["obligations"] = BookFeed.List(Debt(@"{""id"":7,""can_pay"":true}"));
            CollectionAssert.AreEqual(new[] { "needs", "sign:2", "sign:3", "sign:1", "sign:4", "contract:18", "debt:7" }, TacSimMoneyRows.NeedsYou(Look(frame)).Select(row => row.Key));
        }

        [Test]
        public void NothingWaits_AndEachEmptyListSaysSo()
        {
            var frame = Sample;
            foreach (string list in new[] { "approvals", "contracts", "obligations" }) frame[list] = BookFeed.List();
            Assert.AreEqual("Needs you | nothing waits\nNo payment waits for your signature.\nYou are in no contract.\nYou owe nothing.", Says(TacSimMoneyRows.NeedsYou(Look(frame))));
            // One that has rows of which none waits says nothing.
            frame["obligations"] = BookFeed.List(Debt("{}"));
            Assert.AreEqual("Needs you | nothing waits\nNo payment waits for your signature.\nYou are in no contract.", Says(TacSimMoneyRows.NeedsYou(Look(frame))));
            // A list that was cut can have more, and one that nobody told is not empty.
            Set(frame["approvals"], @"{""total"":3,""truncated"":true}");
            frame["contracts"].RemoveKey("rows");
            string says = Says(TacSimMoneyRows.NeedsYou(Look(frame)));
            StringAssert.Contains("Signatures: 3 more not shown.", says);
            StringAssert.Contains($"Contracts: {TacSimFeedWords.UnknownList}", says);
            StringAssert.DoesNotContain("nothing waits", says);
        }

        // ---- The card ---------------------------------------------------------------------------------------------------

        private static string Charge(params JsonNode[] debts) => TacSimMoneyRows.TakenByItself(Look(FrameWith("obligations", debts)), SampleRow("accounts").Long("id").ToString());

        [Test]
        public void AChargeThatPaysItself_IsTheSoonest_OnEitherClock()
        {
            var frame = Sample;
            long ic = frame.Long("now_ic"), utc = frame.Long("now_utc");
            JsonNode One(long id, string clock, long at, string name) => Debt($@"{{""id"":{id},""due"":{{""clock"":""{clock}"",""at"":{at}}},""counterparty"":{{""kind"":""organization"",""id"":5,""name"":""{name}""}}}}");
            Assert.IsNull(Charge());
            Assert.IsNull(Charge(Debt(@"{""due"":null}")), "one without a time is not counted");
            Assert.AreEqual("5 cr to Stickney Yards for the berth is taken in 59 min (23.9 game hours)", Charge(Debt("{}")));
            // 24 h of the game are one real hour, so half a real hour is sooner.
            Assert.AreEqual("5 cr to Real for the berth is taken in 30 min, and 2 more", Charge(One(1, "ic", ic + 86_400, "Game"), One(2, "utc", utc + 1_800, "Real"), One(3, "ic", ic + 90_000, "Later"), Debt(@"{""id"":4,""due"":null}")));
            foreach (string other in new[] { @"{""is_personal"":false}", @"{""role"":""creditor""}", @"{""repeats"":false}", @"{""status"":""delinquent""}", @"{""debit_account_id"":47}" }) Assert.IsNull(Charge(Debt(other)), other);
            Assert.IsNotNull(Charge(Debt(@"{""status"":""grace""}")));
        }

        [Test]
        public void TheCard_HasTheOwnAccount_AndWhatIsSetAsideOnIt() => With(TacSimMoneySection.Overview, stage =>
        {
            var own = Row(stage, "accounts");
            string Words() => stage.Hud.MoneyOverview.CardWords.Replace('\u00a0', ' ');
            StringAssert.Contains(TacSimKitWords.Credits(own.Long("available_minor")), Words());
            StringAssert.Contains($"Set aside {TacSimKitWords.Credits(own.Long("held_minor"))}", Words());
            StringAssert.Contains($"In all {TacSimKitWords.Credits(own.Long("posted_minor"))}", Words());
            StringAssert.Contains("for Purser · the berth at Ceres 150 cr", Words());
            StringAssert.Contains("booking fee of works order 170 847 cr", Words(), "the fee of an order is for nobody else");
            StringAssert.DoesNotContain("more", Words());
            StringAssert.Contains("5 cr to Stickney Yards for the berth is taken in 59 min", Words());
            Assert.AreEqual(192f, TacSimMoneyOverview.CardHigh);
            float withCharge = stage.Hud.MoneyOverview.Card.sizeDelta.y;
            // Four holds are three and a link. One on another account does not stand there, also when the player only signs for it.
            foreach (string fields in new[] { @"{""id"":30}", @"{""id"":31}", @"{""id"":32,""account_id"":47,""is_personal"":false}" }) List(stage, "holds")["rows"].Add(Like(Row(stage, "holds"), fields));
            Only(stage, "obligations");
            Changed(stage, "holds", "obligations");
            StringAssert.Contains("1 more", Words());
            Assert.AreEqual(3, TacSimOnPage.Count(Words(), "for Purser") + TacSimOnPage.Count(Words(), "booking fee"));
            Assert.AreEqual(TacSimMoneyOverview.CardHigh, stage.Hud.MoneyOverview.Card.sizeDelta.y);
            Assert.Greater(withCharge, TacSimMoneyOverview.CardHigh + 20f);
        });

        /// <summary>Money is set aside by the account, and the list of what for did not come whole: that is no empty list.</summary>
        [Test]
        public void WhatIsSetAside_IsNotNothing_WhenItsListIsNotWhole() => With(TacSimMoneySection.Overview, stage =>
        {
            string Words() => stage.Hud.MoneyOverview.CardWords.Replace('\u00a0', ' ');
            StringAssert.DoesNotContain(TacSimMoneyRows.NoHold, Words());
            StringAssert.Contains(TacSimMoneyRows.NotAllRead, Words());
            Only(stage, "holds");
            Changed(stage, "holds");
            StringAssert.Contains(TacSimMoneyOverview.UnknownHold, Words(), "the account has some");
            StringAssert.DoesNotContain(TacSimMoneyRows.NoHold, Words());
            Set(Row(stage, "accounts"), @"{""held_minor"":0,""held_text"":""0.00cr""}");
            Changed(stage, "accounts");
            StringAssert.Contains(TacSimMoneyRows.NoHold, Words());
            // Four rows, and one that cannot be read: the link, and the line under it on the card.
            Only(stage, "holds", Enumerable.Range(20, 4).Select(id => Like(SampleRow("holds"), $@"{{""id"":{id}}}")).ToArray());
            List(stage, "holds")["record_unreadable"] = JsonNode.FromBool(true);
            Changed(stage, "holds");
            StringAssert.Contains("1 more", Words());
            StringAssert.Contains(TacSimMoneyRows.NotAllRead, Words());
            var card = stage.Hud.MoneyOverview.Card;
            var line = card.GetComponentsInChildren<Text>().Single(text => text.text.Replace('\u00a0', ' ') == TacSimMoneyRows.NotAllRead);
            Assert.LessOrEqual(TacSimOnPage.On(card, line.transform).yMax, TacSimMoneyOverview.CardHigh);
        }, stage =>
        {
            Only(stage, "holds");
            List(stage, "holds")["record_unreadable"] = JsonNode.FromBool(true);
        });

        [Test]
        public void TheOwnAccount_IsTheLowestOfCredits_ThatIsNotClosed()
        {
            JsonNode One(string fields) => Like(SampleRow("accounts"), fields);
            string Own(params JsonNode[] rows) => TacSimMoneyRows.OwnAccount(BookFeed.List(rows)) is { } own ? own.Str("id") : null;
            Assert.AreEqual("9", Own(One(@"{""id"":12}"), One(@"{""id"":9}"), One(@"{""id"":3,""status"":""closed""}"), One(@"{""id"":2,""instrument"":""scrip""}"), One(@"{""id"":1,""is_personal"":false}")));
            Assert.IsNull(Own(One(@"{""is_personal"":false}")));
            // The others are rows, also a second own one, and money of another kind has the words of the server.
            var frame = FrameWith("accounts", One("{}"), One(@"{""id"":90,""name"":""Purse"",""instrument"":""scrip"",""available_minor"":5,""available_text"":""5 scrip""}"), One(@"{""id"":91,""name"":""Cents"",""available_minor"":1845050,""available_text"":""18450.50cr"",""status"":""frozen""}"));
            string says = Says(TacSimMoneyRows.Overview(Look(frame)));
            StringAssert.Contains("Purse | your account | 5 scrip", says);
            StringAssert.Contains("Cents | your account · frozen | 18,450.50 cr", says);
            StringAssert.DoesNotContain("Captain | your account", says);
        }

        [Test]
        public void WithoutAnAccount_TheCardSaysSo_AndHasNoButton() => With(TacSimMoneySection.Overview, stage =>
        {
            Assert.AreEqual(TacSimMoneyOverview.NoCredits, stage.Hud.MoneyOverview.CardWords);
            Assert.IsFalse(Has(stage, TacSimMoneyOverview.PayId));
            Assert.Less(stage.Hud.MoneyOverview.Card.sizeDelta.y, 60f);
        }, stage => Only(stage, "accounts"));

        [Test]
        public void BeforeTheFirstAnswer_ThereIsNoCard_AndNoCount() => With(TacSimMoneySection.Overview, stage =>
        {
            Assert.IsFalse(stage.Hud.MoneyOverview.Card.gameObject.activeSelf);
            Assert.AreEqual(1, TacSimOnPage.Count(Page(stage), "Loading..."));
            Assert.AreEqual("[Overview]\nAccounts\nSignatures\nContracts\nDebts\nThings and loans\nVaults", stage.Hud.Money.Host.Side.Shown);
        }, stage => stage.Server.LatencyMs = 60_000);

        [Test]
        public void AnOldAnswer_LeavesTheRows_AndSwitchesEveryActOff() => With(TacSimMoneySection.Overview, stage =>
        {
            Assert.IsTrue(IsOn(stage, "sign:0:approve"));
            stage.Server.Refusal = "You're doing that too fast.";
            Changed(stage, "accounts", "approvals", "contracts", "holds", "obligations");
            Assert.AreEqual(1, TacSimOnPage.Count(Page(stage), "You're doing that too fast."));
            foreach (string id in new[] { "sign:0:approve", "sign:0:deny", "contract:18:accept" }) Assert.IsFalse(IsOn(stage, id), id);
            Assert.IsTrue(IsOn(stage, "contract:18:read"), "what the window does by itself goes on");
        });

        // ---- The sidebar ------------------------------------------------------------------------------------------------

        [Test]
        public void TheSidebar_CountsWhatTheListsHave_AndNothingThatNobodySaid() => With(TacSimMoneySection.Overview, stage =>
        {
            string Side() => stage.Hud.Money.Host.Side.Shown;
            Assert.AreEqual("[Overview]\nAccounts\nSignatures 1\nContracts 4\nDebts 1\nThings and loans\nVaults", Side());
            List(stage, "obligations")["rows"].Add(Like(Row(stage, "obligations"), @"{""id"":70,""role"":""creditor""}"));
            Set(List(stage, "approvals"), @"{""total"":51,""truncated"":true}");
            List(stage, "contracts")["record_unreadable"] = JsonNode.FromBool(true);
            Changed(stage, "obligations", "approvals", "contracts");
            Assert.AreEqual("[Overview]\nAccounts\nSignatures 51\nContracts\nDebts 1\nThings and loans\nVaults", Side());
            Set(List(stage, "obligations"), @"{""total"":60,""truncated"":true}");
            Changed(stage, "obligations");
            StringAssert.Contains("Debts\n", Side());
        });

        // ---- Signatures -------------------------------------------------------------------------------------------------

        [TestCase(1, 2, "It is the last signature, and it pays nothing: Purser gives the order again.")]
        [TestCase(0, 2, "1 more signature is needed after yours.")]
        [TestCase(0, 3, "2 more signatures are needed after yours.")]
        [TestCase(2, 2, "It needs no further signature.")]
        [TestCase(3, 2, "It needs no further signature.")]
        public void WithOneAccount_ItSaysHowManyAreMissing(int has, int needs, string says) =>
            Assert.AreEqual(says, TacSimMoneyRows.AfterSigning(Request($@"{{""accounts"":[{{""id"":47,""approved_count"":{has},""needed_count"":{needs}}}]}}")["accounts"].AsArray(), "Purser"));

        /// <summary>No field says for which of them the signature counts.</summary>
        [Test]
        public void WithTwoAccounts_OrUnknownCounts_ItNeverSaysThatItIsTheLast()
        {
            string Of(string accounts) => TacSimMoneyRows.AfterSigning(JsonNode.Parse(accounts).AsArray(), "Purser");
            string two = Of(@"[{""id"":47,""approved_count"":1,""needed_count"":2},{""id"":48,""approved_count"":0,""needed_count"":1}]");
            Assert.AreEqual("Your signature counts for the accounts that you may sign for. It pays nothing: Purser gives the order again.", two);
            Assert.AreEqual("It pays nothing: Purser gives the order again.", Of(@"[{""id"":47}]"));
        }

        [Test]
        public void ARequest_SaysWhoWantsWhat_AndForWhich()
        {
            string one = Says(Signature(Request("{}")));
            StringAssert.StartsWith("Purser asks for 12,500 cr from Larkline/root to Captain | 1 of 2 signatures · lapses in 23 h 57 min · of Larkline | Deny | Approve", one);
            string two = Says(Signature(Request(@"{""accounts"":[{""id"":47,""amount_minor"":100,""amount_text"":""1.00cr"",""approved_count"":1,""needed_count"":2},{""id"":99,""amount_minor"":50,""amount_text"":""0.50cr"",""approved_count"":0,""needed_count"":1}],""payees"":[{""kind"":""account"",""id"":43,""name"":""Captain""},{""kind"":""account"",""id"":98,""name"":""Captain""},{""kind"":""object"",""id"":""#4"",""name"":null}]}")));
            StringAssert.Contains("asks for 1 cr from Larkline/root and 0.50 cr from account #99 to Captain, Captain (#98) and somebody who is not named to you", two);
            StringAssert.Contains("Larkline/root 1 of 2 signatures, account #99 0 of 1 signatures", two);
        }

        [Test]
        public void NobodySignsForWhatWasNotKept_AndCanStillSayNo()
        {
            foreach (string lost in new[] { @"{""payees"":[]}", @"{""payees"":null}", @"{""accounts"":[{""id"":47,""amount_minor"":null,""amount_text"":null,""approved_count"":0,""needed_count"":2}]}", @"{""accounts"":null}" })
            {
                var acts = Signature(Request(lost)).Acts;
                Assert.IsFalse(acts.Single(act => act.Id == "sign:0:approve").IsOn, lost);
                Assert.AreEqual("The server did not say all of its terms.", acts.Single(act => act.Id == "sign:0:approve").Reason);
                Assert.IsTrue(acts.Single(act => act.Id == "sign:0:deny").IsOn, lost);
            }
            StringAssert.Contains("an amount that was not kept", Says(Signature(Request(@"{""accounts"":[{""id"":47,""amount_minor"":null,""amount_text"":null}]}"))));
        }

        [Test]
        public void TheOwnRequest_CannotBeSigned_AndASignedOneSaysSo()
        {
            var mine = Signature(Request(@"{""requested_by_you"":true}"));
            StringAssert.StartsWith("You ask for 12,500 cr", Says(mine));
            Assert.AreEqual((false, TacSimMoneyRows.OwnRequest), (mine.Acts[1].IsOn, mine.Acts[1].Reason));
            Assert.IsTrue(mine.Acts[0].IsOn, "it can be withdrawn by a no");
            var signed = Signature(Request(@"{""approved_by_you"":true}"));
            StringAssert.Contains(TacSimMoneyRows.HasSigned, Says(signed));
            CollectionAssert.AreEqual(new[] { "sign:0:deny" }, signed.Acts.Select(act => act.Id));
            // One with all that it needs waits for the one who asked, and can still be denied.
            const string full = @"{""accounts"":[{""id"":47,""amount_minor"":1,""amount_text"":""0.01cr"",""approved_count"":2,""needed_count"":2}]";
            var enough = Signature(Request(full + "}"));
            StringAssert.Contains("It has the signatures that it needs. Purser gives the order again.", Says(enough));
            CollectionAssert.AreEqual(new[] { "sign:0:deny", "sign:0:approve" }, enough.Acts.Select(act => act.Id));
            StringAssert.Contains($"{TacSimMoneyRows.HasSigned} {TacSimMoneyRows.EnoughSigned} Purser gives", Says(Signature(Request(full + @",""approved_by_you"":true}"))));
            StringAssert.Contains($"{TacSimMoneyRows.EnoughSigned} Give the order again.", Says(Signature(Request(full + @",""requested_by_you"":true}"))));
            // It stands behind the others, whenever it lapses.
            var look = Look(FrameWith("approvals", Request(@"{""id"":1,""approved_by_you"":true,""expires_utc"":1}"), Request(@"{""id"":2}")));
            CollectionAssert.AreEqual(new[] { "sign:2", "sign:1" }, TacSimMoneyRows.Signatures(look).Select(row => row.Key));
        }

        [Test]
        public void Approve_TakesTwoPresses_AndReadsSentInBothPlaces() => With(TacSimMoneySection.Overview, stage =>
        {
            Press(stage, "sign:0:approve");
            CollectionAssert.IsEmpty(Sent(stage));
            StringAssert.Contains("Press again to send: signs for 12,500 cr from Larkline/root to Captain. It is the last signature, and it pays nothing: Purser gives the order again.", Page(stage));
            Assert.AreEqual(TacSimKitKind.Destructive, ButtonOf(stage, "sign:0:deny").Kind);
            stage.Server.Silent = true;
            Press(stage, "sign:0:approve");
            CollectionAssert.AreEqual(new[] { "@econ/approve #0" }, Sent(stage));
            Assert.AreEqual(TacSimKitState.Sent, ButtonOf(stage, "sign:0:approve").State);
            stage.Hud.OpenMoney(TacSimMoneySection.Signatures);
            stage.Pass(50);
            Assert.AreEqual(TacSimKitState.Sent, ButtonOf(stage, "sign:0:approve").State, "the same act in its section");
        });

        [Test]
        public void Deny_NamesWhatItEnds() => With(TacSimMoneySection.Signatures, stage =>
        {
            Press(stage, "sign:0:deny");
            StringAssert.DoesNotContain("last signature", Page(stage));
            StringAssert.Contains("Confirm deny", Page(stage));
            After(stage, 10f);
            Twice(stage, "sign:0:deny", "ends the request for 12,500 cr from Larkline/root to Captain", "@econ/deny #0");
        });

        // ---- Debts ------------------------------------------------------------------------------------------------------

        /// <summary>The server says of each debt outside of the player's own list that the player does not owe it, and that is nonsense beside one.</summary>
        [Test]
        public void TheServersWordsOnOwnDebts_StandBesideNoOther()
        {
            const string nonsense = @"""pay_blocked_text"":""You owe no debt #52; +debts lists yours.""";
            string Org(string more) => DebtRow(Debt($@"{{{nonsense},""is_personal"":false,""organization_id"":30,""organization_name"":""Larkline""{more}}}")).Under;
            Assert.AreEqual("It is taken from the account of Larkline when it falls due.", Org(@",""status"":""grace"""));
            Assert.AreEqual(TacSimMoneyRows.NotByHand, Org(@",""status"":""delinquent"",""due"":null"));
            Assert.AreEqual("It is taken from your account when it falls due.", DebtRow(Debt($@"{{{nonsense},""repeats"":false,""cause"":""contract""}}")).Under, "one payment of a contract");
            Assert.AreEqual(TacSimMoneyRows.NotByHand, DebtRow(Debt($@"{{{nonsense},""repeats"":false,""due"":null}}")).Under);
            Assert.IsNull(DebtRow(Debt($@"{{{nonsense},""role"":""creditor""}}")).Under);
            string own = SampleRow("obligations").Str("pay_blocked_text");
            Assert.AreEqual(own, DebtRow(Debt("{}")).Under);
            Assert.AreEqual("No.", DebtRow(Debt(@"{""repeats"":false,""in_debts"":true,""pay_blocked_text"":""No.""}")).Under);
            Assert.IsNull(DebtRow(Debt(@"{""can_pay"":true}")).Under);
            Assert.AreEqual(TacSim.Net.PortGateButton.NotSaid, TacSimMoneyRows.WhyNoPay(JsonNode.Parse(@"{""role"":""debtor"",""is_personal"":true,""repeats"":true}")));
        }

        [TestCase(@"{}", "every hour (game day)")]
        [TestCase(@"{""repeat_ic_secs"":604800}", "every 7 h 00 min (7 game days)")]
        [TestCase(@"{""repeat_ic_secs"":null,""repeat_utc_secs"":86400}", "every real day")]
        [TestCase(@"{""repeat_ic_secs"":null,""repeat_utc_secs"":172800}", "every 2 d 0 h, in real time")]
        [TestCase(@"{""repeat_ic_secs"":null,""repeat_utc_secs"":null}", "again and again, how often is unknown")]
        [TestCase(@"{""repeats"":false}", null)]
        public void ARate_IsInThePlayersOwnTime(string fields, string says) => Assert.AreEqual(says, TacSimMoneyRows.Rate(Debt(fields)));

        [Test]
        public void ADebt_SaysItsState_AndNothingThatNobodyTold()
        {
            StringAssert.StartsWith("5 cr to Stickney Yards for the berth | every hour (game day) · next in 59 min (23.9 game hours) · debt #52", Says(DebtRow(Debt("{}"))));
            string grace = Says(DebtRow(Debt($@"{{""status"":""grace"",""grace_missed"":2,""grace_deadline"":{{""clock"":""ic"",""at"":{Sample.Long("now_ic") + 172_800}}}}}")));
            StringAssert.Contains("2 payments missed · the grace ends in 2 h 00 min (2.0 game days)", grace);
            StringAssert.Contains("in grace", grace);
            StringAssert.Contains("3 payments missed in all", Says(DebtRow(Debt(@"{""missed_total"":3}"))));
            StringAssert.Contains("somebody who is not named to you", Says(DebtRow(Debt(@"{""counterparty"":null}"))));
            StringAssert.DoesNotContain("due", Says(DebtRow(Debt(@"{""repeats"":false,""can_pay"":true,""due"":null}"))));
            string bare = Says(DebtRow(JsonNode.Parse("{}")));
            StringAssert.StartsWith("unknown to unknown for unknown", bare);
            StringAssert.Contains("when it is due is unknown", bare);
            StringAssert.DoesNotContain("0", bare);
        }

        [Test]
        public void WhatIsOwedToThePlayer_HasItsThreeActs() => With(TacSimMoneySection.Debts, stage =>
        {
            StringAssert.Contains("You owe", Page(stage));
            StringAssert.Contains("Owed to you", Page(stage));
            Assert.IsFalse(Has(stage, "debt:63:pay"));
            Twice(stage, "debt:63:advance", "makes one payment of 12 cr fall due", "@obligation/advance #63");
            Assert.IsFalse(IsOn(stage, "debt:63:reinstate"));
            StringAssert.Contains("It runs.", Page(stage));
            Twice(stage, "debt:63:cancel", "forgives the debt of 12 cr", "@obligation/cancel #63");
        }, stage => List(stage, "obligations")["rows"].Add(Like(Row(stage, "obligations"), @"{""id"":63,""role"":""creditor"",""status"":""suspended"",""amount_minor"":1200,""amount_text"":""12.00cr"",""can_advance"":true,""can_cancel"":true,""can_reinstate"":false,""reinstate_blocked_text"":""It runs.""}")));

        /// <summary>Without a row that has an act, the figure of an account has its room all the same.</summary>
        [Test]
        public void TheFigureOfAnotherAccount_StandsInTheList_AlsoWhenNothingWaits() => With(TacSimMoneySection.Overview, stage =>
        {
            StringAssert.Contains("nothing waits", Page(stage));
            var list = (RectTransform)stage.Hud.Money.Body.GetComponentsInChildren<Transform>().First(one => one.name == TacSimMoneyOverview.ListName);
            var figure = list.GetComponentsInChildren<Text>().Single(text => text.text.Replace('\u00a0', ' ') == "50,000 cr");
            Assert.LessOrEqual(TacSimOnPage.On(list, figure.transform).xMax, list.sizeDelta.x);
        }, stage =>
        {
            foreach (string section in new[] { "approvals", "contracts", "obligations" }) Only(stage, section);
        });

        [Test]
        public void PaymentsThatStoppedAreTakenAgain() => With(TacSimMoneySection.Debts, stage =>
            Twice(stage, "debt:63:reinstate", "takes payments of 12 cr again, without those that were missed", "@obligation/reinstate #63"),
            stage => List(stage, "obligations")["rows"].Add(Like(Row(stage, "obligations"), @"{""id"":63,""role"":""creditor"",""status"":""delinquent"",""amount_minor"":1200,""amount_text"":""12.00cr"",""can_reinstate"":true,""reinstate_blocked_text"":null}")));

        [Test]
        public void ADebtIsPaidWithItsPrice_FromTheOverviewToo() => With(TacSimMoneySection.Overview, stage =>
        {
            StringAssert.Contains("Pay now | 2.50 cr", Page(stage).Replace("\n", " | "));
            Twice(stage, "debt:0:pay", "pays 2.50 cr to Stickney Yards for a fine", "+debts/pay 0");
        }, stage => Only(stage, "obligations", Like(Row(stage, "obligations"), @"{""id"":0,""cause"":""fine"",""repeats"":false,""can_pay"":true,""in_debts"":true,""amount_minor"":250,""amount_text"":""2.50cr""}")));

        [Test]
        public void EmptyLists_SayIt()
        {
            With(TacSimMoneySection.Debts, stage => StringAssert.Contains(TacSimMoneyRows.NoDebts, Page(stage)), stage => Only(stage, "obligations"));
            With(TacSimMoneySection.Signatures, stage => StringAssert.Contains(TacSimMoneyRows.NoSignature, Page(stage)), stage => Only(stage, "approvals"));
        }

        /// <summary>From the overview to the section, and the links of the card.</summary>
        [Test]
        public void EachWay_LeadsToItsSection() => With(TacSimMoneySection.Overview, stage =>
        {
            void Leads(Action way, string section)
            {
                stage.Hud.OpenMoney(TacSimMoneySection.Overview);
                stage.Pass(ScreenStage.SettleMs);
                ScreenStage.AMoment();
                way();
                stage.Pass(50);
                Assert.AreEqual(section, stage.Hud.Money.OpenSection);
            }
            Leads(() => stage.PressAct("contract:18:read"), "Contracts");
            Assert.AreEqual("18", stage.Hud.MoneyContracts.Open);
            Leads(() => stage.PressAct("contract:18:read"), "Contracts");
            Assert.AreEqual("18", stage.Hud.MoneyContracts.Open, "it stays open the second time");
            Leads(() => stage.PressAct(TacSimMoneyOverview.AsideId), "Accounts");
            Assert.IsTrue(stage.Hud.MoneyAccounts.Form.IsAside);
            Leads(() => stage.PressAct(TacSimMoneyOverview.PayId), "Accounts");
            Assert.IsFalse(stage.Hud.MoneyAccounts.Form.IsAside);
            Leads(() => stage.PressNamed(TacSimPagePen.LinkName), "Debts");
            CollectionAssert.IsEmpty(Sent(stage));
        });

        [Test]
        public void WhatIsSaidAgainstAnAct_StandsUnderItsRow() => With(TacSimMoneySection.Overview, stage =>
        {
            stage.Server.Silent = true;
            Press(stage, "sign:0:approve");
            Press(stage, "sign:0:approve");
            stage.Hud.Money.Hear(TacSimLogLine.OfServer("error", "It lapsed.", "It lapsed."));
            StringAssert.Contains("It lapsed.", stage.Hud.MoneyOverview.List.Table.Shown.Single(row => row.StartsWith("Signature")));
        });
    }
}
