using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using static TacSim.Tests.WorksFrames;

namespace TacSim.Tests
{
    /// <summary>The strip over the recipes and the band of the quest over all sections of the works: one act has one state wherever it stands, and there is one amber button at most.</summary>
    [TestFixture]
    internal sealed class TacSimWorksStripTests
    {
        private const string Mined = "No port on the lane sells metal ore, run-of-mine.", DeliverId = "order:172:deliver";
        private static readonly TacSimWorksSection[] Sections = (TacSimWorksSection[])Enum.GetValues(typeof(TacSimWorksSection));

        private static void With(Action<WorksOrdersStage> check, JsonNode quest, TacSimWorksSection section, params JsonNode[] orders)
        {
            using var stage = new WorksOrdersStage(server =>
            {
                WorksHas(server, orders);
                if (quest != null) server.Frames["tacsim.quests"] = quest;
            });
            check(stage.Open(section));
        }

        /// <summary>The order of the quest, with so much of its ore in the hold.</summary>
        private static JsonNode Wanted(int inHold, int id = 172, int runs = 5) => Short(Order(id, "metals", runs), Lack(Ore, OreLabel, 18, 50, why: Mined, brings: inHold));
        private static string Strip(WorksOrdersStage stage) => stage.Works.Host.StripInto.gameObject.activeSelf ? string.Join("\n", stage.Works.Host.Words.Split('\n').SkipWhile(line => !line.StartsWith("Your orders that need you")).TakeWhile(line => !line.Contains("not built yet"))) : string.Empty;
        private static TacSimKitButton Band(WorksOrdersStage stage) => stage.KitButtons.FirstOrDefault(button => button.Button.name == TacSimWorksCall.ActName);

        // ---- The strip --------------------------------------------------------------------------------------------------

        [Test]
        public void TheStrip_HasTwoOrdersThatNeedThePlayer_ThatOfTheQuestFirst() => With(stage =>
        {
            Assert.AreEqual(string.Join("\n", "Your orders that need you · 2 of 3", "Your orders",
                $"Metal ore milling · order 172 · 5 runs | for the quest · metal ore 18 of 50 delivered · 32 t of it in your hold | Deliver | Pay bill | Cancel | {Mined}",
                "Fittings batch · order 176 · 2 runs | structural alloy stock 0 of 10 delivered · 10 t from Freeport Works at 450 cr each · and 1 more good missing | Deliver | Pay bill 4,500 cr | Cancel | That hold carries none of order 176's short bill goods."), Strip(stage));
            stage.Hud.Terminal.Root.GetComponentsInChildren<UnityEngine.UI.Button>().First(button => button.name == TacSimPagePen.LinkName).onClick.Invoke();
            stage.Settle();
            Assert.AreEqual("Orders", stage.Works.OpenSection);
            Assert.AreEqual(string.Empty, Strip(stage), "the list has all of them");
        }, Quest("supply", pending: 5), TacSimWorksSection.Refining, Short(Order(176, "fittings", 2), Lack(Alloy, AlloyLabel, 0, 10, "open", 45_000), Lack(Carbon, CarbonLabel, 0, 2, "unlisted")), Order(175), Ready(Order(174), 27), Wanted(32),
            AtStickney(Ready(Order(171), 27)), OfLarkline(Ready(Order(169), 27)));

        [Test]
        public void AReadyOrder_SaysWhenItsStorageCosts_AndItsNotesStandUnderThat() => With(stage =>
        {
            StringAssert.Contains("Fittings batch · order 176 · 1 run | delivered, ready to collect · storage free for 1 d 3 h (27.0 game days) | What it makes goes to Larkline. | Collect", Strip(stage));
            StringAssert.Contains("order 175 · 1 run | delivered, ready to collect | Storage costs 847 cr an hour now (one game day). When the account is empty, the works keeps the goods. | Collect", Strip(stage));
        }, null, TacSimWorksSection.Parts, OfLarkline(Ready(Order(176), 27), byThePlayer: true), Ready(Order(175), 0));

        [Test]
        public void WithoutSuchAnOrder_ThePageHasTheRoom() => With(stage =>
        {
            Assert.AreEqual((string.Empty, 629f), (Strip(stage), stage.Works.Host.Size.y));
            stage.Now(Ready(Order(175), 27));
            Assert.Less(stage.Works.Host.Size.y, 575f);
            stage.Hud.OpenWorks(TacSimWorksSection.CoopYard);
            stage.Settle();
            Assert.AreEqual((string.Empty, 629f), (Strip(stage), stage.Works.Host.Size.y), "it is for the recipes alone");
        }, null, TacSimWorksSection.Munitions, Order(175));

        // ---- One act ----------------------------------------------------------------------------------------------------

