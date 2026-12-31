using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The declared operations of the trade window (doc 53c unit CL.55a), in a whole client that talks to the recorded server.
    /// Numbers and names are read from the sample, because they are written anew. The twin is `TacsimOperations.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string AskOperations = @"campaign {""sections"":[""operations""]}";

        private List<JsonNode> Operations => Campaign["operations"]["rows"].AsArray();
        private JsonNode OperationIn(string state) => Operations.First(row => row.Str("state") == state);
        /// <summary>The one that the player declared and did not activate.</summary>
        private JsonNode OwnOperation => Operations.First(row => row.Str("state") == "declared" && row["terms"].IsObject);
        /// <summary>One of which the player reads the plan and not the terms.</summary>
        private JsonNode OthersOperation => Operations.First(row => row.Str("lens") == "plan" && row["terms"].IsNull);
        private List<JsonNode> Notices => Operations.FindAll(row => row.Str("lens") == "notice");
        private static JsonNode BondIn(JsonNode row) => row["terms"]["bond"];
        private static string Who(JsonNode who) => $"{who.Str("name")} ({(who.Str("kind") == "organization" ? "org:" : string.Empty)}{who.Str("id")})";
        private static string Goes(JsonNode bond) => $"it goes to {Who(bond["forfeit_to"])}, account #{bond.Long("forfeit_account_id")}, if the operation fails";
        private static string Which(JsonNode row) => $"operation #{row.Long("id")} \"{row.Str("objective")}\"";

        private void OpenOperations(Action change = null)
        {
            change?.Invoke();
            OpenTrade(TradeTerminalTab.Industry);
            Press("Operations");
            Follow();
        }

        /// <summary>The rows that the desk makes of the player's own operation with these changes.</summary>
        private List<TacSimActCard> Made(string changes)
        {
            var row = OwnOperation.Clone();
            Set(row, changes);
            return TacSimOperationsDesk.Rows(BookFeed.List(row), Campaign, JsonNode.Null);
        }

        /// <summary>The words of one operation, up to the next.</summary>
        private string ShownOf(JsonNode row)
        {
            string shown = Desk.OperationsShown;
            int at = shown.IndexOf($"<b>Operation #{row.Long("id")}", StringComparison.Ordinal);
            int next = shown.IndexOf("<b>Operation #", at + 1, StringComparison.Ordinal);
            return next < 0 ? shown.Substring(at) : shown.Substring(at, next - at);
        }

        // ---- The operations -----------------------------------------------------------------------------

        [Test]
        public void TheOperationsOpenWithoutACommand_AndARunningOneIsNotCalledDeclared()
        {
            var running = OperationIn("activated");
            OpenOperations(() => Set(running, "state", @"""running"""));
            CollectionAssert.IsEmpty(_sent);
            CollectionAssert.AreEquivalent(new[] { AskOperations, @"port.fleet {""sections"":[""hulls""]}", @"port.finance {""sections"":[""accounts""]}" }, _server.Asked);
            StringAssert.StartsWith($"<b>Operation #{running.Long("id")}: {running.Str("objective")} — running: its window is open</b>", ShownOf(running));
            StringAssert.Contains("— declared, and not activated yet</b>", ShownOf(OwnOperation));
            Assert.AreEqual(1, Desk.OperationButtons("ACTIVATE").Count);
            Assert.AreEqual(1, Desk.OperationButtons("CONCEDE").Count);
            Assert.AreEqual(1, Desk.OperationButtons("DROP").Count);
        }

        [Test]
        public void TheDeclarerReadsBackEveryTerm()
        {
            OpenOperations();
            var own = OwnOperation;
            JsonNode terms = own["terms"], bond = BondIn(own), front = terms["stakes"][0], outcome = terms["stakes"][1], side = terms["sides"][0];
            string words = ShownOf(own);
            foreach (string line in new[]
            {
                $"Declared by {Who(own["declarer"])}.",
                $"Decided by: {terms.Str("objective_kind")}.",
                $"Legal targets: {string.Join(", ", own["legal_targets"].AsArray().Select(one => one.AsString()))}.",
                $"Stakes: {front.Str("control")} at region {front.Long("region_id")}, {outcome.Str("outcome")} of contract #{outcome.Long("contract_id")}.",
                $"Bond: {bond.Str("amount_text")} on account #{bond.Long("account_id")}, not reserved yet; {Goes(bond)}.",
                $"Sides: {side.Str("name")}: {Who(side["principal"])}.",
                $"Who may defend: {string.Join(", ", terms["defenders"].AsArray().Select(Who))}.",
                $"Who reads the notice: {terms.Str("visibility")}, which is the defenders, without the declarer's name.",
                $"Notice: {terms.Long("notice_ic_hours")} IC hours.",
                $"Window: {terms.Long("window_ic_hours")} IC hours.",
                $"{own.Long("unit_count")} units in it, {own["units"].AsArray().Count} of them yours.",
                $"Once it is activated, its window opens after {own.Long("opens_ic") / 86_400}d (IC) and stays open for 1d (IC)."
            }) StringAssert.Contains(line, words);
            var settled = OperationIn("resolving");
            StringAssert.Contains($"Parts of it that are still to be settled: {settled.Long("pending_count")}.", ShownOf(settled));
        }

        [Test]
        public void WhoReadsThePlanGetsNoTerms_AndWhoReadsTheNoticeTheTimesAlone()
        {
            OpenOperations();
            string others = ShownOf(OthersOperation);
            StringAssert.Contains("Legal targets: none.\nStakes: 0.\nBond: none.", others);
            StringAssert.DoesNotContain("Who may defend", others);
            JsonNode told = Notices.First(row => !row["declarer"].IsNull), untold = Notices.First(row => row["declarer"].IsNull);
            StringAssert.Contains($"Declared by {Who(told["declarer"])}.", ShownOf(told));
            StringAssert.Contains("Who declared it is not disclosed.", ShownOf(untold));
            foreach (var notice in new[] { told, untold })
            {
                StringAssert.StartsWith($"<b>Operation #{notice.Long("id")} — a notice</b>", ShownOf(notice));
                StringAssert.Contains("Its window is set to open in 28d (IC) and to close in 29d (IC).\nYou read its notice alone, which does not say whether it has begun, was called off or is over.", ShownOf(notice));
                StringAssert.DoesNotContain("unknown", ShownOf(notice));
            }
            foreach (var row in new[] { OthersOperation, told, untold })
                CollectionAssert.IsEmpty(TacSimOperationsDesk.Rows(BookFeed.List(row), Campaign, _server.Frames[FleetFeed]["hulls"]).SelectMany(card => card.Acts));
        }

        [Test]
        public void TheBondAndWhoGetsItAreNamedBeforeThePressThatReservesIt()
        {
            OpenOperations();
            JsonNode own = OwnOperation, bond = BondIn(own);
            _server.Asked.Clear();
            Desk.OperationButtons("ACTIVATE")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains(
                $"Press again to send: activates {Which(own)} and freezes its terms; {bond.Str("amount_text")} on account #{bond.Long("account_id")} is reserved as its bond, and {Goes(bond)} @op/activate op{own.Long("id")}",
                Desk.OperationsShown);
            Desk.OperationButtons("CONFIRM ACTIVATE")[0].onClick.Invoke();
            foreach (var button in Desk.OperationButtons("SENT")) button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@op/activate op{own.Long("id")}" }, _sent);
            Follow();
            CollectionAssert.AreEqual(new[] { AskOperations }, _server.Asked);
        }

        [Test]
        public void TermsThatChangeBetweenTheTwoPressesAskAgain()
        {
            OpenOperations();
            Desk.OperationButtons("ACTIVATE")[0].onClick.Invoke();
            Set(BondIn(OwnOperation), "amount_text", @"""9,000""");
            _server.Change("campaign/operations");
            Follow();
            CollectionAssert.IsEmpty(Desk.OperationButtons("CONFIRM ACTIVATE"));
            Desk.OperationButtons("ACTIVATE")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("9,000 on account", Desk.OperationsShown);
        }

        [Test]
        public void OneThatWasNeverActivatedIsDroppedOnTheSecondPress_AndAnotherConceded()
        {
            OpenOperations();
            Desk.OperationButtons("DROP")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"drops {Which(OwnOperation)} for good @op", Desk.OperationsShown);
            Desk.OperationButtons("CONFIRM DROP")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@op/resolve op{OwnOperation.Long("id")}=abort" }, _sent);
            Follow();
            var activated = OperationIn("activated");
            Desk.OperationButtons("CONCEDE")[0].onClick.Invoke();
            StringAssert.Contains($"its bond is {BondIn(activated).Str("amount_text")} on account #{BondIn(activated).Long("account_id")}, and it comes back also when the operation fails", Desk.OperationsShown);
            Desk.OperationButtons("CONFIRM CONCEDE")[0].onClick.Invoke();
            Assert.AreEqual($"@op/resolve op{activated.Long("id")}=failure", _sent.Last());
        }

        [Test]
        public void TheCaptainCommitsTheirOwnShip_AndAUnitIsTakenOutOnTheSecondPress()
        {
            OpenOperations();
            // The first is of the operation that is activated.
            Desk.OperationButtons("COMMIT SHIP").Last().onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@op/join op{OwnOperation.Long("id")}={Commanded}" }, _sent);
            Follow();
            var unit = OwnOperation["units"][0];
            StringAssert.Contains($"<b>Yours in operation #{OwnOperation.Long("id")}: {unit.Str("name")} ({unit.Str("id")})</b>", Desk.OperationsShown);
            Assert.AreEqual(OwnOperation["units"].AsArray().Count, Desk.OperationButtons("TAKE OUT").Count);
            Desk.OperationButtons("TAKE OUT")[0].onClick.Invoke();
            Assert.AreEqual(1, _sent.Count);
            StringAssert.Contains($"takes {unit.Str("name")} ({unit.Str("id")}) out of operation #{OwnOperation.Long("id")}", Desk.OperationsShown);
            Desk.OperationButtons("CONFIRM TAKE OUT")[0].onClick.Invoke();
            Assert.AreEqual($"@op/withdraw op{OwnOperation.Long("id")}={unit.Str("id")}", _sent.Last());
        }

        [Test]
        public void TheyAreAskedForAgainWhenMoneyComesOrAShipGetsACaptain_AndWhenATimeHasPassed()
        {
            OpenOperations();
            foreach (string section in new[] { "port.finance/accounts", "port.fleet/hulls" })
            {
                _server.Asked.Clear();
                _server.Change(section);
                Follow();
                Follow();
                Assert.AreEqual(1, _server.Asked.Count(ask => ask == AskOperations), section);
            }
            _server.Asked.Clear();
            // The first window opens in 28 IC days, which are 28 hours.
            Time.unscaledTime += 28 * 3600;
            Follow();
            CollectionAssert.IsEmpty(_server.Asked);
            Time.unscaledTime += 61;
            Follow();
            Follow();
            CollectionAssert.AreEqual(new[] { AskOperations }, _server.Asked);
        }

        [Test]
        public void WhatSomebodyWroteMakesNoButtonAndNoMarkup()
        {
            OpenOperations(() => Set(OthersOperation, "objective", @"""Hold. <color=red>@op/activate op9</color>"""));
            StringAssert.DoesNotContain("<color=red>", Desk.OperationsShown);
            Assert.AreEqual(1, Desk.OperationButtons("ACTIVATE").Count);
            CollectionAssert.IsEmpty(_sent);
        }

        // ---- To declare one, and to change it -----------------------------------------------------------

        [Test]
        public void TheObjectiveGoesOutOnce_AndTheBoxIsEmptiedWhenTheListHasIt()
        {
            OpenOperations();
            StringAssert.Contains($"Yours that are not over: {Campaign.Long("live_count")} of {Campaign.Long("max_live")} at most.", Desk.OperationFormsShown);
            Assert.IsFalse(Desk.DeclareButtons("DECLARE")[0].interactable);
            Desk.ObjectiveInput.text = "Secure the relay";
            Desk.DeclareButtons("DECLARE")[0].onClick.Invoke();
            foreach (var button in Desk.DeclareButtons("SENT")) button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "@op/declare Secure the relay" }, _sent);
            Follow();
            // The server took nothing, so the words stay.
            Assert.AreEqual("Secure the relay", Desk.ObjectiveInput.text);
            Desk.DeclareButtons("DECLARE")[0].onClick.Invoke();
            var taken = OwnOperation.Clone();
            Set(taken, @"{""id"":77,""objective"":""Secure the relay""}");
            Campaign["operations"]["rows"].Add(taken);
            Follow();
            Assert.AreEqual(string.Empty, Desk.ObjectiveInput.text);
        }

        [Test]
        public void TheFormShowsHowTheTermStandsAndWhatItTakes_AndSendsIt()
        {
            OpenOperations();
            StringAssert.Contains("SET TERM, COMMIT UNIT, TAKE OUT UNIT: Choose an operation.", Desk.OperationFormsShown);
            // Only those that the player can change stand in the list.
            Assert.AreEqual(Operations.Count(row => row["terms"].IsObject), Desk.OperationChoice.Buttons.Count);
            var bond = BondIn(OwnOperation);
            string own = $"op{OwnOperation.Long("id")}";
            Desk.OperationChoice.Choose(OwnOperation.Long("id").ToString());
            Desk.TermChoice.Choose("bond");
            StringAssert.Contains($"Bond now: {bond.Str("amount_text")} on account #{bond.Long("account_id")}, not reserved yet;", Desk.OperationFormsShown);
            StringAssert.Contains("SET TERM: Say what it is to be.", Desk.OperationFormsShown);
            Desk.TermInput.text = "1:500";
            Desk.ChangeButtons("SET TERM")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@op/terms {own}/bond=1:500" }, _sent);
            Follow();
            // The words for one term do not go to another, and one that only clears has no box.
            Desk.TermChoice.Choose("defender");
            Assert.AreEqual(string.Empty, Desk.TermInput.text);
            Assert.IsTrue(Desk.TermInput.gameObject.activeSelf);
            Desk.TermChoice.Choose("defenders");
            Assert.IsFalse(Desk.TermInput.gameObject.activeSelf);
            Desk.ChangeButtons("SET TERM")[0].onClick.Invoke();
            Assert.AreEqual($"@op/terms {own}/defenders=none", _sent.Last());
            // The terms of one that is activated stand, and the server says why.
            Desk.OperationChoice.Choose(OperationIn("activated").Long("id").ToString());
            StringAssert.Contains($"SET TERM: {OperationIn("activated").Str("amend_blocked_text")}", Desk.OperationFormsShown);
        }

        [Test]
        public void AUnitIsMovedByItsNumber()
        {
            OpenOperations();
            string own = $"op{OwnOperation.Long("id")}";
            Desk.OperationChoice.Choose(OwnOperation.Long("id").ToString());
            StringAssert.Contains("COMMIT UNIT, TAKE OUT UNIT: Give the number of a unit.", Desk.OperationFormsShown);
            Desk.OperationUnitInput.text = "#88";
            Desk.ChangeButtons("COMMIT UNIT")[0].onClick.Invoke();
            Follow();
            Desk.ChangeButtons("TAKE OUT UNIT")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@op/join {own}=#88" }, _sent);
            StringAssert.Contains($"takes unit #88 out of operation #{OwnOperation.Long("id")}", Desk.OperationFormsShown);
            Desk.ChangeButtons("CONFIRM TAKE OUT UNIT")[0].onClick.Invoke();
            Assert.AreEqual($"@op/withdraw {own}=#88", _sent.Last());
        }

        [Test]
        public void AnotherCharacterFindsTheDeskClosedAndItsBoxesEmpty()
        {
            OpenOperations();
            Desk.ObjectiveInput.text = "Secure the relay";
            Desk.OperationUnitInput.text = "#88";
            Desk.OperationChoice.Choose(OwnOperation.Long("id").ToString());
            Desk.ResetSessionState();
            Assert.IsFalse(Desk.IsOperationsOpen);
            Assert.AreEqual((string.Empty, string.Empty, string.Empty), (Desk.ObjectiveInput.text, Desk.OperationUnitInput.text, Desk.OperationChoice.Value));
        }

        // ---- What the desk makes of a row ---------------------------------------------------------------

        [Test]
        public void NobodyAgreesToABondThatTheServerDidNotTellWhole()
        {
            TacSimAct Activate(Action<JsonNode> change)
            {
                var row = OwnOperation.Clone();
                change(row);
                return TacSimOperationsDesk.Rows(BookFeed.List(row), Campaign, JsonNode.Null)[0].Acts[0];
            }
            JsonNode Without(JsonNode row, string key)
            {
                var copy = JsonNode.NewObject();
                foreach (var value in row.AsObject().Where(value => value.Key != key)) copy[value.Key] = value.Value;
                return copy;
            }
            const string missing = "The server did not say all of its terms.";
            foreach (string key in new[] { "amount_text", "account_id", "forfeit_to", "forfeit_account_id" })
                Assert.AreEqual(missing, Activate(row => row["terms"]["bond"] = Without(BondIn(row), key)).Reason, key);
            Assert.AreEqual(missing, Activate(row => Set(BondIn(row), "forfeit_to", "{}")).Reason);
            Assert.AreEqual(missing, Activate(row => row["terms"] = Without(row["terms"], "bond")).Reason);
            // A name that the player may not read leaves the number that they typed.
            StringAssert.Contains("it goes to org:5, account #", Activate(row => Set(BondIn(row), "forfeit_to", @"{""kind"":""organization"",""id"":5,""name"":null}")).Names);
            StringAssert.Contains("it comes back also when the operation fails", Activate(row => Set(BondIn(row), @"{""forfeit_to"":null,""forfeit_account_id"":null}")).Names);
            StringAssert.Contains("it has no bond, so nothing is reserved", Activate(row => Set(row["terms"], "bond", "null")).Names);
        }

        [TestCase(@"""declared""", "true", "ACTIVATE,DROP")]
        [TestCase(@"""activated""", "false", "CONCEDE")]
        [TestCase(@"""running""", "true", "CONCEDE,DROP")]
        [TestCase(@"""resolving""", "false", "")]
        [TestCase(@"""resolved""", "true", "")]
        [TestCase(@"""aborted""", "true", "")]
        [TestCase(@"""new word""", "true", "ACTIVATE,CONCEDE,DROP")]
        public void EachStateHasItsActs(string state, string canDrop, string acts) =>
            Assert.AreEqual(acts, string.Join(",", Made($@"{{""state"":{state},""can_drop"":{canDrop}}}")[0].Acts.Select(act => act.Label)));

        [Test]
        public void TheMoneyIsNotCalledHeldWhenItIsNot()
        {
            string bond = BondIn(OwnOperation).ToJson(), held = bond.Replace(@"""hold_id"":null", @"""hold_id"":3");
            Assert.AreNotEqual(bond, held);
            string Words(string state, string of)
            {
                var row = OwnOperation.Clone();
                Set(row, $@"{{""bond_state"":""reserved"",""state"":""{state}""}}");
                Set(row["terms"], "bond", of);
                return TacSimOperationsDesk.Rows(BookFeed.List(row), Campaign, JsonNode.Null)[0].Text;
            }
            StringAssert.Contains(", reserved;", Words("activated", held));
            StringAssert.Contains(", not held any more;", Words("activated", bond));
            StringAssert.Contains(", not held any more;", Words("resolved", held));
            StringAssert.Contains("Bond: reserved.", Made(@"{""bond_state"":""reserved"",""state"":""activated"",""terms"":null}")[0].Text);
        }

        [TestCase("running", "3", "; its bond comes back")]
        [TestCase("running", "null", "; its bond is not held any more")]
        [TestCase("resolving", "3", "; its bond comes back")]
        [TestCase("resolving", "null", "; its bond is not held any more")]
        public void DropPromisesTheBondBackOnlyWhileTheMoneyIsHeld(string state, string hold, string says)
        {
            var row = OwnOperation.Clone();
            Set(row, $@"{{""bond_state"":""reserved"",""state"":""{state}"",""can_drop"":true}}");
            Set(BondIn(row), "hold_id", hold);
            var drop = TacSimOperationsDesk.Rows(BookFeed.List(row), Campaign, JsonNode.Null)[0].Acts.Single(act => act.Label == "DROP");
            StringAssert.EndsWith($" for good{says}", drop.Names);
        }

        [Test]
        public void TheTimesOfTheWindowDoNotSayThatTheOperationRuns()
        {
            var notice = Notices[0];
            string At(long now)
            {
                var frame = Campaign.Clone();
                Set(frame, "now_ic", now.ToString());
                return TacSimOperationsDesk.Rows(BookFeed.List(notice), frame, JsonNode.Null)[0].Text;
            }
            StringAssert.Contains("\nIts window was set to open before now, and is set to close in 23h (IC).\n", At(notice.Long("opens_ic") + 1));
            StringAssert.Contains("\nIts window was set to close before now.\n", At(notice.Long("closes_ic")));
        }

        [Test]
        public void AStoppedOperationSaysSo_AndNothingIsGuessed()
        {
            StringAssert.Contains("It has stopped, and staff know of it: unfunded.", Made(@"{""paused_text"":""unfunded""}")[0].Text);
            var bare = TacSimOperationsDesk.Rows(BookFeed.List(JsonNode.Parse("{}")), JsonNode.Parse("{}"), JsonNode.Null)[0];
            StringAssert.StartsWith("<b>Operation #unknown — unknown</b>", bare.Text);
            CollectionAssert.IsEmpty(bare.Acts);
            var plan = TacSimOperationsDesk.Rows(BookFeed.List(JsonNode.Parse(@"{""lens"":""plan""}")), JsonNode.Parse("{}"), JsonNode.Null)[0];
            StringAssert.Contains("Whether it has stopped is unknown.", plan.Text);
            StringAssert.Contains("Bond: unknown.", plan.Text);
            Assert.IsTrue(plan.Acts.TrueForAll(act => !act.IsOn));
        }

        [Test]
        public void OneIsDeclaredByTheGateOfTheHeader_AndStaffHaveNoLimit()
        {
            var frame = Campaign.Clone();
            Set(frame, @"{""can_declare"":false,""declare_blocked_text"":""Wait before declaring another."",""max_live"":null}");
            var card = TacSimOperationsDesk.DeclareCard(frame, "x", false);
            CollectionAssert.AreEqual(new[] { "DECLARE: Wait before declaring another." }, card.WhyOff());
            StringAssert.Contains($"Yours that are not over: {Campaign.Long("live_count")}.", card.Text);
            CollectionAssert.AreEqual(new[] { "DECLARE: Say what the operation is for, without the sign =." }, TacSimOperationsDesk.DeclareCard(Campaign, "a = b", false).WhyOff());
            // Somebody else's with the same words does not say that it was taken.
            CollectionAssert.IsEmpty(TacSimOperationsDesk.DeclaredAs($"@op/declare {OthersOperation.Str("objective")}", BookFeed.List(OthersOperation)));
        }
    }
}
