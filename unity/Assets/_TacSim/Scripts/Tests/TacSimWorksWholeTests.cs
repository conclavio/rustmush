using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using static TacSim.Tests.WorksFrames;

namespace TacSim.Tests
{
    /// <summary>
    /// The tab Works &amp; yard as a whole, with all of its pages beside the recorded server: what each act sends and after how many presses, that one button
    /// at most is amber, and that what the player picked stays while the page is drawn again. What the pages say is held by their own tests.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimWorksWholeTests
    {
        private static List<TacSimKitButton> Buttons(ScreenStage stage) =>
            stage.Hud.Terminal.Root.GetComponentsInChildren<TacSimKitTouch>().Select(touch => touch.On).Where(button => button?.Id != null).Distinct().ToList();

        private static string[] Press(ScreenStage stage, string id)
        {
            WorksOrdersStage.Wait(TacSimKitDesk.HoldSeconds + 0.1f);
            stage.Server.Commands.Clear();
            Buttons(stage).First(button => button.Id == id).Button.onClick.Invoke();
            stage.Pass(1d);
            return stage.Server.Commands.ToArray();
        }

        /// <summary>
        /// Every act of the tab that sends a line, in a picture where it is on. What spends or cannot be undone goes out on the second press, and what moves
        /// goods that are the player's on the first.
        /// </summary>
        [TestCase("trade-works", "book", "+works/order structural_alloys", true)]
        [TestCase("trade-works-quote", "book", "+yard/order biped_mk2", true)]
        [TestCase("works-orders-goods", "order:178:buy:volatiles", "+works/buy 178=volatiles", true)]
        [TestCase("works-orders-goods", "order:178:buy:carbon_ore", "+works/buy 178=carbon_ore", true)]
        [TestCase("works-orders-goods", "order:172:deliver", "+works/deliver 172=all", false)]
        [TestCase("works-orders", "order:166:collect", "+works/collect 166", false)]
        [TestCase("works-orders", "orders:all", "+works/collect 166", false)]
        [TestCase("works-orders", "order:175:cancel", "+works/cancel 175", true)]
        [TestCase("trade-refit", "refit:prospector", "+coop/refit prospector", true)]
        [TestCase("trade-bay", "bay:cancel", "+bay/cancel #3", true)]
        [TestCase("bay-under-way", "bay:cancel", "+bay/cancel #200", true)]
        [TestCase("trade-bay-workshop", "bay:order", "+bay/order #588=unjam:cannon,replace:machine_gun", true)]
        [TestCase("trade-bay-workshop", "bay:strip:cannon", "+bay/strip #588=cannon", true)]
        [TestCase("trade-bay-workshop", "bay:stow:#411", "+bay/stow #588=#411", false)]
        [TestCase("trade-bay-workshop", "bay:fit:machine_gun lot#0000000000002649", "+bay/fit #588=machine_gun lot#0000000000002649", true)]
        [TestCase("trade-bay-workshop", "bay:scrap", "+bay/scrap #588", true)]
        [TestCase("trade-cores", "core:buy:II", "+core/buy II go", true)]
        [TestCase("trade-cores", "core:register", "+enduser/apply go", true)]
        [TestCase("trade-cores", "core:fit:#902:#411", "+core/fit #902=#411 go", true)]
        [TestCase("trade-cores", "core:withdraw:#902", "+core/offer #902=withdraw", true)]
        [TestCase("cores-two", "core:sell:#77", "+core/sell #77=go", true)]
        [TestCase("cores-two", "core:accept:#41", "+core/accept #41 price=900000 made=1", true)]
        [TestCase("cores-offer", "core:offer", "+core/offer #902=Vex price=9500", true)]
        [TestCase("trade-operations", "op:1:activate", "@op/activate op1", true)]
        [TestCase("trade-operations", "op:1:drop", "@op/resolve op1=abort", true)]
        [TestCase("trade-operations", "op:1:ship", "@op/join op1=#449", false)]
        [TestCase("trade-operations", "op:1:out:#6", "@op/withdraw op1=#6", true)]
        [TestCase("operations-bond", "op:term", "@op/terms op1/bond=43:10000", false)]
        [TestCase("operations-units", "op:take", "@op/withdraw op1=#88", true)]
        [TestCase("trade-captives", "release:#892", "+ship/release #892", true)]
        public void EachAct_SendsItsCommand(string picture, string id, string command, bool takesTwo) => TacSimTerminalTabsTests.With(picture, stage =>
        {
            // The picture can have pressed once already.
            TacSimSecondPress.DropWaiting();
            stage.Hud.Works.Draw();
            if (takesTwo) CollectionAssert.IsEmpty(Press(stage, id), "the first press sends nothing");
            CollectionAssert.AreEqual(new[] { command }, Press(stage, id));
            Assert.AreEqual(TacSimKitState.Sent, Buttons(stage).First(button => button.Id == id).State);
            CollectionAssert.IsEmpty(Press(stage, id), "once");
        });

        /// <summary>Over the whole window, in each picture of the tab.</summary>
        [Test]
        public void OneButtonAtMostIsAmber()
        {
            foreach (string id in new[] { "trade-works", "trade-works-quote", "works-org", "works-orders", "works-orders-goods", "works-strip-two", "works-quest-order", "works-quest-supply", "works-quest-collect", "trade-refit", "refit-cargo",
                         "trade-bay", "trade-bay-workshop", "bay-elsewhere", "bay-whole", "bay-under-way", "bay-field", "bay-aboard", "bay-away", "bay-salvaged", "bay-armor", "bay-scrap", "bay-stow",
                         "trade-cores", "cores-away", "cores-working", "cores-two", "cores-offer",
                         "trade-operations", "operations-drop", "operations-declare", "operations-bond", "operations-units", "operations-settling", "trade-captives" })
                TacSimTerminalTabsTests.With(id, stage =>
                {
                    var amber = Buttons(stage).Where(button => button.Kind == TacSimKitKind.Quest || button.Kind == TacSimKitKind.Way).Select(button => button.Says).ToList();
                    Assert.LessOrEqual(amber.Count, 1, $"{id}: {string.Join(", ", amber)}");
                });
        }

        /// <summary>The band, the strip and the card together: the button of the quest moves from the band to `Book`, and back to nobody after the booking.</summary>
        [Test]
        public void TheAmberButton_GoesFromTheBandToTheCard()
        {
            using var works = new WorksOrdersStage(server =>
            {
                WorksHas(server, Short(Order(176, "fittings", 2), Lack("structural_alloys", "structural alloy stock", 0, 10, "open", 450_000)));
                server.Frames["tacsim.quests"] = Quest("order");
            });
            ScreenPictures.QuoteOf(works.Stage, "metals", 5, 44_100);
            string[] Amber() => works.KitButtons.Where(button => button.Kind == TacSimKitKind.Quest || button.Kind == TacSimKitKind.Way).Select(button => button.Says).ToArray();
            works.Open(TacSimWorksSection.Refining);
            CollectionAssert.AreEqual(new[] { "Quote 5 runs" }, Amber());
            works.Press("call:quote");
            works.Settle();
            CollectionAssert.AreEqual(new[] { "Book 5 runs 847 cr" }, Amber());
            works.Press("book");
            CollectionAssert.AreEqual(new[] { "Confirm 847 cr" }, Amber());
            works.Press("book");
            CollectionAssert.AreEqual(new[] { "+works/order metals 5" }, works.Sent);
            // The order is there, and the quest has not counted it yet: nobody is led into a second one.
            works.Now(Order(177, "metals", 5), Short(Order(176, "fittings", 2), Lack("structural_alloys", "structural alloy stock", 0, 10, "open", 450_000)));
            works.Settle(4_000d);
            Assert.AreEqual("177", works.Works.State.BookedOrder);
            CollectionAssert.IsEmpty(Amber());
        }

        /// <summary>With a part of the runs booked, the band is silent until the quest has counted them, and then asks for the quote of the rest.</summary>
        [Test]
        public void AfterAPartOfTheRuns_TheBandQuotesTheRest()
        {
            using var works = new WorksOrdersStage(server => server.Frames["tacsim.quests"] = Quest("order"));
            ScreenPictures.QuoteOf(works.Stage, "metals", 3, 26_500);
            string[] Amber() => works.KitButtons.Where(button => button.Kind == TacSimKitKind.Quest || button.Kind == TacSimKitKind.Way).Select(button => button.Says).ToArray();
            works.Open(TacSimWorksSection.Refining);
            works.Works.State.Ask("metals", 3);
            works.Settle();
            works.Press("book");
            works.Press("book");
            CollectionAssert.AreEqual(new[] { "+works/order metals 3" }, works.Sent);
            works.Now(Order(177, "metals", 3));
            works.Settle(4_000d);
            Assert.AreEqual("177", works.Works.State.BookedOrder);
            CollectionAssert.IsEmpty(Amber());
            works.Quest(Quest("order", pending: 3));
            CollectionAssert.AreEqual(new[] { "Quote 2 runs" }, Amber());
            StringAssert.Contains("Order 177 is booked.", works.Hud.WorksCatalog.Words);
            ScreenPictures.QuoteOf(works.Stage, "metals", 2, 17_700);
            works.Press("call:quote");
            works.Settle();
            Assert.AreEqual((2, (string)null), (works.Works.State.Runs, works.Works.State.BookedOrder), "as many as the button says");
            CollectionAssert.AreEqual(new[] { "Book 2 runs 847 cr" }, Amber());
        }

        /// <summary>A line of the game, a second of a clock and an answer draw the page again. The list stays where it was, and a tick stays too.</summary>
        [Test]
        public void ThePageStays_WhileItIsDrawnAgain()
        {
            TacSimTerminalTabsTests.With("works-strip-two", stage =>
            {
                stage.Hud.OpenWorks(TacSimWorksSection.Parts);
                stage.Pass(ScreenStage.SettleMs);
                var content = stage.Hud.Works.Host.Into.GetComponentsInChildren<UnityEngine.UI.ScrollRect>().First(scroll => scroll.content.GetComponentsInChildren<Transform>().Any(row => row.name.StartsWith("recipe:"))).content;
                content.anchoredPosition = new Vector2(0f, 120f);
                var first = Buttons(stage).First(button => button.Id.StartsWith("recipe:")).Button;
                for (int i = 0; i < 3; i++)
                {
                    stage.Game.SimulateServerSystemLineForTests("Mara leans on the rail and watches the cradle turn.");
                    stage.Hud.Works.Draw();
                    stage.Pass(ScreenStage.SettleMs);
                }
                Assert.AreEqual(120f, content.anchoredPosition.y);
                Assert.AreSame(first, Buttons(stage).First(button => button.Id.StartsWith("recipe:")).Button);
            });
            TacSimTerminalTabsTests.With("trade-bay-workshop", stage =>
            {
                var view = (TacSimBayView)stage.Hud.Works.Host.PageOf(nameof(TacSimWorksSection.ShipBay));
                var ticks = view.Ticks.ToArray();
                Assert.AreEqual(2, ticks.Length);
                stage.Game.SimulateServerSystemLineForTests("Mara leans on the rail and watches the cradle turn.");
                stage.Pass(ScreenStage.SettleMs);
                CollectionAssert.AreEqual(ticks, view.Ticks);
                Assert.AreEqual(TacSimKitState.Armed, Buttons(stage).First(button => button.Id == TacSimBayTable.OrderId).State, "and so does a first press");
            });
        }

        /// <summary>The sections that came last into the tab ask for what they read, and for nothing while they are closed.</summary>
        [Test]
        public void EachPage_AsksForItsOwnFeeds()
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "works-feeds" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            string[] Asks(TacSimWorksSection section)
            {
                stage.Server.Asked.Clear();
                stage.Hud.OpenWorks(section);
                stage.Pass(ScreenStage.SettleMs);
                return stage.Server.Asked.OrderBy(ask => ask, StringComparer.Ordinal).ToArray();
            }
            Asks(TacSimWorksSection.Refining);
            CollectionAssert.IsEmpty(Asks(TacSimWorksSection.Orders));
            CollectionAssert.AreEqual(new[] { @"campaign {""sections"":[""operations""]}", @"port.finance {""sections"":[""accounts""]}", @"port.fleet {""sections"":[""hulls""]}" }, Asks(TacSimWorksSection.Operations));
            CollectionAssert.AreEqual(new[] { @"port.industry {""sections"":[""bay""]}" }, Asks(TacSimWorksSection.ShipBay));
            CollectionAssert.AreEqual(new[] { @"port.fleet {""sections"":[""hulls""]}", @"port.industry {""sections"":[""core_shop""]}", @"port.operations {""sections"":[""end_user""]}" }, Asks(TacSimWorksSection.CoreShop));
            CollectionAssert.IsEmpty(stage.Server.Commands.Where(line => line.StartsWith("+works") || line.StartsWith("+bay") || line.StartsWith("@op")));
        }

