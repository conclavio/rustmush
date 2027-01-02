using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Arena;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimGroundCombatTacticsTests
    {

        [Test]
        public void FormatSquadOrders_HandleDefaultsAndDetachmentPrefill()
        {
            Assert.AreEqual(
                "ORDER ALL SCREEN 270",
                TacSimGroundCombatTactics.FormatSquadOrderCommand(null, "screen", "270"));
            Assert.AreEqual(
                "ORDER ALL SUPPORT",
                TacSimGroundCombatTactics.FormatSquadOrderCommand(null, "support"));
            Assert.AreEqual(
                "ORDER DT:7:8:9 ALL WITHDRAW",
                TacSimGroundCombatTactics.FormatSquadOrderCommand("ORDER DT:7:8:9 ALL ", "withdraw"));

            Assert.AreEqual("sim ai class 0", TacSimGroundCombatTactics.BuildSimAiClassCommand("0"));
            Assert.AreEqual("sim ai class II", TacSimGroundCombatTactics.BuildSimAiClassCommand("ii"));
            Assert.AreEqual("sim ai class III", TacSimGroundCombatTactics.BuildSimAiClassCommand("III"));
            Assert.AreEqual("sim ai class I", TacSimGroundCombatTactics.BuildSimAiClassCommand("invalid"));
            Assert.AreEqual("sim mind Standard profile Sniper", TacSimGroundCombatTactics.BuildSimMindProfileCommand("sniper", false));
            Assert.AreEqual("sim ai mind Standard profile Hunter", TacSimGroundCombatTactics.BuildSimMindProfileCommand("hunter", true));
            Assert.AreEqual("sim ai mind none", TacSimGroundCombatTactics.BuildSimMindProfileCommand("none", true));
        }
    }
}
