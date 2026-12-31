using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>What stands over the board of a shop: the quest, and cargo to load.</summary>
    public sealed partial class TacSimShopWindowTests
    {
        [Test]
        public void TheLoaderOfCargoStandsInTheShopOfItsGood()
        {
            var frame = Frame("ceres");
            frame["market_bulletins"] = JsonNode.Parse(@"{""published_ic_day"":24,""age_ic_hours"":1,""cadence"":""daily"",""by_good"":{""metals"":[
                {""venue"":""stickney"",""port_id"":""stickney"",""port_name"":""Stickney Yards"",""best_bid_minor"":28000,""best_bid_text"":""280.00cr"",""best_bid_qty"":40,""is_current_port"":false}]}}");
            Trade.ApplyPortTradeFeed(frame);
            Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false);
            Assert.IsTrue(Hud.IsExchangeProfitLoadVisible, "the whole port");
            Hud.ShowShop("metals");
            Assert.IsTrue(Hud.IsExchangeProfitLoadVisible, "metals");
            Hud.ShowShop("ice");
            Assert.IsFalse(Hud.IsExchangeProfitLoadVisible, "ice");
        }

        [Test]
        public void OfAQuestWithTwoGoodsTheGoodOfTheOpenShopIsNamed()
        {
            IsAt("ceres", tank: 0, stores: 0);
            Wants(("metals", 60), (Fuel, 40), ("provisions", 30));
            Invoke("OpenServiceDeskModal", "desk:shop:stores");
            StringAssert.Contains("PROVISIONS", Named("ExchangeQuestNeedBanner").GetComponentInChildren<Text>().text);
        }
    }

    /// <summary>The supplies for the trip, over the board of a shop.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void TopUpAllBuysTheSameInAShopAsInTheWholePort()
        {
            HasEmptyTanks();
            OpenTrade(TradeTerminalTab.Exchange);
            ReadChart();
            Trade.SelectedDestinationPort = "stickney";
            Frames(3);
            string Label() => _coord.Hud.IsExchangeRouteTopUpAllVisible ? _coord.Hud.ExchangeRouteTopUpAllLabelSnapshot : null;
            _coord.Hud.ShowShop(null);
            string whole = Label();
            Assert.IsNotNull(whole);
            _coord.Hud.ShowShop("arms");
            Assert.AreEqual(whole, Label());
        }
    }
}