        /// <summary>The same delivery stands in the band, in the strip and in the list. After one press each of them reads `Sent`, and one line goes out.</summary>
        [Test]
        public void OneAct_HasOneState_InTheBandInTheStripAndInTheList() => With(stage =>
        {
            CollectionAssert.AreEqual(new[] { "Deliver 32 t", "Deliver" }, stage.ButtonsOf(DeliverId).Select(button => button.Says));
            stage.Server.Silent = true;
            stage.Press(DeliverId);
            CollectionAssert.AreEqual(new[] { "Sent", "Sent" }, stage.ButtonsOf(DeliverId).Select(button => button.Says));
            stage.Hud.OpenWorks(TacSimWorksSection.Orders);
            stage.Settle(100);
            CollectionAssert.AreEqual(new[] { "Sent", "Sent" }, stage.ButtonsOf(DeliverId).Select(button => button.Says), "the list has the same act as the strip had");
            stage.Press(DeliverId);
            CollectionAssert.AreEqual(new[] { "+works/deliver 172=all" }, stage.Sent);
            stage.Works.Hear(TacSimLogLine.OfServer("error", "Your hold is empty.", "Your hold is empty."));
            StringAssert.EndsWith("Your hold is empty.", stage.Row(172));
            stage.Hud.OpenWorks(TacSimWorksSection.Refining);
            stage.Settle(100);
            StringAssert.Contains("Your hold is empty.", Strip(stage), "the refusal stands at both");
        }, Quest("supply", pending: 5), TacSimWorksSection.Refining, Wanted(32));

        /// <summary>A first press in the strip waits in the list as well, and it takes no second one in another section.</summary>
        [Test]
        public void AFirstPressInTheStrip_IsDroppedWithItsSection() => With(stage =>
        {
            stage.Press("order:172:cancel");
            StringAssert.Contains($"Confirm cancel | {Mined} | Press again to send: cancels order 172.", Strip(stage));
            stage.Hud.OpenWorks(TacSimWorksSection.Orders);
            stage.Settle(100);
            Assert.AreEqual(TacSimKitState.Rest, stage.ButtonsOf("order:172:cancel").Single().State);
            CollectionAssert.IsEmpty(stage.Sent);
        }, null, TacSimWorksSection.Refining, Wanted(32));

        // ---- The band ---------------------------------------------------------------------------------------------------

        private static JsonNode QuestAt(string stage) => stage == "refit" ? RefitQuest() : stage == "away" ? Quest("supply", pending: 5, market: "stickney") : Quest(stage, pending: stage == "order" ? 0 : 5);
        private static JsonNode[] OrdersAt(string stage) => stage == "supply" ? new[] { Wanted(32) } : stage == "mine" ? new[] { Wanted(0) } : stage == "working" ? new[] { Running(Order(172, "metals", 5), 2, 10) }
            : stage == "collect" ? new[] { Running(Order(173, "metals", 2), 1, 4), Ready(Order(172, "metals", 3), 27) } : Array.Empty<JsonNode>();

        /// <summary>Over the whole window, in every section and at every stage of the quest.</summary>
        [TestCase("order", "Quote 5 runs", "Quote 5 runs", "Quote 5 runs")]
        [TestCase("supply", "Deliver 32 t", "Deliver 32 t", "Show the order")]
        [TestCase("mine", null, null, null)]
        [TestCase("working", null, null, null)]
        [TestCase("collect", "Collect", "Collect", "Show the order")]
        [TestCase("away", null, null, null)]
        [TestCase("refit", "Show the Co-op yard", "Show the Co-op yard", null)]
        public void ThereIsOneAmberButtonAtMost_AndItIsTheNextStep(string stage, string overRecipes, string overOrders, string overTheYard)
        {
            using var works = new WorksOrdersStage(server =>
            {
                WorksHas(server, OrdersAt(stage));
                server.Frames["tacsim.quests"] = QuestAt(stage == "mine" ? "supply" : stage);
                Refit(server, "tacsim.unit.dray", "Dray", null, "The Salt Moth is already a standard Dray.");
                FullHoldFeed.Load(server.Frames["port.trade"], 100);
            });
            foreach (var section in Sections)
            {
                works.Open(section);
                var amber = works.KitButtons.Where(button => button.Kind == TacSimKitKind.Quest || button.Kind == TacSimKitKind.Way).Select(button => button.Says).ToList();
                string expected = TacSimWorksWords.IsOfRecipes(section) ? overRecipes : section == TacSimWorksSection.Orders ? overOrders : section == TacSimWorksSection.CoopYard && stage == "refit" ? "Refit to Dray-P" : overTheYard;
                if (stage == "refit" && section > TacSimWorksSection.CoopYard) expected = overRecipes;
                CollectionAssert.AreEqual(expected == null ? Array.Empty<string>() : new[] { expected }, amber, $"{stage} in {section}");
                Assert.IsTrue(works.KitButtons.All(button => button.Kind != TacSimKitKind.Quest || button.State != TacSimKitState.Off), "what is off is no next step");
            }
        }

