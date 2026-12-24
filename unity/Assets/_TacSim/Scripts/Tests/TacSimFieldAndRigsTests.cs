using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimFieldAndRigsTests
    {
        [Test]
        public void TheCommandsAreSafe_AndNoneIsHiddenFromTheLog()
        {
            Assert.AreEqual("+field/mark bearing ne close=hostile", TacSimFieldAndRigsCommands.BuildFieldMarkContactCommand("NE", "close"));
            Assert.AreEqual("+field/fire sw", TacSimFieldAndRigsCommands.BuildFieldFireContactCommand("sw", null));
            Assert.AreEqual("+field/mark bearing e=hostile", TacSimFieldAndRigsCommands.BuildFieldMarkContactCommand("E"));
            Assert.AreEqual("+field/mark ahuna_port#2/B=hostile", TacSimFieldAndRigsCommands.BuildFieldMarkPartyCommand("ahuna_port", 2, "b", "hostile"));
            Assert.AreEqual("+field/void", TacSimFieldAndRigsCommands.BuildFieldVoidCommand());
            Assert.AreEqual("+tv/lease go", TacSimFieldAndRigsCommands.BuildTvLeaseCommand(null));
            Assert.AreEqual("+tv/lease escort go", TacSimFieldAndRigsCommands.BuildTvLeaseCommand("escort"));
            Assert.IsNull(TacSimFieldAndRigsCommands.BuildTvLeaseCommand("escort go; x"));
            Assert.AreEqual("+tv/1 board", TacSimFieldAndRigsCommands.BuildTvBoardCommand(1, board: true));
            Assert.AreEqual("+tv/1 leave", TacSimFieldAndRigsCommands.BuildTvBoardCommand(1, board: false));
            Assert.AreEqual("+tv/2 posture guard", TacSimFieldAndRigsCommands.BuildTvPostureCommand(2, "guard"));
            Assert.AreEqual("+tv/1 lease return go", TacSimFieldAndRigsCommands.BuildTvReturnCommand(1));
            Assert.AreEqual("+tv/1 plan clear", TacSimFieldAndRigsCommands.BuildTvPlanClearCommand(1));
            Assert.AreEqual("+tv/quiet on", TacSimFieldAndRigsCommands.BuildTvQuietCommand(true));
            Assert.IsNull(TacSimFieldAndRigsCommands.BuildFieldMarkPartyCommand("ahuna_port", 2, "BB", "hostile"));
            Assert.IsNull(TacSimFieldAndRigsCommands.BuildFieldMarkPartyCommand("ahuna_port", 0, "B", "hostile"));
            Assert.IsNull(TacSimFieldAndRigsCommands.BuildFieldMarkPartyCommand("a b", 2, "B", "hostile"));

            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+field"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+field/fire ne"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+field/void"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv/lease escort"));
            Assert.IsFalse(TacSimUiCommandSanitizer.IsBackgroundUiQuery("+tv/1 board"));
        }
    }
}