        /// <summary>Nobody confirms what they could not read: the sentence of the last order comes into the list, and the player can scroll away again.</summary>
        [Test]
        public void TheSentenceOfTheLastOrder_ComesIntoView()
        {
            using var works = new WorksOrdersStage(server => WorksHas(server, Enumerable.Range(160, 12).Select(id => Order(id)).Reverse().ToArray()));
            works.Open();
            var list = works.List.List;
            list.Show(TacSimWorksOrdersView.RowName + 160);
            float was = list.Down;
            Assert.Greater(was, 0f);
            works.Press("order:160:cancel");
            Assert.Greater(list.Down, was);
            list.ToTop();
            works.Works.Draw();
            Assert.AreEqual(0f, list.Down);
        }

        /// <summary>The same for a unit that is taken out of an operation, and for the last captive of a long list.</summary>
        [TestCase("trade-operations", "op:1:out:#8")]
        [TestCase("trade-captives", "release:#950")]
        public void TheSentenceOfTheLastRow_ComesIntoView(string picture, string id)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "last-row", Before = it =>
            {
                ScreenPictures.All.First(one => one.Id == picture).Before?.Invoke(it);
                if (picture != "trade-captives") return;
                var rows = it.Server.Frames["port.fleet"]["captives"]["rows"].AsArray();
                for (int i = 931; i <= 950; i++)
                {
                    var one = rows[0].Clone();
                    one["person_id"] = JsonNode.FromString($"#{i}");
                    rows.Add(one);
                }
            } });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.OpenWorks(picture == "trade-captives" ? TacSimWorksSection.Posture : TacSimWorksSection.Operations);
            stage.Pass(ScreenStage.SettleMs);
            var list = picture == "trade-captives" ? stage.Hud.PosturePage.List : stage.Hud.OperationsPage.Parts;
            if (picture == "trade-operations")
            {
                WorksOrdersStage.Wait(1f);
                stage.Hud.OperationsPage.List.Table.OpenOf("op:1").onClick.Invoke();
                stage.Pass(ScreenStage.SettleMs);
            }
            list.Show(id.Replace(":out:", ":unit:"));
            float was = list.Down;
            Assert.Greater(was, 0f);
            CollectionAssert.IsEmpty(Press(stage, id));
            Assert.Greater(list.Down, was);
        }

        /// <summary>The tracker counts the orders of the quest while the window is closed, and what the player did elsewhere can have changed what they bring.</summary>
        [Test]
        public void WithTheWindowClosed_TheOrdersOfTheQuestAreReadAgain()
        {
            using var works = new WorksOrdersStage(server =>
            {
                WorksHas(server, Short(Order(172, "metals", 5), Lack(Ore, OreLabel, 18, 50, why: "Mined.", brings: 32)));
                server.Frames["tacsim.quests"] = Quest("supply", pending: 5);
            });
            works.Hud.CloseTradeTerminal();
            works.Settle();
            works.Server.Asked.Clear();
            typeof(TacSimGameCoordinator).GetMethod("RequestPortTradeRefresh", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(works.Stage.Game, null);
            works.Settle();
            Assert.AreEqual(1, works.Server.Asked.Count(ask => ask.StartsWith("port.industry") && ask.Contains(@"""orders""")), string.Join("\n", works.Server.Asked));
        }
    }
}