        [Test]
        public void TheQuoteOfTheQuest_IsOpenedAndNotBooked() => With(stage =>
        {
            stage.Press("call:quote");
            stage.Settle();
            Assert.AreEqual(("Refining", "metals", 5), (stage.Works.OpenSection, stage.Works.State.Asked, stage.Works.State.Runs));
            Assert.IsNull(Band(stage), "the card has the button then");
            Assert.IsTrue(TacSimTradeCall.BooksForTheQuest(stage.Hud, TacSimWorksSection.Refining));
            // With too few runs, for an organization or in another section it is not what the quest waits for.
            stage.Works.State.Ask("metals", 3);
            stage.Works.Draw();
            Assert.AreEqual(("Quote 5 runs", false), (Band(stage)?.Says, TacSimTradeCall.BooksForTheQuest(stage.Hud, TacSimWorksSection.Refining)));
            stage.Press("call:quote");
            stage.Settle();
            Assert.AreEqual(5, stage.Works.State.Runs, "the player had picked three");
            stage.Works.State.For = "30";
            stage.Works.Draw();
            Assert.AreEqual("Quote 5 runs", Band(stage)?.Says);
            stage.Press("call:quote");
            Assert.IsNull(stage.Works.State.For);
            stage.Open(TacSimWorksSection.Parts);
            Assert.AreEqual("Quote 5 runs", Band(stage)?.Says);
            CollectionAssert.IsEmpty(stage.Sent);
        }, Quest("order"), TacSimWorksSection.Orders);

        /// <summary>Two orders for one quest: the newer one still runs, and the older one is ready.</summary>
        [Test]
        public void TheBand_CollectsTheOrderThatIsReady() => With(stage =>
        {
            stage.Press(Band(stage).Id);
            CollectionAssert.AreEqual(new[] { "+works/collect 172" }, stage.Sent);
            Assert.AreEqual(2, stage.List.List.Table.Shown.Count(row => row.Contains("for the quest")), "both are of the quest");
        }, Quest("collect", pending: 5), TacSimWorksSection.Orders, OrdersAt("collect"));

        /// <summary>The newer one is ready too, and the server does not hand it over now. What can go is the next step, and not what is newest.</summary>
        [Test]
        public void TheBand_TakesTheOrderWhoseActCanGo() => With(stage =>
        {
            stage.Press(Band(stage).Id);
            CollectionAssert.AreEqual(new[] { "+works/collect 172" }, stage.Sent);
        }, Quest("collect", pending: 5), TacSimWorksSection.Orders, Ready(Order(173, "metals", 2), 27, "That order is still settling."), Ready(Order(172, "metals", 3), 27));

        [Test]
        public void WhileTheWorksIsBusy_TheBandCountsDown_AndHasNoButton() => With(stage =>
        {
            StringAssert.Contains("the works is busy: ready in ", stage.Works.Host.Words);
            Assert.IsNull(Band(stage));
        }, Quest("working", pending: 5), TacSimWorksSection.Orders, OrdersAt("working"));

        [Test]
        public void Aboard_TheBandLeadsAshore()
        {
            using var stage = new WorksOrdersStage(server =>
            {
                WorksHas(server, Wanted(32));
                server.Frames["tacsim.quests"] = Quest("supply", pending: 5);
                Aboard(server);
            }, room: "bridge");
            stage.Open(TacSimWorksSection.Refining);
            Assert.AreEqual("Step ashore", Band(stage)?.Says);
        }

        /// <summary>A quest of another kind has here what it has over the sailing plan, and it leads to the board.</summary>
        [Test]
        public void WhatIsDoneOnTheBoard_LeadsThere() => With(stage =>
        {
            Assert.AreEqual("Open the Exchange", Band(stage)?.Says);
            stage.Press(Band(stage).Id);
            Assert.AreEqual(TradeTerminalTab.Exchange, stage.Hud.ActiveTradeTab);
        }, FullHoldFeed.Quest(), TacSimWorksSection.Refining);

        [Test]
        public void TheWordsOfTheBandAndTheStrip_KeepTheRules()
        {
            foreach (string at in new[] { "order", "supply", "collect", "refit" })
                With(stage => WorksOrdersStage.KeepsTheRules(stage.Works.Host.Words, Mined), QuestAt(at), TacSimWorksSection.Refining, OrdersAt(at));
        }
    }
}
