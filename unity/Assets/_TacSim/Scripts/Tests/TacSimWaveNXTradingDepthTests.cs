using NUnit.Framework;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    public sealed class TacSimWaveNXTradingDepthTests
    {
        [Test]
        public void Formatters_EmitExactServerCommands_ForBidOtcOrgLotsAndLockerSell()
        {
            Assert.AreEqual(
                "+market/post lot#0123456789abcdef price=25000 days=14 to=Vex as=house_kestrel market=stickney",
                TacSimEconomyParsers.FormatPersonalPostCommand(
                    "lot#0123456789abcdef", 250m, 14, "Vex", "house_kestrel", "stickney"));

            Assert.AreEqual(
                "+market/bid tacsim:metal_ore qty=20 price=6500 into=202 days=5 to=#19 market=ceres",
                TacSimEconomyParsers.FormatPersonalBidCommand(
                    "metal_ore", 20, 65m, 202UL, 5, "#19", "ceres"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalBidCommand("metals", 0, 100m, 202UL));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatPersonalBidCommand("metals", 5, 100m, 0UL));

            Assert.AreEqual("@inv/lot lot#0123456789abcdef", TacSimEconomyParsers.FormatInvLotInspectCommand("0123456789abcdef"));
            Assert.AreEqual("@inv/crystallize 101/metals=6/80", TacSimEconomyParsers.FormatInvCrystallizeCommand(101UL, "metals", 6, 80));
            Assert.AreEqual("@inv/crystallize 101/metals=6", TacSimEconomyParsers.FormatInvCrystallizeCommand(101UL, "metals", 6, 0));

            Assert.AreEqual("+market/sell 77=5 from=202", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, false, 202UL));
            Assert.AreEqual("+market/sell 77=all from=202", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, true, 202UL));
            Assert.AreEqual("+market/sell 77=all", TacSimTradeAndShipState.FormatOneClickSellCommand(77UL, 5, true));
        }
    }
}
