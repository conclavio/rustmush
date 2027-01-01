using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The runs that the sailing desk offers.</summary>
    public sealed partial class TacSimAdvisorSafetyTests
    {
        [Test]
        public void TradeRuns_GoToTheDeskWhereTheyAreCheckedAndFiledWhole() => WithRuns((hud, emitted, Sends) =>
        {
            hud.OpenSailing(TacSimSailingPage.Plan);
            StringAssert.Contains("BACKHAUL", hud.SailingBackhaulSummarySnapshot);
            Assert.IsTrue(hud.IsSailingBackhaulButtonVisible);
            Assert.IsTrue(hud.IsTopBulletinLoopInteractable);
            emitted.Clear();
            Sends(hud.TriggerQueueDestinationBackhaulForTests());
            Sends(hud.TriggerQueueTopBulletinLoopForTests());
        });
    }
}
