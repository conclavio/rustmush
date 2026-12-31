using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>What the quest says over the board of a shop.</summary>
    public sealed partial class TacSimShopWindowTests
    {
        [Test]
        public void OfAQuestWithTwoGoodsTheGoodOfTheOpenShopIsNamed()
        {
            IsAt("ceres", tank: 0, stores: 0);
            Wants(("metals", 60), (Fuel, 40), ("provisions", 30));
            Invoke("OpenServiceDeskModal", "desk:shop:stores");
            StringAssert.Contains("buy 30 crew-days of voyage provisions · 0 of 30 crew-days aboard · also 60 t of metal concentrate and 40 t of reaction mass", Hud.ExchangeQuestBannerText);
        }

        [Test]
        public void TheGoodsOfTheQuestInAnotherShopHaveNoActInThisOne()
        {
            IsAt("ceres");
            Wants(("metals", 60));
            Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false, "ice");
            StringAssert.Contains("buy 60 t of metal concentrate", Hud.ExchangeQuestBannerText);
            Assert.IsNull(Act, "the line over the board leads to the shop");
            // In the hold no shop is open.
            Pill(TacSimTradeView.InHold).onClick.Invoke();
            Assert.AreEqual("Set the lot to 60", Act?.Label);
            Hud.ShowShop("metals");
            Hud.Exchange.SetLot(10);
            Assert.AreEqual("Set the lot to 60", Act?.Label);
        }

        private TacSimAct Act => TacSimTradeCall.Of(Hud, Hud.Exchange.View)?.Act;
    }

    /// <summary>The supplies for the trip, over the board of a shop.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void TheTopUpBuysTheSameInAShopAsInTheWholePort()
        {
            HasEmptyTanks();
            OpenTrade(TradeTerminalTab.Exchange);
            ReadChart();
            Trade.PickTrip("stickney");
            Frames(3);
            string Label() => _coord.Hud.ExchangeRouteTopUpAllLabelSnapshot;
            _coord.Hud.ShowShop(null);
            string whole = Label();
            StringAssert.StartsWith("Top up for Stickney Yards ", whole);
            _coord.Hud.ShowShop("arms");
            Assert.AreEqual(whole, Label());
        }
    }
}
