using NUnit.Framework;

namespace TacSim.Tests
{
    /// <summary>The load over the board of the port.</summary>
    public sealed partial class TacSimAdvisorSafetyTests
    {
        [Test]
        public void TheLoadOverTheBoard_GoesToTheDeskWhereItIsCheckedAndFiledWhole() => WithRuns((hud, emitted, Sends) =>
        {
            hud.OpenTradeAndSailingModal("CERES EXCHANGE", openSailingTab: false);
            Assert.IsTrue(ButtonIsShown(hud.gameObject, "QUEUE LOOP"));
            Sends(hud.TriggerExchangeProfitLoadQueueLoopForTests());
        });
    }
}
