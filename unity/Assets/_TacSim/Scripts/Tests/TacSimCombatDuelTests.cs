using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimCombatDuelTests
    {
        [Test]
        public void CombatDuelModel_ComputesRangeAccuracyBreachTtkThermalAndSpaceScreen()
        {
            var tankDraft = TacSimContentWizardModel.BuildNewUnitDraft("duel_tank", "Duel Tank", "line_tank");
            var tank = TacSimUnitDesignerModel.Parse(tankDraft.Primary.Doc);
            Assert.IsNotNull(tank);

            var close = TacSimCombatDuelModel.SimulateUnitDuel(tank, "line_tank", 800.0, "front");
            var far = TacSimCombatDuelModel.SimulateUnitDuel(tank, "line_tank", 2800.0, "front");
            Assert.AreEqual(1, close.Weapons.Count);
            Assert.Greater(close.TotalEffectiveDps, far.TotalEffectiveDps);
            Assert.IsTrue(close.TimeToBreachS.HasValue);
            Assert.IsTrue(close.TimeToKillS.HasValue);
            Assert.Greater(close.TimeToKillS.Value, close.TimeToBreachS.Value);

            var warship = TacSimCombatDuelModel.SimulateSpaceTorpedoScreen(1, 2, 2);
            Assert.AreEqual(0, warship.LeakerCount);
            Assert.AreEqual("Warship Screen (Stops Salvo)", warship.ScreenRating);

            var hauler = TacSimCombatDuelModel.SimulateSpaceTorpedoScreen(0, 2, 2);
            Assert.AreEqual(1, hauler.LeakerCount);
            Assert.AreEqual(180, hauler.ExpectedHullDamage);
            Assert.AreEqual("Hauler Screen (Leaks)", hauler.ScreenRating);
        }
    }
}
