using System.Linq;
using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed partial class TacSimPlaceAboutTests
    {
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void TheLegBuilderAndThePlanLieUnderEachOther(bool told, bool quest)
        {
            OpenDeskWithAllPorts(told, quest);
            _hud.Sailing.Show(TacSimSailingPage.Plan);
            var below = new[] { "PlanRow1", "PlanRow2", "OrderRow3", "OrderLegPreviewStrip", "SailingOutputViewport" }.Select(Named).ToList();
            for (int i = 1; i < below.Count; i++) Assert.LessOrEqual(below[i].offsetMax.y, below[i - 1].offsetMin.y, below[i].name);
            Assert.IsTrue(_hud.IsSailingLegPreviewVisible);
        }
    }
}
