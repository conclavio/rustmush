using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The accounts, the money set aside, and the form that pays and sets aside.</summary>
    [TestFixture]
    internal sealed class TacSimMoneyAccountsTests
    {
        private const string Ops = @"{""id"":48,""name"":""Larkline/ops"",""may_spend"":true,""is_personal"":false,""organization_id"":30,""organization_name"":""Larkline""}";
        private static TacSimPayForm Form(ScreenStage stage) => stage.Hud.MoneyAccounts.Form;

        private static void Pays(Action<ScreenStage> check, Action<ScreenStage> before = null) => With(TacSimMoneySection.Accounts, check, stage =>
        {
            List(stage, "accounts")["rows"].Add(Like(Row(stage, "accounts", 1), Ops));
            before?.Invoke(stage);
        });

        private static void Fill(ScreenStage stage, string from, string to, string amount)
        {
            Form(stage).From.Pick(from);
            Form(stage).To.Pick(to);
            Form(stage).Amount.Input.text = amount;
            stage.Pass(50);
        }

        private static string Why(ScreenStage stage) => ButtonOf(stage, Form(stage).IsAside ? "aside" : "pay").Line;

        // ---- The list ---------------------------------------------------------------------------------------------------

        [Test]
        public void AnAccount_HasItsFigures_AndWhoseItIs() => With(TacSimMoneySection.Accounts, stage =>
        {
            var rows = stage.Hud.MoneyAccounts.List.Table.Shown.Select(row => row.Replace('\u00a0', ' ')).ToList();
            StringAssert.Contains("23,493 cr to spend · 997 cr set aside · 24,490 cr in all | Your account, #43", rows[0]);
            StringAssert.Contains("Account of Larkline, #47 | You may not pay from it.", rows[1]);
            foreach (var (id, command) in new[] { ("history:43", "@econ/history #43"), ("rule:47", "@account/show #47") })
            {
                stage.Server.Commands.Clear();
                Press(stage, id);
                CollectionAssert.AreEqual(new[] { command }, Sent(stage));
                StringAssert.Contains(TacSimMoneyRows.InTheLog, Page(stage));
            }
        });

        [Test]
        public void AnAccountThatIsNotActive_SaysItsState_AndPaysNothing()
        {
            var accounts = BookFeed.List(Like(SampleRow("accounts"), @"{""status"":""frozen""}"), Like(SampleRow("accounts"), @"{""id"":5,""status"":""closing""}"));
            StringAssert.Contains("frozen", Says(TacSimMoneyRows.Account(accounts["rows"][0], Look(Sample))));
            CollectionAssert.IsEmpty(TacSimPayActs.From(accounts));
            Assert.AreEqual(TacSimMoneyOverview.NoSpending, TacSimPayActs.Pay(accounts, new TacSimPayment()).Reason);
            Assert.AreEqual(TacSimMoneyOverview.NoSpending, TacSimPayActs.SetAside(accounts, new TacSimPayment()).Reason);
        }

        private static TacSimKitTableRow Hold(string fields, params JsonNode[] moreAccounts)
        {
            var frame = Sample;
            foreach (var account in moreAccounts) frame["accounts"]["rows"].Add(account);
            return TacSimMoneyRows.Hold(Like(SampleRow("holds"), fields), Look(frame));
        }

        private const string ForThePlayer = @"{""id"":9,""role"":""payee"",""account_id"":null,""can_release"":false,""release_blocked_text"":""unauthorized"",""can_capture"":true,""capture_blocked_text"":null}";

        [Test]
        public void MoneyForThePlayer_IsTaken_IntoOneAccount_OrIntoOneThatIsPicked()
        {
            var one = Hold(ForThePlayer);
            Assert.AreEqual(("Take it", "@hold/capture #9=#43 15000", "takes 150 cr into Captain (#43)"), (one.Acts.Single().Label, one.Acts.Single().Command, one.Acts.Single().Names));
            StringAssert.Contains("for you · the berth at Ceres", Says(one));
            var frame = Sample;
            frame["accounts"]["rows"].Add(Like(SampleRow("accounts"), @"{""id"":51,""name"":""Purse""}"));
            var look = Look(frame);
            var two = TacSimMoneyRows.Hold(Like(SampleRow("holds"), ForThePlayer), look);
            Assert.IsNotNull(two.Acts.Single().Local);
            CollectionAssert.AreEqual(new[] { "@hold/capture #9=#43 15000", "@hold/capture #9=#51 15000" }, look.Choices["hold:9:take"].Acts.Select(act => act.Command));
            var none = TacSimMoneyRows.Hold(Like(SampleRow("holds"), ForThePlayer), Look(FrameWith("accounts", SampleRow("accounts", 1))));
            Assert.AreEqual(TacSimMoneyRows.NoIntoAccount, none.Acts.Single().Reason);
        }

        [Test]
        public void TheWordUnauthorized_IsNeverShown()
        {
            var placed = Hold("{}");
            CollectionAssert.AreEqual(new[] { "hold:16:release" }, placed.Acts.Select(act => act.Id));
            StringAssert.DoesNotContain("unauthorized", Says(placed));
            StringAssert.DoesNotContain("unauthorized", Says(Hold(ForThePlayer)));
        }

        [Test]
        public void MoneyInAContract_IsALink_AndHasNoButton()
        {
            string open = null;
            var look = Look(Sample);
            look.Open = (section, id) => open = $"{section} {id}";
            var row = TacSimMoneyRows.Hold(Like(SampleRow("holds"), @"{""purpose"":""contract"",""contract_id"":18,""reason"":null,""beneficiary"":null}"), look);
            CollectionAssert.IsEmpty(row.Acts);
            Assert.AreEqual("held for the contract Letters to Ceres", row.Cells[1].Parts.Single().Words);
            row.Cells[1].Parts.Single().Open();
            Assert.AreEqual("Contracts 18", open);
            string hidden = Says(Hold(@"{""purpose"":null,""contract_id"":null,""reason"":null,""beneficiary"":null}"));
            StringAssert.Contains(TacSimMoneyRows.HiddenContract, hidden);
            StringAssert.DoesNotContain("escrow", hidden);
        }

        [Test]
        public void AHold_SaysWhenItGoesBack_AndOnWhichAccount()
        {
            StringAssert.Contains("goes back by itself in 1 h 00 min (1.0 game days)", Says(Hold($@"{{""expires"":{{""clock"":""ic"",""at"":{Sample.Long("now_ic") + 86_400}}}}}")));
            StringAssert.Contains("on Larkline/root", Says(Hold(@"{""account_id"":47,""is_personal"":false}")));
            StringAssert.DoesNotContain("on Captain", Says(Hold("{}")));
        }

        [Test]
        public void MoneyIsReleased_OnTheSecondPress() => With(TacSimMoneySection.Accounts, stage =>
        {
            Twice(stage, "hold:16:release", "gives 150 cr back to Captain (#43)", "@hold/release #16");
            Assert.IsFalse(IsOn(stage, "hold:12:release"));
            StringAssert.Contains(Row(stage, "holds", 1).Str("release_blocked_text"), Page(stage));
        });

        /// <summary>The pick in the list is the first press, and the button of the row is the second.</summary>
        [Test]
        public void TakeIt_WithTwoAccounts_OpensAList() => With(TacSimMoneySection.Accounts, stage =>
        {
            Press(stage, "hold:9:take");
            Assert.IsTrue(stage.Hud.MoneyAccounts.Menu.Menu.IsOpen);
            ScreenStage.AMoment();
            stage.PressNamed($"{TacSimMoneyAccounts.MenuName}_hold:9:take:51");
            stage.Pass(50);
            CollectionAssert.IsEmpty(Sent(stage));
            StringAssert.Contains("Press again to send: takes 150 cr into Purse (#51)", Page(stage));
            Press(stage, "hold:9:take:51");
            CollectionAssert.AreEqual(new[] { "@hold/capture #9=#51 15000" }, Sent(stage));
        }, stage =>
        {
            List(stage, "accounts")["rows"].Add(Like(Row(stage, "accounts"), @"{""id"":51,""name"":""Purse""}"));
            Only(stage, "holds", Like(Row(stage, "holds"), ForThePlayer));
        });

        // ---- To pay -----------------------------------------------------------------------------------------------------

        [Test]
        public void APayment_NamesBothAccounts_AndASecondOneAsksAgain() => Pays(stage =>
        {
            Fill(stage, "43", "47", "150");
            Press(stage, "pay");
            StringAssert.Contains("Press again to send: pays 150 cr from Captain (#43) into Larkline/root (#47)", Page(stage));
            Form(stage).Amount.Input.text = "150.5";
            Press(stage, "pay");
            CollectionAssert.IsEmpty(Sent(stage), "another sum is another act");
            StringAssert.Contains("Pay 150.50 cr into account #47", Page(stage) + ButtonOf(stage, "pay").Label);
            Press(stage, "pay");
            CollectionAssert.AreEqual(new[] { "@econ/pay #43=#47 15050" }, Sent(stage));
        });

        [TestCase("0.5", "@econ/pay #43=#77 50")]
        [TestCase("1.234", null)]
        [TestCase("0", null)]
        [TestCase("-5", null)]
        [TestCase("ten", null)]
        public void AnAmount_IsInCredits(string typed, string command) =>
            Assert.AreEqual(command, TacSimPayActs.Pay(Sample["accounts"], new TacSimPayment { From = "43", To = "type", ToTyped = "#77", Amount = typed }).Command);

        [Test]
        public void TheForm_SaysWhatIsMissing()
        {
            string Why(TacSimPayment form) => TacSimPayActs.Pay(Sample["accounts"], form).Reason;
            Assert.AreEqual(TacSimPayActs.PickFrom, Why(new TacSimPayment()));
            Assert.AreEqual(TacSimPayActs.PickBoth, Why(new TacSimPayment { From = "43" }));
            Assert.AreEqual(TacSimPayActs.PickBoth, Why(new TacSimPayment { From = "43", To = "47" }));
            Assert.AreEqual(TacSimAccountPicks.NoAmount, Why(new TacSimPayment { From = "43", To = "47", Amount = "x" }));
            Assert.AreEqual(TacSimPayActs.NoNumber, Why(new TacSimPayment { From = "43", To = "type", ToTyped = "Bob", Amount = "5" }));
            Assert.AreEqual(TacSimPayActs.SameTwice, Why(new TacSimPayment { From = "43", To = "type", ToTyped = "43", Amount = "5" }));
            Assert.AreEqual(TacSimPayActs.PickFrom, Why(new TacSimPayment { From = "47", To = "43", Amount = "5" }), "one that the player may not use");
        }

        [Test]
        public void MoneyOfAnotherKind_GoesInItsOwnSmallestUnit()
        {
            var accounts = BookFeed.List(Like(SampleRow("accounts"), @"{""id"":5,""instrument"":""scrip""}"), Like(SampleRow("accounts"), @"{""id"":6,""instrument"":""scrip""}"), SampleRow("accounts"));
            var act = TacSimPayActs.Pay(accounts, new TacSimPayment { From = "5", To = "6", Amount = "7" });
            Assert.AreEqual(("@econ/pay #5=#6 7", "Pay 7 of scrip into account #6"), (act.Command, act.Label));
            CollectionAssert.AreEqual(new[] { "6", "type" }, TacSimPayActs.ToPicks(accounts, "5").SelectMany(group => group.Rows).Select(pick => pick.Id));
            Assert.IsNull(TacSimPayActs.Pay(accounts, new TacSimPayment { From = "5", To = "6", Amount = "7.5" }).Command);
        }

        /// <summary>One alone is filled in. The payment takes accounts, and so no person is offered.</summary>
        [Test]
        public void TheBoxes_OfferAccounts_AndNobody() => With(TacSimMoneySection.Accounts, stage =>
        {
            Assert.AreEqual("43", Form(stage).From.Id);
            stage.PressNamed($"{TacSimPayForm.ToName}_Box");
            stage.Pass(50);
            StringAssert.Contains("Larkline/root", Form(stage).To.Picker.Shown);
            StringAssert.Contains(TacSimAccountPicks.TypeWords, Form(stage).To.Picker.Shown);
            StringAssert.DoesNotContain("Bob", Form(stage).To.Picker.Shown);
            Assert.IsTrue(stage.Hud.Money.Leaves(), "Esc closes the list first");
            Assert.IsFalse(stage.Hud.Money.Leaves());
        });

        [Test]
        public void AThingGoesWithThePayment_AndIsAskedForOnlyThen() => Pays(stage =>
        {
            CollectionAssert.IsEmpty(stage.Server.Asked);
            Fill(stage, "43", "47", "5");
            stage.PressNamed(TacSimPagePen.LinkName);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { @"port.finance {""sections"":[""assets""]}" }, stage.Server.Asked);
            Form(stage).Thing.Pick("#5");
            stage.Pass(50);
            Twice(stage, "pay", "pays 5 cr from Captain (#43) into Larkline/root (#47), and hands over the lamp (#5) with it", "@econ/pay #43=#47 500 asset=#5");
        }, stage => Only(stage, "assets", Things().ToArray()));

        private static JsonNode[] Things()
        {
            var thing = RecordedPortServer.Sample("port_finance_assets.json")["assets"]["rows"][0];
            const string free = @"""encumbrance_count"":0,""encumbrances"":[],""stolen"":null,""assignment"":null";
            return new[]
            {
                thing, Like(thing, $@"{{""object_id"":""#5"",""object_name"":""lamp"",{free}}}"), Like(thing, $@"{{""object_id"":""#6"",""object_name"":""seal"",{free},""is_personal"":false,""owner"":{{""kind"":""organization"",""id"":30,""name"":""Larkline""}}}}"),
                Like(thing, $@"{{""object_id"":""#7"",""object_name"":""ice"",{free},""is_frozen"":true}}"), Like(thing, $@"{{""object_id"":""#8"",""object_name"":""veiled"",{free},""encumbrances"":null}}"), Like(thing, $@"{{""object_id"":""#9"",""object_name"":""other"",{free},""is_personal"":false,""owner"":{{""kind"":""organization"",""id"":31,""name"":""Kasei""}}}}"),
            };
        }

        /// <summary>The server takes only a thing of the owner of the account.</summary>
        [Test]
        public void AThing_HasToBeOfTheOwnerOfTheAccount()
        {
            var assets = BookFeed.List(Things());
            string Offers(JsonNode account) => string.Join(" ", TacSimPayActs.ThingPicks(assets, account).SelectMany(group => group.Rows).Select(pick => pick.Id));
            Assert.AreEqual("none #5", Offers(SampleRow("accounts")));
            Assert.AreEqual("none #6", Offers(SampleRow("accounts", 1)));
            Assert.AreEqual("none", Offers(null));
        }

        [Test]
        public void AnotherAccount_DropsTheThing() => Pays(stage =>
        {
            Fill(stage, "43", "47", "5");
            stage.PressNamed(TacSimPagePen.LinkName);
            stage.Pass(ScreenStage.SettleMs);
            Form(stage).Thing.Pick("#5");
            Form(stage).From.Pick("48");
            stage.Pass(50);
            StringAssert.DoesNotContain("lamp", Form(stage).Thing.Shown);
            Twice(stage, "pay", "pays 5 cr from Larkline/ops (#48) into Larkline/root (#47)", "@econ/pay #48=#47 500");
        }, stage => Only(stage, "assets", Things().ToArray()));

        // ---- To set aside -----------------------------------------------------------------------------------------------

        [Test]
        public void MoneyIsSetAside_ForSomebodyInTheRoom() => Pays(stage =>
        {
            Form(stage).From.Pick("43");
            stage.PressNamed($"{TacSimPayForm.SegmentsName}_aside");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { @"party {""sections"":[""parties""]}" }, stage.Server.Asked, "the party is asked for with this form alone");
            stage.PressNamed($"{TacSimPayForm.WhomName}_Box");
            stage.Pass(50);
            foreach (string one in new[] { "Nobody", "Bob", "Carol", "Larkline", TacSimAccountPicks.TypeWords }) StringAssert.Contains(one, Form(stage).Whom.Picker.Shown);
            stage.Hud.Money.Leaves();
            Form(stage).Whom.Pick("#3");
            Form(stage).Amount.Input.text = "150";
            Form(stage).Reason.Input.text = "the berth  at Ceres";
            stage.Pass(50);
            Twice(stage, "aside", "sets 150 cr aside on Captain (#43) for Bob: \"the berth at Ceres\"", "@hold/place #43=15000 for=#3 the berth at Ceres");
        });

        [TestCase("none", "", "", "@hold/place #43=500")]
        [TestCase("org:30", "", "rent", "@hold/place #43=500 for=org:30 rent")]
        [TestCase("type", "12", "", "@hold/place #43=500 for=#12")]
        [TestCase("type", "org:house_kestrel", "", "@hold/place #43=500 for=org:house_kestrel")]
        [TestCase("type", "Bob", "", null)]
        [TestCase("none", "", "for=me", null)]
        [TestCase("none", "", "a berth expires=5", null)]
        [TestCase("none", "", "it is for=", null)]
        public void WhatIsSetAside_GoesAsTheServerTakesIt(string whom, string typed, string reason, string command) =>
            Assert.AreEqual(command, TacSimPayActs.SetAside(Sample["accounts"], new TacSimPayment { From = "43", Whom = whom, ToTyped = typed, Amount = "5", Reason = reason }).Command);

        [Test]
        public void AnOptionInTheReason_SaysWhy()
        {
            Assert.AreEqual(TacSimPayActs.NoOption, TacSimPayActs.SetAside(Sample["accounts"], new TacSimPayment { From = "43", Whom = "none", Amount = "5", Reason = "x for=me" }).Reason);
            Assert.AreEqual(TacSimPayActs.NoWhom, TacSimPayActs.SetAside(Sample["accounts"], new TacSimPayment { From = "43" }).Reason);
        }

        // ---- What comes back --------------------------------------------------------------------------------------------

        /// <summary>The second press. The server answers it before the accounts are read anew.</summary>
        private static void Send(ScreenStage stage, string id)
        {
            ScreenStage.AMoment();
            stage.PressAct(id);
        }

        private const string Wants = "Approval required: request #1. Nothing has moved.";

        [Test]
        public void APaymentThatWantsSignatures_KeepsTheForm_AndSaysSo() => Pays(stage =>
        {
            Fill(stage, "48", "43", "12500");
            Press(stage, "pay");
            Send(stage, "pay");
            stage.Game.SimulateServerSystemLineForTests(Wants);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains(TacSimMoneyState.WaitsForSignatures, Page(stage));
            Assert.AreEqual("12500", Form(stage).Amount.Input.text);
            // Another sum is not the payment that waits.
            Form(stage).Amount.Input.text = "5";
            stage.Pass(50);
            StringAssert.DoesNotContain(TacSimMoneyState.WaitsForSignatures, Page(stage));
        });

        [Test]
        public void TheSameLine_AboutAnotherAct_SaysNothingHere() => Pays(stage =>
        {
            Fill(stage, "48", "43", "5");
            Press(stage, "hold:16:release");
            Send(stage, "hold:16:release");
            stage.Game.SimulateServerSystemLineForTests(Wants);
            stage.Pass(50);
            StringAssert.DoesNotContain(TacSimMoneyState.WaitsForSignatures, Page(stage));
            // Long after the payment it is about a line that the player typed.
            Press(stage, "pay");
            Press(stage, "pay");
            stage.Pass(ScreenStage.SettleMs);
            After(stage, TacSimMoneyState.AnswersWithin + 1f);
            stage.Game.SimulateServerSystemLineForTests(Wants);
            stage.Pass(50);
            StringAssert.DoesNotContain(TacSimMoneyState.WaitsForSignatures, Page(stage));
        });

        [Test]
        public void APaymentThatWentThrough_EmptiesTheAmount_AndARefusedOneDoesNot() => Pays(stage =>
        {
            Fill(stage, "43", "47", "5");
            Press(stage, "pay");
            Send(stage, "pay");
            stage.Hud.Money.Hear(TacSimLogLine.OfServer("error", "It is closed.", "It is closed."));
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("It is closed.", Page(stage));
            Assert.AreEqual("5", Form(stage).Amount.Input.text);
            Form(stage).Amount.Input.text = "6";
            stage.Pass(50);
            StringAssert.DoesNotContain("It is closed.", Page(stage), "that was about the other sum");
            Press(stage, "pay");
            Press(stage, "pay");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(string.Empty, Form(stage).Amount.Input.text);
            Assert.AreEqual(("43", "47"), (Form(stage).From.Id, Form(stage).To.Id));
        });

        [Test]
        public void AnotherCharacter_FindsNothingTyped() => Pays(stage =>
        {
            Form(stage).Turn("aside");
            Form(stage).Whom.Pick("type");
            Form(stage).Amount.Input.text = "150";
            Form(stage).Reason.Input.text = "x";
            stage.Hud.ResetSessionState();
            Assert.AreEqual((false, (string)null, (string)null), (Form(stage).IsAside, Form(stage).From.Id, Form(stage).Whom.Id));
            stage.Server.Take("#8");
            stage.Hud.OpenMoney(TacSimMoneySection.Accounts, "aside");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((string.Empty, string.Empty), (Form(stage).Amount.Input.text, Form(stage).Reason.Input.text));
        });

        [Test]
        public void TheCommands_AreInMinorUnits()
        {
            Assert.AreEqual(25050L, TacSimEconomyParsers.CreditsToMinorInt(250.5m));
            Assert.AreEqual("@econ/pay #12=#34 10000 asset=#801", TacSimEconomyParsers.FormatEconPayCommand("#12", "34", 100m, "#801"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatEconPayCommand("12", "34", 0m));
            Assert.AreEqual("@hold/place #12=50000 for=org:house_kestrel expires=ic:86400 dock retainer", TacSimEconomyParsers.FormatHoldPlaceCommand("12", 500m, "org:house_kestrel", "ic:86400", "dock retainer"));
        }
    }
}
