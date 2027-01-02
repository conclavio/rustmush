using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The contracts: which of them has which act, its terms and its conditions, and those that are over. Numbers and names come from the sample.</summary>
    [TestFixture]
    internal sealed class TacSimContractsTests
    {
        private static JsonNode Contract(string state, string fields = "{}") => Like(Sample["contracts"]["rows"].AsArray().First(row => row.Str("state") == state), fields);
        private static string[] Acts(JsonNode row) => TacSimContractRows.ActsOf(row, Look(Sample)).Select(act => act.Label).ToArray();
        private static TacSimContractsView View(ScreenStage stage) => stage.Hud.MoneyContracts;
        private static void Opens(string id, Action<ScreenStage> check, Action<ScreenStage> before = null) => With(TacSimMoneySection.Contracts, stage =>
        {
            stage.Hud.OpenMoney(TacSimMoneySection.Contracts, id);
            stage.Pass(50);
            check(stage);
        }, before);

        [Test]
        public void EachState_HasItsActs()
        {
            CollectionAssert.AreEqual(new[] { "Accept" }, Acts(Contract("offered")), "that of somebody else cannot be canceled, and no button says so");
            CollectionAssert.AreEqual(new[] { "Accept", "Cancel" }, Acts(Contract("offered", @"{""can_cancel"":true}")));
            CollectionAssert.AreEqual(new string[0], Acts(Contract("offered", @"{""accepted_by_you"":true,""can_accept"":false}")));
            CollectionAssert.AreEqual(new[] { "Cancel" }, Acts(Contract("offered", @"{""state"":""draft"",""can_accept"":false,""can_cancel"":true}")));
            CollectionAssert.AreEqual(new[] { "Dispute" }, Acts(Contract("active")));
            CollectionAssert.AreEqual(new[] { "Dispute" }, Acts(Contract("active", @"{""state"":""ready_to_settle""}")));
            CollectionAssert.AreEqual(new[] { "Agree to settle", "Agree to refund" }, Acts(Contract("active", @"{""state"":""disputed"",""can_dispute"":false,""can_agree"":true}")));
            CollectionAssert.AreEqual(new string[0], Acts(Contract("active", @"{""state"":""settled"",""can_dispute"":false}")));
            // Of a state that the client does not know only what the server allows.
            CollectionAssert.AreEqual(new[] { "Dispute" }, Acts(Contract("active", @"{""state"":""in_orbit"",""can_dispute"":true}")));
            Assert.AreEqual(("in orbit", TacSimKitTone.Open), TacSimContractRows.ChipOf(Contract("active", @"{""state"":""in_orbit""}")));
        }

        [Test]
        public void Accept_NamesForWhomAndWhat_AndIsOffWithoutAllTerms()
        {
            TacSimAct Accept(string fields) => TacSimContractRows.ActsOf(Contract("offered", fields), Look(Sample)).First();
            Assert.AreEqual(("@contract/accept #18 as=#895", "accepts Letters to Ceres for yourself. You put in 0 cr and get 200 cr."), (Accept("{}").Command, Accept("{}").Names));
            const string org = @"""is_personal"":false,""organization_id"":5,""organization_name"":""Blue Line"",""accept_as"":""org:5""";
            var theirs = Accept($"{{{org}}}");
            Assert.AreEqual(("@contract/accept #18 as=org:5", "accepts Letters to Ceres for Blue Line. Blue Line puts in 0 cr and gets 200 cr."), (theirs.Command, theirs.Names));
            foreach (string unsaid in new[] { @"{""accept_as"":null}", $@"{{{org},""organization_name"":null}}", @"{""you_pay_text"":null}", @"{""outcomes"":null}", @"{""outcomes"":[{""name"":null,""you_get_minor"":null,""you_get_text"":null}]}" })
                Assert.AreEqual((false, "The server did not say all of its terms."), (Accept(unsaid).IsOn, Accept(unsaid).Reason), unsaid);
            StringAssert.Contains("You put in 0 cr, and what comes back goes by how it ends.", Accept(@"{""outcomes"":[{""name"":""a"",""you_get_minor"":1,""you_get_text"":""0.01cr""},{""name"":""b"",""you_get_minor"":2,""you_get_text"":""0.02cr""}]}").Names);
        }

        /// <summary>The server counts from 0, and its words on a condition of somebody else do so too. The rows count from 1.</summary>
        [TestCase("offered", "null", false, null, null)]
        [TestCase("offered", "false", false, "Attest", null)]
        [TestCase("active", "false", false, null, null)]
        [TestCase("active", "true", false, "Attest", "@contract/attest #18=0")]
        [TestCase("active", "true", true, null, null)]
        public void Attest_StandsWhereItCanHelp(string state, string can, bool isMet, string label, string command)
        {
            var row = Contract("offered", $@"{{""state"":""{state}"",""conditions"":[{{""number"":0,""text"":""attested by Captain"",""is_met"":{(isMet ? "true" : "false")},""can_attest"":{can},""attest_blocked_text"":""Condition 0 is not yours to attest.""}}]}}");
            var act = TacSimContractRows.AttestOf(row, row["conditions"][0], Look(Sample));
            Assert.AreEqual((label, command), (act?.Label, act?.Command));
        }

        [Test]
        public void TheOpenOne_HasItsPartiesTermsAndConditions() => Opens("14", stage =>
        {
            string page = Page(stage);
            foreach (string says in new[] { "Contract #14", "Captain", "your side", "has accepted", "You put in", "Passenger delivered, you get", "350 cr", "Passenger cancelled, you get", "Closes", "0 of 2 conditions met" }) StringAssert.Contains(says, page);
            StringAssert.DoesNotContain("passenger_delivered", page);
            Twice(stage, "contract:14:dispute", "stops Passenger #801 to ceres until everybody in it agrees how it ends", "@contract/dispute #14");
        });

        [Test]
        public void NoneIsOpenAtFirst_AndARowOpensAndClosesOne() => With(TacSimMoneySection.Contracts, stage =>
        {
            StringAssert.Contains(TacSimContractRows.PickOne, Page(stage));
            StringAssert.Contains(TacSimContractRows.Order, Page(stage));
            CollectionAssert.AreEqual(List(stage, "contracts")["rows"].AsArray().Select(row => $"contract:{row.Str("id")}").Append(TacSimContractRows.FinishedKey), View(stage).List.Table.Standing.Select(row => row.Key), "in the order of the server");
            void PressRow()
            {
                ScreenStage.AMoment();
                View(stage).List.Table.OpenOf("contract:18").onClick.Invoke();
                stage.Pass(50);
            }
            PressRow();
            Assert.AreEqual("18", View(stage).Open);
            Assert.IsTrue(Has(stage, "contract:18:accept"));
            PressRow();
            Assert.IsNull(View(stage).Open);
            Assert.IsFalse(Has(stage, "contract:18:accept"));
        });

        [Test]
        public void TheWords_OfTheServer_OpenWhole() => Opens("19", stage =>
        {
            string raw = ById(stage, "contracts", 19)["conditions"][1].Str("text"), key = "contract:19:condition:1";
            Assert.Greater(raw.Length, 100);
            string Row() => View(stage).Parts.Table.Shown.Single(row => row.StartsWith("2 | "));
            StringAssert.DoesNotContain(raw.Substring(100), Row());
            StringAssert.Contains("…", Row());
            ScreenStage.AMoment();
            View(stage).Parts.Table.LinkOf(key, TacSimContractRows.ShowAll).onClick.Invoke();
            stage.Pass(50);
            StringAssert.Contains(raw.Replace(" ", string.Empty), Row().Replace(" ", string.Empty));
            Assert.IsNotNull(View(stage).Parts.Table.LinkOf(key, TacSimContractRows.ShowLess));
            Assert.IsNull(View(stage).Parts.Table.LinkOf("contract:19:condition:0", TacSimContractRows.ShowAll), "a short one has all its words");
        });

        [Test]
        public void ALongWord_BreaksWhereTheLineEnds()
        {
            Assert.AreEqual("the fact\nabcdef\nghij to\nall", TacSimContractsView.Broken("the fact abcdefghij to all", 8f, words => words.Length > 6 && !words.Contains(' ') ? 99f : words.Length));
            Assert.AreEqual("one two", TacSimContractsView.Broken("one two", 7f, words => words.Length));
        }

        [Test]
        public void FinishedOnes_AreAskedForWithTheTick_AndTheSidebarCountsTheOthers() => With(TacSimMoneySection.Contracts, stage =>
        {
            void Tick()
            {
                ScreenStage.AMoment();
                View(stage).List.Table.OpenOf(TacSimContractRows.FinishedKey).onClick.Invoke();
                stage.Pass(ScreenStage.SettleMs);
            }
            CollectionAssert.IsEmpty(stage.Server.Asked);
            List(stage, "contracts")["rows"].Add(Like(ById(stage, "contracts", 14), @"{""id"":4,""name"":""Old one"",""state"":""settled"",""is_terminal"":true}"));
            List(stage, "contracts")["total"] = JsonNode.FromLong(5);
            Tick();
            CollectionAssert.AreEqual(new[] { @"port.finance {""include_terminal_contracts"":true,""sections"":[""contracts""]}" }, stage.Server.Asked);
            StringAssert.Contains("Old one", View(stage).List.Shown);
            StringAssert.Contains("settled", View(stage).List.Shown.ToLowerInvariant());
            StringAssert.Contains("Contracts] 4", stage.Hud.Money.Host.Side.Shown);
            StringAssert.Contains(TacSimContractRows.OrderWithFinished, Page(stage));
            Tick();
            StringAssert.DoesNotContain("Old one", View(stage).List.Shown);
            StringAssert.DoesNotContain("finished ones last", Page(stage));
        });

        [Test]
        public void Accept_ThatWantsSignatures_SaysSo() => Opens("18", stage =>
        {
            Twice(stage, "contract:18:accept", "accepts Letters to Ceres for yourself. You put in 0 cr and get 200 cr.", "@contract/accept #18 as=#895");
            stage.Game.SimulateServerSystemLineForTests("Approval required before you can escrow that: request #2. Nothing was accepted — run @contract/accept #18 again once it is approved.");
            stage.Pass(50);
            StringAssert.Contains(TacSimMoneyState.WaitsForSignatures, Page(stage));
        });

        [Test]
        public void TheOtherActs_GoOut() => Opens("14", stage =>
        {
            Twice(stage, "contract:14:settle", "agrees that Passenger #801 to ceres pays out by its terms", "@contract/agree #14=settle");
            Twice(stage, "contract:14:refund", "agrees that Passenger #801 to ceres gives back what was put in", "@contract/agree #14=refund");
            Set(ById(stage, "contracts", 14), @"{""state"":""offered"",""can_agree"":false,""accepted_by_you"":true,""can_cancel"":true,""cancel_blocked_text"":null,""conditions"":[{""number"":0,""text"":""attested by Captain (#895)"",""is_met"":false,""can_attest"":true}]}");
            Changed(stage, "contracts");
            Assert.AreEqual(TacSimKitKind.Destructive, ButtonOf(stage, "contract:14:cancel").Kind);
            Twice(stage, "contract:14:cancel", "cancels Passenger #801 to ceres", "@contract/cancel #14");
            Twice(stage, "contract:14:attest:0", "says that this is true in Passenger #801 to ceres: attested by Captain (#895)", "@contract/attest #14=0");
            stage.Hud.OpenMoney(TacSimMoneySection.Overview);
            stage.Pass(50);
            Assert.IsTrue(Has(stage, "contract:14:attest:0"), "it waits for the player, so the overview has it too");
        }, stage => Set(ById(stage, "contracts", 14), @"{""state"":""disputed"",""can_dispute"":false,""can_agree"":true}"));

        [Test]
        public void NoContract_IsSaid_AndTheTickStays() => With(TacSimMoneySection.Contracts, stage =>
        {
            StringAssert.Contains(TacSimMoneyRows.NoContract, Page(stage));
            StringAssert.Contains(TacSimContractRows.ShowFinished, Page(stage));
        }, stage => Only(stage, "contracts"));
    }
}
