using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The works, the yard, the fitting shop and the register against the recorded server (doc 53 unit CL.36). What their lines
    /// say is in <see cref="TacSimWorksDeskTests"/>. This holds what they ask for and what a press does. The twin of
    /// `TacsimWorksDesk.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string PayBill = "+works/buy 170=carbon_ore";

        private JsonNode Order => _server.Frames["port.industry"]["orders"]["rows"][0];
        private JsonNode NextPurchase => Order["bill"][1]["next_purchase"];

        private void OfferShop()
        {
            _server.Frames["port.industry"]["core_shop"] = Sample("port_industry_core_shop.json")["core_shop"];
            _server.Frames["port.operations"]["end_user"] = Sample("port_operations_end_user.json")["end_user"];
        }

        private void OpenShop()
        {
            OfferShop();
            OpenTrade(TradeTerminalTab.Industry);
            Press("Core Shop");
            Follow();
        }

        [Test]
        public void TheIndustryTab_AsksForItsOrders_AndSendsNoCommand()
        {
            OpenClient();
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _sent.Clear();
            _server.Asked.Clear();
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry);
            Follow();
            CollectionAssert.IsEmpty(_sent);
            CollectionAssert.Contains(_server.Asked, BayAndFrontsAsk);
            CollectionAssert.Contains(_server.Asked, @"port.industry {""include_closed"":true,""sections"":[""orders""]}");
            Assert.IsFalse(_server.Asked.Any(ask => ask.Contains("core_shop") || ask.Contains("end_user")), "the shop is asked for when it is opened");
            StringAssert.Contains("The works: Yard Maintenance Spine, 2 of 2 slots free, booking fee 847.00cr.", Desk.BayDeskTextForTests);
            StringAssert.Contains("Order 170: fittings x1 at the works", Desk.BayDeskTextForTests);
        }

        // The done test of CL.36: three units in one order, with the fee and the days that the order then takes (B-531).
        [Test]
        public void ThreeRuns_AreShownInOneOrder_AndBookedOnTheSecondPress()
        {
            var answer = Sample("port_industry_recipe.json");
            var row = answer["recipes"]["yard"]["rows"][0];
            row["recipe"] = JsonNode.FromString("fittings");
            row["fund"] = JsonNode.Null;
            var quote = row["quote"];
            quote["quantity"] = JsonNode.FromLong(3);
            quote["ic_days"] = JsonNode.FromLong(1);
            (quote["fee_minor"], quote["fee_text"], quote["booking_fee_text"]) = (JsonNode.FromLong(79_400), JsonNode.FromString("794.00cr"), JsonNode.FromString("847.00cr"));
            answer["recipes"] = RecordedPortServer.Object(("works", BookFeed.List(row)), ("yard", JsonNode.Null));
            _server.Frames["port.industry recipe"] = answer;
            OpenTrade(TradeTerminalTab.Industry);
            Desk.SetIndustryBatchQtyForTests(3);
            Desk.TriggerFirstCatalogQuoteForTests();
            Follow();
            CollectionAssert.Contains(_server.Asked, @"port.industry {""recipe"":""carbon_feedstock"",""quantity"":3,""sections"":[""recipes""]}");
            StringAssert.Contains("Fee 794.00cr, booking fee 847.00cr, 1 IC day", Desk.BayDeskTextForTests);
            const string book = "+works/order fittings 3";
            PressBay(book);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Book fittings x3: a booking fee of 847.00cr now and a fee of 794.00cr when the work starts, in 1 IC day", Desk.BayDeskTextForTests);
            PressBay(book);
            PressBay(book);
            CollectionAssert.AreEqual(new[] { book }, _sent);
        }

        [Test]
        public void ABillNamesTheSellerAndThePrice_BeforeItIsPaid_AndOnce()
        {
            NextPurchase["offer"] = JsonNode.FromString("open");
            OpenTrade(TradeTerminalTab.Industry);
            StringAssert.Contains("carbon ore, run-of-mine: 0 of 1 delivered. Next: 1 from Stickney Yards for 60.00cr", Desk.BayDeskTextForTests);
            PressBay(PayBill);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Buy 1 of carbon ore, run-of-mine from Stickney Yards for 60.00cr", Desk.BayDeskTextForTests);
            PressBay(PayBill);
            PressBay(PayBill);
            CollectionAssert.AreEqual(new[] { PayBill }, _sent);
            Assert.AreEqual("SENT", BayLabel(PayBill));
            Follow();
            Assert.AreEqual("PAY BILL", BayLabel(PayBill));
        }

        [Test]
        public void AGoodIsListedOnTheSecondPress_WhichSaysSo()
        {
            OpenTrade(TradeTerminalTab.Industry);
            Assert.AreEqual("LIST IT", BayLabel(PayBill));
            PressBay(PayBill);
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual("CONFIRM", BayLabel(PayBill));
            StringAssert.Contains("Confirm: Have Stickney Yards list 1 of carbon ore, run-of-mine for you at 60.00cr each", Desk.BayDeskTextForTests);
            PressBay(PayBill);
            CollectionAssert.AreEqual(new[] { PayBill }, _sent);
            Assert.AreEqual("SENT", BayLabel(PayBill));
        }

        [Test]
        public void ABillWhosePriceHasChangedUnderTheFirstPress_AsksAnew()
        {
            NextPurchase["offer"] = JsonNode.FromString("open");
            OpenTrade(TradeTerminalTab.Industry);
            PressBay(PayBill);
            NextPurchase["total_minor"] = JsonNode.FromLong(9_000);
            NextPurchase["total_text"] = JsonNode.FromString("90.00cr");
            _server.Change("port.industry/orders");
            Follow();
            PressBay(PayBill);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Buy 1 of carbon ore, run-of-mine from Stickney Yards for 90.00cr", Desk.BayDeskTextForTests);
        }

        [Test]
        public void FinishedOrders_ShowOnAPress_AndARefusalShowsItsReason()
        {
            Order["closed"] = JsonNode.FromString("collected");
            OpenTrade(TradeTerminalTab.Industry);
            StringAssert.DoesNotContain("Order 170", Desk.BayDeskTextForTests);
            Press("SHOW");
            StringAssert.Contains("Order 170: fittings x1 at the works: collected.", Desk.BayDeskTextForTests);
            _server.Refusal = TooFast;
            Press("Refresh Works");
            Follow();
            StringAssert.Contains(TooFast, Desk.BayDeskTextForTests);
        }

        [Test]
        public void EveryReadyOrder_IsCollectedInTurn()
        {
            Order["phase"] = JsonNode.FromString("delivered");
            Order["can_collect"] = JsonNode.FromBool(true);
            var second = Order.Clone();
            second["id"] = JsonNode.FromLong(171);
            _server.Frames["port.industry"]["orders"]["rows"].Add(second);
            OpenTrade(TradeTerminalTab.Industry);
            Press("COLLECT ALL (2)");
            CollectionAssert.AreEqual(new[] { "+works/collect 170" }, _sent);
            // The orders are read again after the first, and no act on them goes out until the last is over.
            Follow();
            Press("SENT");
            Assert.IsFalse(Desk.BayActForTests("+works/collect 171").interactable);
            Assert.AreEqual(1, _sent.Count);
            // Its goods are on the way, and then they are in.
            Order["can_collect"] = JsonNode.FromBool(false);
            Order["settling"] = JsonNode.FromBool(true);
            _server.Change("port.industry/orders");
            Follow();
            Assert.AreEqual(1, _sent.Count);
            Order["settling"] = JsonNode.FromBool(false);
            _server.Change("port.industry/orders");
            Follow();
            CollectionAssert.AreEqual(new[] { "+works/collect 170", "+works/collect 171" }, _sent);
            Assert.IsTrue(Desk.BatchQueue.IsInFlight);
            Desk.BatchQueue.Stop(null);
            Follow();
            Follow();
            Assert.IsTrue(Desk.BayActForTests("+works/collect 171").interactable, "a run that stopped is over too");
        }

        // The server takes one act of a player at a time.
        [Test]
        public void NoActOfADeskGoesOutBesideARunOfAnotherWindow()
        {
            Order["phase"] = JsonNode.FromString("delivered");
            Order["can_collect"] = JsonNode.FromBool(true);
            OpenTrade(TradeTerminalTab.Industry);
            _coord.CoordinatorBatchQueueForTests.Enqueue(new[] { "+market/buy 1=1", "+market/buy 2=1" }, _ => { });
            PressBay("+works/collect 170");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Not sent: the commands before this one are still on their way.", Words("IndustryViewport"));
            _coord.CoordinatorBatchQueueForTests.Stop(null);
            PressBay("+works/collect 170");
            CollectionAssert.AreEqual(new[] { "+works/collect 170" }, _sent);
        }

        [Test]
        public void TheShopAndTheRegister_AreReadWhenTheShopIsOpened_AndACoreNamesItsPrice()
        {
            OpenShop();
            CollectionAssert.IsSubsetOf(new[] { @"port.industry {""sections"":[""core_shop""]}", @"port.operations {""sections"":[""end_user""]}" }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
            Assert.IsFalse(Desk.BayActForTests("+core/buy III go").interactable);
            PressBay("+core/buy II go");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Order a Class II core for 8000.00cr, made in 48 IC hours", Desk.BayDeskTextForTests);
            PressBay("+core/buy II go");
            CollectionAssert.AreEqual(new[] { "+core/buy II go" }, _sent);
        }

        [Test]
        public void ACoreIsOfferedToOnePlayer_AndNeverWithoutAPrice()
        {
            OpenShop();
            StringAssert.Contains("Name the core, the buyer and a price in credits.", Desk.BayDeskTextForTests);
            Desk.WriteCoreOfferForTests("902", "Vex", "1200.50");
            const string offer = "+core/offer #902=Vex price=120050";
            PressBay(offer);
            StringAssert.Contains("Confirm: Offer #902 to Vex for 1200.50cr", Desk.BayDeskTextForTests);
            PressBay(offer);
            CollectionAssert.AreEqual(new[] { offer }, _sent);
        }

        [Test]
        public void TheWorldWindow_HasTheSameRegister_AndRegistersOnTheSecondPress()
        {
            OfferShop();
            OpenClient();
            Open(SceneIntelTab.RecordTickets);
            StringAssert.StartsWith("You are not registered as a Class III end user", World.EndUserSummarySnapshot);
            Press("REGISTER");
            CollectionAssert.IsEmpty(_sent);
            Press("CONFIRM: Register as a Class III end user for 2500.00cr, once");
            CollectionAssert.AreEqual(new[] { "+enduser/apply go" }, _sent);
            // It went out once, and the register is read again.
            World.ClickEndUserActionForTests();
            World.ClickEndUserActionForTests();
            Assert.AreEqual(1, _sent.Count);
            _server.Asked.Clear();
            _server.Pass(AnsweredMs);
            CollectionAssert.Contains(_server.Asked, @"port.operations {""sections"":[""end_user""]}");
        }
    }
}
