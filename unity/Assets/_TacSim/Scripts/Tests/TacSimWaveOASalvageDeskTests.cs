using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimWaveOASalvageDeskTests
    {
        [Test]
        public void Formatters_AndSanitizer_WriteTheLinesOfTheSalvage()
        {
            Assert.AreEqual("+salvage/contest #801", TacSimEconomyParsers.FormatSalvageContestCommand("801", "", false));
            Assert.AreEqual("+salvage/contest #801=procedure go", TacSimEconomyParsers.FormatSalvageContestCommand("801", "procedure", true));
            Assert.AreEqual("+salvage/contest #801=right", TacSimEconomyParsers.FormatSalvageContestCommand("#801", "right", false));
            Assert.AreEqual("+salvage/inspect #801", TacSimEconomyParsers.FormatSalvageInspectCommand("801"));
            Assert.AreEqual("+salvage/report #801=Maren go", TacSimEconomyParsers.FormatSalvageReportCommand("#801", "Maren", true));
            Assert.AreEqual("+salvage/authorize #801=Maren until=1800000000 go", TacSimEconomyParsers.FormatSalvageAuthorizeCommand("801", "Maren", 1800000000L, true));
            Assert.AreEqual("+salvage/authorize occator/A1=Maren", TacSimEconomyParsers.FormatSalvageAuthorizeCommand("occator/A1", "Maren", null, false));
            Assert.AreEqual("+salvage/retrieve #801=ceres fee=450 go", TacSimEconomyParsers.FormatSalvageRetrieveCommand("801", "ceres", 450, true));
        }
    }
}
