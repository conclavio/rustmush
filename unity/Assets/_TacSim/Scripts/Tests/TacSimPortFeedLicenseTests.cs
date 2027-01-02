using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The prospecting license on the character sheet, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        // ---- The license --------------------------------------------------------------------------------

        [Test]
        public void TheSheetBuysATermOfTheLicenseWithTheServersPrice()
        {
            var license = Section("port.operations", "license");
            OpenSheet(CharacterSheetTab.Pilot);
            StringAssert.Contains("in force, ", Sheet.PilotSummarySnapshot);
            Assert.IsFalse(Sheet.PressLicense());
            StringAssert.Contains($"Press again to send: pays {license.Str("fee_text")} for 7 days (168 game days) of the prospecting license", Sheet.PilotSummarySnapshot);
            Assert.IsTrue(Sheet.PressLicense());
            CollectionAssert.AreEqual(new[] { "+license/buy go" }, _sent);
            license.RemoveKey("fee_text");
            Hint("license", "port.operations");
            Sheet.RefreshContents();
            Assert.IsFalse(Sheet.PressLicense());
            StringAssert.Contains("The server did not say all of its terms.", Sheet.PilotSummarySnapshot);
        }

        [Test]
        public void ALicenseThatDoesNotReadIsNoMissingOne()
        {
            Set(Section("port.operations", "license"), @"{""record_unreadable"":true,""status"":null,""authorized"":null}");
            OpenSheet(CharacterSheetTab.Pilot);
            StringAssert.Contains("cannot be read", Sheet.PilotSummarySnapshot);
            Assert.IsNull(TacSimTreasury.LicenseStands(Trade.Charter.License).Valid);
        }
    }
}
