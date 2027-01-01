using System.Linq;
using NUnit.Framework;

namespace TacSim.Tests
{
    public sealed partial class TacSimPlaceAboutTests
    {
        [TestCase(true, false)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void TheLegBuilderAndThePlanLieUnderThePorts(bool told, bool quest)
        {
            OpenDeskWithAllPorts(told, quest);
            var below = new[] { "CorridorPortBar", "SailingQuestBanner", "OrderRow2", "OrderRow3", "OrderLegPreviewStrip" }
                .Where(name => quest || name != "SailingQuestBanner").Select(Named).ToList();
            for (int i = 1; i < below.Count; i++) Assert.LessOrEqual(below[i].offsetMax.y, below[i - 1].offsetMin.y, below[i].name);
            Assert.IsTrue(_hud.IsSailingLegPreviewVisible);
            var output = Named("SailingOutputViewport");
            Assert.LessOrEqual(output.offsetMax.y, below.Last().offsetMin.y);
            if (!told) Assert.AreEqual(quest ? -250f : -218f, output.offsetMax.y, "an older server has the desk as it was");
            Chips().Single(chip => Words(chip).Contains("Aitken")).onClick.Invoke();
            Assert.GreaterOrEqual(-Named("SailingOrdersCardsPanel").offsetMin.y, 55f, "a row of the plan shows with its buttons");
        }
    }
}
