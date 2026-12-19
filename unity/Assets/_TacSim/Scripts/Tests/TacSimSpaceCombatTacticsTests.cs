using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Space;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimSpaceCombatTacticsTests
    {
        [Test]
        public void BuildCommands_FormatSalvosPerLaserModesAndHailsSafely()
        {
            Assert.AreEqual("+tac/torp pirate_1=4", TacSimSpaceCombatTactics.BuildTorpedoSalvoCommand("pirate_1", 4));
            Assert.AreEqual("+tac/torp =2", TacSimSpaceCombatTactics.BuildTorpedoSalvoCommand(string.Empty, 2));
            Assert.AreEqual("+tac/torp", TacSimSpaceCombatTactics.BuildTorpedoSalvoCommand(null, 1));

            var offLaser = new SpaceMountTelemetry { Id = "laser_port", Family = "laser", Mode = "offense", State = "ready" };
            var defLaser = new SpaceMountTelemetry { Id = "laser_stbd", Family = "laser", Mode = "defense", State = "ready" };
            var spinal = new SpaceMountTelemetry { Id = "rail_1", Family = "spinal", State = "ready" };

            Assert.AreEqual("+tac/pdc laser_port=point", TacSimSpaceCombatTactics.BuildLaserModeToggleCommand(offLaser));
            Assert.AreEqual("+tac/pdc laser_stbd=offense", TacSimSpaceCombatTactics.BuildLaserModeToggleCommand(defLaser));
            Assert.AreEqual("+tac/beam pirate_1", TacSimSpaceCombatTactics.BuildMountPrimaryCommand(offLaser, "pirate_1", 1));
            Assert.AreEqual("+tac/pdc laser_stbd=offense", TacSimSpaceCombatTactics.BuildMountPrimaryCommand(defLaser, "pirate_1", 1));
            Assert.AreEqual("+tac/railgun pirate_1", TacSimSpaceCombatTactics.BuildMountPrimaryCommand(spinal, "pirate_1", 1));
            Assert.AreEqual("+tac/hail pirate_1=Stand down", TacSimSpaceCombatTactics.BuildHailCommand("pirate_1", "Stand down"));
        }

        [Test]
        public void StrikeBandAndThreatSummary_HighlightRearExposureAndIncomingTorpedoes()
        {
            var rear = TacSimSpaceCombatTactics.DescribeStrikeBand("rear");
            Assert.IsTrue(rear.IsExposed);
            Assert.AreEqual("AFT", rear.ShortCode);
            StringAssert.Contains("[A]", TacSimSpaceCombatTactics.FormatFiveBandStripRich("rear"));

            var blips = new List<OrbitalRadarBlip>
            {
                new OrbitalRadarBlip("pirate_1", "Raider", 10, 5, 11.2, false, true, false, false, true),
                new OrbitalRadarBlip("torp_1", "Torp", 2, 1, 2.2, false, true, false, true, false)
            };
            var mounts = new List<SpaceMountTelemetry>
            {
                new SpaceMountTelemetry { Id = "l1", Family = "laser", Mode = "defense", State = "ready" },
                new SpaceMountTelemetry { Id = "r1", Family = "spinal", State = "ready" }
            };
            var summary = TacSimSpaceCombatTactics.EvaluateThreatSummary(blips, 2, mounts);
            Assert.IsTrue(summary.ShouldAlertTorpedoes);
            Assert.AreEqual(2, summary.LiveTorpedoCount);
            Assert.AreEqual(1, summary.HostileShipCount);
            Assert.AreEqual(1, summary.DefenseLaserCount);
            Assert.AreEqual(1, summary.ReadyOffenseMounts);
        }

        [Test]
        public void TryParseSpaceCombatEvent_ClassifiesVolleysPdcRefusalsAndLocks()
        {
            Assert.IsTrue(TacSimSpaceCombatTactics.TryParseSpaceCombatEvent(
                "Laser battery fired on `pirate_1` (2 combat event(s)).", out var beam));
            Assert.AreEqual("beam", beam.Kind);
            Assert.AreEqual("pirate_1", beam.TargetId);

            Assert.IsTrue(TacSimSpaceCombatTactics.TryParseSpaceCombatEvent(
                "Launched torpedo salvo (x4) at `pirate_1`.", out var torp));
            Assert.AreEqual("torpedo", torp.Kind);
            Assert.AreEqual("pirate_1", torp.TargetId);

            Assert.IsTrue(TacSimSpaceCombatTactics.TryParseSpaceCombatEvent(
                "Railgun salvo fired at `pirate_1`.", out var rail));
            Assert.AreEqual("railgun", rail.Kind);

            Assert.IsTrue(TacSimSpaceCombatTactics.TryParseSpaceCombatEvent(
                "PDC auto-intercept enabled.", out var pdc));
            Assert.AreEqual("pdc", pdc.Kind);

            Assert.IsTrue(TacSimSpaceCombatTactics.TryParseSpaceCombatEvent(
                "No torpedo left her tubes: cycling.", out var warn));
            Assert.AreEqual("warning", warn.Kind);

            Assert.IsFalse(TacSimSpaceCombatTactics.TryParseSpaceCombatEvent("Docking pad 4 open.", out _));
        }

        [Test]
        public void BuildManeuverAndSalvageCommands_ClampRollBurnAndFormatTow()
        {
            Assert.AreEqual("+helm/roll -90", TacSimSpaceCombatTactics.BuildRollManeuverCommand(-90));
            Assert.AreEqual("+helm/roll 180", TacSimSpaceCombatTactics.BuildRollManeuverCommand(240));
            Assert.AreEqual("+helm/burn 0,5,0 10", TacSimSpaceCombatTactics.BuildCombatBurnCommand(0, 5, 0, 10));
            Assert.AreEqual("+helm/burn -100,0,100 1", TacSimSpaceCombatTactics.BuildCombatBurnCommand(-150, 0, 150, 0));
            Assert.AreEqual("+helm/tow derelict_7", TacSimSpaceCombatTactics.BuildSalvageTowCommand("derelict_7", false));
            Assert.AreEqual("+helm/tow release", TacSimSpaceCombatTactics.BuildSalvageTowCommand("derelict_7", true));
            Assert.AreEqual("+helm/heading 345,-10", TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(-15, -10));
            Assert.AreEqual("+helm/heading 15,90", TacSimSpaceCombatTactics.BuildAttitudeSlewCommand(375, 120));

            var mounts = new List<SpaceMountTelemetry>
            {
                new SpaceMountTelemetry { Id = "l1", Family = "laser", Mode = "defense", State = "ready" },
                new SpaceMountTelemetry { Id = "t1", Family = "tubes", State = "ready", Rounds = 6 },
                new SpaceMountTelemetry { Id = "r1", Family = "spinal", State = "cycling", Rounds = 12 }
            };
            Assert.AreEqual("1/3 RDY · 1 DEF · 6 TORP · 12 RAIL", TacSimSpaceCombatTactics.FormatCombatReadinessBadge(mounts));

            Assert.AreEqual(string.Empty, TacSimSpaceCombatTactics.FormatDockingClosureAlert(450, 800));
            Assert.AreEqual("OVER-SPEED CLOSURE — BRAKE [F]", TacSimSpaceCombatTactics.FormatDockingClosureAlert(950, 2000));
            Assert.AreEqual("COLLAR SCRAPE RISK — BRAKE [F]", TacSimSpaceCombatTactics.FormatDockingClosureAlert(950, 900));

            Assert.AreEqual("+tac/torp raider_1=4", TacSimSpaceCombatTactics.ResolveSpaceCombatHotkeyCommand("torp", "raider_1", 4, false));
            Assert.AreEqual("+tac/railgun", TacSimSpaceCombatTactics.ResolveSpaceCombatHotkeyCommand("railgun", "raider_1", 2, false));
            Assert.AreEqual("+tac/scan", TacSimSpaceCombatTactics.ResolveSpaceCombatHotkeyCommand("scan", null, 1, false));
            Assert.AreEqual("+tac/pdc manual", TacSimSpaceCombatTactics.ResolveSpaceCombatHotkeyCommand("pdc", null, 1, false));
            Assert.AreEqual("+tac/pdc manual", TacSimSpaceCombatTactics.ResolveSpaceCombatHotkeyCommand("pdc", null, 1, false, "AUTO"));
            Assert.AreEqual("+tac/pdc auto", TacSimSpaceCombatTactics.ResolveSpaceCombatHotkeyCommand("pdc", null, 1, false, "MAN"));
            Assert.AreEqual("+tac/pdc auto", TacSimSpaceCombatTactics.ResolveSpaceCombatHotkeyCommand("pdc", null, 1, true));
            Assert.AreEqual("+helm/thrust 500,0,1000,0", TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(0, 5, 0, 10, inFreeFlight: false));
            Assert.AreEqual("+helm/burn 0,5,0 10", TacSimSpaceCombatTactics.BuildSpaceManeuverBurnCommand(0, 5, 0, 10, inFreeFlight: true));
            Assert.AreEqual("combat", TacSimSpaceCombatTactics.NextSpaceEmconPosture("STD"));

            Assert.AreEqual("+helm/autopilot stickney", TacSimSpaceCombatTactics.BuildAutopilotCommand("Stickney"));
            Assert.AreEqual("+helm/autopilot ceres", TacSimSpaceCombatTactics.BuildAutopilotCommand(""));
            Assert.AreEqual("+mine/contest B", TacSimSpaceCombatTactics.BuildMineContestCommand("b"));
            Assert.AreEqual("+mine/status", TacSimSpaceCombatTactics.BuildMineContestCommand(""));

            var blips = new List<OrbitalRadarBlip>
            {
                new OrbitalRadarBlip("A", "Rock A", 1, 0, 5.0, isRock: true, isHostile: false, isFriendly: false, isTorpedo: false, isLocked: false),
                new OrbitalRadarBlip("ally1", "Escort", 2, 0, 8.0, isRock: false, isHostile: false, isFriendly: true, isTorpedo: false, isLocked: false),
                new OrbitalRadarBlip("raider2", "Raider 2", 4, 0, 45.0, isRock: false, isHostile: true, isFriendly: false, isTorpedo: false, isLocked: false),
                new OrbitalRadarBlip("raider1", "Raider 1", 3, 0, 18.0, isRock: false, isHostile: true, isFriendly: false, isTorpedo: false, isLocked: false)
            };
            Assert.AreEqual("raider1", TacSimSpaceCombatTactics.PickBestSpaceTarget(blips));

            Assert.AreEqual(0.5f, TacSimSpaceCombatTactics.ComputeMountMagazineFraction(
                new SpaceMountTelemetry { Rounds = 4, RoundsMax = 8 }), 0.001f);
            Assert.AreEqual(-1f, TacSimSpaceCombatTactics.ComputeMountMagazineFraction(
                new SpaceMountTelemetry { Rounds = -1, RoundsMax = -1 }), 0.001f);

            Assert.AreEqual(0.5f, TacSimSpaceCombatTactics.ComputeMountCooldownFraction(
                new SpaceMountTelemetry { Family = "laser", State = "cycling", ReadyInMs = 2000 }), 0.001f);
            Assert.AreEqual(0.25f, TacSimSpaceCombatTactics.ComputeMountCooldownFraction(
                new SpaceMountTelemetry { Family = "tubes", State = "cycling", ReadyInMs = 4000 }, 16000), 0.001f);
            Assert.AreEqual(-1f, TacSimSpaceCombatTactics.ComputeMountCooldownFraction(
                new SpaceMountTelemetry { Family = "spinal", State = "ready", ReadyInMs = 0 }), 0.001f);

            string critVitals = TacSimSpaceCombatTactics.FormatSpaceVitalsRich(25, 890, 60, "AUTO", 18.5);
            StringAssert.Contains("#FF5555", critVitals);
            StringAssert.Contains("25%", critVitals);
            StringAssert.Contains("89%", critVitals);
            StringAssert.Contains("60 m/s", critVitals);
            StringAssert.Contains("AUTO", critVitals);
            StringAssert.Contains("18.5 km", critVitals);

            Assert.AreEqual("INCOMING TORPEDOES (2) · TTI 7s", TacSimSpaceCombatTactics.FormatTorpedoAlertHeadline(2, 7));
            Assert.AreEqual("INCOMING TORPEDOES (1)", TacSimSpaceCombatTactics.FormatTorpedoAlertHeadline(1, -1));

            Assert.IsTrue(TacSimSpaceCombatTactics.TryParseSpaceCombatEvent("Customs picket corvette hails: heave to for inspection.", out var pktHail));
            Assert.AreEqual("picket", pktHail.Kind);
            Assert.IsTrue(pktHail.PicketActive);
            Assert.IsTrue(TacSimSpaceCombatTactics.TryParseSpaceCombatEvent("Customs picket inspection complete — cleared to proceed.", out var pktClr));
            Assert.IsFalse(pktClr.PicketActive);

            Assert.AreEqual("HDG 045° · PIT +12° · ROL -90° · 240 m/s",
                TacSimSpaceCombatTactics.FormatSpaceAttitudeBadge(45f, 12f, -90f, 240f));

            Assert.AreEqual(250, TacSimSpaceCombatTactics.ComputeClosingSpeedMps(10, 0, 0, -0.25, 0, 0));
            Assert.AreEqual(-120, TacSimSpaceCombatTactics.ComputeClosingSpeedMps(10, 0, 0, 0.12, 0, 0));
            StringAssert.Contains("+250 m/s", TacSimSpaceCombatTactics.FormatClosingSpeedRich(250));
            StringAssert.Contains("-120 m/s", TacSimSpaceCombatTactics.FormatClosingSpeedRich(-120));
            Assert.AreEqual(string.Empty, TacSimSpaceCombatTactics.FormatClosingSpeedRich(0));

            Assert.AreEqual(0, TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(90f, 0f, 90f, 0f));
            Assert.AreEqual(180, TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(270f, 0f, 90f, 0f));
            Assert.AreEqual(90, TacSimSpaceCombatTactics.ComputeProgradeAngleDeg(90f, 0f, 180f, 0f));
            StringAssert.Contains("PROGRADE", TacSimSpaceCombatTactics.FormatProgradeAlignmentRich(92f, 2f, 90f, 0f, 180f));
            StringAssert.Contains("RETROGRADE", TacSimSpaceCombatTactics.FormatProgradeAlignmentRich(270f, 0f, 90f, 0f, 180f));
            StringAssert.Contains("OFF-AXIS 90°", TacSimSpaceCombatTactics.FormatProgradeAlignmentRich(90f, 0f, 180f, 0f, 180f));
            Assert.AreEqual(string.Empty, TacSimSpaceCombatTactics.FormatProgradeAlignmentRich(90f, 0f, 90f, 0f, 0f));

            Assert.AreEqual("1.2G", TacSimSpaceCombatTactics.FormatContactBurnCompact(11.77f));
            Assert.AreEqual(string.Empty, TacSimSpaceCombatTactics.FormatContactBurnCompact(0.2f));
            StringAssert.Contains("BURN 1.2G", TacSimSpaceCombatTactics.FormatContactBurnRich(11.77f));
            Assert.AreEqual(string.Empty, TacSimSpaceCombatTactics.FormatContactBurnRich(0f));

            var alertMounts = new List<SpaceMountTelemetry>
            {
                new SpaceMountTelemetry { Id = "laser_port", Family = "laser", State = "too_hot" },
                new SpaceMountTelemetry { Id = "torp_1", Family = "tubes", State = "empty", Rounds = 0, RoundsMax = 6 }
            };
            var shipAlerts = TacSimSpaceCombatTactics.EvaluateSpaceCombatAlerts(true, 22, 960, 40, alertMounts);
            Assert.AreEqual(5, shipAlerts.Count);
            Assert.AreEqual("hull_critical", shipAlerts[0].Id);
            Assert.AreEqual("heat_critical", shipAlerts[1].Id);
            Assert.IsTrue(shipAlerts[1].OfferCutThrust);
            Assert.AreEqual("low_dv", shipAlerts[2].Id);
            Assert.AreEqual("mounts_hot", shipAlerts[3].Id);
            Assert.AreEqual("mounts_dry", shipAlerts[4].Id);
            Assert.AreEqual(0, TacSimSpaceCombatTactics.EvaluateSpaceCombatAlerts(true, 95, 200, 500, null).Count);

            Assert.IsTrue(TacSimSpaceCombatTactics.TryComputeBearingPitchDeg(10, 10, 0, out int b45, out int p0));
            Assert.AreEqual(45, b45);
            Assert.AreEqual(0, p0);
            Assert.IsTrue(TacSimSpaceCombatTactics.TryComputeBearingPitchDeg(0, 10, 10, out int b90, out int p45));
            Assert.AreEqual(90, b90);
            Assert.AreEqual(45, p45);
            Assert.IsFalse(TacSimSpaceCombatTactics.TryComputeBearingPitchDeg(0, 0, 0, out _, out _));

            StringAssert.Contains("SPINAL ALIGNED", TacSimSpaceCombatTactics.FormatSpinalAlignmentRich(44f, 1f, 45, 0));
            StringAssert.Contains("SLEW 14°", TacSimSpaceCombatTactics.FormatSpinalAlignmentRich(44f, 1f, 58, 0));
            StringAssert.Contains("OFF-TGT 90°", TacSimSpaceCombatTactics.FormatSpinalAlignmentRich(90f, 0f, 0, 0));

            Assert.AreEqual("T-45s", TacSimSpaceCombatTactics.FormatClosureEtaCompact(4500.0, 100));
            Assert.AreEqual("T-1m 33s", TacSimSpaceCombatTactics.FormatClosureEtaCompact(14000.0, 150));
            Assert.AreEqual(string.Empty, TacSimSpaceCombatTactics.FormatClosureEtaCompact(14000.0, -50));
        }
    }
}
