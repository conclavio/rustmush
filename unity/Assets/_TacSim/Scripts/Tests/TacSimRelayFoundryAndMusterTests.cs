using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimRelayFoundryAndMusterTests
    {
        [Test]
        public void BuildsSafeCommandsAndHidesNoneOfThem()
        {
            Assert.AreEqual("+relaypair/stock", TacSimRelayFoundryAndMusterState.BuildRelayPairStockCommand());
            Assert.AreEqual("+relaypair/collect wo#0123456789abcdef", TacSimRelayFoundryAndMusterState.BuildRelayPairCollectCommand("wo#0123456789ABCDEF"));
            Assert.AreEqual("+relaypair/load #901", TacSimRelayFoundryAndMusterState.BuildRelayPairCargoCommand(true, "901"));
            Assert.AreEqual("+relaypair/unload #901", TacSimRelayFoundryAndMusterState.BuildRelayPairCargoCommand(false, "#901"));
            Assert.AreEqual("+relaypair/discover #901", TacSimRelayFoundryAndMusterState.BuildRelayPairDiscoverCommand("#901"));
            Assert.AreEqual("+relayfleet/fund", TacSimRelayFoundryAndMusterState.BuildRelayFleetFundCommand());
            Assert.AreEqual("+relayfleet/consent yes", TacSimRelayFoundryAndMusterState.BuildRelayFleetConsentCommand());
            Assert.AreEqual("+relayfleet/refit wo#0123456789abcdef", TacSimRelayFoundryAndMusterState.BuildRelayFleetRefitCommand("0123456789abcdef"));
            Assert.AreEqual("+relayfleet/remove", TacSimRelayFoundryAndMusterState.BuildRelayFleetRemoveCommand());
            Assert.AreEqual("+muster/lock op12", TacSimRelayFoundryAndMusterState.BuildMusterLockCommand("12"));
            Assert.IsNull(TacSimRelayFoundryAndMusterState.BuildRelayFleetRefitCommand("short"));

            // No window reads their answers, so whoever asks sees them in the log.
            foreach (string typed in new[] { "+relaypair", "+relaypair/stock", "+relayfleet", "+relayfleet/fund", "+muster op12", "+muster/lock op12" })
                Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery(typed), typed);
        }
    }
}
