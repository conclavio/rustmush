import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import {
  buildAttitudeSlewCommand,
  buildAutopilotCommand,
  buildCombatBurnCommand,
  buildLaserModeToggleCommand,
  buildMineContestCommand,
  buildMountPrimaryCommand,
  buildProgradeSlewCommand,
  buildRollManeuverCommand,
  buildSalvageTowCommand,
  buildSpaceDoctrinePresetCommands,
  buildSpaceManeuverBurnCommand,
  buildTorpedoSalvoCommand,
  classifyProgradeAlignment,
  classifySpinalAlignment,
  computeBearingPitchDeg,
  computeClosingSpeedMps,
  computeMountCooldownPct,
  computeMountMagazinePct,
  computeOrbitalMiningCollarState,
  computeOrbitalRadarPlot,
  computeProgradeAngleDeg,
  decodeSpaceFireFeed,
  emptySpaceFireSnapshot,
  evaluateDockingTelemetry,
  evaluateOrbitalDroneBayGuard,
  evaluateSpaceAlphaStrike,
  evaluateSpaceBandDiagram,
  evaluateSpaceBurnEndurance,
  evaluateSpaceCenterReticle,
  evaluateSpaceCombatAlerts,
  evaluateSpaceEmconAdvisory,
  evaluateSpaceEngagementSolution,
  evaluateSpaceEngineeringState,
  dockingSecondsLeftAtMost,
  evaluateSpaceInterceptAdvisory,
  evaluateSpaceShipVitals,
  extractOrbitalClusterRocks,
  extractOrbitalHolotankSummary,
  filterOrbitalContacts,
  formatAltitudeDeltaBadge,
  formatClosingSpeedBadge,
  formatClosureEtaBadge,
  formatSpaceEngagementReport,
  formatSpaceMiningTelemetryBadge,
  formatSubsystemCritLabel,
  formatSubsystemRepairCommand,
  formatContactBurnBadge,
  formatHeldLockSummary,
  formatMountAtLockEffect,
  formatMountMeta,
  formatMountStateLabel,
  formatNearestCanopyBodyBadge,
  formatSpaceAttitudeBadge,
  getActivePicketAlert,
  isSpaceDockingActive,
  isSpaceHullDisabled,
  nextSpaceEmconPosture,
  normalizeSpaceHullToken,
  parseSpaceCombatEvent,
  pickBestBallisticFlightMs,
  pickBestReadySpaceMountId,
  pickNearestDerelictOrbitalContact,
  pickNearestHostileOrbitalContact,
  pickNextOrbitalTarget,
  spaceSeatHasChannel,
  resolveCollectorDroneLaunchCount,
  resolveSpaceBridgeHotkey,
  sortOrbitalContacts,
  summarizeCombinedTorpedoThreat,
  summarizeBeamReadiness,
  summarizeLaserPosture,
  summarizePointDefenseInventory,
  summarizeSpaceCombatEvents,
  summarizeSpaceCombatReadiness,
  summarizeSpaceForces,
  summarizeSpinalInventory,
  summarizeTorpedoInventory,
  type SpaceMountRow,
} from "./space-fire";
import { evaluateOrbitalOreHoldReturn } from "./trade";

