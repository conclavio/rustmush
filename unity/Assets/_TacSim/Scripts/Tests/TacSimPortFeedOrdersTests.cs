using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The orders on the older tab of the works, against the recorded server. They go with that tab: <see cref="TacSimWorksOrdersTests"/> holds the list that stands in its place.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string PayBill = "+works/buy 170=carbon_ore";

        private JsonNode Order => _server.Frames["port.industry"]["orders"]["rows"][0];
        private JsonNode NextPurchase => Order["bill"][1]["next_purchase"];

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
    }
}
