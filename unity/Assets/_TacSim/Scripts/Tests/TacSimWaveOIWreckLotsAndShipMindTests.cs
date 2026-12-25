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

        /// <summary>Their desks read feeds, so who types one reads the answer in the log.</summary>
        [Test]
        public void NoCommandOfTheVaultsAndOfTheMindAboardIsHidden()
        {
            foreach (string cmd in new[]
            {
                "@salvage/status", "@inv/show 9", "@inv/reservations 9", "@vault/list", "@vault/show #7", "@salvage/recover 412/7/lot#00000000000000a9=9",
                "+ship/mind", "+ship/mind filed:21 go", "+ship/mind off go"
            })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(cmd), cmd);
        }
    }
}
