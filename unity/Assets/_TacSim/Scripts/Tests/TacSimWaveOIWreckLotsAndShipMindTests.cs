using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOIWreckLotsAndShipMindTests
    {
        [Test]
        public void TheCommandsOnAVaultAndOnTheCargoOfALostShip()
        {
            Assert.AreEqual("lot#00000000000000a9", TacSimEconomyParsers.NormalizeInventoryLotId("00000000000000a9"));
            Assert.AreEqual("@salvage/recover 412/7/lot#00000000000000a9=9", TacSimEconomyParsers.FormatInvSalvageRecoverCommand("#412", "#7", "00000000000000a9", "#9"));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatInvSalvageRecoverCommand("412", "7", "00000000000000a9", "7"));

            Assert.AreEqual("@inv/show 9", TacSimEconomyParsers.FormatInvShowCommand("#9"));
            Assert.AreEqual("@inv/reservations 9", TacSimEconomyParsers.FormatInvReservationsCommand("#9"));
        }
    }
}
