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
    /// The answer to a press on the Industry tab is in view (playtest of 2026-12-29): the quote with its Book button, and then
    /// the order with what comes next. The list and its pane are the real ones, against the recorded server.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string BookFive = "+works/order metals 5";
        /// <summary>How high the pane is at the least, with the banner of a quest above it.</summary>
        private const float LowestPane = 90f;

        /// <summary>The server's answer about so many runs of metal ore milling.</summary>
        private void QuotesMetals(int runs)
        {
            var row = JsonNode.Parse($@"{{""recipe"":""metals"",""fund"":null,""quote_blocked_text"":null,""outputs"":[{{""good"":""metals"",""good_label"":""metal concentrate"",""units"":4}}],
                ""quote"":{{""quantity"":{runs},""ic_days"":1,""work_units"":{2 * runs},""fee_minor"":44100,""fee_text"":""441.00cr"",""booking_fee_minor"":84700,""booking_fee_text"":""847.00cr"",
                    ""bill"":[{{""good"":""metal_ore"",""good_label"":""metal ore, run-of-mine"",""units"":{10 * runs}}}]}}}}");
            var answer = Sample("port_industry_recipe.json");
            answer["recipes"] = RecordedPortServer.Object(("works", BookFeed.List(row)), ("yard", JsonNode.Null));
            _server.Frames["port.industry recipe"] = answer;
        }

        private JsonNode OrderOfMetals(int id, string phase, bool isShort)
        {
            var order = Order.Clone();
            order["id"] = JsonNode.FromLong(id);
            order["recipe"] = JsonNode.FromString("metals");
            order["quantity"] = JsonNode.FromLong(5);
            order["phase"] = JsonNode.FromString(phase);
            order["bill"] = BookFeed.List(JsonNode.Parse($@"{{""good"":""metal_ore"",""good_label"":""metal ore, run-of-mine"",""delivered"":{(isShort ? 0 : 50)},""required"":50,
                ""shortfall"":{(isShort ? 50 : 0)},""deliverable_units"":{(isShort ? 50 : 0)},""can_buy"":false,""buy_blocked_text"":""Nobody sells it here."",""next_purchase"":null}}"));
            order["can_deliver"] = JsonNode.FromBool(isShort);
            order["can_collect"] = JsonNode.FromBool(phase == "delivered");
            return order;
        }

        private void HasOrders(params JsonNode[] orders)
        {
            _server.Frames["port.industry"]["orders"] = BookFeed.List(orders);
            _server.Change("port.industry/orders");
            Follow();
        }

        /// <summary>The tracked quest waits for five runs of milling, of which so many are ordered.</summary>
        private void WantsFiveRuns(int ordered = 0, string market = "stickney") => _coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
            $@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""tacsim.quests.guided_onboarding/quest.dov_milling"",""title"":""Ore"",""category"":""optional"",""checkpoints"":[
                {{""id"":""mill_ore"",""title"":""Have it milled"",""checked"":false,""live_ready"":false,""objective"":{{""kind"":""works_order"",""market"":""{market}"",""recipe"":""metals"",""runs"":5}},
                  ""progress"":{{""have"":0,""need"":5,""pending"":{ordered},""stage"":""{(ordered == 0 ? "order" : "supply")}""}}}}]}}]}}")));

        private Button QuoteOf(string recipe) => Card($"IndCat_{recipe}").GetComponentInChildren<Button>(true);

        /// <summary>The whole row of the button lies in the pane, as the layout of the list places it.</summary>
        private void IsInView(Button button)
        {
            var (list, pane) = Desk.IndustryListForTests;
            Assert.IsTrue(button.gameObject.activeInHierarchy);
            var column = list.GetComponent<VerticalLayoutGroup>();
            float top = column.padding.top - list.anchoredPosition.y;
            foreach (Transform row in list)
            {
                float height = row.GetComponent<LayoutElement>().preferredHeight;
                if (row == button.transform.parent)
                {
                    Assert.GreaterOrEqual(top, 0f, "above the pane");
                    Assert.LessOrEqual(top + height, Mathf.Min(LowestPane, pane.offsetMax.y - pane.offsetMin.y), "below the pane");
                    return;
                }
                top += height + column.spacing;
            }
            Assert.Fail("not in the list");
        }

        private void ScrollDown() => Desk.IndustryListForTests.List.anchoredPosition = new Vector2(0f, 300f);

        private void OpenWorks()
        {
            OpenTrade(TradeTerminalTab.Industry);
            QuotesMetals(1);
            ScrollDown();
        }

        [Test]
        public void AQuote_StandsInViewFromThePressOn_AndItsRowSaysThatItIsShown()
        {
            OpenWorks();
            _server.Silent = true;
            Assert.AreEqual("QUOTE", Label(QuoteOf("metals")));
            QuoteOf("metals").onClick.Invoke();
            StringAssert.StartsWith("What an order takes: metals x1. 1 run takes 10 t of metal ore.\nAsking what it takes and what it costs...", Desk.BayDeskTextForTests);
            Assert.AreEqual(0f, Desk.IndustryListForTests.List.anchoredPosition.y);
            Assert.AreEqual(("SHOWN", "QUOTE"), (Label(QuoteOf("metals")), Label(QuoteOf("structural_alloys"))));
            Assert.AreNotEqual(Card("IndCat_metals").GetComponent<Image>().color, Card("IndCat_structural_alloys").GetComponent<Image>().color);

            // No answer comes, and then it says so in the same place.
            Follow(GatherMs + 2 * AnswerMs);
            StringAssert.Contains("metal ore.\nNo answer from the game.", Desk.BayDeskTextForTests);

            _server.Silent = false;
            Press("Refresh Works");
            Follow();
            IsInView(Desk.BayActForTests("+works/order metals"));
            PressBay("+works/order metals");
            Assert.AreEqual("CONFIRM", BayLabel("+works/order metals"));
            IsInView(Desk.BayActForTests("+works/order metals"));
        }

        [Test]
        public void AnOrderThatIsRefused_SaysTheServersReasonInThePlaceOfTheQuote()
        {
            OpenWorks();
            var row = _server.Frames["port.industry recipe"]["recipes"]["works"]["rows"][0];
            row["quote"] = JsonNode.Null;
            row["quote_blocked_text"] = JsonNode.FromString("That is too much for one order.");
            QuoteOf("metals").onClick.Invoke();
            Follow();
            StringAssert.Contains("metal ore.\nThat is too much for one order.", Desk.BayDeskTextForTests);
        }

        [Test]
        public void TheRunsAreChosenBesideTheQuote_AndInTheBoxOfTheCatalog()
        {
            OpenWorks();
            QuoteOf("metals").onClick.Invoke();
            Follow();
            Assert.IsFalse(Button("BayRow", "- RUN").interactable, "one run is the least");
            Press("+ RUN");
            Press("+ RUN");
            Assert.AreEqual("metals x3", Desk.AskedQuoteForTests);
            Press("- RUN");
            Assert.AreEqual("metals x2", Desk.AskedQuoteForTests);
            Follow();
            CollectionAssert.Contains(_server.Asked, @"port.industry {""recipe"":""metals"",""quantity"":2,""sections"":[""recipes""]}");

            // What the player writes there counts at once.
            Card("OrderEscrowRow").GetComponentsInChildren<InputField>(true)[0].text = "4";
            Assert.AreEqual("QUOTE 4x", Label(QuoteOf("structural_alloys")));
            QuoteOf("structural_alloys").onClick.Invoke();
            Assert.AreEqual("structural_alloys x4", Desk.AskedQuoteForTests);
        }

        [Test]
        public void WhileTheQuestWantsMilling_ItsQuoteStartsWithTheRunsThatAreLeft()
        {
            OpenWorks();
            WantsFiveRuns();
            Assert.AreEqual(("QUOTE 5x", "QUOTE"), (Label(QuoteOf("metals")), Label(QuoteOf("structural_alloys"))));
            WantsFiveRuns(ordered: 2);
            QuoteOf("metals").onClick.Invoke();
            Assert.AreEqual("metals x3", Desk.AskedQuoteForTests);
        }

        [Test]
        public void ABookedOrder_TakesThePlaceOfItsQuote_WithDeliverAndThenCollectInView()
        {
            OpenWorks();
            // An order of the same recipe from before is not the one that was booked.
            var before = OrderOfMetals(170, "running", false);
            HasOrders(before);
            WantsFiveRuns();
            QuotesMetals(5);
            QuoteOf("metals").onClick.Invoke();
            Follow();
            PressBay(BookFive);
            PressBay(BookFive);
            CollectionAssert.AreEqual(new[] { BookFive }, _sent);
            Follow();
            Assert.AreEqual("metals x5", Desk.AskedQuoteForTests, "it is not on the list yet");

            ScrollDown();
            HasOrders(OrderOfMetals(171, "booked", true), before);
            Follow(0);
            Assert.AreEqual(string.Empty, Desk.AskedQuoteForTests);
            StringAssert.StartsWith("Order 171: metals x5 at the works\nWhat you hold for it: 50 of metal ore, run-of-mine", Desk.BayDeskTextForTests);
            Assert.AreEqual(1, Desk.BayDeskTextForTests.Split('\n').Count(line => line.StartsWith("Order 171:")), "it is there once");
            IsInView(Desk.BayActForTests("+works/deliver 171=all"));
            Assert.AreNotEqual("SHOWN", Label(QuoteOf("metals")));

            HasOrders(OrderOfMetals(171, "delivered", false), before);
            Follow(0);
            IsInView(Desk.BayActForTests("+works/collect 171"));
        }

        [Test]
        public void TheOrderOfTheQuest_IsInViewWhenThePlayerComesBack()
        {
            _server.Frames["port.industry"]["orders"] = BookFeed.List(OrderOfMetals(171, "delivered", false));
            OpenTrade(TradeTerminalTab.Industry);
            WantsFiveRuns(ordered: 5);
            Follow(0);
            Follow(0);
            IsInView(Desk.BayActForTests("+works/collect 171"));
        }

        [Test]
        public void TheOrderOfTheQuest_LeadsAgainWhenTheWorksIsOpenedAfterTheBay()
        {
            _server.Frames["port.industry"]["orders"] = BookFeed.List(OrderOfMetals(171, "delivered", false));
            OpenTrade(TradeTerminalTab.Industry);
            WantsFiveRuns(ordered: 5);
            Press("Ship Bay");
            Follow();
            Follow(0);
            StringAssert.StartsWith("[SHIP BAY & ORDNANCE]", Desk.BayDeskTextForTests);
            ScrollDown();
            Assert.IsTrue(_coord.Hud.TryCloseTopmostModal() && !_coord.Hud.IsTradePanelOpen);

            _coord.ExecutePlayerCommand(TacSimQuestProgress.OpenWorks);
            Follow();
            Follow(0);
            IsInView(Desk.BayActForTests("+works/collect 171"));
        }

        [TestCase("Core Shop", "[GOVERNED CORE SHOP]")]
        [TestCase("Posture", "[POSTURE & CAPTIVES]")]
        [TestCase("Ship Mind", "[MIND ABOARD]")]
        [TestCase("Ship Bay", "[SHIP BAY & ORDNANCE]")]
        public void ADeskThatIsOpened_StandsFirst(string button, string title)
        {
            OfferShop();
            OpenWorks();
            QuoteOf("metals").onClick.Invoke();
            ScrollDown();
            Press(button);
            Follow();
            Follow(0);
            StringAssert.StartsWith(title, Desk.BayDeskTextForTests);
            Assert.AreEqual(0f, Desk.IndustryListForTests.List.anchoredPosition.y);
            StringAssert.Contains("What an order takes: metals x1", Desk.BayDeskTextForTests);
        }

        [Test]
        public void TheCatalog_SaysHowLongTheWorkTakes()
        {
            OpenWorks();
            StringAssert.Contains("Metal ore milling (2 units of work, about 5 min)", Words("IndCat_metals"));
            StringAssert.DoesNotContain("WU", Words("IndustryCatalogPanel"));
        }

        // The rows are built with the HUD, before the server has said how fast the clock of the game runs.
        [Test]
        public void TheCatalog_HasTheTimesOfTheServersRate_AsSoonAsTheTabOpens()
        {
            try
            {
                foreach (var frame in _server.Frames.Values.Where(frame => frame["ic_rate"] != null))
                    frame["ic_rate"] = JsonNode.FromLong(12);
                OpenTrade(TradeTerminalTab.Exchange);
                Assert.AreEqual(12.0, TacSimIcRate.Now);
                _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry);
                StringAssert.Contains("Metal ore milling (2 units of work, about 10 min)", Words("IndCat_metals"));
            }
            finally
            {
                TacSimIcRate.Clear();
            }
        }
    }
}
