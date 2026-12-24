using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimTravelSeatsOrdersTests
    {
        [Test]
        public void CommandBuildersAndSilentQueryRulesAreSafe()
        {
            Assert.AreEqual("+stakeout Gate Seven", TacSimTravelSeatsOrdersState.BuildStakeoutStartCommand("Gate\nSeven"));
            string longName = string.Join(" ", new string('a', 40), new string('b', 40));
            Assert.AreEqual("+stakeout " + longName, TacSimTravelSeatsOrdersState.BuildStakeoutStartCommand(longName), "the whole name, however long it is");
            Assert.AreEqual("+intercept Red Courier", TacSimTravelSeatsOrdersState.BuildInterceptCommand("Red Courier"));
            Assert.AreEqual("+intercept/release Red Courier", TacSimTravelSeatsOrdersState.BuildInterceptReleaseCommand("Red Courier"));
            Assert.AreEqual("+seat/accept op12/seat4", TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand("12", "4"));
            Assert.AreEqual("+seat/activate op12/seat4", TacSimTravelSeatsOrdersState.BuildSeatActivateCommand("op12", "seat4"));
            Assert.AreEqual("+orders/ack #11", TacSimTravelSeatsOrdersState.BuildOrderAckCommand("11"));
            Assert.AreEqual("+order Phoenix=Hold orbit", TacSimTravelSeatsOrdersState.BuildOrderIssueCommand("Phoenix=", "Hold\norbit"));
            Assert.IsNull(TacSimTravelSeatsOrdersState.BuildSeatAcceptCommand("0", "seat4"));

            // Their desk reads a feed or has no window, so who types one reads the answer in the log.
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel/status"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel Stickney"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+travel/cancel"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stakeout"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+stakeout Gate Seven"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+seat/list"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+seat/accept op12/seat4"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+orders"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+orders/ack #11"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+order Phoenix=Go"));
        }
    }
}
