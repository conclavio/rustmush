using System.Linq;
using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The departures that the leg builder files, against a recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void ADepartureOfTheLegBuilderKeepsItsArrivalUntilTheSecondPress()
        {
            _server.Frames["port.fleet"]["hulls"] = HullsFeed.With().Data;
            OpenTrade(TradeTerminalTab.Sailing);
            Follow();
            var hud = _coord.Hud;
            foreach (var (arrive, sends) in new[] { ("+8h", "+ship/order depart ceres arrive=+8h"), ("07:10", "+ship/order depart ceres arrive=07:10") })
            {
                hud.SetSailingDepartLegForTests("ceres", arrive: arrive);
                Assert.IsTrue(hud.TriggerQueueCustomSailingLegForTests());
                CollectionAssert.IsEmpty(_sent, "a departure waits for the second press");
                Follow();
                Assert.AreEqual(sends, hud.SailingLegPreviewCommandSnapshot);
                Assert.IsTrue(hud.TriggerQueueCustomSailingLegForTests());
                Assert.AreEqual(sends, _sent.Single());
                Assert.AreEqual("+ship/order depart ceres", hud.SailingLegPreviewCommandSnapshot, "the next departure begins with the soonest arrival");
                _sent.Clear();
            }
        }

        [Test]
        public void ALaterLegCanBeFiledBackToThePortWhereSheLies()
        {
            OpenTrade(TradeTerminalTab.Sailing);
            Trade.PickTrip("isidis");
            Follow();
            var hud = _coord.Hud;
            // Without a departure on the plan the builder has only the ports that she can clear for.
            hud.ReadHulls(HullsFeed.With());
            hud.SetSailingDepartLegForTests("stickney");
            Assert.AreEqual("+ship/order depart isidis", hud.SailingLegPreviewCommandSnapshot);
            hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, HullsFeed.Step(1, "", HullsFeed.Depart("ceres"), "stickney"))));
            hud.SetSailingDepartLegForTests("");
            for (int i = 0; i < 20 && !hud.SailingLegPreviewCommandSnapshot.EndsWith("depart stickney"); i++)
                hud.GetComponentsInChildren<UnityEngine.UI.Button>(true).First(button => Label(button)?.StartsWith("To: ") == true).onClick.Invoke();
            Assert.AreEqual("+ship/order depart stickney", hud.SailingLegPreviewCommandSnapshot);
        }
    }
}
