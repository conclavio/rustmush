using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using TacSim.World;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>What each shop offers for what is in the hold.</summary>
    public sealed partial class TacSimShopWindowTests
    {
        [Test]
        public void TheHoldCountsInTheUnitOfEachGood()
        {
            IsAt("ceres", Lot("star_iron_ore", 10).Replace(@"""unit"":""t""", @"""unit"":""case"""));
            Asks(TacSimShops.OpenHold);
            StringAssert.Contains("10 cases", Hud.HoldView.Words);
            Assert.AreEqual("3|300.00cr each|70.00cr/t|1 case|2 boxes|1 crew-day|0 crew-days|51 t", string.Join("|", TacSimFeedWords.Amount(3, "each"), TacSimFeedWords.Rate("300.00cr", "each"), TacSimFeedWords.Rate("70.00cr", "t"), TacSimFeedWords.Amount(1, "case"), TacSimFeedWords.Amount(2, "box"),
                TacSimFeedWords.Amount(1, "crew_day"), TacSimFeedWords.Amount(0, "crew_day"), TacSimFeedWords.Amount(51, "t")));
        }

        [Test]
        public void SellAllCountsTheWholeHoldInEveryShop()
        {
            string Wanted(string good, int quantity, int bid) => $@"{Lot(good, quantity).TrimEnd().TrimEnd('}')},""bid_here"":{{""listing"":{bid},""qty"":500,""unit_price_minor"":5000,""price_text"":""50.00cr""}}}}";
            IsAt("ceres", string.Join(",", Wanted("ice_ore", 5, 2), Wanted("metal_ore", 10, 1), Wanted("carbon_ore", 5, 3)));
            string all = null;
            foreach (string shop in new[] { "metals", "ice", "stores", "arms", null })
            {
                Hud.OpenTradeAndSailingModal("PORT", openSailingTab: false, shop);
                Hud.Exchange.Pick(TacSimTradeView.InHold);
                Assert.AreEqual(shop, Hud.Trade.OpenShopId, "the player finds the shop again behind the pill For sale");
                Assert.AreEqual((3, "ice_ore=5, metal_ore=10, carbon_ore=5"), (Hud.VisibleVendorHoldRowCount, Hud.VendorHoldSummarySnapshot), shop);
                string label = Hud.ExchangeSellAllButtonLabelSnapshot;
                StringAssert.StartsWith("Sell all 3 lots +", label, shop);
                Assert.AreEqual(all ??= label, label, shop);
            }
        }
    }
}
