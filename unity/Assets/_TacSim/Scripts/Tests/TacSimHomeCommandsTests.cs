using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimHomeCommandsTests
    {
        [Test]
        public void ACommandNamesTheHomeAndTheGuestByNumber()
        {
            Assert.AreEqual("+guest add Ilse home=#14", TacSimHomeCommands.BuildGuestAddCommand(" Ilse ", "14"));
            Assert.AreEqual(string.Empty, TacSimHomeCommands.BuildGuestAddCommand("Bad\n@shutdown", "14"));
            Assert.AreEqual("+guest remove #11 home=#14", TacSimHomeCommands.BuildGuestRemoveCommand("#11", "14"));
            Assert.AreEqual("+home/leave #14", TacSimHomeCommands.BuildHomeLeaveCommand("14"));
            // The game would take the only home.
            Assert.AreEqual(string.Empty, TacSimHomeCommands.BuildGuestAddCommand("Ilse", null));
            Assert.AreEqual(string.Empty, TacSimHomeCommands.BuildGuestRemoveCommand("#11", null));
            Assert.AreEqual(string.Empty, TacSimHomeCommands.BuildGuestRemoveCommand(null, "14"));
            Assert.AreEqual(string.Empty, TacSimHomeCommands.BuildHomeLeaveCommand(null));
        }

        [Test]
        public void ACommandOnAStationNamesTheUnitByNumber()
        {
            Assert.AreEqual("+focus #88/drill", TacSimEconomyParsers.FormatStationFocusCommand("Rig 1 (#88)", "drill"), "B-080");
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.FormatStationFocusCommand("Rig 1", "drill"), "B-080: a name alone finds nothing from inside the unit");
        }

        [Test]
        public void NoCommandIsHiddenWhoseDeskReadsAFeed()
        {
            // The trade window still asks for it.
            Assert.IsTrue(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stations"));
            foreach (string typed in new[] { "+home", "+guest", "+home/leave #14", "+guest add Ilse", "+focus", "+focus Phoenix/helm", "+relay", "+relay/receipts", "+relay/buy 9" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(typed), typed);
        }
    }
}