describe("space-fire combat tactics", () => {
  it("builds torpedo salvo, per-mount fire, and per-laser mode switch commands", () => {
    expect(buildTorpedoSalvoCommand("raider_1", 4)).toBe("+tac/torp raider_1=4");
    expect(buildTorpedoSalvoCommand("raider_1", 1)).toBe("+tac/torp raider_1");
    expect(buildTorpedoSalvoCommand(null, 2)).toBe("+tac/torp =2");
    expect(buildTorpedoSalvoCommand(null, 1)).toBe("+tac/torp");

    const laserOff: SpaceMountRow = {
      id: "laser_port",
      family: "laser",
      state: "ready",
      readyInMs: 0,
      mode: "offense",
      rounds: null,
      roundsMax: null,
      damage: 48,
      flightMs: null,
    };
    const laserDef: SpaceMountRow = {
      ...laserOff,
      id: "laser_stbd",
      mode: "defense",
    };
    const tubes: SpaceMountRow = {
      id: "tubes_fwd",
      family: "tubes",
      state: "ready",
      readyInMs: 0,
      mode: null,
      rounds: 6,
      roundsMax: 8,
      damage: null,
      flightMs: null,
    };
    const spinal: SpaceMountRow = {
      id: "rail_1",
      family: "spinal",
      state: "ready",
      readyInMs: 0,
      mode: null,
      rounds: 12,
      roundsMax: 20,
      damage: null,
      flightMs: 3200,
    };

    expect(buildLaserModeToggleCommand(laserOff)).toBe("+tac/pdc laser_port=point");
    expect(buildLaserModeToggleCommand(laserDef)).toBe("+tac/pdc laser_stbd=offense");
    expect(buildLaserModeToggleCommand(spinal)).toBeNull();

    expect(buildMountPrimaryCommand(laserOff, "raider_1", 2)).toBe("+tac/beam raider_1");
    expect(buildMountPrimaryCommand(laserDef, "raider_1", 2)).toBe("+tac/pdc laser_stbd=offense");
    expect(buildMountPrimaryCommand(tubes, "raider_1", 4)).toBe("+tac/torp raider_1=4");
    expect(buildMountPrimaryCommand(spinal, "raider_1", 2)).toBe("+tac/railgun raider_1");
  });

  it("extracts orbital contacts, hostiles, rocks, and live torpedo count from holotank frames", () => {
    const summary = extractOrbitalHolotankSummary({
      contacts: [
        { id: "self", you: true, name: "Phoenix" },
        { id: "raider_1", name: "Corsair", relation: "hostile", range_m: 14500 },
        { id: "torp_a", kind: "torpedo", range_m: 3200 },
        { id: "torp_b", torpedo: true, range_m: 2900 },
        { id: "patrol_2", name: "Ceres Cutter", relation: "friend", range_km: 8.4 },
      ],
      rocks: [{ id: "A", spectral: "C-type", range_m: 1800 }],
    });

    expect(summary.liveTorpedoCount).toBe(2);
    expect(summary.hostileCount).toBe(1);
    expect(summary.contacts).toHaveLength(3);
    expect(summary.contacts[0]).toMatchObject({
      id: "raider_1",
      label: "Corsair",
      isHostile: true,
      rangeKm: 14.5,
    });
    expect(summary.contacts[2]).toMatchObject({
      id: "A",
      isRock: true,
      rangeKm: 1.8,
    });
  });

  it("evaluates 5-band strike diagram highlighting rear drive exposure", () => {
    const bands = evaluateSpaceBandDiagram("rear");
    expect(bands).toHaveLength(5);
    const active = bands.find((b) => b.active);
    expect(active).toEqual({ key: "rear", label: "Aft", active: true, exposed: true });
  });

  it("parses space combat Sys lines into engagement ticker events", () => {
    expect(parseSpaceCombatEvent("Laser battery fired on `corsair_1` (2 combat event(s)).", 1)).toMatchObject({
      kind: "beam",
      tone: "fire",
      targetId: "corsair_1",
    });
    expect(parseSpaceCombatEvent("Launched torpedo salvo (x4) at `corsair_1`.", 2)).toMatchObject({
      kind: "torpedo",
      tone: "fire",
      targetId: "corsair_1",
    });
    expect(parseSpaceCombatEvent("PDC auto-intercept enabled.", 3)).toMatchObject({
      kind: "pdc",
      tone: "defense",
    });
    expect(parseSpaceCombatEvent("No torpedo left her tubes: cycling.", 4)).toMatchObject({
      kind: "warning",
      tone: "warn",
    });
    expect(parseSpaceCombatEvent("Random station chatter.", 5)).toBeNull();
  });

  it("formats clamped armor-band roll, combat burn, and salvage tow commands", () => {
    expect(buildRollManeuverCommand(-90)).toBe("+helm/roll -90");
    expect(buildRollManeuverCommand(260)).toBe("+helm/roll 180");
    expect(buildCombatBurnCommand(0, 5, 0, 10)).toBe("+helm/burn 0,5,0 10");
    expect(buildCombatBurnCommand(-120, 0, 140, 0)).toBe("+helm/burn -100,0,100 1");
    expect(buildSalvageTowCommand("derelict_4")).toBe("+helm/tow derelict_4");
    expect(buildSalvageTowCommand("derelict_4", true)).toBe("+helm/tow release");
    expect(buildAttitudeSlewCommand(-15, -10)).toBe("+helm/heading 345,-10");
    expect(buildAttitudeSlewCommand(375, 110)).toBe("+helm/heading 15,90");

    const readiness = summarizeSpaceCombatReadiness([
      {
        id: "l1",
        family: "laser",
        state: "ready",
        readyInMs: 0,
        mode: "defense",
        rounds: null,
        roundsMax: null,
        damage: null,
        flightMs: null,
      },
      {
        id: "t1",
        family: "tubes",
        state: "ready",
        readyInMs: 0,
        mode: null,
        rounds: 6,
        roundsMax: 8,
        damage: null,
        flightMs: null,
      },
      {
        id: "r1",
        family: "spinal",
        state: "cycling",
        readyInMs: 3000,
        mode: null,
        rounds: 12,
        roundsMax: 20,
        damage: null,
        flightMs: null,
      },
    ]);
    expect(readiness.summary).toBe("1/3 ready · 1 def · 6 torps · 12 slugs");
  });

  it("evaluates 6-DOF docking alignment gates and flags over-speed closure danger", () => {
    const overspeed = evaluateDockingTelemetry({
      target_label: "Ceres Cradle 04",
      start_pose: {
        dx_mm: 100,
        dy_mm: -120,
        dz_mm: 420,
        vx_mmps: 40,
        vy_mmps: -30,
        vz_mmps: 920,
        pitch_mdeg: 1000,
        yaw_mdeg: -1200,
        roll_mdeg: 1500,
      },
      dampeners: true,
    });
    expect(overspeed).not.toBeNull();
    expect(overspeed?.targetLabel).toBe("Ceres Cradle 04");
    expect(overspeed?.lateralOk).toBe(true);
    expect(overspeed?.attitudeOk).toBe(true);
    expect(overspeed?.rollOk).toBe(true);
    expect(overspeed?.rangeOk).toBe(true);
    expect(overspeed?.closureOk).toBe(false);
    expect(overspeed?.closureDanger).toBe(true);
    expect(overspeed?.greenCount).toBe(4);
    expect(overspeed?.allGreen).toBe(false);

    const clamped = evaluateDockingTelemetry({
      dx_mm: 40,
      dy_mm: 10,
      dz_mm: 200,
      vz_mmps: 350,
      pitch_mdeg: 200,
      yaw_mdeg: -100,
      roll_mdeg: 400,
      dampeners: false,
    });
    expect(clamped?.allGreen).toBe(true);
    expect(clamped?.greenCount).toBe(5);
    expect(clamped?.closureDanger).toBe(false);
    expect(clamped?.dampenersOn).toBe(false);

    expect(buildAutopilotCommand("Stickney")).toBe("+helm/autopilot stickney");
    expect(buildAutopilotCommand("  ")).toBe("+helm/autopilot ceres");
    expect(buildMineContestCommand("b")).toBe("+mine/contest B");
    expect(buildMineContestCommand("")).toBe("+mine/status");

    const sampleContacts = [
      { id: "A", label: "Rock A", rangeKm: 4, isRock: true, isHostile: false, isFriendly: false },
      { id: "far_foe", label: "Raider 2", rangeKm: 90, isRock: false, isHostile: true, isFriendly: false },
      { id: "near_foe", label: "Raider 1", rangeKm: 25, isRock: false, isHostile: true, isFriendly: false },
      { id: "ally_1", label: "Escort", rangeKm: 10, isRock: false, isHostile: false, isFriendly: true },
    ];
    expect(pickNearestHostileOrbitalContact(sampleContacts)?.id).toBe("near_foe");
    expect(filterOrbitalContacts(sampleContacts, "hostile").map((c) => c.id)).toEqual(["far_foe", "near_foe"]);
    expect(filterOrbitalContacts(sampleContacts, "rocks").map((c) => c.id)).toEqual(["A"]);

    expect(
      computeMountMagazinePct({
        id: "t1",
        family: "tubes",
        state: "ready",
        readyInMs: 0,
        mode: null,
        rounds: 3,
        roundsMax: 8,
        damage: null,
        flightMs: null,
      }),
    ).toBe(38);
    expect(
      computeMountMagazinePct({
        id: "l1",
        family: "laser",
        state: "ready",
        readyInMs: 0,
        mode: "offense",
        rounds: null,
        roundsMax: null,
        damage: 40,
        flightMs: null,
      }),
    ).toBeNull();

    expect(
      computeMountCooldownPct({
        id: "l1",
        family: "laser",
        state: "cycling",
        readyInMs: 2000,
        mode: "offense",
        rounds: null,
        roundsMax: null,
        damage: 40,
        flightMs: null,
      }),
    ).toBe(50);
    expect(
      computeMountCooldownPct(
        {
          id: "t1",
          family: "tubes",
          state: "cycling",
          readyInMs: 4000,
          mode: null,
          rounds: 6,
          roundsMax: 8,
          damage: null,
          flightMs: null,
        },
        16000,
      ),
    ).toBe(25);
    expect(
      computeMountCooldownPct({
        id: "r1",
        family: "spinal",
        state: "ready",
        readyInMs: 0,
        mode: null,
        rounds: 12,
        roundsMax: 12,
        damage: null,
        flightMs: null,
      }),
    ).toBeNull();

    const vitalsSnap = decodeSpaceFireFeed({
      emcon: "combat",
      hull_pct: 28,
      heat_permille: 880,
      delta_v_mps: 75,
      pdc_mode: "AUTO",
    });
    expect(evaluateSpaceShipVitals(vitalsSnap)).toEqual({
      hullPct: 28,
      hullTone: "critical",
      heatPct: 88,
      heatTone: "critical",
      deltaVMps: 75,
      lowDeltaV: true,
      pdcMode: "AUTO",
    });
    expect(evaluateSpaceShipVitals(decodeSpaceFireFeed({ emcon: "standard" }))).toBeNull();

    const holoSummary = extractOrbitalHolotankSummary({
      pdc_range_km: 18.5,
      contacts: [
        { id: "hulk_1", label: "Broken Freighter", kind: "derelict", relation: "neutral", x_km: 12, y_km: 0 },
      ],
      torpedoes: [
        { id: 1, x_km: 20, y_km: 0, tti_s: 14 },
        { id: 2, x_km: 8, y_km: 0, tti_s: 6 },
      ],
    });
    expect(holoSummary.liveTorpedoCount).toBe(2);
    expect(holoSummary.minTorpedoTtiS).toBe(6);
    expect(holoSummary.pdcRangeKm).toBe(18.5);
    expect(holoSummary.derelictCount).toBe(1);
    expect(holoSummary.contacts[0]?.isDerelict).toBe(true);
    expect(filterOrbitalContacts(holoSummary.contacts, "derelicts").map((c) => c.id)).toEqual(["hulk_1"]);

    const hailEv = parseSpaceCombatEvent("Customs picket corvette hails: heave to for inspection.", 1);
    expect(hailEv?.kind).toBe("picket");
    expect(hailEv?.picketActive).toBe(true);
    expect(getActivePicketAlert(hailEv ? [hailEv] : [])?.seq).toBe(1);
    const clearEv = parseSpaceCombatEvent("Customs picket inspection complete — cleared to proceed.", 2);
    expect(clearEv?.picketActive).toBe(false);
    expect(getActivePicketAlert([hailEv!, clearEv!])).toBeNull();

    const attSnap = decodeSpaceFireFeed({
      emcon: "combat",
      yaw_deg: 45,
      pitch_deg: 12,
      roll_deg: -90,
      speed_mps: 240,
    });
    expect(formatSpaceAttitudeBadge(attSnap)).toBe("Hdg 045° · Pit +12° · Rol -90° · 240 m/s");
    expect(formatSpaceAttitudeBadge(decodeSpaceFireFeed({ emcon: "standard" }))).toBeNull();

    expect(computeClosingSpeedMps(10, 0, 0, -0.25, 0, 0)).toBe(250);
    expect(computeClosingSpeedMps(10, 0, 0, 0.12, 0, 0)).toBe(-120);
    expect(formatClosingSpeedBadge(145)).toBe("+145 m/s");
    expect(formatClosingSpeedBadge(-60)).toBe("-60 m/s");
    expect(formatClosingSpeedBadge(0)).toBeNull();
    const relHolo = extractOrbitalHolotankSummary({
      contacts: [
        { id: "self", label: "Own", you: true, x_km: 10, y_km: 0, z_km: 0, vx_kms: 0.1, vy_kms: 0, vz_kms: 0 },
        { id: "foe", label: "Raider", relation: "hostile", x_km: 20, y_km: 0, z_km: 0, vx_kms: -0.05, vy_kms: 0, vz_kms: 0 },
      ],
    });
    expect(relHolo.contacts[0]?.rangeKm).toBe(10);
    expect(relHolo.contacts[0]?.closingMps).toBe(150);

    expect(computeProgradeAngleDeg(90, 0, 90, 0)).toBe(0);
    expect(computeProgradeAngleDeg(270, 0, 90, 0)).toBe(180);
    expect(computeProgradeAngleDeg(90, 0, 180, 0)).toBe(90);
    expect(
      classifyProgradeAlignment(
        decodeSpaceFireFeed({
          emcon: "combat",
          yaw_deg: 92,
          pitch_deg: 2,
          prograde_bearing_deg: 90,
          prograde_pitch_deg: 0,
          speed_mps: 180,
        }),
      ),
    ).toEqual({ kind: "prograde", angleDeg: 3, label: "Prograde" });
    expect(
      classifyProgradeAlignment(
        decodeSpaceFireFeed({
          emcon: "combat",
          yaw_deg: 270,
          pitch_deg: 0,
          prograde_bearing_deg: 90,
          prograde_pitch_deg: 0,
          speed_mps: 180,
        }),
      ),
    ).toEqual({ kind: "retrograde", angleDeg: 180, label: "Retrograde" });
    expect(
      classifyProgradeAlignment(
        decodeSpaceFireFeed({
          emcon: "combat",
          yaw_deg: 90,
          pitch_deg: 0,
          prograde_bearing_deg: 180,
          prograde_pitch_deg: 0,
          speed_mps: 180,
        }),
      ),
    ).toEqual({ kind: "off_axis", angleDeg: 90, label: "Off-Axis 90°" });
    expect(
      classifyProgradeAlignment(
        decodeSpaceFireFeed({
          emcon: "combat",
          yaw_deg: 90,
          pitch_deg: 0,
          prograde_bearing_deg: 90,
          prograde_pitch_deg: 0,
          speed_mps: 0,
        }),
      ),
    ).toBeNull();

    expect(formatContactBurnBadge(11.77)).toBe("Burn 1.2G");
    expect(formatContactBurnBadge(0.2)).toBeNull();
    expect(formatContactBurnBadge(null)).toBeNull();
    const burnHolo = extractOrbitalHolotankSummary({
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider", label: "Raider", relation: "hostile", x_km: 15, y_km: 0, z_km: 0, ax_mps2: 9.81, ay_mps2: 0, az_mps2: 0 },
        { id: "drifter", label: "Drifter", relation: "neutral", x_km: 20, y_km: 0, z_km: 0, ax_mps2: 0, ay_mps2: 0, az_mps2: 0 },
      ],
    });
    expect(burnHolo.contacts[0]?.accelMps2).toBeCloseTo(9.81, 1);
    expect(formatContactBurnBadge(burnHolo.contacts[0]?.accelMps2)).toBe("Burn 1.0G");
    expect(burnHolo.contacts[1]?.accelMps2).toBeNull();

    const alertSnap = decodeSpaceFireFeed({
      emcon: "combat",
      hull_pct: 22,
      heat_permille: 960,
      delta_v_mps: 40,
      fire: {
        mounts: [
          { id: "laser_port", family: "laser", state: "too_hot", ready_in_ms: 0 },
          { id: "torp_1", family: "tubes", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 6 },
        ],
      },
    });
    const shipAlerts = evaluateSpaceCombatAlerts(alertSnap);
    expect(shipAlerts.map((a) => a.id)).toEqual([
      "hull_critical",
      "heat_critical",
      "mounts_hot",
      "mounts_dry",
      "low_dv",
    ]);
    expect(shipAlerts.find((a) => a.id === "heat_critical")?.actionCommand).toBe("+helm/thrust 0");
    expect(evaluateSpaceCombatAlerts(decodeSpaceFireFeed({ emcon: "standard", hull_pct: 95, heat_permille: 200, delta_v_mps: 500 }))).toEqual([]);

    expect(computeBearingPitchDeg(10, 10, 0)).toEqual({ bearingDeg: 45, pitchDeg: 0 });
    expect(computeBearingPitchDeg(0, 10, 10)).toEqual({ bearingDeg: 90, pitchDeg: 45 });
    expect(computeBearingPitchDeg(0, 0, 0)).toBeNull();
    const aimHolo = extractOrbitalHolotankSummary({
      contacts: [
        { id: "self", you: true, x_km: 5, y_km: 5, z_km: 0 },
        { id: "target", label: "Target", relation: "hostile", x_km: 15, y_km: 15, z_km: 0 },
      ],
    });
    expect(aimHolo.contacts[0]?.bearingDeg).toBe(45);
    expect(aimHolo.contacts[0]?.pitchDeg).toBe(0);

    const noseSnap = decodeSpaceFireFeed({ emcon: "combat", yaw_deg: 44, pitch_deg: 1 });
    expect(classifySpinalAlignment(noseSnap, 45, 0)).toEqual({
      aligned: true,
      near: false,
      angleDeg: 1,
      label: "Spinal Aligned",
    });
    expect(classifySpinalAlignment(noseSnap, 58, 0)).toEqual({
      aligned: false,
      near: true,
      angleDeg: 14,
      label: "Slew 14°",
    });
    expect(classifySpinalAlignment(noseSnap, 180, 0)?.label).toBe("Off-Target 136°");

    expect(formatClosureEtaBadge(4500, 100)).toBe("T-45s");
    expect(formatClosureEtaBadge(14000, 150)).toBe("T-1m 33s");
    expect(formatClosureEtaBadge(14000, -50)).toBeNull();
    expect(formatClosureEtaBadge(500000, 50)).toBeNull();

    const ccSnap = decodeSpaceFireFeed({
      emcon: "combat",
      contacts: [
        { id: "raider_2", label: "Corsair", kind: "ship", relation: "hostile", locked: true, burning: true, bearing_deg: 215, pitch_deg: -8 },
        { id: "torp.4", label: "TORP-4", kind: "torpedo", relation: "hostile", burning: true, bearing_deg: 210, pitch_deg: -5, tti_s: 11 },
      ],
    });
    expect(ccSnap.cockpitContacts).toHaveLength(2);
    expect(ccSnap.cockpitContacts?.[0]).toEqual({
      id: "raider_2",
      label: "Corsair",
      kind: "ship",
      relation: "hostile",
      locked: true,
      burning: true,
      bearingDeg: 215,
      pitchDeg: -8,
      ttiS: null,
    });
    expect(ccSnap.cockpitContacts?.[1]?.ttiS).toBe(11);

    expect(
      summarizeCombinedTorpedoThreat(
        { liveTorpedoCount: 0, minTorpedoTtiS: null },
        ccSnap.cockpitContacts,
        "MAN",
      ),
    ).toEqual({
      count: 1,
      minTtiS: 11,
      inPdcCount: 0,
      nearestInboundKm: null,
      imminent: false,
      pdcManualWarning: true,
      offenseLasersIdleCount: 0,
      outboundCount: 0,
      minOutboundTtiS: null,
    });
    expect(
      summarizeCombinedTorpedoThreat(
        { liveTorpedoCount: 2, minTorpedoTtiS: 14 },
        [
          {
            id: "torp.9",
            label: "TORP-9",
            kind: "torpedo",
            relation: "hostile",
            locked: false,
            burning: true,
            bearingDeg: 180,
            pitchDeg: 0,
            ttiS: 7,
          },
          {
            id: "torp.10",
            label: "TORP-10",
            kind: "torpedo",
            relation: "friend",
            locked: false,
            burning: true,
            bearingDeg: 10,
            pitchDeg: 0,
            ttiS: 15,
          },
        ],
        "AUTO",
      ),
    ).toEqual({
      count: 2,
      minTtiS: 7,
      inPdcCount: 0,
      nearestInboundKm: null,
      imminent: true,
      pdcManualWarning: false,
      offenseLasersIdleCount: 0,
      outboundCount: 1,
      minOutboundTtiS: 15,
    });

    // Wave BD: Holotank outbound vs inbound torpedo separation by target position
    const splitHolo = extractOrbitalHolotankSummary({
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_1", label: "Raider", relation: "hostile", x_km: 30, y_km: 0, z_km: 0 },
      ],
      torpedoes: [
        { id: 1, x_km: 12, y_km: 0, z_km: 0, target_x_km: 30, target_y_km: 0, target_z_km: 0, tti_s: 19 },
        { id: 2, x_km: 10, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 8 },
      ],
    });
    expect(splitHolo.liveTorpedoCount).toBe(1);
    expect(splitHolo.minTorpedoTtiS).toBe(8);
    expect(splitHolo.outboundTorpedoCount).toBe(1);
    expect(splitHolo.minOutboundTorpedoTtiS).toBe(19);

    // Wave BE: Coordinated Space Alpha Strike volley evaluation
    const alphaSnap = decodeSpaceFireFeed({
      emcon: "combat",
      fire: {
        lock_id: "raider_1",
        mounts: [
          { id: "laser_port", family: "laser", mode: "offence", state: "ready", ready_in_ms: 0, damage: 18 },
          { id: "laser_stbd", family: "laser", mode: "defence", state: "ready", ready_in_ms: 0, damage: 18 },
          { id: "railgun", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 10, rounds_max: 20, damage: 24, flight_ms: 1400 },
          { id: "tubes_fwd", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 8, flight_ms: 6200 },
          { id: "pdc_1", family: "point_defence", state: "ready", ready_in_ms: 0 },
        ],
      },
    });
    const alpha = evaluateSpaceAlphaStrike(alphaSnap.mounts, "raider_1", 2);
    expect(alpha.readyOffensiveCount).toBe(3);
    expect(alpha.totalDamage).toBe(42);
    expect(alpha.minFlightMs).toBe(1400);
    expect(alpha.label).toBe("Alpha (3 · 42 dmg)");
    expect(alpha.commands).toEqual([
      "+tac/beam raider_1",
      "+tac/railgun raider_1",
      "+tac/torp raider_1=2",
    ]);

    expect(buildSpaceDoctrinePresetCommands("combat_ready")).toEqual([
      "+helm/emcon combat",
      "+tac/pdc auto",
      "+tac/scan",
    ]);
    expect(buildSpaceDoctrinePresetCommands("silent_running")).toEqual([
      "+helm/emcon ghost",
      "+helm/thrust 0",
    ]);

    // Wave BF: 1-click Prograde/Retrograde attitude slew & bubble sector title / callsign
    const retroSnap = decodeSpaceFireFeed({
      callsign: "Phoenix",
      emcon: "combat",
      speed_mps: 140,
      prograde_bearing_deg: 45,
      prograde_pitch_deg: 15,
    });
    expect(retroSnap.callsign).toBe("Phoenix");
    expect(buildProgradeSlewCommand(retroSnap, false)).toBe("+helm/heading 45,15");
    expect(buildProgradeSlewCommand(retroSnap, true)).toBe("+helm/heading 225,-15");
    expect(
      buildProgradeSlewCommand(
        decodeSpaceFireFeed({ speed_mps: 2, prograde_bearing_deg: 45, prograde_pitch_deg: 0 }),
        true,
      ),
    ).toBeNull();
    expect(extractOrbitalHolotankSummary({ title: "Ceres Outer Lane", contacts: [] }).bubbleTitle).toBe(
      "Ceres Outer Lane",
    );

    // Wave BG: Space Bridge single-key combat hotkeys
    const hkSnap = decodeSpaceFireFeed({
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        mounts: [
          { id: "laser_port", family: "laser", mode: "offence", state: "ready", ready_in_ms: 0, damage: 18 },
          { id: "railgun", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 10, rounds_max: 20, damage: 24 },
        ],
      },
    });
    expect(resolveSpaceBridgeHotkey(" ", hkSnap, 2)).toEqual({
      commands: ["+tac/beam raider_1"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("g", hkSnap, 2)).toEqual({
      commands: ["+tac/beam raider_1", "+tac/railgun raider_1"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("t", hkSnap, 4)).toEqual({
      commands: ["+tac/torp raider_1=4"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("p", hkSnap, 1)).toEqual({
      commands: ["+tac/pdc manual"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("x", hkSnap, 1)).toEqual({
      commands: ["+helm/thrust 0"],
      isTactical: false,
    });
    expect(resolveSpaceBridgeHotkey("q", hkSnap, 1)).toBeNull();

    // Wave BI: Bridge canopy celestial bodies decoding & nearest landmark reference pill
    const bodySnap = decodeSpaceFireFeed({
      emcon: "standard",
      bodies: [
        { id: "sun", label: "SOL", bearing_deg: 180, pitch_deg: 2, distance_km: 150000000, radius_km: 696340 },
        { id: "ceres", label: "CERES", bearing_deg: 45, pitch_deg: -4, distance_km: 18400, radius_km: 470 },
      ],
    });
    expect(bodySnap.canopyBodies).toHaveLength(2);
    expect(formatNearestCanopyBodyBadge(bodySnap.canopyBodies)).toBe("Ref: CERES 045° -4° · 18k km");
    expect(formatNearestCanopyBodyBadge([])).toBeNull();

    // Wave BJ: Space weapon engagement solution classifier (weapons hot, defense screen, cycling, past reach)
    expect(
      evaluateSpaceEngagementSolution(
        decodeSpaceFireFeed({
          fire: {
            lock_id: "raider_1",
            mounts: [
              { id: "laser_port", family: "laser", mode: "defence", state: "ready", ready_in_ms: 0 },
            ],
          },
        }),
      ),
    ).toEqual({
      kind: "defense_only",
      label: "Lasers on Defense Screen",
      actionLabel: "Switch Offense",
      actionCommand: "+tac/pdc offense",
    });
    expect(
      evaluateSpaceEngagementSolution(
        decodeSpaceFireFeed({
          fire: {
            lock_id: "raider_1",
            mounts: [
              { id: "laser_port", family: "laser", mode: "offence", state: "cycling", ready_in_ms: 2400 },
            ],
          },
        }),
      ),
    ).toEqual({ kind: "cycling", label: "Cycling · Ready in 2.4s" });
    expect(
      evaluateSpaceEngagementSolution(
        decodeSpaceFireFeed({
          fire: {
            lock_id: "raider_1",
            mounts: [
              { id: "laser_port", family: "laser", mode: "offence", state: "past_reach", ready_in_ms: 0 },
            ],
          },
        }),
      ),
    ).toEqual({
      kind: "past_reach",
      label: "Past Reach · Close Range",
    });

    // Wave BK: Space bubble tactical force tally
    expect(
      summarizeSpaceForces([
        { id: "p1", label: "Cutter", isRock: false, isHostile: false, isFriendly: true, rangeKm: 5 },
        { id: "r1", label: "Raider 1", isRock: false, isHostile: true, isFriendly: false, rangeKm: 12 },
        { id: "r2", label: "Raider 2", isRock: false, isHostile: true, isFriendly: false, rangeKm: 18 },
        { id: "h1", label: "Hulk", isRock: false, isHostile: false, isFriendly: false, isDerelict: true, rangeKm: 9 },
        { id: "A", label: "Rock A", isRock: true, isHostile: false, isFriendly: false, rangeKm: 3 },
      ]),
    ).toEqual({
      allies: 1,
      hostiles: 2,
      neutral: 0,
      derelicts: 1,
      rocks: 1,
      summary: "Bubble: 1 Ally · 2 Foe · 1 Derelict · 1 Rock",
    });
    expect(summarizeSpaceForces([])).toBeNull();

    // Wave BM: Nearest disabled derelict salvage opportunity selector
    const nearestHulk = pickNearestDerelictOrbitalContact([
      { id: "r1", label: "Raider 1", isRock: false, isHostile: true, isFriendly: false, rangeKm: 4 },
      { id: "h2", label: "Far Hulk", isRock: false, isHostile: false, isFriendly: false, isDerelict: true, rangeKm: 19 },
      { id: "h1", label: "Near Hulk", isRock: false, isHostile: false, isFriendly: false, isDerelict: true, rangeKm: 7.5 },
    ]);
    expect(nearestHulk?.id).toBe("h1");
    expect(
      pickNearestDerelictOrbitalContact([
        { id: "r1", label: "Raider", isRock: false, isHostile: true, isFriendly: false, rangeKm: 4 },
      ]),
    ).toBeNull();

    // Wave BN: Orbital contact range vs threat priority sorting
    const unsorted = [
      { id: "h1", label: "Hulk", isRock: false, isHostile: false, isFriendly: false, isDerelict: true, rangeKm: 5 },
      { id: "r_slow", label: "Raider Slow", isRock: false, isHostile: true, isFriendly: false, rangeKm: 10, closingMps: 40 },
      { id: "r_fast", label: "Raider Fast", isRock: false, isHostile: true, isFriendly: false, rangeKm: 28, closingMps: 260 },
    ];
    expect(sortOrbitalContacts(unsorted, "range").map((c) => c.id)).toEqual(["h1", "r_slow", "r_fast"]);
    expect(sortOrbitalContacts(unsorted, "threat").map((c) => c.id)).toEqual(["r_fast", "r_slow", "h1"]);

    // Wave BP: Incoming torpedo PDC envelope intrusion & nearest inbound distance
    const pdcIntrusion = extractOrbitalHolotankSummary({
      pdc_range_km: 18,
      contacts: [{ id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 }],
      torpedoes: [
        { id: 1, x_km: 25, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 16 },
        { id: 2, x_km: 12, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 12 },
      ],
    });
    expect(pdcIntrusion.inPdcEnvelopeCount).toBe(1);
    expect(pdcIntrusion.minIncomingTorpedoKm).toBe(12);
    const mergedPdc = summarizeCombinedTorpedoThreat(pdcIntrusion, [], "AUTO");
    expect(mergedPdc.inPdcCount).toBe(1);
    expect(mergedPdc.nearestInboundKm).toBe(12);
    expect(mergedPdc.imminent).toBe(true);

    // Wave BQ: Space range-rate intercept maneuver & weak-band advisory. B-007: a lock means a
    // bubble, where the server refuses every `+helm/guidance` mode, so none of it is a button.
    const lockRear = decodeSpaceFireFeed({
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Raider", range_m: 12_000, facet: "rear" },
        mounts: [],
      },
    });
    expect(evaluateSpaceInterceptAdvisory(lockRear, 210)).toEqual({
      kind: "overshoot",
      label: "Overshoot Risk (+210 m/s)",
    });
    expect(evaluateSpaceInterceptAdvisory(lockRear, -65)).toEqual({
      kind: "opening",
      label: "Target Opening (-65 m/s)",
    });
    expect(evaluateSpaceInterceptAdvisory(lockRear, 10)).toEqual({
      kind: "weak_band",
      label: "Weak Band: Rear",
    });

    // Wave BR: Space EMCON posture mismatch advisories
    expect(
      evaluateSpaceEmconAdvisory(decodeSpaceFireFeed({ emcon: "ghost" }), 2, 0),
    ).toEqual({
      kind: "sensors_cold",
      label: "Stealth Emcon in Combat",
      actionLabel: "Combat Sensors",
      actionCommand: "+helm/emcon combat",
    });
    expect(
      evaluateSpaceEmconAdvisory(decodeSpaceFireFeed({ emcon: "combat" }), 0, 0),
    ).toEqual({
      kind: "hot_signature",
      label: "High Radar Signature",
      actionLabel: "Standard Emcon",
      actionCommand: "+helm/emcon standard",
    });
    expect(
      evaluateSpaceEmconAdvisory(decodeSpaceFireFeed({ emcon: "combat" }), 1, 0),
    ).toBeNull();

    // Wave BT: Mount offline (`down`) & low ordnance (`<= 25%`) combat alerts
    const mountAlerts = evaluateSpaceCombatAlerts(
      decodeSpaceFireFeed({
        hull_pct: 90,
        heat_permille: 200,
        delta_v_mps: 500,
        fire: {
          mounts: [
            { id: "laser_port", family: "laser", state: "down", ready_in_ms: 0 },
            { id: "tubes_fwd", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 1, rounds_max: 8 },
          ],
        },
      }),
    );
    expect(mountAlerts.map((a) => a.id)).toEqual(["mounts_down", "mounts_low"]);
    expect(mountAlerts[0]?.label).toBe("Mount Offline");
    expect(mountAlerts[1]?.detail).toBe("tubes_fwd (1/8)");

    // Wave BU: 6-DOF Bow Docking contact ETA & coaching hint
    const dockLateral = evaluateDockingTelemetry({
      dx_mm: 500,
      dy_mm: 0,
      dz_mm: 3000,
      vz_mmps: 300,
    });
    expect(dockLateral?.touchdownEtaS).toBe(10);
    expect(dockLateral?.coachHint).toBe("Center Lateral (W/A/S/D)");
    const dockReady = evaluateDockingTelemetry({
      dx_mm: 20,
      dy_mm: -10,
      dz_mm: 300,
      vz_mmps: 250,
      pitch_mdeg: 100,
      yaw_mdeg: -100,
      roll_mdeg: 200,
    });
    expect(dockReady?.touchdownEtaS).toBe(1.2);
    expect(dockReady?.coachHint).toBe("Ready for Capture!");

    // Wave BV: Dual damage + flight-time readout & best-ready-mount selection
    const bvSnap = decodeSpaceFireFeed({
      fire: {
        lock: { id: "raider_1", label: "Raider", range_m: 12000, facet: "rear" },
        mounts: [
          { id: "laser_def", family: "laser", state: "ready", ready_in_ms: 0, mode: "defense", damage: 30 },
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense", damage: 18 },
          { id: "spinal_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 8, rounds_max: 20, damage: 24, flight_ms: 1400 },
          { id: "tubes_fwd", family: "tubes", state: "cycling", ready_in_ms: 3500, rounds: 4, rounds_max: 8, damage: 45, flight_ms: 5000 },
        ],
      },
    });
    expect(formatMountAtLockEffect(bvSnap.mounts[2]!)).toBe("24 dmg · 1.4s flight");
    expect(pickBestReadySpaceMountId(bvSnap.mounts, true)).toBe("spinal_1");
    expect(pickBestReadySpaceMountId(bvSnap.mounts, false)).toBeNull();

    // Wave BW: Incoming torpedo coverage-gap warning when 0 lasers assigned to defense
    const bwSnap = decodeSpaceFireFeed({
      pdc_mode: "AUTO",
      fire: {
        mounts: [
          { id: "laser_port", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
          { id: "laser_stbd", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense" },
        ],
      },
    });
    const bwThreat = summarizeCombinedTorpedoThreat(
      {
        liveTorpedoCount: 2,
        minTorpedoTtiS: 9,
        inPdcEnvelopeCount: 1,
        minIncomingTorpedoKm: 7.5,
        outboundTorpedoCount: 0,
        minOutboundTorpedoTtiS: null,
      },
      [],
      "AUTO",
      bwSnap.mounts,
    );
    expect(bwThreat.offenseLasersIdleCount).toBe(2);
    expect(
      summarizeCombinedTorpedoThreat(
        {
          liveTorpedoCount: 2,
          minTorpedoTtiS: 9,
          inPdcEnvelopeCount: 1,
          minIncomingTorpedoKm: 7.5,
          outboundTorpedoCount: 0,
          minOutboundTorpedoTtiS: null,
        },
        [],
        "AUTO",
        bvSnap.mounts,
      ).offenseLasersIdleCount,
    ).toBe(0);

    // Wave BY: Bingo Delta-V danger escalation (< 35 m/s) with Cut Thrust safeguard & thermal_hold action
    const bingoAlerts = evaluateSpaceCombatAlerts(
      decodeSpaceFireFeed({ hull_pct: 90, heat_permille: 200, delta_v_mps: 20 }),
    );
    expect(bingoAlerts).toEqual([
      {
        id: "low_dv",
        severity: "danger",
        label: "Bingo Delta-V",
        detail: "20 m/s",
        actionLabel: "Cut Thrust (0%)",
        actionCommand: "+helm/thrust 0",
      },
    ]);
    expect(
      evaluateSpaceEngagementSolution(
        decodeSpaceFireFeed({
          fire: {
            lock_id: "raider_1",
            mounts: [{ id: "laser_port", family: "laser", mode: "offense", state: "too_hot", ready_in_ms: 0 }],
          },
        }),
      ),
    ).toEqual({
      kind: "thermal_hold",
      label: "Thermal Hold · Cool Mounts",
      actionLabel: "Cut Thrust",
      actionCommand: "+helm/thrust 0",
    });

    // Wave BZ: Shortest space mount reload countdown when 0 offensive mounts are ready
    const spaceCycling = summarizeSpaceCombatReadiness([
      { id: "laser_1", family: "laser", state: "cycling", readyInMs: 4200, mode: "offense", rounds: null, roundsMax: null, damage: null, flightMs: null },
      { id: "spinal_1", family: "spinal", state: "cycling", readyInMs: 2400, mode: null, rounds: 10, roundsMax: 20, damage: null, flightMs: null },
    ]);
    expect(spaceCycling.nextReadyMs).toBe(2400);
    expect(spaceCycling.summary).toBe("0/2 ready · next 2.4s · 10 slugs");

    // Wave CB: Web Orbital Radar Minimap projection (PDC intrusion, derelict, lock sightline, inbound/outbound torpedoes)
    const radarPlot = computeOrbitalRadarPlot(
      {
        range_km: 100,
        pdc_range_km: 15,
        lock: "raider_1",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, kind: "ship" },
          { id: "raider_1", label: "Corsair", x_km: 50, y_km: 0, z_km: 0, kind: "ship", relation: "hostile", locked: true },
          { id: "hulk_1", label: "Hulk", x_km: 0, y_km: 25, z_km: 0, kind: "derelict", relation: "neutral" },
        ],
        rocks: [{ id: "A", label: "Rock A", x_km: -20, y_km: 0, z_km: 0 }],
        torpedoes: [
          { id: 1, x_km: 8, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 5 },
          { id: 2, x_km: 20, y_km: 0, z_km: 0, target_x_km: 50, target_y_km: 0, target_z_km: 0, tti_s: 12 },
        ],
      },
      "raider_1",
      45,
    );
    expect(radarPlot).not.toBeNull();
    expect(radarPlot?.pdcAlert).toBe(true);
    expect(radarPlot?.pdcRadiusPx).toBeGreaterThan(0);
    expect(radarPlot?.lockedBlip).not.toBeNull();
    expect(radarPlot?.shipYawDeg).toBe(45);
    expect(radarPlot?.blips.find((b) => b.id === "raider_1")?.command).toBe("+tac/lock raider_1");
    expect(radarPlot?.blips.find((b) => b.id === "hulk_1")?.kind).toBe("derelict");
    expect(radarPlot?.blips.find((b) => b.id === "A")?.command).toBe("+helm/approach A");
    expect(radarPlot?.blips.find((b) => b.id === "torp.1")?.kind).toBe("torpedo_in");
    expect(radarPlot?.blips.find((b) => b.id === "torp.2")?.kind).toBe("torpedo_out");

    // Wave CC: Orbital Radar magnification zoom & relative velocity vectors
    const zoomedPlot = computeOrbitalRadarPlot(
      {
        range_km: 100,
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, kind: "ship" },
          { id: "raider_v", label: "Corsair", x_km: 20, y_km: 0, z_km: 0, vx_kms: -0.2, vy_kms: 0.1, kind: "ship", relation: "hostile" },
        ],
      },
      null,
      0,
      2,
    );
    expect(zoomedPlot?.rangeKm).toBe(50);
    const rvBlip = zoomedPlot?.blips.find((b) => b.id === "raider_v");
    expect(rvBlip?.vxPx).not.toBeNull();
    expect(rvBlip?.vyPx).not.toBeNull();

    // Wave CD: Live Space engagement tally scorecard (`1 Fired · 1 Salvo`). B-117: toggling point defense
    // and approaching a wreck are orders, not results, and count for nothing.
    const evts = [
      parseSpaceCombatEvent("Laser battery fired on `raider_1` (1 combat event(s)).", 1)!,
      parseSpaceCombatEvent("Launched torpedo salvo (x2) at `raider_1`.", 2)!,
      parseSpaceCombatEvent("PDC auto-intercept enabled.", 3)!,
      parseSpaceCombatEvent("PDC auto-intercept disabled.", 4)!,
    ];
    expect(
      parseSpaceCombatEvent(
        "Braking approach ordered toward disabled derelict `Hulk` (#42) (burned 12 kg reaction mass; standing order `thrust` rev 3).",
        5,
      ),
    ).toBeNull();
    expect(summarizeSpaceCombatEvents(evts)).toEqual({
      fired: 1,
      salvos: 1,
      summary: "1 Fired · 1 Salvo",
    });
    expect(summarizeSpaceCombatEvents([])).toBeNull();

    // Wave CE: Orbital Radar own-ship velocity / prograde drift vector tip
    const driftPlot = computeOrbitalRadarPlot(
      {
        range_km: 100,
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0.25, vy_kms: 0.15, kind: "ship" },
          { id: "raider_ce", label: "Corsair", x_km: 20, y_km: 0, z_km: 0, kind: "ship", relation: "hostile" },
        ],
      },
      null,
      0,
    );
    expect(driftPlot?.ownVelTip).not.toBeNull();
    expect(driftPlot!.ownVelTip!.x).toBeGreaterThan(90);
    expect(driftPlot!.ownVelTip!.y).toBeLessThan(90);
    expect(radarPlot?.ownVelTip).toBeNull();

    // Wave CF: Orbital Radar incoming torpedo header tally/TTI & projected flight trajectory endpoints
    expect(radarPlot?.incomingTorpedoCount).toBe(1);
    expect(radarPlot?.minIncomingTorpedoTtiS).toBe(5);
    const inTorp = radarPlot?.blips.find((b) => b.id === "torp.1");
    const outTorp = radarPlot?.blips.find((b) => b.id === "torp.2");
    expect(inTorp?.targetX).toBe(90);
    expect(inTorp?.targetY).toBe(90);
    expect(outTorp?.targetX).toBe(90);
    expect(outTorp?.targetY).toBeLessThan(90);

    // Wave CH: Per-warhead inbound torpedo tracking list sorted by soonest TTI & PDC envelope flag
    const chHolo = extractOrbitalHolotankSummary({
      pdc_range_km: 12,
      contacts: [{ id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 }],
      torpedoes: [
        { id: "far", x_km: 20, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 15 },
        { id: "near", x_km: 8, y_km: 0, z_km: 0, target_x_km: 0, target_y_km: 0, target_z_km: 0, tti_s: 4 },
        { id: "out", x_km: 10, y_km: 0, z_km: 0, target_x_km: 50, target_y_km: 0, target_z_km: 0, tti_s: 9 },
      ],
    });
    expect(chHolo.inboundTorpedoes).toEqual([
      { id: "near", rangeKm: 8, ttiS: 4, inPdc: true },
      { id: "far", rangeKm: 20, ttiS: 15, inPdc: false },
    ]);

    // Wave CJ: Web Space 3D center boresight flight reticle telemetry (`Spinal On Bore` / `Incoming Torp`)
    const cjSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 120,
      fire: { lock_id: "raider_cj", lock: { id: "raider_cj", label: "Corsair", range_m: 12000, facet: "front" } },
    });
    expect(
      evaluateSpaceCenterReticle(cjSnap, { bearingDeg: 2, pitchDeg: 0 }, { inPdcCount: 0, minTtiS: null }),
    ).toEqual({ tone: "aligned", label: "Spinal On Bore · 12.0 km" });
    expect(
      evaluateSpaceCenterReticle(cjSnap, { bearingDeg: 14, pitchDeg: 0 }, { inPdcCount: 0, minTtiS: null }),
    ).toEqual({ tone: "caution", label: "Slew 14° · 12.0 km" });
    expect(
      evaluateSpaceCenterReticle(cjSnap, { bearingDeg: 2, pitchDeg: 0 }, { inPdcCount: 1, minTtiS: 4 }),
    ).toEqual({ tone: "danger", label: "Incoming Torp (T-4s)!" });
    // Wave DF: Exposed strike-band cue (`[Aft]`) on locked reticle & burn G-load on unlocked flight reticle
    const dfRearSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 120,
      fire: { lock_id: "raider_df", lock: { id: "raider_df", label: "Corsair", range_m: 12000, facet: "rear" } },
    });
    expect(
      evaluateSpaceCenterReticle(dfRearSnap, { bearingDeg: 2, pitchDeg: 0 }, { inPdcCount: 0, minTtiS: null }),
    ).toEqual({ tone: "aligned", label: "Spinal On Bore · 12.0 km · [Aft]" });
    const dfFreeSnap = decodeSpaceFireFeed({ seated: true, yaw_deg: 45, pitch_deg: 0, speed_mps: 240 });
    expect(
      evaluateSpaceCenterReticle(dfFreeSnap, null, { inPdcCount: 0, minTtiS: null }, 1.6),
    ).toEqual({ tone: "nominal", label: "Hdg 045° · 240 m/s · 1.6G" });

    // Wave CL: Orbital Radar ±6° spinal boresight aim cone & on-bore detection
    const clHolo = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_cl", label: "Corsair", relation: "hostile", x_km: 25, y_km: 0, z_km: 0, locked: true },
      ],
    };
    const onBorePlot = computeOrbitalRadarPlot(clHolo, "raider_cl", 2, 1);
    expect(onBorePlot?.spinalConePoints).toMatch(/^90,90 /);
    expect(onBorePlot?.spinalOnBore).toBe(true);
    const offBorePlot = computeOrbitalRadarPlot(clHolo, "raider_cl", 45, 1);
    expect(offBorePlot?.spinalOnBore).toBe(false);

    // Wave CM: Sorted per-warhead outbound torpedo tracking list with remaining distance to target
    const cmHolo = extractOrbitalHolotankSummary({
      contacts: [{ id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 }],
      torpedoes: [
        { id: "s2", x_km: 10, y_km: 0, z_km: 0, target_x_km: 40, target_y_km: 0, target_z_km: 0, tti_s: 16 },
        { id: "s1", x_km: 22, y_km: 0, z_km: 0, target_x_km: 40, target_y_km: 0, target_z_km: 0, tti_s: 9 },
      ],
    });
    expect(cmHolo.outboundTorpedoes).toEqual([
      { id: "s1", rangeKm: 18, ttiS: 9, inPdc: false },
      { id: "s2", rangeKm: 30, ttiS: 16, inPdc: false },
    ]);

    // Wave CO: Naval Engagement after-action log plain-text formatter
    expect(
      formatSpaceEngagementReport(
        "Ceres Orbit",
        { fired: 2, salvos: 1, summary: "2 Fired · 1 Salvo" },
        [
          { tag: "Rail", summary: "Railgun fired at Corsair" },
          { tag: "PDC", summary: "PDC auto-intercept enabled." },
        ],
      ),
    ).toBe("Naval Engagement (Ceres Orbit) · 2 Fired · 1 Salvo | [Rail] Railgun fired at Corsair; [PDC] PDC auto-intercept enabled.");

    // Wave CR: Space 3D ecliptic vertical altitude delta (`▲8.0k` / `▼4.5k`) on holotank & radar plot
    expect(formatAltitudeDeltaBadge(8)).toBe("▲8.0k");
    expect(formatAltitudeDeltaBadge(-4.5)).toBe("▼4.5k");
    expect(formatAltitudeDeltaBadge(0.4)).toBeNull();
    expect(formatAltitudeDeltaBadge(null)).toBeNull();
    const crHolo = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 2 },
        { id: "high_cr", label: "Highliner", relation: "hostile", x_km: 20, y_km: 0, z_km: 10 },
        { id: "low_cr", label: "Skimmer", relation: "hostile", x_km: -20, y_km: 0, z_km: -2.5 },
      ],
    };
    const crSummary = extractOrbitalHolotankSummary(crHolo);
    expect(crSummary.contacts.find((c) => c.id === "high_cr")?.deltaZKm).toBe(8);
    expect(crSummary.contacts.find((c) => c.id === "low_cr")?.deltaZKm).toBe(-4.5);
    const crPlot = computeOrbitalRadarPlot(crHolo, null, 0, 1);
    expect(crPlot?.blips.find((b) => b.id === "high_cr")?.deltaZKm).toBe(8);
    expect(crPlot?.blips.find((b) => b.id === "low_cr")?.deltaZKm).toBe(-4.5);

    // Wave CS: Own-ship live thrust/burn vector & G-load telemetry on Orbital Radar plot
    const csBurnPlot = computeOrbitalRadarPlot(
      {
        range_km: 100,
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, ax_mps2: 14.7, ay_mps2: 4.9, az_mps2: 0 },
          { id: "raider_cs", label: "Corsair", relation: "hostile", x_km: 20, y_km: 0, z_km: 0 },
        ],
      },
      null,
      0,
      1,
    );
    expect(csBurnPlot?.ownBurnG).toBe(1.6);
    expect(csBurnPlot?.ownAccelTip).not.toBeNull();
    expect(csBurnPlot!.ownAccelTip!.x).toBeGreaterThan(90);
    expect(csBurnPlot!.ownAccelTip!.y).toBeLessThan(90);
    expect(crPlot?.ownBurnG).toBeNull();
    expect(crPlot?.ownAccelTip).toBeNull();

    // Wave CU: Space Ballistic Railgun Lead Pip calculation & mount flight_ms selection
    expect(
      pickBestBallisticFlightMs([
        { id: "laser_1", family: "laser", state: "ready", readyInMs: 0, mode: "offense", rounds: null, roundsMax: null, damage: 20, flightMs: null },
        { id: "rail_1", family: "spinal", state: "ready", readyInMs: 0, mode: null, rounds: 8, roundsMax: 10, damage: 45, flightMs: 5000 },
        { id: "torp_1", family: "tubes", state: "cycling", readyInMs: 3000, mode: null, rounds: 4, roundsMax: 4, damage: 90, flightMs: 4000 },
      ]),
    ).toBe(5000);
    const cuLeadPlot = computeOrbitalRadarPlot(
      {
        range_km: 100,
        lock: "raider_cu",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
          { id: "raider_cu", label: "Corsair", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.4, vz_kms: 0 },
        ],
      },
      "raider_cu",
      0,
      1,
      5000,
    );
    expect(cuLeadPlot?.leadPip).not.toBeNull();
    expect(cuLeadPlot!.leadPip!.flightSec).toBe(5);
    expect(cuLeadPlot!.leadPip!.bearingDeg).toBe(6);
    expect(cuLeadPlot!.leadPip!.command).toBe("+helm/heading 6,0");
    expect(cuLeadPlot!.leadPip!.x).toBeGreaterThan(cuLeadPlot!.lockedBlip!.x);

    // Wave CX: Own-ship live burn endurance (`Burn 1.6G · 31s dV` & low-dV warning <= 15s)
    expect(
      evaluateSpaceBurnEndurance(
        {
          contacts: [{ id: "self", you: true, ax_mps2: 14.7, ay_mps2: 4.9, az_mps2: 0 }],
        },
        480,
      ),
    ).toEqual({
      gLoad: 1.6,
      burnSec: 31,
      low: false,
      label: "Burn 1.6G · 31s dV",
    });
    expect(
      evaluateSpaceBurnEndurance(
        {
          contacts: [{ id: "self", you: true, ax_mps2: 14.7, ay_mps2: 4.9, az_mps2: 0 }],
        },
        150,
      )?.low,
    ).toBe(true);
    expect(evaluateSpaceBurnEndurance({ contacts: [{ id: "self", you: true, ax_mps2: 0, ay_mps2: 0, az_mps2: 0 }] }, 480)).toBeNull();
    // Wave DD: Moving own-ship burn endurance includes retro-stop time estimate (`Stop ~Xs`) and warns when speed > dV
    expect(
      evaluateSpaceBurnEndurance(
        {
          contacts: [{ id: "self", you: true, vx_kms: 0.31, vy_kms: 0, vz_kms: 0, ax_mps2: 15.5, ay_mps2: 0, az_mps2: 0 }],
        },
        480,
      ),
    ).toEqual({
      gLoad: 1.6,
      burnSec: 31,
      stopSec: 20,
      low: false,
      label: "Burn 1.6G · 31s dV · Stop ~20s",
    });
    expect(
      evaluateSpaceBurnEndurance(
        {
          contacts: [{ id: "self", you: true, vx_kms: 0.6, vy_kms: 0, vz_kms: 0, ax_mps2: 15.5, ay_mps2: 0, az_mps2: 0 }],
        },
        480,
      )?.low,
    ).toBe(true);
    // Wave DH: Space bridge maneuver hotkeys (`U` decouple, `B` flip retrograde, `H` match locked velocity)
    const dhSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 200,
      prograde_bearing_deg: 45,
      prograde_pitch_deg: 10,
      fire: { lock_id: "raider_dh", lock: { id: "raider_dh", label: "Corsair", range_m: 15000 } },
    });
    expect(resolveSpaceBridgeHotkey("u", dhSnap)).toEqual({ commands: ["+helm/decouple"], isTactical: false });
    expect(resolveSpaceBridgeHotkey("b", dhSnap)).toEqual({ commands: ["+helm/heading 225,-10"], isTactical: false });
    expect(resolveSpaceBridgeHotkey("h", dhSnap)).toBeNull();
    // Wave DI: O (align prograde), Y (approach lock), J (aim/lead nose slew) hotkeys
    expect(resolveSpaceBridgeHotkey("o", dhSnap)).toEqual({ commands: ["+helm/heading 45,10"], isTactical: false });
    expect(resolveSpaceBridgeHotkey("y", dhSnap)).toEqual({ commands: ["+helm/approach raider_dh"], isTactical: false });
    expect(resolveSpaceBridgeHotkey("j", dhSnap, 1, "+helm/heading 12,-3")).toEqual({
      commands: ["+helm/heading 12,-3"],
      isTactical: false,
    });
    // Wave DK: Space reticle live closing velocity (`+140 m/s`) & space mount low-ammo `!` warning
    expect(
      evaluateSpaceCenterReticle(
        dfRearSnap,
        { bearingDeg: 2, pitchDeg: 0 },
        { inPdcCount: 0, minTtiS: null },
        null,
        140,
      ),
    ).toEqual({ tone: "aligned", label: "Spinal On Bore · 12.0 km · +140 m/s (T-1m 26s) · [Aft]" });
    expect(
      formatMountMeta({
        id: "tubes_1",
        family: "tubes",
        state: "ready",
        readyInMs: 0,
        mode: null,
        rounds: 2,
        roundsMax: 12,
        damage: null,
        flightMs: null,
      }),
    ).toBe("Tubes · 2/12!");

    // Wave DL: Space reticle offensive cycle countdown, thermal critical warning, & incoming torpedo PDC readiness
    const dlSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 120,
      heat_permille: 910,
      pdc_mode: "manual",
      fire: {
        lock_id: "raider_dl",
        lock: { id: "raider_dl", label: "Corsair", range_m: 12000, facet: "front" },
        mounts: [
          { id: "spinal_1", family: "spinal", state: "cycling", ready_in_ms: 2400 },
          { id: "pdc_1", family: "point_defence", state: "ready" },
        ],
      },
    });
    expect(
      evaluateSpaceCenterReticle(dlSnap, { bearingDeg: 2, pitchDeg: 0 }, { inPdcCount: 0, minTtiS: null }),
    ).toEqual({ tone: "aligned", label: "Spinal On Bore · 12.0 km · Cycle 2.4s · Heat 91%!" });
    expect(
      evaluateSpaceCenterReticle(dlSnap, { bearingDeg: 2, pitchDeg: 0 }, { inPdcCount: 1, minTtiS: 4 }),
    ).toEqual({ tone: "danger", label: "Incoming Torp (T-4s)! · PDC Manual!" });
    // Wave DN: Space incoming torpedo reticle appends nearest inbound warhead distance (`6.0 km`)
    expect(
      evaluateSpaceCenterReticle(
        dlSnap,
        { bearingDeg: 2, pitchDeg: 0 },
        { inPdcCount: 1, minTtiS: 4, nearestInboundKm: 6.0 },
      ),
    ).toEqual({ tone: "danger", label: "Incoming Torp (T-4s)! · PDC Manual! · 6.0 km" });

    // Wave DO: Space reticle surfaces outbound salvo sync TTI & EMCON Silent indicator
    const doSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 120,
      emcon: "silent",
      fire: {
        lock_id: "raider_do",
        lock: { id: "raider_do", label: "Corsair", range_m: 12000, facet: "front" },
      },
    });
    expect(
      evaluateSpaceCenterReticle(
        doSnap,
        { bearingDeg: 2, pitchDeg: 0 },
        { inPdcCount: 0, minTtiS: null, outboundCount: 1, minOutboundTtiS: 11 },
      ),
    ).toEqual({ tone: "aligned", label: "Spinal On Bore · 12.0 km · 1 Salvo T-11s · Silent" });

    // Wave DP: Space reticle Low dV! warning elevates nominal free-flight reticle tone to caution
    const dpLowDvSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 45,
      pitch_deg: 0,
      speed_mps: 120,
      delta_v_mps: 42,
    });
    expect(
      evaluateSpaceCenterReticle(dpLowDvSnap, null, { inPdcCount: 0, minTtiS: null }),
    ).toEqual({ tone: "caution", label: "Hdg 045° · 120 m/s · Low dV!" });

    // Wave DQ: Space reticle recognizes canonical ghost / passive EMCON postures
    const dqGhostSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 45,
      pitch_deg: 0,
      speed_mps: 120,
      emcon: "ghost",
    });
    expect(
      evaluateSpaceCenterReticle(dqGhostSnap, null, { inPdcCount: 0, minTtiS: null }),
    ).toEqual({ tone: "nominal", label: "Hdg 045° · 120 m/s · Ghost" });
    const dqPassiveSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 45,
      pitch_deg: 0,
      speed_mps: 120,
      emcon: "passive",
    });
    expect(
      evaluateSpaceCenterReticle(dqPassiveSnap, null, { inPdcCount: 0, minTtiS: null }),
    ).toEqual({ tone: "nominal", label: "Hdg 045° · 120 m/s · Passive" });

    // Wave DW: Canonical ship EMCON posture cycler
    expect(nextSpaceEmconPosture("ghost")).toBe("passive");
    expect(nextSpaceEmconPosture("passive")).toBe("standard");
    expect(nextSpaceEmconPosture("standard")).toBe("combat");
    expect(nextSpaceEmconPosture("combat")).toBe("ghost");
    expect(nextSpaceEmconPosture(null)).toBe("combat");

    // Wave EA: Space center reticle surfaces locked target 3D vertical altitude delta (▲ / ▼)
    const eaSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 120,
      fire: { lock: { id: "raider_ea", label: "Corsair", range_m: 14_000, facet: "front" }, mounts: [] },
    });
    expect(
      evaluateSpaceCenterReticle(eaSnap, { bearingDeg: 2, pitchDeg: 0 }, { inPdcCount: 0, minTtiS: null }, null, 120, 8),
    ).toEqual({ tone: "aligned", label: "Spinal On Bore · 14.0 km · +120 m/s (T-1m 57s) · ▲8.0k" });
    expect(
      evaluateSpaceCenterReticle(eaSnap, { bearingDeg: 14, pitchDeg: 0 }, { inPdcCount: 0, minTtiS: null }, null, null, -4.5),
    ).toEqual({ tone: "caution", label: "Slew 14° · 14.0 km · ▼4.5k" });

    // Wave EB + EC: Space center reticle surfaces locked target active burn badge & closure ETA
    expect(
      evaluateSpaceCenterReticle(eaSnap, { bearingDeg: 2, pitchDeg: 0 }, { inPdcCount: 0, minTtiS: null }, null, 120, 8, "Burn 1.0G"),
    ).toEqual({ tone: "aligned", label: "Spinal On Bore · 14.0 km · +120 m/s (T-1m 57s) · ▲8.0k · Burn 1.0G" });

    // Wave ED: Space bridge [K] hotkey cycles canonical ship EMCON posture
    expect(resolveSpaceBridgeHotkey("k", decodeSpaceFireFeed({ emcon: "combat" }))).toEqual({
      commands: ["+helm/emcon ghost"],
      isTactical: false,
    });
    expect(resolveSpaceBridgeHotkey("K", decodeSpaceFireFeed({ emcon: "ghost" }))).toEqual({
      commands: ["+helm/emcon passive"],
      isTactical: false,
    });

    // Wave EE: Live torpedo magazine inventory aggregation & dry lockout
    expect(summarizeTorpedoInventory([])).toMatchObject({ hasTubes: false, isDry: false, badgeLabel: null });
    expect(
      summarizeTorpedoInventory([
        { id: "tube_p", family: "tubes", state: "ready", readyInMs: 0, mode: null, rounds: 4, roundsMax: 6, damage: null, flightMs: null },
        { id: "tube_s", family: "tubes", state: "cycling", readyInMs: 2500, mode: null, rounds: 2, roundsMax: 6, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ hasTubes: true, tubeCount: 2, readyTubeCount: 1, totalRounds: 6, totalRoundsMax: 12, isDry: false, isLow: false, badgeLabel: "6/12" });
    expect(
      summarizeTorpedoInventory([
        { id: "tube_p", family: "tubes", state: "ready", readyInMs: 0, mode: null, rounds: 2, roundsMax: 12, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ isDry: false, isLow: true, badgeLabel: "2/12" });
    expect(
      summarizeTorpedoInventory([
        { id: "tube_p", family: "tubes", state: "empty", readyInMs: 0, mode: null, rounds: 0, roundsMax: 12, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ isDry: true, isLow: false, badgeLabel: "Dry" });

    // Wave EF: Dual-mode laser posture split summary
    expect(summarizeLaserPosture([])).toMatchObject({ totalLasers: 0, badgeLabel: null });
    expect(
      summarizeLaserPosture([
        { id: "laser_p", family: "laser", state: "ready", readyInMs: 0, mode: "offense", rounds: null, roundsMax: null, damage: 45, flightMs: null },
        { id: "laser_s", family: "laser", state: "ready", readyInMs: 0, mode: "offense", rounds: null, roundsMax: null, damage: 45, flightMs: null },
        { id: "laser_d", family: "laser", state: "ready", readyInMs: 0, mode: "defense", rounds: null, roundsMax: null, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ totalLasers: 3, offenseCount: 2, defenseCount: 1, allOffense: false, allDefense: false, badgeLabel: "2 Off / 1 Def" });
    expect(
      summarizeLaserPosture([
        { id: "laser_p", family: "laser", state: "ready", readyInMs: 0, mode: "defense", rounds: null, roundsMax: null, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ allOffense: false, allDefense: true, badgeLabel: "1 Def" });

    // Wave EG: Spinal railgun slug magazine inventory & dry lockout
    expect(summarizeSpinalInventory([])).toMatchObject({ hasSpinal: false, isDry: false, badgeLabel: null });
    expect(
      summarizeSpinalInventory([
        { id: "rail_spine", family: "spinal", state: "ready", readyInMs: 0, mode: null, rounds: 4, roundsMax: 8, damage: 120, flightMs: 2200 },
      ]),
    ).toMatchObject({ hasSpinal: true, totalRounds: 4, totalRoundsMax: 8, isDry: false, isLow: false, badgeLabel: "4/8" });
    expect(
      summarizeSpinalInventory([
        { id: "rail_spine", family: "spinal", state: "ready", readyInMs: 0, mode: null, rounds: 1, roundsMax: 8, damage: 120, flightMs: 2200 },
      ]),
    ).toMatchObject({ isDry: false, isLow: true, badgeLabel: "1/8" });
    expect(
      summarizeSpinalInventory([
        { id: "rail_spine", family: "spinal", state: "empty", readyInMs: 0, mode: null, rounds: 0, roundsMax: 8, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ isDry: true, isLow: false, badgeLabel: "Dry" });

    // Wave EH: Point-defense rotary gun drum ammo inventory & dry warning
    expect(summarizePointDefenseInventory([])).toMatchObject({ hasPointDefense: false, isDry: false, badgeLabel: null });
    expect(
      summarizePointDefenseInventory([
        { id: "pdc_dorsal", family: "point_defence", state: "ready", readyInMs: 0, mode: null, rounds: 400, roundsMax: 800, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ hasPointDefense: true, totalRounds: 400, totalRoundsMax: 800, isDry: false, isLow: false, badgeLabel: "400/800" });
    expect(
      summarizePointDefenseInventory([
        { id: "pdc_dorsal", family: "point_defence", state: "ready", readyInMs: 0, mode: null, rounds: 80, roundsMax: null, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ isDry: false, isLow: true, badgeLabel: "80" });
    expect(
      summarizePointDefenseInventory([
        { id: "pdc_dorsal", family: "point_defence", state: "empty", readyInMs: 0, mode: null, rounds: 0, roundsMax: 800, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ isDry: true, isLow: false, badgeLabel: "Dry" });

    // Wave EI: Offensive beam laser readiness states (ready, cycling, hot, defense-only)
    expect(summarizeBeamReadiness([])).toMatchObject({ totalLasers: 0, badgeLabel: null });
    expect(
      summarizeBeamReadiness([
        { id: "laser_p", family: "laser", state: "ready", readyInMs: 0, mode: "offense", rounds: null, roundsMax: null, damage: 45, flightMs: null },
        { id: "laser_s", family: "laser", state: "ready", readyInMs: 0, mode: "offense", rounds: null, roundsMax: null, damage: 45, flightMs: null },
      ]),
    ).toMatchObject({ readyOffenseCount: 2, tone: "ready", badgeLabel: "2 Rdy" });
    expect(
      summarizeBeamReadiness([
        { id: "laser_p", family: "laser", state: "ready", readyInMs: 0, mode: "defense", rounds: null, roundsMax: null, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ isBlocked: true, tone: "warn", badgeLabel: "Def Only" });
    expect(
      summarizeBeamReadiness([
        { id: "laser_p", family: "laser", state: "cycling", readyInMs: 2400, mode: "offense", rounds: null, roundsMax: null, damage: 45, flightMs: null },
      ]),
    ).toMatchObject({ tone: "cycling", badgeLabel: "2.4s" });
    expect(
      summarizeBeamReadiness([
        { id: "laser_p", family: "laser", state: "too_hot", readyInMs: 0, mode: "offense", rounds: null, roundsMax: null, damage: 45, flightMs: null },
      ]),
    ).toMatchObject({ isBlocked: true, tone: "danger", badgeLabel: "Hot" });

    // Wave EK: Spinal & Torpedo cycling / hot / past_reach status suffixes when 0 mounts ready
    expect(
      summarizeSpinalInventory([
        { id: "rail_spine", family: "spinal", state: "cycling", readyInMs: 2200, mode: null, rounds: 4, roundsMax: 8, damage: 120, flightMs: 2000 },
      ]),
    ).toMatchObject({ statusSuffix: "2.2s", badgeLabel: "4/8 · 2.2s" });
    expect(
      summarizeTorpedoInventory([
        { id: "tube_p", family: "tubes", state: "cycling", readyInMs: 3500, mode: null, rounds: 6, roundsMax: 12, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ statusSuffix: "3.5s", badgeLabel: "6/12 · 3.5s" });
    expect(
      summarizeSpinalInventory([
        { id: "rail_spine", family: "spinal", state: "past_reach", readyInMs: 0, mode: null, rounds: 4, roundsMax: 8, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ statusSuffix: "Far", badgeLabel: "4/8 · Far" });

    // Wave EL: Asteroid-belt mining telemetry badge for Space Fire Control header
    expect(formatSpaceMiningTelemetryBadge(null)).toBeNull();
    expect(
      formatSpaceMiningTelemetryBadge({ matchedRock: "R1", approachingRock: null, activeDrones: 2, laserRock: "R1" }),
    ).toBe("Laser R1 · 2 Drones");
    expect(
      formatSpaceMiningTelemetryBadge({ matchedRock: "R2", approachingRock: null, activeDrones: 0, laserRock: null }),
    ).toBe("Matched R2");
    expect(
      formatSpaceMiningTelemetryBadge({ matchedRock: null, approachingRock: "R3", activeDrones: 1, laserRock: null }),
    ).toBe("Approach R3 · 1 Drone");
  });

  it("Wave FX: unlocked space center reticle surfaces nearest hostile cue [Tab] and long-range inbound torpedo TTI", () => {
    const baseSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 45,
      speed_mps: 120,
      emcon: "standard",
      fire: { mounts: [] },
    });
    const foeReticle = evaluateSpaceCenterReticle(
      baseSnap,
      null,
      { count: 0, inPdcCount: 0, minTtiS: null },
      null,
      null,
      null,
      null,
      15,
      { label: "Corsair", rangeKm: 22.5 },
    );
    expect(foeReticle?.tone).toBe("caution");
    expect(foeReticle?.label).toContain("Foe Corsair 22.5 km [Tab]");

    const torpReticle = evaluateSpaceCenterReticle(
      baseSnap,
      null,
      { count: 2, inPdcCount: 0, minTtiS: 14 },
      null,
      null,
      null,
      null,
      15,
      { label: "Corsair", rangeKm: 22.5 },
    );
    expect(torpReticle?.tone).toBe("danger");
    expect(torpReticle?.label).toContain("2 In T-14s");
  });

  it("Wave FY: resolveSpaceBridgeHotkey guards Space/T/F/H/Y when beams blocked, ordnance dry, or dV exhausted", () => {
    const blockedDrySnap = decodeSpaceFireFeed({
      seated: true,
      delta_v_mps: 0,
      fire: {
        lock_id: "raider_fy",
        mounts: [
          { id: "laser_p", family: "laser", mode: "offense", state: "too_hot", ready_in_ms: 0 },
          { id: "tube_1", family: "tubes", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 4 },
          { id: "rail_1", family: "spinal", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 8 },
        ],
      },
    });
    expect(resolveSpaceBridgeHotkey(" ", blockedDrySnap, 2)).toBeNull();
    expect(resolveSpaceBridgeHotkey("t", blockedDrySnap, 2)).toBeNull();
    expect(resolveSpaceBridgeHotkey("f", blockedDrySnap, 2)).toBeNull();
    expect(resolveSpaceBridgeHotkey("h", blockedDrySnap, 2)).toBeNull();
    expect(resolveSpaceBridgeHotkey("y", blockedDrySnap, 2)).toBeNull();
    expect(resolveSpaceBridgeHotkey("r", blockedDrySnap, 2)).toEqual({
      commands: ["+tac/scan"],
      isTactical: true,
    });

    const readySnap = decodeSpaceFireFeed({
      seated: true,
      delta_v_mps: 120,
      fire: {
        lock_id: "raider_fy",
        mounts: [
          { id: "laser_p", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
          { id: "tube_1", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 4, rounds_max: 4 },
          { id: "rail_1", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 8, rounds_max: 8 },
        ],
      },
    });
    expect(resolveSpaceBridgeHotkey(" ", readySnap, 2)).toEqual({
      commands: ["+tac/beam raider_fy"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("t", readySnap, 2)).toEqual({
      commands: ["+tac/torp raider_fy=2"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("f", readySnap, 2)).toEqual({
      commands: ["+tac/railgun raider_fy"],
      isTactical: true,
    });
    // Review B-09: `h` must never send `+helm/match` for ship locks (only cluster asteroid pockets A/B/C)
    expect(resolveSpaceBridgeHotkey("h", readySnap, 2)).toBeNull();
    const rockSnap = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 300,
      mining: { cluster: "ceres_halo", approaching_rock: "B" },
    });
    expect(resolveSpaceBridgeHotkey("h", rockSnap, 2)).toEqual({
      commands: ["+helm/match B"],
      isTactical: false,
    });
    expect(resolveSpaceBridgeHotkey("y", readySnap, 2)).toEqual({
      commands: ["+helm/approach raider_fy"],
      isTactical: false,
    });
  });

  it("Wave GO: pickNextOrbitalTarget skips asteroid rocks when excludeRocks is true (0 dV)", () => {
    const holo = {
      range_km: 100,
      contacts: [
        { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_1", label: "Corsair", relation: "hostile", x_km: 20, y_km: 0, z_km: 0 },
      ],
      rocks: [{ id: "R1", label: "Silicate", x_km: 5, y_km: 0, z_km: 0 }],
    };
    const withRocks = pickNextOrbitalTarget(holo, null, 1, false);
    expect(withRocks?.total).toBe(2);

    const shipsOnly1 = pickNextOrbitalTarget(holo, null, 1, true);
    expect(shipsOnly1?.target.id).toBe("raider_1");
    expect(shipsOnly1?.target.isRock).toBe(false);
    expect(shipsOnly1?.total).toBe(1);

    const shipsOnly2 = pickNextOrbitalTarget(holo, "raider_1", 1, true);
    expect(shipsOnly2?.target.id).toBe("raider_1");
  });

  it("Wave GR: zero-round ready mounts are treated as dry across best-mount, readiness, alerts, labels, and ballistic lead", () => {
    const snap = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 92,
      heat_permille: 200,
      delta_v_mps: 300,
      fire: {
        lock_id: "raider_gr",
        mounts: [
          { id: "rail_dry", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 0, damage: 250, flight_ms: 4000 },
          { id: "laser_ok", family: "laser", state: "ready", ready_in_ms: 0, mode: "offense", damage: 40 },
          { id: "tube_ok", family: "tubes", state: "ready", ready_in_ms: 0, rounds: 2, rounds_max: 4, flight_ms: 9000 },
        ],
      },
    });
    expect(pickBestReadySpaceMountId(snap.mounts, true)).toBe("laser_ok");
    expect(formatMountStateLabel(snap.mounts[0]!)).toBe("Empty");
    expect(summarizeSpaceCombatReadiness(snap.mounts).readyOffense).toBe(2);
    expect(pickBestBallisticFlightMs(snap.mounts)).toBe(9000);
    const alerts = evaluateSpaceCombatAlerts(snap);
    expect(alerts.some((a) => a.id === "mounts_dry" && a.detail.includes("rail_dry"))).toBe(true);
  });

  it("Wave GT: beam past_reach maps to Far and spinal/torpedo inventory tracks isBlocked across hot/far/down/zero-round states", () => {
    expect(
      summarizeBeamReadiness([
        { id: "laser_p", family: "laser", state: "past_reach", readyInMs: 0, mode: "offense", rounds: null, roundsMax: null, damage: 45, flightMs: null },
      ]),
    ).toMatchObject({ isBlocked: true, tone: "warn", badgeLabel: "Far" });

    expect(
      summarizeSpinalInventory([
        { id: "rail_1", family: "spinal", state: "too_hot", readyInMs: 0, mode: null, rounds: 4, roundsMax: 8, damage: 120, flightMs: null },
      ]),
    ).toMatchObject({ isDry: false, isBlocked: true, statusSuffix: "Hot", badgeLabel: "4/8 · Hot" });

    expect(
      summarizeSpinalInventory([
        { id: "rail_dry", family: "spinal", state: "ready", readyInMs: 0, mode: null, rounds: 0, roundsMax: 8, damage: 120, flightMs: null },
        { id: "rail_cyc", family: "spinal", state: "cycling", readyInMs: 2200, mode: null, rounds: 4, roundsMax: 8, damage: 120, flightMs: null },
      ]),
    ).toMatchObject({ readyMountCount: 0, isDry: false, isBlocked: false, statusSuffix: "2.2s" });

    expect(
      summarizeTorpedoInventory([
        { id: "tube_1", family: "tubes", state: "past_reach", readyInMs: 0, mode: null, rounds: 4, roundsMax: 6, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ isDry: false, isBlocked: true, statusSuffix: "Far", badgeLabel: "4/6 · Far" });

    expect(
      summarizeTorpedoInventory([
        { id: "tube_1", family: "tubes", state: "down", readyInMs: 0, mode: null, rounds: 4, roundsMax: 6, damage: null, flightMs: null },
      ]),
    ).toMatchObject({ isDry: false, isBlocked: true, statusSuffix: "Down", badgeLabel: "4/6 · Down" });
  });

  it("Wave GV: evaluateSpaceCenterReticle excludes zero-round ready mounts and surfaces Wpn Hot, Past Reach, Wpn Dry, and Def Screen cues", () => {
    const mkSnap = (mounts: Array<Record<string, unknown>>) =>
      decodeSpaceFireFeed({
        seated: true,
        yaw_deg: 0,
        pitch_deg: 0,
        fire: {
          lock_id: "raider_gv",
          lock: { id: "raider_gv", label: "Corsair", range_m: 12000, facet: "front" },
          mounts,
        },
      });
    const aim = { bearingDeg: 2, pitchDeg: 0 };
    const noTorp = { inPdcCount: 0, minTtiS: null };

    // Zero-round ready railgun must not suppress cycling laser countdown
    expect(
      evaluateSpaceCenterReticle(
        mkSnap([
          { id: "rail_dry", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 0, rounds_max: 8 },
          { id: "laser_cyc", family: "laser", mode: "offense", state: "cycling", ready_in_ms: 2500 },
        ]),
        aim,
        noTorp,
      )?.label,
    ).toContain("Cycle 2.5s");

    expect(
      evaluateSpaceCenterReticle(
        mkSnap([{ id: "laser_hot", family: "laser", mode: "offense", state: "too_hot", ready_in_ms: 0 }]),
        aim,
        noTorp,
      )?.label,
    ).toContain("Wpn Hot");

    expect(
      evaluateSpaceCenterReticle(
        mkSnap([{ id: "laser_far", family: "laser", mode: "offense", state: "past_reach", ready_in_ms: 0 }]),
        aim,
        noTorp,
      )?.label,
    ).toContain("Past Reach");

    expect(
      evaluateSpaceCenterReticle(
        mkSnap([{ id: "rail_dry", family: "spinal", state: "ready", ready_in_ms: 0, rounds: 0, rounds_max: 8 }]),
        aim,
        noTorp,
      )?.label,
    ).toContain("Wpn Dry");

    expect(
      evaluateSpaceCenterReticle(
        mkSnap([{ id: "laser_def", family: "laser", mode: "defense", state: "ready", ready_in_ms: 0 }]),
        aim,
        noTorp,
      )?.label,
    ).toContain("Def Screen");
  });

  it("Wave GX: classifies ordnance_dry and mounts_offline solutions, adds Wpn Down reticle cue, and suppresses In PDC on locked derelicts", () => {
    // Zero-round cycling mount must report ordnance_dry instead of cycling
    expect(
      evaluateSpaceEngagementSolution(
        decodeSpaceFireFeed({
          fire: {
            lock_id: "raider_gx",
            mounts: [
              { id: "tube_1", family: "tubes", state: "cycling", ready_in_ms: 3200, rounds: 0, rounds_max: 4 },
            ],
          },
        }),
      ),
    ).toEqual({ kind: "ordnance_dry", label: "Ordnance Dry" });

    // Offline mount must report mounts_offline
    expect(
      evaluateSpaceEngagementSolution(
        decodeSpaceFireFeed({
          fire: {
            lock_id: "raider_gx",
            mounts: [
              { id: "laser_1", family: "laser", mode: "offense", state: "down", ready_in_ms: 0 },
            ],
          },
        }),
      ),
    ).toEqual({ kind: "mounts_offline", label: "Mounts Offline" });

    // Center reticle surfaces Wpn Down and hides [In PDC] when lockedIsNonThreat is true
    const downSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      fire: {
        lock_id: "hulk_gx",
        lock: { id: "hulk_gx", label: "Drifter", range_m: 6000, facet: "front" },
        mounts: [{ id: "laser_1", family: "laser", mode: "offense", state: "down", ready_in_ms: 0 }],
      },
    });
    const reticleNonThreat = evaluateSpaceCenterReticle(
      downSnap,
      { bearingDeg: 1, pitchDeg: 0 },
      { inPdcCount: 0, minTtiS: null },
      null,
      null,
      null,
      null,
      15,
      null,
      true,
    );
    expect(reticleNonThreat?.label).toContain("Wpn Down");
    expect(reticleNonThreat?.label).not.toContain("[In PDC]");

    // Orbital radar plot must not set lockedInPdc for a locked derelict inside PDC range
    const derelictRadar = computeOrbitalRadarPlot(
      {
        range_km: 80,
        pdc_range_km: 15,
        lock: "hulk_gx",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "hulk_gx", label: "Drifter", kind: "derelict", relation: "neutral", x_km: 6, y_km: 0, z_km: 0 },
        ],
      },
      "hulk_gx",
    );
    expect(derelictRadar?.lockedInPdc).toBe(false);
  });

  it("Wave HB: zero-round cycling mounts format as Empty, suppress cooldown bar pct, and exclude themselves from readiness nextReadyMs", () => {
    const dryCyclingTube = {
      id: "tube_1",
      family: "tubes" as const,
      state: "cycling" as const,
      readyInMs: 3400,
      mode: null,
      rounds: 0,
      roundsMax: 4,
      damage: null,
      flightMs: null,
    };
    const liveCyclingLaser = {
      id: "laser_1",
      family: "laser" as const,
      state: "cycling" as const,
      readyInMs: 5200,
      mode: "offense" as const,
      rounds: null,
      roundsMax: null,
      damage: null,
      flightMs: null,
    };

    expect(formatMountStateLabel(dryCyclingTube)).toBe("Empty");
    expect(computeMountCooldownPct(dryCyclingTube)).toBeNull();
    expect(computeMountCooldownPct(liveCyclingLaser)).toBeGreaterThan(0);

    const mixedReadiness = summarizeSpaceCombatReadiness([dryCyclingTube, liveCyclingLaser]);
    expect(mixedReadiness.nextReadyMs).toBe(5200);
    expect(mixedReadiness.summary).toContain("next 5.2s");

    const allDryReadiness = summarizeSpaceCombatReadiness([dryCyclingTube]);
    expect(allDryReadiness.nextReadyMs).toBeUndefined();
    expect(allDryReadiness.summary).not.toContain("next");
  });

  it("Wave HD: space alerts enforce exclusive mount buckets, distinguish 0 dV propellant exhaustion, and suppress weak-band advisory on non-threat locks", () => {
    const snap = decodeSpaceFireFeed({
      hull_pct: 90,
      heat_permille: 200,
      delta_v_mps: 0,
      fire: {
        lock_id: "hulk_hd",
        lock: { id: "hulk_hd", label: "Drifter", range_m: 8000, facet: "rear" },
        mounts: [
          { id: "down_dry", family: "tubes", state: "down", ready_in_ms: 0, rounds: 0, rounds_max: 4 },
          { id: "hot_dry", family: "spinal", state: "too_hot", ready_in_ms: 0, rounds: 0, rounds_max: 8 },
        ],
      },
    });
    const alerts = evaluateSpaceCombatAlerts(snap);
    expect(alerts.find((a) => a.id === "mounts_down")?.detail).toBe("down_dry");
    expect(alerts.find((a) => a.id === "mounts_hot")).toBeUndefined();
    expect(alerts.find((a) => a.id === "mounts_dry")?.detail).toBe("hot_dry");
    expect(alerts.find((a) => a.id === "low_dv")).toEqual({
      id: "low_dv",
      severity: "danger",
      label: "Propellant Exhausted",
      detail: "0 m/s",
      actionLabel: "Cut Thrust (0%)",
      actionCommand: "+helm/thrust 0",
    });

    expect(evaluateSpaceInterceptAdvisory(snap, 20, true)).toBeNull();
    expect(evaluateSpaceInterceptAdvisory(snap, 20, false)?.kind).toBe("weak_band");
    expect(evaluateSpaceInterceptAdvisory(snap, 180, true)?.kind).toBe("overshoot");
  });

  it("Wave HF: docking telemetry flags collarScrapeDanger within 1200mm and Space Bridge hotkeys guard blocked spinal/torp & non-threat Alpha Strike", () => {
    const farOver = evaluateDockingTelemetry({ dx_mm: 0, dy_mm: 0, dz_mm: 2400, vz_mmps: 950 });
    expect(farOver?.closureDanger).toBe(true);
    expect(farOver?.collarScrapeDanger).toBe(false);

    const nearOver = evaluateDockingTelemetry({ dx_mm: 0, dy_mm: 0, dz_mm: 900, vz_mmps: 950 });
    expect(nearOver?.closureDanger).toBe(true);
    expect(nearOver?.collarScrapeDanger).toBe(true);

    const blockedSnap = decodeSpaceFireFeed({
      delta_v_mps: 200,
      fire: {
        lock_id: "raider_hf",
        mounts: [
          { id: "rail_1", family: "spinal", state: "too_hot", ready_in_ms: 0, rounds: 4, rounds_max: 8 },
          { id: "tube_1", family: "tubes", state: "down", ready_in_ms: 0, rounds: 4, rounds_max: 4 },
        ],
      },
    });
    expect(resolveSpaceBridgeHotkey("f", blockedSnap, 1, null, false)).toBeNull();
    expect(resolveSpaceBridgeHotkey("t", blockedSnap, 1, null, false)).toBeNull();

    const readySnap = decodeSpaceFireFeed({
      delta_v_mps: 200,
      fire: {
        lock_id: "hulk_hf",
        mounts: [
          { id: "laser_1", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
        ],
      },
    });
    expect(resolveSpaceBridgeHotkey("g", readySnap, 1, null, true)).toBeNull();
    expect(resolveSpaceBridgeHotkey("g", readySnap, 1, null, false)?.commands).toEqual(["+tac/beam hulk_hf"]);
  });

  it("Wave HH: pickBestBallisticFlightMs excludes dry/down mounts and computeOrbitalRadarPlot suppresses leadPip on derelicts & friendlies", () => {
    expect(
      pickBestBallisticFlightMs([
        { id: "rail_dry", family: "spinal", state: "ready", readyInMs: 0, mode: null, rounds: 0, roundsMax: 6, damage: 120, flightMs: 3000 },
        { id: "rail_down", family: "spinal", state: "down", readyInMs: 0, mode: null, rounds: 6, roundsMax: 6, damage: 120, flightMs: 4000 },
      ]),
    ).toBeNull();

    expect(
      pickBestBallisticFlightMs([
        { id: "rail_dry", family: "spinal", state: "ready", readyInMs: 0, mode: null, rounds: 0, roundsMax: 6, damage: 120, flightMs: 3000 },
        { id: "tube_cyc", family: "tubes", state: "cycling", readyInMs: 2500, mode: null, rounds: 3, roundsMax: 4, damage: 90, flightMs: 8000 },
      ]),
    ).toBe(8000);

    const derelictPlot = computeOrbitalRadarPlot(
      {
        range_km: 100,
        lock: "hulk_hh",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
          { id: "hulk_hh", label: "Drifter", kind: "derelict", relation: "neutral", locked: true, x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.4, vz_kms: 0 },
        ],
      },
      "hulk_hh",
      0,
      1,
      5000,
    );
    expect(derelictPlot?.leadPip).toBeNull();

    const friendlyPlot = computeOrbitalRadarPlot(
      {
        range_km: 100,
        lock: "escort_hh",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
          { id: "escort_hh", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 20, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0.4, vz_kms: 0 },
        ],
      },
      "escort_hh",
      0,
      1,
      5000,
    );
    expect(friendlyPlot?.leadPip).toBeNull();
  });

  it("Wave HJ: hostile-tagged derelicts excluded from hostileCount, Hostiles filter, threat sort, and nearest hostile lock", () => {
    const summary = extractOrbitalHolotankSummary({
      range_km: 100,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_hj", label: "Broken Raider", kind: "derelict", relation: "hostile", x_km: 5, y_km: 0, z_km: 0, vx_kms: -0.5, vy_kms: 0, vz_kms: 0 },
        { id: "raider_hj", label: "Live Corsair", kind: "ship", relation: "hostile", x_km: 25, y_km: 0, z_km: 0, vx_kms: -0.1, vy_kms: 0, vz_kms: 0 },
      ],
    });
    expect(summary.hostileCount).toBe(1);
    expect(summary.derelictCount).toBe(1);
    expect(filterOrbitalContacts(summary.contacts, "hostile").map((c) => c.id)).toEqual(["raider_hj"]);
    expect(sortOrbitalContacts(summary.contacts, "threat").map((c) => c.id)).toEqual(["raider_hj", "hulk_hj"]);
    expect(pickNearestHostileOrbitalContact(summary.contacts)?.id).toBe("raider_hj");
  });

  it("Wave HL: formatHeldLockSummary labels Salvage Hulk/Friendly and evaluateSpaceEngagementSolution suppresses non-threat locks", () => {
    const snap = emptySpaceFireSnapshot();
    snap.lockId = "hulk_hl";
    snap.lock = { id: "hulk_hl", label: "Drifter", rangeM: 8000, facet: "rear" };
    snap.mounts = [
      { id: "laser_hl", family: "laser", state: "ready", readyInMs: 0, mode: "offense", rounds: null, roundsMax: null, damage: 85, flightMs: null },
    ];
    expect(formatHeldLockSummary(snap, "derelict")).toBe("Lock: Drifter (hulk_hl) · 8.0 km · Salvage Hulk");
    expect(formatHeldLockSummary(snap, "friendly")).toBe("Lock: Drifter (hulk_hl) · 8.0 km · Friendly");
    expect(formatHeldLockSummary(snap, null)).toBe("Lock: Drifter (hulk_hl) · 8.0 km · Strike Band: Rear");
    expect(evaluateSpaceEngagementSolution(snap, false)?.kind).toBe("weapons_hot");
    expect(evaluateSpaceEngagementSolution(snap, true)).toBeNull();
    snap.mounts = [
      { id: "tube_dry", family: "tubes", state: "empty", readyInMs: 0, mode: null, rounds: 0, roundsMax: 4, damage: 90, flightMs: 6000 },
    ];
    expect(evaluateSpaceEngagementSolution(snap, true)?.kind).toBe("ordnance_dry");
  });

  it("Wave HN: evaluateSpaceCenterReticle suppresses [Aft]/Def Screen/Past Reach on non-threat locks, escalates 0 dV!, and surfaces long-range torpedoes while locked", () => {
    const snap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      speed_mps: 40,
      delta_v_mps: 0,
      heat_permille: 200,
      fire: {
        lock_id: "hulk_hn",
        lock: { id: "hulk_hn", label: "Drifter", range_m: 8000, facet: "rear" },
        mounts: [
          { id: "laser_def", family: "laser", mode: "defense", state: "ready", ready_in_ms: 0 },
        ],
      },
    });
    const res = evaluateSpaceCenterReticle(
      snap,
      { bearingDeg: 0, pitchDeg: 0 },
      { count: 1, inPdcCount: 0, minTtiS: 14 },
      null,
      null,
      null,
      null,
      12,
      null,
      true,
    );
    expect(res?.tone).toBe("danger");
    expect(res?.label).not.toContain("[Aft]");
    expect(res?.label).not.toContain("Def Screen");
    expect(res?.label).toContain("1 In T-14s");
    expect(res?.label).toContain("0 dV!");
    expect(res?.label).not.toContain("Low dV!");

    const freeZeroDv = evaluateSpaceCenterReticle(
      decodeSpaceFireFeed({ seated: true, yaw_deg: 90, pitch_deg: 0, speed_mps: 10, delta_v_mps: 0, heat_permille: 200 }),
      null,
      { count: 0, inPdcCount: 0, minTtiS: null },
    );
    expect(freeZeroDv).toEqual({ tone: "danger", label: "Hdg 090° · 10 m/s · 0 dV!" });
  });

  it("Wave HO: computeOrbitalRadarPlot suppresses spinalOnBore when locked contact is a derelict or friendly", () => {
    const derelictAhead = computeOrbitalRadarPlot(
      {
        range_km: 100,
        lock: "hulk_ho",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "hulk_ho", label: "Drifter", kind: "derelict", relation: "hostile", locked: true, x_km: 20, y_km: 0, z_km: 0 },
        ],
      },
      "hulk_ho",
      0,
      1,
    );
    expect(derelictAhead?.spinalOnBore).toBe(false);

    const allyAhead = computeOrbitalRadarPlot(
      {
        range_km: 100,
        lock: "ally_ho",
        contacts: [
          { id: "self", you: true, x_km: 0, y_km: 0, z_km: 0 },
          { id: "ally_ho", label: "Escort", kind: "ship", relation: "friendly", locked: true, x_km: 20, y_km: 0, z_km: 0 },
        ],
      },
      "ally_ho",
      0,
      1,
    );
    expect(allyAhead?.spinalOnBore).toBe(false);
  });

  it("Wave HY: evaluateDockingTelemetry computes collarScrapeBounce, negative-range guard, and root dampeners_on", () => {
    const bounce = evaluateDockingTelemetry({
      target_label: "Stickney Cradle 02",
      dx_mm: 400,
      dy_mm: 0,
      dz_mm: 0,
      vz_mmps: 300,
      dampeners_on: false,
    });
    expect(bounce).not.toBeNull();
    expect(bounce!.targetLabel).toBe("Stickney Cradle 02");
    expect(bounce!.dampenersOn).toBe(false);
    expect(bounce!.collarScrapeBounce).toBe(true);

    const negRange = evaluateDockingTelemetry({
      dx_mm: 0,
      dy_mm: 0,
      dz_mm: -50,
      vz_mmps: 300,
    });
    expect(negRange?.rangeOk).toBe(false);
  });

  it("B-118: the docking countdown runs on the wall from the first sight of the session", () => {
    expect(dockingSecondsLeftAtMost(10_000, 10_000)).toBe(60);
    expect(dockingSecondsLeftAtMost(10_000, 52_500)).toBe(18);
    expect(dockingSecondsLeftAtMost(10_000, 500_000)).toBe(0);
  });

  it("Wave ID: evaluateSpaceCenterReticle uses Aligned Hulk/Ally and Hulk/Ally off-angle labels on non-threat locks", () => {
    const snap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      delta_v_mps: 300,
      heat_permille: 200,
      fire: {
        lock_id: "hulk_id",
        lock: { id: "hulk_id", label: "Drifter", range_m: 12_000, facet: "front" },
        mounts: [],
      },
    });
    const alignedHulk = evaluateSpaceCenterReticle(
      snap,
      { bearingDeg: 2, pitchDeg: 0 },
      { inPdcCount: 0, minTtiS: null },
      null,
      null,
      null,
      null,
      null,
      null,
      true,
      "derelict",
    );
    expect(alignedHulk).toEqual({ tone: "aligned", label: "Aligned Hulk · 12.0 km" });

    const offHulk = evaluateSpaceCenterReticle(
      snap,
      { bearingDeg: 15, pitchDeg: 0 },
      { inPdcCount: 0, minTtiS: null },
      null,
      null,
      null,
      null,
      null,
      null,
      true,
      "derelict",
    );
    expect(offHulk).toEqual({ tone: "nominal", label: "Hulk 15° · 12.0 km" });

    const alignedAlly = evaluateSpaceCenterReticle(
      snap,
      { bearingDeg: 0, pitchDeg: 0 },
      { inPdcCount: 0, minTtiS: null },
      null,
      null,
      null,
      null,
      null,
      null,
      true,
      "friendly",
    );
    expect(alignedAlly).toEqual({ tone: "aligned", label: "Aligned Ally · 12.0 km" });
  });

  it("Wave IE: resolveSpaceBridgeHotkey blocks Space/T/F offensive weapons on locked non-threat contacts while preserving R/P/K/X", () => {
    const snap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      delta_v_mps: 300,
      pdc_mode: "AUTO",
      emcon: "combat",
      fire: {
        lock_id: "hulk_ie",
        lock: { id: "hulk_ie", label: "Drifter", range_m: 10_000, facet: "front" },
        mounts: [
          { id: "laser_1", family: "laser", mode: "offense", state: "ready" },
          { id: "tube_1", family: "tubes", state: "ready", rounds: 4, rounds_max: 6 },
          { id: "rail_1", family: "spinal", state: "ready", rounds: 8, rounds_max: 10 },
        ],
      },
    });

    // Non-threat lock blocks Space (beam), T (torpedo), F (railgun), and G (alpha)
    expect(resolveSpaceBridgeHotkey(" ", snap, 2, null, true)).toBeNull();
    expect(resolveSpaceBridgeHotkey("t", snap, 2, null, true)).toBeNull();
    expect(resolveSpaceBridgeHotkey("f", snap, 2, null, true)).toBeNull();
    expect(resolveSpaceBridgeHotkey("g", snap, 2, null, true)).toBeNull();

    // Non-offensive hotkeys remain active on non-threat locks
    expect(resolveSpaceBridgeHotkey("r", snap, 2, null, true)).toEqual({
      commands: ["+tac/scan"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("p", snap, 2, null, true)).toEqual({
      commands: ["+tac/pdc manual"],
      isTactical: true,
    });

    // Hostile lock permits Space/T/F/G normally
    expect(resolveSpaceBridgeHotkey(" ", snap, 2, null, false)).toEqual({
      commands: ["+tac/beam hulk_ie"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("t", snap, 2, null, false)).toEqual({
      commands: ["+tac/torp hulk_ie=2"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("f", snap, 2, null, false)).toEqual({
      commands: ["+tac/railgun hulk_ie"],
      isTactical: true,
    });
  });

  it("Wave IF: resolveSpaceBridgeHotkey supports F1/F2/F3 weapon keys with non-threat and blocked guards", () => {
    const snap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      delta_v_mps: 300,
      fire: {
        lock_id: "raider_if",
        lock: { id: "raider_if", label: "Corsair", range_m: 14_000, facet: "front" },
        mounts: [
          { id: "laser_1", family: "laser", mode: "offense", state: "ready" },
          { id: "tube_1", family: "tubes", state: "ready", rounds: 4, rounds_max: 6 },
          { id: "rail_1", family: "spinal", state: "ready", rounds: 8, rounds_max: 10 },
        ],
      },
    });

    expect(resolveSpaceBridgeHotkey("F1", snap, 2, null, false)).toEqual({
      commands: ["+tac/beam raider_if"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("F2", snap, 2, null, false)).toEqual({
      commands: ["+tac/torp raider_if=2"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("F3", snap, 2, null, false)).toEqual({
      commands: ["+tac/railgun raider_if"],
      isTactical: true,
    });

    // Blocked on non-threat lock
    expect(resolveSpaceBridgeHotkey("F1", snap, 2, null, true)).toBeNull();
    expect(resolveSpaceBridgeHotkey("F2", snap, 2, null, true)).toBeNull();
    expect(resolveSpaceBridgeHotkey("F3", snap, 2, null, true)).toBeNull();
  });

  it("Wave IH: holotank summary and orbital radar classify friendly/iff/enemy contacts and outbound torpedoes consistently", () => {
    const holo = {
      range_km: 100,
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "wing_ih", label: "Wingman", kind: "ship", friendly: true, x_km: 10, y_km: 0, z_km: 0 },
        { id: "foe_ih", label: "Raider", kind: "ship", iff: "enemy", x_km: 25, y_km: 0, z_km: 0 },
        { id: "t_inline", kind: "torpedo", relation: "ally", x_km: 5, y_km: 0, z_km: 0, tti_s: 11 },
      ],
      torpedoes: [
        { id: "t_own", iff: "own", x_km: 4, y_km: 0, z_km: 0, tti_s: 8 },
      ],
    };

    const summary = extractOrbitalHolotankSummary(holo);
    expect(summary.hostileCount).toBe(1);
    expect(summary.contacts.find((c) => c.id === "wing_ih")?.isFriendly).toBe(true);
    expect(summary.contacts.find((c) => c.id === "foe_ih")?.isHostile).toBe(true);
    expect(summary.liveTorpedoCount).toBe(0);
    expect(summary.outboundTorpedoCount).toBe(1);
    expect(summary.inPdcEnvelopeCount).toBe(0);

    const plot = computeOrbitalRadarPlot(holo, null, 0, 1);
    expect(plot).not.toBeNull();
    expect(plot!.incomingTorpedoCount).toBe(0);
    expect(plot!.outgoingTorpedoCount).toBe(2);
    expect(plot!.pdcAlert).toBe(false);
    expect(plot!.blips.find((b) => b.id === "wing_ih")?.kind).toBe("friendly");
    expect(plot!.blips.find((b) => b.id === "foe_ih")?.kind).toBe("hostile");
  });

  it("Wave IJ: parseSpaceCombatEvent ignores salvage tow lines mentioning disabled derelict", () => {
    expect(
      parseSpaceCombatEvent(
        "[SALVAGE] Tow line locked to disabled derelict #42 (120 t <= 2x 200 t tug cap).",
        1,
      ),
    ).toBeNull();
    expect(
      parseSpaceCombatEvent("[SALVAGE] Tow line and collar clamp released from derelict #42.", 2),
    ).toBeNull();
  });

  it("Wave IV: decodeSpaceFireFeed, extractOrbitalHolotankSummary, and computeOrbitalRadarPlot classify disabled/derelict:true ships as derelicts", () => {
    const cockpitSnap = decodeSpaceFireFeed({
      seated: true,
      emcon: "combat",
      contacts: [
        { id: "hulk_iv", label: "Crippled Raider", kind: "ship", relation: "hostile", disabled: true, locked: true },
        { id: "hulk_iv2", label: "Drifting Hull", kind: "ship", relation: "neutral", derelict: true },
      ],
    });
    expect(cockpitSnap.cockpitContacts?.find((c) => c.id === "hulk_iv")?.kind).toBe("derelict");
    expect(cockpitSnap.cockpitContacts?.find((c) => c.id === "hulk_iv2")?.kind).toBe("derelict");

    const holo = {
      range_km: 100,
      pdc_range_km: 15,
      lock: "hulk_iv",
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "hulk_iv", label: "Crippled Raider", kind: "ship", relation: "hostile", disabled: true, locked: true, x_km: 8, y_km: 0, z_km: 0 },
      ],
    };
    const summary = extractOrbitalHolotankSummary(holo);
    expect(summary.derelictCount).toBe(1);
    expect(summary.hostileCount).toBe(0);
    expect(summary.contacts.find((c) => c.id === "hulk_iv")?.isDerelict).toBe(true);

    const plot = computeOrbitalRadarPlot(holo, "hulk_iv", 5000, 1);
    expect(plot).not.toBeNull();
    expect(plot!.derelictCount).toBe(1);
    expect(plot!.hostileCount).toBe(0);
    expect(plot!.blips.find((b) => b.id === "hulk_iv")?.kind).toBe("derelict");
    expect(plot!.lockedInPdc).toBe(false);
    expect(plot!.leadPip).toBeNull();
  });

  it("Wave JF: inline contacts[] torpedoes populate PDC intrusion, torpedo lists, radar vectors, and point_defence excludes offensive readiness", () => {
    const cockpitSnap = decodeSpaceFireFeed({
      seated: true,
      emcon: "combat",
      contacts: [
        { id: "m_1", label: "Salvo 1", kind: "missile", relation: "hostile", tti_s: 6 },
        { id: "m_2", label: "Salvo 2", kind: "ship", torpedo: true, relation: "friendly", tti_s: 12 },
      ],
    });
    expect(cockpitSnap.cockpitContacts?.find((c) => c.id === "m_1")?.kind).toBe("torpedo");
    expect(cockpitSnap.cockpitContacts?.find((c) => c.id === "m_2")?.kind).toBe("torpedo");

    const holoInlineOnly = {
      range_km: 100,
      pdc_range_km: 15,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_jf", label: "Corsair", kind: "ship", relation: "hostile", x_km: 30, y_km: 0, z_km: 0 },
        { id: "t_in_inline", kind: "torpedo", relation: "hostile", x_km: 6, y_km: 0, z_km: 0, tti_s: 5 },
        { id: "t_out_inline", torpedo: true, relation: "friendly", x_km: 8, y_km: 2, z_km: 0, target_x_km: 30, target_y_km: 0, target_z_km: 0, tti_s: 11 },
      ],
    };
    const inlineSummary = extractOrbitalHolotankSummary(holoInlineOnly);
    expect(inlineSummary.liveTorpedoCount).toBe(1);
    expect(inlineSummary.inPdcEnvelopeCount).toBe(1);
    expect(inlineSummary.minIncomingTorpedoKm).toBe(6);
    expect(inlineSummary.minTorpedoTtiS).toBe(5);
    expect(inlineSummary.inboundTorpedoes).toHaveLength(1);
    expect(inlineSummary.inboundTorpedoes?.[0]).toMatchObject({ id: "t_in_inline", rangeKm: 6, ttiS: 5, inPdc: true });
    expect(inlineSummary.outboundTorpedoCount).toBe(1);
    expect(inlineSummary.minOutboundTorpedoTtiS).toBe(11);
    expect(inlineSummary.outboundTorpedoes).toHaveLength(1);
    expect(inlineSummary.outboundTorpedoes?.[0]).toMatchObject({ id: "t_out_inline", ttiS: 11 });

    const holo = {
      range_km: 100,
      pdc_range_km: 15,
      live_torpedoes: 1,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 },
        { id: "raider_jf", label: "Corsair", kind: "ship", relation: "hostile", x_km: 30, y_km: 0, z_km: 0 },
        { id: "t_in_1", kind: "torpedo", relation: "hostile", x_km: 6, y_km: 0, z_km: 0, tti_s: 5 },
        { id: "t_out_1", torpedo: true, relation: "friendly", x_km: 8, y_km: 2, z_km: 0, target_x_km: 30, target_y_km: 0, target_z_km: 0, tti_s: 11 },
      ],
      torpedoes: [
        { id: "t_in_1", relation: "hostile", x_km: 6, y_km: 0, z_km: 0, tti_s: 5 },
      ],
    };
    const summary = extractOrbitalHolotankSummary(holo);
    expect(summary.liveTorpedoCount).toBe(1);
    expect(summary.inPdcEnvelopeCount).toBe(1);
    expect(summary.minIncomingTorpedoKm).toBe(6);
    expect(summary.minTorpedoTtiS).toBe(5);
    expect(summary.inboundTorpedoes).toHaveLength(1);
    expect(summary.inboundTorpedoes?.[0]).toMatchObject({ id: "t_in_1", rangeKm: 6, ttiS: 5, inPdc: true });
    expect(summary.outboundTorpedoCount).toBe(1);
    expect(summary.minOutboundTorpedoTtiS).toBe(11);
    expect(summary.outboundTorpedoes).toHaveLength(1);
    expect(summary.outboundTorpedoes?.[0]).toMatchObject({ id: "t_out_1", ttiS: 11 });

    const plot = computeOrbitalRadarPlot(holo, null, 0, 1);
    expect(plot).not.toBeNull();
    expect(plot!.incomingTorpedoCount).toBe(1);
    expect(plot!.outgoingTorpedoCount).toBe(1);
    expect(plot!.pdcAlert).toBe(true);
    const outBlip = plot!.blips.find((b) => b.kind === "torpedo_out");
    expect(outBlip).toBeDefined();
    expect(outBlip!.targetX).not.toBeNull();
    expect(outBlip!.targetY).not.toBeNull();

    const readiness = summarizeSpaceCombatReadiness([
      { id: "pdc_1", family: "point_defence", state: "ready", readyInMs: 0, mode: null, rounds: 240, roundsMax: 400, damage: null, flightMs: null },
      { id: "laser_1", family: "laser", state: "cycling", readyInMs: 2500, mode: "offense", rounds: null, roundsMax: null, damage: 45, flightMs: null },
      { id: "laser_2", family: "laser", state: "ready", readyInMs: 0, mode: "defense", rounds: null, roundsMax: null, damage: null, flightMs: null },
    ]);
    expect(readiness.readyOffense).toBe(0);
    expect(readiness.defenseLasers).toBe(1);
    expect(readiness.nextReadyMs).toBe(2500);
    expect(readiness.summary).toContain("0/3 ready");
    expect(readiness.summary).toContain("next 2.5s");
  });

  it("Wave JN: evaluateSpaceCenterReticle reports Hull Wrecked · Systems Offline at 0% hull", () => {
    const wreckedSnap = decodeSpaceFireFeed({
      seated: true,
      yaw_deg: 0,
      pitch_deg: 0,
      hull_pct: 0,
      delta_v_mps: 300,
      fire: {
        lock_id: "raider_jn",
        lock: { id: "raider_jn", label: "Corsair", range_m: 12000, facet: "rear" },
        mounts: [
          { id: "laser_jn", family: "laser", mode: "offense", state: "ready", ready_in_ms: 0 },
        ],
      },
    });
    const reticle = evaluateSpaceCenterReticle(
      wreckedSnap,
      { bearingDeg: 0, pitchDeg: 0 },
      { inPdcCount: 1, minTtiS: 4 },
    );
    expect(reticle).toEqual({
      tone: "danger",
      label: "Hull Wrecked · Systems Offline",
    });
  });

  it("Wave JY: resolveSpaceBridgeHotkey blocks all weapon, scan, PDC, EMCON, and maneuver hotkeys when hull is wrecked", () => {
    const wreckedSnap = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 0,
      delta_v_mps: 300,
      thrust_permille: 500,
      prograde_bearing_deg: 45,
      prograde_pitch_deg: 10,
      emcon: "combat",
      pdc_mode: "auto",
      fire: {
        lock_id: "raider_jy",
        lock: { id: "raider_jy", label: "Corsair", range_m: 10_000, facet: "rear" },
        mounts: [
          { id: "laser_jy", family: "laser", mode: "offense", state: "ready" },
          { id: "rail_jy", family: "spinal", state: "ready", rounds: 4, rounds_max: 6 },
          { id: "tube_jy", family: "tubes", state: "ready", rounds: 4, rounds_max: 6 },
        ],
      },
    });
    for (const key of [" ", "F1", "r", "t", "F2", "f", "F3", "p", "k", "x", "u", "b", "h", "y", "j", "o", "g"]) {
      expect(
        resolveSpaceBridgeHotkey(key, wreckedSnap, 2, "+helm/heading 45,10", false),
        `hotkey '${key}' must return null when ship hull is wrecked`,
      ).toBeNull();
    }
  });

  it("Wave LH: wrecked hull (0%) short-circuits space combat alerts to a single Hull Wrecked banner", () => {
    const wreckedSnap = decodeSpaceFireFeed({
      emcon: "combat",
      hull_pct: 0,
      heat_permille: 980,
      delta_v_mps: 0,
      fire: {
        mounts: [
          { id: "laser_port", family: "laser", state: "too_hot", ready_in_ms: 0 },
          { id: "torp_1", family: "tubes", state: "empty", ready_in_ms: 0, rounds: 0, rounds_max: 6 },
        ],
      },
    });
    expect(evaluateSpaceCombatAlerts(wreckedSnap)).toEqual([
      {
        id: "hull_critical",
        severity: "danger",
        label: "Hull Wrecked",
        detail: "0% integrity — systems offline",
      },
    ]);
  });

  it("Wave LI: evaluateSpaceEngagementSolution returns null when ship hull is wrecked (0%)", () => {
    const wreckedSnap = decodeSpaceFireFeed({
      emcon: "combat",
      hull_pct: 0,
      fire: {
        lock_id: "raider_li",
        lock: { id: "raider_li", label: "Corsair", range_m: 12_000, facet: "rear" },
        mounts: [
          { id: "laser_port", family: "laser", mode: "offense", state: "ready", damage_at_lock: 18 },
        ],
      },
    });
    expect(evaluateSpaceEngagementSolution(wreckedSnap, false)).toBeNull();
  });

  it("Wave LM + Review B-41: SpacePdcMode decodes real server AUTO/MAN for center reticle & torpedo alerts, and evaluateSpaceBurnEndurance returns null at 0 dV or wrecked hull", () => {
    const manSnap = decodeSpaceFireFeed({ seated: true, hull_pct: 90, pdc_mode: "MAN", yaw_deg: 0, pitch_deg: 0 });
    expect(manSnap.pdcMode).toBe("MAN");
    expect(
      evaluateSpaceCenterReticle(manSnap, null, { inPdcCount: 1, minTtiS: 5, nearestInboundKm: 4.2 }),
    ).toEqual({
      tone: "danger",
      label: "Incoming Torp (T-5s)! · PDC Manual! · 4.2 km",
    });

    const autoSnap = decodeSpaceFireFeed({ seated: true, hull_pct: 90, pdc_mode: "AUTO", yaw_deg: 0, pitch_deg: 0 });
    expect(autoSnap.pdcMode).toBe("AUTO");
    expect(
      evaluateSpaceCenterReticle(autoSnap, null, { inPdcCount: 1, minTtiS: 6 }),
    ).toEqual({
      tone: "danger",
      label: "Incoming Torp (T-6s)! · PDC Auto",
    });

    const threatMan = summarizeCombinedTorpedoThreat(
      {
        liveTorpedoCount: 1,
        inPdcEnvelopeCount: 1,
        minTorpedoTtiS: 5,
        minIncomingTorpedoKm: 4.2,
        outboundTorpedoCount: 0,
        minOutboundTorpedoTtiS: null,
      },
      [],
      manSnap.pdcMode,
      [],
    );
    expect(threatMan.pdcManualWarning).toBe(true);

    const burningHolo = {
      contacts: [{ id: "self", you: true, ax_mps2: 15, ay_mps2: 0, az_mps2: 0, vx_kms: 0.2, vy_kms: 0, vz_kms: 0 }],
    };
    expect(evaluateSpaceBurnEndurance(burningHolo, 0, false)).toBeNull();
    expect(evaluateSpaceBurnEndurance(burningHolo, 400, true)).toBeNull();
    expect(evaluateSpaceBurnEndurance(burningHolo, 400, false)).not.toBeNull();
  });

  it("Wave LP: resolveSpaceBridgeHotkey blocks offensive weapon and flight hotkeys during active docking while keeping Scan, PDC, and EMCON", () => {
    const snap = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 95,
      delta_v_mps: 500,
      emcon: "combat",
      pdc_mode: "AUTO",
      yaw_deg: 0,
      pitch_deg: 0,
      prograde_bearing_deg: 45,
      prograde_pitch_deg: 10,
      fire: {
        lock_id: "raider_lp",
        lock: { id: "raider_lp", label: "Corsair", range_m: 12000, facet: "front" },
        mounts: [
          { id: "beam_1", family: "laser", mode: "offense", state: "ready" },
          { id: "rail_1", family: "spinal", state: "ready", rounds: 6, rounds_max: 8 },
          { id: "tube_1", family: "tubes", state: "ready", rounds: 8, rounds_max: 12 },
        ],
      },
    });
    for (const k of [" ", "F1", "t", "F2", "f", "F3", "g", "x", "u", "b", "h", "y", "o", "j"]) {
      expect(
        resolveSpaceBridgeHotkey(k, snap, 2, "+helm/heading 45,10", false, true),
        `hotkey '${k}' must return null while dockingActive`,
      ).toBeNull();
    }
    expect(resolveSpaceBridgeHotkey("r", snap, 2, null, false, true)).toEqual({
      commands: ["+tac/scan"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("p", snap, 2, null, false, true)).toEqual({
      commands: ["+tac/pdc manual"],
      isTactical: true,
    });
    expect(resolveSpaceBridgeHotkey("k", snap, 2, null, false, true)).toEqual({
      commands: ["+helm/emcon ghost"],
      isTactical: false,
    });
  });

  it("Review PR4: disabled hull with hull_pct>0, server STD emcon, torpedo relation over distance, contacts[] rock collar range, and hull token normalization", () => {
    // B-08 + B-24: disabled=true disables hull at 65% HP; STD normalizes to standard
    const disabledSnap = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 65,
      disabled: true,
      hull_status: "disabled",
      emcon: "STD",
      pdc_mode: "AUTO",
      fire: {
        lock_id: "raider_1",
        lock: { id: "raider_1", label: "Corsair", range_m: 10000, facet: "front" },
        mounts: [{ id: "l1", family: "laser", mode: "offense", state: "ready" }],
      },
    });
    expect(disabledSnap.emcon).toBe("standard");
    expect(nextSpaceEmconPosture("STD")).toBe("combat");
    expect(isSpaceHullDisabled(disabledSnap)).toBe(true);
    expect(resolveSpaceBridgeHotkey(" ", disabledSnap, 1)).toBeNull();
    expect(resolveSpaceBridgeHotkey("x", disabledSnap, 1)).toBeNull();

    // B-12: hostile torpedo targeting a wingman 15 km away with explicit relation:"hostile" counts INBOUND;
    // friendly torpedo with relation:"friend" counts OUTBOUND even if target is near observer
    const holoSummary = extractOrbitalHolotankSummary({
      range_km: 100,
      pdc_range_km: 15,
      contacts: [{ id: "self", you: true, kind: "ship", x_km: 0, y_km: 0, z_km: 0 }],
      torpedoes: [
        { id: "t_foe_wing", relation: "hostile", x_km: 8, y_km: 0, z_km: 0, target_x_km: 15, target_y_km: 0, target_z_km: 0, tti_s: 11 },
        { id: "t_ally_wing", relation: "friend", x_km: 2, y_km: 0, z_km: 0, target_x_km: 0.2, target_y_km: 0, target_z_km: 0, tti_s: 9 },
      ],
    });
    expect(holoSummary.liveTorpedoCount).toBe(1);
    expect(holoSummary.outboundTorpedoCount).toBe(1);

    // B-21: rock inside contacts[] with observer at (10, 5, 0) and rock at (11.2, 5, 0) -> 1200 m (< 2000 m), exits Closing!
    const mineSnap = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 100,
      delta_v_mps: 400,
      mining: { cluster: "ceres_halo", approaching_rock: "A" },
    });
    const collar = computeOrbitalMiningCollarState(mineSnap, {
      range_km: 20,
      contacts: [
        { id: "self", you: true, kind: "ship", x_km: 10, y_km: 5, z_km: 0, vx_kms: 0.1, vy_kms: 0, vz_kms: 0 },
        { id: "A", name: "Rock A", kind: "rock", x_km: 11.2, y_km: 5, z_km: 0, vx_kms: 0.102, vy_kms: 0, vz_kms: 0 },
      ],
    });
    expect(collar).not.toBeNull();
    expect(collar?.rangeM).toBe(1200);
    expect(collar?.inEnvelope).toBe(true);
    expect(collar?.statusLabel).toBe("In Collar (≤2,000 m) · Match Velocity");

    // B-06 + B-31 + B-30: bubble directional thrust vs free-flight burn; hull token normalization; seat channels
    expect(buildSpaceManeuverBurnCommand(0, 5, 0, 10, false)).toBe("+helm/thrust 500,0,1000,0");
    expect(buildSpaceManeuverBurnCommand(0, 5, 0, 10, true)).toBe("+helm/burn 0,5,0 10");
    expect(normalizeSpaceHullToken("#42")).toBe("42");
    expect(normalizeSpaceHullToken("hull.42")).toBe("42");
    expect(normalizeSpaceHullToken("ship.42")).toBe("42");
    expect(spaceSeatHasChannel("helm", "movement")).toBe(true);
    expect(spaceSeatHasChannel("helm", "fire")).toBe(false);
    expect(spaceSeatHasChannel("tactical", "fire")).toBe(true);
    expect(spaceSeatHasChannel("tactical", "movement")).toBe(false);
    expect(spaceSeatHasChannel("command", "fire")).toBe(true);
  });

  it("Review T-1: decodes live server-blessed space.cockpit, space.holotank, cluster mining, and space.docking JSON fixtures", () => {
    const readSpaceFixture = (name: string): Record<string, unknown> =>
      JSON.parse(readFileSync(resolve(__dirname, "../fixtures/space", name), "utf-8")) as Record<string, unknown>;

    // 1. Live combat bubble: `space_cockpit.json` + `space_holotank.json`
    const combatCockpitRaw = readSpaceFixture("space_cockpit.json");
    const combatHoloRaw = readSpaceFixture("space_holotank.json");
    const combatSnap = decodeSpaceFireFeed(combatCockpitRaw);
    expect(combatSnap.hullPct).toBe(91);
    expect(combatSnap.disabled).toBe(false);
    expect(combatSnap.hullStatus).toBe("operational");
    expect(isSpaceHullDisabled(combatSnap)).toBe(false);
    expect(combatSnap.emcon).toBe("combat");
    expect(combatSnap.pdcMode).toBe("MAN");
    expect(combatSnap.lock?.id).toBe("picket.14.1");
    expect(combatSnap.lock?.facet).toBe("rear");
    expect(combatSnap.mounts).toHaveLength(4);
    expect(combatSnap.mounts.filter((m) => m.family === "laser" && m.mode === "offense")).toHaveLength(2);
    expect(combatSnap.mounts.filter((m) => m.family === "point_defence")).toHaveLength(2);

    // B-51: readyOffense counts only the 2 offensive lasers, excluding the 2 point_defence mounts
    const readiness = summarizeSpaceCombatReadiness(combatSnap.mounts);
    expect(readiness.readyOffense).toBe(2);
    // B-04: PDC toggle from real server "MAN" returns "+tac/pdc auto"
    expect(resolveSpaceBridgeHotkey("p", combatSnap, 1)?.commands).toEqual(["+tac/pdc auto"]);

    const combatHolo = extractOrbitalHolotankSummary(combatHoloRaw);
    expect(combatHolo.pdcRangeKm).toBe(4);
    expect(combatHolo.liveTorpedoCount).toBe(2);
    expect(combatHolo.outboundTorpedoCount).toBe(0);
    expect(combatHolo.contacts.some((c) => c.id === "picket.14.1" && c.isHostile)).toBe(true);
    expect(combatSnap.cockpitContacts?.some((c) => c.id === "picket.14.1" && c.locked)).toBe(true);

    const torpThreat = summarizeCombinedTorpedoThreat(
      combatHolo,
      combatSnap.cockpitContacts,
      combatSnap.pdcMode,
      combatSnap.mounts,
    );
    expect(torpThreat.count).toBe(2);
    expect(torpThreat.minTtiS).toBe(5);
    expect(torpThreat.imminent).toBe(true);
    expect(torpThreat.pdcManualWarning).toBe(true);
    expect(torpThreat.offenseLasersIdleCount).toBe(2);

    // 2. Live asteroid cluster mining: `space_cluster_cockpit.json` + `space_cluster_holotank.json`
    const clusterCockpitRaw = readSpaceFixture("space_cluster_cockpit.json");
    const clusterHoloRaw = readSpaceFixture("space_cluster_holotank.json");
    expect("rocks" in clusterHoloRaw).toBe(false);
    const clusterSnap = decodeSpaceFireFeed(clusterCockpitRaw);
    // B-24: server emits "STD", decoded as canonical "standard"; next posture is "combat"
    expect(clusterSnap.emcon).toBe("standard");
    expect(nextSpaceEmconPosture(String(clusterCockpitRaw["emcon"]))).toBe("combat");
    expect(clusterSnap.pdcMode).toBe("AUTO");
    // B-04: PDC toggle from real server "AUTO" sends "+tac/pdc manual"
    expect(resolveSpaceBridgeHotkey("p", clusterSnap, 1)?.commands).toEqual(["+tac/pdc manual"]);
    expect(clusterSnap.siteId).toBe("pallas");
    expect(clusterSnap.mining?.activeDrones).toBe(0);
    expect(clusterSnap.mining?.matchedRock).toBeNull();

    // B-21: rocks arrive inside contacts[] with kind:"rock" and observer-relative coordinates
    const clusterHolo = extractOrbitalHolotankSummary(clusterHoloRaw);
    const rocks = clusterHolo.contacts.filter((c) => c.isRock);
    expect(rocks.map((r) => r.id)).toEqual(["A", "B", "C"]);
    const collar = computeOrbitalMiningCollarState(
      { ...clusterSnap, mining: { ...clusterSnap.mining!, approachingRock: "A" } },
      clusterHoloRaw,
    );
    expect(collar).not.toBeNull();
    expect(collar?.rockId).toBe("A");
    expect(collar?.spectral).toBe("S-TYPE");
    expect(collar?.rangeM).toBeGreaterThan(2000);
    expect(collar?.rangeM).toBeLessThan(3000);

    // B-005: the server stops naming the approached rock in the step that slows her for the match
    // (`mining.rs`: 600 m off, 1.2 m/s). The panel and `h` must be there then.
    const rockA = { x_km: 1.2, y_km: 0.3, z_km: 0, vx_kms: 0.002, vy_kms: 0.001, vz_kms: 0 };
    const arrivedHolo = {
      ...clusterHoloRaw,
      contacts: (clusterHoloRaw["contacts"] as Record<string, unknown>[]).map((c) =>
        c["you"] === true
          ? { ...c, ...rockA, x_km: rockA.x_km + 0.6, vx_kms: rockA.vx_kms + 0.0012 }
          : c,
      ),
    };
    expect(clusterSnap.mining?.approachingRock).toBeNull();
    const arrived = computeOrbitalMiningCollarState(clusterSnap, arrivedHolo);
    expect(arrived).toMatchObject({
      rockId: "A",
      rangeM: 600,
      relSpeedMps: 1.2,
      inEnvelope: true,
      matched: false,
      primaryActionCmd: "+helm/match A",
    });
    expect(resolveSpaceBridgeHotkey("h", clusterSnap, 1, null, false, false, arrived)?.commands).toEqual([
      "+helm/match A",
    ]);
    // A matched rock is not matched again, and with every rock out of range there is no panel.
    expect(
      resolveSpaceBridgeHotkey("h", clusterSnap, 1, null, false, false, { rockId: "A", matched: true }),
    ).toBeNull();
    expect(computeOrbitalMiningCollarState(clusterSnap, clusterHoloRaw)).toBeNull();

    // 3. Live 60 Hz 6-DOF docking: `space_docking.json`
    const dockingRaw = readSpaceFixture("space_docking.json");
    expect("frames_stepped" in dockingRaw).toBe(false);
    expect(isSpaceDockingActive(null, dockingRaw)).toBe(true);
    expect(dockingRaw["session_id"]).toBe("dock.412.1");
    expect(dockingRaw["target_label"]).toBe("Stickney Yards");
    expect(Array.isArray(dockingRaw["target_tumble_mdeg_s"])).toBe(true);
    const dockTel = evaluateDockingTelemetry(dockingRaw);
    expect(dockTel).not.toBeNull();
    expect(dockTel?.targetLabel).toBe("Stickney Yards");
    expect(dockTel?.dampenersOn).toBe(true);
    expect(dockTel?.dzMm).toBe(2100);
    expect(dockTel?.dxMm).toBe(-420);
  });

  it("Review B-167/B-168: Tier-1 cockpit without fire preserves disabled/hullStatus and sets hasFireBlock=false", () => {
    const tier1Disabled = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 42,
      disabled: true,
      hull_status: "disabled",
      emcon: "STD",
      delta_v_mps: 120,
      mining: { cluster: "ceres_halo", matched_rock: "A", active_drones: 0 },
    });
    expect(tier1Disabled.hasFireBlock).toBe(false);
    expect(tier1Disabled.disabled).toBe(true);
    expect(tier1Disabled.hullStatus).toBe("disabled");
    expect(isSpaceHullDisabled(tier1Disabled)).toBe(true);

    const bubbleFrame = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 80,
      disabled: false,
      hull_status: "operational",
      fire: { mounts: [], lock_id: null },
    });
    expect(bubbleFrame.hasFireBlock).toBe(true);
    expect(isSpaceHullDisabled(bubbleFrame)).toBe(false);
  });

  it("Wave NZ: decodes space engineering telemetry (crits, propellant_kg, decoys) and enforces bridge-seat & reserve guards", () => {
    const snap = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 72,
      disabled: false,
      hull_status: "operational",
      heat_permille: 880,
      thrust_permille: 0,
      delta_v_mps: 240,
      propellant_kg: 600,
      crits: ["radiator", "pdc", "radiator"],
      decoys_remaining: 2,
      active_decoy_ms: 9500,
      pdc_mode: "AUTO",
      fire: { mounts: [], lock_id: null },
    });

    expect(snap.propellantKg).toBe(600);
    expect(snap.crits).toEqual(["radiator", "pdc"]);
    expect(snap.decoysRemaining).toBe(2);
    expect(snap.activeDecoyMs).toBe(9500);
    expect(formatSubsystemCritLabel("pdc")).toBe("Point Defense");
    expect(formatSubsystemRepairCommand("pdc")).toBe("+helm/repair pdc");

    // Alerts prioritize subsystem crits with direct repair action and coolant blowdown when stopped & hot.
    const alerts = evaluateSpaceCombatAlerts(snap);
    const critAlert = alerts.find((a) => a.id === "subsystem_crit");
    expect(critAlert?.actionCommand).toBe("+helm/repair radiator");
    expect(critAlert?.detail).toBe("Radiator, Point Defense");
    const heatAlert = alerts.find((a) => a.id === "heat_critical");
    expect(heatAlert?.actionCommand).toBe("+helm/coolant");

    // Bridge seat gating: Engineering repairs + vents coolant, cannot launch decoys; EW launches decoys, cannot repair or vent.
    const engState = evaluateSpaceEngineeringState(snap, { seat: "engineering" });
    expect(engState.canRepair).toBe(true);
    expect(engState.canCoolant).toBe(true);
    expect(engState.canDecoy).toBe(false);
    expect(engState.activeDecoySec).toBe(10);

    const ewState = evaluateSpaceEngineeringState(snap, { seat: "ew" });
    expect(ewState.canRepair).toBe(false);
    expect(ewState.canCoolant).toBe(false);
    expect(ewState.canDecoy).toBe(true);

    const helmState = evaluateSpaceEngineeringState(snap, { seat: "helm" });
    expect(helmState.canRepair).toBe(false);
    expect(helmState.canCoolant).toBe(true);
    expect(helmState.canDecoy).toBe(false);

    // Low propellant (<250 kg) & 0 decoys disable coolant & decoy even on Command seat.
    const drySnap = decodeSpaceFireFeed({
      seated: true,
      hull_pct: 80,
      heat_permille: 700,
      propellant_kg: 180,
      decoys_remaining: 0,
      active_decoy_ms: 0,
      crits: ["sensor"],
    });
    const dryCmd = evaluateSpaceEngineeringState(drySnap, { seat: "command" });
    expect(dryCmd.canRepair).toBe(true);
    expect(dryCmd.canCoolant).toBe(false);
    expect(dryCmd.coolantDisabledReason).toContain("180 kg");
    expect(dryCmd.canDecoy).toBe(false);

    // Docking or wrecked locks all three engineering controls.
    const dockedCmd = evaluateSpaceEngineeringState(snap, { seat: "command", dockingActive: true });
    expect(dockedCmd.canRepair).toBe(false);
    expect(dockedCmd.canCoolant).toBe(false);
    expect(dockedCmd.canDecoy).toBe(false);
  });

  it("Wave OC: parses cluster mining telemetry, rock tenure, Dray-P drone guard, 1..4 count clamping, and Works refining uplift", () => {
    const cockpitSnap = decodeSpaceFireFeed({
      mining: {
        cluster: "pallas_inclined_belt",
        cluster_label: "Pallas Inclined Belt",
        zone: "frontier",
        is_prospector: false,
        max_drones: 4,
        free_drone_slots: 3,
        frontier_bloom_heat: 18,
        hold_capacity_t: 86,
        matched_rock: "B",
        approaching_rock: null,
        active_drones: 1,
      },
    });
    expect(cockpitSnap.mining?.clusterLabel).toBe("Pallas Inclined Belt");
    expect(cockpitSnap.mining?.zone).toBe("frontier");
    expect(cockpitSnap.mining?.isProspector).toBe(false);
    expect(cockpitSnap.mining?.maxDrones).toBe(4);
    expect(cockpitSnap.mining?.freeDroneSlots).toBe(3);
    expect(cockpitSnap.mining?.frontierBloomHeat).toBe(18);
    expect(cockpitSnap.mining?.holdCapacityTonnes).toBe(86);

    const holotank = {
      contacts: [
        { id: "ship.1", kind: "ship", you: true, x_km: 0, y_km: 0, z_km: 0, vx_kms: 0, vy_kms: 0, vz_kms: 0 },
        {
          id: "B",
          kind: "rock",
          spectral: "M-TYPE",
          label: "ROCK B (M-TYPE)",
          pinged: true,
          tenure_kind: "held",
          tenure_holder: "Rival Pilot",
          tenure_expires_ic: 999999,
          contestable: true,
          reserves_t: { metal_ore: 90, strategic_ore: 45 },
          x_km: 0.6,
          y_km: 0,
          z_km: 0,
          vx_kms: 0,
          vy_kms: 0,
          vz_kms: 0,
        },
        {
          id: "C",
          kind: "rock",
          spectral: "S-TYPE",
          label: "ROCK C (S-TYPE)",
          pinged: false,
          tenure_kind: "open",
          tenure_holder: null,
          contestable: false,
          reserves_t: null,
          x_km: 2.4,
          y_km: 0,
          z_km: 0,
          vx_kms: 0,
          vy_kms: 0,
          vz_kms: 0,
        },
      ],
    };

    const collar = computeOrbitalMiningCollarState(cockpitSnap, holotank);
    expect(collar?.pinged).toBe(true);
    expect(collar?.tenureKind).toBe("held");
    expect(collar?.tenureHolder).toBe("Rival Pilot");
    expect(collar?.contestable).toBe(true);
    expect(collar?.reservesTonnes).toEqual({ metal_ore: 90, strategic_ore: 45 });

    const rocks = extractOrbitalClusterRocks(cockpitSnap, holotank);
    expect(rocks).toHaveLength(2);
    expect(rocks[0]?.rockId).toBe("B");
    expect(rocks[0]?.contestable).toBe(true);
    expect(rocks[1]?.rockId).toBe("C");
    expect(rocks[1]?.tenureKind).toBe("open");
    expect(rocks[1]?.reservesTonnes).toBeUndefined();

    // Standard hull (`isProspector === false`) blocks collector drones cleanly.
    const stdGuard = evaluateOrbitalDroneBayGuard(collar, 4, false);
    expect(stdGuard.prospectorRequired).toBe(true);
    expect(stdGuard.canLaunchOne).toBe(false);
    expect(stdGuard.canLaunchBulk).toBe(false);
    expect(stdGuard.bulkLabel).toBe("Dray-P Required");
    expect(stdGuard.blockReason).toContain("+coop/refit prospector");

    // Prospector hull allows launching clamped 1..4 count against free bay slots.
    const proGuard = evaluateOrbitalDroneBayGuard(collar, 4, true);
    expect(proGuard.prospectorRequired).toBe(false);
    expect(proGuard.canLaunchOne).toBe(true);
    expect(proGuard.freeSlots).toBe(3);
    expect(resolveCollectorDroneLaunchCount(4, proGuard.freeSlots, 4)).toBe(3);
    expect(resolveCollectorDroneLaunchCount(2, proGuard.freeSlots, 4)).toBe(2);
    expect(resolveCollectorDroneLaunchCount(0, proGuard.freeSlots, 4)).toBe(1);

    // Live Ore Hold Return compares raw ore liquidation against Works milling uplift.
    const ret = evaluateOrbitalOreHoldReturn(
      {
        cargoKg: 20_000,
        cargoMaxKg: 86_000,
        cargoLines: [{ good: "metal_ore", label: "Metal Ore", qty: 20 }],
      } as never,
      null,
    );
    // 20t metal_ore raw = 20 * 70cr = 1,400cr; 2 batches -> 8t metals @ 220cr = 1,760cr (+360cr uplift).
    expect(ret?.estGrossMinor).toBe(140_000);
    expect(ret?.refinedEstGrossMinor).toBe(176_000);
    expect(ret?.refinedUpliftMinor).toBe(36_000);
    expect(ret?.recommendedWorksRecipeId).toBe("metals");
    expect(ret?.recommendedWorksBatches).toBe(2);
    expect(ret?.recommendedWorksSummary).toBe("Mill +360cr @ Works (2x metals)");
    expect(ret?.recommendedWorksCommand).toBe("+works/order metals 2");
  });
});
