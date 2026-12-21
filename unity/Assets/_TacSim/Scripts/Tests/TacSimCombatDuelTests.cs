using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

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

        [Test]
        public void CombatDuelModel_EnforcesDoc49BeamRuleSideFacetsAmmoDryOutBipedAndIncomingThreats()
        {
            var tankDraft = TacSimContentWizardModel.BuildNewUnitDraft("doc49_tank", "Doc49 Tank", "line_tank");
            var tank = TacSimUnitDesignerModel.Parse(tankDraft.Primary.Doc);
            Assert.IsNotNull(tank);

            // Side facet maps left/right (250), not front (400)
            Assert.AreEqual(400, TacSimCombatDuelModel.FacetArmorForUnit(tank, "front"));
            Assert.AreEqual(250, TacSimCombatDuelModel.FacetArmorForUnit(tank, "side"));
            Assert.AreEqual(150, TacSimCombatDuelModel.FacetArmorForUnit(tank, "rear"));

            var mirrorSide = TacSimCombatDuelModel.SimulateUnitDuel(tank, "mirror", 800.0, "side");
            Assert.AreEqual(250, mirrorSide.TargetArmor);
            Assert.AreEqual(3, mirrorSide.IncomingThreats.Count);
            Assert.Less(mirrorSide.IncomingThreats[0].BreachSideS.Value, mirrorSide.IncomingThreats[0].BreachFrontS.Value);

            var biped = TacSimCombatDuelModel.SimulateUnitDuel(tank, "biped_mk1", 800.0, "front");
            Assert.AreEqual("Biped Walker Mk1", biped.TargetLabel);
            Assert.AreEqual(450, biped.TargetArmor);

            // Beam 1/5th armor rule
            for (int i = 0; i < tank.Components.Count; i++)
                if (tank.Components[i].RoleKind == "weapon") tank.Components[i].RefId = "tacsim.weapon.laser_mk1";
            var laserDuel = TacSimCombatDuelModel.SimulateUnitDuel(tank, "line_tank", 600.0, "front");
            Assert.AreEqual("beam", laserDuel.Weapons[0].Delivery);
            Assert.AreEqual(laserDuel.TotalEffectiveDps * TacSimCombatDuelModel.BeamArmorMultiplier, laserDuel.TotalArmorEffectiveDps, 0.15);

            // 4-round missile rack runs dry vs Heavy Tank
            for (int i = 0; i < tank.Components.Count; i++)
                if (tank.Components[i].RoleKind == "weapon") tank.Components[i].RefId = "tacsim.weapon.missile_lr";
            var missileDuel = TacSimCombatDuelModel.SimulateUnitDuel(tank, "heavy_mk1", 2500.0, "front");
            Assert.AreEqual(120, missileDuel.Weapons[0].AmmoEnduranceS);
            Assert.IsTrue(missileDuel.RunsDryBeforeKill);
        }

        [Test]
        public void CombatDuelModel_ScalesBurstHeatAndSupportsWeaponOverrides()
        {
            var tankDraft = TacSimContentWizardModel.BuildNewUnitDraft("burst_laser_tank", "Burst Laser Tank", "line_tank");
            var tank = TacSimUnitDesignerModel.Parse(tankDraft.Primary.Doc);
            for (int i = 0; i < tank.Components.Count; i++)
                if (tank.Components[i].RoleKind == "weapon") tank.Components[i].RefId = "tacsim.weapon.pulse_burst_mk2";

            var overrides = new System.Collections.Generic.Dictionary<string, DuelWeaponSpec>
            {
                ["tacsim.weapon.pulse_burst_mk2"] = new DuelWeaponSpec
                {
                    Label = "Mk2 Burst Laser",
                    Delivery = "beam",
                    CycleMs = 5000,
                    Burst = 3,
                    Damage = 50,
                    Heat = 10,
                    CountPerLoad = 300,
                }
            };
            var res = TacSimCombatDuelModel.SimulateUnitDuel(tank, "line_tank", 600.0, "front", overrides);
            Assert.AreEqual("Mk2 Burst Laser", res.Weapons[0].Label);
            Assert.AreEqual(6.0, res.Weapons[0].HeatPerSec, 0.01);

            // Out-of-range laser does not trigger overheating or add firing heat
            overrides["tacsim.weapon.pulse_burst_mk2"].MaxRangeM = 2000.0;
            var outOfRange = TacSimCombatDuelModel.SimulateUnitDuel(tank, "line_tank", 3500.0, "front", overrides);
            Assert.IsFalse(outOfRange.Weapons[0].InRange);
            Assert.IsFalse(outOfRange.OverheatTimeS.HasValue);
            Assert.IsTrue(outOfRange.ThermalStatus.Contains("Cold"));
        }

        [Test]
        public void UnitDesignerView_BenchmarkMatchupMatrix_MatchesWebParity()
        {
            var host = new GameObject("UnitBenchMatrixHost");
            try
            {
                var view = new TacSimUnitDesignerView(host.transform, null, (_, __) => { });
                var tankDoc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.pack.line_tank"", ""version"": 4, ""kind"": ""rules_definition"" },
                    ""entries"": {
                        ""tacsim.unit.line_tank"": {
                            ""kind"": ""unit"",
                            ""def"": {
                                ""label"": ""Line Tank"", ""class"": ""armour"",
                                ""sections"": [{
                                    ""id"": ""hull"", ""internals"": 200,
                                    ""facets"": [
                                        { ""id"": ""front"", ""armor"": 400 },
                                        { ""id"": ""left"", ""armor"": 250 },
                                        { ""id"": ""right"", ""armor"": 250 },
                                        { ""id"": ""rear"", ""armor"": 150 }
                                    ]
                                }],
                                ""components"": [
                                    { ""id"": ""cannon"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.cannon_105"" } },
                                    { ""id"": ""coax"", ""section"": ""hull"", ""role"": { ""kind"": ""weapon"", ""weapon"": ""tacsim.weapon.mg_coax"" } }
                                ],
                                ""silhouettes"": [{ ""band"": ""front"", ""width_cm"": 350, ""height_cm"": 240 }]
                            }
                        }
                    }
                }");

                view.Refresh(tankDoc, null);
                Assert.IsNotNull(view.LastBenchmarkMatrix);
                Assert.AreEqual(6, view.LastBenchmarkMatrix.Rows.Count);
                Assert.AreEqual(58, view.LastBenchmarkMatrix.WinRatePct);
                Assert.AreEqual("competitive", view.LastBenchmarkMatrix.MetaVerdict);
                Assert.AreEqual("heavy_mk1", view.LastBenchmarkMatrix.ToughestMatchupTargetId);
                StringAssert.Contains("Benchmark Matrix (6 hulls): 58%", view.TelemetryText);

                Assert.IsNotNull(view.LastCounterPickMatrix);
                Assert.AreEqual(6, view.LastCounterPickMatrix.TotalOpponents);
                Assert.AreEqual("versatile_line", view.LastCounterPickMatrix.TacticalProfile);
                Assert.AreEqual(500, view.LastCounterPickMatrix.PreferredRangeM);
                Assert.AreEqual(70, view.LastCounterPickMatrix.BandWinRatePct);
                Assert.AreEqual("heavy_mk1", view.LastCounterPickMatrix.WorstCounterId);
                StringAssert.Contains("Counter-Pick Matrix (versatile_line)", view.TelemetryText);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
