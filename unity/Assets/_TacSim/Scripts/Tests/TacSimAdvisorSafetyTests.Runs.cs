using NUnit.Framework;

namespace TacSim.Tests
{
    /// <summary>The runs that the sailing desk offers.</summary>
    public sealed partial class TacSimAdvisorSafetyTests
    {
        [Test]
        public void TradeRuns_GoToTheDeskWhereTheyAreCheckedAndFiledWhole() => WithRuns((hud, emitted, Sends) =>
        {
            hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: true);
            StringAssert.Contains("BACKHAUL", hud.SailingBackhaulSummarySnapshot);
            Assert.IsTrue(hud.IsSailingBackhaulButtonVisible);
            Assert.IsTrue(hud.IsTopBulletinLoopInteractable);
            emitted.Clear();
            Sends(hud.TriggerQueueDestinationBackhaulForTests());
            Sends(hud.TriggerQueueTopBulletinLoopForTests());
        });
    }
}
