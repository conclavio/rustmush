using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Arena;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimGroundCombatTacticsTests
    {
        private static ArenaWeaponSlotState MakeCannon()
        {
            var w = new ArenaWeaponSlotState
            {
                Id = "cannon",
                Ready = true,
                Rounds = 14,
                RoundsMax = 20,
                HitPercent = 62,
                HeatPerShot = 25,
                MaxRangeM = 600f
            };
            w.BandsCm.Add(15000);
            w.BandsCm.Add(35000);
            w.BandsCm.Add(60000);
            return w;
        }

        [Test]
        public void EvaluateWeaponFit_ClassifiesRangeBandsAndOverheatRisk()
        {
            var cannon = MakeCannon();

            var close = TacSimGroundCombatTactics.EvaluateWeaponFit(cannon, 100f, 20, 100, false);
            Assert.AreEqual(WeaponRangeFitKind.Close, close.Fit);
            Assert.AreEqual("CLS", close.ShortBadge);
            Assert.IsFalse(close.WouldOverheat);

            var eff = TacSimGroundCombatTactics.EvaluateWeaponFit(cannon, 300f, 80, 100, false);
            Assert.AreEqual(WeaponRangeFitKind.Effective, eff.Fit);
            Assert.AreEqual("EFF", eff.ShortBadge);
            Assert.IsTrue(eff.WouldOverheat);

            var far = TacSimGroundCombatTactics.EvaluateWeaponFit(cannon, 500f, 20, 100, false);
            Assert.AreEqual(WeaponRangeFitKind.Far, far.Fit);
            Assert.AreEqual("FAR", far.ShortBadge);

            var oor = TacSimGroundCombatTactics.EvaluateWeaponFit(cannon, 650f, 20, 100, false);
            Assert.AreEqual(WeaponRangeFitKind.OutOfRange, oor.Fit);
            Assert.AreEqual("OOR", oor.ShortBadge);
        }

        [Test]
        public void EvaluateWeaponFit_ColdGunDoesNotOverheat()
        {
            var mg = new ArenaWeaponSlotState
            {
                Id = "machine_gun",
                Ready = true,
                Rounds = 40,
                RoundsMax = 500,
                HitPercent = 24,
                HeatPerShot = 0,
                MaxRangeM = 250f
            };
            mg.BandsCm.Add(12000);
            mg.BandsCm.Add(25000);

            var fit = TacSimGroundCombatTactics.EvaluateWeaponFit(mg, 200f, 95, 100, true);
            Assert.IsTrue(fit.IsColdGun);
            Assert.IsFalse(fit.WouldOverheat);
            Assert.IsTrue(fit.LowAmmo);
            Assert.AreEqual(WeaponRangeFitKind.Far, fit.Fit);
        }

        [Test]
        public void EvaluateThermalTelemetry_AndBestWeapon_SkipEmptyAndOutOfRangeWeapons()
        {
            var cannon = MakeCannon();
            var shortRange = new ArenaWeaponSlotState
            {
                Id = "shotgun",
                Ready = true,
                Rounds = 8,
                RoundsMax = 8,
                HitPercent = 90,
                HeatPerShot = 15,
                MaxRangeM = 120f
            };
            shortRange.BandsCm.Add(12000);
            var emptyLaser = new ArenaWeaponSlotState
            {
                Id = "laser",
                Ready = true,
                Rounds = 0,
                RoundsMax = 10,
                HitPercent = 85,
                HeatPerShot = 40,
                MaxRangeM = 500f
            };
            emptyLaser.BandsCm.Add(50000);

            var weapons = new List<ArenaWeaponSlotState> { cannon, shortRange, emptyLaser };
            var thermal = TacSimGroundCombatTactics.EvaluateThermalTelemetry(65, 100, false, weapons);
            Assert.AreEqual(40, thermal.ReadyVolleyHeat);
            Assert.IsTrue(thermal.VolleyWouldOverheat);

            var best = TacSimGroundCombatTactics.EvaluateBestWeaponForLock(weapons, 300f, 65, 100, false);
            Assert.IsTrue(best.Found);
            Assert.AreEqual("cannon", best.WeaponId);
            Assert.AreEqual(62, best.HitPercent);
            Assert.AreEqual("EFF", best.RangeShortBadge);
        }

        [Test]
        public void ComputeSpeedPresets_AndFormatSquadOrders_HandleDefaultsAndDetachmentPrefill()
        {
            TacSimGroundCombatTactics.ComputeSpeedPresets(60f, 20f, out int rev, out int half, out int max);
            Assert.AreEqual(-20, rev);
            Assert.AreEqual(30, half);
            Assert.AreEqual(60, max);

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

        [Test]
        public void ComputeTeamReplaySummary_ComputesPerTeamForceTotalsAndAccuracyAtCursor()
        {
            var doc = new ArenaReplayDocument { MatchId = 7, EndMs = 10000 };
            doc.Roster.Add(new ArenaReplayRosterEntry { Callsign = "RA", Team = "red" });
            doc.Roster.Add(new ArenaReplayRosterEntry { Callsign = "RB", Team = "red" });
            doc.Roster.Add(new ArenaReplayRosterEntry { Callsign = "BA", Team = "blue" });
            doc.Shots.Add(new ArenaReplayShot { TimeMs = 2000, ShooterIndex = 0, TargetIndex = 2, Outcome = "hit" });
            doc.Shots.Add(new ArenaReplayShot { TimeMs = 4000, ShooterIndex = 1, TargetIndex = 2, Outcome = "miss" });
            doc.Shots.Add(new ArenaReplayShot { TimeMs = 5000, ShooterIndex = 2, TargetIndex = 0, Outcome = "hit" });
            doc.Shots.Add(new ArenaReplayShot { TimeMs = 9000, ShooterIndex = 2, TargetIndex = 1, Outcome = "miss" });

            var mid = TacSimArenaReplayModel.ComputeTeamReplaySummary(doc, 6000f);
            Assert.AreEqual(2, mid.RedTotal);
            Assert.AreEqual(1, mid.BlueTotal);
            Assert.AreEqual(2, mid.RedShots);
            Assert.AreEqual(1, mid.RedHits);
            Assert.AreEqual(50, mid.RedAccuracyPct);
            Assert.AreEqual(1, mid.BlueShots);
            Assert.AreEqual(1, mid.BlueHits);
            Assert.AreEqual(100, mid.BlueAccuracyPct);
        }

        [Test]
        public void EvaluateGroundCombatAlerts_DetectsCriticalStatesAndSuppressesWhenWrecked()
        {
            var s = new ArenaCockpitState
            {
                Power = "off",
                Immobile = true,
                Heat = 920,
                HeatMax = 1000,
                Overheated = true
            };
            var turret = new ArenaSectionState { Id = "turret", Condition = "crippled", Internals = 4, InternalsMax = 10 };
            turret.Facets.Add(new ArenaFacetState { Id = "front", Armor = 10, ArmorMax = 100 });
            s.Sections.Add(turret);
            s.Weapons.Add(new ArenaWeaponSlotState { Id = "cannon", Rounds = 0, RoundsMax = 20 });

            var alerts = TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(s);
            Assert.AreEqual(5, alerts.Count);
            Assert.AreEqual("power_off", alerts[0].Id);
            Assert.IsTrue(alerts[0].CanStartup);
            Assert.AreEqual("overheat", alerts[1].Id);
            Assert.IsTrue(alerts[1].CanVent);
            Assert.AreEqual("immobile", alerts[2].Id);
            Assert.AreEqual("hull_critical", alerts[3].Id);
            Assert.AreEqual("ammo_empty", alerts[4].Id);

            s.IsWreck = true;
            Assert.AreEqual(0, TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(s).Count);

            var wList = new List<ArenaWeaponSlotState>
            {
                new ArenaWeaponSlotState { Id = "cannon", Ready = true, Rounds = 14, RoundsMax = 20 },
                new ArenaWeaponSlotState { Id = "coax", Ready = false, ReadyInMs = 1200, Rounds = 4, RoundsMax = 20 },
                new ArenaWeaponSlotState { Id = "missile", Ready = false, ReadyInMs = 0, Rounds = 0, RoundsMax = 4 }
            };
            var readiness = TacSimGroundCombatTactics.SummarizeWeaponsReadiness(wList);
            Assert.AreEqual(3, readiness.Total);
            Assert.AreEqual(1, readiness.Ready);
            Assert.AreEqual(1, readiness.Cycling);
            Assert.AreEqual(1, readiness.Dry);
            Assert.AreEqual(18, readiness.TotalRounds);
            Assert.IsTrue(readiness.LowAmmo);
            Assert.AreEqual("1/3 RDY · 1 CYC · 1 DRY · 18 RDS", readiness.Summary);
            StringAssert.Contains("WPN 1/3 RDY · 1 CYC · 1 DRY · 18 RDS", TacSimGroundCombatTactics.FormatWeaponsReadinessRich(wList));

            var jammedState = new ArenaCockpitState { HasReceiver = true, ReceiverReachPercent = 38 };
            var jamAlerts = TacSimGroundCombatTactics.EvaluateGroundCombatAlerts(jammedState);
            Assert.AreEqual(1, jamAlerts.Count);
            Assert.AreEqual("sensors_jammed", jamAlerts[0].Id);
            Assert.IsTrue(jamAlerts[0].IsDanger);
            Assert.AreEqual("38% REACH", jamAlerts[0].Detail);
        }
    }
}
